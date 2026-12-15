using System;

namespace GameNet.Hub
{
    /// <summary>
    /// The database service's circuit breaker: after <c>threshold</c> consecutive database failures it OPENS and every database operation fails fast (no queueing behind a dead database: the node gets <c>Unavailable</c> at once and backs off); after a cool-down (with jitter) ONE probe
    /// call is let through and its outcome closes or re-opens the breaker. Any success resets the count (a database that answers is not down). Thread-safe.
    /// </summary>
    public sealed class DbBreaker
    {
        private enum State
        {
            Closed,
            Open,
            HalfOpen,
        }

        private readonly object gate = new object();
        private readonly int threshold;
        private readonly long openMs;
        private readonly long jitterMs;
        private readonly Func<long> nowMs;
        private readonly Action<bool> onChange;
        private readonly Random rng = new Random(12345);
        private State state = State.Closed;
        private int failures;
        private long openUntil;
        private bool probeInFlight;
        private long opens;

        public DbBreaker(int threshold, long openMs, long jitterMs, Func<long> nowMs, Action<bool> onChange = null)
        {
            this.threshold = Math.Max(1, threshold);
            this.openMs = Math.Max(0, openMs);
            this.jitterMs = Math.Max(0, jitterMs);
            this.nowMs = nowMs ?? throw new ArgumentNullException(nameof(nowMs));
            this.onChange = onChange;
        }

        public bool IsOpen
        {
            get
            {
                lock (gate)
                    return state != State.Closed;
            }
        }

        /// <summary>How many times the breaker opened.</summary>
        public long Opens
        {
            get
            {
                lock (gate)
                    return opens;
            }
        }

        /// <summary>May a database call proceed? <paramref name="probe"/>: it is the one call let through after the cool-down.</summary>
        public bool TryEnter(out bool probe)
        {
            probe = false;
            lock (gate)
            {
                if (state == State.Closed)
                    return true;
                if (state == State.Open)
                {
                    if (nowMs() < openUntil)
                        return false;
                    state = State.HalfOpen;
                    probeInFlight = false;
                }
                if (probeInFlight)
                    return false;
                probeInFlight = true;
                probe = true;
                return true;
            }
        }

        public void Success()
        {
            bool changed = false;
            lock (gate)
            {
                failures = 0;
                if (state != State.Closed)
                {
                    state = State.Closed;
                    changed = true;
                }
                probeInFlight = false;
            }
            if (changed)
                Notify(false);
        }

        public void Failure()
        {
            bool changed = false;
            lock (gate)
            {
                failures++;
                if (state == State.HalfOpen || (state == State.Closed && failures >= threshold))
                {
                    changed = state == State.Closed;
                    state = State.Open;
                    openUntil = nowMs() + openMs + (jitterMs > 0 ? (long)(rng.NextDouble() * jitterMs) : 0);
                    opens++;
                }
                probeInFlight = false;
            }
            if (changed)
                Notify(true);
        }

        /// <summary>A probe that did not touch the database after all (it was refused before): let the next call be the probe.</summary>
        public void CancelProbe()
        {
            lock (gate)
                probeInFlight = false;
        }

        private void Notify(bool open)
        {
            try
            {
                onChange?.Invoke(open);
            }
            catch (Exception)
            {
            }
        }
    }
}
