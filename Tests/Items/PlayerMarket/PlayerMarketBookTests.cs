#if UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Edit Mode tests of the market's rules, without a scene or an item: who trades with whom and at what price, what the city takes, what comes back,
/// what a thing usually fetches - and that no coin and no piece ever gets lost or appears twice, whatever players do.
/// </summary>
public class PlayerMarketBookTests
{
    private const string Ana = "ana", Bram = "bram", Cleo = "cleo";

    private static PlayerMarketBook Book(double fee = 0d, double tax = 0d, double lasts = 0d, int most = 30) =>
        new PlayerMarketBook(new PlayerMarketRules { fee = fee, tax = tax, lasts = lasts, mostOfOne = most });

    private static PlayerMarketLot Lot(string kind, int count, float quality = -1f, bool special = false, float worth = 0f, params int[] values) =>
        new PlayerMarketLot { item = kind, kind = kind, name = kind, count = count, quality = quality, special = special, worth = worth, values = values.ToList() };

    private static PlayerMarketDeal Offer(PlayerMarketBook b, string who, string kind, int count, int price) => b.Sell(who, who, "", Lot(kind, count), price, true);

    private static PlayerMarketDeal Order(PlayerMarketBook b, string who, string kind, int count, int price, float least = 0f) =>
        b.Buy(who, who, "", kind, kind, kind, least, count, price, (long)count * price, true);

    private static PlayerMarketDeal BuyNow(PlayerMarketBook b, string who, string kind, int count)
    {
        PlayerMarketQuote q = b.Quote(kind, "", count, who);
        return b.Buy(who, who, "", kind, kind, kind, 0f, q.count, q.dearest, q.sum, false);
    }

    // ------------------------------------------------------------------ who trades with whom

    [Test]
    public void TheCheapestIsBoughtFirst_AmongEqualsTheOlder()
    {
        PlayerMarketBook b = Book();
        Offer(b, Ana, "ore", 5, 12);
        Offer(b, Bram, "ore", 5, 10);
        Offer(b, Cleo, "ore", 5, 10);
        PlayerMarketQuote q = b.Quote("ore", "", 12, "dora");
        Assert.AreEqual((12, 5 * 10 + 5 * 10 + 2 * 12, 12), (q.count, q.sum, q.dearest));
        PlayerMarketDeal d = BuyNow(b, "dora", "ore", 7);
        Assert.AreEqual((7, 70L), (d.count, d.sum));
        Assert.AreEqual(7, d.lots.Sum(l => l.count), "they lie in the buyer's box");
        Assert.AreEqual(50, b.Box(Bram, "").money, "all of the older one's");
        Assert.AreEqual(20, b.Box(Cleo, "").money);
        Assert.IsNull(b.Box(Ana, ""));
    }

    [Test]
    public void ThePriceIsThatOfWhoStoodThereFirst()
    {
        PlayerMarketBook b = Book();
        Order(b, Ana, "sword", 1, 100);
        PlayerMarketDeal sale = Offer(b, Bram, "sword", 1, 60);
        Assert.AreEqual((1, 100L, 0L), (sale.count, sale.sum, sale.id), "who asks less than somebody already pays gets what they pay");
        Assert.AreEqual(1, b.Box(Ana, "").lots.Count);

        Offer(b, Bram, "helmet", 1, 60);
        PlayerMarketDeal buy = Order(b, Ana, "helmet", 1, 100);
        Assert.AreEqual((1, 60L, 40L), (buy.count, buy.sum, buy.money), "who pays more than is asked gets the rest back");
        Assert.AreEqual(0, b.Offers.Count + b.Orders.Count);
    }

    [Test]
    public void AnOrderIsFilledLittleByLittle_AndWhatIsLeftWaits()
    {
        PlayerMarketBook b = Book();
        long order = Order(b, Ana, "ore", 10, 5).id;
        PlayerMarketDeal d = Offer(b, Bram, "ore", 4, 5);
        Assert.AreEqual((4, 0L), (d.count, d.id));
        Assert.AreEqual((6, 10), (b.Order(order).count, b.Order(order).first));
        d = Offer(b, Cleo, "ore", 9, 4);
        Assert.AreEqual((6, 30L), (d.count, d.sum));
        Assert.IsNull(b.Order(order));
        Assert.AreEqual((3, 4), (b.Offer(d.id).lot.count, b.Offer(d.id).price), "the rest stands there at the price that was asked");
        Assert.AreEqual(10, b.Box(Ana, "").lots.Sum(l => l.count));
    }

