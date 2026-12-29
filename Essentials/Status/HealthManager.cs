using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Hit points. After <see cref="RegenerationPause"/> seconds without losing any, health regenerates by Increment Value
/// (changed by the regeneration stats and Increment Factor) every Tick Rate seconds until it is full or something hurts
/// the character again. The dead and the unconscious do not regenerate.
/// </summary>
public class HealthManager : StatusManager
{
    [Header("Health-related fields")]
    [Tooltip("Seconds without losing health before it starts to regenerate. Every loss (a hit, a poison tick) starts the wait again.")]
    [SerializeField] private float healthRegenCooldownDuration = 15;

    private List<CoroutineInfo> hpEffectRoutines = new List<CoroutineInfo>();
    public List<CoroutineInfo> HpEffectRoutines { get => hpEffectRoutines; set => hpEffectRoutines = value; }

    private void Start()
    {
        // A client's copy keeps the health the server sent (it may have arrived before Start).
        if (!IsReplica)
            currentValue = maxValue;
    }

    /// <summary>
    /// No regeneration while true (set while the character is unconscious): health stays where it is until a revive or a
    /// heal changes it.
    /// </summary>
    public bool RegenerationBlocked { get; set; }

    /// <summary>Seconds without losing health before regeneration starts.</summary>
    public float RegenerationPause => healthRegenCooldownDuration;

    private void Update() => TickRegen(Time.deltaTime);

    /// <summary>
    /// Advances regeneration by <paramref name="dt"/> seconds (Update calls it every frame). Does nothing on a client's copy:
    /// the server regenerates.
    /// </summary>
    public void TickRegen(float dt)
    {
        if (!IsReplica)
            TickRegenAfterPause(dt, healthRegenCooldownDuration, !RegenerationBlocked && currentValue > 0f);
    }

    protected override void OnValueLost() => PauseRegeneration(healthRegenCooldownDuration);

    public void UpdateHpBar()
    {
        UpdateBar(currentValue, maxValue, uiImage);
        currentValue = Mathf.Clamp(currentValue, 0, maxValue);
    }
    public void ConsumeHP(float amount, bool scapeBounds= false)
    {
        if (IsReplica) return; // damage is decided by the server
        if (currentValue <= 0) return;
        float before = currentValue;
        // May pass below 0 for this moment: how far decides between a knock-out and death (Unconsciousness).
        if (scapeBounds) currentValue -= amount;
        else currentValue -= RemoveFactor(amount);
        if (currentValue < before)
            OnValueLost(); // regeneration waits again (a hit that did nothing does not disturb it)
    }

    protected override void UpdateStatus() => UpdateBar();
    protected override float AddFactor(float amount) => ApplyFactor(amount, incrementFactor);
    protected override float RemoveFactor(float amount) => ApplyFactor(amount, decrementFactor);

    public void AddHpEffect(string effectName, float hpAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false) 
        => AddEffect(HpEffectRoutines, effectName, hpAmount,timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplyHpEffectRoutine, nameof(ApplyHpEffectRoutine));

    public void AddHpHealFactorEffect(string effectName, float hpHealFactorAmount, float timeBuffEffect,float tickCooldown, bool isProcedural = false,  bool isStackable = false)
        => AddEffect(HpEffectRoutines, effectName, hpHealFactorAmount, timeBuffEffect,tickCooldown, isProcedural, isStackable, ApplyHpHealFactorEffectRoutine, nameof(ApplyHpHealFactorEffectRoutine));
    public void AddHpDamageFactorEffect(string effectName, float hpDamageFactorAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        => AddEffect(HpEffectRoutines, effectName, hpDamageFactorAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplyHpDamageFactorEffectRoutine, nameof(ApplyHpDamageFactorEffectRoutine));
    public void AddHpRegenEffect(string effectName, float hpRegenAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false) 
        => AddEffect(HpEffectRoutines, effectName, hpRegenAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplyHpRegenEffectRoutine, nameof(ApplyHpRegenEffectRoutine));

    public void RemoveHpEffect(string effectName = null, Coroutine effectRoutine = null)
     => RemoveEffect(HpEffectRoutines, effectName, effectRoutine);

    public void StopAllHpEffects()
        => StopAllEffects(HpEffectRoutines);

    public void StopAllHpEffectsByType(bool isBuff = true)
        => StopAllEffectsByType(HpEffectRoutines, isBuff);

    /// <summary>Stops regeneration now; it starts again after the usual wait.</summary>
    public void StopHpRegeneration() => OnValueLost();

    // One amount of a potion or a poison. It does not lift the health of the dead or the unconscious off 0 (a revive does).
    private void ChangeHpByEffect(float amount)
    {
        if (amount > 0f && currentValue <= 0f)
            return;
        ChangeByEffect(amount);
    }

    public IEnumerator ApplyHpEffectRoutine(string effectName, float hpAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
    {
        return ApplyEffectRoutine(
            effectName,
            hpAmount,
            timeBuffEffect,
            tickCooldown,
            isProcedural,
            isStackable,
            ChangeHpByEffect,
            ChangeHpByEffect,
            _ => currentValue = Mathf.Min(currentValue, maxValue)
        );
    }

    public IEnumerator ApplyHpHealFactorEffectRoutine(string effectName, float hpHealFactorAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        // Added while it lasts and taken away exactly when it ends, is replaced or removed.
        => ModifierEffect(effectName, hpHealFactorAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, v => incrementFactor += v);

    public IEnumerator ApplyHpDamageFactorEffectRoutine(string effectName, float hpDamageFactorAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        // Added while it lasts and taken away exactly when it ends, is replaced or removed.
        => ModifierEffect(effectName, hpDamageFactorAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, v => decrementFactor += v);

    public IEnumerator ApplyHpRegenEffectRoutine(string effectName, float hpRegenAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        // Added while it lasts and taken away exactly when it ends, is replaced or removed.
        => ModifierEffect(effectName, hpRegenAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, v => incrementValue += v);
}
