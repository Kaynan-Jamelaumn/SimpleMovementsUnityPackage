using System;
using System.Collections.Generic;
using GameNet.Cluster;

namespace GameNet.Hub
{
    /// <summary>
    /// A PACER: how soon may the next unit of work of one kind start, when each unit costs something and the kind has a sustained rate and a burst. It is the generic cell rate algorithm in its "leaky bucket as a meter" form:
    /// a level that drains at <c>perSecond</c> units a second and may hold <c>burst</c> units; a unit that fits starts at once, one that does not starts when enough has drained, and a start that would be more than <c>maxWaitMs</c> away is
    /// REFUSED (nothing is reserved). Waiting is what keeps a busy but honest sender whole (a probe that saves forty times a second gets ten a second, each a little late); refusing beyond the horizon is what keeps a flood from queueing for ever.
    /// Time is whatever the caller's clock says (the hub uses its REAL monotonic clock for budgets: they protect real resources). Thread-safe.
    /// </summary>
    internal sealed class Pacer
    {
        private readonly object gate = new object();
        private readonly double perMs;
        private readonly double capacity;
        private double level;
        private double last;

        public Pacer(double perSecond, double burst)
        {
            perMs = Math.Max(0.000001, perSecond) / 1000.0;
            capacity = Math.Max(1.0, burst);
        }

        /// <summary>Reserves a start for <paramref name="cost"/> units: true with the moment it may start (never before <paramref name="nowMs"/>), false (nothing reserved) when that is more than <paramref name="maxWaitMs"/> away.</summary>
        public bool TryReserve(long nowMs, double cost, long maxWaitMs, out long startAtMs)
        {
            lock (gate)
                return ReserveLocked(ref level, ref last, perMs, capacity, nowMs, cost, maxWaitMs, out startAtMs);
        }

        /// <summary>Is the pacer back at rest (an empty level at <paramref name="nowMs"/>: it behaves like one never used)?</summary>
        public bool IsIdle(long nowMs)
        {
            lock (gate)
                return IdleAt(level, last, perMs, nowMs);
        }

        internal static bool ReserveLocked(ref double level, ref double last, double perMs, double capacity, long nowMs, double cost, long maxWaitMs, out long startAtMs)
        {
            double s = Math.Max((double)nowMs, last);
            double atS = Math.Max(0.0, level - (s - last) * perMs);
            double over = atS + cost - capacity;
            double wait = over > 0 ? over / perMs : 0.0;
            double start = s + wait;
            if (start - nowMs > maxWaitMs + 0.0001)
            {
                startAtMs = 0;
                return false;
            }
            level = Math.Max(0.0, atS - wait * perMs) + cost;
            last = start;
            startAtMs = (long)Math.Ceiling(start);
            return true;
        }

        internal static bool IdleAt(double level, double last, double perMs, long nowMs) => last <= nowMs && level - (nowMs - last) * perMs <= 0.0001;
    }

    /// <summary>
    /// A <see cref="Pacer"/> per KEY (a character), BOUNDED: a key that is back at rest is forgotten (it behaves like a key never seen), and when more keys than <c>maxKeys</c> are busy at once the rest share ONE overflow pacer, so a node that invents
    /// character ids cannot grow the table, only spend its own overflow share. Thread-safe.
    /// </summary>
    internal sealed class KeyedPacer
    {
        private sealed class Slot
        {
            public double Level;
            public double Last;
        }

        private readonly object gate = new object();
        private readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        private readonly double perMs;
        private readonly double capacity;
        private readonly int maxKeys;
        private readonly Pacer overflow;
        private long lastSweepMs = long.MinValue / 2;

        public KeyedPacer(double perSecond, double burst, int maxKeys)
        {
            perMs = Math.Max(0.000001, perSecond) / 1000.0;
            capacity = Math.Max(1.0, burst);
            this.maxKeys = Math.Max(16, maxKeys);
            overflow = new Pacer(perSecond * 4, burst * 4);
        }

        /// <summary>Keys the table remembers now (a test reads it: it must stay within the bound whatever keys a node invents).</summary>
        public int Count
        {
            get
            {
                lock (gate)
                    return slots.Count;
            }
        }

        public bool TryReserve(string key, long nowMs, double cost, long maxWaitMs, out long startAtMs)
        {
            lock (gate)
            {
                if (!slots.TryGetValue(key, out Slot slot))
                {
                    if (slots.Count >= maxKeys && nowMs - lastSweepMs >= 50)
                    {
                        lastSweepMs = nowMs;
                        SweepLocked(nowMs);
                    }
                    if (slots.Count >= maxKeys)
                        return overflow.TryReserve(nowMs, cost, maxWaitMs, out startAtMs);
                    slot = new Slot();
                    bool ok = Pacer.ReserveLocked(ref slot.Level, ref slot.Last, perMs, capacity, nowMs, cost, maxWaitMs, out startAtMs);
                    if (ok)
                        slots[key] = slot; // a refused first use leaves nothing behind
                    return ok;
                }
                return Pacer.ReserveLocked(ref slot.Level, ref slot.Last, perMs, capacity, nowMs, cost, maxWaitMs, out startAtMs);
            }
        }

