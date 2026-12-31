#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Edit Mode tests of the Black Market's rules, without a scene or an item: price classes, how prices follow what loot asks for and
/// players sell, what a piece fetches and what the dealer refuses, what loot finds, the purse, and that a saved book - also a
/// damaged one - can be read again.
/// </summary>
public class BlackMarketBookTests
{
    private const string Sword = "weapon:Sword", Helmet = "wear:Helmet";
    private int number;

    private static BlackMarketBook Book(params (string kind, int grade)[] asked)
    {
        var b = new BlackMarketBook(new BlackMarketRules());
        b.Seek(asked.Select(a => new KeyValuePair<string, int>(a.kind, a.grade)));
        return b;
    }

    private static BlackMarketPiece Piece(string kind, double work, double material = 0, float condition = 1f) =>
        new BlackMarketPiece { kind = kind, worth = work + material, work = work, condition = condition };

    private BlackMarketUnit Unit(string seller = "ana")
    {
        number++;
        return new BlackMarketUnit { item = "crafted:" + number, mark = "m" + number, name = "Piece " + number, maker = "Ana", seller = seller };
    }

    private BlackMarketUnit Sell(BlackMarketBook b, in BlackMarketPiece p)
    {
        BlackMarketOffer o = b.Offer(p);
        Assert.IsTrue(o.Taken, o.reason);
        BlackMarketUnit u = Unit();
        b.Buy(o, u);
        return u;
    }

    private static bool Any(BlackMarketUnit u) => true;

    [Test]
    public void EachPriceClassIsThreeTimesAsDear()
    {
        foreach ((double worth, int grade) in new[] { (0d, 0), (9.9, 0), (10d, 1), (29.9, 1), (30d, 2), (89.9, 2), (90d, 3), (270d, 4), (810d, 5), (2430d, 6), (1e30, BlackMarketRules.HighestGrade) })
            Assert.AreEqual(grade, BlackMarketRules.GradeOf(worth), $"worth {worth}");
        for (int g = 0; g < 12; g++)
        {
            Assert.AreEqual(BlackMarketRules.To(g), BlackMarketRules.From(g + 1), 1e-6);
            Assert.AreEqual(g, BlackMarketRules.GradeOf(BlackMarketRules.From(g)));
        }
    }

    [Test]
    public void APriceIsUsualUntilSomethingHappens_RisesWhenLootAsks_AndFallsWhenPlayersSell()
    {
        BlackMarketBook b = Book((Sword, 2));
        Assert.AreEqual(1d, b.Level(Sword, 2), 1e-9);
        double before = 1d;
        for (int i = 0; i < 40; i++)
        {
            b.Ask(Sword, 2);
            double now = b.Level(Sword, 2);
            Assert.GreaterOrEqual(now, before);
            before = now;
        }
        Assert.AreEqual(BlackMarketRules.Highest, before, 1e-9, "at the top");
        Assert.AreEqual(20, b.Wanted(Sword, 2), "half of what was asked for is to come from players");
        int sold = 0;
        while (b.Offer(Piece(Sword, 50)).Taken && sold < 100)
        {
            Sell(b, Piece(Sword, 50));
            sold++;
            double now = b.Level(Sword, 2);
            Assert.LessOrEqual(now, before);
            before = now;
        }
        Assert.AreEqual(BlackMarketRules.MostOfOne, sold, "then he has enough of them");
        Assert.Less(before, 1d);
        Assert.GreaterOrEqual(before, BlackMarketRules.Lowest);
        Assert.AreEqual(0, b.Wanted(Sword, 2));
    }

