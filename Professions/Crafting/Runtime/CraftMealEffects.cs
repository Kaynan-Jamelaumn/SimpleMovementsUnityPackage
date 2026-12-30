using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Puts a dish's meal (<see cref="CraftMeal"/>) onto whoever eats it: each effect onto the status it changes, at the copy's
/// strength; a dish's delight not again while it still runs; a full meal when the fourth course joins the other three. The sizes
/// are the Crafting Database's (<see cref="CraftDatabase.meals"/>). Timed effects run where the status rules run (the server: a
/// replica ignores them) and are kept by the character's save like any other timed effect.
/// </summary>
public static class CraftMealEffects
{
    /// <summary>Seconds between two gains of an effect spread over its time.</summary>
    public const float Tick = 2f;

    /// <summary>The project's meal settings (the Crafting Database's; its defaults without one).</summary>
    public static CraftMealSettings Settings
    {
        get
        {
            CraftDatabase db = CraftDatabase.Instance;
            return db != null ? db.meals : null;
        }
    }

    /// <summary>The effects of eating <paramref name="dish"/>, as the tooltip lists them.</summary>
    public static List<CraftMealEffect> Of(CraftDish dish) => CraftMeal.Effects(dish, Settings);

    /// <summary>
    /// <paramref name="eater"/> eats a serving of <paramref name="dish"/> whose copy is <paramref name="scale"/> as strong as a
    /// perfect one (its quality; a sickening copy far less).
    /// </summary>
    public static void Eat(PlayerStatusController eater, CraftDish dish, float scale)
    {
        if (eater == null || dish == null)
            return;
        CraftMealSettings settings = Settings;
        List<CraftMealEffect> effects = CraftMeal.Effects(dish, settings);
        if (effects.Count == 0)
            return;
        bool delighted = false, jaded = false;
        foreach (CraftMealEffect e in effects)
        {
            if (CraftMeal.IsDelight(e.name))
            {
                if (!MayDelight(eater, e.name))
                {
                    jaded = eater.SanityManager != null;
                    continue;
                }
                delighted = true;
            }
            Apply(eater, e, scale);
        }
        InventoryManager inventory = InventoryManager.For(eater);
        string what = (dish.name ?? "dish").ToLowerInvariant();
        if (jaded)
        {
            inventory?.ShowMessage($"The {what} is not as good as the first plate.", InventoryFeedback.Kind.Info);
            // the senses tire of one flavour: a lesson in the eater's journal, once (only where they already keep one)
            CraftKnowledge k = eater.GetComponentInParent<CraftKnowledge>();
            if (k != null) k.LearnInsight("cook_variety");
        }
        else if (delighted)
            inventory?.ShowMessage($"Delicious: the {what}.", InventoryFeedback.Kind.Info);
        if (FullMeal(eater, settings))
            inventory?.ShowMessage("A full meal: a main course, a staple, a soup and a sweet.", InventoryFeedback.Kind.Info);
    }

    /// <summary>Starts <paramref name="e"/> on <paramref name="eater"/> at <paramref name="scale"/> of its amount (nothing for a status the character does not have).</summary>
    public static void Apply(PlayerStatusController eater, CraftMealEffect e, float scale = 1f)
    {
        if (eater == null || e == null)
            return;
        float amount = e.amount * Mathf.Max(0f, scale);
        if (Mathf.Abs(amount) < 0.01f || e.seconds <= 0f)
            return;
        switch (e.stat)
        {
            case CraftMealStat.HealthGain:
                if (eater.HpManager != null) eater.HpManager.AddHpHealFactorEffect(e.name, amount, e.seconds, Tick, false, false);
                break;
            case CraftMealStat.StaminaGain:
                if (eater.StaminaManager != null) eater.StaminaManager.AddStaminaHealFactorEffect(e.name, amount, e.seconds, Tick, false, false);
                break;
            case CraftMealStat.ManaGain:
                if (eater.ManaManager != null) eater.ManaManager.AddManaHealFactorEffect(e.name, amount, e.seconds, Tick, false, false);
                break;
            case CraftMealStat.Sanity:
                if (eater.SanityManager != null) eater.SanityManager.AddSanityEffect(e.name, amount, e.seconds, Tick, true, false);
                break;
            case CraftMealStat.BodyHeat:
                if (eater.BodyHeatManager != null) eater.BodyHeatManager.AddBodyHeatEffect(e.name, amount, e.seconds, Tick, true, false);
                break;
            case CraftMealStat.HungerDrain:
                if (eater.HungerManager != null) eater.HungerManager.AddFoodRemoveFactorEffect(e.name, amount, e.seconds, Tick, false, false);
                break;
            case CraftMealStat.ThirstDrain:
                if (eater.ThirstManager != null) eater.ThirstManager.AddDrinkRemoveFactorEffect(e.name, amount, e.seconds, Tick, false, false);
                break;
        }
    }

    // a dish's delight: not while the same dish's still runs; the oldest of the others gives way past the most
    private static bool MayDelight(PlayerStatusController eater, string name)
    {
        SanityManager sanity = eater.SanityManager;
        if (sanity == null || sanity.SanityEffectRoutines == null)
            return false;
        var running = new List<string>();
        foreach (CoroutineInfo r in sanity.SanityEffectRoutines)
            if (r != null && r.coroutine != null && CraftMeal.IsDelight(r.effectName))
                running.Add(r.effectName);
        var drop = new List<string>();
        if (!CraftMeal.MayDelight(running, name, drop))
            return false;
        foreach (string old in drop)
            sanity.RemoveSanityEffect(old);
        return true;
    }

    // the fourth course while the other three still run (and no full meal running yet): the full meal's effects
    private static bool FullMeal(PlayerStatusController eater, CraftMealSettings settings)
    {
        var running = new List<CoroutineInfo>();
        if (eater.HpManager != null) eater.HpManager.CollectRunningEffects(running);
        if (eater.StaminaManager != null) eater.StaminaManager.CollectRunningEffects(running);
        if (eater.BodyHeatManager != null) eater.BodyHeatManager.CollectRunningEffects(running);
        if (eater.SanityManager != null) eater.SanityManager.CollectRunningEffects(running);
        if (eater.HungerManager != null) eater.HungerManager.CollectRunningEffects(running);
        var names = new HashSet<string>();
        foreach (CoroutineInfo r in running)
            if (r != null && !string.IsNullOrEmpty(r.effectName))
                names.Add(r.effectName);
        if (names.Contains(CraftMeal.FeastName) || !CraftMeal.IsFullMeal(names))
            return false;
        List<CraftMealEffect> feast = CraftMeal.FeastEffects(settings);
        foreach (CraftMealEffect e in feast)
            Apply(eater, e);
        return feast.Count > 0;
    }
}
