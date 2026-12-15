using System;
using System.Globalization;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub
{
    /// <summary>
    /// The two readings the hub's clock is made from. The WALL reading (Unix milliseconds) is taken ONCE, at start; everything after that follows the MONOTONIC reading, so a step of the wall clock
    /// (an NTP correction, a virtual machine that was paused, an operator typing a date) cannot change what the hub believes about leases, tickets, grants and deadlines. Tests supply their own.
    /// </summary>
    public interface IHubTimeSource
    {
        /// <summary>The wall clock, Unix milliseconds. It may step in either direction.</summary>
        long WallNowMs { get; }

        /// <summary>A monotonic clock in milliseconds (any origin). It never goes backwards.</summary>
        long MonotonicMs { get; }
    }

    /// <summary>The operating system's clocks.</summary>
    public sealed class SystemTimeSource : IHubTimeSource
    {
        public static readonly SystemTimeSource Instance = new SystemTimeSource();

        public long WallNowMs => UnixTime.NowMs();

        public long MonotonicMs => MonotonicClock.NowMs();
    }

    /// <summary>
    /// A time source that moves only when told to (tests and simulations). <see cref="Advance"/> moves BOTH readings (time passes); <see cref="StepWall"/> moves only the wall reading (an operator or NTP changed the clock);
    /// <see cref="StepMonotonic"/> never goes backwards.
    /// </summary>
    public sealed class ManualTimeSource : IHubTimeSource
    {
        private long wall;
        private long mono;

        public ManualTimeSource(long wallStartMs = 1_700_000_000_000L, long monotonicStartMs = 1_000_000L)
        {
            wall = wallStartMs;
            mono = monotonicStartMs;
        }

        public long WallNowMs => System.Threading.Interlocked.Read(ref wall);

        public long MonotonicMs => System.Threading.Interlocked.Read(ref mono);

        /// <summary>Time passes: both readings move forward by <paramref name="ms"/> (negative values are refused: a monotonic clock does not go back).</summary>
        public void Advance(long ms)
        {
            if (ms < 0)
                throw new ArgumentOutOfRangeException(nameof(ms), "Time does not run backwards: use StepWall for a wall-clock correction.");
            System.Threading.Interlocked.Add(ref wall, ms);
            System.Threading.Interlocked.Add(ref mono, ms);
        }

        /// <summary>The WALL clock jumps by <paramref name="deltaMs"/> (either sign) and nothing else changes.</summary>
        public void StepWall(long deltaMs) => System.Threading.Interlocked.Add(ref wall, deltaMs);
    }

    /// <summary>The outcome of <see cref="HubClock.CheckStart"/>.</summary>
    public sealed class ClockCheck
    {
        public bool Ok { get; }
        public long WallNowMs { get; }
        /// <summary>The database's high-water mark (0 when none was ever written).</summary>
        public long LastSeenMs { get; }
        /// <summary>How far the wall clock is behind the mark (0 when it is not).</summary>
        public long BehindMs { get; }
        /// <summary>Empty when <see cref="Ok"/>; otherwise what is wrong AND what to do about it. Never contains a secret.</summary>
        public string Message { get; }

        public ClockCheck(bool ok, long wallNowMs, long lastSeenMs, long behindMs, string message)
        {
            Ok = ok;
            WallNowMs = wallNowMs;
            LastSeenMs = lastSeenMs;
            BehindMs = behindMs;
            Message = message ?? "";
        }

        /// <summary>Throws <see cref="InvalidOperationException"/> with <see cref="Message"/> when the check refused.</summary>
        public void ThrowIfRefused()
        {
            if (!Ok)
                throw new InvalidOperationException(Message);
        }
    }

    /// <summary>
    /// THE hub clock (spec K, DESIGN2 3.2): wall time anchored ONCE plus a monotonic reading, so <see cref="NowMs"/> never steps. Everything the hub writes to the database (a lease expiry, a ticket, a grant) and every deadline it measures uses this
    /// clock, never a time a node could supply (the wire has none). <see cref="CheckStart"/> refuses to start a hub whose wall clock is behind the last moment the database saw a hub (<see cref="LastSeenPersister"/> keeps that mark): a clock that
    /// went back would make every lease and ticket in the database live longer than it was meant to.
    /// </summary>
    public sealed class HubClock : IClock
    {
        /// <summary>How far behind its high-water mark the wall clock may be at start (NTP corrections are small; a real step backwards is not): a PLACEHOLDER, an operator may change it.</summary>
        public const long DefaultToleranceMs = 30_000;

        /// <summary>The longest a hub restart is assumed to have taken: the clock is anchored no later than the database's last-seen mark plus this (a PLACEHOLDER, below the lease time so that a lease renewed just before the restart is still live after it).</summary>
        public const long DefaultRestartGapMs = 30_000;

        private readonly IHubTimeSource source;
        private long anchorWallMs;
        private readonly long anchorMonoMs;
        private long restartAdjustMs;

        public HubClock(IHubTimeSource source = null)
        {
            this.source = source ?? SystemTimeSource.Instance;
            anchorWallMs = this.source.WallNowMs;
            anchorMonoMs = this.source.MonotonicMs;
        }

        /// <summary>
        /// Called ONCE, at start, with the database's last-seen mark: the clock is anchored at the earlier of the wall clock and <c>lastSeen + maxGapMs</c>. A step of the box's clock FORWARD that coincides with a restart (NTP at boot is the typical case) would otherwise
        /// make every lease in the database older than it is, and another node could take a character whose holder renewed it seconds ago and still plays it (its freeze rule runs on a monotonic clock). The price is bounded and in the safe direction: after a restart that
        /// really took longer than the gap, leases look younger than they are (a dead holder's character is taken a little later), and times the hub writes lag the wall clock by the difference until the next restart. A mark of 0 (a new database) changes nothing.
        /// </summary>
        public void AnchorAfterRestart(long lastSeenMs, long maxGapMs = DefaultRestartGapMs, long plausibleStepMs = 600_000)
        {
            if (lastSeenMs <= 0)
                return;
            long cap = lastSeenMs + Math.Max(0, maxGapMs);
            long now = anchorWallMs + Math.Max(0, source.MonotonicMs - anchorMonoMs);
            if (now <= cap)
                return;
            if (now - lastSeenMs > plausibleStepMs)
                return; // the hub was away longer than any clock step at boot is plausible: every lease ran out by itself, so the wall clock is trusted (a long outage must not leave the hub's time lagging for days)
            long shift = now - cap;
            anchorWallMs -= shift;
            System.Threading.Interlocked.Add(ref restartAdjustMs, shift);
        }

        /// <summary>How far <see cref="AnchorAfterRestart"/> moved the clock back (0 = not at all).</summary>
        public long RestartAdjustMs => System.Threading.Interlocked.Read(ref restartAdjustMs);

        /// <summary>Unix milliseconds: the wall time at start plus the monotonic time since. Never steps, never goes backwards.</summary>
        public long NowMs => anchorWallMs + Math.Max(0, source.MonotonicMs - anchorMonoMs);

        /// <summary>Milliseconds since this clock was made (monotonic).</summary>
        public long UptimeMs => Math.Max(0, source.MonotonicMs - anchorMonoMs);

        /// <summary>The wall time this clock started from.</summary>
        public long StartedWallMs => anchorWallMs;

        public IHubTimeSource Source => source;

        /// <summary>
        /// Reads the database's high-water mark and refuses when the wall clock is behind it by more than <paramref name="toleranceMs"/>. The message says what to do. A database that cannot be read is a refusal too (the hub could not start anyway,
        /// and the text carries no connection detail).
        /// </summary>
        public static ClockCheck CheckStart(IHubDatabase db, IHubTimeSource wall = null, long toleranceMs = DefaultToleranceMs)
        {
            if (db == null)
                throw new ArgumentNullException(nameof(db));
            long now = (wall ?? SystemTimeSource.Instance).WallNowMs;
            long last;
            try
            {
                last = db.GetLastSeenMs();
            }
            catch (DbUnavailableException)
            {
                return new ClockCheck(false, now, 0, 0, "The hub could not read the database's last-seen time, so it cannot check its clock: fix the database connection and start again.");
            }
            long behind = last - now;
            if (behind > Math.Max(0, toleranceMs))
            {
                string text = "The wall clock is " + Seconds(behind) + " s behind the last moment this database saw a hub (clock " + Iso(now) + ", database " + Iso(last)
                    + "). A hub that starts like this would give leases and tickets a longer life than intended. Set the machine's clock right (check NTP) and start again; if the clock is right and the database's mark is wrong"
                    + " (a restore of a backup taken in the future), an operator can correct it with 'sm-hub post-restore'.";
                return new ClockCheck(false, now, last, behind, text);
            }
            return new ClockCheck(true, now, last, Math.Max(0, behind), "");
        }

        private static string Seconds(long ms) => (ms / 1000).ToString(CultureInfo.InvariantCulture);

        private static string Iso(long unixMs)
        {
            try
            {
                return UnixTime.ToDateTime(unixMs).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            }
            catch (ArgumentOutOfRangeException)
            {
                return unixMs.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>
    /// Writes the hub clock's high-water mark to the database (<see cref="IHubDatabase.TouchLastSeen"/>) about every <see cref="IntervalMs"/> of MONOTONIC time. The service that owns the hub calls <see cref="Tick"/> from a timer of its own
    /// (it may block on the database: never call it from a link thread) and once more when it stops.
    /// </summary>
    public sealed class LastSeenPersister
    {
        public const int DefaultIntervalMs = 10_000;

        private readonly HubClock clock;
        private readonly IHubDatabase db;
        private long lastTouchUptime = long.MinValue;
        private long failures;
        private long touches;

        public int IntervalMs { get; }

        public LastSeenPersister(HubClock clock, IHubDatabase db, int intervalMs = DefaultIntervalMs)
        {
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this.db = db ?? throw new ArgumentNullException(nameof(db));
            IntervalMs = Math.Max(1, intervalMs);
        }

        public long Touches => System.Threading.Interlocked.Read(ref touches);

        public long Failures => System.Threading.Interlocked.Read(ref failures);

        /// <summary>Writes the mark when the interval has passed (or <paramref name="force"/>). Returns true when it wrote. A failing database is counted, never thrown.</summary>
        public bool Tick(bool force = false)
        {
            long uptime = clock.UptimeMs;
            if (!force && lastTouchUptime != long.MinValue && uptime - lastTouchUptime < IntervalMs)
                return false;
            lastTouchUptime = uptime;
            try
            {
                db.TouchLastSeen(clock.NowMs);
                System.Threading.Interlocked.Increment(ref touches);
                return true;
            }
            catch (Exception)
            {
                System.Threading.Interlocked.Increment(ref failures);
                return false;
            }
        }
    }
}
