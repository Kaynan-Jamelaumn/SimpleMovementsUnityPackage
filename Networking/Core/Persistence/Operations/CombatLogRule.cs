using System;
using System.Globalization;

namespace GameNet.Persistence
{
    /// <summary>What happens to a leave that a character asked for while it was in a fight.</summary>
    public enum LeaveDecision
    {
        /// <summary>It is still in the fight: it stays in the world for now.</summary>
        Wait,
        /// <summary>It leaves now (the fight has been over long enough, the longest wait has passed, or it was never in a fight).</summary>
        Leave,
        /// <summary>It attacked after asking to leave: it changed its mind. The leave is called off and it stays in the world.</summary>
        CalledOff,
    }

    /// <summary>
    /// Leaving the world during a fight ("combat logging"). A character that asks to leave, or whose connection drops, while it is in a fight
    /// (it hit or was hit less than <see cref="CalmSeconds"/> ago) stays in the world until it has not fought for <see cref="CalmSeconds"/>,
    /// and at the latest <see cref="MaxSeconds"/> after it asked: quitting cannot end a fight that is being lost, and somebody who keeps hitting a body
    /// cannot keep it in the world for ever. A character that asked to leave and then attacks (its own hit lands after the request) has changed its mind:
    /// the leave is called off. A dropped connection cannot be called off (nobody is there to change their mind).
    /// <para>
    /// All times are seconds on ONE clock (the server's game time). A last hit of minus infinity (or NaN) means "never"; a request time that is not a
    /// finite number is treated as "long ago" (the character may leave). Pure and deterministic: the game asks again whenever it wants (a hit moves the
    /// times, so the answer is not fixed in advance).
    /// </para>
    /// </summary>
    public readonly struct CombatLogRule
    {
        /// <summary>Seconds without hitting or being hit after which a character is out of the fight. A tuning value, not a measured one: choose what suits the game's fights.</summary>
        public const double DefaultCalmSeconds = 10;

        /// <summary>The longest a character stays in the world after asking to leave or dropping, however long the fight goes on. A tuning value, not a measured one.</summary>
        public const double DefaultMaxSeconds = 60;

        /// <summary>The highest value either time may have (ten minutes): a body never stays longer, whatever a settings file says.</summary>
        public const double LimitSeconds = 600;

        /// <summary>Told to a player whose leave was called off because they attacked.</summary>
        public const string CalledOffText = "You attacked, so you stay in the world. Ask to leave again when the fight is over.";

        /// <summary>False: every character leaves at once, as without the rule.</summary>
        public readonly bool Enabled;

        /// <summary>Seconds without hitting or being hit after which a character is out of the fight (0 to <see cref="LimitSeconds"/>).</summary>
        public readonly double CalmSeconds;

        /// <summary>The longest a character waits after asking to leave or dropping (0 to <see cref="LimitSeconds"/>).</summary>
        public readonly double MaxSeconds;

        /// <summary>The rule with these times. A negative time is 0, a time above <see cref="LimitSeconds"/> is that limit, NaN is the default. A time of 0 turns the rule off.</summary>
        public CombatLogRule(bool enabled, double calmSeconds, double maxSeconds)
        {
            CalmSeconds = Clean(calmSeconds, DefaultCalmSeconds);
            MaxSeconds = Clean(maxSeconds, DefaultMaxSeconds);
            Enabled = enabled && CalmSeconds > 0 && MaxSeconds > 0;
        }

        /// <summary>No rule: everybody leaves at once.</summary>
        public static CombatLogRule Off => default;

        private static double Clean(double value, double fallback)
        {
            if (double.IsNaN(value))
                return fallback;
            if (value < 0)
                return 0;
            return value > LimitSeconds ? LimitSeconds : value;
        }

        // a last hit that is not a number counts as "never"
        private static double Last(double time) => double.IsNaN(time) ? double.NegativeInfinity : time;

        /// <summary>Is a character whose last hit (taken or dealt) was at <paramref name="lastFight"/> in a fight at <paramref name="now"/>? Never while the rule is off.</summary>
        public bool InFight(double now, double lastFight)
        {
            return Enabled && Last(lastFight) > now - CalmSeconds;
        }

        /// <summary>
        /// When a character that asked to leave (or whose connection dropped) at <paramref name="requestedAt"/> leaves the world, if nothing else happens: once it
        /// has not fought for <see cref="CalmSeconds"/>, and at the latest <see cref="MaxSeconds"/> after the request; never before the request. A hit after the
        /// request moves this later (up to the latest time), so ask again after every hit. Minus infinity: at once.
        /// </summary>
        public double LeaveAt(double requestedAt, double lastFight)
        {
            if (double.IsNaN(requestedAt) || double.IsInfinity(requestedAt))
                return double.NegativeInfinity;
            if (!Enabled)
                return requestedAt;
            double calmAt = Last(lastFight) + CalmSeconds;
            double latest = requestedAt + MaxSeconds;
            double at = calmAt < latest ? calmAt : latest;
            return at > requestedAt ? at : requestedAt;
        }

        /// <summary>
        /// A leave the character asked for at <paramref name="requestedAt"/>: still waiting, leave now, or called off because the character's own last attack
        /// (<paramref name="lastAttack"/>) came after the request. <paramref name="lastFight"/> is its last hit taken or dealt.
        /// </summary>
        public LeaveDecision Decide(double now, double requestedAt, double lastFight, double lastAttack)
        {
            if (!Enabled)
                return LeaveDecision.Leave;
            if (!double.IsNaN(lastAttack) && !double.IsNaN(requestedAt) && lastAttack > requestedAt)
                return LeaveDecision.CalledOff;
            return now >= LeaveAt(requestedAt, lastFight) ? LeaveDecision.Leave : LeaveDecision.Wait;
        }

        /// <summary>
        /// A character whose connection dropped at <paramref name="droppedAt"/> (or the time it had asked to leave, if earlier) and that stayed in the world: may its body leave now?
        /// Nothing calls this off.
        /// </summary>
        public bool LingerOver(double now, double droppedAt, double lastFight)
        {
            return !Enabled || now >= LeaveAt(droppedAt, lastFight);
        }

        /// <summary>Whole seconds (rounded up) until <see cref="LeaveAt"/>; 0 when that time has come.</summary>
        public int SecondsLeft(double now, double requestedAt, double lastFight)
        {
            double left = LeaveAt(requestedAt, lastFight) - now;
            if (!(left > 0))
                return 0;
            return left >= int.MaxValue ? int.MaxValue : (int)Math.Ceiling(left);
        }

        /// <summary>Told to a player whose leave has to wait.</summary>
        public string WaitText()
        {
            return "You are in a fight: you leave the world after " + Seconds(CalmSeconds) + " without fighting, in " + Seconds(MaxSeconds) + " at the latest. Attacking calls it off.";
        }

        private static string Seconds(double seconds) => seconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";
    }
}
