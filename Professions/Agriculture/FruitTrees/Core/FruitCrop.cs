using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// How one kind of fruit grows on its tree or bush: how long each part of its life lasts, how many pieces a hand takes from
/// one spot, and when in the year it blossoms and ripens. Times are game days (the farm clock's: the Day Night Cycle's
/// pace). Read by <see cref="FruitGrowth"/>.
/// </summary>
[Serializable]
public class FruitCrop
{
    [Tooltip("The fruit (as the tree's Low Poly Tree Fruit names it).")]
    public TreeFruit fruit = TreeFruit.Apple;

    [Header("One pick")]
    [Tooltip("Items taken from one spot at once: 1 apple; 1 or 2 handfuls of berries.")]
    [Min(1)] public int piecesMin = 1;
    [Min(1)] public int piecesMax = 1;

    [Header("A fruit's life (game days)")]
    [Tooltip("The spot stays empty after its fruit was picked or is gone, before it flowers again.")]
    [Min(0f)] public float restDays = 0.5f;
    [Tooltip("Bud, open flower, wilting.")]
    [Min(0.01f)] public float flowerDays = 0.6f;
    [Tooltip("The small green fruit swells to its full size.")]
    [Min(0.01f)] public float greenDays = 1.6f;
    [Tooltip("It takes on its colour.")]
    [Min(0.01f)] public float colouringDays = 0.6f;
    [Tooltip("It hangs ripe, ready to be picked.")]
    [Min(0.01f)] public float ripeDays = 3.5f;
    [Tooltip("It is overripe: still good enough to eat, a little less so every hour.")]
    [Min(0.01f)] public float overripeDays = 0.5f;
    [Tooltip("When nobody picks it, it falls and lies under the tree. Off: it withers where it hangs (berries).")]
    public bool falls = true;
    [Tooltip("How long a fallen fruit lies there before it has rotted away.")]
    [Min(0.01f)] public float lyingDays = 0.8f;

    [Header("With the seasons (Fruit Tree Settings: Follow Seasons)")]
    [Tooltip("It bears fruit the whole year round, whatever the season (coconuts, lemons).")]
    public bool allYear;
    [Tooltip("When it blossoms, in seasons from the first day of spring: 0.25 = a quarter into spring.")]
    [Range(0f, 4f)] public float blossoms = 0.25f;
    [Tooltip("When its fruit are ripe, in seasons from the first day of spring: 2 = the first day of autumn (beyond 4: next year).")]
    [Range(0f, 6f)] public float ripeFrom = 1.9f;
    [Tooltip("When the last of them are gone from the tree.")]
    [Range(0f, 7f)] public float ripeUntil = 2.8f;
    [Tooltip("A picked spot bears again in the same year as long as the new fruit would still ripen in time (berry bushes).")]
    public bool bearsAgain;

    /// <summary>Game days from an empty spot to a ripe fruit.</summary>
    public float RegrowDays => restDays + flowerDays + greenDays + colouringDays;

    /// <summary>Game days from one flower to the next on a spot nobody touches.</summary>
    public float LifeDays => RegrowDays + ripeDays + overripeDays + (falls ? lyingDays : 0f);

    public FruitCrop Clone() => (FruitCrop)MemberwiseClone();

    public void Validate(List<string> problems)
    {
        if (fruit == TreeFruit.None)
            problems.Add("A crop has no fruit.");
        if (piecesMax < piecesMin)
            problems.Add($"{fruit}: Pieces Max is below Pieces Min.");
        if (ripeUntil <= ripeFrom)
            problems.Add($"{fruit}: Ripe Until must be after Ripe From.");
        if (ripeFrom <= blossoms)
            problems.Add($"{fruit}: Ripe From must be after Blossoms.");
    }
}

