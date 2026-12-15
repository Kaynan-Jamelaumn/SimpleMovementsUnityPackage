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
    /// <summary>How a request ended for its caller.</summary>
    public enum RpcCallEnd
    {
        /// <summary>The hub executed it: <see cref="RpcCallResult.Response"/> says how (a real answer, or one rebuilt from a reconcile read).</summary>
        Executed = 0,
        /// <summary>The hub answered that it did NOT run it (busy, expired, refused, or never ran and now never will): nothing changed.</summary>
        NotRun,
        /// <summary>It was never put on the link (no link before the budget ran out, a bound was reached, a message that cannot be sent): nothing changed.</summary>
        NeverSent,
        /// <summary>It was sent and nothing proves whether it ran: the caller must READ before it repeats anything that is not idempotent.</summary>
        Unknown,
    }

    /// <summary>Why a request was never sent.</summary>
    public enum RpcNeverSent
    {
        None = 0,
        /// <summary>A bound of the node's own queue was reached.</summary>
        Backpressure,
        /// <summary>The message would exceed what the link carries.</summary>
        TooLarge,
        /// <summary>No link before the call's budget ran out.</summary>
        LinkDown,
        /// <summary>The node is fenced or stopping: nothing is sent any more.</summary>
        Terminated,
        /// <summary>This node's role may not ask for it (never sent: the hub would close the link).</summary>
        Role,
        Invalid,
    }

    /// <summary>The end of one request.</summary>
    public sealed class RpcCallResult
    {
        public RpcCallEnd End { get; internal set; }
        /// <summary>For <see cref="RpcCallEnd.Executed"/>.</summary>
        public LinkResponse Response { get; internal set; }
        /// <summary>For <see cref="RpcCallEnd.NotRun"/>: Busy, Expired, NotExecuted or Refused.</summary>
        public RpcOutcome NotRunOutcome { get; internal set; }
        public RefuseReason Refuse { get; internal set; }
        public RpcNeverSent NeverSent { get; internal set; }
        /// <summary>
        /// MONOTONIC time (the node's <see cref="IMonotonicClock"/>) captured immediately BEFORE the request that produced the answer was handed to the link. Every duration in the answer (a lease's remaining time) is rebased onto it: the hub's
        /// expiry is at least this plus that duration, however long the answer took. After a reconcile it is the time of the FIRST copy that could have landed (never later than the write itself).
        /// </summary>
        public long SentMs { get; internal set; }
        public int Attempts { get; internal set; }
        public long ElapsedMs { get; internal set; }
        /// <summary>The answer was rebuilt from a header read after a hub restart (<c>Resolved(Unknown)</c>).</summary>
        public bool Reconciled { get; internal set; }
        /// <summary>Set when the reconcile found a version nothing of this node explains while its lease is still held (two writers).</summary>
        public string CorruptionDetail { get; internal set; }

        public bool IsCorruption => CorruptionDetail != null;

        public override string ToString() => End + (End == RpcCallEnd.Executed && Response != null ? " " + Response.Status : "") + (End == RpcCallEnd.NeverSent ? " " + NeverSent : "");
    }

    /// <summary>What a reconcile needs to know about the node and the session (kept by <see cref="RemoteCharacterDatabase"/>).</summary>
    internal sealed class RpcReconcileContext
    {
        public string ServerId = "";
        public long Generation;
        /// <summary>Is this nonce one of the last writes THIS node sent for the character (the session's last eight)?</summary>
        public Func<string, bool> IsOurNonce;
    }

    /// <summary>The link as the request machine sees it (the real one wraps <see cref="ClientLink"/>; a test supplies a scripted one).</summary>
    internal interface IRpcLink
    {
        bool IsOpen { get; }
        /// <summary>Is there room for this message without risking the link's own queue bound (which would close the link)?</summary>
        bool HasRoom(LinkPriority priority, int bytes);
        EnqueueResult Send(byte[] message, LinkPriority priority);
    }

    /// <summary>One request of the node: what to do, how long the caller is willing to wait, and (on the link thread) where it is. Obtain it from <see cref="RpcClient.Begin"/>.</summary>
    public sealed class RpcCall
    {
        internal const int StateQueued = 0;
        internal const int StateSending = 1;
        internal const int StateSent = 2;
        internal const int StateDone = 3;
        internal const int StateCancelled = 4;

        internal readonly RpcBody Body;
        internal readonly RpcOp Op;
        internal readonly LinkTrafficClass Class;
        internal readonly long SubmittedMs;
        internal readonly long PatienceEndMs;
        internal readonly int EstimatedBytes;
        internal readonly RpcReconcileContext Context;
        internal readonly bool IsInternal;
        internal readonly ManualResetEventSlim DoneEvent = new ManualResetEventSlim(false);
        internal int state;
        internal int abandoned;
        internal long abandonedAtMs;
        internal bool counted;
        internal bool fireAndForget;
        // ---- link thread only
        internal ulong RequestId;
        internal long SentMs;
        internal long FirstSentMs;
        internal int Attempts;
        internal long NextResolveMs;
        internal bool NeedsResolve;
        internal bool Parked;
        internal RpcCall Parent;
        internal bool Reconciled;

        public RpcCallResult Result { get; internal set; }

        public RpcOp Operation => Op;

        public bool IsDone => DoneEvent.IsSet;

        internal bool IsAbandoned => Volatile.Read(ref abandoned) != 0;

        internal RpcCall(RpcBody body, long submittedMs, long patienceEndMs, int estimatedBytes, RpcReconcileContext context, bool isInternal)
        {
            Body = body;
            Op = body.Op;
            Class = RpcOps.Get(body.Op).Traffic;
            SubmittedMs = submittedMs;
            PatienceEndMs = patienceEndMs;
            EstimatedBytes = estimatedBytes;
            Context = context;
            IsInternal = isInternal;
        }
    }

    /// <summary>
    /// The request machine of the node (CLUSTER_SPEC E1 to E4): turns "do this database operation" into a request with a strictly increasing id and a RELATIVE deadline, follows it to an answer, and, when none comes within T_rpc, asks what became of it
    /// (<c>ResolveRequest</c>) and acts on the verdict EXACTLY as the spec says:
    /// <list type="bullet">
    /// <item><b>Executed</b>: use the stored result. <b>NotExecuted</b>: it never ran and (now tombstoned) never will: sending it again as a NEW request is safe. <b>InFlight</b>: ask again. <b>Unknown</b> (a hub that restarted): never blind-resend a write; an idempotent operation is
    /// sent again, a Save, a Release and a BeginTransfer are RECONCILED with a header read (<see cref="RpcReconcile"/>), a SaveMany and an AbortTransfer are left to the session layer (<see cref="RpcCallEnd.Unknown"/>).</item>
    /// <item>A write whose answer is a <c>Conflict</c> is classified by <see cref="RemoteCharacterDatabase"/> (one read: explained by this node's own writes, or two writers: an alarm, never a loop).</item>
    /// </list>
    /// <para><b>Threading.</b> <see cref="Begin"/>, <see cref="Execute"/> and <see cref="Wait"/> may be called from any thread (a pool thread of the session executor: they BLOCK the caller). Everything else (the members marked internal: Attach, Detach, OnResponse, OnResolved,
    /// Tick, Terminate) is for ONE thread, the link thread of <see cref="HubClient"/> (a test drives them from its own thread); no application callback is ever raised here.</para>
    /// <para><b>Time.</b> Only the injected MONOTONIC clock (<see cref="IMonotonicClock"/>); nothing the hub or the wall clock says. A request carries its relative deadline (how long the hub may still START it); the node never sends a moment.</para>
    /// <para><b>Bounded.</b> Queued requests (count and estimated bytes), requests in flight, unresolved orphans: all capped; a hub that never answers, or answers with garbage, cannot grow any of them.</para>
    /// </summary>
    public sealed class RpcClient
    {
        /// <summary>How many sends of one request (new request ids after NotExecuted or Unknown) before it is given up.</summary>
        public const int MaxAttempts = 4;
        /// <summary>How soon to ask again when the hub says a request is still running.</summary>
        public const int InFlightRetryMs = 250;
        private const int WaitSliceMs = 50;
        private const int MaxResolvesPerTick = 32;

        private readonly IMonotonicClock clock;
        private readonly NodeOptions options;
        private readonly LinkRole role;
        private readonly SectionPolicy policy;
        private readonly SMLog log;
        private readonly LogLimiter limiter;
        private readonly RpcMetrics metrics;
        private readonly object gate = new object();
        private readonly LinkedList<RpcCall>[] queues = new LinkedList<RpcCall>[5];
        private int queuedCount;
        private long queuedBytes;
        /// <summary>Nothing is accepted any more (set first, by <see cref="StopAccepting"/>).</summary>
        private int terminated;
        /// <summary>The in-flight table was ended (by the link thread, in <see cref="Terminate"/>).</summary>
        private int inflightReleased;
        private volatile int inflightCount;
        private ClusterTiming timing;
        // ---- link thread only
        private readonly Dictionary<ulong, RpcCall> inflight = new Dictionary<ulong, RpcCall>();
        private readonly List<RpcCall> scratch = new List<RpcCall>();
        private IRpcLink link;
        private ulong lastId;
        private long resolveCount;
        private long violations;
        private long unexpected;

        /// <summary>Wakes the link thread (new work was queued). Set by the owner.</summary>
        internal Action OnWork;
        /// <summary>The hub broke a rule of the protocol (an answer that contradicts the request): the owner closes the link.</summary>
        internal Action<string> OnViolation;

        internal RpcClient(NodeOptions options, LinkRole role, IMonotonicClock clock, SMLog log, LogLimiter limiter, IMetrics metrics)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            this.role = role;
            this.clock = clock ?? StopwatchMonotonicClock.Instance;
            policy = options.SectionPolicy;
            this.log = log ?? new SMLog(null, "node.rpc");
            this.limiter = limiter ?? new LogLimiter();
            this.metrics = new RpcMetrics(metrics ?? NullMetrics.Instance);
            timing = options.Timing.Clone();
            for (int i = 0; i < queues.Length; i++)
                queues[i] = new LinkedList<RpcCall>();
        }

        /// <summary>The timing in force (the announced one after a Welcome). Read on any thread.</summary>
        internal ClusterTiming Timing
        {
            get { lock (gate) return timing; }
            set { lock (gate) timing = value ?? timing; }
        }

        public IMonotonicClock Clock => clock;

        public bool IsTerminated => Volatile.Read(ref terminated) != 0;

        /// <summary>Requests waiting for the link.</summary>
        public int QueuedCount
        {
            get { lock (gate) return queuedCount; }
        }

        public long QueuedBytes
        {
            get { lock (gate) return queuedBytes; }
        }

        /// <summary>Requests sent whose answer (or fate) is not known yet (including those whose caller gave up).</summary>
        public int InFlightCount => inflightCount;

        /// <summary>Answers that contradicted the request they claimed to answer (a hostile or broken hub).</summary>
        public long Violations => Interlocked.Read(ref violations);

        /// <summary>Answers for a request the node does not know (late, duplicated, invented).</summary>
        public long Unexpected => Interlocked.Read(ref unexpected);

        /// <summary>ResolveRequest messages sent.</summary>
        public long Resolves => Interlocked.Read(ref resolveCount);

        /// <summary>The highest request id whose fate is settled and below which nothing is unsettled (what a heartbeat and a request report to the hub, so that it may forget those results). Link thread.</summary>
        internal ulong AckedUpTo()
        {
            ulong lowest = 0;
            foreach (ulong id in inflight.Keys)
                if (lowest == 0 || id < lowest)
                    lowest = id;
            return lowest == 0 ? lastId : lowest - 1;
        }

        /// <summary>The most recent request id issued (0 = none). Link thread.</summary>
        internal ulong LastRequestId => lastId;

        // =============================================================== callers (any thread)
        /// <summary>
        /// Queues a request. The caller's patience is <paramref name="budgetMs"/> on the monotonic clock: a request that is still queued when it runs out is cancelled and NEVER sent; one that was sent is left to be resolved in the background.
        /// <paramref name="fireAndForget"/>: nobody waits (a report): the request is dropped if it cannot be sent within the budget, resolved in the background otherwise.
        /// </summary>
        internal RpcCall Begin(RpcBody body, int budgetMs, RpcReconcileContext reconcile = null, bool fireAndForget = false)
        {
            if (body == null)
                throw new ArgumentNullException(nameof(body));
            long now = clock.NowMs;
            int estimate = Estimate(body);
            var call = new RpcCall(body, now, now + Math.Max(1, budgetMs), estimate, reconcile, false) { fireAndForget = fireAndForget };
            if (fireAndForget)
            {
                call.abandoned = 1;
                call.abandonedAtMs = now;
            }
            if (Volatile.Read(ref terminated) != 0)
            {
                FinishNeverSent(call, RpcNeverSent.Terminated);
                return call;
            }
            if (!LinkAcl.Accepts(role, body.Op))
            {
                FinishNeverSent(call, RpcNeverSent.Role);
                return call;
            }
            bool full = false;
            bool dead = false;
            lock (gate)
            {
                // the flag is read INSIDE the lock that StopAccepting drains the queues under: a request is either queued before the drain (and the drain ends it) or sees the flag here; it can never sit in a queue nobody will ever look at
                if (Volatile.Read(ref terminated) != 0)
                    dead = true;
                else
                {
                    full = queuedCount >= options.MaxQueuedCalls || queuedBytes + estimate > options.MaxQueuedCallBytes;
                    if (!full)
                    {
                        call.counted = true;
                        queuedCount++;
                        queuedBytes += estimate;
                        queues[(int)call.Class].AddLast(call);
                    }
                }
            }
            if (dead)
            {
                FinishNeverSent(call, RpcNeverSent.Terminated);
                return call;
            }
            if (full)
            {
                FinishNeverSent(call, RpcNeverSent.Backpressure);
                return call;
            }
            OnWork?.Invoke();
            return call;
        }

        /// <summary>Begin and wait: blocks the calling thread until the request ends or the budget does. NEVER call it from Unity's main thread.</summary>
        internal RpcCallResult Execute(RpcBody body, int budgetMs, RpcReconcileContext reconcile = null)
        {
            RpcCall call = Begin(body, budgetMs, reconcile);
            return Wait(call);
        }

        /// <summary>
        /// Waits for the call. When its patience (the monotonic clock) is over: a call that was never sent is cancelled (<see cref="RpcCallEnd.NeverSent"/>: it can never run), one that was sent is ABANDONED
        /// (<see cref="RpcCallEnd.Unknown"/>: it may have run; the machine keeps resolving it in the background, so that the hub can forget the result and nothing runs unseen).
        /// </summary>
        internal RpcCallResult Wait(RpcCall call)
        {
            while (true)
            {
                if (call.DoneEvent.IsSet)
                    return call.Result;
                long remaining = call.PatienceEndMs - clock.NowMs;
                if (remaining <= 0)
                    break;
                call.DoneEvent.Wait((int)Math.Min(remaining, WaitSliceMs));
            }
            if (Interlocked.CompareExchange(ref call.state, RpcCall.StateCancelled, RpcCall.StateQueued) == RpcCall.StateQueued)
            {
                Uncount(call);
                var cancelled = new RpcCallResult { End = RpcCallEnd.NeverSent, NeverSent = RpcNeverSent.LinkDown, ElapsedMs = clock.NowMs - call.SubmittedMs };
                call.Result = cancelled;
                call.DoneEvent.Set();
                metrics.Count(call.Op, "never_sent");
                return cancelled;
            }
            if (Interlocked.CompareExchange(ref call.abandoned, 1, 0) == 0)
                call.abandonedAtMs = clock.NowMs;
            if (call.DoneEvent.IsSet)
                return call.Result;
            // (not counted here: the abandoned call is still followed in the background and counted ONCE when it ends, by its real result or as unknown when it is forgotten)
            return new RpcCallResult { End = RpcCallEnd.Unknown, SentMs = call.FirstSentMs, ElapsedMs = clock.NowMs - call.SubmittedMs, Attempts = call.Attempts };
        }

        private void Uncount(RpcCall call)
        {
            lock (gate)
            {
                if (call.counted)
                {
                    call.counted = false;
                    queuedCount--;
                    queuedBytes -= call.EstimatedBytes;
                }
            }
        }

        /// <summary>A cheap estimate of the memory a queued request holds (its text), for the queue's byte bound.</summary>
        internal static int Estimate(RpcBody body)
        {
            long n = 320;
            var save = body as RpcSave;
            if (save != null)
                n += ModelCodec.SetBytes(save.Set);
            var release = body as RpcRelease;
            if (release != null && release.FinalSet != null)
                n += ModelCodec.SetBytes(release.FinalSet);
            var begin = body as RpcBeginTransfer;
            if (begin != null)
                n += ModelCodec.SetBytes(begin.FinalSet);
            var many = body as RpcSaveMany;
            if (many != null)
                foreach (LinkSaveItem i in many.Items)
                    n += 320 + ModelCodec.SetBytes(i.Set);
            return (int)Math.Min(int.MaxValue / 2, n);
        }

        // =============================================================== the link thread
        /// <summary>A link was established (the node report has already been queued by the owner: the hub gates every request on it). Requests that were in flight on the previous link are asked about, then the queue is sent. Link thread.</summary>
        internal void Attach(IRpcLink newLink)
        {
            link = newLink;
            foreach (RpcCall c in inflight.Values)
                c.NeedsResolve = true;
            Tick();
        }

        /// <summary>The link is gone. What was in flight stays in flight: its fate is asked after the next link comes up. Link thread.</summary>
        internal void Detach()
        {
            link = null;
            foreach (RpcCall c in inflight.Values)
                c.NeedsResolve = true;
        }

        /// <summary>The node is fenced or stopping: nothing is sent again. Queued requests end <see cref="RpcCallEnd.NeverSent"/>, requests in flight end <see cref="RpcCallEnd.Unknown"/>. Link thread (or the disposer once the link thread is gone).</summary>
        internal void Terminate()
        {
            StopAccepting();
            if (Interlocked.Exchange(ref inflightReleased, 1) != 0)
                return;
            link = null;
            scratch.Clear();
            scratch.AddRange(inflight.Values);
            inflight.Clear();
            inflightCount = 0;
            foreach (RpcCall c in scratch)
                CompleteUnknown(c);
            scratch.Clear();
        }

        /// <summary>
        /// The half of <see cref="Terminate"/> that is safe from ANY thread: nothing new is accepted and every request still waiting for the link ends <see cref="RpcCallEnd.NeverSent"/> at once (the callers wake up). The requests in flight belong to the link thread,
        /// which ends them (<see cref="RpcCallEnd.Unknown"/>) in <see cref="Terminate"/> when it leaves its loop.
        /// </summary>
        internal void StopAccepting()
        {
            if (Interlocked.Exchange(ref terminated, 1) != 0)
                return;
            var queued = new List<RpcCall>();
            lock (gate)
            {
                for (int i = 0; i < queues.Length; i++)
                {
                    foreach (RpcCall c in queues[i])
                        queued.Add(c);
                    queues[i].Clear();
                }
                queuedCount = 0;
                queuedBytes = 0;
                foreach (RpcCall c in queued)
                    c.counted = false;
            }
            foreach (RpcCall c in queued)
                if (Interlocked.CompareExchange(ref c.state, RpcCall.StateDone, RpcCall.StateQueued) == RpcCall.StateQueued)
                    FinishNeverSent(c, RpcNeverSent.Terminated);
        }

        /// <summary>Timers and the queue: resolves that are due, requests that can be sent, calls whose patience ran out. Link thread; call it often (every few milliseconds).</summary>
        internal void Tick()
        {
            if (Volatile.Read(ref terminated) != 0)
                return;
            long now = clock.NowMs;
            ExpireQueued(now);
            ExpireInFlight(now);
            IRpcLink l = link;
            if (l == null || !l.IsOpen)
                return;
            SendResolves(l, now);
            SendQueued(l);
        }

        private void ExpireQueued(long now)
        {
            List<RpcCall> expired = null;
            lock (gate)
            {
                for (int i = 0; i < queues.Length; i++)
                {
                    LinkedListNode<RpcCall> n = queues[i].First;
                    while (n != null)
                    {
                        LinkedListNode<RpcCall> next = n.Next;
                        RpcCall c = n.Value;
                        int s = Volatile.Read(ref c.state);
                        if (s == RpcCall.StateCancelled || s == RpcCall.StateDone)
                        {
                            queues[i].Remove(n);
                            if (c.counted)
                            {
                                c.counted = false;
                                queuedCount--;
                                queuedBytes -= c.EstimatedBytes;
                            }
                        }
                        else if (now >= c.PatienceEndMs && (c.IsAbandoned || c.fireAndForget || c.Parent != null))
                        {
                            queues[i].Remove(n);
                            if (c.counted)
                            {
                                c.counted = false;
                                queuedCount--;
                                queuedBytes -= c.EstimatedBytes;
                            }
                            (expired ?? (expired = new List<RpcCall>())).Add(c);
                        }
                        n = next;
                    }
                }
            }
            if (expired != null)
                foreach (RpcCall c in expired)
                    if (Interlocked.CompareExchange(ref c.state, RpcCall.StateDone, RpcCall.StateQueued) == RpcCall.StateQueued)
                        FinishNeverSent(c, RpcNeverSent.LinkDown);
        }

        private void ExpireInFlight(long now)
        {
            ClusterTiming t = Timing;
            long ttl = options.OrphanTtlMs > 0 ? options.OrphanTtlMs : t.LeaseMs;
            scratch.Clear();
            int orphans = 0;
            foreach (RpcCall c in inflight.Values)
            {
                if (!c.IsAbandoned && now >= c.PatienceEndMs && Interlocked.CompareExchange(ref c.abandoned, 1, 0) == 0)
                    c.abandonedAtMs = now;
                if (c.IsAbandoned)
                {
                    orphans++;
                    if (now - c.abandonedAtMs >= ttl)
                        scratch.Add(c);
                }
            }
            if (orphans - scratch.Count > options.MaxOrphans)
            {
                // too many unresolved orphans (a hub that never answers): forget the oldest ones; the session layer reconciles by reading
                var all = new List<RpcCall>();
                foreach (RpcCall c in inflight.Values)
                    if (c.IsAbandoned && !scratch.Contains(c))
                        all.Add(c);
                all.Sort((a, b) => a.abandonedAtMs.CompareTo(b.abandonedAtMs));
                int excess = all.Count - options.MaxOrphans;
                for (int i = 0; i < excess; i++)
                    scratch.Add(all[i]);
            }
            foreach (RpcCall c in scratch)
            {
                inflight.Remove(c.RequestId);
                metrics.Orphan("forgotten");
                CompleteUnknown(c);
            }
            scratch.Clear();
            inflightCount = inflight.Count;
        }

        private void SendResolves(IRpcLink l, long now)
        {
            ClusterTiming t = Timing;
            scratch.Clear();
            foreach (RpcCall c in inflight.Values)
                if (c.NeedsResolve || now >= c.NextResolveMs)
                    scratch.Add(c);
            if (scratch.Count == 0)
                return;
            scratch.Sort((a, b) => a.RequestId.CompareTo(b.RequestId));
            int sent = 0;
            foreach (RpcCall c in scratch)
            {
                if (sent >= MaxResolvesPerTick)
                    break;
                var message = new LinkResolveRequest(c.RequestId, c.Op);
                byte[] bytes = LinkCodec.Encode(message);
                var priority = (LinkPriority)(byte)message.TrafficClass;
                if (!l.HasRoom(priority, bytes.Length))
                    break;
                EnqueueResult r = l.Send(bytes, priority);
                if (r != EnqueueResult.Queued)
                    break;
                c.NeedsResolve = false;
                c.NextResolveMs = now + t.RpcMs;
                sent++;
                Interlocked.Increment(ref resolveCount);
            }
            scratch.Clear();
        }

        private void SendQueued(IRpcLink l)
        {
            while (inflight.Count < options.MaxInFlight)
            {
                RpcCall c = DequeueNext();
                if (c == null)
                    return;
                if (!TrySend(l, c))
                    return;
            }
        }

        private RpcCall DequeueNext()
        {
            lock (gate)
            {
                for (int i = 0; i < queues.Length; i++)
                {
                    LinkedList<RpcCall> q = queues[i];
                    while (q.Count > 0)
                    {
                        RpcCall c = q.First.Value;
                        q.RemoveFirst();
                        bool claimed = Interlocked.CompareExchange(ref c.state, RpcCall.StateSending, RpcCall.StateQueued) == RpcCall.StateQueued;
                        if (c.counted)
                        {
                            c.counted = false;
                            queuedCount--;
                            queuedBytes -= c.EstimatedBytes;
                        }
                        if (!claimed)
                            continue; // cancelled by its caller meanwhile
                        return c;
                    }
                }
            }
            return null;
        }

        private void Requeue(RpcCall c, bool front)
        {
            Interlocked.Exchange(ref c.state, RpcCall.StateQueued);
            lock (gate)
            {
                if (Volatile.Read(ref terminated) != 0)
                    return;
                if (!c.counted)
                {
                    c.counted = true;
                    queuedCount++;
                    queuedBytes += c.EstimatedBytes;
                }
                if (front)
                    queues[(int)c.Class].AddFirst(c);
                else
                    queues[(int)c.Class].AddLast(c);
            }
            if (Volatile.Read(ref terminated) != 0)
            {
                if (Interlocked.CompareExchange(ref c.state, RpcCall.StateDone, RpcCall.StateQueued) == RpcCall.StateQueued)
                    FinishNeverSent(c, RpcNeverSent.Terminated);
            }
        }

        /// <summary>Sends one dequeued call. False = stop sending for now (the link has no room or is closing; the call is back at the front of its queue).</summary>
        private bool TrySend(IRpcLink l, RpcCall c)
        {
            long now = clock.NowMs;
            if (c.IsAbandoned && c.Parent == null && !c.fireAndForget)
            {
                // the caller gave up before it was sent (and could not cancel because it raced with this dequeue): it never goes out
                FinishNeverSent(c, RpcNeverSent.LinkDown);
                return true;
            }
            ClusterTiming t = Timing;
            ulong id = lastId + 1;
            long left = c.PatienceEndMs - now;
            long deadline = Math.Max(1, Math.Min(Math.Min((long)ClusterLimits.MaxRequestDeadlineMs, t.RequestDeadlineMs), left > 0 ? left : 1));
            byte[] bytes;
            var priority = (LinkPriority)(byte)c.Class;
            try
            {
                ulong acked = AckedUpToFor(id);
                var request = new LinkRequest(id, (uint)deadline, acked, c.Body);
                bytes = LinkCodec.Encode(request);
            }
            catch (ProtocolException)
            {
                FinishNeverSent(c, RpcNeverSent.TooLarge);
                return true;
            }
            if (!l.HasRoom(priority, bytes.Length))
            {
                Requeue(c, true);
                return false;
            }
            long sentAt = clock.NowMs;
            EnqueueResult r = l.Send(bytes, priority);
            if (r == EnqueueResult.Queued)
            {
                lastId = id;
                c.RequestId = id;
                c.SentMs = sentAt;
                if (c.Attempts == 0)
                    c.FirstSentMs = sentAt;
                c.Attempts++;
                c.NextResolveMs = sentAt + t.RpcMs;
                c.NeedsResolve = false;
                c.Parked = false;
                Volatile.Write(ref c.state, RpcCall.StateSent);
                inflight[id] = c;
                inflightCount = inflight.Count;
                return true;
            }
            if (r == EnqueueResult.TooLarge || r == EnqueueResult.Invalid)
            {
                lastId = id;
                FinishNeverSent(c, r == EnqueueResult.TooLarge ? RpcNeverSent.TooLarge : RpcNeverSent.Invalid);
                return true;
            }
            // Closed or QueueFull: it did not go out; keep it for the next link
            Requeue(c, true);
            return false;
        }

        private ulong AckedUpToFor(ulong nextId)
        {
            ulong a = AckedUpTo();
            return a >= nextId ? nextId - 1 : a;
        }

        // =============================================================== answers
        /// <summary>The hub answered a request. Link thread.</summary>
        internal void OnResponse(LinkResponse r)
        {
            if (!inflight.TryGetValue(r.RequestId, out RpcCall c))
            {
                Interlocked.Increment(ref unexpected);
                metrics.Unexpected("response");
                return;
            }
            if (r.Op != c.Op)
            {
                Violation("an answer for another operation than the request");
                return;
            }
            switch (r.Outcome)
            {
                case RpcOutcome.Executed:
                    inflight.Remove(r.RequestId);
                    inflightCount = inflight.Count;
                    CompleteExecuted(c, r, false);
                    break;
                case RpcOutcome.InFlight:
                    c.NextResolveMs = clock.NowMs + InFlightRetryMs;
                    break;
                case RpcOutcome.NotExecuted:
                    inflight.Remove(r.RequestId);
                    inflightCount = inflight.Count;
                    NotExecuted(c);
                    break;
                default:
                    inflight.Remove(r.RequestId);
                    inflightCount = inflight.Count;
                    CompleteNotRun(c, r.Outcome, r.Refuse);
                    break;
            }
        }

        /// <summary>The hub said what became of a request it was asked about. Link thread.</summary>
        internal void OnResolved(LinkResolved r)
        {
            if (!inflight.TryGetValue(r.RequestId, out RpcCall c))
            {
                Interlocked.Increment(ref unexpected);
                metrics.Unexpected("resolved");
                return;
            }
            metrics.Resolve(r.State);
            switch (r.State)
            {
                case ResolveState.Executed:
                    if (r.Result.Op != c.Op)
                    {
                        Violation("a stored answer for another operation than the request");
                        return;
                    }
                    inflight.Remove(r.RequestId);
                    inflightCount = inflight.Count;
                    CompleteExecuted(c, r.Result, false);
                    break;
                case ResolveState.NotExecuted:
                    inflight.Remove(r.RequestId);
                    inflightCount = inflight.Count;
                    NotExecuted(c);
                    break;
                case ResolveState.InFlight:
                    c.NextResolveMs = clock.NowMs + InFlightRetryMs;
                    break;
                default:
                    inflight.Remove(r.RequestId);
                    inflightCount = inflight.Count;
                    Unknown(c);
                    break;
            }
        }

        private void Violation(string what)
        {
            Interlocked.Increment(ref violations);
            metrics.Unexpected("violation");
            log.Security("the hub broke the request protocol", "what", what);
            Action<string> v = OnViolation;
            if (v != null)
                v(what);
        }

        private bool Patient(RpcCall c) => !c.IsAbandoned && clock.NowMs < c.PatienceEndMs && c.Attempts < MaxAttempts;

        /// <summary>The hub never ran the request and (tombstoned) never will: if the caller is still waiting, it is a NEW request.</summary>
        private void NotExecuted(RpcCall c)
        {
            if (Patient(c) && Volatile.Read(ref terminated) == 0)
            {
                Requeue(c, true);
                return;
            }
            if (c.IsAbandoned)
            {
                Finish(c, new RpcCallResult { End = RpcCallEnd.NotRun, NotRunOutcome = RpcOutcome.NotExecuted });
                return;
            }
            CompleteNotRun(c, RpcOutcome.NotExecuted, RefuseReason.None);
        }

        /// <summary>The hub has no memory of the request (it restarted): the operation decides.</summary>
        private void Unknown(RpcCall c)
        {
            if (c.IsAbandoned)
            {
                Finish(c, new RpcCallResult { End = RpcCallEnd.Unknown, SentMs = c.FirstSentMs });
                return;
            }
            RpcOpInfo info = RpcOps.Get(c.Op);
            if (info.Idempotent)
            {
                // a blind repeat is safe (the database or the hub gives the same answer): a new request, if there is patience and attempts left
                if (Patient(c) && Volatile.Read(ref terminated) == 0)
                {
                    Requeue(c, true);
                    return;
                }
                CompleteUnknown(c);
                return;
            }
            bool reconcilable = (c.Op == RpcOp.Save || c.Op == RpcOp.Release || c.Op == RpcOp.BeginTransfer) && c.Context != null;
            if (!reconcilable || !Patient(c) || Volatile.Read(ref terminated) != 0)
            {
                CompleteUnknown(c);
                return;
            }
            StartReconcile(c);
        }

        private void StartReconcile(RpcCall parent)
        {
            string characterId = parent.Body.LaneKey;
            var child = new RpcCall(new RpcGetCharacterHeader(characterId), clock.NowMs, parent.PatienceEndMs, 320, null, true) { Parent = parent };
            parent.Parked = true;
            lock (gate)
            {
                child.counted = true;
                queuedCount++;
                queuedBytes += child.EstimatedBytes;
                queues[(int)child.Class].AddFirst(child);
            }
            metrics.Reconcile("started");
        }

        /// <summary>The reconcile read ended. Link thread.</summary>
        private void OnReconcileRead(RpcCall parent, RpcCallResult read)
        {
            parent.Parked = false;
            if (parent.IsAbandoned || Volatile.Read(ref terminated) != 0)
            {
                Finish(parent, new RpcCallResult { End = RpcCallEnd.Unknown, SentMs = parent.FirstSentMs });
                return;
            }
            LinkCharacter header = null;
            bool readable = false;
            if (read.End == RpcCallEnd.Executed)
            {
                if (read.Response.Status == DbStatus.Ok)
                {
                    var body = read.Response.Body as RpcHeaderResult;
                    if (body != null)
                    {
                        header = body.Header;
                        readable = true;
                    }
                }
                else if (read.Response.Status == DbStatus.NotFound)
                    readable = true;
            }
            else if (read.End == RpcCallEnd.NotRun && read.NotRunOutcome == RpcOutcome.Refused && read.Refuse == RefuseReason.NotHeld)
                readable = true;
            if (!readable)
            {
                metrics.Reconcile("unreadable");
                CompleteUnknown(parent);
                return;
            }
            RpcReconcileContext ctx = parent.Context;
            ReconcileVerdict v;
            ulong id = parent.RequestId == 0 ? 1 : parent.RequestId;
            switch (parent.Op)
            {
                case RpcOp.Save:
                    v = RpcReconcile.ForSave(id, ((RpcSave)parent.Body).Item, header, ctx.ServerId, ctx.Generation, ctx.IsOurNonce);
                    break;
                case RpcOp.Release:
                    v = RpcReconcile.ForRelease(id, (RpcRelease)parent.Body, header, ctx.ServerId, ctx.Generation);
                    break;
                default:
                    v = RpcReconcile.ForBegin(id, (RpcBeginTransfer)parent.Body, header, ctx.ServerId, ctx.Generation, ctx.IsOurNonce);
                    break;
            }
            metrics.Reconcile(v.Kind.ToString().ToLowerInvariant());
            switch (v.Kind)
            {
                case ReconcileKind.Landed:
                    CompleteExecuted(parent, v.Synthesized, true);
                    break;
                case ReconcileKind.NotLanded:
                    if (Patient(parent))
                        Requeue(parent, true);
                    else
                        CompleteUnknown(parent);
                    break;
                case ReconcileKind.Gone:
                    CompleteExecuted(parent, LinkResponse.Executed(id, parent.Op, DbStatus.Fenced, null), true);
                    break;
                case ReconcileKind.Frozen:
                    CompleteExecuted(parent, LinkResponse.Executed(id, parent.Op, DbStatus.Frozen, null), true);
                    break;
                case ReconcileKind.Conflict:
                    CompleteExecuted(parent, LinkResponse.Executed(id, parent.Op, DbStatus.Conflict, null), true);
                    break;
                default:
                    {
                        RpcCallResult r = MakeExecuted(parent, LinkResponse.Executed(id, parent.Op, DbStatus.Conflict, null), true);
                        r.CorruptionDetail = v.Detail;
                        Finish(parent, r);
                        break;
                    }
            }
        }

        // =============================================================== completion
        private RpcCallResult MakeExecuted(RpcCall c, LinkResponse r, bool reconciled)
        {
            return new RpcCallResult { End = RpcCallEnd.Executed, Response = r, SentMs = reconciled ? c.FirstSentMs : c.SentMs, Reconciled = reconciled };
        }

        private void CompleteExecuted(RpcCall c, LinkResponse r, bool reconciled) => Finish(c, MakeExecuted(c, r, reconciled));

        private void CompleteNotRun(RpcCall c, RpcOutcome outcome, RefuseReason refuse) =>
            Finish(c, new RpcCallResult { End = RpcCallEnd.NotRun, NotRunOutcome = outcome, Refuse = refuse });

        private void CompleteUnknown(RpcCall c) => Finish(c, new RpcCallResult { End = RpcCallEnd.Unknown, SentMs = c.FirstSentMs });

        private void FinishNeverSent(RpcCall c, RpcNeverSent why) => Finish(c, new RpcCallResult { End = RpcCallEnd.NeverSent, NeverSent = why });

        private void Finish(RpcCall c, RpcCallResult result)
        {
            if (Volatile.Read(ref c.state) == RpcCall.StateDone && c.DoneEvent.IsSet)
                return;
            result.Attempts = c.Attempts;
            result.ElapsedMs = clock.NowMs - c.SubmittedMs;
            c.Result = result;
            Volatile.Write(ref c.state, RpcCall.StateDone);
            if (!c.IsInternal)
                metrics.Finish(c.Op, result, result.ElapsedMs);
            c.DoneEvent.Set();
            if (c.Parent != null)
                OnReconcileRead(c.Parent, result);
        }
    }

    /// <summary>
    /// The node's request metrics: <c>sm_node_rpc_total{op,result}</c>, <c>sm_node_rpc_seconds{op}</c>, <c>sm_node_resolve_total{result}</c>, <c>sm_node_reconcile_total{result}</c>, <c>sm_node_rpc_orphans_total{result}</c>, <c>sm_node_rpc_unexpected_total{kind}</c>
    /// (label values from small fixed sets, never an id). Every metric is created at ONE call site whose name starts with a string literal, so the catalog scan (<c>TelemetryCatalogTests</c>) can check the name and its label keys; handles are cached by their label values.
    /// </summary>
    internal sealed class RpcMetrics
    {
        private readonly IMetrics metrics;
        private readonly object gate = new object();
        private readonly Dictionary<string, ICounter> counters = new Dictionary<string, ICounter>(StringComparer.Ordinal);
        private readonly Dictionary<RpcOp, IHistogram> seconds = new Dictionary<RpcOp, IHistogram>();

        public RpcMetrics(IMetrics metrics)
        {
            this.metrics = metrics;
        }

        public static string OpLabel(RpcOp op)
        {
            switch (op)
            {
                case RpcOp.AcquireLease: return "acquire_lease";
                case RpcOp.RenewLease: return "renew_lease";
                case RpcOp.Save: return "save";
                case RpcOp.Release: return "release";
                case RpcOp.SaveMany: return "save_many";
                case RpcOp.BeginTransfer: return "begin_transfer";
                case RpcOp.AcceptTransfer: return "accept_transfer";
                case RpcOp.AbortTransfer: return "abort_transfer";
                case RpcOp.GetCharacterHeader: return "get_header";
                case RpcOp.Report: return "report";
                case RpcOp.AllocateRun: return "allocate_run";
                default: return "other";
            }
        }

        public static string StatusLabel(DbStatus s)
        {
            switch (s)
            {
                case DbStatus.Ok: return "ok";
                case DbStatus.NotFound: return "not_found";
                case DbStatus.Exists: return "exists";
                case DbStatus.Invalid: return "invalid";
                case DbStatus.Held: return "held";
                case DbStatus.InTransit: return "in_transit";
                case DbStatus.Fenced: return "fenced";
                case DbStatus.Conflict: return "conflict";
                case DbStatus.Frozen: return "frozen";
                case DbStatus.Expired: return "expired";
                case DbStatus.LimitReached: return "limit_reached";
                case DbStatus.Banned: return "banned";
                case DbStatus.Unavailable: return "unavailable";
                case DbStatus.Throttled: return "throttled";
                case DbStatus.Denied: return "denied";
                case DbStatus.TooLarge: return "too_large";
                case DbStatus.PolicyViolation: return "policy_violation";
                default: return "other";
            }
        }

        private ICounter Cached(string key)
        {
            lock (gate)
                return counters.TryGetValue(key, out ICounter c) ? c : null;
        }

        private ICounter Remember(string key, ICounter c)
        {
            lock (gate)
            {
                counters[key] = c;
                return c;
            }
        }

        public void Count(RpcOp op, string result)
        {
            string key = "rpc|" + OpLabel(op) + "|" + result;
            ICounter c = Cached(key) ?? Remember(key, metrics.Counter("sm_node_rpc_total{op=\"" + OpLabel(op) + "\",result=\"" + result + "\"}", "Requests of this node to the hub, by operation and result"));
            c.Inc();
        }

        public void Finish(RpcOp op, RpcCallResult r, long elapsedMs)
        {
            string result;
            switch (r.End)
            {
                case RpcCallEnd.Executed: result = StatusLabel(r.Response.Status); break;
                case RpcCallEnd.NotRun: result = "not_run"; break;
                case RpcCallEnd.NeverSent: result = "never_sent"; break;
                default: result = "unknown"; break;
            }
            Count(op, result);
            IHistogram h;
            lock (gate)
                seconds.TryGetValue(op, out h);
            if (h == null)
            {
                h = metrics.Histogram("sm_node_rpc_seconds{op=\"" + OpLabel(op) + "\"}", "Time of a node request to the hub");
                lock (gate)
                    seconds[op] = h;
            }
            h.Observe(Math.Max(0, elapsedMs) / 1000.0);
        }

        public void Resolve(ResolveState s)
        {
            string label = s == ResolveState.Executed ? "executed" : s == ResolveState.NotExecuted ? "not_executed" : s == ResolveState.InFlight ? "in_flight" : "unknown";
            string key = "resolve|" + label;
            ICounter c = Cached(key) ?? Remember(key, metrics.Counter("sm_node_resolve_total{result=\"" + label + "\"}", "What the hub said about requests the node asked about, by verdict"));
            c.Inc();
        }

        public void Reconcile(string result)
        {
            string key = "reconcile|" + result;
            ICounter c = Cached(key) ?? Remember(key, metrics.Counter("sm_node_reconcile_total{result=\"" + result + "\"}", "Reconcile reads after a hub that forgot a write, by verdict"));
            c.Inc();
        }

        public void Orphan(string result)
        {
            string key = "orphan|" + result;
            ICounter c = Cached(key) ?? Remember(key, metrics.Counter("sm_node_rpc_orphans_total{result=\"" + result + "\"}", "Requests whose caller gave up, by how they ended"));
            c.Inc();
        }

        public void Unexpected(string kind)
        {
            string key = "unexpected|" + kind;
            ICounter c = Cached(key) ?? Remember(key, metrics.Counter("sm_node_rpc_unexpected_total{kind=\"" + kind + "\"}", "Answers that contradicted or did not match a request"));
            c.Inc();
        }
    }
}
#endif
