using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One fruit in the settings: how it grows, and the item of each of its looks.</summary>
[Serializable]
public class FruitEntry
{
    [Tooltip("How it grows.")]
    public FruitCrop crop = new FruitCrop();
    [Tooltip("The item a hand gets, one for each look of the fruit (apples: red, green, golden; gemfruit: amethyst, ruby, emerald). An empty one is made by the game.")]
    public List<ItemSO> items = new List<ItemSO>();
}

/// <summary>
/// The rules of the fruit trees and berry bushes: how fast the fruit grow and whether they follow the seasons, how far a hand
/// reaches, what shaking a tree brings down, how far away the fruit are still drawn - and for every fruit its life and its item.
/// The package comes with one (Resources/SimpleMovements/Settings/FruitTreeSettings); without it the built-in rules are used.
/// </summary>
[CreateAssetMenu(fileName = ResourcesName, menuName = "SimpleMovements/Agriculture/Fruit Tree Settings", order = 14)]
public class FruitTreeSettings : ScriptableObject
{
    public const string ResourcesName = "FruitTreeSettings";

    [Header("Growing")]
    [Tooltip("How fast the fruit grow (2 = twice as fast). The farm's own Growth Speed counts too.")]
    [Min(0.01f)] public float growthSpeed = 1f;
    [Tooltip("Off: the trees are green and bear all year, some fruit ripe at any time. On: they blossom in spring, bear in their season, turn in autumn and stand bare in winter, with the farm's calendar (Agriculture Database: Days Per Season).")]
    public bool followSeasons;
    [Tooltip("With the seasons: snow lies on the trees in the middle of winter.")]
    public bool snowInWinter = true;

    [Header("Picking")]
    [Tooltip("How far away a fruit can be picked (metres on the ground).")]
    [Range(0.8f, 5f)] public float reach = 2.4f;
    [Tooltip("How high above the player's feet a hand reaches (metres). What hangs higher has to be shaken down.")]
    [Range(1f, 6f)] public float reachHeight = 2.6f;
    [Tooltip("Holding the Interact key goes on picking, one spot after the other, this many seconds apart (0 = one press, one spot).")]
    [Range(0f, 2f)] public float pickEvery = 0.3f;
    [Tooltip("Experience in Botany for each piece picked.")]
    [Min(0f)] public float experience = 0.3f;

    [Header("Shaking")]
    [Tooltip("When no ripe fruit is in reach but some hang higher up, the tree can be shaken: hold Interact, and some of them fall.")]
    public bool canBeShaken = true;
    [Tooltip("How long Interact is held to shake it (seconds).")]
    [Range(0f, 3f)] public float shakeHold = 0.6f;
    [Tooltip("The most fruit that fall at once.")]
    [Range(1, 30)] public int shakeFruit = 5;
    [Tooltip("Seconds before the same tree can be shaken again.")]
    [Range(0f, 30f)] public float shakeAgain = 1.5f;

    [Header("Drawing")]
    [Tooltip("Up to this far away (metres) the fruit are drawn as finely as their tree; beyond it simpler.")]
    [Range(5f, 100f)] public float fullDetailDistance = 22f;
    [Tooltip("Beyond this distance (metres) no fruit are drawn: they are smaller than a dot there.")]
    [Range(20f, 300f)] public float drawDistance = 80f;

    [Header("Saving")]
    [Tooltip("What was picked is saved with the world, until it has grown again.")]
    public bool saveTrees = true;

    [Header("The fruit")]
    [Tooltip("Every fruit of the trees and bushes. One that is missing here grows as it is built in.")]
    public List<FruitEntry> fruits = new List<FruitEntry>();

    [NonSerialized] private Dictionary<TreeFruit, FruitCrop> crops;
    private static Dictionary<TreeFruit, FruitCrop> builtIn;

    // ------------------------------------------------------------------ instance

    private static FruitTreeSettings instance;
    private static bool searched;

