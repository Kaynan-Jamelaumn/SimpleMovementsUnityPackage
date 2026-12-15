using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using GameNet.Cluster;

namespace GameNet.Hub
{
    /// <summary>One unit of work for a worker: a node's request, or a piece of the hub's own work for a node (a report to reconcile, a run notice to check).</summary>
    internal sealed class WorkItem
    {
        public NodeSession Session;
        public RequestLedger Ledger;
        /// <summary>The request (null for a system item).</summary>
        public LinkRequest Request;
        /// <summary>The system work (null for a request).</summary>
        public Action<NodeSession> System;
        public ulong RequestId;
        public long ArrivedMs;
        /// <summary>RELATIVE (how long the hub may still START it).</summary>
        public long DeadlineMs;
        /// <summary>0 renew/accept/abort, 1 save/release/begin, 2 acquire/read/allocate, 3 report/system.</summary>
        public int Class;
        public int WireBytes;
        public long Seq;
        /// <summary>The characters' lanes it runs on (empty: no lane). More than one: a barrier across all of them.</summary>
        public string[] Lanes = new string[0];
        public int Arrived;
        public long StartedWatch;
        /// <summary>The moment (the PACE clock: the real monotonic one, see <see cref="NodeBudgets"/>) before which no worker may take it: a request that is within its node's budget but ahead of its pace is HELD, not refused. 0 = no hold.</summary>
        public long NotBeforeMs;

        public bool IsBarrier => Lanes.Length > 1;
    }

    /// <summary>
    /// The queues of the database service. <b>Per node</b>: each link has its own bounded queue and the workers serve links round robin within a priority class (a node that floods cannot starve the others). <b>Priority classes</b>: renew, accept and abort first, then saves,
    /// then logins and reads, then reports and system work; a waiting item moves up one class per <c>agingStepMs</c> (nothing starves). <b>Lanes</b>: the items of one character of one link run ONE AT A TIME in the order they arrived; different characters run in parallel.
    /// <b>Barrier</b>: an item that names several characters (a trade) waits until it is at the head of every one of their lanes, takes all of them, runs, and gives them back: no other item of those characters can run in between.
    /// Lanes are per LINK on purpose: a hostile node that queues a thousand requests for a character it does not hold delays only itself.
    /// Closing a link (<see cref="DiscardQueued"/>) hands back everything that has not started, for the caller to tombstone.
    /// </summary>
    internal sealed class WorkScheduler
    {
        private sealed class Lane
        {
            public readonly Queue<WorkItem> Items = new Queue<WorkItem>();
            public bool Running;
        }

        private sealed class SessionQueue
        {
            public NodeSession Session;
            public readonly Dictionary<string, Lane> Lanes = new Dictionary<string, Lane>(StringComparer.Ordinal);
            public readonly List<WorkItem> Ready = new List<WorkItem>();
            public long LastServed;
            public bool Closed;
        }

        private readonly object gate = new object();
        private readonly Dictionary<ulong, SessionQueue> queues = new Dictionary<ulong, SessionQueue>();
        private readonly long agingStepMs;
        private readonly Func<long> nowMs;
        private readonly Func<long> paceNowMs;
        private long seq;
        private long served;
        private int queued;
        private bool stopped;

        public WorkScheduler(long agingStepMs, Func<long> nowMs, Func<long> paceNowMs = null)
        {
            this.agingStepMs = Math.Max(1, agingStepMs);
            this.nowMs = nowMs;
            this.paceNowMs = paceNowMs ?? nowMs;
        }

        /// <summary>Items waiting to start (all links).</summary>
        public int Queued => Volatile.Read(ref queued);

        /// <summary>Link queues and lanes the scheduler still tracks (a test reads it: an idle scheduler must hold none, whatever lane keys a node invented).</summary>
        internal int TrackedState
        {
            get
            {
                lock (gate)
                {
                    int n = queues.Count;
                    foreach (SessionQueue sq in queues.Values)
                        n += sq.Lanes.Count + sq.Ready.Count;
                    return n;
                }
            }
        }

