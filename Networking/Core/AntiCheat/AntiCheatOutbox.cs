using System.Collections.Generic;

namespace GameNet.AntiCheat
{
    /// <summary>What kind of thing an <see cref="AntiCheatOutbox"/> queued.</summary>
    public enum QueuedActionKind : byte
    {
        Flag = 0,
        Kick = 1,
        TempBan = 2,
    }

    /// <summary>One enforcement the engine asked for, waiting for the thread that may carry it out.</summary>
    public sealed class QueuedAction
    {
        public QueuedActionKind Kind { get; internal set; }
        /// <summary>The node the connection belongs to (hub); null for a single process.</summary>
        public string Origin { get; internal set; }
        public long ConnKey { get; internal set; }
        public string Subject { get; internal set; }
        public long DurationMs { get; internal set; }
        public string BanId { get; internal set; }
        /// <summary>An opaque internal code ("ac:IR"), never text for a player.</summary>
        public string Reason { get; internal set; }
    }

    /// <summary>
    /// The reference way to satisfy the "enqueue and return" rule of <see cref="IEnforcement"/> and <see cref="IEvidenceSink"/>: both just put what the engine hands them into bounded queues, and the thread that
    /// is allowed to act drains them (the Unity main thread from its per-frame pump for kicks and bans; a writer thread for evidence). The engine never waits for it, never holds a lock while calling it, and
    /// the queues never grow without bound: when the ACTION queue is full the NEWEST action is dropped and counted (<see cref="DroppedActions"/>: a non-zero value means the pump is not running, which is
    /// a bug to alarm on), when the EVIDENCE queue is full the OLDEST line is dropped and counted (the newest evidence is the most useful).
    /// Thread-safe.
    /// </summary>
    public sealed class AntiCheatOutbox : IOriginAwareEnforcement, IEvidenceSink
    {
        private readonly object gate = new object();
        private readonly Queue<QueuedAction> actions = new Queue<QueuedAction>();
        private readonly Queue<EvidenceRecord> evidence = new Queue<EvidenceRecord>();
        private readonly int maxActions;
        private readonly int maxEvidence;
        private long droppedActions;
        private long droppedEvidence;

        public AntiCheatOutbox(int maxActions = 1024, int maxEvidence = 4096)
        {
            this.maxActions = maxActions < 1 ? 1 : maxActions;
            this.maxEvidence = maxEvidence < 1 ? 1 : maxEvidence;
        }

        public int PendingActions
        {
            get
            {
                lock (gate)
                    return actions.Count;
            }
        }

        public int PendingEvidence
        {
            get
            {
                lock (gate)
                    return evidence.Count;
            }
        }

        public long DroppedActions
        {
            get
            {
                lock (gate)
                    return droppedActions;
            }
        }

        public long DroppedEvidence
        {
            get
            {
                lock (gate)
                    return droppedEvidence;
            }
        }

        private void Enqueue(QueuedAction a)
        {
            lock (gate)
            {
                if (actions.Count >= maxActions)
                {
                    droppedActions++;
                    return;
                }
                actions.Enqueue(a);
            }
        }

        public void Kick(long connKey, string reason) => Enqueue(new QueuedAction { Kind = QueuedActionKind.Kick, ConnKey = connKey, Reason = reason });

        public void Kick(string origin, long connKey, string reason) => Enqueue(new QueuedAction { Kind = QueuedActionKind.Kick, Origin = origin, ConnKey = connKey, Reason = reason });

        public void TempBan(string subject, long durationMs, string banId, string reason) =>
            Enqueue(new QueuedAction { Kind = QueuedActionKind.TempBan, Subject = subject, DurationMs = durationMs, BanId = banId, Reason = reason });

        public void Flag(string subject, string reason) => Enqueue(new QueuedAction { Kind = QueuedActionKind.Flag, Subject = subject, Reason = reason });

        public void Write(EvidenceRecord record)
        {
            if (record == null)
                return;
            lock (gate)
            {
                if (evidence.Count >= maxEvidence)
                {
                    evidence.Dequeue();
                    droppedEvidence++;
                }
                evidence.Enqueue(record);
            }
        }

        /// <summary>Takes the oldest waiting action (call from the thread that may act).</summary>
        public bool TryDequeue(out QueuedAction action)
        {
            lock (gate)
            {
                if (actions.Count == 0)
                {
                    action = null;
                    return false;
                }
                action = actions.Dequeue();
                return true;
            }
        }

        /// <summary>Takes the oldest waiting evidence record (call from the writer).</summary>
        public bool TryDequeue(out EvidenceRecord record)
        {
            lock (gate)
            {
                if (evidence.Count == 0)
                {
                    record = null;
                    return false;
                }
                record = evidence.Dequeue();
                return true;
            }
        }
    }
}
