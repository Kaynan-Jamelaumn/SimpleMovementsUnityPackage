using System;
using System.Collections.Generic;
using GameNet.Persistence;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The "effects" section of a player (<see cref="TimedStateData"/>): the timed effects of the status managers, the cooldowns and charges of the ability slots, the temporary traits. Captured
    /// with the other sections; put back last (after the vitals and the location), so a resumed heal or poison ticks on the restored health, and a trait's abilities exist before their cooldowns are set.
    /// Server side only.
    /// <para>Every rule of what comes back, and how much of it, is in <see cref="TimedStateRules"/> (plain C#, tested in a container). This class only reads the game's state and calls the game's own
    /// public methods: an effect is started again through its manager's public Add method, named in the switch below (no reflection; a routine that is not in the switch is not started).</para>
    /// </summary>
    public static class TimedStateSections
    {
        // The owner names written in the save (fixed words, not class names: a subclass of a manager keeps its effects).
        public const string Health = "Health";
        public const string Stamina = "Stamina";
        public const string Mana = "Mana";
        public const string Sanity = "Sanity";
        public const string Sleep = "Sleep";
        public const string Oxygen = "Oxygen";
        public const string Weight = "Weight";
        public const string BodyHeat = "BodyHeat";
        public const string Thirst = "Thirst";
        public const string Hunger = "Hunger";
        public const string Speed = "Speed";

        private static readonly List<CoroutineInfo> running = new List<CoroutineInfo>();
        private static readonly List<TimedStateRules.ResumePart> parts = new List<TimedStateRules.ResumePart>();

        // ------------------------------------------------------------------ capture
        /// <summary>The section's text; null when the player has no status controller (the stored section is then left as it is). Always written otherwise, even empty, so an effect that ended is not brought back.</summary>
        public static string Capture(PlayerParts p, long nowUnixMs)
        {
            if (p == null || p.Status == null)
                return null;
            var d = new TimedStateData { savedUnixMs = nowUnixMs };
            CaptureEffects(p.Status, d);
            CaptureCooldowns(p.Root, d);
            CaptureTraits(p.Traits, d);
            return JsonUtility.ToJson(d);
        }

        private static void CaptureEffects(PlayerStatusController s, TimedStateData d)
        {
            Collect(d, Health, s.HpManager);
            Collect(d, Stamina, s.StaminaManager);
            Collect(d, Mana, s.ManaManager);
            Collect(d, Sanity, s.SanityManager);
            Collect(d, Sleep, s.SleepManager);
            Collect(d, Oxygen, s.OxygenManager);
            Collect(d, Weight, s.WeightManager);
            Collect(d, BodyHeat, s.BodyHeatManager);
            Collect(d, Thirst, s.ThirstManager);
            Collect(d, Hunger, s.HungerManager);
            if (s.SpeedManager != null)
            {
                running.Clear();
                s.SpeedManager.CollectRunningEffects(running);
                Add(d, Speed, running);
            }
        }

        private static void Collect(TimedStateData d, string owner, StatusManager m)
        {
            if (m == null)
                return;
            running.Clear();
            m.CollectRunningEffects(running);
            Add(d, owner, running);
        }

        private static void Add(TimedStateData d, string owner, List<CoroutineInfo> list)
        {
            float now = Time.time;
            foreach (CoroutineInfo e in list)
            {
                if (d.effects.Count >= TimedStateRules.MaxEffects)
                    return;
                if (e == null || string.IsNullOrEmpty(e.routine))
                    continue; // started without its routine's name: not saved (see StatusManager.AddEffect)
                var saved = new SavedEffect
                {
                    owner = owner,
                    routine = e.routine,
                    name = e.effectName ?? "",
                    amount = e.amount,
                    duration = e.duration,
                    remaining = TimedStateRules.RemainingOf(e.duration, now - e.startTime),
                    tick = e.tickInterval,
                    procedural = e.isProcedural,
                    stackable = e.isStackable,
                    modifier = e.isModifier,
                };
                // the rules decide at the restore what is still owed (a tick-by-tick effect can owe a tick in its last instant)
                if (saved.remaining > 0f && TimedStateRules.IsSane(saved))
                    d.effects.Add(saved);
            }
        }

        private static void CaptureCooldowns(GameObject root, TimedStateData d)
        {
            AbilityCaster caster = root != null ? root.GetComponentInChildren<PlayerAbilityController>(true) : null;
            if (caster == null)
                return;
            IReadOnlyList<AbilitySlot> slots = caster.Slots;
            for (int i = 0; i < slots.Count && d.cooldowns.Count < TimedStateRules.MaxCooldowns; i++)
            {
                AbilitySlot s = slots[i];
                if (s == null || s.ability == null)
                    continue;
                s.GetNetState(out AbilityPhase phase, out float phaseRemaining, out float phaseLength, out int charges, out float recharge, out float locked);
                bool cooling = phase == AbilityPhase.InCooldown && phaseRemaining >= TimedStateRules.MinRemaining;
                bool missing = charges < s.MaxCharges;
                if (!cooling && !missing && locked < TimedStateRules.MinRemaining)
                    continue; // ready: nothing to keep
                var c = new SavedCooldown
                {
                    ability = s.ability.Id,
                    slot = i,
                    cooling = cooling,
                    phaseRemaining = cooling ? phaseRemaining : 0f,
                    phaseLength = cooling ? phaseLength : 0f,
                    charges = charges,
                    rechargeRemaining = recharge,
                    lockedRemaining = locked,
                };
                if (TimedStateRules.IsSane(c))
                    d.cooldowns.Add(c);
            }
        }

        private static void CaptureTraits(TraitManager traits, TimedStateData d)
        {
            if (traits == null)
                return;
            foreach (ActiveTraitInfo info in traits.AllTraitInfos)
            {
                if (d.traits.Count >= TimedStateRules.MaxTraits)
                    return;
                if (info == null || info.trait == null || !info.isTemporary || info.remainingDuration < TimedStateRules.MinRemaining)
                    continue;
                var t = new SavedTimedTrait { trait = CharacterCatalog.Id(info.trait), remaining = info.remainingDuration };
                if (TimedStateRules.IsSane(t))
                    d.traits.Add(t);
            }
        }

        // ------------------------------------------------------------------ restore
        /// <summary>
        /// Puts a record's "effects" section back. Empty or missing (a character saved before this section existed, or one with nothing running): nothing. The text passed the shape check
        /// (<see cref="CharacterSections.Require"/>) and every entry passes <see cref="TimedStateRules.Sanitize"/> before anything starts. Never throws for a bad entry: it is skipped and counted.
        /// </summary>
        public static void Restore(PlayerParts p, string json, long nowUnixMs)
        {
            if (p == null || string.IsNullOrEmpty(json))
                return;
            CharacterSections.Require(GameSections.Effects, json);
            TimedStateData d = JsonUtility.FromJson<TimedStateData>(json);
            if (d == null)
                return;
            int dropped = TimedStateRules.Sanitize(d);
            int started = 0, skipped = 0;
            if (p.Status != null)
                foreach (SavedEffect e in d.effects)
                {
                    parts.Clear();
                    TimedStateRules.Plan(e, parts);
                    foreach (TimedStateRules.ResumePart part in parts)
                    {
                        if (Start(p.Status, e.owner, e.routine, e.name, part))
                            started++;
                        else
                            skipped++;
                    }
                }
            int cooldowns = RestoreCooldowns(p.Root, d, TimedStateRules.AwaySeconds(d.savedUnixMs, nowUnixMs));
            int traits = RestoreTraits(p.Traits, d);
            if (dropped > 0 || skipped > 0)
                Debug.LogWarning($"[Persistence] Timed effects: {dropped} saved entr{(dropped == 1 ? "y was" : "ies were")} not usable and {skipped} effect{(skipped == 1 ? "" : "s")} could not be started (a manager or routine this game does not have).");
            if (started > 0 || cooldowns > 0 || traits > 0)
                Debug.Log($"[Persistence] Timed state back: {started} effect part(s), {cooldowns} cooldown(s), {traits} temporary trait(s).");
        }

        /// <summary>Starts one part of a saved effect through its manager's public Add method. False when the player has no such manager or the routine is not one this game starts again.</summary>
        private static bool Start(PlayerStatusController s, string owner, string routine, string name, TimedStateRules.ResumePart x)
        {
            float a = x.amount, t = x.duration, k = x.tick;
            bool proc = x.procedural, st = x.stackable;
            switch (owner)
            {
                case Health:
                {
                    HealthManager m = s.HpManager;
                    if (m == null) return false;
                    switch (routine)
                    {
                        case nameof(HealthManager.ApplyHpEffectRoutine): m.AddHpEffect(name, a, t, k, proc, st); return true;
                        case nameof(HealthManager.ApplyHpHealFactorEffectRoutine): m.AddHpHealFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(HealthManager.ApplyHpDamageFactorEffectRoutine): m.AddHpDamageFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(HealthManager.ApplyHpRegenEffectRoutine): m.AddHpRegenEffect(name, a, t, k, proc, st); return true;
                    }
                    return false;
                }
                case Stamina:
                {
                    StaminaManager m = s.StaminaManager;
                    if (m == null) return false;
                    switch (routine)
                    {
                        case nameof(StaminaManager.ApplyStaminaEffectRoutine): m.AddStaminaEffect(name, a, t, k, proc, st); return true;
                        case nameof(StaminaManager.ApplyStaminaHealFactorEffectRoutine): m.AddStaminaHealFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(StaminaManager.ApplyStaminaDamageFactorEffectRoutine): m.AddStaminaDamageFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(StaminaManager.ApplyStaminaRegenEffectRoutine): m.AddStaminaRegenEffect(name, a, t, k, proc, st); return true;
                    }
                    return false;
                }
                case Mana:
                {
                    ManaManager m = s.ManaManager;
                    if (m == null) return false;
                    switch (routine)
                    {
                        case nameof(ManaManager.ApplyManaEffectRoutine): m.AddManaEffect(name, a, t, k, proc, st); return true;
                        case nameof(ManaManager.ApplyManaHealFactorEffectRoutine): m.AddManaHealFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(ManaManager.ApplyManaDamageFactorEffectRoutine): m.AddManaDamageFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(ManaManager.ApplyManaRegenEffectRoutine): m.AddManaRegenEffect(name, a, t, k, proc, st); return true;
                    }
                    return false;
                }
                case Sanity:
                {
                    SanityManager m = s.SanityManager;
                    if (m == null) return false;
                    switch (routine)
                    {
                        case nameof(SanityManager.ApplySanityEffectRoutine): m.AddSanityEffect(name, a, t, k, proc, st); return true;
                        case nameof(SanityManager.ApplySanityHealFactorEffectRoutine): m.AddSanityHealFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(SanityManager.ApplySanityDamageFactorEffectRoutine): m.AddSanityDamageFactorEffect(name, a, t, k, proc, st); return true;
                    }
                    return false;
                }
                case Sleep:
                    if (s.SleepManager == null || routine != nameof(SleepManager.ApplySleepEffectRoutine)) return false;
                    s.SleepManager.AddSleepEffect(name, a, t, k, proc, st);
                    return true;
                case Oxygen:
                    if (s.OxygenManager == null || routine != nameof(OxygenManager.ApplyOxygenEffectRoutine)) return false;
                    s.OxygenManager.AddOxygenEffect(name, a, t, k, proc, st);
                    return true;
                case Weight:
                    if (s.WeightManager == null || routine != nameof(WeightManager.ApplyWeightIncreaseEffectRoutine)) return false;
                    s.WeightManager.AddWeightEffect(name, a, t, k, proc, st);
                    return true;
                case BodyHeat:
                    if (s.BodyHeatManager == null || routine != nameof(BodyHeatManager.ApplyBodyHeatEffectRoutine)) return false;
                    s.BodyHeatManager.AddBodyHeatEffect(name, a, t, k, proc, st);
                    return true;
                case Thirst:
                {
                    ThirstManager m = s.ThirstManager;
                    if (m == null) return false;
                    switch (routine)
                    {
                        case nameof(ThirstManager.ApplyDrinkEffectRoutine): m.AddDrinkEffect(name, a, t, k, proc, st); return true;
                        case nameof(ThirstManager.ApplyDrinkAddFactorEffectRoutine): m.AddDrinkAddFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(ThirstManager.ApplyDrinkRemoveFactorEffectRoutine): m.AddDrinkRemoveFactorEffect(name, a, t, k, proc, st); return true;
                    }
                    return false;
                }
                case Hunger:
                {
                    HungerManager m = s.HungerManager;
                    if (m == null) return false;
                    switch (routine)
                    {
                        case nameof(HungerManager.ApplyFoodEffectRoutine): m.AddFoodEffect(name, a, t, k, proc, st); return true;
                        case nameof(HungerManager.ApplyFoodAddFactorEffectRoutine): m.AddFoodAddFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(HungerManager.ApplyFoodRemoveFactorEffectRoutine): m.AddFoodRemoveFactorEffect(name, a, t, k, proc, st); return true;
                    }
                    return false;
                }
                case Speed:
                {
                    SpeedManager m = s.SpeedManager;
                    if (m == null) return false;
                    switch (routine)
                    {
                        case nameof(SpeedManager.ApplySpeedEffectRoutine): m.AddSpeedEffect(name, a, t, k, proc, st); return true;
                        case nameof(SpeedManager.ApplySpeedFactorEffectRoutine): m.AddSpeedFactorEffect(name, a, t, k, proc, st); return true;
                        case nameof(SpeedManager.ApplySpeedMultiplierEffectRoutine): m.AddSpeedMultiplierEffect(name, a, t, k, proc, st); return true;
                    }
                    return false;
                }
            }
            return false;
        }

        /// <summary>Sets each saved slot's timers, aged by the time the player was away (cooldowns run on the wall clock). The same slot when it still holds the ability, else the first slot that holds it.</summary>
        private static int RestoreCooldowns(GameObject root, TimedStateData d, double awaySeconds)
        {
            AbilityCaster caster = root != null ? root.GetComponentInChildren<PlayerAbilityController>(true) : null;
            if (caster == null || d.cooldowns.Count == 0)
                return 0;
            var used = new HashSet<int>();
            int restored = 0;
            foreach (SavedCooldown c in d.cooldowns)
            {
                AbilitySlot slot = FindSlot(caster, c, used);
                if (slot == null)
                    continue;
                used.Add(slot.Index >= 0 ? slot.Index : c.slot);
                TimedStateRules.CooldownNow now = TimedStateRules.Age(c, slot.MaxCharges, slot.Cooldown, awaySeconds);
                slot.ApplyNetState(now.cooling ? AbilityPhase.InCooldown : AbilityPhase.Ready, now.phaseRemaining, now.phaseLength, now.charges, now.rechargeRemaining, now.lockedRemaining, 0f);
                restored++;
            }
            return restored;
        }

        private static AbilitySlot FindSlot(AbilityCaster caster, SavedCooldown c, HashSet<int> used)
        {
            AbilitySlot same = caster.GetSlot(c.slot);
            if (same != null && !used.Contains(c.slot) && same.ability != null && string.Equals(same.ability.Id, c.ability, StringComparison.Ordinal))
                return same;
            IReadOnlyList<AbilitySlot> slots = caster.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                AbilitySlot s = slots[i];
                if (s != null && !used.Contains(i) && s.ability != null && string.Equals(s.ability.Id, c.ability, StringComparison.Ordinal))
                    return s;
            }
            return null;
        }

        /// <summary>Gives each saved temporary trait back for the time it had left (they wait while the player is away, like the effects). A trait the catalog does not know any more is skipped.</summary>
        private static int RestoreTraits(TraitManager traits, TimedStateData d)
        {
            if (traits == null || d.traits.Count == 0)
                return 0;
            CharacterCatalog catalog = CharacterCatalog.Instance;
            int restored = 0;
            foreach (SavedTimedTrait t in d.traits)
            {
                if (t.remaining < TimedStateRules.MinRemaining)
                    continue;
                Trait trait = catalog != null ? catalog.FindTrait(t.trait) : null;
                if (trait == null)
                    continue;
                traits.AddTemporaryTrait(trait, t.remaining);
                restored++;
            }
            return restored;
        }
    }
}