    /// <summary>The project's settings, or the built-in ones (never null).</summary>
    public static FruitTreeSettings Instance
    {
        get
        {
            if (instance == null)
            {
                if (!searched)
                {
                    searched = true;
                    instance = SMAssets.Load<FruitTreeSettings>(SMAssets.Settings, ResourcesName);
                }
                if (instance == null)
                {
                    instance = CreateInstance<FruitTreeSettings>();
                    instance.name = ResourcesName + " (built-in)";
                    instance.hideFlags = HideFlags.DontSave;
                }
            }
            return instance;
        }
    }

    /// <summary>Uses these settings (tests, your own bootstrap). Null = look for the project's again.</summary>
    public static void Override(FruitTreeSettings settings)
    {
        instance = settings;
        searched = settings != null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        searched = false;
    }

    private void OnValidate() => MarkChanged();

    /// <summary>Call it after changing the fruit from code.</summary>
    public void MarkChanged() => crops = null;

    // ------------------------------------------------------------------ what they say

    /// <summary>How a fruit grows (null: it is none of a tree's or a bush's).</summary>
    public FruitCrop CropOf(TreeFruit fruit)
    {
        if (crops == null)
        {
            crops = new Dictionary<TreeFruit, FruitCrop>();
            if (fruits != null)
                foreach (FruitEntry e in fruits)
                    if (e != null && e.crop != null && e.crop.fruit != TreeFruit.None && !crops.ContainsKey(e.crop.fruit))
                        crops[e.crop.fruit] = e.crop;
            if (builtIn == null)
            {
                builtIn = new Dictionary<TreeFruit, FruitCrop>();
                foreach (FruitCrop c in FruitCrops.Defaults())
                    builtIn[c.fruit] = c;
            }
            foreach (KeyValuePair<TreeFruit, FruitCrop> c in builtIn)
                if (!crops.ContainsKey(c.Key))
                    crops[c.Key] = c.Value;
        }
        return crops.TryGetValue(fruit, out FruitCrop crop) ? crop : null;
    }

    /// <summary>The project's own item for a look of a fruit (null: the game makes one, see <see cref="FruitItems.Item"/>).</summary>
    public ItemSO ItemOf(TreeFruit fruit, int variety)
    {
        if (fruits != null)
            foreach (FruitEntry e in fruits)
                if (e != null && e.crop != null && e.crop.fruit == fruit && e.items != null && e.items.Count > 0)
                    return variety >= 0 && variety < e.items.Count ? e.items[variety] : null;
        return null;
    }

    /// <summary>The rules every tree shares, with the farm's calendar and pace.</summary>
    public FruitRules Rules
    {
        get
        {
            AgriSettings farm = AgricultureDatabase.Instance.Settings;
            return new FruitRules
            {
                Speed = Mathf.Max(0.001f, growthSpeed * farm.growthSpeed), Seasons = followSeasons,
                DaysPerSeason = Mathf.Max(1, farm.daysPerSeason), StartSeason = farm.startSeason,
            };
        }
    }

    /// <summary>Fills the list with every fruit as it is built in, keeping those that are there.</summary>
    public void AddMissing()
    {
        fruits ??= new List<FruitEntry>();
        foreach (FruitCrop c in FruitCrops.Defaults())
            if (!fruits.Exists(e => e != null && e.crop != null && e.crop.fruit == c.fruit))
                fruits.Add(new FruitEntry { crop = c });
        MarkChanged();
    }

    public void Validate(List<string> problems)
    {
        var seen = new HashSet<TreeFruit>();
        if (fruits != null)
            foreach (FruitEntry e in fruits)
            {
                if (e?.crop == null)
                    continue;
                e.crop.Validate(problems);
                if (!seen.Add(e.crop.fruit))
                    problems.Add($"{e.crop.fruit} is there twice: the first one counts.");
            }
        if (drawDistance < fullDetailDistance)
            problems.Add("Draw Distance is below Full Detail Distance.");
    }
}
