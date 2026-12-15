using System;
using System.Collections.Generic;
using GameNet.Cluster;

namespace GameNet.Hub
{
    public enum AdmitKind
    {
        /// <summary>A request the hub has not seen: it is now remembered as queued and may run (exactly once).</summary>
        New,
        /// <summary>The same id is queued or running: answer InFlight.</summary>
        InFlight,
        /// <summary>The same id finished: answer with the stored response (a duplicate never runs again).</summary>
        Done,
        /// <summary>The id was tombstoned (discarded, or resolved as "never ran"): it will never run.</summary>
        Tombstoned,
        /// <summary>The id is at or below what the node acknowledged (or what the table already forgot): a replay, refused.</summary>
        Replayed,
        /// <summary>The node's table is full (entries or bytes): back off. Nothing was remembered.</summary>
        Busy,
    }

    /// <summary>What <see cref="RequestLedger.Admit"/> decided.</summary>
    public struct LedgerAdmit
    {
        public AdmitKind Kind;
        /// <summary>The stored response (only with <see cref="AdmitKind.Done"/>).</summary>
        public LinkResponse Stored;
        /// <summary>The encoded size of the stored response (only with <see cref="AdmitKind.Done"/>): what sending it again costs.</summary>
        public long StoredBytes;
    }

    public enum ResolveKind
    {
        Executed,
        NotExecuted,
        InFlight,
        Unknown,
    }

    /// <summary>What <see cref="RequestLedger.Resolve"/> decided (the hub maps it to a <c>Resolved</c> message).</summary>
    public struct LedgerResolve
    {
        public ResolveKind Kind;
        /// <summary>The stored response (only with <see cref="ResolveKind.Executed"/>).</summary>
        public LinkResponse Stored;
        /// <summary>The encoded size of the stored response (only with <see cref="ResolveKind.Executed"/>).</summary>
        public long StoredBytes;
    }

    /// <summary>
    /// The exactly-once memory of ONE node incarnation (request ids restart at 1 per incarnation, so a new incarnation gets a new ledger; a link flap keeps it). <c>(incarnation, requestId) -&gt; result</c> is kept until the node acknowledges it
    /// (<c>ackedUpTo</c> on requests and heartbeats) or 2 x T_lease have passed, and it is BOUNDED: at most <c>maxEntries</c> results and about <c>maxBytes</c> of them (a node over its bound is answered Busy, the hub never grows without limit), and at most
    /// <c>maxTombstones</c> tombstones (the oldest id is forgotten first, and the FLOOR rises to it: every id at or below the floor that the table does not hold is refused, so a forgotten tombstone can never become a request that runs).
    /// <para><b>The floor.</b> The highest id the table has let go of (acknowledged, aged out, evicted). An id that is not in the table and is at or below the floor is a replay: it is refused, never executed. This is what makes "forgotten" safe.</para>
    /// <para><b>Resolve.</b> An id that is held answers from its state; an id the hub has no entry for answers <c>NotExecuted</c> AND is tombstoned (so the request, if it still arrives, never runs) when the ledger has the node's WHOLE history (<c>completeHistory</c>);
    /// a ledger made when an incarnation RESUMED on a hub that restarted knows nothing before it and answers <c>Unknown</c> (the node reads before it repeats anything that is not idempotent).</para>
    /// Thread-safe (one lock; no call into other objects while it is held).
    /// </summary>
    public sealed class RequestLedger
    {
        private enum EntryState
        {
            Queued,
            Running,
            Done,
        }

        private sealed class Entry
        {
            public ulong Id;
            public EntryState State;
            public LinkResponse Response;
            public long Bytes;
            public long DoneAtMs;
            /// <summary>The request ran but the database could not say whether its write landed (a statement that was still running at its deadline): finished, with NO answer to give. Resolve says Unknown; a duplicate is InFlight.</summary>
            public bool Unknown;
        }

