using System;
using System.Collections.Generic;

/// <summary>
/// Some pieces of one good, as they were in somebody's bag: which item, how many, and what each copy keeps for itself. Only names and numbers:
/// the item itself is made again from its id when it is needed.
/// </summary>
[Serializable]
public class PlayerMarketLot
{
    /// <summary>The item (<see cref="ItemDatabase"/> id).</summary>
    public string item = "";
    /// <summary>What it is traded as (see <see cref="PlayerMarketGoods"/>): the same text for everything that is one good, an iron ingot or an arming sword.</summary>
    public string kind = "";
    /// <summary>Its name: known without making the item.</summary>
    public string name = "";
    public int count;
    /// <summary>
    /// What each copy keeps for itself: the uses it has left, or the item's own number (a potion's strength). The last one belongs to the copy that is
    /// given out next. Shorter than <see cref="count"/>: the first copies have none (they are as new).
    /// </summary>
    public List<int> values = new List<int>();
    /// <summary>How good the worst copy is (0 to 1: how well a sword was made, how strong a potion is); -1 = there is no better or worse, or nobody knows yet.</summary>
    public float quality = -1f;
    /// <summary>Not what somebody expects who orders such a thing: it has been used, or jewels are fixed on it. It is sold from its own offer only.</summary>
    public bool special;
    /// <summary>What one piece is worth by itself, by its quality and its wear (0 = not known). Prices of things that are not alike are compared by it.</summary>
    public float worth;
    /// <summary>What is special about it, in one line: "Fine work (81%), by Ana". Everything below is written when it is put up, so that showing it needs no item.</summary>
    public string words = "";
    /// <summary>What its tooltip says, for things that other machines do not know (a forged sword, a dish).</summary>
    public string about = "";
    /// <summary>The shop category it is listed under ("Weapons").</summary>
    public string sort = "";
    /// <summary>How it is drawn where nobody knows it (see <see cref="PlayerMarketGoods"/>).</summary>
    public string look = "";
    /// <summary>For a weapon with a magazine: the rounds in the copy that is given out next (-1 = it was never loaded).</summary>
    public int rounds = -1;
    /// <summary>For what spoils: since when it has been here (hours of the market's clock). It is older by that when it leaves. -1 = it keeps.</summary>
    public double since = -1d;

    /// <summary>
    /// Are all copies alike, and like everybody else's? Such goods are bought by number, wherever they come from. (What there is something to say about is not:
    /// a rune, a sword nobody has tried yet, a casting. Else one would get another one than one saw.)
    /// </summary>
    public bool IsPlain => values.Count == 0 && !special && quality < 0f && since < 0d && words.Length == 0 && about.Length == 0;

    /// <summary>So many other copies of the same thing, about which there is the same to say.</summary>
    public PlayerMarketLot With(int n, List<int> theirs, int loaded) => new PlayerMarketLot
    {
        item = item, kind = kind, name = name, count = n, quality = quality, special = special, worth = worth, since = since, words = words, about = about, sort = sort, look = look,
        values = new List<int>(theirs), rounds = loaded,
    };

    /// <summary>Takes some pieces off it: the last ones, with what they keep.</summary>
    public PlayerMarketLot Split(int n)
    {
        n = Math.Max(0, Math.Min(n, count));
        int with = Math.Min(n, values.Count);
        PlayerMarketLot part = With(n, values.GetRange(values.Count - with, with), n > 0 ? rounds : -1);
        values.RemoveRange(values.Count - with, with);
        if (n > 0)
            rounds = -1;
        count -= n;
        return part;
    }

    /// <summary>Puts copies that <see cref="Split"/> took (or the first ones of them) back where they were.</summary>
    public void PutBack(PlayerMarketLot part)
    {
        if (part == null || part.count <= 0)
            return;
        values.AddRange(part.values);
        rounds = part.rounds;
        count += part.count;
    }

    /// <summary>Puts another lot of the same item to this one when no copy loses anything by it. False = they stay two.</summary>
    public bool Join(PlayerMarketLot other)
    {
        if (other == null || other.item != item || other.count <= 0 || other.rounds >= 0 || rounds >= 0 || other.special != special || other.quality != quality || other.words != words || Math.Abs(other.worth - worth) > 0.005f || Math.Abs(other.since - since) > 1e-9 || (long)count + other.count > int.MaxValue)
            return false;
        // (Copies without a number are always the first ones: at most one of the two may have both kinds.)
        if (values.Count == count || other.values.Count == 0)
            values.InsertRange(0, other.values);
        else if (other.values.Count == other.count)
            values.AddRange(other.values);
        else
            return false;
        count += other.count;
        return true;
    }
}