    [Test]
    public void WhatNobodyTouches_ComesBackToTheUsualPrice()
    {
        BlackMarketBook b = Book((Sword, 2), (Helmet, 2));
        for (int i = 0; i < 12; i++)
            b.Ask(Sword, 2);
        double high = b.Level(Sword, 2);
        b.Advance(BlackMarketRules.Memory);
        Assert.Less(b.Level(Sword, 2), high);
        b.Advance(BlackMarketRules.Memory * 8);
        Assert.AreEqual(1d, b.Level(Sword, 2), 0.01);
        Assert.AreEqual(1d, b.Level(Helmet, 2), 1e-9, "and one kind never moves another");
    }

    [Test]
    public void TheMaterialIsNeverPaidByDemand()
    {
        // (A pommel of melted gold: 4000 of 4130.)
        BlackMarketBook b = Book((Sword, 6));
        for (int i = 0; i < 100; i++)
            b.Ask(Sword, 6);
        BlackMarketPiece golden = Piece(Sword, 130, 4000);
        int price = b.Offer(golden).price;
        Assert.AreEqual(130 * 0.6 * BlackMarketRules.Highest + 4000 * BlackMarketRules.PaysForMaterial, price, 1.5);
        b.Rules = new BlackMarketRules { pays = 1 };
        Assert.AreEqual(130 + 4000 * BlackMarketRules.PaysForMaterial, b.Offer(golden).price, 1.5, "and the work never fetches more than it is worth: nobody can buy it at a shop and sell it dearer here");
        Assert.Less(price, 4130 * 0.5, "less than half of what it is worth, whatever is wanted");
    }

    [Test]
    public void TheFirstPieceAnswersTheNextRequest_WhateverElseLootAsksFor()
    {
        foreach (int[] grades in new[] { new[] { 2 }, new[] { 3 }, new[] { 2, 3 }, new[] { 1 }, new[] { 0, 1 } })
        {
            BlackMarketBook b = Book(grades.Select(g => (Sword, g)).ToArray());
            BlackMarketUnit u = Sell(b, Piece(Sword, 120, 10));   // worth 130: the third class
            Assert.Contains(u.grade, grades, "it lies where something asks");
            b.Advance(b.Rules.delivery);
            Assert.AreSame(u, b.Find(Sword, u.grade, Any), $"loot asks for {string.Join(", ", grades)}");
        }
    }

    [Test]
    public void ItIsBoughtForWhatPaysBest_AndForACheaperClassNoDearerThanTheClass()
    {
        BlackMarketBook b = Book((Sword, 2), (Sword, 3));
        BlackMarketPiece p = Piece(Sword, 120, 10);
        BlackMarketOffer own = b.Offer(p);
        Assert.AreEqual(3, own.grade);
        Assert.AreEqual(120 * 0.6 + 10 * 0.4, own.price, 0.6);
        // Nobody asks for the dearer ones: the cheaper class pays as if it were worth its limit.
        BlackMarketOffer lower = Book((Sword, 2)).Offer(p);
        Assert.AreEqual(2, lower.grade);
        Assert.AreEqual((120 * 0.6 + 10 * 0.4) * 90 / 130, lower.price, 0.6);
        // So much is wanted of the cheaper ones, and so little of the dearer, that those pay more.
        for (int i = 0; i < 30; i++)
            b.Ask(Sword, 2);
        for (int i = 0; i < 2; i++)
            Sell(b, Piece(Sword, 100, 0));
        BlackMarketOffer now = b.Offer(p);
        Assert.AreEqual(2, now.grade);
        Assert.Greater(now.price, b.Rules.Pay(p, 3, b.Level(Sword, 3)));
    }

    [Test]
    public void HeSaysWhyHeDoesNotTakeSomething()
    {
        BlackMarketBook b = Book((Sword, 4));
        StringAssert.Contains("Nobody looks", b.Offer(Piece(Helmet, 50)).reason);
        StringAssert.Contains("Only dearer", b.Offer(Piece(Sword, 50)).reason);
        for (int i = 0; i < BlackMarketRules.Reserve; i++)
            Sell(b, Piece(Sword, 300));
        StringAssert.Contains("enough", b.Offer(Piece(Sword, 300)).reason, "without anybody asking he takes a few");
        b.Ask(Sword, 4);
        Assert.IsTrue(b.Offer(Piece(Sword, 300)).Taken, "and more when loot asked");
        Assert.AreEqual(0, b.Offer(Piece(Helmet, 50)).price);
    }