        public void Wake()
        {
            lock (gate)
                Monitor.PulseAll(gate);
        }

        public void Stop()
        {
            lock (gate)
            {
                stopped = true;
                Monitor.PulseAll(gate);
            }
        }

        /// <summary>Queues an item. False when the link is closed or the scheduler stopped (nothing was queued).</summary>
        public bool Enqueue(WorkItem it)
        {
            lock (gate)
            {
                if (stopped || it.Session.Closed)
                    return false;
                if (!queues.TryGetValue(it.Session.Id, out SessionQueue sq))
                {
                    sq = new SessionQueue { Session = it.Session };
                    queues[it.Session.Id] = sq;
                }
                else if (sq.Closed)
                    return false;
                it.Seq = ++seq;
                queued++;
                if (it.Lanes.Length == 0)
                    sq.Ready.Add(it);
                else if (it.Lanes.Length == 1)
                {
                    Lane l = LaneOf(sq, it.Lanes[0]);
                    l.Items.Enqueue(it);
                    if (!l.Running && l.Items.Count == 1)
                        sq.Ready.Add(it);
                }
                else
                {
                    foreach (string key in it.Lanes)
                        LaneOf(sq, key).Items.Enqueue(it);
                    foreach (string key in it.Lanes)
                    {
                        Lane l = sq.Lanes[key];
                        if (!l.Running && ReferenceEquals(l.Items.Peek(), it))
                            it.Arrived++;
                    }
                    TryStartBarrier(sq, it);
                }
                Monitor.Pulse(gate);
                return true;
            }
        }

        private static Lane LaneOf(SessionQueue sq, string key)
        {
            if (!sq.Lanes.TryGetValue(key, out Lane l))
                sq.Lanes[key] = l = new Lane();
            return l;
        }

        private static void TryStartBarrier(SessionQueue sq, WorkItem it)
        {
            if (it.Arrived != it.Lanes.Length)
                return;
            foreach (string key in it.Lanes)
                sq.Lanes[key].Running = true; // held by the barrier from now on
            sq.Ready.Add(it);
        }

        /// <summary>Waits up to <paramref name="waitMs"/> for the best item whose lane is free and whose link's gate is open; null on timeout or stop. The item is marked started: call <see cref="Finish"/> when it is done.</summary>
        public WorkItem Take(int waitMs)
        {
            var watch = Stopwatch.StartNew();
            lock (gate)
            {
                while (true)
                {
                    if (stopped)
                        return null;
                    WorkItem it = PickLocked();
                    if (it != null)
                        return it;
                    long left = waitMs - watch.ElapsedMilliseconds;
                    if (left <= 0)
                        return null;
                    Monitor.Wait(gate, (int)Math.Min(left, 100));
                }
            }
        }

        private WorkItem PickLocked()
        {
            long now = nowMs();
            long pace = paceNowMs();
            WorkItem best = null;
            SessionQueue bestQueue = null;
            int bestClass = int.MaxValue;
            long bestServed = long.MaxValue;
            foreach (SessionQueue sq in queues.Values)
            {
                if (sq.Closed || sq.Ready.Count == 0 || !sq.Session.GateOpen)
                    continue;
                foreach (WorkItem it in sq.Ready)
                {
                    if (it.NotBeforeMs > pace)
                        continue; // ahead of its node's pace: it waits for its turn (the worker looks again within 100 ms)
                    if (!NodeLanesFree(sq, it))
                        continue; // a request of the same character is still RUNNING on another link of this node (a flap): one at a time per character, whatever link it came from
                    int eff = Math.Max(0, it.Class - (int)Math.Min(100, Math.Max(0, now - it.ArrivedMs) / agingStepMs));
                    bool better = best == null || eff < bestClass || (eff == bestClass && (sq.LastServed < bestServed || (sq.LastServed == bestServed && it.Seq < best.Seq)));
                    if (better)
                    {
                        best = it;
                        bestQueue = sq;
                        bestClass = eff;
                        bestServed = sq.LastServed;
                    }
                }
            }
            if (best == null)
                return null;
            bestQueue.Ready.Remove(best);
            bestQueue.LastServed = ++served;
            queued--;
            if (best.Lanes.Length == 1)
            {
                Lane l = bestQueue.Lanes[best.Lanes[0]];
                l.Items.Dequeue(); // it is the head
                l.Running = true;
            }
            else if (best.IsBarrier)
            {
                foreach (string key in best.Lanes)
                    bestQueue.Lanes[key].Items.Dequeue();
            }
            foreach (string key in best.Lanes)
                best.Session.Record.RunningLanes.Add(key);
            return best;
        }

