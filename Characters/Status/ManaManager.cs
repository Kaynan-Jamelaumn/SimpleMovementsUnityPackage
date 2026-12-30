using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The resource abilities are paid with. After <see cref="RegenerationPause"/> seconds without spending any, mana
/// regenerates by Increment Value (changed by the regeneration stats and Increment Factor) every Tick Rate seconds until
/// it is full or some is spent again.
/// </summary>
public class ManaManager : StatusManager
{
    [Header("Mana-related fields")]
    [Tooltip("Seconds without spending mana before it starts to regenerate. Every cost starts the wait again.")]
    [SerializeField] private float manaRegenerationCooldownDuration = 5f;

    private List<CoroutineInfo> manaEffectRoutines = new List<CoroutineInfo>();

    public List<CoroutineInfo> ManaEffectRoutines { get => manaEffectRoutines; set => manaEffectRoutines = value; }

    private void Start()
    {
        // A client's copy keeps the mana the server sent (it may have arrived before Start).
        if (!IsReplica)
            currentValue = maxValue;
    }

    /// <summary>Seconds without spending mana before regeneration starts.</summary>
    public float RegenerationPause => manaRegenerationCooldownDuration;

    private void Update() => TickRegen(Time.deltaTime);

    /// <summary>
    /// Advances regeneration by <paramref name="dt"/> seconds (Update calls it every frame). Does nothing on a client's copy:
    /// the server regenerates.
    /// </summary>
    public void TickRegen(float dt)
    {
        if (!IsReplica)
            TickRegenAfterPause(dt, manaRegenerationCooldownDuration, true);
    }

    protected override void OnValueLost() => PauseRegeneration(manaRegenerationCooldownDuration);

    public void UpdateManaBar()
    {
        UpdateBar(currentValue, maxValue, uiImage);
        currentValue = Mathf.Clamp(currentValue, 0, maxValue);
    }

    public void ConsumeMana(float amount)
    {
        if (IsReplica) return; // costs are paid on the server
        if (currentValue <= 0) return;

        float before = currentValue;
        currentValue -= RemoveFactor(amount);
        currentValue = Mathf.Max(0, currentValue);
        if (currentValue < before)
            OnValueLost(); // regeneration waits again
    }

    public void RestoreMana(float amount)
    {
        if (IsReplica) return;
        currentValue += AddFactor(amount);
        currentValue = Mathf.Min(maxValue, currentValue);
    }

    public override bool HasEnougCurrentValue(float amount) => currentValue - amount >= 0;

    protected override void UpdateStatus() => UpdateBar();
    protected override float AddFactor(float amount) => ApplyFactor(amount, incrementFactor);
    protected override float RemoveFactor(float amount) => ApplyFactor(amount, decrementFactor);

    // Effect methods
    public void AddManaEffect(string effectName, float manaAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        => AddEffect(ManaEffectRoutines, effectName, manaAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplyManaEffectRoutine, nameof(ApplyManaEffectRoutine));

    public void AddManaHealFactorEffect(string effectName, float manaHealFactorAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        => AddEffect(ManaEffectRoutines, effectName, manaHealFactorAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplyManaHealFactorEffectRoutine, nameof(ApplyManaHealFactorEffectRoutine));

    public void AddManaDamageFactorEffect(string effectName, float manaDamageFactorAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        => AddEffect(ManaEffectRoutines, effectName, manaDamageFactorAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplyManaDamageFactorEffectRoutine, nameof(ApplyManaDamageFactorEffectRoutine));

    public void AddManaRegenEffect(string effectName, float manaRegenAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        => AddEffect(ManaEffectRoutines, effectName, manaRegenAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplyManaRegenEffectRoutine, nameof(ApplyManaRegenEffectRoutine));

    public void RemoveManaEffect(string effectName = null, Coroutine effectRoutine = null)
        => RemoveEffect(ManaEffectRoutines, effectName, effectRoutine);

    public void StopAllManaEffects()
        => StopAllEffects(ManaEffectRoutines);

    public void StopAllManaEffectsByType(bool isBuff = true)
        => StopAllEffectsByType(ManaEffectRoutines, isBuff);

    /// <summary>Stops regeneration now; it starts again after the usual wait.</summary>
    public void StopManaRegeneration() => OnValueLost();

    // Coroutines
    public IEnumerator ApplyManaEffectRoutine(string effectName, float manaAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
    {
        return ApplyEffectRoutine(
            effectName,
            manaAmount,
            timeBuffEffect,
            tickCooldown,
            isProcedural,
            isStackable,
            ChangeByEffect,
            ChangeByEffect,
            _ => currentValue = Mathf.Clamp(currentValue, 0f, maxValue)
        );
    }

    public IEnumerator ApplyManaHealFactorEffectRoutine(string effectName, float manaHealFactorAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        // Added while it lasts and taken away exactly when it ends, is replaced or removed.
        => ModifierEffect(effectName, manaHealFactorAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, v => incrementFactor += v);

    public IEnumerator ApplyManaDamageFactorEffectRoutine(string effectName, float manaDamageFactorAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        // Added while it lasts and taken away exactly when it ends, is replaced or removed.
        => ModifierEffect(effectName, manaDamageFactorAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, v => decrementFactor += v);

    public IEnumerator ApplyManaRegenEffectRoutine(string effectName, float manaRegenAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        // Added while it lasts and taken away exactly when it ends, is replaced or removed.
        => ModifierEffect(effectName, manaRegenAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, v => incrementValue += v);
}