        private readonly object gate = new object();
        private readonly SortedDictionary<ulong, Entry> entries = new SortedDictionary<ulong, Entry>();
        private readonly SortedSet<ulong> tombs = new SortedSet<ulong>();
        private readonly Queue<KeyValuePair<ulong, long>> doneOrder = new Queue<KeyValuePair<ulong, long>>();
        private readonly Queue<KeyValuePair<ulong, long>> tombOrder = new Queue<KeyValuePair<ulong, long>>();
        private readonly int maxEntries;
        private readonly long maxBytes;
        private readonly int maxTombstones;
        private readonly Func<long> nowMs;
        private ulong floor;
        private ulong highest;
        private long bytes;

        public RequestLedger(int maxEntries, long maxBytes, int maxTombstones, bool completeHistory, Func<long> nowMs)
        {
            this.maxEntries = Math.Max(1, maxEntries);
            this.maxBytes = Math.Max(1, maxBytes);
            this.maxTombstones = Math.Max(1, maxTombstones);
            CompleteHistory = completeHistory;
            this.nowMs = nowMs ?? throw new ArgumentNullException(nameof(nowMs));
        }

        /// <summary>This ledger has seen every request of the incarnation since the incarnation began (false: it was made when the incarnation resumed on a hub that had no memory of it).</summary>
        public bool CompleteHistory { get; }

        /// <summary>Results held (queued, running and finished).</summary>
        public int Count
        {
            get
            {
                lock (gate)
                    return entries.Count;
            }
        }

        public int Tombstones
        {
            get
            {
                lock (gate)
                    return tombs.Count;
            }
        }

        /// <summary>Bytes of the stored responses (as encoded).</summary>
        public long Bytes
        {
            get
            {
                lock (gate)
                    return bytes;
            }
        }

        public ulong Floor
        {
            get
            {
                lock (gate)
                    return floor;
            }
        }

        public ulong HighestSeen
        {
            get
            {
                lock (gate)
                    return highest;
            }
        }

        /// <summary>Decides what to do with a request id (see <see cref="AdmitKind"/>). For <see cref="AdmitKind.New"/> the id is remembered as queued.</summary>
        public LedgerAdmit Admit(ulong id)
        {
            lock (gate)
            {
                if (entries.TryGetValue(id, out Entry e))
                    return e.State == EntryState.Done && !e.Unknown ? new LedgerAdmit { Kind = AdmitKind.Done, Stored = e.Response, StoredBytes = e.Bytes } : new LedgerAdmit { Kind = AdmitKind.InFlight };
                if (tombs.Contains(id))
                    return new LedgerAdmit { Kind = AdmitKind.Tombstoned };
                if (id <= floor)
                    return new LedgerAdmit { Kind = AdmitKind.Replayed };
                if (entries.Count >= maxEntries || bytes >= maxBytes)
                    return new LedgerAdmit { Kind = AdmitKind.Busy };
                entries[id] = new Entry { Id = id, State = EntryState.Queued };
                if (id > highest)
                    highest = id;
                return new LedgerAdmit { Kind = AdmitKind.New };
            }
        }

        public void MarkRunning(ulong id)
        {
            lock (gate)
            {
                if (entries.TryGetValue(id, out Entry e) && e.State == EntryState.Queued)
                    e.State = EntryState.Running;
            }
        }

        /// <summary>
        /// The request finished: its response is stored (so a duplicate gets it and a resolve finds it). False when the entry is gone (the node acknowledged it while it ran): the response may still be sent, it is no longer remembered.
        /// </summary>
        public bool Complete(ulong id, LinkResponse response, long encodedBytes)
        {
            lock (gate)
            {
                if (!entries.TryGetValue(id, out Entry e))
                    return false;
                e.State = EntryState.Done;
                e.Response = response;
                e.Bytes = Math.Max(0, encodedBytes);
                long now = nowMs();
                e.DoneAtMs = now;
                bytes += e.Bytes;
                if (id <= floor)
                {
                    bytes -= e.Bytes;
                    entries.Remove(id);
                    return false;
                }
                doneOrder.Enqueue(new KeyValuePair<ulong, long>(id, now));
                CompactLocked();
                return true;
            }
        }

