using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    /// <summary>
    /// Double-click suppression for value moves: while the move named <c>(owner, key)</c> (the same slot, the same world item, the same shop line) is pending - its commit has not been decided - the same move
    /// cannot start again. A double click, a replayed request and a second request in the same frame all end up here. Entries end exactly once (<see cref="End"/>, from the release, the revert or the
    /// "unknowable" action of the move) or are reaped by <see cref="Expire"/> when an outcome never arrived. Pure bookkeeping: bounded, never throws.
    /// </summary>
    public sealed class PendingMoves
    {
        /// <summary>The most moves pending for one owner (a client cannot make the table grow: each needs a distinct key and the guard refuses a character with an unsettled move anyway).</summary>
        public const int MaxPerOwner = 64;
        public const int MaxTotal = 8192;

        /// <summary>Faults injected by mutation tests (never set in the game).</summary>
        [Flags]
        public enum Mutations
        {
            None = 0,
            /// <summary>Every begin succeeds (no suppression).</summary>
            NeverSuppress = 1,
            /// <summary>End forgets every move of the owner, not just the one named (a second click's end frees the first).</summary>
            EndForgetsOwner = 2,
        }

        public Mutations Mutation;

        private readonly Dictionary<(long owner, string key), long> open = new Dictionary<(long, string), long>();
        private readonly Dictionary<long, int> perOwner = new Dictionary<long, int>();

        public int Count => open.Count;

        public int PendingOf(long owner) => perOwner.TryGetValue(owner, out int n) ? n : 0;

        public bool IsPending(long owner, string key) => key != null && open.ContainsKey((owner, key));

        /// <summary>True: the move may start (it is now pending). False: the same move is pending already (or a bound is reached): refuse it.</summary>
        public bool TryBegin(long owner, string key, long nowMs)
        {
            if (key == null)
                return false;
            if ((Mutation & Mutations.NeverSuppress) != 0)
            {
                open[(owner, key)] = nowMs;
                return true;
            }
            if (open.ContainsKey((owner, key)) || open.Count >= MaxTotal || PendingOf(owner) >= MaxPerOwner)
                return false;
            open[(owner, key)] = nowMs;
            perOwner[owner] = PendingOf(owner) + 1;
            return true;
        }

        /// <summary>The move was decided (released, reverted or given up). True when it was pending.</summary>
        public bool End(long owner, string key)
        {
            if (key == null)
                return false;
            if ((Mutation & Mutations.EndForgetsOwner) != 0)
            {
                var keys = new List<(long, string)>();
                foreach (var k in open.Keys)
                    if (k.owner == owner)
                        keys.Add(k);
                foreach (var k in keys)
                    open.Remove(k);
                perOwner.Remove(owner);
                return keys.Count > 0;
            }
            if (!open.Remove((owner, key)))
                return false;
            int left = PendingOf(owner) - 1;
            if (left > 0)
                perOwner[owner] = left;
            else
                perOwner.Remove(owner);
            return true;
        }

        /// <summary>Forgets the moves pending for longer than <paramref name="maxAgeMs"/> (their outcome never arrived) and returns them.</summary>
        public List<(long owner, string key)> Expire(long nowMs, long maxAgeMs)
        {
            var gone = new List<(long, string)>();
            foreach (KeyValuePair<(long owner, string key), long> kv in open)
                if (nowMs - kv.Value >= maxAgeMs)
                    gone.Add(kv.Key);
            foreach ((long owner, string key) k in gone)
                End(k.owner, k.key);
            return gone;
        }
    }
}
