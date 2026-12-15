using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class SpeedManager : MonoBehaviour
{
    [Header("Speed Configuration")]
    [SerializeField] protected float currentSpeed;
    [SerializeField] protected float baseSpeed = 10f;
    [SerializeField] protected float speedWhileRunningMultiplier = 2f;
    [SerializeField] protected float speedWhileCrouchingMultiplier = 0.5f;
    [SerializeField] protected float incrementFactor = 15f;
    [SerializeField] protected float decrementFactor = 15f;
    [SerializeField] protected float statusIncrementValue = 1f;

    private List<CoroutineInfo> speedEffectRoutines = new List<CoroutineInfo>();

    // Undo actions of running effects, so an effect that is replaced or stopped early is reverted exactly
    // (previously a stopped/replaced effect left its change on the speed forever).
    private readonly Dictionary<Coroutine, Action> reverts = new Dictionary<Coroutine, Action>();
    private Action pendingRevert;

    // Properties
    public float Speed => currentSpeed;
    public float BaseSpeed { get => baseSpeed; set { if (!IsReplica) baseSpeed = value; } }
    public float SpeedWhileRunningMultiplier { get => speedWhileRunningMultiplier; set { if (!IsReplica) speedWhileRunningMultiplier = value; } }
    public float SpeedWhileCrouchingMultiplier { get => speedWhileCrouchingMultiplier; set { if (!IsReplica) speedWhileCrouchingMultiplier = value; } }
    public float IncrementFactor { get => incrementFactor; set { if (!IsReplica) incrementFactor = value; } }
    public float DecrementFactor { get => decrementFactor; set { if (!IsReplica) decrementFactor = value; } }
    public float StatusIncrementValue => statusIncrementValue;
    public List<CoroutineInfo> SpeedEffectRoutines { get => speedEffectRoutines; set => speedEffectRoutines = value; }

    /// <summary>
    /// True on a client's copy of a networked character: the server's speed (which already includes slows, roots,
    /// traits, equipment and level-ups) is sent here, so every local write - speed changes, timed effects, base speed and
    /// multipliers - is ignored and no effect routine runs. Always false offline and on the server or host.
    /// </summary>
    public bool IsReplica { get; private set; }

    /// <summary>Switches replica mode (network layer). On: running effects stop without reverting (the server's values follow).</summary>
    public void SetReplica(bool on)
    {
        if (IsReplica == on)
            return;
        IsReplica = on;
        if (!on)
            return;
        StopAllCoroutines();
        reverts.Clear();
        pendingRevert = null;
        speedEffectRoutines.Clear();
    }

    /// <summary>Applies the server's speed values (replicas only; non-finite values are ignored).</summary>
    public void ApplyReplicated(float current, float baseValue, float runMultiplier, float crouchMultiplier)
    {
        if (!IsReplica || !IsFinite(current) || !IsFinite(baseValue) || !IsFinite(runMultiplier) || !IsFinite(crouchMultiplier))
            return;
        currentSpeed = Mathf.Max(0f, current);
        baseSpeed = Mathf.Max(0f, baseValue);
        speedWhileRunningMultiplier = runMultiplier;
        speedWhileCrouchingMultiplier = crouchMultiplier;
    }

    private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    private void Start()
    {
        // Initialize current speed to base speed (a client's copy keeps the speed the server sent)
        if (!IsReplica)
            currentSpeed = baseSpeed;
    }

    // Core speed methods
    public void ModifySpeed(float amount)
    {
        if (IsReplica) return;
        currentSpeed = Mathf.Max(0, currentSpeed + amount);
    }

    public void ModifyBaseSpeed(float amount)
    {
        if (IsReplica) return;
        baseSpeed = Mathf.Max(0, baseSpeed + amount);
        currentSpeed = Mathf.Max(0, currentSpeed + amount); // Also adjust current speed
    }

    public void SetSpeed(float newSpeed)
    {
        if (IsReplica) return;
        currentSpeed = Mathf.Max(0, newSpeed);
    }

    public void ResetToBaseSpeed()
    {
        if (IsReplica) return;
        currentSpeed = baseSpeed;
    }

    public float GetSpeedWithMultiplier(float multiplier)
    {
        return currentSpeed * multiplier;
    }

    // Factor application methods
    public void ModifyIncrementFactor(float amount)
    {
        if (IsReplica) return;
        incrementFactor += amount;
    }

    public void ModifyDecrementFactor(float amount)
    {
        if (IsReplica) return;
        decrementFactor += amount;
    }
    public float ApplyFactor(float amount, float factor) => amount * (1.0f + factor / 100.0f);
    protected float AddFactor(float amount) => ApplyFactor(amount, incrementFactor);
    protected float RemoveFactor(float amount) => ApplyFactor(amount, decrementFactor);

    // Effect system methods
    public void AddSpeedEffect(string effectName, float speedAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        => AddEffect(SpeedEffectRoutines, effectName, speedAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplySpeedEffectRoutine, nameof(ApplySpeedEffectRoutine));

    public void AddSpeedFactorEffect(string effectName, float speedFactorAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        => AddEffect(SpeedEffectRoutines, effectName, speedFactorAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplySpeedFactorEffectRoutine, nameof(ApplySpeedFactorEffectRoutine));

    public void AddSpeedMultiplierEffect(string effectName, float multiplierAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
        => AddEffect(SpeedEffectRoutines, effectName, multiplierAmount, timeBuffEffect, tickCooldown, isProcedural, isStackable, ApplySpeedMultiplierEffectRoutine, nameof(ApplySpeedMultiplierEffectRoutine));

    public void RemoveSpeedEffect(string effectName = null, Coroutine effectRoutine = null)
        => RemoveEffect(SpeedEffectRoutines, effectName, effectRoutine);

    public void StopAllSpeedEffects()
        => StopAllEffects(SpeedEffectRoutines);

    public void StopAllSpeedEffectsByType(bool isBuff = true)
        => StopAllEffectsByType(SpeedEffectRoutines, isBuff);

    /// <summary>Adds the timed speed effects running now to <paramref name="into"/> (the character's save keeps them: the "effects" section).</summary>
    public void CollectRunningEffects(List<CoroutineInfo> into)
    {
        if (into == null)
            return;
        foreach (CoroutineInfo e in speedEffectRoutines)
            if (e != null && e.coroutine != null)
                into.Add(e);
    }

    // Effect management methods (copied from StatusManager pattern). routineName: the routine's own name (nameof), so the character's save can start it again (see StatusManager.AddEffect).
    protected void AddEffect(
        List<CoroutineInfo> effectList,
        string effectName,
        float amount,
        float duration,
        float tickInterval,
        bool isProcedural = false,
        bool isStackable = false,
        Func<string, float, float, float, bool, bool, IEnumerator> effectRoutineFunc = null,
        string routineName = null
    )
    {
        // Slows and hastes of a networked copy run on the server; the resulting speed arrives through replication.
        if (IsReplica)
            return;
        if (effectRoutineFunc == null)
        {
            Debug.LogError("Effect routine function cannot be null.");
            return;
        }

        if (!isStackable)
        {
            var existingEffect = effectList.FirstOrDefault(e => e.effectName == effectName);
            if (existingEffect != null)
            {
                StopAndRemoveEffect(effectList, existingEffect);
            }
        }

        pendingRevert = null;
        IEnumerator routine = effectRoutineFunc(effectName, amount, duration, tickInterval, isProcedural, isStackable);
        Action revert = pendingRevert;
        pendingRevert = null;
        Coroutine effectCoroutine = StartCoroutine(routine);
        if (revert != null && effectCoroutine != null)
            reverts[effectCoroutine] = revert;
        effectList.RemoveAll(e => e == null || e.coroutine == null);
        effectList.Add(new CoroutineInfo
        {
            coroutine = effectCoroutine,
            effectName = effectName,
            isBuff = amount > 0,
            routine = routineName ?? "",
            amount = amount,
            duration = duration,
            tickInterval = tickInterval,
            isProcedural = isProcedural,
            isStackable = isStackable,
            isModifier = revert != null,
            startTime = Time.time,
        });
    }

    protected void RemoveEffect(List<CoroutineInfo> effectList, string effectName = null, Coroutine effectRoutine = null)
    {
        var effectToRemove = effectList.FirstOrDefault(e =>
            (effectName != null && e.effectName == effectName) ||
            (effectRoutine != null && e.coroutine == effectRoutine));

        if (effectToRemove != null)
        {
            StopAndRemoveEffect(effectList, effectToRemove);
        }
    }

    protected void StopAllEffects(List<CoroutineInfo> effectList)
    {
        foreach (var effect in effectList)
        {
            if (effect?.coroutine == null)
                continue;
            StopCoroutine(effect.coroutine);
            RunRevert(effect.coroutine);
        }
        effectList.Clear();
    }

    private void RunRevert(Coroutine coroutine)
    {
        if (coroutine != null && reverts.TryGetValue(coroutine, out Action revert))
        {
            reverts.Remove(coroutine);
            revert?.Invoke();
        }
    }

    public void StopAllEffectsByType(List<CoroutineInfo> effectList, bool isBuff)
    {
        var effectsToStop = effectList.Where(e => e.isBuff == isBuff).ToList();
        foreach (var effect in effectsToStop)
        {
            StopAndRemoveEffect(effectList, effect);
        }
    }

    private void StopAndRemoveEffect(List<CoroutineInfo> effectList, CoroutineInfo effect)
    {
        if (effect.coroutine != null)
        {
            StopCoroutine(effect.coroutine);
            RunRevert(effect.coroutine);
        }
        effectList.Remove(effect);
    }

    // Effect routine implementations
    protected IEnumerator ApplyEffectRoutine(
        string effectName,
        float originalAmount,
        float duration,
        float tickInterval,
        bool isProcedural,
        bool isStackable,
        Action<float> applyPerTick,
        Action<float> applyTotal,
        Action<float> finalAction
    )
    {
        float adjustedAmount = isProcedural ? originalAmount / (duration / tickInterval) : originalAmount;
        float startTime = Time.time;

        if (isProcedural)
        {
            while (Time.time < startTime + duration)
            {
                applyPerTick?.Invoke(adjustedAmount);
                yield return new WaitForSeconds(tickInterval);
            }
        }
        else
        {
            applyTotal?.Invoke(adjustedAmount);
            yield return new WaitForSeconds(duration);
        }

        finalAction?.Invoke(originalAmount);
    }

    public IEnumerator ApplySpeedEffectRoutine(string effectName, float speedAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
    {
        // Tracks exactly how much this effect changed the speed so it can be undone when it ends
        // (previously slows and hastes were permanent).
        float applied = 0f;
        Action revert = () =>
        {
            currentSpeed = Mathf.Max(0, currentSpeed - applied);
            applied = 0f;
        };
        pendingRevert = revert;
        return ApplyEffectRoutine(
            effectName,
            speedAmount,
            timeBuffEffect,
            tickCooldown,
            isProcedural,
            isStackable,
            perTick =>
            {
                float newAmount = perTick > 0 ? AddFactor(perTick) : RemoveFactor(perTick);
                float before = currentSpeed;
                currentSpeed = Mathf.Max(0, currentSpeed + newAmount);
                applied += currentSpeed - before;
            },
            total =>
            {
                float newAmount = total > 0 ? AddFactor(total) : RemoveFactor(total);
                float before = currentSpeed;
                currentSpeed = Mathf.Max(0, currentSpeed + newAmount);
                applied += currentSpeed - before;
            },
            _ => revert()
        );
    }

    public IEnumerator ApplySpeedFactorEffectRoutine(string effectName, float speedFactorAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
    {
        float applied = 0f;
        Action revert = () =>
        {
            incrementFactor -= applied;
            applied = 0f;
        };
        pendingRevert = revert;
        return ApplyEffectRoutine(
            effectName,
            speedFactorAmount,
            timeBuffEffect,
            tickCooldown,
            isProcedural,
            isStackable,
            perTick => { incrementFactor += perTick; applied += perTick; },
            total => { incrementFactor += total; applied += total; },
            _ => revert()
        );
    }

    public IEnumerator ApplySpeedMultiplierEffectRoutine(string effectName, float multiplierAmount, float timeBuffEffect, float tickCooldown, bool isProcedural = false, bool isStackable = false)
    {
        float applied = 0f;
        Action revert = () =>
        {
            speedWhileRunningMultiplier -= applied;
            applied = 0f;
        };
        pendingRevert = revert;
        return ApplyEffectRoutine(
            effectName,
            multiplierAmount,
            timeBuffEffect,
            tickCooldown,
            isProcedural,
            isStackable,
            perTick => { speedWhileRunningMultiplier += perTick; applied += perTick; },
            total => { speedWhileRunningMultiplier += total; applied += total; },
            _ => revert()
        );
    }
}