    [Test]
    public void NobodyTradesWithThemselves()
    {
        PlayerMarketBook b = Book();
        Offer(b, Ana, "ore", 5, 10);
        Assert.AreEqual(0, b.Quote("ore", "", 5, Ana).count);
        PlayerMarketDeal d = Order(b, Ana, "ore", 5, 12);
        Assert.AreEqual(0, d.count);
        Assert.AreEqual((1, 1), (b.Offers.Count, b.Orders.Count));
        Assert.AreEqual(0, b.BuyFrom(Ana, "", b.Offers[0].id, 1, 10, 10).count);
        Assert.AreEqual(0, Offer(b, Ana, "ore", 1, 10).count, "nor sells to their own order");
    }

    [Test]
    public void AnOrderCanAskForGoodWork_AndNeverGetsUsedOnes()
    {
        PlayerMarketBook b = Book();
        b.Sell(Ana, Ana, "", Lot("sword", 1, 0.5f), 10, true);
        b.Sell(Ana, Ana, "", Lot("sword", 1, 0.9f, special: true), 11, true);
        b.Sell(Ana, Ana, "", Lot("sword", 1, -1f), 12, true);      // (not tried yet: nobody knows)
        long fine = b.Sell(Ana, Ana, "", Lot("sword", 1, 0.8f), 20, true).id;
        PlayerMarketDeal d = Order(b, Bram, "sword", 1, 50, 0.6f);
        Assert.AreEqual((1, 20L), (d.count, d.sum), "the good one, though it is the dearest");
        Assert.IsNull(b.Offer(fine));

        Order(b, Bram, "sword", 1, 50, 0.6f);
        Assert.AreEqual(0, b.Bids("sword", "", 1, Cleo, 0.5f).count);
        Assert.AreEqual(1, b.Bids("sword", "", 1, Cleo, 0.6f).count);
        Assert.AreEqual(0, b.Sell(Cleo, Cleo, "", Lot("sword", 1, 0.9f, special: true), 10, false).count);
        Assert.AreEqual(1, b.Sell(Cleo, Cleo, "", Lot("sword", 1, 0.7f), 10, false).count);
    }

    [Test]
    public void WhatIsBoughtByNumberIsAllAlike()
    {
        PlayerMarketBook b = Book();
        b.Sell(Ana, Ana, "", Lot("sword", 1, special: true, values: new[] { 40 }), 5, true);
        Offer(b, Ana, "sword", 1, 100);
        PlayerMarketQuote q = b.Quote("sword", "", 2, Bram, 0f, true);
        Assert.AreEqual((1, 100L), (q.count, q.sum), "who wants a new sword does not get the used one");
        Assert.AreEqual(100, b.Buy(Bram, Bram, "", "sword", "sword", "", 0f, 1, 100, 100, false).sum);
    }

    [Test]
    public void EveryMarketIsOneOfItsOwn()
    {
        PlayerMarketBook b = Book();
        b.Sell(Ana, Ana, "north", Lot("ore", 5), 10, true);
        Assert.AreEqual(0, b.Quote("ore", "", 5, Bram).count);
        Assert.AreEqual(5, b.Quote("ore", "north", 5, Bram).count);
        b.Buy(Bram, Bram, "north", "ore", "ore", "ore", 0f, 5, 10, 50, false);
        Assert.IsNull(b.Box(Ana, ""));
        Assert.AreEqual(50, b.Box(Ana, "north").money, "and what comes of it waits there");
    }

    [Test]
    public void ItCopiesLikeABag_TheLastOnesFirst()
    {
        PlayerMarketBook b = Book();
        b.Sell(Ana, Ana, "", Lot("potion", 5, values: new[] { 70, 80, 90 }), 10, true);   // (two that keep nothing, and three)
        PlayerMarketDeal d = b.BuyFrom(Bram, "", b.Offers[0].id, 2, 10, 20);
        CollectionAssert.AreEqual(new[] { 80, 90 }, d.lots[0].values);
        CollectionAssert.AreEqual(new[] { 70 }, b.Offers[0].lot.values);
        Assert.AreEqual(3, b.Offers[0].lot.count);
        b.BuyFrom(Bram, "", b.Offers[0].id, 3, 10, 30);
        Assert.AreEqual(5, b.Box(Bram, "").lots.Sum(l => l.count));
        Assert.AreEqual(240, b.Box(Bram, "").lots.Sum(l => l.values.Sum()), "every copy as it was");
    }

