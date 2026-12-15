using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using GameNet.Telemetry;

namespace GameNet.Lifecycle
{
    /// <summary>How one registered service ended when everything was stopped.</summary>
    public enum StopOutcome
    {
        /// <summary>Its Stop returned true: every thread, socket and timer of the owner is gone.</summary>
        Stopped,
        /// <summary>Its Stop returned false: something of the owner is still running (a thread that did not leave within the owner's own timeout).</summary>
        StillRunning,
        /// <summary>Its Stop threw. The registry went on with the others.</summary>
        Threw,
        /// <summary>Its Stop did not return within the budget: it was abandoned (never aborted: <c>Thread.Abort</c> does not exist in Unity/IL2CPP) and the registry went on.</summary>
        TimedOut,
    }

    /// <summary>What happened to one service.</summary>
    public sealed class ServiceStopResult
    {
        public string Name = "";
        public StopOutcome Outcome;
        public long ElapsedMs;
        /// <summary>The exception's text for <see cref="StopOutcome.Threw"/>; empty otherwise.</summary>
        public string Error = "";

        public bool IsClean => Outcome == StopOutcome.Stopped;

        public override string ToString() => Name + ": " + Outcome + " (" + ElapsedMs + " ms)" + (Error.Length > 0 ? " " + Error : "");
    }

    /// <summary>What <see cref="ServiceRegistry.StopAll"/> did: one entry per service, in the order they were stopped (the reverse of registration).</summary>
    public sealed class StopReport
    {
        public static readonly StopReport Empty = new StopReport(new List<ServiceStopResult>(), false);

        private readonly List<ServiceStopResult> results;

        internal StopReport(List<ServiceStopResult> results, bool alreadyRunning)
        {
            this.results = results;
            AlreadyRunning = alreadyRunning;
        }

        public IReadOnlyList<ServiceStopResult> Results => results;

        /// <summary>Another thread was already stopping the services when this call was made: nothing was done here (it is not waited for: a stop callback may itself ask to stop everything).</summary>
        public bool AlreadyRunning { get; }

        /// <summary>No service is left running (an empty report is clean).</summary>
        public bool AllStopped
        {
            get
            {
                foreach (ServiceStopResult r in results)
                    if (!r.IsClean)
                        return false;
                return true;
            }
        }

        public List<ServiceStopResult> NotStopped()
        {
            var list = new List<ServiceStopResult>();
            foreach (ServiceStopResult r in results)
                if (!r.IsClean)
                    list.Add(r);
            return list;
        }

        /// <summary>One line for a log: how many stopped, and each one that did not.</summary>
        public string Summary()
        {
            if (results.Count == 0)
                return AlreadyRunning ? "Services: already being stopped." : "Services: none were running.";
            var sb = new StringBuilder();
            int clean = 0;
            foreach (ServiceStopResult r in results)
                if (r.IsClean)
                    clean++;
            sb.Append("Services: ").Append(clean).Append(" of ").Append(results.Count).Append(" stopped");
            foreach (ServiceStopResult r in results)
                if (!r.IsClean)
                    sb.Append("; DID NOT STOP: ").Append(r);
            return sb.ToString();
        }
    }

    /// <summary>
    /// ONE place where every owner of a thread, a socket or a timer says how to stop it (the persistence service, the telemetry sampler and its endpoint, the account work queue, the cluster node...). The game calls <see cref="StopAll"/>
    /// when the application quits, when the Editor leaves play mode and BEFORE the Editor reloads its assemblies, so a thread or a port does not outlive a play session and the next Play starts clean.
    /// <list type="bullet">
    /// <item><b>Order.</b> The reverse of registration: what was started last (and may use what came before) is stopped first.</item>
    /// <item><b>Idempotent.</b> A service is stopped once: <see cref="StopAll"/> removes what it stops, a second call finds nothing. A service registered again later (the next play session) is stopped by the next call.</item>
    /// <item><b>Thread-safe.</b> Register, unregister and StopAll may be called from any thread. No lock is held while a Stop runs, so a Stop may register, unregister or even call <see cref="StopAll"/> (that call returns at once with
    /// <see cref="StopReport.AlreadyRunning"/>).</item>
    /// <item><b>Bounded.</b> A service registered as <c>bounded</c> runs on a helper thread and is waited for at most its share of the timeout, then abandoned and reported; a service that must run on the caller's thread
    /// (it touches the Unity main thread: the persistence service raises game events while it closes) runs inline, and its duration is only measured.</item>
    /// <item><b>Honest.</b> A Stop that returns false, throws or does not return is listed in the report and in the log; nothing is hidden.</item>
    /// </list>
    /// Pure C#: no Unity API. The Unity part is <c>GameNet.ServiceHost</c>.
    /// </summary>
    public sealed class ServiceRegistry
    {
        /// <summary>Services stopped by one call at most (a bound on a registry that something keeps adding to).</summary>
        public const int MaxServices = 256;

