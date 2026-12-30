using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>An everyday thing in the bag that has no use of its own - a plate, a candlestick, a skull: made from its id (see <see cref="Goods"/>).</summary>
public class GoodItemSO : MiscItemSO, IRuntimeItem
{
    [NonSerialized] private string id;

    public string RuntimeId => id;
    /// <summary>What it is.</summary>
    public Good Good { get; private set; }

    public void Setup(Good good, string runtimeId, Sprite picture, GameObject model)
    {
        id = runtimeId;
        Good = good;
        name = good.name;
        description = good.description;
        weight = good.weight;
        price = good.price;
        stackMax = Mathf.Max(1, good.stack);
        maxDurability = 1;
        durability = 1;
        SetGridSize(good.cells);
        icon = picture;
        prefab = model;
    }

    public override bool ShowsDurability => false;

    public override void AppendTooltip(List<string> lines)
    {
        lines.Add(Goods.KindName(Good != null ? Good.kind : GoodKind.Curio));
        base.AppendTooltip(lines);
    }
}

/// <summary>An everyday thing that is eaten or drunk - a loaf, a tankard of ale: made from its id (see <see cref="Goods"/>). What it was in stays with whoever drank it.</summary>
public class GoodFoodSO : ConsumableSO, IRuntimeItem
{
    [NonSerialized] private string id;

    public string RuntimeId => id;
    public Good Good { get; private set; }
    /// <summary>Is it drunk rather than eaten?</summary>
    public bool IsDrink => Good != null && Good.kind == GoodKind.Drink;

    public GoodFoodSO()
    {
        itemType = ItemType.Food;
        OneAtATime();
    }

    private void OnEnable() => OneAtATime();

    private void OneAtATime()
    {
        maxDurability = 1;
        durability = 1;
        durabilityReductionPerUse = 1;
        shouldBeDestroyedOn0UsesLeft = true;
    }

    public void Setup(Good good, string runtimeId, Sprite picture, GameObject model)
    {
        id = runtimeId;
        Good = good;
        name = good.name;
        description = good.description;
        weight = good.weight;
        price = good.price;
        stackMax = Mathf.Max(1, good.stack);
        SetGridSize(good.cells);
        icon = picture;
        prefab = model;
        var effects = new List<ConsumableEffect>();
        void Does(ConsumableEffectType what, float amount)
        {
            if (amount != 0f)
                effects.Add(new ConsumableEffect { effectType = what, itemType = ConsumableType.Food, effectName = good.name, amount = amount, applicationChance = 1f, minimumLevel = 1 });
        }
        Does(ConsumableEffectType.Food, good.food);
        Does(ConsumableEffectType.Drink, good.drink);
        Does(ConsumableEffectType.Hp, good.health);
        Does(ConsumableEffectType.Stamina, good.stamina);
        Does(ConsumableEffectType.BodyHeat, good.warmth);
        SetEffects(effects);
        OneAtATime();
    }

    public override bool ShowsDurability => false;

    public override void UseItem(GameObject playerObject, PlayerStatusController statusController = null)
    {
        base.UseItem(playerObject, statusController);
        if (Good != null && !string.IsNullOrEmpty(Good.leaves))
            Goods.Give(statusController != null ? (Component)statusController : playerObject != null ? playerObject.transform : null, Goods.Item(Good.leaves), 1);
    }

    public override void AppendTooltip(List<string> lines)
    {
        lines.Add(Goods.KindName(Good != null ? Good.kind : GoodKind.Food));
        if (Effects != null)
            foreach (ConsumableEffect e in Effects)
                if (e != null)
                    lines.Add(BrewedPotionSO.DescribeEffect(e));
        base.AppendTooltip(lines);
    }
}