    // ------------------------------------------------------------------ fee and tax

    [Test]
    public void TheFeeIsAtLeastOneCoin_AndOrdersAreFreeUnlessTheyShallNotBe()
    {
        var r = new PlayerMarketRules { fee = 0.01 };
        Assert.AreEqual((1L, 1L, 2L, 100L, 0L), (r.Fee(1), r.Fee(100), r.Fee(101), r.Fee(10000), r.Fee(0)));
        Assert.AreEqual(0, r.OrderFee(10000));
        r.feeOnOrders = true;
        Assert.AreEqual(100, r.OrderFee(10000));
        r.fee = 0;
        Assert.AreEqual(0, r.Fee(10000));
    }

    [Test]
    public void AHundredSmallSalesAreTaxedLikeOneBig()
    {
        PlayerMarketBook b = Book(tax: 0.05);
        Offer(b, Ana, "arrow", 100, 1);
        for (int i = 0; i < 100; i++)
            BuyNow(b, Bram, "arrow", 1);
        Assert.AreEqual(95, b.Box(Ana, "").money);
        Assert.AreEqual(5, b.Save.taken);

        // the same when they are sold to somebody who ordered them
        b = Book(tax: 0.05);
        Order(b, Bram, "arrow", 100, 19);
        for (int i = 0; i < 100; i++)
            b.Sell(Ana, Ana, "", Lot("arrow", 1), 19, false);
        Assert.AreEqual(95, b.Save.taken);
        Assert.AreEqual(1805, b.Box(Ana, "").money);
    }

    [Test]
    public void AFeeThatIsNotOwedInTheEndComesBack()
    {
        PlayerMarketBook b = Book(fee: 0.1, most: 1);
        PlayerMarketDeal d = b.Sell(Ana, Ana, "", Lot("ore", 10), 10, true, 10);
        Assert.AreEqual((10L, 0L), (d.fee, d.money));
        d = b.Sell(Ana, Ana, "", Lot("gem", 10), 10, true, 10);
        Assert.AreEqual((0L, 10L, 0L), (d.id, d.money, d.fee), "no place was left");
        Order(b, Bram, "sword", 1, 100);
        d = b.Sell(Cleo, Cleo, "", Lot("sword", 2), 50, true, 10);
        Assert.AreEqual((1, 5L, 105L), (d.count, d.fee, d.money), "one was sold at once: the fee is for the other");
        b.Rules.feeOnOrders = true;
        d = b.Buy("dora", "", "", "sword", "sword", "", 0f, 2, 60, 120, true, 12);
        Assert.AreEqual((1, 6L, 10L + 6L), (d.count, d.fee, d.money), "and so it is for an order");
        Assert.AreEqual(10 + 5 + 6, b.Save.taken);
    }

    // ------------------------------------------------------------------ what comes back

    [Test]
    public void WhatStandsTooLongComesBack()
    {
        PlayerMarketBook b = Book(lasts: 100);
        Offer(b, Ana, "ore", 5, 10);
        Order(b, Bram, "gem", 2, 30);
        b.Advance(99);
        Assert.AreEqual((1, 1), (b.Offers.Count, b.Orders.Count));
        Assert.AreEqual(1d, b.Left(b.Offers[0].at), 1e-6);
        b.Advance(1);
        Assert.AreEqual((0, 0), (b.Offers.Count, b.Orders.Count));
        Assert.AreEqual(5, b.Box(Ana, "").lots[0].count);
        Assert.AreEqual(60, b.Box(Bram, "").money);
        Assert.AreEqual(PlayerMarketEvent.OfferEnded, b.Box(Ana, "").news[0].what);
        Assert.AreEqual(PlayerMarketEvent.OrderEnded, b.Box(Bram, "").news[0].what);
    }

