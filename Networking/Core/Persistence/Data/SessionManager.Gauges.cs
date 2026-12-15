using System;
using System.Diagnostics;

namespace GameNet.Persistence
{
    /// <summary>What the operator wants to see of the session layer at one moment (a snapshot: the numbers may be a few jobs old when a pool is working).</summary>
    public struct SessionGauges
    {
        public int Active;
        public int InTransit;
        public int Parked;
        public int Closing;
        public int Lost;
        /// <summary>Sessions whose value move is in escrow (its commit's outcome is not known yet: nothing of the game may be written for them).</summary>
        public int InEscrow;
        /// <summary>Sessions of a trade whose atomic commit is not stored yet.</summary>
        public int UnsettledGroups;
        /// <summary>Sessions with a write that was sent and not answered.</summary>
        public int UnansweredWrites;
        /// <summary>Jobs waiting in the characters' mailboxes (saves, renewals, closes), and in the pool's queues.</summary>
        public int CellJobs;
        public int PoolQueue;
        public int PoolBlockingQueue;
        /// <summary>Events (SaveCompleted, SessionLost, value-move continuations...) waiting for the main thread's pump.</summary>
        public int EventsQueued;
        public bool Pooled;

        public int Total => Active + InTransit + Parked + Closing + Lost;
    }

    public sealed partial class SessionManager
    {
        /// <summary>TEST SEAM (internal: only the test assemblies see it): queues an event exactly as the session layer queues its own.</summary>
        internal void PostEvent(Action action) => Emit(action);

        /// <summary>Events waiting to be raised by <see cref="RaiseEvents()"/> / <see cref="Pump"/>.</summary>
        public int PendingEvents
        {
            get
            {
                lock (eventGate)
                    return events.Count;
            }
        }

        /// <summary>
        /// Raises queued events on the calling thread for at most <paramref name="budgetMs"/> milliseconds (and at least one event when any is waiting), so a main thread that pumps EVERY frame never spends a frame on a long queue: whatever is left
        /// waits for the next call. Returns how many events are still queued. Same rules as <see cref="RaiseEvents()"/> (an event that throws is counted and the rest go on; a call made from inside an event does nothing).
        /// </summary>
        public int RaiseEvents(long budgetMs)
        {
            if (flushing)
                return PendingEvents;
            lock (eventGate)
            {
                if (events.Count == 0)
                    return 0; // the common case (every frame): nothing is allocated for it
            }
            var watch = Stopwatch.StartNew();
            flushing = true;
            try
            {
                for (int guard = 0; guard < 100_000; guard++)
                {
                    Action next;
                    lock (eventGate)
                    {
                        if (events.Count == 0)
                            return 0;
                        if (guard > 0 && watch.ElapsedMilliseconds >= budgetMs)
                            return events.Count;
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
            return PendingEvents;
        }

        /// <summary>Counts what the sessions are doing now (cheap: one pass over the sessions; takes no cell).</summary>
        public SessionGauges Gauges()
        {
            var g = new SessionGauges { Pooled = !Inline };
            foreach (LiveCharacter s in Sessions())
            {
                switch (s.State)
                {
                    case SessionState.Active:
                        g.Active++;
                        break;
                    case SessionState.InTransit:
                        g.InTransit++;
                        break;
                    case SessionState.Parked:
                        g.Parked++;
                        break;
                    case SessionState.Closing:
                        g.Closing++;
                        break;
                    case SessionState.Lost:
                        g.Lost++;
                        break;
                }
                if (s.EscrowMoveId != null)
                    g.InEscrow++;
                if (s.Group != null)
                    g.UnsettledGroups++;
                if (s.PendingNonce != null)
                    g.UnansweredWrites++;
                SessionCell cell = s.Cell;
                if (cell != null)
                    g.CellJobs += cell.Pending;
            }
            if (exec is PooledSessionExecutor pool)
            {
                g.PoolQueue = pool.Pending;
                g.PoolBlockingQueue = pool.BlockingPending;
            }
            g.EventsQueued = PendingEvents;
            return g;
        }
    }
}
