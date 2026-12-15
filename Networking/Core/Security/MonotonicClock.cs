using System;
using System.Diagnostics;

namespace GameNet.Security
{
    /// <summary>
    /// The clock every limiter, token bucket, strike ledger, ban list and deadline in the security and account modules runs on by default: a <see cref="Stopwatch"/> measured in WHOLE
    /// MILLISECONDS held in a <c>long</c>. It never goes backwards (the wall clock does: daylight saving, an NTP step, a virtual machine that was paused), it ignores the player's or operator's
    /// clock settings, and a <c>long</c> of milliseconds neither loses resolution nor overflows in any uptime a server will ever have (a <c>float</c> such as Unity's
    /// <c>Time.unscaledTime</c> has fewer than 24 bits of precision: after a few days a whole frame no longer fits between two readings).
    /// <para>Use the WALL clock (<c>SystemClock</c>) only for what is written down and read again later (a ban that survives a restart, a lease expiry in the database): a monotonic reading
    /// means nothing outside this process. Tests inject their own <c>Func&lt;long&gt;</c> so that no test ever sleeps to see a rate limit refill.</para>
    /// <para>The readings start at one hour, not at zero, so that <c>0</c> can still be used as "never" in tables of timestamps.</para>
    /// </summary>
    public static class MonotonicClock
    {
        /// <summary>The value at process start (see the remarks): <c>0</c> stays free to mean "never".</summary>
        public const long StartMs = 3_600_000;

        private static readonly long origin = Stopwatch.GetTimestamp();

        /// <summary>Milliseconds since this process started, plus <see cref="StartMs"/>. Thread-safe, never decreases.</summary>
        public static long NowMs() => StartMs + TicksToMs(Stopwatch.GetTimestamp() - origin, Stopwatch.Frequency);

        /// <summary>
        /// <paramref name="ticks"/> of a timer that ticks <paramref name="frequency"/> times a second, as whole milliseconds. Done as whole seconds plus the remainder: <c>ticks * 1000</c> would overflow a long after
        /// about 106 days of uptime at the 1 GHz a Linux <see cref="Stopwatch"/> ticks at. Public so that the arithmetic can be tested with the ticks of a year.
        /// </summary>
        public static long TicksToMs(long ticks, long frequency)
        {
            if (ticks < 0)
                ticks = 0;
            if (frequency <= 0)
                frequency = 1;
            long seconds = ticks / frequency;
            long rest = ticks % frequency;
            return seconds * 1000 + rest * 1000 / frequency;
        }

        /// <summary>The same clock as a delegate, for the constructors that take a <c>Func&lt;long&gt;</c> (they use this one when given none).</summary>
        public static readonly Func<long> Source = NowMs;
    }
}
