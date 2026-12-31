using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What asks the Black Market when it gives loot. Saved as a number: add new ones at the END.</summary>
[Flags]
public enum BlackMarketSources
{
    None = 0,
    /// <summary>Chests, and anything of your own that names a looter when it drops (see <see cref="ItemDropManager.Drop"/>).</summary>
    Chests = 1,
    Bosses = 2,
    Elites = 4,
    Mobs = 8,
    /// <summary>Urns, barrels, crates.</summary>
    Breakables = 16,
}

/// <summary>How quickly the dealer's prices go up and down.</summary>
public enum BlackMarketPace
{
    Slowly,
    Normal,
    Fast,
}

/// <summary>
/// The Black Market's project settings, and its switch: whether weapons and armour in chests and on mobs can be pieces that players made
/// and sold to a dealer, who pays by what loot asks for (as in Albion Online). Optional: Items ▸ Black Market... puts one at
/// Resources/SimpleMovements/Settings/BlackMarketSettings. Without one, or with <see cref="enabled"/> off, every drop table gives
/// exactly what stands in it.
/// </summary>
[CreateAssetMenu(fileName = "BlackMarketSettings", menuName = "SimpleMovements/Items/Black Market Settings", order = 45)]
public class BlackMarketSettings : ScriptableObject
{
    public const string ResourcesName = "BlackMarketSettings";

    [Tooltip("On: loot asks for pieces players made, and a dealer buys them. Off: every drop table gives what stands in it, as if there were no Black Market. What the dealer holds is kept for when it is turned on again.")]
    public bool enabled;

    // --- loot
    [Tooltip("Who makes the weapons and armour that drop. A drop table can say something else for itself.")]
    public LootMakers loot = LootMakers.PlayersFirst;
    [Tooltip("What asks for players' pieces. Everything else gives what stands in its table.")]
    public BlackMarketSources askedBy = BlackMarketSources.Chests | BlackMarketSources.Bosses | BlackMarketSources.Elites | BlackMarketSources.Mobs;
    [Tooltip("These are never swapped for a player's piece: a story item, a reward you made by hand. (Set pieces and items with powers, traits or an element are safe without being listed.)")]
    public List<ItemSO> serverMade = new List<ItemSO>();
    [Tooltip("Who finds a player's piece reads who made it.")]
    public bool tellWho = true;

    // --- the dealer
    [Tooltip("What the dealer buys. Only what players made themselves at a workshop, never bought or found things.")]
    public GearGroups buys = GearGroups.All;
    [Tooltip("He takes nothing made worse than this (0 to 1: Poor begins at 0.2, Serviceable at 0.4, Good at 0.6, Fine at 0.75).")]
    [Range(0f, 1f)] public float leastQuality = 0.2f;
    [Tooltip("What he usually pays for the work in a piece: this part of what it is worth. More when much is wanted, less when he has plenty. For what it is made of he pays what a merchant does (0.4), or melted gold would be a way to print money.")]
    [Range(0.05f, 1f)] public float pays = 0.6f;
    [Tooltip("Off: he can always pay. On: he pays from a purse that fills again.")]
    public bool limitedPurse;
    [Tooltip("What is in the purse on the first day.")]
    [Min(0)] public int purseStart = 2000;
    [Tooltip("So much comes into it in each hour of play. (And 40 % of what everything is worth that loot asked for and did not find.)")]
    [Min(0)] public int pursePerHour = 300;
    [Tooltip("More than this never lies in it.")]
    [Min(0)] public int purseMost = 10000;

    // --- fine tuning
    [Tooltip("How quickly prices rise when loot asks for more than players bring, and fall when they bring more than it asks for.")]
    public BlackMarketPace pricesMove = BlackMarketPace.Normal;
    [Tooltip("Minutes of play until a piece he bought can turn up in the loot.")]
    [Min(0f)] public float deliveryMinutes = 2f;
    [Tooltip("The money he pays in. Empty = the project's default currency.")]
    public CurrencyDefinition currency;

    // ------------------------------------------------------------------ the project's settings
    private static BlackMarketSettings instance;
    private static bool searched;

    /// <summary>The project's settings (null = there are none: the Black Market is off).</summary>
    public static BlackMarketSettings Instance
    {
        get
        {
            if (instance == null && !searched)
            {
                searched = true;
                instance = SMAssets.Load<BlackMarketSettings>(SMAssets.Settings, ResourcesName);
            }
            return instance;
        }
    }

    /// <summary>Uses these settings from now on (tests, a game's own loading). Null = look for them again.</summary>
    public static void Override(BlackMarketSettings settings)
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

    // ------------------------------------------------------------------ what they mean

    /// <summary>The numbers the market reckons with.</summary>
    public BlackMarketRules Rules => new BlackMarketRules
    {
        pays = pays, pace = pricesMove == BlackMarketPace.Slowly ? 0.25 : pricesMove == BlackMarketPace.Fast ? 0.6 : 0.4, delivery = deliveryMinutes / 60d,
        limitedPurse = limitedPurse, purseStart = purseStart, pursePerHour = pursePerHour, purseMost = purseMost,
    };

    public CurrencyDefinition Money => currency != null ? currency : CurrencyDefinition.Default;

    /// <summary>Is this one of the items nothing takes the place of?</summary>
    public bool IsServerMade(ItemSO item) => serverMade != null && serverMade.Contains(item);
}
