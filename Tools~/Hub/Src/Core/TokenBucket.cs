using System;

namespace GameNet.Hub
{
    /// <summary>
    /// A token bucket for ANY number of threads: <c>capacity</c> tokens, refilled at <c>perSecond</c>. The clock is injected (the hub's clock in production, a manual one in tests), so no test ever sleeps to see a bucket refill.
    /// A clock that goes backwards adds nothing and takes nothing away.
    /// </summary>
    public sealed class TokenBucket
    {
        private readonly object gate = new object();
        private readonly double capacity;
        private readonly double perMs;
        private readonly Func<long> nowMs;
        private double tokens;
        private long last;

        public TokenBucket(double capacity, double perSecond, Func<long> nowMs)
        {
            if (capacity < 1)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
            perMs = Math.Max(0, perSecond) / 1000.0;
            this.nowMs = nowMs ?? throw new ArgumentNullException(nameof(nowMs));
            tokens = capacity;
            last = nowMs();
        }

        /// <summary>Takes <paramref name="n"/> tokens when there are that many; false (and nothing taken) otherwise.</summary>
        public bool TryTake(double n = 1.0)
        {
            lock (gate)
            {
                Refill();
                if (tokens < n)
                    return false;
                tokens -= n;
                return true;
            }
        }

        /// <summary>
        /// Takes <paramref name="n"/> tokens even when the bucket holds fewer: the balance goes below zero (never below minus the capacity). For a cost that is only known after the work was done; the next caller checks <see cref="Available"/> against zero
        /// and waits for the balance to recover.
        /// </summary>
        public void Charge(double n)
        {
            if (n <= 0)
                return;
            lock (gate)
            {
                Refill();
                tokens = Math.Max(-capacity, tokens - n);
            }
        }

        /// <summary>Gives back <paramref name="n"/> tokens that were taken for something that then did not happen (never above the capacity; a negative or NaN amount does nothing).</summary>
        public void Refund(double n = 1.0)
        {
            if (!(n > 0))
                return;
            lock (gate)
            {
                Refill();
                tokens = Math.Min(capacity, tokens + n);
            }
        }

        /// <summary>The tokens in the bucket now (negative after a <see cref="Charge"/> that overdrew it).</summary>
        public double Available
        {
            get
            {
                lock (gate)
                {
                    Refill();
                    return tokens;
                }
            }
        }

        private void Refill()
        {
            long now = nowMs();
            if (now > last)
            {
                tokens = Math.Min(capacity, tokens + (now - last) * perMs);
                last = now;
            }
        }
    }

    /// <summary>
    /// A sliding window of event times that trips when it holds <c>threshold</c> events within <c>windowMs</c>. Bounded (it keeps at most <c>threshold</c> times). Used for the strikes that freeze a node.
    /// </summary>
    public sealed class StrikeWindow
    {
        private readonly object gate = new object();
        private readonly long[] times;
        private readonly long windowMs;
        private int next;
        private int count;

        public StrikeWindow(int threshold, long windowMs)
        {
            if (threshold < 1)
                throw new ArgumentOutOfRangeException(nameof(threshold));
            times = new long[threshold];
            this.windowMs = windowMs;
        }

        /// <summary>Records one strike at <paramref name="nowMs"/>; true when the window now holds a full <c>threshold</c> of them (the threshold was reached).</summary>
        public bool Strike(long nowMs)
        {
            lock (gate)
            {
                times[next] = nowMs;
                next = (next + 1) % times.Length;
                if (count < times.Length)
                    count++;
                if (count < times.Length)
                    return false;
                long oldest = long.MaxValue;
                for (int i = 0; i < times.Length; i++)
                    if (times[i] < oldest)
                        oldest = times[i];
                return nowMs - oldest <= windowMs;
            }
        }

        public void Clear()
        {
            lock (gate)
            {
                count = 0;
                next = 0;
            }
        }
    }
}
