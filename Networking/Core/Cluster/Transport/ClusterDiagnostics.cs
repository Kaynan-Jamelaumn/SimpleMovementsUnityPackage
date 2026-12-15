#if SM_CLUSTER
using System;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// What the transport reports about itself: counters with a FIXED label set (<c>sm_hub_node_rejected_total{reason}</c>, <c>sm_hub_link_closed_total{reason}</c>: one series per enum value, created up front, so no peer can invent a label)
    /// and rate-limited log lines. Counts are also kept in plain fields so that a caller or a test can read them without a metrics registry. A log line never carries a secret, a proof or text that was not validated: addresses are reduced
    /// to their <see cref="AddressKey"/> and node ids are logged only when they have the shape of a node id. Thread-safe; never throws.
    /// </summary>
    public sealed class ClusterDiagnostics
    {
        private readonly SMLog log;
        private readonly LogLimiter limiter;
        private readonly ICounter[] rejected;
        private readonly ICounter[] closed;
        private readonly long[] rejectedCounts;
        private readonly long[] closedCounts;

        public ClusterDiagnostics(ILogSink sink = null, IMetrics metrics = null, Func<long> nowMs = null, string category = "hub.link")
        {
            log = new SMLog(sink, category);
            limiter = new LogLimiter(nowMs);
            IMetrics m = metrics ?? NullMetrics.Instance;
            rejected = new ICounter[ClusterReasons.RejectReasonCount];
            rejectedCounts = new long[ClusterReasons.RejectReasonCount];
            for (int i = 1; i < rejected.Length; i++)
                rejected[i] = m.Counter("sm_hub_node_rejected_total{reason=\"" + ClusterReasons.Name((NodeRejectReason)i) + "\"}", "Node connections the hub refused");
            closed = new ICounter[ClusterReasons.CloseReasonCount];
            closedCounts = new long[ClusterReasons.CloseReasonCount];
            for (int i = 1; i < closed.Length; i++)
                closed[i] = m.Counter("sm_hub_link_closed_total{reason=\"" + ClusterReasons.Name((LinkCloseReason)i) + "\"}", "Authenticated node links that ended, by reason");
        }

        public SMLog Log => log;

        // ------------------------------------------------------------------ the bounded hand-off to a log thread
        // A sink that blocks (a full stdout pipe, a hung journald) must never freeze the thread that accepts every node. The transport's threads hand their log lines to ONE small log thread through a bounded ring: the caller waits at most
        // HandoffWaitMs for the line to be written (so that the line is normally there before the call returns), and once the sink is seen to be slow it stops waiting at all. A full ring DROPS the line and counts it; the counters of
        // <c>Rejected</c> and <c>LinkClosed</c> are never lost. The thread starts on demand and ends after two idle seconds, so an instance that is not used leaves nothing behind.
        private const int RingCapacity = 256;
        private const int HandoffWaitMs = 25;
        private readonly object ringGate = new object();
        private readonly System.Collections.Generic.Queue<Action> ring = new System.Collections.Generic.Queue<Action>();
        private bool ringThreadRunning;
        private bool sinkSlow;
        private long posted;
        private long completed;
        private long droppedLines;

        /// <summary>Log lines dropped because the ring was full (the sink was too slow or blocked).</summary>
        public long DroppedLogLines => Interlocked.Read(ref droppedLines);

        private void Post(Action write)
        {
            lock (ringGate)
            {
                if (ring.Count >= RingCapacity)
                {
                    droppedLines++;
                    return;
                }
                ring.Enqueue(write);
                long ticket = ++posted;
                if (!ringThreadRunning)
                {
                    ringThreadRunning = true;
                    try
                    {
                        new Thread(RingLoop, 256 * 1024) { IsBackground = true, Name = "SM-Hub-Log" }.Start();
                    }
                    catch (Exception)
                    {
                        ringThreadRunning = false;
                        ring.Clear();
                        droppedLines++;
                        return;
                    }
                }
                Monitor.PulseAll(ringGate);
                if (sinkSlow)
                    return;
                long start = MonotonicClock.NowMs();
                while (completed < ticket)
                {
                    long remaining = HandoffWaitMs - (MonotonicClock.NowMs() - start);
                    if (remaining <= 0)
                    {
                        sinkSlow = true;
                        return;
                    }
                    Monitor.Wait(ringGate, (int)remaining);
                }
            }
        }

        private void RingLoop()
        {
            while (true)
            {
                Action next;
                lock (ringGate)
                {
                    while (ring.Count == 0)
                    {
                        if (!Monitor.Wait(ringGate, 2000) && ring.Count == 0)
                        {
                            ringThreadRunning = false;
                            return;
                        }
                    }
                    next = ring.Dequeue();
                }
                try
                {
                    next();
                }
                catch (Exception)
                {
                    // diagnostics never break the transport
                }
                lock (ringGate)
                {
                    completed++;
                    sinkSlow = false;
                    Monitor.PulseAll(ringGate);
                }
            }
        }

        /// <summary>Waits until every line handed over so far was written (or <paramref name="timeoutMs"/> passed). For tests and for a shutdown.</summary>
        public bool WaitLogsWritten(int timeoutMs)
        {
            long start = MonotonicClock.NowMs();
            lock (ringGate)
            {
                while (completed < posted)
                {
                    long remaining = timeoutMs - (MonotonicClock.NowMs() - start);
                    if (remaining <= 0)
                        return false;
                    Monitor.Wait(ringGate, (int)remaining);
                }
            }
            return true;
        }

        public long RejectedCount(NodeRejectReason reason)
        {
            int i = (int)reason;
            return i > 0 && i < rejectedCounts.Length ? Interlocked.Read(ref rejectedCounts[i]) : 0;
        }

        public long LinkClosedCount(LinkCloseReason reason)
        {
            int i = (int)reason;
            return i > 0 && i < closedCounts.Length ? Interlocked.Read(ref closedCounts[i]) : 0;
        }

        public long TotalRejected
        {
            get
            {
                long total = 0;
                for (int i = 1; i < rejectedCounts.Length; i++)
                    total += Interlocked.Read(ref rejectedCounts[i]);
                return total;
            }
        }

        public long TotalLinksClosed
        {
            get
            {
                long total = 0;
                for (int i = 1; i < closedCounts.Length; i++)
                    total += Interlocked.Read(ref closedCounts[i]);
                return total;
            }
        }

        /// <summary>Counts a refused or failed connection and logs it (rate-limited per reason). <paramref name="addressKey"/> is an <see cref="AddressKey"/> key, <paramref name="nodeId"/> is only logged when it is a valid id.</summary>
        public void Rejected(NodeRejectReason reason, string addressKey, string nodeId = null)
        {
            try
            {
                int i = (int)reason;
                if (i <= 0 || i >= rejected.Length)
                    return;
                Interlocked.Increment(ref rejectedCounts[i]);
                rejected[i].Inc();
                string name = ClusterReasons.Name(reason);
                bool security = reason >= NodeRejectReason.Malformed && reason <= NodeRejectReason.AuthProof;
                limiter.Write(log, security ? LogLevel.Security : LogLevel.Warn, "rejected:" + name, "node connection refused", "reason", name, "addr", addressKey ?? "?", "node", SafeId(nodeId));
            }
            catch (Exception)
            {
                // diagnostics never break the transport
            }
        }

        /// <summary>
        /// The same as <see cref="Rejected"/> for the transport's own threads (above all the accept thread): the log line goes through the bounded hand-off (a blocked sink cannot stall the caller for more than a few milliseconds) and the counter
        /// follows, so a reader that sees the count also finds the line (unless it was dropped).
        /// </summary>
        public void RejectedAsync(NodeRejectReason reason, string addressKey, string nodeId = null)
        {
            int i = (int)reason;
            if (i <= 0 || i >= rejected.Length)
                return;
            Post(() => LogRejected(reason, addressKey, nodeId));
            CountRejected(i);
        }

        private void CountRejected(int i)
        {
            Interlocked.Increment(ref rejectedCounts[i]);
            try
            {
                rejected[i].Inc();
            }
            catch (Exception)
            {
            }
        }

        private void LogRejected(NodeRejectReason reason, string addressKey, string nodeId)
        {
            string name = ClusterReasons.Name(reason);
            bool security = reason >= NodeRejectReason.Malformed && reason <= NodeRejectReason.AuthProof;
            limiter.Write(log, security ? LogLevel.Security : LogLevel.Warn, "rejected:" + name, "node connection refused", "reason", name, "addr", addressKey ?? "?", "node", SafeId(nodeId));
        }

        /// <summary>The bounded hand-off form of <see cref="LinkClosed"/> (see <see cref="RejectedAsync"/>).</summary>
        public void LinkClosedAsync(LinkCloseReason reason, string nodeId, long linkId)
        {
            int i = (int)reason;
            if (i <= 0 || i >= closed.Length)
                return;
            Post(() => LogLinkClosed(reason, nodeId, linkId));
            Interlocked.Increment(ref closedCounts[i]);
            try
            {
                closed[i].Inc();
            }
            catch (Exception)
            {
            }
        }

        private void LogLinkClosed(LinkCloseReason reason, string nodeId, long linkId)
        {
            string name = ClusterReasons.Name(reason);
            bool quiet = reason == LinkCloseReason.PeerClosed || reason == LinkCloseReason.HubStopping || reason == LinkCloseReason.Superseded || reason == LinkCloseReason.Drain;
            limiter.Write(log, quiet ? LogLevel.Info : LogLevel.Warn, "closed:" + name, "node link closed", "reason", name, "node", SafeId(nodeId), "link", linkId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>The bounded hand-off form of <see cref="Note"/> (see <see cref="RejectedAsync"/>).</summary>
        public void NoteAsync(LogLevel level, string key, string message, params string[] fields) => Post(() => limiter.Write(log, level, "note:" + key, message, fields));

        /// <summary>Counts the end of an authenticated link and logs it (rate-limited per reason).</summary>
        public void LinkClosed(LinkCloseReason reason, string nodeId, long linkId)
        {
            try
            {
                int i = (int)reason;
                if (i <= 0 || i >= closed.Length)
                    return;
                Interlocked.Increment(ref closedCounts[i]);
                closed[i].Inc();
                string name = ClusterReasons.Name(reason);
                bool quiet = reason == LinkCloseReason.PeerClosed || reason == LinkCloseReason.HubStopping || reason == LinkCloseReason.Superseded || reason == LinkCloseReason.Drain;
                limiter.Write(log, quiet ? LogLevel.Info : LogLevel.Warn, "closed:" + name, "node link closed", "reason", name, "node", SafeId(nodeId), "link", linkId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception)
            {
            }
        }

        /// <summary>A rate-limited line for something else (a warning at start, a fault in the listener). <paramref name="key"/> is a short fixed word.</summary>
        public void Note(LogLevel level, string key, string message, params string[] fields)
        {
            try
            {
                limiter.Write(log, level, "note:" + key, message, fields);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>Writes the summary lines for events the limiter left out (call it from a periodic loop).</summary>
        public void Flush() => limiter.Flush();

        private static string SafeId(string nodeId) => nodeId != null && NodeIds.IsNodeId(nodeId) ? nodeId : "-";
    }
}
#endif