        /// <summary>Rounds of "stop what is registered" one call does: a Stop may register something else that then also needs stopping.</summary>
        private const int MaxRounds = 8;

        /// <summary>The least a bounded service is waited for after the whole budget is spent: each still gets a moment to show that it returns.</summary>
        private const int FloorMs = 100;

        private sealed class Entry
        {
            public long Id;
            public string Name;
            public Func<bool> Stop;
            public bool Bounded;
        }

        private readonly object gate = new object();
        private readonly List<Entry> entries = new List<Entry>();
        private readonly Action<string> log;
        private long nextId;
        private int running;

        /// <param name="log">Receives one line for each service that did not stop cleanly, and the summary (may be null; it is called on the thread that called StopAll and must not throw).</param>
        public ServiceRegistry(Action<string> log = null)
        {
            this.log = log;
        }

        /// <summary>How many services are registered now.</summary>
        public int Count
        {
            get
            {
                lock (gate)
                    return entries.Count;
            }
        }

        public bool Contains(string name)
        {
            lock (gate)
                foreach (Entry e in entries)
                    if (string.Equals(e.Name, name, StringComparison.Ordinal))
                        return true;
            return false;
        }

        /// <summary>The names, in registration order (diagnostics, tests).</summary>
        public List<string> Names()
        {
            lock (gate)
            {
                var list = new List<string>(entries.Count);
                foreach (Entry e in entries)
                    list.Add(e.Name);
                return list;
            }
        }

        /// <summary>
        /// Registers <paramref name="stop"/>: it returns true when the owner has nothing left running. <paramref name="bounded"/> true = it may run on a helper thread and is abandoned when it takes too long; false = it runs on the
        /// thread that calls <see cref="StopAll"/> (use it for a service whose stop touches the main thread). Disposing the returned handle unregisters the service (an owner that stopped itself does that); it is safe to do twice.
        /// Returns null when the registry is full (<see cref="MaxServices"/>): the owner must then stop itself.
        /// </summary>
        public IDisposable Register(string name, Func<bool> stop, bool bounded = true)
        {
            if (stop == null)
                throw new ArgumentNullException(nameof(stop));
            var entry = new Entry { Name = Clean(name), Stop = stop, Bounded = bounded };
            lock (gate)
            {
                if (entries.Count >= MaxServices)
                    return null;
                entry.Id = ++nextId;
                entries.Add(entry);
            }
            return new Handle(this, entry.Id);
        }

        /// <summary>Registers a worker that already knows how to stop (<see cref="IStoppable.Stop"/> returns true when its threads left).</summary>
        public IDisposable Register(string name, IStoppable service, bool bounded = true)
        {
            if (service == null)
                throw new ArgumentNullException(nameof(service));
            return Register(name, () => service.Stop(), bounded);
        }

        private static string Clean(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "(unnamed)";
            var sb = new StringBuilder(Math.Min(name.Length, 64));
            foreach (char c in name)
            {
                if (sb.Length >= 64)
                    break;
                sb.Append(c < 0x20 || c == 0x7f ? '?' : c);
            }
            return sb.ToString();
        }

        private bool Remove(long id)
        {
            lock (gate)
            {
                for (int i = 0; i < entries.Count; i++)
                    if (entries[i].Id == id)
                    {
                        entries.RemoveAt(i);
                        return true;
                    }
            }
            return false;
        }

        private sealed class Handle : IDisposable
        {
            private readonly ServiceRegistry owner;
            private readonly long id;

