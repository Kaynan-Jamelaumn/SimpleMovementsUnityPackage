using System;
using System.Collections.Generic;

namespace GameNet.Hub
{
    /// <summary>What <see cref="ClientTable.TryOpen"/> decided.</summary>
    public enum ClientOpenResult
    {
        Ok,
        /// <summary>The key is not above every key the link used before: a connection key is never reused (a node that reuses one is hostile or broken).</summary>
        Reused,
        /// <summary>The link already has the most connections it may have.</summary>
        TooMany,
    }

    /// <summary>
    /// The client connections ONE link has open, BOUNDED in count (a node cannot grow the hub's tables by inventing connections) and in bytes and frames per second (token buckets), with the strictly-increasing rule for connection keys (spec B: "never reused in the node's life").
    /// Messages about a connection the link never opened (or already closed) are counted as a RATE (a minute's worth: an innocent race now and then never adds up); the handler closes the link when they pile up. A connection the HUB ended
    /// (<see cref="EndedByHub"/>: a Kick or Closed gateway event) is forgotten at once and its key remembered for a while, so that what the node still says about it is not counted as a message about a connection that never existed. Thread-safe.
    /// </summary>
    public sealed class ClientTable
    {
        private readonly object gate = new object();
        private readonly HashSet<long> open = new HashSet<long>();
        private readonly int maxConnections;
        private readonly int maxUnknown;
        /// <summary>Keys of connections the hub ended that are remembered (a bounded ring: the oldest is forgotten first).</summary>
        public const int EndedRing = 256;

        private readonly TokenBucket frames;
        private readonly TokenBucket bytes;
        private readonly TokenBucket unknownRate;
        private readonly HashSet<long> endedSet = new HashSet<long>();
        private readonly Queue<long> endedOrder = new Queue<long>();
        private long highest;
        private long openedTotal;

        public ClientTable(int maxConnections, int maxUnknown, double framesPerSecond, double bytesPerSecond, Func<long> nowMs)
        {
            this.maxConnections = Math.Max(1, maxConnections);
            this.maxUnknown = Math.Max(1, maxUnknown);
            frames = new TokenBucket(Math.Max(2, 2 * framesPerSecond), framesPerSecond, nowMs);
            bytes = new TokenBucket(Math.Max(16 * 1024, 2 * bytesPerSecond), bytesPerSecond, nowMs);
            unknownRate = new TokenBucket(this.maxUnknown, this.maxUnknown / 60.0, nowMs); // maxUnknown a minute, and a burst of as many
        }

        public int Count
        {
            get
            {
                lock (gate)
                    return open.Count;
            }
        }

        /// <summary>Connections ever opened on this link (a counter).</summary>
        public long OpenedTotal
        {
            get
            {
                lock (gate)
                    return openedTotal;
            }
        }

        public ClientOpenResult TryOpen(long connKey)
        {
            lock (gate)
            {
                if (connKey <= highest)
                    return ClientOpenResult.Reused;
                highest = connKey; // even a refused key is used up: it can never be opened later
                if (open.Count >= maxConnections)
                    return ClientOpenResult.TooMany;
                open.Add(connKey);
                openedTotal++;
                return ClientOpenResult.Ok;
            }
        }

        public bool IsOpen(long connKey)
        {
            lock (gate)
                return open.Contains(connKey);
        }

        /// <summary>The connection ended. False when it was not open.</summary>
        public bool Close(long connKey)
        {
            lock (gate)
                return open.Remove(connKey);
        }

        /// <summary>Takes one frame of <paramref name="length"/> bytes from the link's frame and byte budgets. False when either is spent (the frame is dropped).</summary>
        public bool TryTakeFrame(int length)
        {
            if (!frames.TryTake(1.0))
                return false;
            return bytes.TryTake(Math.Max(1, length));
        }

        /// <summary>
        /// The HUB ended the connection (a Kick or Closed gateway event): it is forgotten now (its slot is free) and its key is remembered in a bounded ring. False when it was not open (a key the link never opened, or one already forgotten): it is remembered all the same.
        /// </summary>
        public bool EndedByHub(long connKey)
        {
            lock (gate)
            {
                bool wasOpen = open.Remove(connKey);
                if (endedSet.Add(connKey))
                {
                    endedOrder.Enqueue(connKey);
                    while (endedOrder.Count > EndedRing)
                        endedSet.Remove(endedOrder.Dequeue());
                }
                return wasOpen;
            }
        }

        /// <summary>Did the hub itself end this connection a short while ago (so that a message about it is no mistake of the node)?</summary>
        public bool WasEndedByHub(long connKey)
        {
            lock (gate)
                return endedSet.Contains(connKey);
        }

        /// <summary>Counts a message about an unknown connection; true once the link has sent more than <c>maxUnknown</c> of them within a minute (the handler closes it).</summary>
        public bool NoteUnknown() => !unknownRate.TryTake(1.0);

        public IReadOnlyList<long> Snapshot()
        {
            lock (gate)
                return new List<long>(open);
        }
    }
}