/// <summary>The built-in crops. A project changes them in its Fruit Tree Settings.</summary>
public static class FruitCrops
{
    /// <summary>Every fruit of the trees and bushes (fresh copies).</summary>
    public static List<FruitCrop> Defaults() => new List<FruitCrop>
    {
        // ---- trees: one fruit at a time, a few days on the twig
        Tree(TreeFruit.Apple, 1, 1, 0.6f, 1.7f, 0.6f, 3.8f, 0.25f, 1.9f, 2.8f),
        Tree(TreeFruit.Pear, 1, 1, 0.6f, 1.7f, 0.6f, 3.6f, 0.25f, 2f, 2.85f),
        Tree(TreeFruit.Cherry, 1, 2, 0.5f, 1.2f, 0.5f, 3f, 0.15f, 1f, 1.7f),
        Tree(TreeFruit.Plum, 1, 1, 0.5f, 1.4f, 0.6f, 3.2f, 0.2f, 1.45f, 2.2f),
        Tree(TreeFruit.Peach, 1, 1, 0.6f, 1.6f, 0.6f, 3f, 0.2f, 1.3f, 2.05f),
        Tree(TreeFruit.Orange, 1, 1, 0.6f, 1.9f, 0.7f, 4.2f, 0.6f, 2.9f, 4.7f),
        AllYear(Tree(TreeFruit.Lemon, 1, 1, 0.6f, 1.8f, 0.6f, 4f, 0.5f, 1.5f, 3.5f)),
        AllYear(Tree(TreeFruit.Coconut, 1, 1, 0.8f, 2.6f, 0.9f, 5f, 0.5f, 1.5f, 3.5f)),
        // ---- bushes: a handful from each bunch, and soon new ones
        Bush(TreeFruit.Blueberry, 1, 2, 0.4f, 1f, 0.4f, 2.6f, 0.4f, 1.2f, 2.1f),
        Bush(TreeFruit.Raspberry, 1, 2, 0.4f, 0.9f, 0.4f, 2.2f, 0.5f, 1.1f, 2.4f),
        Bush(TreeFruit.Blackberry, 1, 2, 0.4f, 1f, 0.4f, 2.4f, 0.7f, 1.6f, 2.6f),
        Bush(TreeFruit.Redcurrant, 1, 2, 0.4f, 0.9f, 0.4f, 2.6f, 0.3f, 1.1f, 1.9f),
        // ---- the fantasy ones: rarer, slower
        Tree(TreeFruit.Moonfruit, 1, 1, 0.8f, 2.4f, 0.8f, 4f, 0.5f, 2.2f, 3.6f),
        Tree(TreeFruit.Emberfruit, 1, 1, 0.8f, 2.4f, 0.8f, 4f, 1.1f, 2f, 3f),
        Tree(TreeFruit.Starfruit, 1, 1, 0.7f, 2f, 0.7f, 3.6f, 0.3f, 1.4f, 2.6f),
        Tree(TreeFruit.Gemfruit, 1, 1, 1f, 3.2f, 1f, 5f, 0.3f, 1.6f, 3.4f),
        Bush(TreeFruit.Frostberry, 1, 2, 0.5f, 1.3f, 0.5f, 2.8f, 2f, 3f, 3.95f),
        Bush(TreeFruit.Glowberry, 1, 2, 0.5f, 1.3f, 0.5f, 2.8f, 0.8f, 1.8f, 3f),
    };

    private static FruitCrop Tree(TreeFruit fruit, int least, int most, float flower, float green, float colouring, float ripe, float blossoms, float from, float until) => new FruitCrop
    {
        fruit = fruit, piecesMin = least, piecesMax = most, restDays = 0.5f, flowerDays = flower, greenDays = green, colouringDays = colouring, ripeDays = ripe,
        overripeDays = 0.5f, falls = true, lyingDays = 0.8f, blossoms = blossoms, ripeFrom = from, ripeUntil = until,
    };

    private static FruitCrop Bush(TreeFruit fruit, int least, int most, float flower, float green, float colouring, float ripe, float blossoms, float from, float until) => new FruitCrop
    {
        fruit = fruit, piecesMin = least, piecesMax = most, restDays = 0.35f, flowerDays = flower, greenDays = green, colouringDays = colouring, ripeDays = ripe,
        overripeDays = 0.4f, falls = false, lyingDays = 0.4f, blossoms = blossoms, ripeFrom = from, ripeUntil = until, bearsAgain = true,
    };

    private static FruitCrop AllYear(FruitCrop crop)
    {
        crop.allYear = true;
        return crop;
    }
}
