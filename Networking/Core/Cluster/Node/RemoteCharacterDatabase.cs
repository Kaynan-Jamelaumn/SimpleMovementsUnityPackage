#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// The character database as a node sees it: <see cref="INodeDatabase"/> over the hub link. Every method becomes one request (<see cref="RpcClient"/>) and every outcome becomes a <see cref="DbResult{T}"/>, a <see cref="DbStatus"/> or one of the exceptions
    /// <c>SessionManager</c> already understands: <see cref="DbThrottledException"/> (the hub did not run it), <see cref="DbUnavailableException"/> with <c>OutcomeUnknown = false</c> (it was never sent) or <c>true</c> (it was sent and nothing proves whether it ran).
    /// <para><b>WARNING: the methods are SYNCHRONOUS and BLOCK THEIR CALLER</b> for as long as the hub takes (up to the call budget: 2 x T_rpc for a renewal or a header read, the hub-restart tolerance, 20 s by default, for a write). They are meant for the pool threads of
    /// the session executor (<c>ISessionExecutor</c>), where <c>SessionManager</c> calls them from inside a session's cell. NEVER call them from Unity's main thread: a hub that is slow or restarting would freeze the game. Set <see cref="MainThreadId"/> (and
    /// optionally <see cref="ThrowOnMainThread"/>) so that a call made on that thread is counted, logged and, if asked, refused.</para>
    /// <para><b>What is never sent and never believed.</b> The wire carries no time: <c>nowMs</c>, <c>ttlMs</c> and <c>ticketTtlMs</c> are ignored (the hub uses its own clock), as are <c>accountId</c> (the hub's grant names the account), <c>serverId</c> of an audit line and the
    /// <c>presentedHash</c> of an accept (the hub supplies the redeemed hash). A <c>TransferProtection</c> (a transfer id and a secret hash chosen by the node) is REFUSED: only the hub makes those. Durations in answers are rebased onto the monotonic time captured BEFORE the request
    /// was sent (<see cref="RpcCallResult.SentMs"/>): the hub's expiry is at least that plus the duration, however slow the answer was.</para>
    /// <para><b>Reading.</b> <see cref="GetCharacter"/> returns the character's HEADER (lease, version, nonce, transfers; no sections): the hub shows a node a full character only inside a grant. The record's <c>AccountId</c> is left EMPTY on purpose: the session layer's
    /// "take back my own lease after an unanswered acquire" needs the sections, which a header does not have, and an empty account makes it step aside (the player is told "held" and the lease runs out in at most one lease time) instead of loading an empty character.</para>
    /// <para>Threading: thread-safe; any number of callers at once (the hub runs one in-order lane per character).</para>
    /// </summary>
    public sealed class RemoteCharacterDatabase : INodeDatabase
    {
        /// <summary>
        /// A destination server id that no real node can have (node ids use <c>A-Z a-z 0-9 . _ -</c>): "any live city node". A dungeon sends a character back to a city by passing it as <c>dest.ServerId</c> (the hub picks the node; see
        /// <see cref="RpcBeginTransfer.DestRole"/>). Pass the realm <c>"city"</c> with it.
        /// </summary>
        public const string AnyCityServerId = "@city";

        /// <summary>How many of its latest writes the node remembers per character (the session's "last 8 nonces").</summary>
        public const int RecentNonces = SessionManager.RecentNonces;

        private sealed class CharacterState
        {
            public readonly string[] Ring = new string[RecentNonces];
            public int Next;
            public long ConfirmedSentMs;
            public long LeaseEndsAtLeastMs;
            public bool HasProof;
            public long Touched;
        }

        private readonly RpcClient rpc;
        private readonly Func<HostIdentity> identity;
        private readonly IMonotonicClock clock;
        private readonly NodeOptions options;
        private readonly SectionPolicy policy;
        private readonly Action<NodeCorruption> onCorruption;
        private readonly SMLog log;
        private readonly LogLimiter limiter;
        private readonly IMetrics metrics;
        private readonly object gate = new object();
        private readonly Dictionary<string, CharacterState> characters = new Dictionary<string, CharacterState>(StringComparer.Ordinal);
        private readonly object auditGate = new object();
        private double auditTokens = 40;
        private long auditLast;
        private long auditDropped;
        private long mainThreadCalls;
        private long corruptions;
        private int mainThreadId;

        public string ProviderName => "hub";

        /// <summary>The managed thread id of the application's main thread (0 = not set). A database call made on it is counted (<see cref="MainThreadCalls"/>), logged, and refused when <see cref="ThrowOnMainThread"/> is set.</summary>
        public int MainThreadId
        {
            get => Volatile.Read(ref mainThreadId);
            set => Volatile.Write(ref mainThreadId, value);
        }

        public bool ThrowOnMainThread { get; set; }

        /// <summary>Calls made on the main thread (a bug in the glue: a hub outage would freeze the game).</summary>
        public long MainThreadCalls => Interlocked.Read(ref mainThreadCalls);

        /// <summary>Two-writer findings (see <see cref="NodeCorruption"/>).</summary>
        public long Corruptions => Interlocked.Read(ref corruptions);

        /// <summary>Audit lines dropped by the local budget or because the queue was full.</summary>
        public long AuditDropped => Interlocked.Read(ref auditDropped);

        /// <summary>Characters whose recent writes and lease proof are remembered.</summary>
        public int TrackedCharacters
        {
            get { lock (gate) return characters.Count; }
        }

        internal RemoteCharacterDatabase(RpcClient rpc, Func<HostIdentity> identity, NodeOptions options, IMonotonicClock clock, Action<NodeCorruption> onCorruption, SMLog log, LogLimiter limiter, IMetrics metrics)
        {
            this.rpc = rpc ?? throw new ArgumentNullException(nameof(rpc));
            this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            this.clock = clock ?? StopwatchMonotonicClock.Instance;
            this.onCorruption = onCorruption;
            policy = options.SectionPolicy;
            this.log = log ?? new SMLog(null, "node.db");
            this.limiter = limiter ?? new LogLimiter();
            this.metrics = metrics ?? NullMetrics.Instance;
        }

        // =============================================================== the freeze rule's input
        /// <summary>
        /// The most recent proof of authority for a character: the monotonic time captured BEFORE the request that proved it (a grant, a renewal, a save) was sent, and the monotonic moment the hub's lease is known to last until AT LEAST (that time plus the lease's remaining time
        /// as the hub answered). False when none is remembered. The freeze rule: the node stops acting on the character when <c>now - confirmedSentMs >= T_freeze</c> (<see cref="IsFrozen"/>); only monotonic readings are involved, so a step of the wall clock changes nothing.
        /// </summary>
        public bool TryGetLeaseConfirmation(string characterId, out long confirmedSentMs, out long leaseEndsAtLeastMs)
        {
            confirmedSentMs = 0;
            leaseEndsAtLeastMs = 0;
            lock (gate)
            {
                if (characterId != null && characters.TryGetValue(characterId, out CharacterState s) && s.HasProof)
                {
                    confirmedSentMs = s.ConfirmedSentMs;
                    leaseEndsAtLeastMs = s.LeaseEndsAtLeastMs;
                    return true;
                }
            }
            return false;
        }

        /// <summary>The freeze rule as a pure function: the last proof was sent at <paramref name="confirmedSentMs"/> (monotonic); at <paramref name="nowMs"/> (monotonic) the node must stop acting once T_freeze has passed.</summary>
        public static bool IsFrozen(long nowMs, long confirmedSentMs, long freezeMs) => nowMs - confirmedSentMs >= freezeMs;

        /// <summary>How many remembered characters are past the freeze at <paramref name="nowMs"/> (the gauge <c>sm_node_frozen_players</c>).</summary>
        public int CountFrozen(long nowMs, long freezeMs)
        {
            int n = 0;
            lock (gate)
                foreach (CharacterState s in characters.Values)
                    if (s.HasProof && IsFrozen(nowMs, s.ConfirmedSentMs, freezeMs))
                        n++;
            return n;
        }

        /// <summary>Forgets what is remembered about a character (the session ended).</summary>
        public void Forget(string characterId)
        {
            if (characterId == null)
                return;
            lock (gate)
                characters.Remove(characterId);
        }

        private CharacterState StateLocked(string characterId)
        {
            if (!characters.TryGetValue(characterId, out CharacterState s))
            {
                if (characters.Count >= options.MaxTrackedCharacters)
                    EvictLocked();
                characters[characterId] = s = new CharacterState();
            }
            s.Touched = clock.NowMs;
            return s;
        }

        /// <summary>A table bounded against invented keys: past the bound the least recently touched eighth is forgotten.</summary>
        private void EvictLocked()
        {
            var list = new List<KeyValuePair<string, long>>(characters.Count);
            foreach (KeyValuePair<string, CharacterState> kv in characters)
                list.Add(new KeyValuePair<string, long>(kv.Key, kv.Value.Touched));
            list.Sort((a, b) => a.Value.CompareTo(b.Value));
            int drop = Math.Max(1, list.Count / 8);
            for (int i = 0; i < drop; i++)
                characters.Remove(list[i].Key);
        }

        private void Prove(string characterId, long sentMs, long remainingMs)
        {
            if (characterId == null)
                return;
            long rem = Math.Max(0, remainingMs);
            lock (gate)
            {
                CharacterState s = StateLocked(characterId);
                if (!s.HasProof || sentMs > s.ConfirmedSentMs)
                    s.ConfirmedSentMs = sentMs;
                long ends = sentMs + rem;
                if (!s.HasProof || ends > s.LeaseEndsAtLeastMs)
                    s.LeaseEndsAtLeastMs = ends;
                s.HasProof = true;
            }
        }

        private void RememberNonce(string characterId, string nonce)
        {
            if (characterId == null || string.IsNullOrEmpty(nonce))
                return;
            lock (gate)
            {
                CharacterState s = StateLocked(characterId);
                s.Ring[s.Next] = nonce;
                s.Next = (s.Next + 1) % RecentNonces;
            }
        }

        private bool IsOurNonce(string characterId, string nonce)
        {
            if (characterId == null || string.IsNullOrEmpty(nonce))
                return false;
            lock (gate)
            {
                if (!characters.TryGetValue(characterId, out CharacterState s))
                    return false;
                for (int i = 0; i < s.Ring.Length; i++)
                    if (string.Equals(s.Ring[i], nonce, StringComparison.Ordinal))
                        return true;
            }
            return false;
        }

        // =============================================================== authority
        public DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs)
        {
            if (!Ids.IsWellFormed(characterId))
                return DbResult<LeaseGrant>.Fail(DbStatus.Invalid, "not a character id");
            if (!SameProcess(host))
                return DbResult<LeaseGrant>.Fail(DbStatus.Invalid, "the host is not this process");
            RpcAcquireLease body;
            try
            {
                body = new RpcAcquireLease(characterId, host.Realm);
            }
            catch (ProtocolException)
            {
                return DbResult<LeaseGrant>.Fail(DbStatus.Invalid, "not a realm");
            }
            RpcCallResult r = Call(body, characterId);
            return Interpret(r, (resp, res) =>
            {
                if (resp.Status != DbStatus.Ok)
                    return DbResult<LeaseGrant>.Fail(resp.Status, StatusText(resp.Status));
                return GrantResult(characterId, ((RpcGrantResult)resp.Body).Grant, res.SentMs, host.Realm);
            }, (st, m) => DbResult<LeaseGrant>.Fail(st, m));
        }

        public DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs)
        {
            if (!TryToken(token, out LinkToken wire, out DbStatus bad))
                return bad;
            RpcCallResult r = Call(new RpcRenewLease(wire), token.CharacterId);
            return Interpret(r, (resp, res) =>
            {
                if (resp.Status == DbStatus.Ok)
                    Prove(token.CharacterId, res.SentMs, ((RpcRenewResult)resp.Body).LeaseRemainingMs);
                return resp.Status;
            }, (s, m) => s);
        }

        public DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
        {
            if (!TryToken(token, out LinkToken wire, out DbStatus bad))
                return DbResult<long>.Fail(bad, "not a usable token");
            RpcSave body;
            try
            {
                body = new RpcSave(wire, expectedVersion, set, policy);
            }
            catch (ProtocolException e)
            {
                return DbResult<long>.Fail(StatusOfShapeError(e), "the save cannot be sent");
            }
            RememberNonce(token.CharacterId, set.Nonce);
            RpcCallResult r = Call(body, token.CharacterId);
            return Interpret(r, (resp, res) =>
            {
                if (resp.Status == DbStatus.Ok)
                {
                    var ok = (RpcSaveResult)resp.Body;
                    Prove(token.CharacterId, res.SentMs, ok.LeaseRemainingMs);
                    return DbResult<long>.Ok(ok.Version);
                }
                if (res.IsCorruption)
                    RaiseCorruption(token.CharacterId, res.CorruptionDetail);
                else if (resp.Status == DbStatus.Conflict && !res.Reconciled)
                    CheckConflict(token.CharacterId, wire, expectedVersion);
                return DbResult<long>.Fail(resp.Status, StatusText(resp.Status));
            }, (st, m) => DbResult<long>.Fail(st, m));
        }

        public DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs)
        {
            if (!TryToken(token, out LinkToken wire, out DbStatus bad))
                return bad;
            RpcRelease body;
            try
            {
                body = new RpcRelease(wire, expectedVersion, finalSet, policy);
            }
            catch (ProtocolException e)
            {
                return StatusOfShapeError(e);
            }
            if (finalSet != null)
                RememberNonce(token.CharacterId, finalSet.Nonce);
            RpcCallResult r = Call(body, token.CharacterId);
            return Interpret(r, (resp, res) =>
            {
                if (resp.Status == DbStatus.Ok)
                    Forget(token.CharacterId);
                else if (res.IsCorruption)
                    RaiseCorruption(token.CharacterId, res.CorruptionDetail);
                return resp.Status;
            }, (s, m) => s);
        }

        public DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
        {
            if (items == null || items.Count == 0 || items.Count > ClusterLimits.MaxSaveManyItems)
                return DbResult<List<long>>.Fail(DbStatus.Invalid, "a trade has one to eight characters");
            var wire = new List<LinkSaveItem>(items.Count);
            try
            {
                for (int i = 0; i < items.Count; i++)
                {
                    SaveItem item = items[i];
                    if (item == null || !TryToken(item.Token, out LinkToken t, out DbStatus bad))
                        return DbResult<List<long>>.Fail(DbStatus.Invalid, "not a usable token", i);
                    wire.Add(new LinkSaveItem(t, item.ExpectedVersion, item.Set, policy));
                }
                var body = new RpcSaveMany(wire);
                foreach (LinkSaveItem i in wire)
                    RememberNonce(i.Token.CharacterId, i.Set.Nonce);
                RpcCallResult r = Call(body, null);
                return Interpret(r, (resp, res) =>
                {
                    if (resp.Status == DbStatus.Ok)
                    {
                        var ok = (RpcSaveManyResult)resp.Body;
                        var versions = new List<long>(ok.Versions);
                        return DbResult<List<long>>.Ok(versions);
                    }
                    int index = resp.Body is RpcSaveManyFailure f ? f.FailedIndex : -1;
                    return DbResult<List<long>>.Fail(resp.Status, StatusText(resp.Status), index);
                }, (st, m) => DbResult<List<long>>.Fail(st, m));
            }
            catch (ProtocolException e)
            {
                return DbResult<List<long>>.Fail(StatusOfShapeError(e), "the trade cannot be sent");
            }
        }

        // =============================================================== transfers
        public DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection)
        {
            if (protection != null)
                return DbResult<TransferTicket>.Fail(DbStatus.Invalid, "a node never supplies a transfer secret");
            if (!TryToken(token, out LinkToken wire, out DbStatus bad))
                return DbResult<TransferTicket>.Fail(bad, "not a usable token");
            if (dest == null)
                return DbResult<TransferTicket>.Fail(DbStatus.Invalid, "a transfer needs a destination");
            string destNodeId = "";
            string runId = "";
            LinkRole destRole = LinkRole.None;
            if (string.Equals(dest.ServerId, AnyCityServerId, StringComparison.Ordinal))
                destRole = LinkRole.City;
            else
            {
                destNodeId = dest.ServerId ?? "";
                runId = RpcReconcile.RunIdOfRealm(dest.Realm);
            }
            RpcBeginTransfer body;
            try
            {
                body = new RpcBeginTransfer(wire, expectedVersion, finalSet, destNodeId, runId, destRole, policy);
            }
            catch (ProtocolException e)
            {
                return DbResult<TransferTicket>.Fail(StatusOfShapeError(e), "the hand-off cannot be sent");
            }
            RememberNonce(token.CharacterId, finalSet.Nonce);
            RpcCallResult r = Call(body, token.CharacterId);
            return Interpret(r, (resp, res) =>
            {
                if (resp.Status != DbStatus.Ok)
                {
                    if (res.IsCorruption)
                        RaiseCorruption(token.CharacterId, res.CorruptionDetail);
                    else if (resp.Status == DbStatus.Conflict && !res.Reconciled)
                        CheckConflict(token.CharacterId, wire, expectedVersion);
                    return DbResult<TransferTicket>.Fail(resp.Status, StatusText(resp.Status));
                }
                var ok = (RpcBeginTransferResult)resp.Body;
                var ticket = new TransferTicket
                {
                    TransferId = ok.TransferId,
                    CharacterId = token.CharacterId,
                    From = token.Host.Clone(),
                    ToServer = destRole == LinkRole.None ? destNodeId : "",
                    ToRealm = dest.Realm ?? "",
                    ExpiresMs = res.SentMs + ok.ExpiresInMs,
                    // CharacterRules.Commit raises the version by exactly one for every committed write (a hand-off included): the wire result carries no version
                    Version = expectedVersion + 1,
                    ToGeneration = 0,
                    State = TransferState.Begun,
                };
                return DbResult<TransferTicket>.Ok(ticket);
            }, (st, m) => DbResult<TransferTicket>.Fail(st, m));
        }

        public DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash)
        {
            if (!Ids.IsWellFormed(characterId) || !Ids.IsWellFormed(transferId))
                return DbResult<LeaseGrant>.Fail(DbStatus.Invalid, "not an id");
            if (!SameProcess(destHost))
                return DbResult<LeaseGrant>.Fail(DbStatus.Invalid, "the host is not this process");
            RpcCallResult r = Call(new RpcAcceptTransfer(characterId, transferId), characterId);
            return Interpret(r, (resp, res) =>
            {
                if (resp.Status != DbStatus.Ok)
                    return DbResult<LeaseGrant>.Fail(resp.Status, StatusText(resp.Status));
                return GrantResult(characterId, ((RpcGrantResult)resp.Body).Grant, res.SentMs, null);
            }, (st, m) => DbResult<LeaseGrant>.Fail(st, m));
        }

        public DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs)
        {
            if (!TryToken(token, out LinkToken wire, out DbStatus bad))
                return DbResult<LeaseGrant>.Fail(bad, "not a usable token");
            if (!Ids.IsWellFormed(transferId))
                return DbResult<LeaseGrant>.Fail(DbStatus.Invalid, "not an id");
            RpcCallResult r = Call(new RpcAbortTransfer(wire, transferId), token.CharacterId);
            return Interpret(r, (resp, res) =>
            {
                if (resp.Status != DbStatus.Ok)
                    return DbResult<LeaseGrant>.Fail(resp.Status, StatusText(resp.Status));
                return GrantResult(token.CharacterId, ((RpcGrantResult)resp.Body).Grant, res.SentMs, null);
            }, (st, m) => DbResult<LeaseGrant>.Fail(st, m));
        }

        // =============================================================== reads
        /// <summary>The HEADER (see the class remarks): null when the hub does not show the node this character.</summary>
        public CharacterRecord GetCharacter(string characterId) => GetCharacterHeader(characterId);

        public CharacterRecord GetCharacterHeader(string characterId)
        {
            if (!Ids.IsWellFormed(characterId))
                return null;
            RpcCallResult r = Call(new RpcGetCharacterHeader(characterId), characterId);
            switch (r.End)
            {
                case RpcCallEnd.Executed:
                    if (r.Response.Status == DbStatus.Ok)
                    {
                        CharacterRecord record = ((RpcHeaderResult)r.Response.Body).Header.ToRecord(r.SentMs);
                        record.AccountId = "";
                        return record;
                    }
                    if (r.Response.Status == DbStatus.NotFound)
                        return null;
                    throw new DbUnavailableException("The hub could not show the character (" + RpcMetrics.StatusLabel(r.Response.Status) + ").", null, false);
                case RpcCallEnd.NotRun:
                    if (r.NotRunOutcome == RpcOutcome.Refused && r.Refuse == RefuseReason.NotHeld)
                        return null;
                    if (r.NotRunOutcome == RpcOutcome.Refused)
                        throw new DbUnavailableException("The hub refused to show the character.", null, false);
                    throw new DbThrottledException("The hub did not run the request (busy or expired).");
                default:
                    throw Failure(r);
            }
        }

        /// <summary>Reads the header for a conflict check; false when it cannot be read.</summary>
        private bool TryReadHeader(string characterId, out LinkCharacter header)
        {
            header = null;
            try
            {
                RpcCallResult r = Call(new RpcGetCharacterHeader(characterId), characterId);
                if (r.End == RpcCallEnd.Executed && r.Response.Status == DbStatus.Ok)
                {
                    header = ((RpcHeaderResult)r.Response.Body).Header;
                    return true;
                }
                return r.End == RpcCallEnd.Executed && r.Response.Status == DbStatus.NotFound;
            }
            catch (DbUnavailableException)
            {
                return false;
            }
        }

        /// <summary>
        /// A write was refused with a version conflict: ONE read explains it. A version that one of THIS node's own recent writes explains is the session layer's to adopt; a version nothing of ours explains while the lease is still ours is a second writer: an alarm, never a loop.
        /// </summary>
        private void CheckConflict(string characterId, LinkToken token, long expectedVersion)
        {
            HostIdentity id = identity();
            if (id == null || !TryReadHeader(characterId, out LinkCharacter h))
                return;
            if (!RpcReconcile.IsOurLease(h, token, id.ServerId, id.Generation))
                return;
            if (h.Version == expectedVersion)
                return;
            if (!string.IsNullOrEmpty(h.LastNonce) && IsOurNonce(characterId, h.LastNonce))
                return;
            RaiseCorruption(characterId, "the stored version is explained by no write of this node while its lease is still held");
        }

        private void RaiseCorruption(string characterId, string detail)
        {
            Interlocked.Increment(ref corruptions);
            metrics.Counter("sm_node_corruption_total", "Versions no write of this node explains while its lease is held (two writers)").Inc();
            log.Error("two writers on one character: the node's session must be treated as lost", "detail", detail ?? "");
            Action<NodeCorruption> handler = onCorruption;
            if (handler != null)
                handler(new NodeCorruption(characterId, detail));
            ReportAnomaly(characterId, "two writers: " + (detail ?? ""));
        }

        private void ReportAnomaly(string characterId, string detail)
        {
            try
            {
                var body = new RpcReport(ReportKind.NodeAnomaly, Ids.IsWellFormed(characterId) ? characterId : "", LinkText.Sanitize(detail, ClusterLimits.MaxReportDetailChars));
                rpc.Begin(body, options.CallBudgetMs(RpcOp.Report, rpc.Timing), null, true);
            }
            catch (ProtocolException)
            {
                // a hint only
            }
        }

        // =============================================================== audit
        /// <summary>
        /// A node never writes the audit trail: it sends a REPORT (evidence, a hint) that the hub allow-lists, clips, rate-limits and aggregates. Fire and forget: this method NEVER blocks. A local budget of 20 lines per second (a bucket of 40) and the queue bounds drop the rest
        /// (counted in <see cref="AuditDropped"/>). The line's kind becomes one of the closed <see cref="ReportKind"/> list; the node's own words go in the clipped detail.
        /// </summary>
        public void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs)
        {
            if (string.IsNullOrEmpty(kind))
                return;
            lock (auditGate)
            {
                long now = clock.NowMs;
                if (auditLast == 0)
                    auditLast = now;
                auditTokens = Math.Min(40.0, auditTokens + (now - auditLast) * 0.02);
                auditLast = now;
                if (auditTokens < 1.0)
                {
                    Interlocked.Increment(ref auditDropped);
                    return;
                }
                auditTokens -= 1.0;
            }
            try
            {
                var body = new RpcReport(KindOf(kind), Ids.IsWellFormed(characterId) ? characterId : "", LinkText.Sanitize(kind + ": " + (detail ?? ""), ClusterLimits.MaxReportDetailChars));
                RpcCall call = rpc.Begin(body, options.CallBudgetMs(RpcOp.Report, rpc.Timing), null, true);
                if (call.IsDone && call.Result != null && call.Result.End == RpcCallEnd.NeverSent)
                    Interlocked.Increment(ref auditDropped);
            }
            catch (ProtocolException)
            {
                Interlocked.Increment(ref auditDropped);
            }
        }

        /// <summary>Which closed report kind a node's free-form audit kind is.</summary>
        public static ReportKind KindOf(string kind)
        {
            string k = (kind ?? "").ToLowerInvariant();
            if (k.StartsWith("conservation", StringComparison.Ordinal) || k.Contains("delta"))
                return ReportKind.ConservationDelta;
            if (k.Contains("anticheat") || k.Contains("evidence") || k.Contains("cheat"))
                return ReportKind.Evidence;
            if (k.Contains("abuse") || k.Contains("flood"))
                return ReportKind.ClientAbuse;
            if (k.Contains("anomaly") || k.Contains("corrupt") || k.Contains("two-writer") || k.Contains("alarm"))
                return ReportKind.NodeAnomaly;
            return ReportKind.Info;
        }

        public void Dispose()
        {
            // the request machine belongs to the agent: nothing to release here
        }

        // =============================================================== plumbing
        private bool SameProcess(HostRef host)
        {
            HostIdentity id = identity();
            return id != null && host != null && string.Equals(host.ServerId, id.ServerId, StringComparison.Ordinal) && host.Generation == id.Generation;
        }

        private bool TryToken(LeaseToken token, out LinkToken wire, out DbStatus bad)
        {
            wire = null;
            bad = DbStatus.Invalid;
            if (token == null || token.Host == null || !Ids.IsWellFormed(token.CharacterId) || token.Epoch < 1)
                return false;
            if (!SameProcess(token.Host))
                return false;
            try
            {
                wire = LinkToken.FromLeaseToken(token);
                return true;
            }
            catch (ProtocolException)
            {
                return false;
            }
        }

        private RpcCallResult Call(RpcBody body, string characterId)
        {
            int main = MainThreadId;
            if (main != 0 && Thread.CurrentThread.ManagedThreadId == main)
            {
                Interlocked.Increment(ref mainThreadCalls);
                limiter.Write(log, LogLevel.Error, "main-thread-db", "a database call was made on the main thread: it blocks until the hub answers (the glue must use the session executor)", "op", body.Op.ToString());
                if (ThrowOnMainThread)
                    throw new InvalidOperationException("RemoteCharacterDatabase must not be called on the main thread: it blocks until the hub answers.");
            }
            HostIdentity id = identity();
            var ctx = new RpcReconcileContext
            {
                ServerId = id != null ? id.ServerId : "",
                Generation = id != null ? id.Generation : 0,
                IsOurNonce = characterId != null ? (Func<string, bool>)(n => IsOurNonce(characterId, n)) : null,
            };
            int budget = options.CallBudgetMs(body.Op, rpc.Timing);
            return rpc.Execute(body, budget, ctx);
        }

        /// <summary>One place that turns the end of a request into a value or an exception.</summary>
        private T Interpret<T>(RpcCallResult r, Func<LinkResponse, RpcCallResult, T> executed, Func<DbStatus, string, T> fail)
        {
            switch (r.End)
            {
                case RpcCallEnd.Executed:
                    return executed(r.Response, r);
                case RpcCallEnd.NotRun:
                    if (r.NotRunOutcome == RpcOutcome.Refused)
                        return fail(StatusOfRefusal(r.Refuse), RefusalText(r.Refuse));
                    throw new DbThrottledException("The hub did not run the request (busy or expired).");
                case RpcCallEnd.NeverSent:
                    if (r.NeverSent == RpcNeverSent.TooLarge)
                        return fail(DbStatus.TooLarge, "the request is larger than the link carries");
                    if (r.NeverSent == RpcNeverSent.Role)
                        return fail(DbStatus.Denied, "this node's role may not do that");
                    throw Failure(r);
                default:
                    throw Failure(r);
            }
        }

        private static Exception Failure(RpcCallResult r)
        {
            switch (r.End)
            {
                case RpcCallEnd.Unknown:
                    return new DbUnavailableException("The hub did not answer in time; the request may have been executed.", null, true);
                case RpcCallEnd.NeverSent:
                    if (r.NeverSent == RpcNeverSent.Backpressure)
                        return new DbThrottledException("The node's request queue is full.");
                    if (r.NeverSent == RpcNeverSent.Terminated)
                        return new DbUnavailableException("The node is fenced or stopping: nothing is sent to the hub any more.", null, false);
                    return new DbUnavailableException("The hub could not be reached in time; the request was not sent.", null, false);
                default:
                    return new DbThrottledException("The hub did not run the request (busy or expired).");
            }
        }

        private DbResult<LeaseGrant> GrantResult(string characterId, LinkGrant grant, long sentMs, string expectRealm)
        {
            HostRef h = grant.Character.Lease.Host;
            HostIdentity id = identity();
            if (id == null || !string.Equals(h.ServerId, id.ServerId, StringComparison.Ordinal) || h.Generation != id.Generation || (expectRealm != null && !string.Equals(h.Realm, expectRealm, StringComparison.Ordinal))
                || !string.Equals(grant.Character.Id, characterId, StringComparison.Ordinal))
            {
                limiter.Write(log, LogLevel.Security, "grant-wrong-owner", "the hub granted a lease that is not this process's: it is not used");
                throw new DbUnavailableException("The hub's grant is not for this process.", null, true);
            }
            LeaseGrant g = grant.ToLeaseGrant(sentMs);
            g.Record.AccountId = "";
            Prove(characterId, sentMs, grant.Character.Lease.RemainingMs);
            return DbResult<LeaseGrant>.Ok(g);
        }

        private static DbStatus StatusOfRefusal(RefuseReason reason)
        {
            switch (reason)
            {
                case RefuseReason.Invalid: return DbStatus.Invalid;
                case RefuseReason.Budget: return DbStatus.Throttled;
                default: return DbStatus.Denied;
            }
        }

        private static string RefusalText(RefuseReason reason)
        {
            switch (reason)
            {
                case RefuseReason.Frozen: return "the hub froze this node's writes";
                case RefuseReason.NotHeld: return "this node holds no lease, ticket or grant for the character";
                case RefuseReason.Role: return "this node's role may not do that";
                case RefuseReason.Draining: return "the hub is draining";
                case RefuseReason.Maintenance: return "the hub is in maintenance";
                case RefuseReason.Invalid: return "the hub did not accept the arguments";
                case RefuseReason.Budget: return "a budget of this node is spent";
                default: return "the hub refused";
            }
        }

        /// <summary>The fixed words for a status (the node never shows text the hub wrote).</summary>
        private static string StatusText(DbStatus s)
        {
            switch (s)
            {
                case DbStatus.NotFound: return "no such character or transfer";
                case DbStatus.Exists: return "the name is taken";
                case DbStatus.Invalid: return "the arguments are not acceptable";
                case DbStatus.Held: return "another session holds the character";
                case DbStatus.InTransit: return "the character is being handed to another host";
                case DbStatus.Fenced: return "this node no longer holds the character";
                case DbStatus.Conflict: return "the stored version is not the one the write expected";
                case DbStatus.Frozen: return "the character was handed off";
                case DbStatus.Expired: return "the transfer ticket ran out";
                case DbStatus.LimitReached: return "a limit was reached";
                case DbStatus.Banned: return "the account is banned";
                case DbStatus.Unavailable: return "the database cannot be reached";
                case DbStatus.Throttled: return "the hub is shedding load";
                case DbStatus.Denied: return "the hub does not allow it";
                case DbStatus.TooLarge: return "the write is larger than allowed";
                case DbStatus.PolicyViolation: return "the write breaks the section policy";
                default: return "refused";
            }
        }

        private static DbStatus StatusOfShapeError(ProtocolException e)
        {
            string m = e.Message ?? "";
            if (m.IndexOf("larger", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("More section", StringComparison.OrdinalIgnoreCase) >= 0)
                return DbStatus.TooLarge;
            if (m.IndexOf("does not write", StringComparison.OrdinalIgnoreCase) >= 0)
                return DbStatus.PolicyViolation;
            return DbStatus.Invalid;
        }
    }
}
#endif
