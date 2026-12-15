using System;
using System.Collections.Generic;
using System.Threading;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// A table of per-subject state that can never grow past its capacity: striped into independent shards (each with its own lock, its own dictionary and its own least-recently-used list), so reports for
    /// different subjects rarely wait for each other and an attacker who invents subject keys can only ever push the oldest quiet entries out. When a shard is full, the victim is the entry of the LOWEST priority
    /// among the oldest few (the least recently used of equals): the owner ranks its entries (a subject that was flagged, kicked or banned outranks one that merely has a score, which outranks a quiet one), so a flood of
    /// invented subjects washes out other invented subjects first and the cheater's record last.
    /// The caller locks the shard it got from <see cref="ShardFor"/> around every use of an entry.
    /// </summary>
    internal sealed class SubjectTable<T> where T : class
    {
        private const int EvictionScan = 8;

        internal sealed class Node
        {
            public string Key;
            public T Value;
            public Node Prev;
            public Node Next;
        }

        internal sealed class Shard
        {
            public readonly object Gate = new object();
            private readonly Dictionary<string, Node> map = new Dictionary<string, Node>(StringComparer.Ordinal);
            private readonly int capacity;
            private readonly SubjectTable<T> owner;
            private Node head; // most recently used
            private Node tail; // least recently used

            internal Shard(SubjectTable<T> owner, int capacity)
            {
                this.owner = owner;
                this.capacity = capacity;
            }

            public int Count => map.Count;

            public int Capacity => capacity;

            /// <summary>The entry for <paramref name="key"/>, created (and the least valuable old one evicted when full) if it is not there. Marks it most recently used. The caller holds <see cref="Gate"/>.</summary>
            public T GetOrCreate(string key, out bool created)
            {
                if (map.TryGetValue(key, out Node n))
                {
                    created = false;
                    MoveToHead(n);
                    return n.Value;
                }
                created = true;
                if (map.Count >= capacity)
                    EvictOne();
                n = new Node { Key = key, Value = owner.factory() };
                map[key] = n;
                PushHead(n);
                Interlocked.Increment(ref owner.count);
                return n.Value;
            }

            /// <summary>The entry if it exists (not marking it used). The caller holds <see cref="Gate"/>.</summary>
            public bool TryGet(string key, out T value)
            {
                if (map.TryGetValue(key, out Node n))
                {
                    value = n.Value;
                    return true;
                }
                value = null;
                return false;
            }

            public bool Remove(string key)
            {
                if (!map.TryGetValue(key, out Node n))
                    return false;
                Unlink(n);
                map.Remove(key);
                Interlocked.Decrement(ref owner.count);
                return true;
            }

            /// <summary>Visits every entry (the caller holds <see cref="Gate"/>; the visitor must not add or remove).</summary>
            public void ForEach(Action<string, T> visit)
            {
                for (Node n = head; n != null; n = n.Next)
                    visit(n.Key, n.Value);
            }

            private void EvictOne()
            {
                Node victim = tail;
                Func<T, int> priority = owner.priority;
                if (priority != null)
                {
                    int lowest = int.MaxValue;
                    int scanned = 0;
                    for (Node n = tail; n != null && scanned < EvictionScan; n = n.Prev, scanned++)
                    {
                        int p = priority(n.Value);
                        if (p < lowest) // strictly lower: of equals the least recently used (the first met from the tail) goes
                        {
                            lowest = p;
                            victim = n;
                            if (p <= 0)
                                break;
                        }
                    }
                }
                if (victim == null)
                    return;
                Unlink(victim);
                map.Remove(victim.Key);
                Interlocked.Decrement(ref owner.count);
                Interlocked.Increment(ref owner.evictions);
                owner.OnEvict?.Invoke();
            }

            private void PushHead(Node n)
            {
                n.Prev = null;
                n.Next = head;
                if (head != null)
                    head.Prev = n;
                head = n;
                if (tail == null)
                    tail = n;
            }

            private void Unlink(Node n)
            {
                if (n.Prev != null)
                    n.Prev.Next = n.Next;
                else
                    head = n.Next;
                if (n.Next != null)
                    n.Next.Prev = n.Prev;
                else
                    tail = n.Prev;
                n.Prev = null;
                n.Next = null;
            }

            private void MoveToHead(Node n)
            {
                if (head == n)
                    return;
                Unlink(n);
                PushHead(n);
            }
        }

        private readonly Shard[] shards;
        private readonly Func<T> factory;
        private readonly Func<T, int> priority;
        private int count;
        private long evictions;
        private Action onEvict;

        /// <summary>Called (outside no lock in particular: keep it to a counter increment) every time an entry is forgotten to make room. Set once, at wiring time.</summary>
        public Action OnEvict
        {
            get => Volatile.Read(ref onEvict);
            set => Volatile.Write(ref onEvict, value);
        }

        /// <param name="capacity">Most entries (split evenly over the shards, rounded down to a multiple of the shard count; at least one each).</param>
        /// <param name="shardCount">Lock stripes.</param>
        /// <param name="factory">Makes an empty state.</param>
        /// <param name="priority">How long an entry should be kept (higher = evicted later; 0 = quiet, first to go); null = plain least recently used.</param>
        public SubjectTable(int capacity, int shardCount, Func<T> factory, Func<T, int> priority = null)
        {
            if (factory == null)
                throw new ArgumentNullException(nameof(factory));
            this.factory = factory;
            this.priority = priority;
            capacity = Math.Max(1, capacity);
            shardCount = Math.Max(1, Math.Min(shardCount, capacity));
            int per = Math.Max(1, capacity / shardCount); // rounded DOWN: the table never holds more than the capacity asked for
            shards = new Shard[shardCount];
            for (int i = 0; i < shards.Length; i++)
                shards[i] = new Shard(this, per);
        }

        public int Count => Volatile.Read(ref count);

        public long Evictions => Interlocked.Read(ref evictions);

        /// <summary>The most entries the table can ever hold.</summary>
        public int Capacity
        {
            get
            {
                int total = 0;
                for (int i = 0; i < shards.Length; i++)
                    total += shards[i].Capacity;
                return total;
            }
        }

        public Shard ShardFor(string key) => shards[(uint)key.GetHashCode() % (uint)shards.Length];

        /// <summary>Visits every shard in turn, holding its lock (for operator screens and tests; never on a hot path).</summary>
        public void ForEachLocked(Action<string, T> visit)
        {
            for (int i = 0; i < shards.Length; i++)
            {
                lock (shards[i].Gate)
                    shards[i].ForEach(visit);
            }
        }
    }

    /// <summary>A token bucket for the engine's own output limits (evidence lines, log lines, events per node). Not thread-safe by itself: callers use it under their own lock.</summary>
    internal struct RateBucket
    {
        private double tokens;
        private long last;
        private double capacity;
        private double perMs;
        private bool init;

        public void Configure(double perSecond, double burst)
        {
            perMs = perSecond / 1000.0;
            capacity = burst < 1 ? 1 : burst;
            tokens = capacity;
            init = false;
        }

        public bool TryTake(long nowMs)
        {
            if (!init)
            {
                init = true;
                last = nowMs;
                tokens = capacity;
            }
            if (nowMs < last)
                last = nowMs; // the clock went back: no free tokens for that
            tokens = Math.Min(capacity, tokens + (nowMs - last) * perMs);
            last = nowMs;
            if (tokens < 1.0)
                return false;
            tokens -= 1.0;
            return true;
        }
    }

    /// <summary>Small numeric helpers shared by the detectors.</summary>
    internal static class Num
    {
        public static long SatAdd(long a, long b)
        {
            long r = unchecked(a + b);
            if (((a ^ r) & (b ^ r)) < 0)
                return a < 0 ? long.MinValue : long.MaxValue;
            return r;
        }

        public static long SatSub(long a, long b)
        {
            long r = unchecked(a - b);
            if (((a ^ b) & (a ^ r)) < 0)
                return a < 0 ? long.MinValue : long.MaxValue;
            return r;
        }

        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

        public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        public static long Clamp(long v, long lo, long hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>The median of the first <paramref name="count"/> values of <paramref name="values"/> (the array is reordered). For an even count, the mean of the two middle values.</summary>
        public static double Median(double[] values, int count)
        {
            if (count <= 0)
                return 0.0;
            // insertion sort: the windows are a few dozen values
            for (int i = 1; i < count; i++)
            {
                double v = values[i];
                int j = i - 1;
                while (j >= 0 && values[j] > v)
                {
                    values[j + 1] = values[j];
                    j--;
                }
                values[j + 1] = v;
            }
            if ((count & 1) == 1)
                return values[count / 2];
            return (values[count / 2 - 1] + values[count / 2]) * 0.5;
        }
    }
}
