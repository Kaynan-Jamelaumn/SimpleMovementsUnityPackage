using System;
using GameNet.Security;

namespace GameNet.Persistence
{
    /// <summary>
    /// How often ONE character may START a value move (a drop, a pickup, a sale, a chest close, a rent payment). Every accepted value move costs a database round trip on the main thread (up to its deadline), so a hostile
    /// client that asks for 30 of them a second (the inventory request bucket) would spend the server's frame on its own character. A few a second is more than any honest play needs (a drag of a stack, a double click
    /// the pending-key already refuses). Pure: the owner is any stable number, the clock is injectable.
    /// </summary>
    public sealed class ValueMoveBudget
    {
        /// <summary>Moves that may come together (a batch of drops after a death, a few quick clicks).</summary>
        public const double Burst = 6;
        /// <summary>Moves a second once the burst is used up.</summary>
        public const double PerSecond = 3;
        /// <summary>The same for DURABLE WORLD WRITES a character causes (a whole file is written on the main thread each time): fewer, because each costs more.</summary>
        public const double WriteBurst = 4;
        public const double WritePerSecond = 1;
        /// <summary>Owners whose budget is remembered (the least recently used are forgotten, which only gives them a fresh budget).</summary>
        public const int MaxOwners = 1024;
        /// <summary>The short text a refused player sees.</summary>
        public const string Refusal = "One moment... you are doing that too fast.";

        private readonly KeyedRateLimiter<long> limiter;

        public ValueMoveBudget(Func<long> nowMs = null, double burst = Burst, double perSecond = PerSecond)
        {
            limiter = new KeyedRateLimiter<long>(burst, perSecond, MaxOwners, nowMs);
        }

        /// <summary>True: <paramref name="owner"/> may start a value move now (a token was taken).</summary>
        public bool TryStart(long owner) => limiter.TryTake(owner);

        public int Owners => limiter.Count;
    }
}