        /// <summary>
        /// The request ran, but the database cannot say whether its write landed (DbUnavailableException with OutcomeUnknown: a statement that was still running at its deadline, which may land later). NO answer is true, so none is stored: the entry is finished
        /// (it counts against the bounds and is acknowledged, aged out and pruned like any result), a <c>ResolveRequest</c> answers Unknown (the node READS before it repeats anything that is not idempotent: spec E3) and a duplicate of the request is answered InFlight.
        /// False when the entry is gone (the node acknowledged it while it ran).
        /// </summary>
        public bool CompleteUnknown(ulong id)
        {
            lock (gate)
            {
                if (!entries.TryGetValue(id, out Entry e))
                    return false;
                bytes -= e.State == EntryState.Done ? e.Bytes : 0;
                e.State = EntryState.Done;
                e.Unknown = true;
                e.Response = null;
                e.Bytes = 0;
                long now = nowMs();
                e.DoneAtMs = now;
                if (id <= floor)
                {
                    entries.Remove(id);
                    return false;
                }
                doneOrder.Enqueue(new KeyValuePair<ulong, long>(id, now));
                CompactLocked();
                return true;
            }
        }

        /// <summary>A request that was admitted but could not be taken after all (a per-link bound was hit): forget the id entirely, so that the node may send it again. Only a queued entry is forgotten.</summary>
        public void Forget(ulong id)
        {
            lock (gate)
            {
                if (entries.TryGetValue(id, out Entry e) && e.State == EntryState.Queued)
                    entries.Remove(id);
            }
        }

        /// <summary>A request that was queued and will NEVER run (its link closed, its deadline passed): remove it and remember the id as a tombstone.</summary>
        public void Tombstone(ulong id)
        {
            lock (gate)
            {
                if (entries.TryGetValue(id, out Entry e))
                {
                    if (e.State == EntryState.Done)
                        return; // it ran: never un-run it
                    entries.Remove(id);
                }
                AddTomb(id);
            }
        }

        private void AddTomb(ulong id)
        {
            if (id <= floor)
                return; // already refused as a replay
            if (!tombs.Add(id))
                return;
            tombOrder.Enqueue(new KeyValuePair<ulong, long>(id, nowMs()));
            if (id > highest)
                highest = id;
            while (tombs.Count > maxTombstones)
            {
                ulong lowest = tombs.Min;
                tombs.Remove(lowest);
                if (lowest > floor)
                    floor = lowest; // forgotten, therefore refused: nothing at or below the floor that is not held can run
            }
            CompactLocked();
        }

        /// <summary>The age queues remember an id until it ages out, but an id that an acknowledgement (or the tombstone bound) already removed stays in them as a stale pair. Without this a fast node would make them grow with its RATE for 2 x T_lease, not with the bounds: when a queue holds more than twice what its table may hold it is rebuilt from the live entries (amortised O(1) per call).</summary>
        private void CompactLocked()
        {
            if (doneOrder.Count > 2 * maxEntries + 64)
            {
                var keep = new Queue<KeyValuePair<ulong, long>>(entries.Count + 16);
                foreach (KeyValuePair<ulong, long> pair in doneOrder)
                    if (entries.TryGetValue(pair.Key, out Entry e) && e.State == EntryState.Done && e.DoneAtMs == pair.Value)
                        keep.Enqueue(pair);
                doneOrder.Clear();
                foreach (KeyValuePair<ulong, long> pair in keep)
                    doneOrder.Enqueue(pair);
            }
            if (tombOrder.Count > 2 * maxTombstones + 64)
            {
                var keep = new Queue<KeyValuePair<ulong, long>>(tombs.Count + 16);
                foreach (KeyValuePair<ulong, long> pair in tombOrder)
                    if (tombs.Contains(pair.Key))
                        keep.Enqueue(pair);
                tombOrder.Clear();
                foreach (KeyValuePair<ulong, long> pair in keep)
                    tombOrder.Enqueue(pair);
            }
        }

        /// <summary>Length of the two age queues (a test reads it: they must stay within a small multiple of the table bounds).</summary>
        internal int AgeQueueLength
        {
            get
            {
                lock (gate)
                    return doneOrder.Count + tombOrder.Count;
            }
        }

