using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub
{
    /// <summary>What a request came to (internal: turned into a <see cref="LinkResponse"/> by the service).</summary>
    internal sealed class OpOutcome
    {
        public RpcOutcome Outcome = RpcOutcome.Executed;
        public DbStatus Status = DbStatus.Ok;
        public RefuseReason Refuse = RefuseReason.None;
        public RpcResult Body;
        /// <summary>A policy violation: it counts toward freezing the node.</summary>
        public bool Strike;
        public string StrikeReason = "";
        /// <summary>
        /// The database may or may not have stored a NON-IDEMPOTENT write (its call was still running at its deadline, or something unexpected broke after the call had started): no answer is true, so none is sent. The ledger says Unknown
        /// and the node READS before it repeats anything (spec E3). Never set for an idempotent operation: a repeat of one of those is safe, so "unavailable, try again" is a true answer.
        /// </summary>
        public bool OutcomeUnknown;

        public static OpOutcome Ran(DbStatus status, RpcResult body = null) => new OpOutcome { Status = status, Body = body };

        public static OpOutcome Refused(RefuseReason reason) => new OpOutcome { Outcome = RpcOutcome.Refused, Refuse = reason };

        public static OpOutcome Struck(DbStatus status, string reason, RpcResult body = null) => new OpOutcome { Status = status, Body = body, Strike = true, StrikeReason = reason };
    }

    /// <summary>What an operation reaches the database through: touching <see cref="Db"/> marks the request as one that used it (for the circuit breaker), and <see cref="Now"/> is the HUB's clock reading for this request (never a node's).</summary>
    internal sealed class OpContext
    {
        private readonly IHubDatabase db;

        public OpContext(IHubDatabase db, long now, WorkItem item)
        {
            this.db = db;
            Now = now;
            Item = item;
        }

        public long Now { get; }
        public WorkItem Item { get; }
        public bool Touched { get; private set; }

        public IHubDatabase Db
        {
            get
            {
                Touched = true;
                return db;
            }
        }
    }

    /// <summary>Counters of the database service (plain numbers: tests and the status line read them without a metrics registry).</summary>
    public sealed class DatabaseServiceStats
    {
        public long Submitted { get; internal set; }
        public long Executed { get; internal set; }
        public long Duplicates { get; internal set; }
        public long Replays { get; internal set; }
        public long Expired { get; internal set; }
        public long Busy { get; internal set; }
        public long Refused { get; internal set; }
        public long Discarded { get; internal set; }
        public long Unavailable { get; internal set; }
        public long Faults { get; internal set; }
        public long Resolves { get; internal set; }
        /// <summary>Node reports not stored because the node spent its per-second audit budget.</summary>
        public long AuditDropped { get; internal set; }
        /// <summary>Non-idempotent writes whose outcome the database could not tell (no answer was sent; the ledger says Unknown).</summary>
        public long UnknownOutcomes { get; internal set; }
        public int QueueDepth { get; internal set; }
    }

    /// <summary>
    /// The exactly-once RPC executor (CLUSTER_SPEC E, DESIGN2 3.7): it runs each node operation against the database with the HUB's clock, never a node's, and answers every request exactly once, however often the node asks.
    /// <list type="bullet">
    /// <item><b>Exactly once.</b> Each request is remembered by <c>(incarnation, requestId)</c> in a bounded <see cref="RequestLedger"/>: a duplicate returns the stored result and never runs again; a request whose deadline passed before it started is dropped (<c>Expired</c>, remembered); a node that asks about an id gets
    /// Executed(result), NotExecuted (a tombstone: it will never run), InFlight, or Unknown (a hub that restarted has no memory).</item>
    /// <item><b>Order and parallelism.</b> One in-order lane per character of one link; characters run in parallel; a trade is a barrier over its characters (see <see cref="WorkScheduler"/>). Per-node bounded fair queues, priority classes, aging.</item>
    /// <item><b>Links.</b> A closed or superseded link has its queued-not-started requests discarded and TOMBSTONED before the next link of that node is served (see <see cref="OnLinkClosed"/>); a request that was already running finishes and its result is kept for the node to resolve.</item>
    /// <item><b>The database.</b> A circuit breaker fails fast with <c>Unavailable</c> while the database is down; the section policy is enforced here before the provider (and by the provider again); a node that trips it repeatedly is FROZEN.</item>
    /// <item><b>Identity.</b> The server id and generation of every token and host come from the AUTHENTICATED link; the account of a lease comes from the hub's grant; the destination of a transfer, its id and its secret are the hub's.</item>
    /// </list>
    /// Each operation's idempotency is documented on its method in <c>DatabaseService.Ops.cs</c>.
    /// </summary>
    public sealed partial class DatabaseService : IDisposable
    {
        private readonly HubContext hub;
        private readonly WorkScheduler dbScheduler;
        private readonly WorkScheduler orchestrationScheduler;
        private readonly List<Thread> threads = new List<Thread>();
        private readonly DbBreaker breaker;
        private readonly Dictionary<string, IHubDatabase> views = new Dictionary<string, IHubDatabase>(StringComparer.Ordinal);
        private readonly object viewGate = new object();
        private volatile bool stopping;
        private bool started;
        private long submitted, executed, duplicates, replays, expired, busy, refused, discarded, unavailable, faults, resolves, auditDropped, unknownOutcomes;

        internal DatabaseService(HubContext hub)
        {
            this.hub = hub;
            dbScheduler = new WorkScheduler(hub.Limits.AgingStepMs, () => hub.Clock.NowMs, MonotonicClock.Source);
            orchestrationScheduler = new WorkScheduler(hub.Limits.AgingStepMs, () => hub.Clock.NowMs);
            breaker = new DbBreaker(hub.Limits.BreakerFailures, hub.Limits.BreakerOpenMs, hub.Limits.BreakerJitterMs, () => hub.Clock.NowMs, open => hub.Metrics.DbBreakerOpen.Set(open ? 1 : 0));
        }

        /// <summary>The database circuit breaker (read-only use: tests and the status line).</summary>
        public DbBreaker Breaker => breaker;

        public int QueueDepth => dbScheduler.Queued + orchestrationScheduler.Queued;

        public DatabaseServiceStats Stats => new DatabaseServiceStats
        {
            Submitted = Interlocked.Read(ref submitted), Executed = Interlocked.Read(ref executed), Duplicates = Interlocked.Read(ref duplicates), Replays = Interlocked.Read(ref replays),
            Expired = Interlocked.Read(ref expired), Busy = Interlocked.Read(ref busy), Refused = Interlocked.Read(ref refused), Discarded = Interlocked.Read(ref discarded),
            Unavailable = Interlocked.Read(ref unavailable), Faults = Interlocked.Read(ref faults), Resolves = Interlocked.Read(ref resolves), AuditDropped = Interlocked.Read(ref auditDropped), UnknownOutcomes = Interlocked.Read(ref unknownOutcomes), QueueDepth = QueueDepth,
        };

        /// <summary>Starts the worker threads (dedicated background threads, cooperative stop).</summary>
        public void Start()
        {
            lock (viewGate)
            {
                if (started)
                    return;
                started = true;
            }
            for (int i = 0; i < hub.Limits.Workers; i++)
                StartWorker(dbScheduler, "SM-Hub-Db-" + i.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < hub.Limits.OrchestrationWorkers; i++)
                StartWorker(orchestrationScheduler, "SM-Hub-Orch-" + i.ToString(CultureInfo.InvariantCulture));
        }

        private void StartWorker(WorkScheduler scheduler, string name)
        {
            var t = new Thread(() => WorkerLoop(scheduler)) { IsBackground = true, Name = name };
            threads.Add(t);
            t.Start();
        }

        /// <summary>Stops the workers (the ones running a call finish it; nothing new starts) and refuses new work.</summary>
        public void Dispose()
        {
            if (stopping)
                return;
            stopping = true;
            dbScheduler.Stop();
            orchestrationScheduler.Stop();
            long end = Environment.TickCount64 + 5000;
            foreach (Thread t in threads)
            {
                long left = end - Environment.TickCount64;
                if (left > 0)
                    t.Join((int)left);
            }
        }

        private void WorkerLoop(WorkScheduler scheduler)
        {
            while (!stopping)
            {
                WorkItem it = scheduler.Take(100);
                if (it == null)
                    continue;
                try
                {
                    Execute(it);
                }
                catch (Exception e)
                {
                    Interlocked.Increment(ref faults);
                    hub.Alarm("worker_fault", it.Session != null ? it.Session.NodeId : null, "a database worker caught an unexpected exception (type " + e.GetType().Name + ")");
                }
                finally
                {
                    scheduler.Finish(it);
                }
            }
        }

        // ====================================================================== the entry points (called on a link's reader thread: they never block on the database)
        /// <summary>
        /// A request arrived. Order of decisions: acknowledged results are dropped; the id is looked up (a duplicate gets the stored result, InFlight or NotExecuted; an id at or below the acknowledged floor is refused as a replay); the per-link bounds
        /// (outstanding requests, queued bytes) and the node's table bounds answer Busy; otherwise the request is queued on its lanes.
        /// </summary>
        internal void Submit(NodeSession s, LinkRequest req, int wireBytes)
        {
            Interlocked.Increment(ref submitted);
            RequestLedger ledger = s.Record.Ledger;
            ulong id = req.RequestId;
            RpcOp op = req.Op;
            if (req.AckedUpTo > 0)
                ledger.Ack(req.AckedUpTo);
            LedgerAdmit a = ledger.Admit(id);
            switch (a.Kind)
            {
                case AdmitKind.Done:
                    Interlocked.Increment(ref duplicates);
                    hub.Metrics.CountRpc(op, "duplicate");
                    SendStored(s, a.Stored);
                    return;
                case AdmitKind.InFlight:
                    Interlocked.Increment(ref duplicates);
                    hub.Metrics.CountRpc(op, "duplicate");
                    s.Send(LinkResponse.NotRun(id, op, RpcOutcome.InFlight));
                    return;
                case AdmitKind.Tombstoned:
                    Interlocked.Increment(ref duplicates);
                    hub.Metrics.CountRpc(op, RpcOutcome.NotExecuted, DbStatus.Ok);
                    s.Send(LinkResponse.NotRun(id, op, RpcOutcome.NotExecuted));
                    return;
                case AdmitKind.Replayed:
                    Interlocked.Increment(ref replays);
                    hub.Metrics.CountRpc(op, RpcOutcome.Refused, DbStatus.Ok);
                    s.Send(LinkResponse.NotRun(id, op, RpcOutcome.Refused, RefuseReason.Invalid));
                    return;
                case AdmitKind.Busy:
                    Interlocked.Increment(ref busy);
                    hub.Metrics.CountRpc(op, RpcOutcome.Busy, DbStatus.Ok);
                    s.Send(LinkResponse.NotRun(id, op, RpcOutcome.Busy));
                    return;
            }

            // a new request: the per-link bounds (the id is forgotten again when a bound answers Busy, so the node may send it later)
            HubLimits limits = hub.Limits;
            if (Volatile.Read(ref s.Outstanding) >= limits.MaxOutstandingRequestsPerLink || Interlocked.Read(ref s.QueuedBytes) + wireBytes > limits.MaxQueuedBytesPerLink)
            {
                ledger.Forget(id);
                Interlocked.Increment(ref busy);
                hub.Metrics.CountRpc(op, RpcOutcome.Busy, DbStatus.Ok);
                s.Send(LinkResponse.NotRun(id, op, RpcOutcome.Busy));
                return;
            }
            // What ONE node may make the hub do (CLUSTER_SPEC 3.9): a request ahead of its node's pace is HELD (it starts when its turn comes: an honest sender that bursts is only a little late); one beyond the horizon is refused at once with
            // the non-terminal Refused(Budget) ("back off": the node sees Throttled); the highest class is rationed, the excess served as a class 1 request. Nothing here depends on a number the node supplies.
            int cls = ClassOf(op);
            long notBefore = 0;
            NodeBudgets budgets = s.Record.Budgets;
            if (budgets != null)
            {
                BudgetVerdict verdict = budgets.Admit(op, req, wireBytes, req.DeadlineMs);
                if (!verdict.Admitted)
                {
                    ledger.Forget(id);
                    Interlocked.Increment(ref refused);
                    hub.Metrics.CountRpc(op, RpcOutcome.Refused, DbStatus.Ok);
                    s.Send(LinkResponse.NotRun(id, op, RpcOutcome.Refused, RefuseReason.Budget));
                    NoteBudgetRefusal(s, verdict.Refused);
                    return;
                }
                if (verdict.Demoted)
                    cls = Math.Max(cls, 1);
                if (verdict.StartAtMs > budgets.PaceNowMs)
                    notBefore = verdict.StartAtMs;
            }
            var item = new WorkItem
            {
                Session = s, Ledger = ledger, Request = req, RequestId = id, ArrivedMs = hub.Clock.NowMs, DeadlineMs = req.DeadlineMs, Class = cls, WireBytes = wireBytes, Lanes = LanesOf(req), NotBeforeMs = notBefore,
            };
            Interlocked.Increment(ref s.Outstanding);
            Interlocked.Add(ref s.QueuedBytes, wireBytes);
            WorkScheduler scheduler = op == RpcOp.AllocateRun ? orchestrationScheduler : dbScheduler;
            if (!scheduler.Enqueue(item))
            {
                Interlocked.Decrement(ref s.Outstanding);
                Interlocked.Add(ref s.QueuedBytes, -wireBytes);
                ledger.Tombstone(id); // the link closed while the request arrived: it will never run
                Interlocked.Increment(ref discarded);
            }
        }

        /// <summary>A budget refused a request: counted by kind, and a node that sits at its ceiling (refused again and again) earns a strike, so that five of them freeze it (an honest node never gets near).</summary>
        private void NoteBudgetRefusal(NodeSession s, BudgetKind kind)
        {
            NodeBudgets budgets = s.Record.Budgets;
            if (budgets != null && budgets.NoteCeilingHit())
            {
                hub.Alarm("node_at_ceiling", s.NodeId, "a node has been refused by its budgets again and again (" + kind.ToString().ToLowerInvariant() + "): it is sending far more than an honest node does");
                Strike(s, "at its budget ceiling");
            }
        }

        /// <summary>The node asks what became of a request (see <see cref="RequestLedger.Resolve"/>). Held until the request gate opens (every request except a heartbeat waits for the node's report).</summary>
        internal void Resolve(NodeSession s, ulong requestId)
        {
            if (!s.GateOpen)
            {
                // A node that flapped asks about EVERY request it had in flight (up to the per-link bound of outstanding requests), and a Control-class resolve can overtake a chunked report: all of them are held until the gate
                // opens. Beyond the bound the node is NOT left waiting for its own retry: it is told Unknown at once (it then reads before it repeats anything, spec E3), and the overflow is counted.
                bool held;
                lock (s.HeldResolves)
                {
                    held = s.HeldResolves.Count < Math.Max(64, hub.Limits.MaxOutstandingRequestsPerLink);
                    if (held)
                        s.HeldResolves.Add(requestId);
                }
                if (!held)
                {
                    Interlocked.Increment(ref resolves);
                    s.Send(new LinkResolved(requestId, ResolveState.Unknown, null));
                }
                return;
            }
            AnswerResolve(s, requestId);
        }

        private void AnswerResolve(NodeSession s, ulong requestId)
        {
            Interlocked.Increment(ref resolves);
            LedgerResolve r = s.Record.Ledger.Resolve(requestId);
            LinkResolved message;
            try
            {
                switch (r.Kind)
                {
                    case ResolveKind.Executed:
                        // A stored answer that is big is sent AGAIN only within the node's repeated-output budget: a nine-byte question must not make the hub re-encode and re-send a couple of megabytes every time. Past the budget the node is told Unknown,
                        // which is true enough (the hub does not hand it over now) and safe (it READS before it repeats anything that is not idempotent, spec E3).
                        NodeBudgets budgets = s.Record.Budgets;
                        if (budgets != null && !budgets.IsFreeRepeat(r.StoredBytes))
                        {
                            if (!budgets.RepeatOutputAvailable)
                            {
                                message = new LinkResolved(requestId, ResolveState.Unknown, null);
                                break;
                            }
                            budgets.ChargeRepeat(r.StoredBytes);
                        }
                        message = new LinkResolved(requestId, ResolveState.Executed, r.Stored);
                        break;
                    case ResolveKind.NotExecuted:
                        message = new LinkResolved(requestId, ResolveState.NotExecuted, null);
                        break;
                    case ResolveKind.InFlight:
                        message = new LinkResolved(requestId, ResolveState.InFlight, null);
                        break;
                    default:
                        message = new LinkResolved(requestId, ResolveState.Unknown, null);
                        break;
                }
            }
            catch (ProtocolException)
            {
                message = new LinkResolved(requestId, ResolveState.Unknown, null);
            }
            s.Send(message);
        }

        /// <summary>The node says it has processed every response up to <paramref name="upTo"/> (a heartbeat): the hub forgets those results.</summary>
        internal void Ack(NodeSession s, ulong upTo)
        {
            if (upTo > 0)
                s.Record.Ledger.Ack(upTo);
        }

        /// <summary>The request gate of a link opens (its NodeReport arrived, or T_rpc after the Welcome has passed): held resolves are answered and the workers may take its requests.</summary>
        internal void OpenGate(NodeSession s, bool timedOut)
        {
            if (s.GateOpen)
                return;
            s.GateTimedOut = timedOut;
            s.OpenGate();
            ulong[] held;
            lock (s.HeldResolves)
            {
                held = s.HeldResolves.ToArray();
                s.HeldResolves.Clear();
            }
            if (!s.Closed)
                foreach (ulong id in held)
                    AnswerResolve(s, id);
            dbScheduler.Wake();
            orchestrationScheduler.Wake();
        }

        /// <summary>
        /// The link ended: every request that had not started is DISCARDED and TOMBSTONED (it will never run, so a node that resolves it learns NotExecuted and may decide again), BEFORE the next link of that node is served (the transport finishes this callback before it admits
        /// the newcomer). A request that was already running finishes; its result stays in the ledger for the node's next link to resolve.
        /// </summary>
        internal void OnLinkClosed(NodeSession s)
        {
            foreach (WorkScheduler sched in new[] { dbScheduler, orchestrationScheduler })
            {
                foreach (WorkItem it in sched.DiscardQueued(s))
                {
                    if (it.Request != null)
                    {
                        it.Ledger.Tombstone(it.RequestId);
                        Interlocked.Decrement(ref s.Outstanding);
                        Interlocked.Add(ref s.QueuedBytes, -it.WireBytes);
                    }
                    else
                        Interlocked.Decrement(ref s.SystemItems);
                    Interlocked.Increment(ref discarded);
                }
            }
            lock (s.HeldResolves)
                s.HeldResolves.Clear();
        }

        /// <summary>Queues hub work for a node (a report to reconcile, a run notice to check): bounded per link, runs on a worker, may use the database. False when the link's budget of such items is spent or the link is closed.</summary>
        internal bool SubmitSystem(NodeSession s, Action<NodeSession> work)
        {
            if (Interlocked.Increment(ref s.SystemItems) > hub.Limits.MaxSystemItemsPerLink)
            {
                Interlocked.Decrement(ref s.SystemItems);
                return false;
            }
            var item = new WorkItem { Session = s, System = work, ArrivedMs = hub.Clock.NowMs, DeadlineMs = long.MaxValue / 4, Class = 3 };
            if (!dbScheduler.Enqueue(item))
            {
                Interlocked.Decrement(ref s.SystemItems);
                return false;
            }
            return true;
        }

        /// <summary>Is a blind repeat of this operation safe (the operation table's own word)? Unknown ops count as not idempotent.</summary>
        private static bool IsIdempotent(RpcOp op) => RpcOps.TryGet((byte)op, out RpcOpInfo info) && info.Idempotent;

        private static int ClassOf(RpcOp op)
        {
            switch (op)
            {
                case RpcOp.RenewLease:
                case RpcOp.AcceptTransfer:
                case RpcOp.AbortTransfer:
                    return 0;
                case RpcOp.Save:
                case RpcOp.Release:
                case RpcOp.SaveMany:
                case RpcOp.BeginTransfer:
                    return 1;
                case RpcOp.AcquireLease:
                case RpcOp.GetCharacterHeader:
                case RpcOp.AllocateRun:
                    return 2;
                default:
                    return 3;
            }
        }

        private static string[] LanesOf(LinkRequest req)
        {
            if (req.Body is RpcSaveMany many)
            {
                var ids = new List<string>(many.Items.Count);
                foreach (LinkSaveItem i in many.Items)
                    ids.Add(i.Token.CharacterId);
                ids.Sort(StringComparer.Ordinal);
                return ids.ToArray();
            }
            string key = req.LaneKey;
            return string.IsNullOrEmpty(key) ? new string[0] : new[] { key };
        }

        // ====================================================================== execution
        private void Execute(WorkItem it)
        {
            if (it.System != null)
            {
                try
                {
                    it.System(it.Session);
                }
                catch (Exception e)
                {
                    Interlocked.Increment(ref faults);
                    hub.Alarm("system_fault", it.Session.NodeId, "a piece of hub work for a node threw (type " + e.GetType().Name + ")");
                }
                finally
                {
                    Interlocked.Decrement(ref it.Session.SystemItems);
                }
                return;
            }

            NodeSession s = it.Session;
            RpcOp op = it.Request.Op;
            it.Ledger.MarkRunning(it.RequestId);
            long now = hub.Clock.NowMs;
            OpOutcome o;
            if (now - it.ArrivedMs > it.DeadlineMs)
            {
                o = new OpOutcome { Outcome = RpcOutcome.Expired };
                hub.Metrics.Expired.Inc();
                Interlocked.Increment(ref expired);
            }
            else
                o = RunGuarded(it, now);
            FinishRequest(it, o);
        }

        private OpOutcome RunGuarded(WorkItem it, long now)
        {
            RpcOp op = it.Request.Op;
            bool breakerApplies = op != RpcOp.AllocateRun;
            bool probe = false;
            if (breakerApplies && !breaker.TryEnter(out probe))
            {
                Interlocked.Increment(ref unavailable);
                return OpOutcome.Ran(DbStatus.Unavailable); // fail fast: nothing was sent to the database
            }
            var ctx = new OpContext(DbFor(it.Session), now, it);
            OpOutcome o;
            bool dbFailed = false;
            try
            {
                o = Run(it, ctx);
                if (o.Outcome == RpcOutcome.Executed && o.Status == DbStatus.Unavailable)
                    dbFailed = true;
            }
            catch (DbThrottledException)
            {
                o = OpOutcome.Ran(DbStatus.Throttled);
            }
            catch (DbRejectedException)
            {
                o = OpOutcome.Ran(DbStatus.Invalid);
            }
            catch (DbUnavailableException e)
            {
                dbFailed = true;
                Interlocked.Increment(ref unavailable);
                o = OpOutcome.Ran(DbStatus.Unavailable);
                // a write that was still RUNNING at the pool's deadline may land later: "unavailable" would be a lie the node acts on (it would forget the nonce of a write that is stored, and call the next conflict a second writer)
                o.OutcomeUnknown = e.OutcomeUnknown && !IsIdempotent(op);
            }
            catch (ProtocolException)
            {
                o = OpOutcome.Ran(DbStatus.Invalid); // a record the link cannot carry
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref faults);
                hub.Alarm("op_fault", it.Session.NodeId, "an operation threw an unexpected exception (type " + e.GetType().Name + ")");
                o = OpOutcome.Ran(DbStatus.Unavailable);
                o.OutcomeUnknown = ctx.Touched && !IsIdempotent(op); // after the database call began, nobody knows what it did
            }
            if (breakerApplies)
            {
                if (dbFailed)
                    breaker.Failure();
                else if (ctx.Touched)
                    breaker.Success();
                else if (probe)
                    breaker.CancelProbe();
            }
            return o;
        }

        private void FinishRequest(WorkItem it, OpOutcome o)
        {
            NodeSession s = it.Session;
            RpcOp op = it.Request.Op;
            ulong id = it.RequestId;
            LinkResponse resp;
            byte[] bytes;
            if (o.OutcomeUnknown)
            {
                // no answer is true: none is sent, the ledger says Unknown (a Resolve of this id makes the node read before it repeats the operation)
                it.Ledger.CompleteUnknown(id);
                Interlocked.Increment(ref unknownOutcomes);
                hub.Metrics.CountRpc(op, "unknown_outcome");
                hub.Metrics.ObserveRpcSeconds(op, Math.Max(0, hub.Clock.NowMs - it.ArrivedMs) / 1000.0);
                Interlocked.Decrement(ref s.Outstanding);
                Interlocked.Add(ref s.QueuedBytes, -it.WireBytes);
                return;
            }
            try
            {
                resp = BuildResponse(id, op, o);
                bytes = LinkCodec.Encode(resp);
            }
            catch (ProtocolException)
            {
                o = OpOutcome.Ran(DbStatus.Invalid);
                resp = BuildResponse(id, op, o);
                bytes = LinkCodec.Encode(resp);
            }
            it.Ledger.Complete(id, resp, bytes.Length);
            hub.Metrics.CountRpc(op, o.Outcome, o.Status);
            hub.Metrics.ObserveRpcSeconds(op, Math.Max(0, hub.Clock.NowMs - it.ArrivedMs) / 1000.0);
            if (o.Outcome == RpcOutcome.Executed)
                Interlocked.Increment(ref executed);
            else if (o.Outcome == RpcOutcome.Refused)
                Interlocked.Increment(ref refused);
            Interlocked.Decrement(ref s.Outstanding);
            Interlocked.Add(ref s.QueuedBytes, -it.WireBytes);
            Deliver(s, bytes, resp);
            if (o.Strike)
                Strike(s, o.StrikeReason);
        }

        private static LinkResponse BuildResponse(ulong id, RpcOp op, OpOutcome o)
        {
            if (o.Outcome == RpcOutcome.Executed)
            {
                RpcResult body = o.Body;
                if (op == RpcOp.SaveMany && o.Status != DbStatus.Ok && body == null)
                    body = new RpcSaveManyFailure(-1);
                if (o.Status != DbStatus.Ok && op != RpcOp.SaveMany)
                    body = null;
                return LinkResponse.Executed(id, op, o.Status, body);
            }
            return LinkResponse.NotRun(id, op, o.Outcome, o.Outcome == RpcOutcome.Refused ? o.Refuse : RefuseReason.None);
        }

        /// <summary>Sends a stored response again (a duplicate request) on the link the duplicate came from.</summary>
        private void SendStored(NodeSession s, LinkResponse stored)
        {
            try
            {
                s.Send(stored);
            }
            catch (ProtocolException)
            {
            }
        }

        /// <summary>
        /// The response goes to the link the request came from; when that link is gone, to the node's CURRENT link, but ONLY when that is the same PROCESS (same incarnation and generation: the node correlates by request id and a flap changes neither). A later
        /// incarnation counts request ids from 1 again: handing it the answer to another process's request would let it match a stranger's response to a request of its own, so the answer is kept in the old ledger and goes nowhere.
        /// </summary>
        private void Deliver(NodeSession origin, byte[] bytes, LinkResponse resp)
        {
            NodeSession target = origin;
            if (origin.Closed)
            {
                NodeSession current = origin.Record.Current;
                target = current != null && current.Generation == origin.Generation && string.Equals(current.Incarnation, origin.Incarnation, StringComparison.Ordinal) ? current : null;
            }
            if (target == null || !target.IsOpen)
                return;
            target.Link.Send(bytes, (LinkPriority)(byte)resp.TrafficClass);
        }

        /// <summary>The node tripped the section policy (or reported a conservation delta): a strike; enough of them freeze it.</summary>
        internal void Strike(NodeSession s, string reason)
        {
            if (s.Record.Strikes.Strike(hub.Clock.NowMs))
                hub.Registry.Freeze(s.NodeId, "policy strikes (" + reason + ") reached the threshold of " + hub.Limits.FreezeStrikes.ToString(CultureInfo.InvariantCulture) + " within " + (hub.Limits.FreezeWindowMs / 1000).ToString(CultureInfo.InvariantCulture) + " s");
        }

        /// <summary>The database as THIS node's calls see it (the pool accounts every call to the node: its queue bound and fair share are its own).</summary>
        internal IHubDatabase DbFor(NodeSession s)
        {
            if (!(hub.Db is PooledCharacterDatabase pool))
                return hub.Db;
            lock (viewGate)
            {
                if (!views.TryGetValue(s.NodeId, out IHubDatabase v))
                    views[s.NodeId] = v = pool.ForCaller(s.NodeId);
                return v;
            }
        }
    }
}
