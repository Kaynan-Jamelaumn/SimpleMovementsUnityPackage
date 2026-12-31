using System;

/// <summary>
/// The numbers of the market between players and what they mean: the fee for putting something up, the tax on a sale, how long an offer stands. The
/// settings (<see cref="PlayerMarketSettings"/>) fill in what a project may choose; the rest are the constants here.
/// </summary>
public class PlayerMarketRules
{
    /// <summary>For putting something up, this part of its whole price is paid at once and not given back.</summary>
    public double fee = 0.01;
    /// <summary>Orders cost the fee too.</summary>
    public bool feeOnOrders;
    /// <summary>This part of what a sale brings goes to the city.</summary>
    public double tax = 0.05;
    /// <summary>Hours of play until an offer or an order ends by itself (0 = never).</summary>
    public double lasts = 100;
    /// <summary>The most places one player has: offers, orders, and goods that wait to be taken along.</summary>
    public int mostOfOne = 30;

    /// <summary>
    /// The most offers, and the most orders, of everybody together: the book is written with the world, as a whole. Counted apart: orders cost nothing, and
    /// must not keep goods out.
    /// </summary>
    public const int MostOffers = 1500, MostOrders = 500;
    /// <summary>The dearest a single piece may be.</summary>
    public const int DearestPiece = 100_000_000;
    /// <summary>The most pieces in one offer or order.</summary>
    public const int MostPieces = 9999;
    /// <summary>So many lines of what happened are kept for a player, and so many hours of play.</summary>
    public const int MostNews = 12, NewsLast = 48;
    /// <summary>So many goods whose price is remembered, and so many of the last sales of each.</summary>
    public const int MostPrices = 600, MostSales = 9;
    /// <summary>From so many sales on a usual price is one.</summary>
    public const int EnoughSales = 3;
    /// <summary>No sum in the book is higher (a damaged file must not make it overflow).</summary>
    public const long MostMoney = 1_000_000_000_000_000;
    /// <summary>
    /// What is proposed when nothing else is known, as a part of the worth: halfway between what merchants pay and what they ask. For forged gear more: a
    /// Black Market dealer pays about 0.6 at once.
    /// </summary>
    public const double Fair = 0.7, FairForMade = 0.85;
    /// <summary>What a merchant pays, as a part of the worth. Who orders something pays at least that: for less nobody would bring it.</summary>
    public const double Merchant = 0.4;

    /// <summary>What putting it up costs: at least one coin, for all of it together.</summary>
    public long Fee(long total) => total <= 0 || !(fee > 0d) ? 0 : Math.Min(total, Math.Max(1, (long)Math.Ceiling(total * Math.Min(1d, fee) - 1e-6)));

    /// <summary>What ordering something costs, beside its price.</summary>
    public long OrderFee(long total) => feeOnOrders ? Fee(total) : 0;

    /// <summary>What the city takes of a sale. Reckoned on all an offer has brought (<paramref name="before"/>): a hundred sales of one coin are taxed like one of a hundred.</summary>
    public long Tax(long total, long before = 0) => total <= 0 ? 0 : Whole(Math.Max(0, before) + total) - Whole(Math.Max(0, before));

    private long Whole(long sum) => tax > 0d ? Math.Min(sum, (long)Math.Floor(sum * Math.Min(1d, tax) + 1e-6)) : 0;
}
