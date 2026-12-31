using System;
using System.Collections.Generic;

/// <summary>A piece as the dealer sees it: what it is, what it is worth, and in what state.</summary>
public struct BlackMarketPiece
{
    /// <summary>What kind of thing it is ("weapon:Sword", see <see cref="BlackMarketGoods"/>).</summary>
    public string kind;
    /// <summary>What it is worth (the item's price).</summary>
    public double worth;
    /// <summary>How much of that is the work; the rest is what it is made of.</summary>
    public double work;
    /// <summary>1 = as new, 0 = worn out.</summary>
    public float condition;
}

/// <summary>What the dealer says to a piece: what he pays, or why he does not take it.</summary>
public struct BlackMarketOffer
{
    /// <summary>What he pays (0 = he does not take it: see <see cref="reason"/>).</summary>
    public int price;
    /// <summary>The kind and the price class he buys it for.</summary>
    public string kind;
    public int grade;
    /// <summary>How the price stands (1 = as usual).</summary>
    public double level;
    /// <summary>Why he does not take it, in his words (empty when he does).</summary>
    public string reason;

    public bool Taken => price > 0;
}

/// <summary>One piece the market holds. Only names and numbers: the item itself is made again from its id when it is needed.</summary>
[Serializable]
public class BlackMarketUnit
{
    /// <summary>The item (<see cref="ItemDatabase"/> id).</summary>
    public string item = "";
    /// <summary>What tells this one piece from every other, also after jewels were fixed on it (see <see cref="BlackMarketGoods.MarkOf"/>).</summary>
    public string mark = "";
    /// <summary>The kind and the price class it was bought for: that is what it answers.</summary>
    public string kind = "";
    public int grade;
    /// <summary>Its name and who made it: known without making the item.</summary>
    public string name = "", maker = "";
    /// <summary>The uses it has left (-1 = as new).</summary>
    public int uses = -1;
    /// <summary>What the dealer paid for it.</summary>
    public int paid;
    /// <summary>Who sold it (the player's lasting key: never shown, never sent).</summary>
    public string seller = "";
    /// <summary>When it was bought (hours of the market's clock).</summary>
    public double at;
}

/// <summary>What loot asked for and players sold of one kind of thing in one price class.</summary>
[Serializable]
public class BlackMarketLine
{
    public string kind = "";
    /// <summary>The price class (see <see cref="BlackMarketRules.From"/>).</summary>
    public int grade;
    /// <summary>How often loot asked and how many were sold lately: both are forgotten little by little (as they were at <see cref="at"/>).</summary>
    public double asked, sold;
    /// <summary>When the two were counted, and when loot asked for the last time (hours of the market's clock).</summary>
    public double at, askedAt = -1d;
    /// <summary>Since the beginning.</summary>
    public int allAsked, allSold, allFound;
    public long allPaid;
}

/// <summary>The market as it is saved with the world.</summary>
[Serializable]
public class BlackMarketSave
{
    public const int CurrentVersion = 1;

    public int version = CurrentVersion;
    /// <summary>The market's clock: hours the game has run in this world.</summary>
    public double hours;
    public double purse = -1d;
    public List<BlackMarketLine> lines = new List<BlackMarketLine>();
    public List<BlackMarketUnit> stock = new List<BlackMarketUnit>();
    /// <summary>Pieces whose item is unknown here (its design or its file is gone): kept aside, and looked at again the next time the world opens.</summary>
    public List<BlackMarketUnit> lost = new List<BlackMarketUnit>();
}