    [Test]
    public void OnlyTheOwnerTakesBack()
    {
        PlayerMarketBook b = Book();
        long offer = Offer(b, Ana, "ore", 5, 10).id, order = Order(b, Ana, "gem", 2, 30).id;
        Assert.IsNull(b.Cancel(Bram, offer));
        Assert.IsNull(b.Cancel(Bram, order));
        Assert.AreEqual(5, b.Cancel(Ana, offer).lots[0].count);
        Assert.AreEqual(60, b.Cancel(Ana, order).money);
        Assert.IsNull(b.Cancel(Ana, offer), "once");
        Assert.AreEqual(60, b.TakeOut(Ana, "", 1000L));
        Assert.AreEqual(3, b.TakeOut(Ana, "", b.Box(Ana, "").lots[0], 3).count);
        Assert.AreEqual(2, b.TakeOut(Ana, "", b.Box(Ana, "").lots[0], 9).count);
        Assert.IsNull(b.Box(Ana, ""), "an empty box is thrown away");
    }

    [Test]
    public void AnotherPriceIsLikeANewOffer()
    {
        PlayerMarketBook b = Book();
        long mine = Offer(b, Ana, "ore", 5, 10).id;
        Offer(b, Bram, "ore", 5, 8);
        Assert.IsNull(b.Reprice(Bram, mine, 1), "somebody else's");
        PlayerMarketDeal d = b.Reprice(Ana, mine, 8);
        Assert.IsNull(b.Offer(mine));
        Assert.AreEqual((8, 5), (b.Offer(d.id).price, b.Offer(d.id).lot.count));
        BuyNow(b, Cleo, "ore", 5);
        Assert.AreEqual(40, b.Box(Bram, "").money, "who asked that first is served first");
        Order(b, Cleo, "ore", 2, 6);
        d = b.Reprice(Ana, d.id, 5);
        Assert.AreEqual((2, 12L), (d.count, d.sum), "and whoever pays it gets it at once");
        Assert.AreEqual((3, 5), (b.Offer(d.id).lot.count, b.Offer(d.id).first));
    }

    [Test]
    public void AnotherPriceKeepsItsPlace_AndAnOrderHasItsOwn()
    {
        PlayerMarketBook b = Book(most: 3);
        long id = Offer(b, Ana, "ore", 5, 10).id;
        Offer(b, Ana, "gem", 5, 10);
        Order(b, Ana, "pelt", 9, 10);
        for (int i = 0; i < 4; i++)
            b.Sell(Bram, Bram, "", Lot("pelt", 1, 0.1f * i), 10, true);
        Assert.AreEqual(3 + 4, b.CountOf(Ana), "what she ordered is delivered though she has no place left");
        PlayerMarketDeal d = b.Reprice(Ana, id, 9);
        Assert.AreEqual(5, b.Offer(d.id).lot.count, "and another price takes nothing down");

        b = Book(most: 3);
        Offer(b, Ana, "ore", 1, 10);
        Offer(b, Ana, "gem", 1, 10);
        Offer(b, Bram, "sword", 1, 10);
        d = Order(b, Ana, "sword", 5, 10);
        Assert.AreEqual((1, 4), (d.count, b.Order(d.id).count), "what is bought at once does not take the order's place");
    }

    [Test]
    public void OrdersNeverKeepGoodsOut()
    {
        PlayerMarketBook b = Book(most: 100);
        for (int i = 0; i < PlayerMarketRules.MostOrders + 10; i++)
            Order(b, "p" + i % 30, "ore", 1, 1);
        Assert.AreEqual(PlayerMarketRules.MostOrders, b.Orders.Count);
        Assert.IsFalse(b.HasRoom(Ana, true));
        Assert.IsTrue(b.HasRoom(Ana));
    }

    [Test]
    public void ABiggerOrderTakesThePlaceOfTheSmallest()
    {
        PlayerMarketBook b = Book(most: 100);
        for (int i = 0; i < PlayerMarketRules.MostOrders; i++)
            Order(b, "p" + i % 30, "ore", 1, i == 77 ? 2 : 3);
        PlayerMarketDeal small = Order(b, Ana, "ore", 1, 2);
        Assert.AreEqual((0L, 2L), (small.id, small.money), "no more than the least of them: there is no place, and the money is back");
        PlayerMarketDeal big = Order(b, Ana, "sword", 2, 50);
        Assert.AreNotEqual(0L, big.id);
        Assert.AreEqual(PlayerMarketRules.MostOrders, b.Orders.Count);
        Assert.IsFalse(b.Orders.Any(o => o.price == 2), "the one with the least money in it is gone");
        PlayerMarketBox box = b.Box("p" + 77 % 30, "");
        Assert.AreEqual((2L, PlayerMarketEvent.MadeRoom), (box.money, box.news.Last().what), "whose it was has the money, and is told why");
    }

