using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    /// <summary>
    /// The pure rule that decides HOW a refused or not-stored chest window is undone on the character's side. Counting units per item type cannot undo a window that swapped two stacks of the SAME item with another state
    /// (durability, uses left, rounds loaded): the counts net to zero, so the bag would keep the withdrawn stack while the chest goes back to it (a duplicate) and the deposited stack would be gone. The exact undo is
    /// therefore the picture of the inventory taken when the window opened, and it is used only when the bag is PROVEN to hold nothing but what that picture held plus what the window moved: for every item,
    /// <c>bag now = bag when the window opened + what left the chest - what entered it</c>. When it does not hold (the player consumed or received something meanwhile) the picture would resurrect or destroy
    /// units, so the caller falls back to <see cref="Net"/>, a per-item count that never needs the picture (see <c>HousingDirector.Chests.cs</c>).
    /// </summary>
    public static class ChestUndo
    {
        /// <summary>Adds <paramref name="sign"/> times each (item key, count) of <paramref name="stacks"/> to <paramref name="into"/> (empty keys and counts of 0 or less are ignored).</summary>
        public static void Add(Dictionary<string, int> into, IEnumerable<KeyValuePair<string, int>> stacks, int sign)
        {
            if (into == null || stacks == null)
                return;
            foreach (KeyValuePair<string, int> s in stacks)
            {
                if (string.IsNullOrEmpty(s.Key) || s.Value <= 0)
                    continue;
                into.TryGetValue(s.Key, out int have);
                into[s.Key] = have + sign * s.Value;
            }
        }

        /// <summary>
        /// For every item: what the window did to the bag, as units (positive = the bag gained them from the chest, negative = it lost them into the chest). Items with a net of 0 are left out.
        /// </summary>
        public static Dictionary<string, int> Net(IEnumerable<KeyValuePair<string, int>> chestOpened, IEnumerable<KeyValuePair<string, int>> chestAfter)
        {
            var net = new Dictionary<string, int>(StringComparer.Ordinal);
            Add(net, chestOpened, +1);
            Add(net, chestAfter, -1);
            var clean = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> kv in net)
                if (kv.Value != 0)
                    clean[kv.Key] = kv.Value;
            return clean;
        }

        /// <summary>
        /// True when the bag is exactly what the window opened with plus what the window moved: for EVERY item <c>bagNow = bagAtOpen + (opened chest units - chest units after the window)</c>. Only then is the picture of the
        /// inventory taken at the opening a correct undo (the chest goes back to what it held, the bag to what it held). False when the bag changed by anything else (an item used, picked up, crafted), or when a count is missing.
        /// </summary>
        public static bool BagIsWhatTheWindowMade(
            IReadOnlyDictionary<string, int> bagAtOpen, IReadOnlyDictionary<string, int> bagNow,
            IEnumerable<KeyValuePair<string, int>> chestOpened, IEnumerable<KeyValuePair<string, int>> chestAfter)
        {
            if (bagAtOpen == null || bagNow == null)
                return false;
            var expected = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> kv in bagAtOpen)
                if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0)
                    expected[kv.Key] = kv.Value;
            Add(expected, chestOpened, +1);
            Add(expected, chestAfter, -1);
            var live = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> kv in bagNow)
                if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0)
                    live[kv.Key] = kv.Value;
            foreach (KeyValuePair<string, int> kv in expected)
            {
                live.TryGetValue(kv.Key, out int have);
                if (have != kv.Value)
                    return false;
            }
            foreach (KeyValuePair<string, int> kv in live)
            {
                expected.TryGetValue(kv.Key, out int want);
                if (want != kv.Value)
                    return false;
            }
            return true;
        }
    }
}
