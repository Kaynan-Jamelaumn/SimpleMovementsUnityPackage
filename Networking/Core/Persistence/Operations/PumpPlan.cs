using System;

namespace GameNet.Persistence
{
    /// <summary>What the main thread does this frame for the session layer.</summary>
    public struct PumpStep
    {
        /// <summary>Raise the queued events (cheap when there are none): EVERY frame, within <see cref="PumpPlan.EventBudgetMs"/>.</summary>
        public bool RaiseEvents;
        /// <summary>Run the full pump (renewals, retries, parked redirects): every <see cref="PumpPlan.FullPumpEveryMs"/>.</summary>
        public bool FullPump;
        /// <summary>Report the end of a log flood and the like: every <see cref="PumpPlan.HousekeepingEveryMs"/>.</summary>
        public bool Housekeeping;
    }

    /// <summary>
    /// When the game's main thread pumps the session layer. The events of a pool (a save finished, a character was lost, the continuation of a value move: spawn the dropped item, announce the trade) are raised ONLY by the pump, so a pump once a second
    /// means every continuation waits up to a second. Events are therefore raised every frame (with a small time budget, so a long queue never costs a frame), the full maintenance pass four times a second, housekeeping once a second.
    /// Pure and clock-driven: the caller gives the monotonic milliseconds.
    /// </summary>
    public sealed class PumpPlan
    {
        public long FullPumpEveryMs { get; }
        public long HousekeepingEveryMs { get; }
        /// <summary>The most a frame spends raising events (at least one event is always raised).</summary>
        public int EventBudgetMs { get; }

        private long nextFull;
        private long nextHousekeeping;
        private bool started;

        public PumpPlan(long fullPumpEveryMs = 250, long housekeepingEveryMs = 1000, int eventBudgetMs = 2)
        {
            FullPumpEveryMs = Math.Max(10, fullPumpEveryMs);
            HousekeepingEveryMs = Math.Max(100, housekeepingEveryMs);
            EventBudgetMs = Math.Max(1, eventBudgetMs);
        }

        public PumpStep Next(long nowMs)
        {
            var step = new PumpStep { RaiseEvents = true };
            if (!started || nowMs < nextFull - FullPumpEveryMs * 4)
            {
                // the first frame, or the clock went back (it must not: be safe): everything is due now
                started = true;
                nextFull = nowMs;
                nextHousekeeping = nowMs;
            }
            if (nowMs >= nextFull)
            {
                step.FullPump = true;
                nextFull = nowMs + FullPumpEveryMs;
            }
            if (nowMs >= nextHousekeeping)
            {
                step.Housekeeping = true;
                nextHousekeeping = nowMs + HousekeepingEveryMs;
            }
            return step;
        }
    }
}
