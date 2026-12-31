using System;
using System.Collections.Generic;

/// <summary>What a player's window asks the clerk (as text: see <see cref="INPCService"/>): which page to show, and what to do before.</summary>
[Serializable]
public class PlayerMarketQuestion
{
    /// <summary>The page (see <see cref="PlayerMarketPages"/>), from this row on.</summary>
    public string show = PlayerMarketPages.Goods;
    public int from;
    /// <summary>For the list of goods: only what has these words in its name, only of this category, in this order (see <see cref="PlayerMarketPages"/>).</summary>
    public string search = "", sort = "";
    public int order;
    /// <summary>For the page of one good, and to order it: which one, and its offers from this one on. (The lists of goods show it beside them.)</summary>
    public string kind = "";
    public int fromOffer;

    /// <summary>What to do (empty = only show): see <see cref="PlayerMarketService"/>.</summary>
    public string act = "";
    /// <summary>The stack to sell: the item and the slot it lies in.</summary>
    public string item = "";
    public int area = -1, index = -1;
    /// <summary>The offer or the order that is meant.</summary>
    public long id;
    /// <summary>How many, at what price each.</summary>
    public int count, price;
    /// <summary>What it costs or brings altogether, as the player was shown it: anything worse is shown again first.</summary>
    public long sum;
    /// <summary>For an order: how good it must be at least (0 to 1).</summary>
    public float least;
    /// <summary>The number of this click: asking a second time because the answer was lost does nothing twice.</summary>
    public string click = "";
}

/// <summary>The pages of the market's window, and how the goods can be sorted.</summary>
public static class PlayerMarketPages
{
    /// <summary>What is for sale, what others look for, one good; what the player could sell, their own offers and orders, what waits for them.</summary>
    public const string Goods = "goods", Wanted = "wanted", Good = "good", Bag = "bag", Mine = "mine", Box = "box";
    public const int ByName = 0, Cheapest = 1, Newest = 2;
    /// <summary>So many rows are on a page.</summary>
    public const int Length = 20;
}

/// <summary>A good in the list: everything that is traded as the same thing.</summary>
[Serializable]
public class PlayerMarketGoodRow
{
    public string kind = "", name = "", look = "", sort = "";
    /// <summary>The lowest price and how many are offered (0 = none), and how many of them are the player's own.</summary>
    public int from, count, mine;
    /// <summary>What is paid for one on order, at best, and how many are wanted (0 = none); and how many the player carries.</summary>
    public int pays, wanted, have;
}

/// <summary>One line on a good's page: so many pieces at a price, on offer or wanted.</summary>
[Serializable]
public class PlayerMarketOfferRow
{
    /// <summary>The offer it is (0 = several that are all alike: they are bought by number, from the cheapest on).</summary>
    public long id;
    public int price, count;
    public string name = "", words = "", about = "", look = "", by = "";
    public float worth;
    /// <summary>What such a piece usually fetches, by its worth (0 = that is told for all of them, or nobody knows).</summary>
    public int usual;
    public bool mine;
    /// <summary>For an order: how good it must be at least.</summary>
    public float least;
}

/// <summary>The page of one good.</summary>
[Serializable]
public class PlayerMarketGoodPage
{
    public string kind = "", name = "", look = "";
    /// <summary>The offers from a row on, and so many there are; and the best paid orders.</summary>
    public List<PlayerMarketOfferRow> offers = new List<PlayerMarketOfferRow>();
    public int from, all;
    public List<PlayerMarketOfferRow> orders = new List<PlayerMarketOfferRow>();
    public int wanted;
    /// <summary>What one usually fetches (0 = none was sold yet), by so many of the last sales, and what the last one did.</summary>
    public int usual, last, sales;
    /// <summary>May it be ordered?</summary>
    public bool canOrder;
}

/// <summary>So many that are wanted at a price.</summary>
[Serializable]
public class PlayerMarketBid
{
    public int price, count;
}

/// <summary>A stack in the player's bag, as the clerk sees it.</summary>
[Serializable]
public class PlayerMarketBagRow
{
    public string item = "", kind = "", name = "", words = "";
    public int area, index, count;
    /// <summary>Why it cannot be sold here (empty = it can).</summary>
    public string reason = "";
    /// <summary>The price each that is proposed; the lowest that others ask for one like it; what it usually fetches (0 = none was sold), by so many sales; what one is worth.</summary>
    public int price, lowest, usual, sales;
    public float worth;
    /// <summary>Who would buy it at once, the best paid first: so many of the best copies in the stack can be sold to them.</summary>
    public List<PlayerMarketBid> bids = new List<PlayerMarketBid>();
}

/// <summary>An offer or an order of the player's own.</summary>
[Serializable]
public class PlayerMarketMineRow
{
    public long id;
    public bool order;
    public string kind = "", name = "", words = "", look = "";
    public int price, count, first;
    /// <summary>Hours of play it still stands (-1 = for ever), and for an order how good it must be at least.</summary>
    public double left;
    public float least;
}

/// <summary>Goods that wait for the player.</summary>
[Serializable]
public class PlayerMarketBoxRow
{
    public string kind = "", name = "", words = "", look = "";
    public int count;
}

/// <summary>What the clerk answers: what came of the deed, and the page that was asked for.</summary>
[Serializable]
public class PlayerMarketAnswer
{
    /// <summary>Why the market is closed (empty = it is open).</summary>
    public string closed = "";
    /// <summary>What came of what was to be done, in words; <see cref="done"/>: it went through.</summary>
    public string message = "";
    public bool done;
    public string click = "";

    /// <summary>The page, from this row of so many on.</summary>
    public string show = "";
    public int from, all;
    public string currency = "";
    /// <summary>What the city takes: the window reckons with it before anybody clicks.</summary>
    public float fee, tax;
    public bool feeOnOrders, orders;
    /// <summary>So many things (money is one) wait for the player here, so many places they use and have, and so many kinds of goods others look for.</summary>
    public int waiting, own, mostOwn, wanted;
    /// <summary>The player plays alone (only another character of theirs could ever buy something), and their bag is not kept when the game ends (what lies here is).</summary>
    public bool alone, bagIsLost;

    public List<PlayerMarketGoodRow> goods = new List<PlayerMarketGoodRow>();
    public PlayerMarketGoodPage good = new PlayerMarketGoodPage();
    public List<PlayerMarketBagRow> bag = new List<PlayerMarketBagRow>();
    public List<PlayerMarketMineRow> mine = new List<PlayerMarketMineRow>();
    public List<PlayerMarketBoxRow> box = new List<PlayerMarketBoxRow>();
    public long money;
    /// <summary>What happened to the player's offers and orders lately, one line each, the newest first.</summary>
    public List<string> news = new List<string>();
}
