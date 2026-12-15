using System;
using System.Diagnostics;
using GameNet.Security;

namespace GameNet.Persistence
{
    /// <summary>
    /// The clock a game server measures INTERVALS with: how long ago did the database last confirm a lease, when is the next renewal due, when does a parked hand-off give up.
    /// It counts whole milliseconds from an arbitrary origin, never steps and never goes backwards (the wall clock does: an NTP step, a virtual machine that was paused, a
    /// daylight-saving change), so none of the safety margins of the lease protocol can be eaten by somebody changing the time. Its readings mean nothing outside the process: they are
    /// never written down and never sent (the wire carries durations; only the hub's clock decides when a lease, a ticket or a grant is alive - DESIGN2 3.2).
    /// </summary>
    public interface IMonotonicClock
    {
        /// <summary>Milliseconds since an arbitrary origin; never decreases.</summary>
        long NowMs { get; }
    }

    /// <summary>The real monotonic clock: a <see cref="Stopwatch"/> (shared with the security modules, so one process has one time base).</summary>
    public sealed class StopwatchMonotonicClock : IMonotonicClock
    {
        public static readonly StopwatchMonotonicClock Instance = new StopwatchMonotonicClock();

        public long NowMs => MonotonicClock.NowMs();
    }

    /// <summary>
    /// Reads an <see cref="IClock"/> as a monotonic clock. This is what a test that drives one virtual clock (a <see cref="ManualClock"/>) gets: the one clock IS the time, so Stage 1 tests, which
    /// move time with <c>clock.Advance</c>, keep working. A test that wants the wall clock to step or run fast while the monotonic one does not passes its own <see cref="IMonotonicClock"/>.
    /// </summary>
    public sealed class ClockAsMonotonic : IMonotonicClock
    {
        private readonly IClock clock;

        public ClockAsMonotonic(IClock clock)
        {
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        public long NowMs => clock.NowMs;
    }

    /// <summary>A monotonic clock that moves only when told to (tests, simulations). It refuses to go back.</summary>
    public sealed class ManualMonotonicClock : IMonotonicClock
    {
        private long now;

        public ManualMonotonicClock(long startMs = 3_600_000)
        {
            now = startMs;
        }

        public long NowMs => System.Threading.Interlocked.Read(ref now);

        public void Advance(long ms)
        {
            if (ms < 0)
                throw new ArgumentOutOfRangeException(nameof(ms), "a monotonic clock never goes back");
            System.Threading.Interlocked.Add(ref now, ms);
        }
    }

    /// <summary>
    /// A server process: its id, the generation the database (or the hub) gave this start of it, and a random id of THIS incarnation. In a cluster the hub assigns the generation inside node
    /// authentication and hands it to the node; the node's <see cref="SessionManager"/> is given the identity instead of registering itself.
    /// </summary>
    public sealed class HostIdentity
    {
        public readonly string ServerId;
        public readonly long Generation;
        /// <summary>A random id made once per process start (what lets the hub tell a reconnect of this process from a second process with the same id).</summary>
        public readonly string Incarnation;

        public HostIdentity(string serverId, long generation, string incarnation)
        {
            if (string.IsNullOrWhiteSpace(serverId))
                throw new ArgumentException("A server id is needed.", nameof(serverId));
            if (generation <= 0)
                throw new ArgumentOutOfRangeException(nameof(generation), "a generation starts at 1");
            ServerId = serverId;
            Generation = generation;
            Incarnation = incarnation ?? "";
        }

        public override string ToString() => ServerId + "#" + Generation + (Incarnation.Length > 0 ? "@" + Incarnation.Substring(0, Math.Min(8, Incarnation.Length)) : "");
    }
}
