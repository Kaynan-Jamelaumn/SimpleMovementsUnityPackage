#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Edit Mode tests of what the dealer says to a stack in a bag: what he takes and pays, and every reason he has not to; and that a question
/// nobody could mean honestly does no harm.
/// </summary>
public class BlackMarketDealerTests : BlackMarketBench
{
    private BlackMarketBook book;

    [SetUp]
    public void LootAsksForSwords()
    {
        manager.chestTable = chest = Table(Iron("Steel Sword", 120), Iron("Iron Helmet Like Sword", 50));
        book = Open();
    }

    private InventoryItem Stack(ItemSO item)
    {
        InventoryItem i = Keep(new GameObject(item.Name)).AddComponent<InventoryItem>();
        i.itemScriptableObject = item;
        i.stackCurrent = 1;
        i.durability = item.MaxDurability;
        return i;
    }

    private BlackMarketOffer Show(InventoryItem stack)
    {
        Assert.IsNotNull(BlackMarket.Book);
        return BlackMarketService.Look(book, settings, stack, out _);
    }

    private void Refuses(string because, InventoryItem stack)
    {
        BlackMarketOffer o = Show(stack);
        Assert.AreEqual(0, o.price, stack.itemScriptableObject.Name);
        StringAssert.Contains(because, o.reason);
    }

    [Test]
    public void HePaysTheWorkByDemand_AndTheSteelLikeAMerchant()
    {
        ItemSO sword = Made("arming_sword", 0.6f, "Ana", 10);
        BlackMarketOffer o = Show(Stack(sword));
        double work = rules.Design("arming_sword").price * (0.3 + 1.4 * 0.6);
        Assert.AreEqual(work * 0.6 + 10 * 0.4, o.price, 1);
        Assert.Greater(o.price, sword.Price * 0.5, "a good deal better than a merchant's 0.4");
        Assert.AreEqual("", o.reason);
    }

    [Test]
    public void EveryReasonNotToTakeSomething()
    {
        Refuses("No player made that", Stack(Iron()));
        Refuses("Nobody looks", Stack(Made("kettle_hat")));
        Refuses("nothing below Poor", Stack(Made("arming_sword", 0.1f)));
        settings.leastQuality = 0.6f;
        Refuses("nothing below Good", Stack(Made("arming_sword", 0.5f)));
        settings.leastQuality = 0;
        Assert.Greater(Show(Stack(Made("arming_sword", 0.1f))).price, 0);

        InventoryItem worn = Stack(Made());
        worn.durability = worn.itemScriptableObject.MaxDurability * 0.4f;
        Refuses("Too worn", worn);
        worn.durability = worn.itemScriptableObject.MaxDurability * 0.6f;
        Assert.Less(Show(worn).price, Show(Stack(Made())).price);

        InventoryItem loaded = Stack(Made());
        loaded.loadedRounds = 1;
        Refuses("Unload", loaded);

        ItemSO again = Made();
        BlackMarketGoods.MadeBy(again).sold = true;
        Refuses("before", Stack(again));

        ItemSO twin = Made();
        Sold(twin);
        Refuses("already", Stack(twin));

        ItemSO blocked = Made();
        manager.blockedItems.Add(blocked);
        Refuses("cannot be sold", Stack(blocked));

        settings.buys = GearGroups.Armour;
        Refuses("do not deal", Stack(Made()));
        settings.buys = GearGroups.All;
        rules.SetTemplate("arming_sword", null);
        Refuses("", Stack(Made()));
    }

    [Test]
    public void AQuestionThatIsNone_DoesNoHarm()
    {
        CombatEntity ben = Player();
        foreach (string q in new[] { null, "", "{", "[1,2,3]", "{\"sell\":\"x\",\"area\":99,\"index\":-7,\"price\":-1}", new string('x', 5000) })
        {
            string a = BlackMarketService.Answer(ben, q);
            Assert.IsNotNull(a);
            var answer = JsonUtility.FromJson<BlackMarketAnswer>(a);
            Assert.IsFalse(answer.sold);
            Assert.AreEqual("", answer.closed);
            Assert.Greater(answer.wanted.Count, 0, "what stands in the tables is looked for from the first day");
        }
        Assert.IsNull(NPCServices.Answer(null, ben, ""));
        settings.enabled = false;
        BlackMarket.Apply();
        StringAssert.Contains("no Black Market", JsonUtility.FromJson<BlackMarketAnswer>(BlackMarketService.Answer(ben, "")).closed);
    }

    [Test]
    public void HeTellsWhatIsLookedFor_BestPaidFirst_WithoutTheCodesWords()
    {
        for (int i = 0; i < 6; i++)
            book.Ask(Sword, 3);
        var a = JsonUtility.FromJson<BlackMarketAnswer>(BlackMarketService.Answer(Player(), ""));
        Assert.AreEqual(2, a.wanted.Count);
        Assert.AreEqual(3, a.wanted[0].grade);
        Assert.AreEqual(3, a.wanted[0].wanted);
        Assert.Greater(a.wanted[0].level, 105);
        Assert.AreEqual("Swords", BlackMarketGoods.NameOf(a.wanted[0].kind));
        // (No more than the best sword of its class can fetch: he pays the steel in it like a merchant.)
        Assert.LessOrEqual(a.wanted[0].upTo, 270);
        Assert.Greater(a.wanted[0].upTo, a.wanted[1].upTo);
        Assert.AreEqual("Good work", BlackMarketGoods.InWords("Good"));
        Assert.AreEqual("Masterwork", BlackMarketGoods.InWords("Masterwork"));
        Assert.AreEqual("90 to 270", BlackMarket.Range(3));
        Assert.AreEqual("less than 10", BlackMarket.Range(0));
    }

    [Test]
    public void WithoutADoorToTheServer_AQuestionIsAnsweredWithNothing()
    {
        string got = "not asked";
        NPCServices.Ask(null, Player(), "", text => got = text);
        Assert.IsNull(got);
    }
}
#endif
