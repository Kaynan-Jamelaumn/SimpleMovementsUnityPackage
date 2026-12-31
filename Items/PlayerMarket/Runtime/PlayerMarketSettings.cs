using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The player market's project settings, and its switch: whether players can sell to each other at a market clerk (as at Albion Online's marketplace).
/// Optional: Items ▸ Player Market... puts one at Resources/SimpleMovements/Settings/PlayerMarketSettings. Without one, or with <see cref="enabled"/> off,
/// every clerk is closed.
/// </summary>
[CreateAssetMenu(fileName = "PlayerMarketSettings", menuName = "SimpleMovements/Items/Player Market Settings", order = 46)]
public class PlayerMarketSettings : ScriptableObject
{
    public const string ResourcesName = "PlayerMarketSettings";

    [Tooltip("On: at a market clerk players sell to each other. Off: every clerk is closed. What lies in the market is kept until it is turned on again.")]
    public bool enabled;

    // --- what the city takes
    [Tooltip("For putting something up, this part of its whole price is paid at once and not given back: at least one coin. Buying costs nothing, nor does selling to somebody who ordered it. " +
             "It keeps the market from being a free storehouse. (Albion Online: 2.5 %.)")]
    [Range(0f, 0.2f)] public float fee = 0.01f;
    [Tooltip("On: ordering something costs the fee too, as in Albion Online. Off: orders are free, because their money lies here anyway - and on a small server they are what gets trade going.")]
    public bool feeOnOrders;
    [Tooltip("This part of what a sale brings goes to the city. The seller pays it. It takes money out of the game, which merchants bring in. (Albion Online: 8 %, or 4 % with Premium.) " +
             "With fee and tax above 10 % together players rather trade face to face, which is free.")]
    [Range(0f, 0.5f)] public float tax = 0.05f;
    [Tooltip("The money everything is paid in. Empty = the project's default currency. A market with money in it keeps the one it has: it is closed until the settings say that one again, or it is started over.")]
    public CurrencyDefinition currency;

    // --- offers and orders
    [Tooltip("Players may order what they look for, and pay for it in advance. Whoever has it sells it to them at once.")]
    public bool orders = true;
    [Tooltip("Hours of play until an offer or an order ends by itself: the goods, or the money, go to its owner. Only hours in which somebody plays count: for four friends 100 hours are about two " +
             "months, for a server that is never empty four days (take 200 there). 0 = never.")]
    [Min(0f)] public float lastsHours = 100f;
    [Tooltip("So many places each player has: offers, orders, and things that wait for them. (What they ordered is brought to them even when all are in use.)")]
    [Range(1, 200)] public int mostOfOne = 30;
    [Tooltip("On: buyers see who sells, and sellers who ordered something. Off: nobody does, as in Albion Online. Who made a forged piece always stands on it.")]
    public bool showNames;
    [Tooltip("These are never traded here: a story item, a reward that belongs to one player. (What merchants do not buy - Can Be Sold is off - cannot be sold here either.)")]
    public List<ItemSO> notTraded = new List<ItemSO>();

    // --- for who runs the game
    [Tooltip("Every deal is written to the log (the Console): who, what, how many, for how much. A dedicated server always does that.")]
    public bool logDeals;

    // ------------------------------------------------------------------ the project's settings
    private static PlayerMarketSettings instance;
    private static bool searched;

    /// <summary>The project's settings (null = there are none: the market is off).</summary>
    public static PlayerMarketSettings Instance
    {
        get
        {
            if (instance == null && !searched)
            {
                searched = true;
                instance = SMAssets.Load<PlayerMarketSettings>(SMAssets.Settings, ResourcesName);
            }
            return instance;
        }
    }

    /// <summary>Uses these settings from now on (tests, a game's own loading). Null = look for them again.</summary>
    public static void Override(PlayerMarketSettings settings)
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
    public PlayerMarketRules Rules => new PlayerMarketRules { fee = fee, feeOnOrders = feeOnOrders, tax = tax, lasts = lastsHours, mostOfOne = Mathf.Max(1, mostOfOne) };

    /// <summary>The money everything is paid in.</summary>
    public CurrencyDefinition Money => currency != null ? currency : CurrencyDefinition.Default;

    public bool IsNotTraded(ItemSO item) => item == null || notTraded != null && notTraded.Contains(item);
}