    [Test]
    public void WhatThereIsSomethingToSayAboutIsNotAllAlike()
    {
        PlayerMarketBook b = Book();
        PlayerMarketLot copper = Lot("sword", 1), mithril = Lot("sword", 1);
        (copper.name, copper.words) = ("Copper Sword", "not tried yet, by Ana");
        (mithril.name, mithril.about) = ("Mithril Sword", "It is light.");
        Assert.IsFalse(copper.IsPlain || mithril.IsPlain);
        Assert.IsTrue(Lot("ore", 5).IsPlain);
        b.Sell(Ana, Ana, "", copper, 30, true);
        b.Sell(Ana, Ana, "", mithril, 4000, true);
        Assert.AreEqual(0, b.Quote("sword", "", 1, Bram, 0f, true).count, "neither is bought by number: one would not know which one gets");
    }

    [Test]
    public void TheBoxIsNoStorehouse()
    {
        PlayerMarketBook b = Book(most: 2);
        b.Sell(Ana, Ana, "", Lot("ore", 1), 5, false);
        b.Sell(Ana, Ana, "", Lot("gem", 1), 5, false);
        Assert.IsFalse(b.HasRoom(Ana), "goods that wait use a place");
        PlayerMarketDeal d = Offer(b, Ana, "sword", 1, 5);
        Assert.AreEqual((0L, 1), (d.id, d.lots.Count), "but nothing is lost for it");
        b.TakeOut(Ana, "", b.Box(Ana, "").lots[0], 1);
        b.TakeOut(Ana, "", b.Box(Ana, "").lots[0], 1);
        Assert.IsTrue(b.HasRoom(Ana));
    }

    [Test]
    public void WhatTheGameDoesNotKnowAnyMoreIsNotSold_AndNotLost()
    {
        PlayerMarketBook b = Book();
        long id = Offer(b, Ana, "gone", 3, 5).id;
        b.Known = l => l.item != "gone";
        Assert.AreEqual(0, b.Quote("gone", "", 3, Bram).count);
        Assert.AreEqual(0, Order(b, Bram, "gone", 1, 9).count);
        Assert.AreEqual(0, b.BuyFrom(Bram, "", id, 1, 5, 5).count);
        Assert.AreEqual(1, b.CountOf(Ana));
        Assert.AreEqual(3, b.Cancel(Ana, id).lots[0].count);
        Assert.AreEqual(0, b.CountOf(Ana), "and takes no place that nobody could free");
    }

    // ------------------------------------------------------------------ what spoils, and what the game's maker changes

    [Test]
    public void WhatHasGoneBadIsNotForSaleAnyMore()
    {
        PlayerMarketBook b = Book();
        PlayerMarketLot meat = Lot("meat", 3, 0.8f, values: new[] { 60, 60, 60 });
        meat.since = b.Now;
        b.Sell(Ana, Ana, "", meat, 4, true);
        bool Age(PlayerMarketLot l)
        {
            int older = (int)(b.Now - l.since);
            for (int i = 0; i < l.values.Count; i++)
                l.values[i] -= older;
            l.since = b.Now;
            return l.values[0] <= 0;
        }
        b.Advance(50);
        b.Freshen(Age);
        Assert.AreEqual(10, b.Offers[0].lot.values[0]);
        b.Advance(50);
        b.Freshen(Age);
        Assert.AreEqual(0, b.Offers.Count);
        Assert.AreEqual((1, PlayerMarketEvent.WentBad), (b.Box(Ana, "").lots.Count, b.Box(Ana, "").news[0].what));
    }

    [Test]
    public void WhoOrderedMeatGetsItAsItWasBrought()
    {
        PlayerMarketBook b = Book();
        Order(b, Bram, "meat", 1, 4, 0.5f);
        PlayerMarketLot meat = Lot("meat", 2, 0.8f, values: new[] { 60, 60 });
        meat.since = b.Now;
        b.Sell(Ana, Ana, "", meat, 4, true);
        b.BuyFrom(Cleo, "", b.Offers[0].id, 1, 4, 4);
        b.Advance(1000);
        b.Freshen(l => throw new AssertionException("nobody's goods are left that could spoil"));
        Assert.AreEqual(60, b.Box(Bram, "").lots[0].values[0]);
        Assert.AreEqual(60, b.Box(Cleo, "").lots[0].values[0]);
    }