        private void SweepLocked(long nowMs)
        {
            List<string> idle = null;
            foreach (KeyValuePair<string, Slot> kv in slots)
                if (Pacer.IdleAt(kv.Value.Level, kv.Value.Last, perMs, nowMs))
                {
                    if (idle == null)
                        idle = new List<string>();
                    idle.Add(kv.Key);
                }
            if (idle != null)
                foreach (string k in idle)
                    slots.Remove(k);
        }
    }

    /// <summary>Why a request was held back or refused by a node's budget (a closed set: the alarm kind and the log word come from it).</summary>
    internal enum BudgetKind
    {
        None = 0,
        /// <summary>The saves of ONE character.</summary>
        Save,
        /// <summary>The state changes (hand-offs, trades, releases, accepts) of ONE character, or of the node as a whole.</summary>
        Change,
        /// <summary>The bytes the node writes.</summary>
        Bytes,
        /// <summary>The renew/accept/abort requests of the highest class.</summary>
        Priority,
        /// <summary>Big answers sent again (repeat grants, resolves of stored answers).</summary>
        Output,
        /// <summary>Header reads that look for proof of a release.</summary>
        Proof,
    }

    /// <summary>The verdict of <see cref="NodeBudgets.Admit"/>.</summary>
    internal struct BudgetVerdict
    {
        public bool Admitted;
        /// <summary>The earliest moment (the pace clock) the request may start; the scheduler holds it until then.</summary>
        public long StartAtMs;
        public BudgetKind Refused;
        /// <summary>The node is over its budget of highest-class requests: this one is served as a class 1 request (never ahead of other nodes' saves), not refused (a renewal that is late is a lease that runs out).</summary>
        public bool Demoted;
    }

    /// <summary>
    /// What ONE node may make the hub do, per character and as a whole: the write path (saves, state changes, bytes), the highest priority class, and the repeated output. All of it is the HUB's: a node cannot raise it, and nothing here depends on a number the node
    /// supplies. A request that is within its budget but ahead of its pace is HELD (it starts when its turn comes: an honest sender that bursts is only a little late); one beyond the horizon is refused at once, before it is queued (the node's answer is the
    /// non-terminal <c>Refused(Budget)</c>, which a node treats as "back off"). The tables are bounded and forget keys that are at rest. The clock is the REAL monotonic one: a budget protects real resources, not hub time.
    /// <para>The numbers (<see cref="HubLimits"/>) are PLACEHOLDERS chosen far above what an honest node does (the game itself allows a character three value moves a second) and far below what a compromised node can do to the database.</para>
    /// </summary>
    internal sealed class NodeBudgets
    {
        private readonly HubLimits limits;
        private readonly Func<long> paceNowMs;
        private readonly KeyedPacer saves;
        private readonly KeyedPacer changes;
        private readonly Pacer nodeChanges;
        private readonly Pacer nodeBytes;
        private readonly Pacer priority;
        private readonly Pacer proof;
        private readonly TokenBucket repeatOutput;
        private readonly StrikeWindow ceiling;

        public NodeBudgets(HubLimits limits, Func<long> paceNowMs)
        {
            this.limits = limits;
            this.paceNowMs = paceNowMs;
            saves = new KeyedPacer(limits.SavesPerSecondPerCharacter, limits.SaveBurstPerCharacter, limits.MaxPacedCharactersPerNode);
            changes = new KeyedPacer(limits.StateChangesPerSecondPerCharacter, limits.StateChangeBurstPerCharacter, limits.MaxPacedCharactersPerNode);
            nodeChanges = new Pacer(limits.StateChangesPerSecondPerNode, limits.StateChangeBurstPerNode);
            nodeBytes = new Pacer(limits.WriteBytesPerSecondPerNode, limits.WriteBurstBytesPerNode);
            priority = new Pacer(limits.PriorityOpsPerSecondPerNode, limits.PriorityOpsBurstPerNode);
            proof = new Pacer(limits.ReleaseProofReadsPerSecondPerNode, limits.ReleaseProofReadsPerSecondPerNode * 2);
            repeatOutput = new TokenBucket(Math.Max(1, limits.RepeatOutputBurstBytesPerNode), limits.RepeatOutputBytesPerSecondPerNode, paceNowMs);
            ceiling = new StrikeWindow(Math.Max(1, limits.CeilingStrikeHits), limits.CeilingWindowMs);
        }

        public long PaceNowMs => paceNowMs();

        /// <summary>Per-character keys the pacers remember (tests).</summary>
        public int TrackedCharacters => Math.Max(saves.Count, changes.Count);

