using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class WeightManager : StatusManager
{
    private const float SpeedReductionFactor = 0.28f;

    [Header("Weight-related fields")]

    [SerializeField] private bool shouldHaveWeight = true;

    private Coroutine weightIncreaseEffectRoutine;
    private readonly List<CoroutineInfo> weightIncreaseEffectRoutines = new List<CoroutineInfo>();
    public List<CoroutineInfo> WeightIncreaseEffectRoutines => weightIncreaseEffectRoutines;
    protected override void UpdateStatus() => UpdateBar();
    protected override float AddFactor(float amount) => ApplyFactor(amount, incrementFactor);
    protected override float RemoveFactor(float amount) => ApplyFactor(amount, decrementFactor);
    private bool warnedNoImage;

    public void UpdateWeightBar()
    {
        if (uiImage == null)
        {
            // Optional (the HUD can show weight elsewhere): say it once, not every frame.
            if (!warnedNoImage)
            {
                warnedNoImage = true;
                Debug.LogWarning($"[Weight] {name}: no Weight Image assigned, the weight bar is not drawn.", this);
            }
            return;
        }

        UpdateBar(currentValue, maxValue, uiImage);
    }

    public void AddWeight(float amount)
    {
        if (IsReplica) return; // the server's inventory decides the weight
        currentValue += amount;
        UpdateWeightBar();
    }

    public void ModifyMaxWeight(float amount)
    {
        if (LimitsLocked) return;
        maxValue += amount;
        UpdateWeightBar();
    }

    public void ConsumeWeight(float amount)
    {
        if (IsReplica) return;
        if (currentValue > 0)
        {
            currentValue = Mathf.Max(0f, currentValue - amount);
            UpdateWeightBar();
        }
    }

    public void AddWeightEffect(string effectName, float weightAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
    {
        AddEffect(WeightIncreaseEffectRoutines, effectName, weightAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplyWeightIncreaseEffectRoutine, nameof(ApplyWeightIncreaseEffectRoutine));
    }

    /// <summary>Carried weight may exceed the max (overloaded), so a replicated value is only kept above 0.</summary>
    protected override float ClampReplicated(float value) => Mathf.Max(0f, value);

    /// <summary>
    /// The speed left of <paramref name="baseSpeed"/> with the weight carried: all of it empty-handed, about 82% of it at 70% of
    /// the carry limit, 59% at the limit and less and less above it.
    /// </summary>
    public float CalculateSpeedBasedOnWeight(float baseSpeed)
    {
        if (!shouldHaveWeight || currentValue <= 0f) return baseSpeed;
        if (maxValue <= 0f) return 0f; // cannot carry anything at all, and carries something

        float weightPercentage = currentValue / maxValue;
        float speedFactor = -SpeedReductionFactor;

        if (weightPercentage >= 0.82f && weightPercentage <= 1.0f)
            speedFactor -= 0.255f;
        else if (currentValue > maxValue)
            speedFactor -= 0.5f;

        return baseSpeed * Mathf.Exp(speedFactor * weightPercentage);
    }

    /// <summary>
    /// Raises the most the character can carry by <paramref name="weightIncreaseAmount"/> for a while (all at once, or tick by tick) and gives exactly that back when the effect ends, is replaced
    /// or is stopped. Before, the all-at-once form SET the maximum to the amount instead of raising it (the tick-by-tick form raised it), and an effect that was replaced or stopped early never gave
    /// its change back; with the timed effects now kept across a relog, the change has to be undoable like every other timed modifier.
    /// </summary>
    public IEnumerator ApplyWeightIncreaseEffectRoutine(string effectName, float weightIncreaseAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        => ModifierEffect(effectName, weightIncreaseAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, v =>
        {
            maxValue += v;
            UpdateWeightBar();
        });
}
