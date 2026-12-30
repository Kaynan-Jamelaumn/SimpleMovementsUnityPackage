using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A dish from the kitchen (<see cref="CraftDish"/>): made at runtime from its definition (<see cref="CraftDishItems"/>), never an
/// asset. Every copy keeps its own quality and marks like a harvested piece and spoils with the dish's own shelf life: a well cooked
/// copy sates more, one with germs that lived through the heat (or cooked from rotten meat) makes whoever eats it sick, and a
/// carrier's flesh not cooked through may give trichinosis (parasites, with the injury system on). Eating it also gives its meal:
/// the effects of its course, its taste, its salt and its seasonings (<see cref="CraftMealEffects"/>), as strong as the copy is good.
/// </summary>
public class CookedFoodSO : ConsumableSO, IRuntimeItem, IPerishableItem, IItemInstanceTooltip, IItemInstanceValue, IItemTimeAging, IItemPlayAging
{
    /// <summary>Marks that make a copy unfit to eat.</summary>
    public const HarvestMarks Sickening = HarvestedFoodSO.Sickening;
    /// <summary>Health lost over <see cref="SicknessSeconds"/> by eating a bad copy (scaled by how bad it is), and the chance of an illness.</summary>
    public const float SicknessDamage = 18f, SicknessSeconds = 20f, IllnessChance = 0.5f;
    /// <summary>The chance that undercooked carrier flesh gives parasites (scaled by the copy's quality: a worse cut, a worse chance).</summary>
    public const float TrichinaeChance = 0.35f;

    [NonSerialized] private string runtimeId;
    [NonSerialized] private CraftDish dish;

    public string RuntimeId => runtimeId;
    /// <summary>What the dish is (a copy: changing it changes nothing).</summary>
    public CraftDish Dish => dish?.Clone();
    public double ShelfLifeMinutes => dish != null ? dish.shelfMinutes : 0.0;
    public string PerishKey => runtimeId ?? "";
    public override bool ShowsDurability => false;

    public bool AgeAway(IList<int> values, int count, double awaySeconds) => HarvestAging.AgeAway(this, values, count, awaySeconds);
    public bool AgesInPlay => HarvestAging.Spoils(this);
    public bool AgeInPlay(IList<int> values, int count, double seconds) => HarvestAging.AgeInPlay(this, values, count, seconds);

    public CookedFoodSO()
    {
        itemType = ItemType.Food;
        stackMax = 20;
        UsesOneCopyPerBite();
    }

    private void OnEnable() => UsesOneCopyPerBite();

    // each bite eats one copy: its value goes with it
    private void UsesOneCopyPerBite()
    {
        maxDurability = 1;
        durability = 1;
        durabilityReductionPerUse = int.MaxValue;
        shouldBeDestroyedOn0UsesLeft = true;
    }

    /// <summary>Makes this the dish <paramref name="d"/> under <paramref name="id"/>, looking like <paramref name="looks"/> (its main ingredient).</summary>
    public void Become(string id, CraftDish d, ItemSO looks)
    {
        runtimeId = id;
        dish = d.Clone();
        name = d.name;
        description = d.description;
        itemType = ItemType.Food;
        price = Mathf.Max(0.01f, d.value);
        weight = Mathf.Max(0.01f, d.weight);
        stackMax = d.form == CraftDishForm.Stew || d.form == CraftDishForm.Soup || d.form == CraftDishForm.Broth || d.form == CraftDishForm.Porridge ? 10 : 20;
        TakeLooks(looks);
        var effects = new List<ConsumableEffect>();
        if (d.food > 0f)
            effects.Add(new ConsumableEffect { effectType = ConsumableEffectType.Food, itemType = ConsumableType.Food, effectName = d.name, amount = d.food, applicationChance = 1f, minimumLevel = 1 });
        if (d.drink > 0f)
            effects.Add(new ConsumableEffect { effectType = ConsumableEffectType.Drink, itemType = ConsumableType.Food, effectName = d.name, amount = d.drink, applicationChance = 1f, minimumLevel = 1 });
        SetEffects(effects);
        UsesOneCopyPerBite();
    }

    /// <summary>Shows the icon and model of <paramref name="looks"/> (its main ingredient; it may arrive after the dish on a client).</summary>
    public void TakeLooks(ItemSO looks)
    {
        if (looks == null || looks == this)
            return;
        if (looks.Icon != null) icon = looks.Icon;
        if (looks.Prefab != null) prefab = looks.Prefab;
    }