        /// <summary>
        /// Lanes are per LINK (a hostile node that queues a thousand requests for a character delays only itself), but ONE AT A TIME is a rule of the NODE: after a link flap the old link's request for a character may still be running (its queued
        /// requests were discarded and tombstoned), and the new link's request for the same character must not start next to it. The characters running now, on any link of the node, are kept on the node's record.
        /// </summary>
        private static bool NodeLanesFree(SessionQueue sq, WorkItem it)
        {
            if (it.Lanes.Length == 0)
                return true;
            HashSet<string> running = sq.Session.Record.RunningLanes;
            if (running.Count == 0)
                return true;
            foreach (string key in it.Lanes)
                if (running.Contains(key))
                    return false;
            return true;
        }

        /// <summary>The item is done: give its lanes back and let the next item of each lane become ready.</summary>
        public void Finish(WorkItem it)
        {
            lock (gate)
            {
                foreach (string key in it.Lanes)
                    it.Session.Record.RunningLanes.Remove(key);
                if (queues.TryGetValue(it.Session.Id, out SessionQueue sq))
                {
                    foreach (string key in it.Lanes)
                    {
                        if (!sq.Lanes.TryGetValue(key, out Lane l))
                            continue;
                        l.Running = false;
                        if (l.Items.Count == 0)
                        {
                            sq.Lanes.Remove(key);
                            continue;
                        }
                        if (sq.Closed)
                            continue;
                        WorkItem head = l.Items.Peek();
                        if (head.Lanes.Length == 1)
                            sq.Ready.Add(head);
                        else
                        {
                            head.Arrived++;
                            TryStartBarrier(sq, head);
                        }
                    }
                    if (sq.Closed && sq.Lanes.Count == 0 && sq.Ready.Count == 0)
                        queues.Remove(it.Session.Id);
                }
                Monitor.Pulse(gate);
            }
        }

        /// <summary>
        /// The link closed: every item that has NOT started is removed and returned (the caller tombstones the requests). Items that are running keep their lanes until they finish. The link's queue accepts nothing from now on.
        /// </summary>
        public List<WorkItem> DiscardQueued(NodeSession session)
        {
            var result = new List<WorkItem>();
            lock (gate)
            {
                if (!queues.TryGetValue(session.Id, out SessionQueue sq))
                    return result;
                sq.Closed = true;
                var seen = new HashSet<WorkItem>();
                var heldByBarrier = new HashSet<string>(StringComparer.Ordinal);
                foreach (WorkItem it in sq.Ready)
                {
                    if (it.IsBarrier)
                        foreach (string key in it.Lanes)
                            heldByBarrier.Add(key); // a barrier that had taken its lanes and not started: they are free again
                    if (seen.Add(it))
                        result.Add(it);
                }
                sq.Ready.Clear();
                var emptied = new List<string>();
                foreach (KeyValuePair<string, Lane> kv in sq.Lanes)
                {
                    Lane l = kv.Value;
                    while (l.Items.Count > 0)
                    {
                        WorkItem it = l.Items.Dequeue();
                        if (seen.Add(it))
                            result.Add(it);
                    }
                    if (!l.Running || heldByBarrier.Contains(kv.Key))
                        emptied.Add(kv.Key);
                }
                foreach (string key in emptied)
                    sq.Lanes.Remove(key);
                queued = Math.Max(0, queued - result.Count);
                if (sq.Lanes.Count == 0)
                    queues.Remove(session.Id);
            }
            return result;
        }
    }
}