    [Test]
    public void WhatIsNotTradedAnyMoreGoesBack_AndNewNamesAreShown()
    {
        PlayerMarketBook b = Book();
        Offer(b, Ana, "ore", 5, 10);
        Offer(b, Ana, "crown", 1, 10);
        Order(b, Bram, "crown", 1, 5);
        b.Sweep(l => l.item == "ore" ? "Iron Ore" : null, l => l.item != "crown", k => k != "crown");
        Assert.AreEqual((1, 0), (b.Offers.Count, b.Orders.Count));
        Assert.AreEqual("Iron Ore", b.Offers[0].lot.name);
        Assert.AreEqual(1, b.Box(Ana, "").lots[0].count);
        Assert.AreEqual((5L, PlayerMarketEvent.NotTraded), (b.Box(Bram, "").money, b.Box(Bram, "").news[0].what));
    }

    [Test]
    public void PretendedPlayersCanBeSentAway_AndNobodyElse()
    {
        PlayerMarketBook b = Book();
        Offer(b, "stranger:1", "ore", 5, 10);
        Order(b, "stranger:2", "gem", 5, 10);
        Offer(b, Ana, "pelt", 1, 10);
        BuyNow(b, "stranger:1", "pelt", 1);
        b.Remove(o => o.StartsWith("stranger:"));
        Assert.AreEqual((0, 0, 1), (b.Offers.Count, b.Orders.Count, b.Boxes.Count));
        Assert.AreEqual(10, b.Box(Ana, "").money);
    }

    [Test]
    public void FiftyCustomersAreOneLineOfNews()
    {
        PlayerMarketBook b = Book();
        Offer(b, Ana, "ore", 50, 2);
        for (int i = 0; i < 50; i++)
            BuyNow(b, Bram, "ore", 1);
        PlayerMarketNews line = b.Box(Ana, "").news.Single();
        Assert.AreEqual((PlayerMarketEvent.Sold, 50, 100L, 0L), (line.what, line.count, line.sum, line.tax));
        b.Advance(PlayerMarketRules.NewsLast + 1);
        b.Freshen(l => false);
        Assert.AreEqual(0, b.Box(Ana, "").news.Count, "after some days nobody asks any more");
        for (int i = 0; i < 100; i++)
        {
            Offer(b, Ana, "thing " + i, 1, 1);
            BuyNow(b, Bram, "thing " + i, 1);
        }
        Assert.AreEqual(PlayerMarketRules.MostNews, b.Box(Ana, "").news.Count, "for a player who never comes back it does not grow for ever");
    }

    // ------------------------------------------------------------------ what a thing usually fetches

    private static void Sale(PlayerMarketBook b, string seller, string buyer, int price, float worth, int count = 1)
    {
        b.Advance(1);
        b.Sell(seller, seller, "", Lot("sword", count, worth: worth), price, true);
        b.Buy(buyer, buyer, "", "sword", "sword", "", 0f, count, price, (long)count * price, false);
    }

    [Test]
    public void TheUsualPriceIsTheMiddleOne_ReckonedByWorth()
    {
        PlayerMarketBook b = Book();
        Assert.AreEqual(0, b.Usual("sword", "").sales);
        Sale(b, Ana, Bram, 100, 100);
        Sale(b, Ana, Cleo, 220, 200);
        Sale(b, Cleo, Bram, 1, 100);   // (a gift)
        PlayerMarketUsual u = b.Usual("sword", "", 300);
        Assert.AreEqual((300, 3, 3, true), (u.price, u.last, u.sales, u.IsSure));
        Assert.AreEqual(0, b.Usual("sword", "north", 300).sales, "every market has its own");
    }

    [Test]
    public void TwoFriendsDoNotMakeThePrice()
    {
        PlayerMarketBook b = Book();
        Sale(b, Ana, Cleo, 100, 100);
        Sale(b, "dora", Cleo, 110, 100);
        for (int i = 0; i < 20; i++)
        {
            Sale(b, Ana, Bram, 5000, 100);
            Sale(b, Bram, Ana, 5000, 100);
        }
        PlayerMarketUsual u = b.Usual("sword", "", 100);
        Assert.AreEqual((110, 3), (u.price, u.sales));

        // nor with one big sale
        b = Book();
        for (int i = 0; i < 8; i++)
            Sale(b, "seller " + i, "buyer " + i, 12, 12);
        Sale(b, Ana, Bram, 5, 12, 10);
        Assert.AreEqual(12, b.Usual("sword", "", 12).price);
    }

