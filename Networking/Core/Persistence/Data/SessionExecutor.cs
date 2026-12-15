using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace GameNet.Persistence
{
    // The serial executor of the session layer (DESIGN2 3.6). Every LiveCharacter owns a CELL: a mailbox that is drained run-to-completion by ONE thread at a time, so everything that
    // changes the character's session state (and every database call made for it) happens one job after another and needs no lock of its own. A shared pool of dedicated, named,
    // background threads drains the cells (never the .NET ThreadPool: a game server must not have its saves wait behind somebody's web request), or - in the synchronous mode that Stage 1
    // callers and tests use - the calling thread does it inline.

    /// <summary>Where cells are drained. <see cref="Schedule"/> runs a work item now (inline), on a pool thread, or when a test says so (manual).</summary>
    public interface ISessionExecutor : IDisposable
    {
        /// <summary>The work item runs on the calling thread before <see cref="Schedule"/> returns (the synchronous mode).</summary>
        bool IsInline { get; }

        /// <summary>The work item runs only when a test asks (<see cref="ManualSessionExecutor"/>): a thread that waits for a cell may then run pending items itself.</summary>
        bool IsManual { get; }

        /// <summary>Runs <paramref name="work"/> (it never throws into the caller of the executor). The work must not wait for anything: it drains a cell.</summary>
        void Schedule(Action work);

        /// <summary>Runs <paramref name="work"/> that may WAIT (for other cells, for a database that is slow): it never runs on a thread that drains cells, so waiting cannot starve them.</summary>
        void ScheduleBlocking(Action work);

        /// <summary>Runs whatever is pending on the calling thread (a waiter in manual mode); false when nothing was pending or the executor does not allow it.</summary>
        bool RunPending();

        /// <summary>
        /// A job given to <see cref="ScheduleBlocking"/> would start now (a thread for work that waits is idle and nothing queues for it). False: every such thread is stuck in a slow call, so a caller that would then WAIT for
        /// its answer (a value move on the main thread) would only burn its whole deadline: it is refused at once instead. Inline and manual executors always say true.
        /// </summary>
        bool HasFreeBlockingThread { get; }
    }

    /// <summary>Everything runs on the calling thread, at once: the mode of Stage 1 call sites and of most tests. A cell that another thread is draining makes the caller wait for its turn.</summary>
    public sealed class InlineSessionExecutor : ISessionExecutor
    {
        public static readonly InlineSessionExecutor Instance = new InlineSessionExecutor();

        public bool IsInline => true;
        public bool IsManual => false;

        public void Schedule(Action work) => work();

        public void ScheduleBlocking(Action work) => work();

        public bool RunPending() => false;

        public bool HasFreeBlockingThread => true;

        public void Dispose() { }
    }

    /// <summary>
    /// A fixed set of dedicated background threads (named <c>sm-session-N</c>) that drain cells. The queue is unbounded in items but each item is one cell's drain (at most one per cell is ever
    /// queued), so it is bounded by the number of live characters.
    /// </summary>
    public sealed class PooledSessionExecutor : ISessionExecutor
    {
        private sealed class Lane
        {
            public readonly object Sync = new object();
            public readonly Queue<Action> Queue = new Queue<Action>();
            public readonly List<Thread> Threads = new List<Thread>();
            public bool Stopped;
            /// <summary>Items being run right now (written under <see cref="Sync"/>).</summary>
            public int Busy;
        }

        private readonly Lane cells = new Lane();
        private readonly Lane blocking = new Lane();

        /// <param name="threadCount">Threads that drain cells (they never wait).</param>
        /// <param name="blockingThreadCount">Threads for work that may wait (group jobs of trades, deadline-bound commits).</param>
        public PooledSessionExecutor(int threadCount = 2, int blockingThreadCount = 2, string namePrefix = "sm-session")
        {
            if (threadCount < 1 || threadCount > 64)
                throw new ArgumentOutOfRangeException(nameof(threadCount));
            if (blockingThreadCount < 1 || blockingThreadCount > 64)
                throw new ArgumentOutOfRangeException(nameof(blockingThreadCount));
            Start(cells, threadCount, namePrefix);
            Start(blocking, blockingThreadCount, namePrefix + "-wait");
        }

        private static void Start(Lane lane, int count, string prefix)
        {
            for (int i = 0; i < count; i++)
            {
                var t = new Thread(() => Loop(lane)) { IsBackground = true, Name = prefix + "-" + i };
                lane.Threads.Add(t);
                t.Start();
            }
        }

        public bool IsInline => false;
        public bool IsManual => false;
        public int ThreadCount => cells.Threads.Count;

        /// <summary>Work items waiting for a thread (diagnostics).</summary>
        public int Pending
        {
            get { lock (cells.Sync) return cells.Queue.Count; }
        }

        /// <summary>Work items waiting for a thread that may wait (group jobs of trades and value moves; diagnostics).</summary>
        public int BlockingPending
        {
            get { lock (blocking.Sync) return blocking.Queue.Count; }
        }

        /// <summary>The calling thread drains cells for this executor (a test asserts that no job runs anywhere else).</summary>
        public bool IsWorkerThread => InLane(cells);

        /// <summary>The calling thread is one of the threads for work that waits.</summary>
        public bool IsBlockingThread => InLane(blocking);

        private static bool InLane(Lane lane)
        {
            Thread me = Thread.CurrentThread;
            foreach (Thread t in lane.Threads)
                if (ReferenceEquals(t, me))
                    return true;
            return false;
        }

        public void Schedule(Action work) => Enqueue(cells, work);

        public void ScheduleBlocking(Action work) => Enqueue(blocking, work);

        private static void Enqueue(Lane lane, Action work)
        {
            if (work == null)
                throw new ArgumentNullException(nameof(work));
            lock (lane.Sync)
            {
                if (lane.Stopped)
                    return;
                lane.Queue.Enqueue(work);
                Monitor.Pulse(lane.Sync);
            }
        }

        public bool RunPending() => false;

        /// <summary>Threads for work that waits that are running something right now (diagnostics).</summary>
        public int BlockingBusy
        {
            get { lock (blocking.Sync) return blocking.Busy; }
        }

        public bool HasFreeBlockingThread
        {
            get
            {
                lock (blocking.Sync)
                    return !blocking.Stopped && blocking.Queue.Count == 0 && blocking.Busy < blocking.Threads.Count;
            }
        }

        private static void Loop(Lane lane)
        {
            while (true)
            {
                Action work;
                lock (lane.Sync)
                {
                    while (lane.Queue.Count == 0 && !lane.Stopped)
                        Monitor.Wait(lane.Sync);
                    if (lane.Stopped && lane.Queue.Count == 0)
                        return;
                    work = lane.Queue.Dequeue();
                    lane.Busy++;
                }
                try { work(); }
                catch (Exception) { /* the work item reports its own faults; the thread must survive */ }
                finally
                {
                    lock (lane.Sync)
                        lane.Busy--;
                }
            }
        }

        public void Dispose()
        {
            foreach (Lane lane in new[] { cells, blocking })
            {
                lock (lane.Sync)
                {
                    lane.Stopped = true;
                    Monitor.PulseAll(lane.Sync);
                }
                foreach (Thread t in lane.Threads)
                    if (!ReferenceEquals(t, Thread.CurrentThread))
                        t.Join(2000);
            }
        }
    }

    /// <summary>
    /// Work items run only when a test calls <see cref="RunNext"/> / <see cref="RunAll"/>, in an order the test chooses (a seeded pick): deterministic exploration of the interleavings of the cells without
    /// any real thread. A thread that has to wait for a cell (a group job) runs pending items itself, so a single-threaded test never waits for itself.
    /// </summary>
    public sealed class ManualSessionExecutor : ISessionExecutor
    {
        private readonly List<Action> items = new List<Action>();
        private readonly object sync = new object();
        private readonly Func<int, int> pick;

        /// <param name="pick">Given the number of pending items, the index to run next (null = first in, first out).</param>
        public ManualSessionExecutor(Func<int, int> pick = null)
        {
            this.pick = pick;
        }

        public bool IsInline => false;
        public bool IsManual => true;

        public int Pending
        {
            get { lock (sync) return items.Count; }
        }

        public void Schedule(Action work)
        {
            lock (sync)
                items.Add(work);
        }

        public void ScheduleBlocking(Action work) => Schedule(work);

        /// <summary>Runs one pending item; false when there was none.</summary>
        public bool RunNext()
        {
            Action work;
            lock (sync)
            {
                if (items.Count == 0)
                    return false;
                int i = pick != null ? Math.Abs(pick(items.Count)) % items.Count : 0;
                work = items[i];
                items.RemoveAt(i);
            }
            work();
            return true;
        }

        public int RunAll(int max = 100_000)
        {
            int n = 0;
            while (n < max && RunNext())
                n++;
            return n;
        }

        public bool RunPending() => RunNext();

        public bool HasFreeBlockingThread => true;

        public void Dispose() { }
    }

    /// <summary>Raised when a job of a cell throws (a bug, not a database failure: those are outcomes).</summary>
    internal delegate void CellFault(SessionCell cell, Exception error);

    /// <summary>
    /// The mailbox of one character. <see cref="Post"/> queues a job; exactly one drain runs at a time (jobs run to completion, in order); a group job can <see cref="TryAcquire"/> the cell
    /// (nothing of the cell runs meanwhile; jobs posted during that time wait) and must <see cref="Release"/> it.
    /// </summary>
    internal sealed class SessionCell
    {
        private const int DrainBudget = 24;

        private readonly object sync = new object();
        private readonly Queue<Action> mailbox = new Queue<Action>();
        private readonly ISessionExecutor executor;
        private readonly CellFault fault;
        /// <summary>A drain is scheduled or running, or a group job holds the cell.</summary>
        private bool running;

        [ThreadStatic] private static SessionCell current;
        [ThreadStatic] private static int heldByThisThread;

        public readonly string Key;
        /// <summary>What the cell belongs to (the LiveCharacter): lets the fault handler find the session of a job that threw.</summary>
        public object Tag;

        public SessionCell(string key, ISessionExecutor executor, CellFault fault)
        {
            Key = key ?? "";
            this.executor = executor;
            this.fault = fault;
        }

        /// <summary>The cell whose job runs on this thread (null outside a job).</summary>
        public static SessionCell Current => current;

        /// <summary>True on a thread that runs a cell's job or holds a cell as part of a group job: the place where session state may be changed and the database called.</summary>
        public static bool InsideAnyCell => current != null || heldByThisThread > 0;

        public int Pending
        {
            get { lock (sync) return mailbox.Count; }
        }

        public bool IsBusy
        {
            get { lock (sync) return running; }
        }

        public void Post(Action job)
        {
            bool start;
            lock (sync)
            {
                mailbox.Enqueue(job);
                start = !running;
                if (start)
                    running = true;
            }
            if (start)
                executor.Schedule(Drain);
        }

        private void Drain()
        {
            SessionCell previous = current;
            current = this;
            bool again = false;
            try
            {
                int budget = DrainBudget;
                while (true)
                {
                    Action job;
                    lock (sync)
                    {
                        if (mailbox.Count == 0)
                        {
                            running = false;
                            Monitor.PulseAll(sync);
                            break;
                        }
                        if (budget-- <= 0 && !executor.IsInline)
                        {
                            again = true; // give the other cells a turn; this one is still "running" (scheduled)
                            break;
                        }
                        job = mailbox.Dequeue();
                    }
                    try { job(); }
                    catch (Exception e)
                    {
                        CellFault f = fault;
                        if (f != null)
                        {
                            try { f(this, e); } catch (Exception) { }
                        }
                    }
                }
            }
            finally
            {
                current = previous;
            }
            if (again)
                executor.Schedule(Drain);
        }

        /// <summary>
        /// Takes the cell for a group job: waits (up to <paramref name="timeoutMs"/> of REAL time) until no drain is running and none is scheduled, then keeps it until <see cref="Release"/>.
        /// Jobs posted meanwhile wait in the mailbox.
        /// </summary>
        public bool TryAcquire(long timeoutMs)
        {
            long start = Stopwatch.GetTimestamp();
            while (true)
            {
                lock (sync)
                {
                    if (!running)
                    {
                        running = true;
                        heldByThisThread++;
                        return true;
                    }
                    if (!executor.IsManual)
                    {
                        long left = timeoutMs - (Stopwatch.GetTimestamp() - start) * 1000 / Stopwatch.Frequency;
                        if (left <= 0)
                            return false;
                        Monitor.Wait(sync, (int)Math.Min(left, 50));
                        continue;
                    }
                }
                // manual mode: nobody else will ever run the scheduled drain, so this thread does
                if (!executor.RunPending())
                {
                    long left = timeoutMs - (Stopwatch.GetTimestamp() - start) * 1000 / Stopwatch.Frequency;
                    if (left <= 0)
                        return false;
                    Thread.Sleep(1);
                }
            }
        }

        /// <summary>The thread that acquired the cell gives up ownership without releasing it (the job continues on another thread, which calls <c>Release(false)</c>).</summary>
        public static void Disown()
        {
            if (heldByThisThread > 0)
                heldByThisThread--;
        }

        /// <param name="onAcquiringThread">False when another thread than the one that acquired the cell releases it (after <see cref="Disown"/>).</param>
        public void Release(bool onAcquiringThread = true)
        {
            bool start = false;
            lock (sync)
            {
                if (onAcquiringThread && heldByThisThread > 0)
                    heldByThisThread--;
                if (mailbox.Count > 0)
                    start = true; // running stays true: a drain takes over
                else
                {
                    running = false;
                    Monitor.PulseAll(sync);
                }
            }
            if (start)
                executor.Schedule(Drain);
        }
    }

    /// <summary>The state of a job posted to a cell that a caller waits for.</summary>
    internal enum CallState { Pending = 0, Running = 1, Done = 2, Cancelled = 3, Abandoned = 4 }

    /// <summary>
    /// The result of a job posted to a cell (or to a blocking thread), for a caller that waits for it. A waiter that gives up can <see cref="TryCancel"/> a job that has not started (then it is known
    /// not to have run) or <see cref="TryAbandon"/> one that has (the job then finishes on its own and must act on its outcome itself: it learns that from <see cref="Finish"/> returning false).
    /// </summary>
    internal sealed class CellCall<T>
    {
        private readonly ManualResetEventSlim done = new ManualResetEventSlim(false);
        private int state;
        private T value;
        private Exception error;

        public CallState State => (CallState)Volatile.Read(ref state);

        public bool IsDone => State == CallState.Done;

        /// <summary>Marks the job as started; false when the waiter cancelled it first (the job must then do nothing).</summary>
        public bool TryStart() => Interlocked.CompareExchange(ref state, (int)CallState.Running, (int)CallState.Pending) == (int)CallState.Pending;

        /// <summary>Cancels a job that has not started. True: it will never run. False: it started (or finished).</summary>
        public bool TryCancel() => Interlocked.CompareExchange(ref state, (int)CallState.Cancelled, (int)CallState.Pending) == (int)CallState.Pending;

        /// <summary>The waiter stops waiting for a job that is running. True: the job's outcome is now nobody's to collect (it must act on it). False: it finished in the meantime.</summary>
        public bool TryAbandon() => Interlocked.CompareExchange(ref state, (int)CallState.Abandoned, (int)CallState.Running) == (int)CallState.Running;

        /// <summary>The job's outcome. False when the waiter had abandoned it (nobody will read the value).</summary>
        public bool Finish(T result)
        {
            value = result;
            bool collected = Interlocked.CompareExchange(ref state, (int)CallState.Done, (int)CallState.Running) == (int)CallState.Running;
            done.Set();
            return collected;
        }

        public bool Fail(Exception e)
        {
            error = e;
            bool collected = Interlocked.CompareExchange(ref state, (int)CallState.Done, (int)CallState.Running) == (int)CallState.Running;
            done.Set();
            return collected;
        }

        public void Run(Func<T> job)
        {
            if (!TryStart())
                return;
            T result;
            try { result = job(); }
            catch (Exception e) { Fail(e); return; }
            Finish(result);
        }

        /// <summary>Waits up to <paramref name="timeoutMs"/> (negative = for ever) of real time. Returns false on timeout; the job may still run.</summary>
        public bool Wait(long timeoutMs, ISessionExecutor executor)
        {
            if (done.IsSet)
                return true;
            if (executor != null && executor.IsManual)
            {
                long start = Stopwatch.GetTimestamp();
                while (!done.IsSet)
                {
                    if (!executor.RunPending())
                    {
                        if (timeoutMs >= 0 && (Stopwatch.GetTimestamp() - start) * 1000 / Stopwatch.Frequency > timeoutMs)
                            return false;
                        Thread.Sleep(1);
                    }
                }
                return true;
            }
            if (timeoutMs < 0)
            {
                done.Wait();
                return true;
            }
            return done.Wait((int)Math.Min(timeoutMs, int.MaxValue));
        }

        /// <summary>The job's result; rethrows what the job threw (with its original stack).</summary>
        public T Result
        {
            get
            {
                if (error != null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
                return value;
            }
        }
    }
}