            public Handle(ServiceRegistry owner, long id)
            {
                this.owner = owner;
                this.id = id;
            }

            public void Dispose() => owner.Remove(id);
        }

        /// <summary>
        /// Stops every registered service, last registered first, within about <paramref name="timeoutMs"/> in total (bounded services only; an inline one takes what it takes) and returns what happened. Nothing is left registered
        /// afterwards except what a Stop registered meanwhile and was stopped in a further round. A second call (even at the same moment, from another thread) does nothing.
        /// </summary>
        public StopReport StopAll(int timeoutMs = 5000)
        {
            if (Interlocked.CompareExchange(ref running, 1, 0) != 0)
                return new StopReport(new List<ServiceStopResult>(), true);
            var results = new List<ServiceStopResult>();
            try
            {
                var clock = Stopwatch.StartNew();
                long budget = Math.Max(0, timeoutMs);
                for (int round = 0; round < MaxRounds; round++)
                {
                    List<Entry> batch;
                    lock (gate)
                    {
                        if (entries.Count == 0)
                            break;
                        batch = new List<Entry>(entries);
                        entries.Clear();
                    }
                    for (int i = batch.Count - 1; i >= 0; i--)
                    {
                        long left = Math.Max(FloorMs, budget - clock.ElapsedMilliseconds);
                        results.Add(StopOne(batch[i], left));
                    }
                }
            }
            finally
            {
                Volatile.Write(ref running, 0);
            }
            var report = new StopReport(results, false);
            Report(report);
            return report;
        }

        private static ServiceStopResult StopOne(Entry e, long waitMs)
        {
            var result = new ServiceStopResult { Name = e.Name };
            var watch = Stopwatch.StartNew();
            if (!e.Bounded)
            {
                try
                {
                    result.Outcome = e.Stop() ? StopOutcome.Stopped : StopOutcome.StillRunning;
                }
                catch (Exception ex)
                {
                    result.Outcome = StopOutcome.Threw;
                    result.Error = ex.GetType().Name + ": " + ex.Message;
                }
                result.ElapsedMs = watch.ElapsedMilliseconds;
                return result;
            }
            bool done = false, stopped = false;
            string error = null;
            var finished = new ManualResetEventSlim(false);
            var worker = new Thread(() =>
            {
                try
                {
                    stopped = e.Stop();
                }
                catch (Exception ex)
                {
                    error = ex.GetType().Name + ": " + ex.Message;
                }
                finally
                {
                    Volatile.Write(ref done, true);
                    try { finished.Set(); } catch (ObjectDisposedException) { }
                }
            }) { IsBackground = true, Name = "sm-stop-" + e.Name };
            try
            {
                worker.Start();
            }
            catch (Exception ex)
            {
                // no thread to be had: stop it here instead (better a slow stop than a leaked thread)
                try
                {
                    result.Outcome = e.Stop() ? StopOutcome.Stopped : StopOutcome.StillRunning;
                }
                catch (Exception inner)
                {
                    result.Outcome = StopOutcome.Threw;
                    result.Error = inner.GetType().Name + ": " + inner.Message + " (after " + ex.GetType().Name + " starting a helper thread)";
                }
                result.ElapsedMs = watch.ElapsedMilliseconds;
                return result;
            }
            bool returned = finished.Wait((int)Math.Min(int.MaxValue, waitMs));
            result.ElapsedMs = watch.ElapsedMilliseconds;
            if (!returned && !Volatile.Read(ref done))
            {
                result.Outcome = StopOutcome.TimedOut; // the helper thread is abandoned (a background thread: it never keeps the process alive); the event is left for it to set
                return result;
            }
            if (error != null)
            {
                result.Outcome = StopOutcome.Threw;
                result.Error = error;
            }
            else
                result.Outcome = stopped ? StopOutcome.Stopped : StopOutcome.StillRunning;
            finished.Dispose();
            return result;
        }

        private void Report(StopReport report)
        {
            Action<string> sink = log;
            if (sink == null || report.Results.Count == 0)
                return;
            try
            {
                sink(report.Summary());
            }
            catch (Exception)
            {
                // a log must not break a shutdown
            }
        }
    }
}