    [Test]
    public void AWornPieceFetchesLess()
    {
        BlackMarketBook b = Book((Sword, 3));
        int full = b.Offer(Piece(Sword, 200)).price, half = b.Offer(Piece(Sword, 200, 0, 0.5f)).price;
        Assert.AreEqual(full / 2f, half, 1f);
    }

    [Test]
    public void ItIsFoundAfterItsDelivery_TheOldestFirst()
    {
        BlackMarketBook b = Book((Sword, 3));
        BlackMarketUnit first = Sell(b, Piece(Sword, 200));
        b.Advance(b.Rules.delivery / 2);
        BlackMarketUnit second = Sell(b, Piece(Sword, 100));
        Assert.IsNull(b.Find(Sword, 3, Any), "on its way");
        b.Advance(b.Rules.delivery / 2);
        Assert.AreSame(first, b.Find(Sword, 3, Any));
        Assert.IsNull(b.Find(Sword, 2, Any), "a cheaper chest does not get the dearer one while something asks for it");
        b.TakeOut(first);
        Assert.IsNull(b.Find(Sword, 3, Any));
        b.Advance(b.Rules.delivery);
        Assert.AreSame(second, b.Find(Sword, 3, Any));
        b.Seek(new KeyValuePair<string, int>[0]);
        Assert.AreSame(second, b.Find(Sword, 2, Any), "once nothing asks for the dearer ones, a cheaper request gets it");
    }

    [Test]
    public void WhatCouldNotBeHandedOut_LiesWhereItLay_AndNeverTwice()
    {
        BlackMarketBook b = Book((Sword, 3));
        BlackMarketUnit u = Sell(b, Piece(Sword, 200)), other = Sell(b, Piece(Sword, 200));
        Assert.IsTrue(b.Holds(u.mark));
        b.TakeOut(u);
        Assert.IsFalse(b.Holds(u.mark));
        Assert.AreEqual(1, b.Line(Sword, 3).allFound);
        b.PutBack(u);
        Assert.IsTrue(b.Holds(u.mark));
        Assert.AreEqual(0, b.Line(Sword, 3).allFound);
        Assert.AreSame(u, b.Stock[0], "before what was sold later");
        Assert.AreSame(other, b.Stock[1]);
        b.PutBack(u);
        Assert.AreEqual(2, b.Stock.Count);
        b.Buy(b.Offer(Piece(Sword, 100)), u);
        Assert.AreEqual(2, b.Stock.Count);
    }

    [Test]
    public void ALimitedPurseRunsDry_AndFillsAgain()
    {
        var b = new BlackMarketBook(new BlackMarketRules { limitedPurse = true, purseStart = 150, pursePerHour = 100, purseMost = 300 });
        b.Seek(new[] { new KeyValuePair<string, int>(Sword, 3) });
        Assert.AreEqual(150, b.Purse);
        BlackMarketPiece p = Piece(Sword, 200);
        Sell(b, p);
        Assert.AreEqual(30, b.Purse, 0.01);
        StringAssert.Contains("money", b.Offer(p).reason);
        b.Advance(1);
        Assert.AreEqual(130, b.Purse, 0.01);
        Assert.IsTrue(b.Offer(p).Taken);
        b.Ask(Sword, 3, 100);
        Assert.AreEqual(170, b.Purse, 0.01, "what loot missed pays for the next ones");
        b.Advance(100);
        Assert.AreEqual(300, b.Purse, 0.01, "no more than fits into it");
    }