    /// <summary>A well cooked copy sates fully, a poor one less; a sickening one hardly at all.</summary>
    protected override float EffectScale(InventoryItem instance)
    {
        if (!HarvestItemCode.TryDecode(HarvestedItemInfo.CodeOf(instance), out double q, out HarvestMarks marks))
            return 1f;
        float scale = 0.55f + 0.45f * (float)q;
        return (marks & Sickening) != 0 ? scale * 0.3f : scale;
    }

    public override void UseItem(GameObject player, PlayerStatusController statusController, InventoryItem instance)
    {
        int code = HarvestedItemInfo.CodeOf(instance);
        float strength = Mathf.Max(0f, EffectScale(instance));
        base.UseItem(player, statusController, instance);
        if (statusController != null && dish != null)
            CraftMealEffects.Eat(statusController, dish, strength);
        if (statusController == null || !HarvestItemCode.TryDecode(code, out double q, out HarvestMarks marks))
            return;
        if (dish != null && dish.parasites)
            Expose(statusController, InjuryDefaults.Parasites, TrichinaeChance * (1.2f - 0.4f * (float)q));
        if ((marks & Sickening) == 0 || statusController.HpManager == null)
            return;
        int bad = 0;
        foreach (HarvestMarks m in new[] { HarvestMarks.Spoiled, HarvestMarks.Poisoned, HarvestMarks.Tainted, HarvestMarks.Contaminated, HarvestMarks.GutShot })
            if ((marks & m) != 0) bad++;
        float harm = SicknessDamage * (0.6f + 0.25f * bad) * (1.3f - 0.6f * (float)q);
        statusController.HpManager.AddHpEffect($"Sick from {Name.ToLowerInvariant()}", -harm, SicknessSeconds, 2f, true, false);
        InventoryManager.For(statusController)?.ShowMessage($"The {Name.ToLowerInvariant()} was bad: you feel sick.", InventoryFeedback.Kind.Warning);
        float chance = Mathf.Clamp01(IllnessChance * (0.7f + 0.2f * bad) * (1.2f - 0.4f * (float)q));
        Expose(statusController, InjuryDefaults.FoodPoisoning, chance);
        if ((marks & HarvestMarks.Tainted) != 0)
            Expose(statusController, InjuryDefaults.Dysentery, chance * 0.5f);
    }

    private static void Expose(PlayerStatusController statusController, string illness, float chance)
    {
        if (chance <= 0f || !InjurySettings.IsEnabled)
            return;
        InjuryController injuries = InjuryController.For(statusController);
        if (injuries != null && injuries.RulesHere)
            injuries.Expose(illness, Mathf.Clamp01(chance));
    }

    public float InstanceValueFactor(InventoryItem stack, int fromTop = 0) =>
        (float)HarvestItemCode.ValueFactor(HarvestedItemInfo.QualityOf(stack, fromTop));

    public void AppendInstanceTooltip(InventoryItem item, List<string> lines)
    {
        HarvestedItemInfo.InstanceTooltip(item, lines);
        if (HarvestItemCode.TryDecode(HarvestedItemInfo.CodeOf(item), out _, out HarvestMarks marks) && (marks & Sickening) != 0)
            lines.Add("<color=#f0a090>Not fit to eat: it will make you sick.</color>");
    }

    public override void AppendTooltip(List<string> lines)
    {
        string course = dish != null ? CraftMeal.CourseWord(dish.course) : "";
        lines.Add(dish != null && dish.method == CraftDishMethod.Fresh ? "Food (raw: cook it first)" : course.Length > 0 ? "Cooked food: " + course : "Cooked food");
        if (Effects != null)
            foreach (ConsumableEffect e in Effects)
                if (e != null) lines.Add(BrewedPotionSO.DescribeEffect(e));
        if (dish != null)
            foreach (CraftMealEffect m in CraftMealEffects.Of(dish))
                lines.Add($"<color={(m.amount < 0 && m.stat != CraftMealStat.HungerDrain ? "#f0c080" : "#8fd68f")}>{m.Line}</color>");
        if (dish != null && dish.shelfMinutes > 0f)
            lines.Add($"<color=#9aa0a6>Keeps about {HarvestText.Minutes(dish.shelfMinutes)} at 20 °C.</color>");
        if (dish != null && dish.parasites)
            lines.Add("<color=#f0a090>Carrier flesh not cooked through: it may give trichinosis.</color>");
    }
}