    // ------------------------------------------------------------------ saved and read again

    [Test]
    public void ADamagedBookIsReadAsFarAsItGoes()
    {
        var s = new PlayerMarketSave { hours = double.NaN, next = -5, taken = -1, prices = null };
        s.offers.Add(null);
        s.offers.Add(new PlayerMarketOffer { id = 7, owner = Ana, price = 9, at = 1e30, brought = long.MaxValue, lot = Lot("ore", 3, values: new[] { 1, 2, 3, 4 }) });
        s.offers.Add(new PlayerMarketOffer { id = 8, owner = Cleo, price = 0, lot = Lot("a sword whose price is gone", 1) });
        s.offers.Add(new PlayerMarketOffer { id = 7, owner = Ana, price = 5, lot = Lot("gem", 1) });
        s.offers.Add(new PlayerMarketOffer { id = 9, owner = "", price = 5, lot = Lot("nobody's", 1) });
        s.offers.Add(new PlayerMarketOffer { id = 10, owner = Ana, price = 5, lot = null });
        s.orders.Add(new PlayerMarketOrder { id = 7, owner = Bram, kind = "ore", count = 2, price = 3, least = float.NaN });
        s.orders.Add(new PlayerMarketOrder { id = 8, owner = Bram, kind = "ore", count = 0, price = 3 });
        s.orders.Add(new PlayerMarketOrder { id = 9, owner = Bram, kind = "ore", count = 9999, price = 0 });
        s.boxes.Add(new PlayerMarketBox { owner = Ana, money = 5 });
        s.boxes.Add(new PlayerMarketBox { owner = Ana, money = 6, lots = null, news = null });
        s.boxes.Add(new PlayerMarketBox { owner = Bram, money = long.MaxValue });
        s.boxes.Add(new PlayerMarketBox { owner = Bram, money = long.MaxValue });
        var b = new PlayerMarketBook(new PlayerMarketRules(), s);
        Assert.AreEqual((2, 1, 3), (b.Offers.Count, b.Orders.Count, b.Boxes.Count));
        Assert.AreEqual("a sword whose price is gone", b.Box(Cleo, "").lots[0].name, "it is not for sale for one coin, but its owner's");
        Assert.AreEqual(PlayerMarketRules.MostMoney, b.Box(Bram, "").money);
        Assert.AreEqual(3, b.Offers.Select(o => o.id).Concat(b.Orders.Select(o => o.id)).Distinct().Count(), "every one has a number of its own");
        Assert.AreEqual((9, 3, 3), (b.Offers[0].price, b.Offers[0].lot.count, b.Offers[0].lot.values.Count));
        Assert.AreEqual((0d, 0d, 0f), (b.Now, b.Offers[0].at, b.Orders[0].least));
        Assert.AreEqual(11, b.Box(Ana, "").money);
    }

    [Test]
    public void SavedAsTextItIsTheSame()
    {
        PlayerMarketBook b = Book(tax: 0.05, lasts: 100);
        b.Sell(Ana, "Ana", "north", Lot("potion", 3, 0.7f, worth: 12.5f, values: new[] { 5, 6 }), 40, true);
        Order(b, Bram, "sword", 2, 90, 0.6f);
        Offer(b, Ana, "ore", 5, 2);
        BuyNow(b, Bram, "ore", 3);
        b.Advance(12.25);
        string text = JsonUtility.ToJson(b.Save);
        var again = new PlayerMarketBook(b.Rules, JsonUtility.FromJson<PlayerMarketSave>(text));
        Assert.AreEqual(text, JsonUtility.ToJson(again.Save));
        Assert.AreEqual(12.25, again.Now, 1e-9);
    }

    // ------------------------------------------------------------------ whatever players do

    /// <summary>All the money and all the pieces (with what each keeps) are somewhere, whatever happens in whatever order; and nothing stands there that two could trade at once.</summary>
    [Test]
    public void NothingIsEverLostOrDoubled()
    {
        for (int seed = 1; seed <= 24; seed++)
            Play(seed);
    }

