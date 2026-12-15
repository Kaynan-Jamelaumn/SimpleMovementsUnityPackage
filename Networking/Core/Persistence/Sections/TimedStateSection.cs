using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    /// <summary>
    /// The "effects" section (<see cref="GameSections.Effects"/>): what a character carries that runs on a clock. Without it a player who logged out and back in came back with every debuff gone and every cooldown
    /// ready: a poison, a sickness from bad meat or a curse was one relog away from cured, and a five-minute ability was one relog away from ready. Three kinds of things:
    /// <list type="bullet">
    /// <item><b>Timed effects</b> of the status managers (a heal or a poison over time, a regeneration, a speed or a healing factor for a while). They <b>wait while the player is away</b>: a poison that had 20 seconds left
    /// has 20 seconds left at the next login. An effect that adds an amount at its start (an instant heal that then only waits) is not started again: its amount is already in the saved vitals.</item>
    /// <item><b>Ability cooldowns and charges</b>. They <b>run on the wall clock</b>: logging out does not stop a cooldown (and does not reset it either); a charge whose recharge ended while the player was away is there.</item>
    /// <item><b>Temporary traits</b> (a trait granted for a while). They wait while the player is away, like the effects.</item>
    /// </list>
    /// <para>The data classes are what the game writes (JsonUtility, in the Unity glue). Every rule that decides what is put back is here, plain C#, tested in a container. A section read from the database passes the shape check
    /// (<see cref="SectionLimits"/>) and then <see cref="Sanitize"/>: a record written by a compromised node cannot start an effect the game would never make (a routine name is checked against a strict pattern and the
    /// owner's own list; amounts, lengths and counts are bounded).</para>
    /// </summary>
    [Serializable]
    public class TimedStateData
    {
        public int version = 1;
        /// <summary>When the section was captured (Unix ms): the cooldowns count the time since.</summary>
        public long savedUnixMs;
        public List<SavedEffect> effects = new List<SavedEffect>();
        public List<SavedCooldown> cooldowns = new List<SavedCooldown>();
        public List<SavedTimedTrait> traits = new List<SavedTimedTrait>();
    }

    /// <summary>One timed effect of a status manager, as it stood at the capture.</summary>
    [Serializable]
    public class SavedEffect
    {
        /// <summary>The status manager that runs it, by its class name ("HealthManager", "SpeedManager").</summary>
        public string owner = "";
        /// <summary>The effect routine that ran it ("ApplyHpRegenEffectRoutine"): the restore starts the same one.</summary>
        public string routine = "";
        /// <summary>The effect's name (a non-stackable effect of the same name replaces it).</summary>
        public string name = "";
        /// <summary>The amount it was started with.</summary>
        public float amount;
        /// <summary>Its whole length in seconds.</summary>
        public float duration;
        /// <summary>Seconds it still had.</summary>
        public float remaining;
        /// <summary>Seconds between ticks (a procedural effect).</summary>
        public float tick;
        /// <summary>Spread over its length in ticks (true), or all at once (false).</summary>
        public bool procedural;
        public bool stackable;
        /// <summary>It changes a factor for a while and gives the change back when it ends (true), rather than adding an amount (false).</summary>
        public bool modifier;
    }

    /// <summary>One ability slot's timers, as seconds left at the capture.</summary>
    [Serializable]
    public class SavedCooldown
    {
        /// <summary>The ability's id (an asset's GUID).</summary>
        public string ability = "";
        /// <summary>The slot it was in (the restore prefers the same slot, then any slot with the same ability).</summary>
        public int slot = -1;
        /// <summary>The slot was cooling down.</summary>
        public bool cooling;
        public float phaseRemaining;
        public float phaseLength;
        /// <summary>Charges it had (-1: not counted).</summary>
        public int charges = -1;
        public float rechargeRemaining;
        public float lockedRemaining;
    }

    /// <summary>A trait the character has for a while.</summary>
    [Serializable]
    public class SavedTimedTrait
    {
        /// <summary>The trait's id in the character catalog.</summary>
        public string trait = "";
        public float remaining;
    }

    /// <summary>The rules of the "effects" section. Plain C#.</summary>
    public static class TimedStateRules
    {
        public const int MaxEffects = 64;
        public const int MaxCooldowns = 64;
        public const int MaxTraits = 32;
        public const int MaxNameChars = 96;
        public const int MaxIdChars = 128;
        /// <summary>A modifier, cooldown or trait with less than this left is over: not started again (a tick-by-tick effect is judged by the ticks it still owes instead).</summary>
        public const float MinRemaining = 0.05f;
        /// <summary>A week: longer is not a timer the game makes (and a bigger number from a record is refused, not clamped).</summary>
        public const float MaxSeconds = 7f * 86400f;
        /// <summary>The largest amount an effect may carry: far beyond any the game makes, small enough that nothing overflows.</summary>
        public const float MaxAmount = 1_000_000f;
        public const float MinTick = 0.02f;
        public const float MaxTick = 3600f;
        public const int MaxCharges = 100;
        /// <summary>Ten years: an "away" time longer than this is a clock that is wrong, and counts as this.</summary>
        public const double MaxAwaySeconds = 10.0 * 365 * 86400;

        /// <summary>A plain identifier: a letter or '_' first, then letters, digits or '_', at most 64 characters.</summary>
        public static bool IsIdentifier(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 64)
                return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
                bool digit = c >= '0' && c <= '9';
                if (!(letter || (i > 0 && digit)))
                    return false;
            }
            return true;
        }

        /// <summary>The name of an effect routine: an identifier that starts with "Apply" and ends with "Routine" (the only methods a restore may start).</summary>
        public static bool IsRoutineName(string s) =>
            IsIdentifier(s) && s.Length > "ApplyRoutine".Length && s.StartsWith("Apply", StringComparison.Ordinal) && s.EndsWith("Routine", StringComparison.Ordinal);

        /// <summary>Text a player may see and a log may print: not empty, at most <paramref name="max"/> characters, no control characters, no unpaired surrogate.</summary>
        public static bool IsCleanText(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length > max)
                return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < ' ' || c == '\u007f')
                    return false;
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]))
                        return false;
                    i++;
                }
                else if (char.IsLowSurrogate(c))
                    return false;
            }
            return true;
        }

        private static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        /// <summary>What is left of a timer of <paramref name="duration"/> seconds that has run <paramref name="elapsed"/> of them (never negative; 0 for numbers that are not finite).</summary>
        public static float RemainingOf(float duration, float elapsed)
        {
            if (!Finite(duration) || !Finite(elapsed) || duration <= 0f)
                return 0f;
            return Math.Max(0f, duration - Math.Max(0f, elapsed));
        }

        /// <summary>Is this effect one the game could have made? (Names, numbers and lengths in range; the routine name of the strict pattern.)</summary>
        public static bool IsSane(SavedEffect e)
        {
            if (e == null || !IsIdentifier(e.owner) || !IsRoutineName(e.routine) || !IsCleanText(e.name, MaxNameChars))
                return false;
            if (!Finite(e.amount) || Math.Abs(e.amount) > MaxAmount)
                return false;
            if (!Finite(e.duration) || e.duration <= 0f || e.duration > MaxSeconds)
                return false;
            if (!Finite(e.remaining) || e.remaining < 0f || e.remaining > e.duration + 0.001f)
                return false;
            if (!Finite(e.tick) || e.tick < 0f || e.tick > MaxTick)
                return false;
            if (e.procedural && e.tick < MinTick)
                return false;
            return true;
        }

        /// <summary>One effect the restore starts (a saved effect becomes none, one or two of these), with the arguments of the manager's own Add method.</summary>
        public struct ResumePart
        {
            public float amount;
            public float duration;
            public float tick;
            public bool procedural;
            public bool stackable;
        }

        /// <summary>
        /// How many ticks an effect spread over <paramref name="duration"/> seconds gives in all: the status managers give one at its start and one every <paramref name="tick"/> seconds while it runs
        /// (StatusManager.ApplyEffectRoutine), each of amount × tick / duration.
        /// </summary>
        public static int TicksInAll(float duration, float tick)
        {
            if (!Finite(duration) || !Finite(tick) || duration <= 0f || tick < MinTick)
                return 0;
            return (int)Math.Ceiling(duration / (double)tick - 1e-4);
        }

        /// <summary>How many of them it has given <paramref name="elapsed"/> seconds after its start (the one at its start included).</summary>
        public static int TicksGiven(float elapsed, float tick, int inAll)
        {
            if (inAll <= 0)
                return 0;
            double e = Finite(elapsed) && elapsed > 0f ? elapsed : 0.0;
            return (int)Math.Min(inAll, Math.Floor(e / tick + 1e-4) + 1);
        }

        /// <summary>
        /// What to start again for a saved effect, so the player gets what the effect still had to give, no more and no less (a relog is not a way to shed a poison or to have a heal twice):
        /// <list type="bullet">
        /// <item>An effect that added its whole amount at its <b>start</b> and then only waited: nothing. Its amount is in the saved vitals already.</item>
        /// <item>An effect that adds an amount <b>tick by tick</b>: the ticks it had still to give, each the same size as before, over (at most) the time it had left.</item>
        /// <item>A <b>modifier</b> applied at once (a factor, a regeneration, a speed, a carry limit, for a while): the whole of it, for the time it had left. Its change was not saved anywhere else.</item>
        /// <item>A modifier that <b>builds up tick by tick</b>: two parts, the part it held at the save (at once, until its end) and the ticks still to come (building up as before, the part marked
        /// stackable so it does not replace the first). The part still to build ends up to one tick before the effect's end, rather than with it.</item>
        /// </list>
        /// The first tick of a resumed effect comes at once, up to one tick earlier than it would have come. Returns how many parts were added to <paramref name="into"/>.
        /// </summary>
        public static int Plan(SavedEffect e, List<ResumePart> into)
        {
            if (into == null || !IsSane(e))
                return 0;
            if (e.modifier && e.remaining < MinRemaining)
                return 0; // a change about to be given back
            if (!e.procedural)
            {
                if (!e.modifier)
                    return 0;
                into.Add(new ResumePart { amount = e.amount, duration = e.remaining, tick = e.tick, procedural = false, stackable = e.stackable });
                return 1;
            }
            // (a tick-by-tick effect keeps the ticks it owes however little time it had left: a tick due in its last instant is owed like any other)
            int inAll = TicksInAll(e.duration, e.tick);
            int given = TicksGiven(e.duration - e.remaining, e.tick, inAll);
            int left = inAll - given;
            float perTick = (float)(e.amount * (double)e.tick / e.duration);
            int added = 0;
            if (e.modifier)
            {
                into.Add(new ResumePart { amount = perTick * given, duration = e.remaining, tick = e.tick, procedural = false, stackable = e.stackable });
                added++;
            }
            if (left > 0 && e.remaining > 0f)
            {
                // the manager's routine gives ceil(duration / tick) ticks of amount × tick / duration: a length of at most the time left that still holds `left` tick starts, and the amount that makes each tick perTick
                float length = (float)Math.Min(left * (double)e.tick, e.remaining);
                into.Add(new ResumePart { amount = (float)(perTick * (double)length / e.tick), duration = length, tick = e.tick, procedural = true, stackable = e.modifier || e.stackable });
                added++;
            }
            return added;
        }

        public static bool IsSane(SavedCooldown c)
        {
            if (c == null || !IsCleanText(c.ability, MaxIdChars) || c.slot < -1 || c.slot > 255)
                return false;
            if (c.charges < -1 || c.charges > MaxCharges)
                return false;
            foreach (float f in new[] { c.phaseRemaining, c.phaseLength, c.rechargeRemaining, c.lockedRemaining })
                if (!Finite(f) || f < 0f || f > MaxSeconds)
                    return false;
            return true;
        }

        /// <summary>A slot's timers as they are now, after the time the player was away (see <see cref="Age"/>).</summary>
        public struct CooldownNow
        {
            /// <summary>Still in its cooldown phase.</summary>
            public bool cooling;
            public float phaseRemaining;
            public float phaseLength;
            public int charges;
            public float rechargeRemaining;
            public float lockedRemaining;
        }

        /// <summary>
        /// A saved slot's timers after <paramref name="awaySeconds"/> on the wall clock: what ran out while the player was away is over, a recharge that ended gave its charge (and the next started),
        /// what is left is left. <paramref name="maxCharges"/> and <paramref name="cooldown"/> are the slot's own now. A slot that was casting when the player left comes back out of its cast (the
        /// cast is not resumed), with the charge it spent recharging from the save on.
        /// </summary>
        public static CooldownNow Age(SavedCooldown c, int maxCharges, float cooldown, double awaySeconds)
        {
            var r = new CooldownNow();
            if (c == null)
                return r;
            float phaseLeft = c.cooling ? AfterAway(c.phaseRemaining, awaySeconds) : 0f;
            r.cooling = phaseLeft >= MinRemaining;
            r.phaseRemaining = r.cooling ? phaseLeft : 0f;
            r.phaseLength = r.cooling ? Math.Max(Finite(c.phaseLength) ? c.phaseLength : 0f, phaseLeft) : 0f;
            AdvanceCharges(c.charges, maxCharges, c.rechargeRemaining, cooldown, awaySeconds, out r.charges, out r.rechargeRemaining);
            if (r.charges < Math.Max(1, Math.Min(MaxCharges, maxCharges)))
                r.rechargeRemaining = Math.Max(0.01f, r.rechargeRemaining); // a missing charge with no timer would restart its whole recharge
            float locked = AfterAway(c.lockedRemaining, awaySeconds);
            r.lockedRemaining = locked >= MinRemaining ? locked : 0f;
            return r;
        }

        public static bool IsSane(SavedTimedTrait t) =>
            t != null && IsCleanText(t.trait, MaxIdChars) && Finite(t.remaining) && t.remaining >= 0f && t.remaining <= MaxSeconds;

        /// <summary>
        /// Keeps what may be put back: drops every entry that is not sane and caps each list (the first ones are kept), one cooldown per slot (the first). Returns how many entries were dropped
        /// (a log line says so: a record with dropped entries was written by something other than this game, or by a newer one).
        /// </summary>
        public static int Sanitize(TimedStateData d)
        {
            if (d == null)
                return 0;
            int dropped = 0;
            d.effects = Keep(d.effects, IsSane, MaxEffects, ref dropped);
            d.traits = Keep(d.traits, IsSane, MaxTraits, ref dropped);
            var seenSlots = new HashSet<int>();
            var seenAbilities = new HashSet<string>(StringComparer.Ordinal);
            d.cooldowns = Keep(d.cooldowns, c => IsSane(c) && (c.slot < 0 || seenSlots.Add(c.slot)) && seenAbilities.Add(c.ability + "#" + c.slot), MaxCooldowns, ref dropped);
            if (d.savedUnixMs < 0)
                d.savedUnixMs = 0;
            return dropped;
        }

        private static List<T> Keep<T>(List<T> list, Func<T, bool> ok, int max, ref int dropped)
        {
            var kept = new List<T>();
            if (list == null)
                return kept;
            foreach (T item in list)
            {
                if (kept.Count < max && ok(item))
                    kept.Add(item);
                else
                    dropped++;
            }
            return kept;
        }

        /// <summary>Seconds between the capture and now on the wall clock: 0 when unknown or when the clock went backwards, at most <see cref="MaxAwaySeconds"/>.</summary>
        public static double AwaySeconds(long savedUnixMs, long nowUnixMs)
        {
            if (savedUnixMs <= 0 || nowUnixMs <= savedUnixMs)
                return 0.0;
            return Math.Min(MaxAwaySeconds, (nowUnixMs - savedUnixMs) / 1000.0);
        }

        /// <summary>A wall-clock timer after <paramref name="awaySeconds"/>: what is left of it (0 = over).</summary>
        public static float AfterAway(float remaining, double awaySeconds)
        {
            if (!Finite(remaining) || remaining <= 0f)
                return 0f;
            double left = remaining - Math.Max(0.0, double.IsNaN(awaySeconds) ? 0.0 : awaySeconds);
            return left > 0.0 ? (float)left : 0f;
        }

        /// <summary>
        /// The charges of a slot after <paramref name="awaySeconds"/> on the wall clock: each recharge that ended while the player was away gave its charge, and the next one started at once (as the slot's own recharge
        /// does). <paramref name="cooldown"/> is one recharge's length (0 or less: everything is back). <paramref name="newRechargeRemaining"/> is 0 when the slot is full.
        /// </summary>
        public static void AdvanceCharges(int charges, int maxCharges, float rechargeRemaining, float cooldown, double awaySeconds, out int newCharges, out float newRechargeRemaining)
        {
            maxCharges = Math.Max(1, Math.Min(MaxCharges, maxCharges));
            newCharges = Math.Max(0, Math.Min(maxCharges, charges < 0 ? maxCharges : charges));
            newRechargeRemaining = 0f;
            if (newCharges >= maxCharges)
                return;
            if (!Finite(cooldown) || cooldown <= 0f)
            {
                newCharges = maxCharges;
                return;
            }
            double away = double.IsNaN(awaySeconds) || awaySeconds < 0 ? 0.0 : awaySeconds;
            double left = Finite(rechargeRemaining) && rechargeRemaining > 0f ? rechargeRemaining : cooldown; // a recharge that was not running starts now
            while (newCharges < maxCharges && away >= left)
            {
                away -= left;
                newCharges++;
                left = cooldown;
            }
            newRechargeRemaining = newCharges < maxCharges ? (float)Math.Max(0.0, left - away) : 0f;
        }
    }
}