/// <summary>Pieces that somebody sells, at a price for each.</summary>
[Serializable]
public class PlayerMarketOffer
{
    public long id;
    /// <summary>Who sells (the player's lasting key: never shown, never sent), and the name to show.</summary>
    public string owner = "", by = "";
    /// <summary>The market it stands in (empty = the one for everybody).</summary>
    public string place = "";
    public int price;
    /// <summary>How many it began with.</summary>
    public int first;
    /// <summary>When it was put up (hours of the market's clock).</summary>
    public double at;
    /// <summary>What its sales have brought so far (before the tax).</summary>
    public long brought;
    public PlayerMarketLot lot = new PlayerMarketLot();
}

/// <summary>Pieces that somebody looks for, at a price for each. The money for all of them has been paid in.</summary>
[Serializable]
public class PlayerMarketOrder
{
    public long id;
    public string owner = "", by = "";
    public string place = "";
    /// <summary>The good, its name, and how good it must be at least (0 = anything will do).</summary>
    public string kind = "", name = "";
    public float least;
    /// <summary>The shop category it is listed under.</summary>
    public string sort = "";
    public int price;
    /// <summary>How many are still missing, and how many were wanted at first.</summary>
    public int count, first;
    public double at;
}

/// <summary>What happened to somebody's offers and orders. Saved as a number: add new ones at the END.</summary>
public enum PlayerMarketEvent
{
    /// <summary>Somebody bought from an offer of yours.</summary>
    Sold,
    /// <summary>Somebody brought what you had ordered.</summary>
    Delivered,
    /// <summary>An offer ran out of time: the goods are in the box.</summary>
    OfferEnded,
    /// <summary>An order ran out of time: the money is in the box.</summary>
    OrderEnded,
    /// <summary>What was for sale has spoiled: nobody would buy it any more, it is in the box.</summary>
    WentBad,
    /// <summary>Such things are not traded any more (who makes the game took them out): goods or money are in the box.</summary>
    NotTraded,
    /// <summary>There were as many orders as there can be, and a bigger one took the place of this one: the money is in the box.</summary>
    MadeRoom,
}

/// <summary>One line of what happened: so many of something, for so much altogether.</summary>
[Serializable]
public class PlayerMarketNews
{
    public PlayerMarketEvent what;
    public string name = "";
    public int count;
    /// <summary>What was paid for it altogether, and what of it the city took.</summary>
    public long sum, tax;
    public double at;
}

/// <summary>What waits for a player at a market: money of sales, goods that were bought or came back, and what happened meanwhile.</summary>
[Serializable]
public class PlayerMarketBox
{
    public string owner = "", place = "";
    public long money;
    public List<PlayerMarketLot> lots = new List<PlayerMarketLot>();
    /// <summary>What happened lately, the oldest first.</summary>
    public List<PlayerMarketNews> news = new List<PlayerMarketNews>();

    public bool IsEmpty => money <= 0 && lots.Count == 0 && news.Count == 0;

    public override string ToString()
    {
        string text = $"{money} money";
        foreach (PlayerMarketLot l in lots)
            text += $", {l.count} x {l.name} ({l.item}) [{string.Join(",", l.values)}]";
        return text;
    }
}

/// <summary>One sale that is remembered.</summary>
[Serializable]
public class PlayerMarketSale
{
    /// <summary>When it was (hours of the market's clock).</summary>
    public double at;
    public int price, count;
    /// <summary>What such a piece was worth (<see cref="PlayerMarketLot.worth"/>).</summary>
    public float worth;
    /// <summary>A number for the two who traded: of the sales between the same two only the last one counts.</summary>
    public int pair;
}

/// <summary>The last sales of a good, the oldest first: what it usually fetches is told by them.</summary>
[Serializable]
public class PlayerMarketPrice
{
    public string kind = "", place = "";
    public List<PlayerMarketSale> sales = new List<PlayerMarketSale>();
}

/// <summary>The market as it is saved with the world.</summary>
[Serializable]
public class PlayerMarketSave
{
    public const int CurrentVersion = 1;

    public int version = CurrentVersion;
    /// <summary>The market's clock: hours somebody played in this world.</summary>
    public double hours;
    public long next = 1;
    /// <summary>What all the money in it is (<see cref="CurrencyDefinition.NetworkKey"/>): 500 silver must not come back as 500 gold.</summary>
    public string currency = "";
    public List<PlayerMarketOffer> offers = new List<PlayerMarketOffer>();
    public List<PlayerMarketOrder> orders = new List<PlayerMarketOrder>();
    public List<PlayerMarketBox> boxes = new List<PlayerMarketBox>();
    public List<PlayerMarketPrice> prices = new List<PlayerMarketPrice>();
    /// <summary>What the city took since the beginning (fees and taxes): money that left the game.</summary>
    public long taken;
}