        /// <summary>The answer to <c>ResolveRequest</c>.</summary>
        public LedgerResolve Resolve(ulong id)
        {
            lock (gate)
            {
                if (entries.TryGetValue(id, out Entry e))
                {
                    if (e.State != EntryState.Done)
                        return new LedgerResolve { Kind = ResolveKind.InFlight };
                    if (e.Unknown)
                        return new LedgerResolve { Kind = ResolveKind.Unknown };
                    return e.Response.Outcome == RpcOutcome.Executed
                        ? new LedgerResolve { Kind = ResolveKind.Executed, Stored = e.Response, StoredBytes = e.Bytes }
                        : new LedgerResolve { Kind = ResolveKind.NotExecuted };
                }
                if (tombs.Contains(id))
                    return new LedgerResolve { Kind = ResolveKind.NotExecuted };
                if (id <= floor || !CompleteHistory)
                    return new LedgerResolve { Kind = ResolveKind.Unknown };
                AddTomb(id);
                return new LedgerResolve { Kind = ResolveKind.NotExecuted };
            }
        }

        /// <summary>The node has fully processed the responses up to <paramref name="upTo"/> (never more than the highest id it has sent): forget the finished ones and raise the floor. Returns how many results were dropped.</summary>
        public int Ack(ulong upTo)
        {
            lock (gate)
            {
                ulong up = Math.Min(upTo, highest);
                if (up <= floor)
                    return 0;
                floor = up;
                int dropped = 0;
                List<ulong> remove = null;
                foreach (KeyValuePair<ulong, Entry> kv in entries)
                {
                    if (kv.Key > up)
                        break;
                    if (kv.Value.State == EntryState.Done)
                    {
                        if (remove == null)
                            remove = new List<ulong>();
                        remove.Add(kv.Key);
                    }
                }
                if (remove != null)
                    foreach (ulong id in remove)
                    {
                        bytes -= entries[id].Bytes;
                        entries.Remove(id);
                        dropped++;
                    }
                if (tombs.Count > 0 && tombs.Min <= up)
                {
                    var old = new List<ulong>(tombs.GetViewBetween(0, up));
                    foreach (ulong id in old)
                        tombs.Remove(id);
                }
                return dropped;
            }
        }

        /// <summary>Forgets what is older than <paramref name="retentionMs"/> (2 x T_lease): finished results and tombstones, in the order they were made. The floor rises to the highest id forgotten. Returns how many were dropped.</summary>
        public int Prune(long retentionMs)
        {
            lock (gate)
            {
                long now = nowMs();
                int dropped = 0;
                while (doneOrder.Count > 0 && doneOrder.Peek().Value + retentionMs <= now)
                {
                    KeyValuePair<ulong, long> head = doneOrder.Dequeue();
                    if (entries.TryGetValue(head.Key, out Entry e) && e.State == EntryState.Done && e.DoneAtMs == head.Value)
                    {
                        bytes -= e.Bytes;
                        entries.Remove(head.Key);
                        dropped++;
                        if (head.Key > floor)
                            floor = head.Key;
                    }
                }
                while (tombOrder.Count > 0 && tombOrder.Peek().Value + retentionMs <= now)
                {
                    KeyValuePair<ulong, long> head = tombOrder.Dequeue();
                    if (tombs.Remove(head.Key))
                    {
                        dropped++;
                        if (head.Key > floor)
                            floor = head.Key;
                    }
                }
                return dropped;
            }
        }

        /// <summary>The highest id N such that every request up to N is finished or tombstoned as far as this table knows (what the Welcome reports as "executed up to").</summary>
        public ulong ContiguousFinishedUpTo()
        {
            lock (gate)
            {
                ulong n = floor;
                int guard = entries.Count + tombs.Count + 1;
                while (guard-- > 0)
                {
                    ulong next = n + 1;
                    if ((entries.TryGetValue(next, out Entry e) && e.State == EntryState.Done) || tombs.Contains(next))
                        n = next;
                    else
                        break;
                }
                return n;
            }
        }
    }
}
