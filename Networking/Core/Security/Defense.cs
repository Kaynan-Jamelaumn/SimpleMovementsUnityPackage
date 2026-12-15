using System;
using System.Threading;

namespace GameNet.Security
{
    /// <summary>
    /// How hard a server defends itself RIGHT NOW. It is plain data that an operator, the hub or an anti-cheat detector sets (there are no timers and no automatic escalation here: a level that
    /// stays up until somebody lowers it is a decision, and a level that rises and falls by itself is a way to be driven by an attacker).
    /// <list type="bullet">
    /// <item><b>Normal</b>: the configured limits.</item>
    /// <item><b>Elevated</b>: every connection cap and the global hello (handshake) budget are HALVED.</item>
    /// <item><b>UnderAttack</b>: registration is closed, every connection cap is halved (as at Elevated), the pool shared by connections with an unreadable (or loopback-claiming) address is quartered, the global hello budget
    /// is quartered, and a new handshake beyond that budget is only served to an address that authenticated an account within the last hour (or to the host's own client), each from its own small slice of a reserve
    /// lane: the people who were already here keep logging in while a flood from strangers is starved (a mitigation, not a guarantee).</item>
    /// </list>
    /// </summary>
    public enum DefenseLevel
    {
        Normal = 0,
        Elevated = 1,
        UnderAttack = 2,
    }

    /// <summary>The current <see cref="DefenseLevel"/> of one server, shared by everything that reads it (the connection guard, the hello budget, the session handlers). Thread-safe.</summary>
    public sealed class DefenseControl
    {
        private int level;

        /// <summary>The level now.</summary>
        public DefenseLevel Level => (DefenseLevel)Volatile.Read(ref level);

        /// <summary>Raised AFTER a change, with the old and the new level (on the thread that changed it).</summary>
        public event Action<DefenseLevel, DefenseLevel> Changed;

        /// <summary>Sets the level; false when it already was that level. An undefined number is refused.</summary>
        public bool Set(DefenseLevel value)
        {
            if (value < DefenseLevel.Normal || value > DefenseLevel.UnderAttack)
                throw new ArgumentOutOfRangeException(nameof(value));
            int old = Interlocked.Exchange(ref level, (int)value);
            if (old == (int)value)
                return false;
            Changed?.Invoke((DefenseLevel)old, value);
            return true;
        }

        /// <summary>The divisor a CAP is divided by at this level (1, 2, 2): never below 1 after division, see <see cref="Scale"/>.</summary>
        public static int CapDivisor(DefenseLevel l) => l == DefenseLevel.Normal ? 1 : 2;

        /// <summary>The divisor the pool shared by unreadable addresses is divided by (1, 2, 4).</summary>
        public static int UnknownPoolDivisor(DefenseLevel l) => l == DefenseLevel.Normal ? 1 : l == DefenseLevel.Elevated ? 2 : 4;

        /// <summary>The divisor of the global hello budget (1, 2, 4).</summary>
        public static int HelloDivisor(DefenseLevel l) => l == DefenseLevel.Normal ? 1 : l == DefenseLevel.Elevated ? 2 : 4;

        /// <summary><paramref name="cap"/> divided by <paramref name="divisor"/>, but never less than 1 (a cap of zero would lock everybody out, which is not what "halved" means).</summary>
        public static int Scale(int cap, int divisor) => Math.Max(1, cap / Math.Max(1, divisor));
    }
}