        /// <summary>
        /// Decides a request before it is queued. <paramref name="wireBytes"/> is its size (what a save costs the write path), <paramref name="deadlineMs"/> its own deadline (a request is never held for more than half of it).
        /// </summary>
        public BudgetVerdict Admit(RpcOp op, LinkRequest req, int wireBytes, long deadlineMs)
        {
            long now = paceNowMs();
            long maxWait = Math.Max(0, Math.Min(limits.PaceHorizonMs, deadlineMs / 2));
            long start = now;
            BudgetKind refused = BudgetKind.None;
            string lane = string.IsNullOrEmpty(req.LaneKey) ? "-" : req.LaneKey;
            bool demoted = false;
            switch (op)
            {
                case RpcOp.RenewLease:
                    demoted = !priority.TryReserve(now, 1, 0, out _);
                    break;
                case RpcOp.AcceptTransfer:
                case RpcOp.AbortTransfer:
                    demoted = !priority.TryReserve(now, 1, 0, out _);
                    if (Reserve(nodeChanges, now, 1, maxWait, BudgetKind.Change, ref start, ref refused))
                        Reserve(changes, lane, now, 1, maxWait, BudgetKind.Change, ref start, ref refused);
                    break;
                case RpcOp.Save:
                    if (Reserve(saves, lane, now, 1, maxWait, BudgetKind.Save, ref start, ref refused))
                        Reserve(nodeBytes, now, wireBytes, maxWait, BudgetKind.Bytes, ref start, ref refused);
                    break;
                case RpcOp.Release:
                case RpcOp.BeginTransfer:
                    if (Reserve(nodeChanges, now, 1, maxWait, BudgetKind.Change, ref start, ref refused) && Reserve(changes, lane, now, 1, maxWait, BudgetKind.Change, ref start, ref refused))
                        Reserve(nodeBytes, now, wireBytes, maxWait, BudgetKind.Bytes, ref start, ref refused);
                    break;
                case RpcOp.AcquireLease:
                    Reserve(nodeChanges, now, 1, maxWait, BudgetKind.Change, ref start, ref refused);
                    break;
                case RpcOp.SaveMany:
                    if (req.Body is RpcSaveMany many)
                    {
                        bool ok = Reserve(nodeChanges, now, many.Items.Count, maxWait, BudgetKind.Change, ref start, ref refused);
                        for (int i = 0; ok && i < many.Items.Count; i++)
                            ok = Reserve(changes, many.Items[i].Token.CharacterId, now, 1, maxWait, BudgetKind.Change, ref start, ref refused);
                        if (ok)
                            Reserve(nodeBytes, now, wireBytes, maxWait, BudgetKind.Bytes, ref start, ref refused);
                    }
                    break;
            }
            if (refused != BudgetKind.None)
                return new BudgetVerdict { Admitted = false, Refused = refused };
            return new BudgetVerdict { Admitted = true, StartAtMs = start, Demoted = demoted };
        }

        private static bool Reserve(Pacer p, long now, double cost, long maxWait, BudgetKind kind, ref long start, ref BudgetKind refused)
        {
            if (!p.TryReserve(now, cost, maxWait, out long at))
            {
                refused = kind;
                return false;
            }
            if (at > start)
                start = at;
            return true;
        }

        private static bool Reserve(KeyedPacer p, string key, long now, double cost, long maxWait, BudgetKind kind, ref long start, ref BudgetKind refused)
        {
            if (!p.TryReserve(string.IsNullOrEmpty(key) ? "-" : key, now, cost, maxWait, out long at))
            {
                refused = kind;
                return false;
            }
            if (at > start)
                start = at;
            return true;
        }

        /// <summary>May a header read look for proof of a release (a bounded number a second: each one is an audit read)?</summary>
        public bool TryTakeProofRead() => proof.TryReserve(paceNowMs(), 1, 0, out _);

        // ---- repeated output (F08): what the hub is made to send AGAIN
        /// <summary>Is there room to send something big again? (Nothing is taken: the answer's size is known only after it was read; <see cref="ChargeRepeat"/> takes it.)</summary>
        public bool RepeatOutputAvailable => repeatOutput.Available > 0;

        /// <summary>Is an answer of <paramref name="bytes"/> small enough to send again without being counted?</summary>
        public bool IsFreeRepeat(long bytes) => bytes <= limits.RepeatOutputFreeBytes;

        /// <summary>Takes <paramref name="bytes"/> from the repeated-output budget (the balance may go below zero: the next big repeat then waits for it to recover).</summary>
        public void ChargeRepeat(long bytes) => repeatOutput.Charge(bytes);

        /// <summary>One budget refusal happened: true when the node has now sat at its ceiling long enough to earn a strike.</summary>
        public bool NoteCeilingHit()
        {
            if (!ceiling.Strike(paceNowMs()))
                return false;
            ceiling.Clear();
            return true;
        }
    }
}