    private static void Play(int seed)
    {
        var dice = new System.Random(seed);
        var rules = new PlayerMarketRules { fee = dice.Next(4) * 0.013, tax = dice.Next(4) * 0.031, lasts = dice.Next(3) * 20, mostOfOne = dice.Next(2, 9), feeOnOrders = dice.Next(2) == 0 };
        var b = new PlayerMarketBook(rules);
        string[] who = { Ana, Bram, Cleo, "dora" }, kinds = { "ore", "sword", "potion" }, places = { "", "north" };
        long Pieces(PlayerMarketLot l) => l.values.Sum(v => (long)v) + 1000003L * l.count;
        long money = 0, goods = 0;
        for (int step = 0; step < 300; step++)
        {
            string p = who[dice.Next(4)], kind = kinds[dice.Next(3)], at = places[dice.Next(2)];
            int n = dice.Next(1, 12), price = dice.Next(1, 30);
            long Fee(long fee)
            {
                money += fee;
                return fee;
            }
            switch (dice.Next(9))
            {
                case 0:
                case 1:
                    PlayerMarketLot lot = Lot(kind, kind == "sword" ? 1 : n, kind == "ore" ? -1f : dice.Next(0, 11) / 10f, dice.Next(6) == 0, dice.Next(40));
                    for (int i = dice.Next(lot.count + 1); i > 0; i--)
                        lot.values.Add(dice.Next(1, 100));
                    goods += Pieces(lot);
                    bool stay = dice.Next(4) != 0;
                    b.Sell(p, p, at, lot, price, stay, stay ? Fee(rules.Fee((long)lot.count * price)) : 0);
                    break;
                case 2:
                case 3:
                    money += (long)n * price;
                    b.Buy(p, p, at, kind, kind, kind, dice.Next(3) == 0 ? dice.Next(1, 10) / 10f : 0f, n, price, (long)n * price, dice.Next(3) != 0, Fee(rules.OrderFee((long)n * price)));
                    break;
                case 4:
                    PlayerMarketOffer from = b.OffersOf(kind, at, p).FirstOrDefault();
                    if (from == null)
                        break;
                    long pay = (long)n * from.price;
                    money += pay;
                    b.BuyFrom(p, at, from.id, n, from.price, pay);
                    break;
                case 5:
                    long mine = b.Offers.Where(o => o.owner == p).Select(o => o.id).Concat(b.Orders.Where(o => o.owner == p).Select(o => o.id)).FirstOrDefault();
                    b.Cancel(p, mine);
                    break;
                case 6:
                    PlayerMarketOffer dear = b.Offers.FirstOrDefault(o => o.owner == p);
                    if (dear == null)
                        break;
                    int had = dear.lot.count;
                    PlayerMarketDeal d = b.Reprice(p, dear.id, price, Fee(rules.Fee((long)had * price)));
                    Assert.AreEqual(had, d.count + (b.Offer(d.id)?.lot.count ?? 0), $"{seed}/{step}: what is not sold at the new price stands there");
                    break;
                case 7:
                    PlayerMarketBox box = b.Box(p, at);
                    if (box == null)
                        break;
                    money -= b.TakeOut(p, at, (long)dice.Next(1, 500));
                    foreach (PlayerMarketLot l in box.lots.ToArray())
                    {
                        PlayerMarketLot part = b.TakeOut(p, at, l, dice.Next(1, l.count + 1));
                        if (dice.Next(4) == 0)
                            b.PutBack(p, at, part, 0);
                        else
                            goods -= Pieces(part);
                    }
                    break;
                default:
                    b.Advance(dice.NextDouble() * 8);
                    break;
            }
            if (dice.Next(40) == 0)
                b = new PlayerMarketBook(rules, JsonUtility.FromJson<PlayerMarketSave>(JsonUtility.ToJson(b.Save)));
            Assert.AreEqual(money, b.Orders.Sum(o => (long)o.count * o.price) + b.Boxes.Sum(x => x.money) + b.Save.taken, $"the money, {seed}/{step}");
            Assert.AreEqual(goods, b.Offers.Sum(o => Pieces(o.lot)) + b.Boxes.Sum(x => x.lots.Sum(l => Pieces(l))), $"the goods, {seed}/{step}");
            foreach (PlayerMarketOffer o in b.Offers.Where(o => !o.lot.special))
                foreach (PlayerMarketOrder q in b.OrdersOf(o.lot.kind, o.place, o.owner, o.lot.quality))
                    Assert.Less(q.price, o.price, $"{seed}/{step}: these two would trade");
        }
    }
}
#endif