    [Test]
    public void ASavedBookIsTheSameBook()
    {
        BlackMarketBook b = Book((Sword, 3), (Helmet, 2));
        for (int i = 0; i < 7; i++)
            b.Ask(Helmet, 2);
        BlackMarketUnit found = Sell(b, Piece(Sword, 200)), waits = Sell(b, Piece(Sword, 220));
        waits.uses = 77;
        b.Advance(3.25);
        b.TakeOut(found);
        string json = JsonUtility.ToJson(b.Save);
        var again = new BlackMarketBook(new BlackMarketRules(), JsonUtility.FromJson<BlackMarketSave>(json));
        again.Seek(new[] { new KeyValuePair<string, int>(Sword, 3), new KeyValuePair<string, int>(Helmet, 2) });
        Assert.AreEqual(b.Now, again.Now, 1e-6);
        Assert.AreEqual(b.Level(Helmet, 2), again.Level(Helmet, 2), 1e-6);
        Assert.AreEqual(b.Level(Sword, 3), again.Level(Sword, 3), 1e-6);
        Assert.IsFalse(again.Holds(found.mark));
        Assert.AreEqual(1, again.Stock.Count);
        Assert.AreEqual(waits.item, again.Stock[0].item);
        Assert.AreEqual(77, again.Stock[0].uses);
        Assert.AreEqual(b.Offer(Piece(Helmet, 50)).price, again.Offer(Piece(Helmet, 50)).price);
        Assert.AreEqual(json, JsonUtility.ToJson(new BlackMarketBook(new BlackMarketRules(), JsonUtility.FromJson<BlackMarketSave>(json)).Save), "reading alone changes nothing");
    }

    [Test]
    public void ADamagedBookIsMended()
    {
        var s = new BlackMarketSave { hours = double.NaN, purse = double.NaN, lost = null };
        s.lines = new List<BlackMarketLine>
        {
            null, new BlackMarketLine(), new BlackMarketLine { kind = Sword, grade = 3, asked = double.NaN, sold = -5, at = 1e9, askedAt = double.NaN },
            new BlackMarketLine { kind = Sword, grade = 3, asked = 9 },
        };
        var good = new BlackMarketUnit { item = "crafted:1", mark = "1", kind = Sword, grade = 3, at = 1e9 };
        s.stock = new List<BlackMarketUnit> { null, new BlackMarketUnit(), good, new BlackMarketUnit { item = "crafted:1", mark = "1", kind = Sword, grade = 3 } };
        var b = new BlackMarketBook(new BlackMarketRules(), s);
        Assert.AreEqual(1, b.Lines.Count);
        Assert.AreEqual(1, b.Stock.Count, "one of a kind stays one");
        Assert.IsFalse(double.IsNaN(b.Level(Sword, 3)));
        Assert.AreEqual(new BlackMarketRules().purseStart, b.Purse);
        b.Advance(1);
        Assert.AreSame(good, b.Find(Sword, 3, Any), "what was bought in the future is there now");
        b.Advance(double.NaN);
        b.Advance(-3);
        Assert.AreEqual(1d, b.Now, 1e-9);
    }

    [Test]
    public void WhatIsUnknownHere_StandsInNobodysWay_AndIsLookedAtAgain()
    {
        BlackMarketBook b = Book((Sword, 3));
        BlackMarketUnit dead = Sell(b, Piece(Sword, 200)), good = Sell(b, Piece(Sword, 200));
        b.Advance(1);
        b.SetAside(b.Find(Sword, 3, Any));
        Assert.AreSame(good, b.Find(Sword, 3, Any));
        Assert.AreEqual(1, b.Stock.Count);
        var later = new BlackMarketBook(new BlackMarketRules(), JsonUtility.FromJson<BlackMarketSave>(JsonUtility.ToJson(b.Save)));
        Assert.AreEqual(2, later.Stock.Count, "the next time the world is opened it is tried again");
        Assert.IsTrue(later.Holds(dead.mark));
        Assert.AreEqual(0, later.Save.lost.Count);
    }
}
#endif
