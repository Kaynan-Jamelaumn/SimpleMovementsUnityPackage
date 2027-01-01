using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A fruit picked from a tree or a bush: food like a farm's produce - every piece keeps its own quality, by how ripe it was
/// picked; merchants pay by it, a kitchen cooks it, a market sells it. Its id ("fruit:apple_red") names it in saves and in a
/// network session, whether or not the project has an Item Database. See <see cref="FruitItems"/>.
/// </summary>
[CreateAssetMenu(fileName = "Fruit", menuName = "SimpleMovements/Agriculture/Fruit", order = 13)]
public class FruitItemSO : ProduceFoodSO, IRuntimeItem
{
    [Header("Fruit")]
    [Tooltip("The fruit it is: the trees and bushes that bear it give this item (see the Fruit Tree Settings).")]
    [SerializeField] private TreeFruit fruit = TreeFruit.Apple;
    [Tooltip("Which look of the fruit (apples: 0 red, 1 green, 2 golden; gemfruit: 0 amethyst, 1 ruby, 2 emerald).")]
    [SerializeField, Min(0)] private int variety;

    public TreeFruit Fruit => fruit;
    public int Variety => variety;

    /// <summary>Its lasting id: the same on every machine.</summary>
    public new string RuntimeId => FruitItems.IdOf(fruit, variety);

    /// <summary>Makes it the fruit as the game knows it (see <see cref="FruitItems.Data"/>), with this picture and model.</summary>
    public void Setup(FruitItemData data, Sprite picture, GameObject model)
    {
        fruit = data.fruit;
        variety = data.variety;
        // (The farm knows some of them: a red apple is an apple to it.)
        Setup(new PlantSpeciesData
        {
            id = data.species, name = data.name,
            produce = new ProduceSpec
            {
                name = data.name, description = data.description, uses = PlantUses.Food, value = data.price, weight = data.weight, nutrition = data.food,
            },
        }, picture, model);
        var effects = new List<ConsumableEffect>();
        void Does(ConsumableEffectType what, float amount)
        {
            if (amount != 0f)
                effects.Add(new ConsumableEffect { effectType = what, itemType = ConsumableType.Food, effectName = data.name, amount = amount, applicationChance = 1f, minimumLevel = 1 });
        }
        Does(ConsumableEffectType.Food, data.food);
        Does(ConsumableEffectType.Drink, data.drink);
        Does(ConsumableEffectType.Hp, data.health);
        Does(ConsumableEffectType.Stamina, data.stamina);
        Does(ConsumableEffectType.Mana, data.mana);
        Does(ConsumableEffectType.BodyHeat, data.warmth);
        Does(ConsumableEffectType.Sanity, data.calm);
        SetEffects(effects);
        // As large in the hand as a fruit is: on the trees they are drawn larger than life.
        scale = Vector3.one * data.inHand;
        position = Vector3.zero;
        rotation = Vector3.zero;
        SetGridSize(new Vector2Int(data.cells, data.cells));
    }

    public override void ValidateItem(List<string> errors, List<string> warnings)
    {
        base.ValidateItem(errors, warnings);
        if (fruit == TreeFruit.None)
            errors.Add("It is no fruit: choose one.");
    }
}
