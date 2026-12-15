#if SM_LOADTEST
namespace GameNet.LoadTest
{
    /// <summary>
    /// Gives a bot its SLOT within a run: 0, 1, 2... from the start of THIS run. The role of a bot of the mixed profile (<see cref="BotMix.RoleFor"/>), the seed of its random walks and its spawn point come from the slot, so every run at the same load has the
    /// same bots with the same roles. (A counter that runs on over the whole session, as it did before, gave the headline runs of one claim different mixes: with a mix of four movement, five combat and one dungeon bot in ten, a load that is not a multiple of ten
    /// puts the extra bots at a different place of the pattern in every run, and the validator compares the tick time of those runs.) Replacement bots (a dead bot is replaced) take the next slot. Pure.
    /// </summary>
    public sealed class BotSlots
    {
        private int next;

        /// <summary>How many slots this run has handed out.</summary>
        public int Count => next;

        /// <summary>Starts a run: the next bot is slot 0 again.</summary>
        public void BeginRun() => next = 0;

        /// <summary>The slot of the next bot.</summary>
        public int Next() => next++;
    }
}
#endif
