#if UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProceduralDungeon;
using SimpleMovements.TestSupport;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Edit Mode tests of what the Black Market does to loot: nothing while it is off; a player's piece in place of the table's own while it is on
/// (or nothing at all until one was sold, or only every other time); what is protected stays as it is; who asks; and that a piece is
/// never doubled and never lost, whatever goes wrong on its way into the world.
/// </summary>
public class BlackMarketLootTests : BlackMarketBench
{
    private CombatEntity ben;

    [SetUp]
    public void Somebody() => ben = Player();

    /// <summary>Opens a chest with a table: what lies there afterwards (and is taken away again).</summary>
    private List<ItemPickable> OpenChest(ItemDropTable t = null, CombatEntity by = null, GameObject source = null)
    {
        var before = new HashSet<ItemPickable>(UnityVersionCompat.FindObjectsByType<ItemPickable>(FindObjectsInactive.Exclude));
        ItemDropManager.Drop(t != null ? t : chest, 0, Vector3.zero, source, 1f, by != null ? by : ben);
        List<ItemPickable> lies = UnityVersionCompat.FindObjectsByType<ItemPickable>(FindObjectsInactive.Exclude).Where(p => !before.Contains(p)).ToList();
        foreach (ItemPickable p in lies)
            Keep(p.gameObject);
        return lies;
    }

    private static string Names(IEnumerable<ItemPickable> lies) => string.Join(", ", lies.Select(p => p.itemScriptableObject.Name + (p.quantity > 1 ? " x" + p.quantity : "")).OrderBy(n => n));

    [Test]
    public void WhileItIsOff_NothingIsDifferent()
    {
        Blade iron = Iron();
        chest = Table(iron);
        settings.enabled = false;
        BlackMarket.Apply();
        Assert.IsNull(ItemDropManager.Supplier, "nothing stands between a table and the world");
        Assert.AreEqual("Iron Sword", Names(OpenChest()));
        Assert.IsNull(BlackMarket.Book);
        StringAssert.Contains("no Black Market", BlackMarket.Closed);
        settings.enabled = true;
        BlackMarket.Apply();
        Assert.IsNotNull(ItemDropManager.Supplier);
        BlackMarketSettings.Override(null);
    }

    [Test]
    public void ASoldPieceComesOutInPlaceOfTheTablesOwn_Once()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        Open();
        Assert.AreEqual("Iron Sword", Names(OpenChest()), "nobody has sold one: the table's own");
        ItemSO hers = Made();
        BlackMarketUnit u = Sold(hers);
        u.uses = 77;
        List<ItemPickable> found = OpenChest();
        Assert.AreEqual(1, found.Count);
        Assert.AreSame(hers, found[0].itemScriptableObject);
        CollectionAssert.AreEqual(new[] { 77 }, found[0].DurabilityList, "as worn as it was sold");
        Assert.AreEqual(0, BlackMarket.Book.Stock.Count);
        Assert.AreEqual("Iron Sword", Names(OpenChest()), "there was only one");
    }

    [Test]
    public void WithOnlyPlayers_AThingStopsDroppingByItself_OncePlayersHaveSoldThree()
    {
        ItemSO potion = Keep(ScriptableObject.CreateInstance<Thing>()).Is("Potion", 5, body);
        chest = Table(Iron(), potion);
        manager.chestTable = chest;
        settings.loot = LootMakers.OnlyPlayers;
        Open();
        for (int i = 0; i < BlackMarketRules.HandedOver; i++)
        {
            Assert.AreEqual("Iron Sword, Potion", Names(OpenChest()), "chests are handed over, not emptied");
            Sold(Made());
            Assert.AreEqual("Potion, Steel Arming sword", Names(OpenChest()));
        }
        Assert.AreEqual("Potion", Names(OpenChest()), "now only players bring swords; what they do not make still drops");
        Sold(Made());
        Assert.AreEqual("Potion, Steel Arming sword", Names(OpenChest()));
    }

    [Test]
    public void HalfAndHalf_AsksAboutEveryOtherTime()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        settings.loot = LootMakers.HalfAndHalf;
        Open();
        int players = 0;
        for (int i = 0; i < 200; i++)
        {
            Sold(Made());
            if (Names(OpenChest()) != "Iron Sword")
                players++;
            else
                BlackMarket.Book.TakeOut(BlackMarket.Book.Stock[0]);
        }
        Assert.That(players, Is.InRange(70, 130));
    }

    [Test]
    public void ATableMayDecideForItself()
    {
        Blade iron = Iron();
        chest = Table(iron);
        chest.makers = LootMakers.ServerMade;
        manager.chestTable = chest;
        ItemDropTable other = Table(iron);
        manager.tables.Add(other);
        Open();
        Sold(Made());
        Assert.AreEqual("Iron Sword", Names(OpenChest()), "this one gives what stands in it");
        Assert.AreEqual("Steel Arming sword", Names(OpenChest(other)));
        other.makers = LootMakers.OnlyPlayers;
        for (int i = 1; i < BlackMarketRules.HandedOver; i++)
        {
            Sold(Made());
            OpenChest(other);
        }
        Assert.AreEqual("", Names(OpenChest(other)));
    }

    [Test]
    public void SetPieces_Powers_AndWhatIsListed_AreNeverSwapped()
    {
        Plate ofASet = Keep(ScriptableObject.CreateInstance<Plate>()).Is("Helmet Of A Set", ArmorSlotType.Helmet, 50, body);
        ofASet.SetArmorSet(Keep(ScriptableObject.CreateInstance<ArmorSet>()));
        Blade fiery = Iron("Fire Sword"), story = Iron("Father's Sword"), plain = Iron();
        fiery.PassiveEffects.Add(null);
        settings.serverMade.Add(story);
        chest = Table(ofASet, fiery, story, plain);
        manager.chestTable = chest;
        settings.loot = LootMakers.OnlyPlayers;
        Open();
        for (int i = 0; i <= BlackMarketRules.HandedOver; i++)
        {
            OpenChest();
            Sold(Made());
        }
        Assert.AreEqual("Father's Sword, Fire Sword, Helmet Of A Set, Steel Arming sword", Names(OpenChest()), "only the plain one was swapped");
        Assert.AreEqual("Father's Sword, Fire Sword, Helmet Of A Set", Names(OpenChest()));
    }

    [Test]
    public void WhatAPlayersPieceCouldNotDo_StaysInTheChest()
    {
        Plate fireproof = Keep(ScriptableObject.CreateInstance<Plate>()).Is("Dragonhide Cuirass", ArmorSlotType.Chestplate, 100, body);
        fireproof.SetArmorStats(ArmorSlotType.Chestplate, 5, 0, new[] { new ElementalResistance(ElementType.Fire, 30f) });
        Blade mages = Iron("Apprentice's Staff", 25, WeaponCategory.Staff), stick = Iron("Oak Staff", 25, WeaponCategory.Staff), rune = Iron("Rune Sword");
        mages.SetStats(WeaponCategory.Staff, 5, 8, 0, 1, 0, WeaponScaling.Intelligence);
        rune.SetStats(WeaponCategory.Sword, 5, 8, 0, 1, 0, WeaponScaling.Intelligence);
        Assert.IsTrue(BlackMarketGoods.IsSpecial(fireproof), "it keeps fire off");
        Assert.IsTrue(BlackMarketGoods.IsSpecial(rune), "a mage's sword");
        Assert.IsFalse(BlackMarketGoods.IsSpecial(stick));
        Assert.IsFalse(BlackMarket.Asks(fireproof, out _, out _, out _));
        Assert.IsFalse(BlackMarket.Asks(rune, out _, out _, out _));
        Assert.IsTrue(BlackMarket.Asks(stick, out string kind, out _, out _));
        Assert.AreEqual("weapon:Staff", kind);
        Assert.IsFalse(BlackMarket.Asks(mages, out _, out _, out _), "a quarterstaff casts no bolts, and nobody makes another staff");
        Assert.AreEqual("Mage's Staves", BlackMarketGoods.NameOf(BlackMarketGoods.KindOf(mages)));
        manager.blockedItems.Add(stick);
        Assert.IsFalse(BlackMarket.Asks(stick, out _, out _, out _), "what never drops asks for nothing");
    }

    [Test]
    public void WhatFellsTrees_IsLookedForAsATool()
    {
        Blade fells = Keep(ScriptableObject.CreateInstance<Blade>()).Is("Iron Axe", WeaponCategory.Axe, 20, body, ToolType.Axe);
        Assert.AreEqual("tool:Axe", BlackMarketGoods.KindOf(fells), "an axe to fight with, and to fell trees");
        Assert.AreEqual("weapon:Axe", BlackMarketGoods.KindOf(Iron("Battle Axe", 50, WeaponCategory.Axe)));
        Assert.IsNull(BlackMarketGoods.KindOf(Iron("Broom", 5, WeaponCategory.Tool)));
        CraftDesign hatchet = BlackMarketGoods.DesignsOf("tool:Axe")[0];
        ItemSO hers = Made(hatchet.id, 0.5f, "Ana", 1);
        chest = Table(Keep(ScriptableObject.CreateInstance<Blade>()).Is("Iron Axe", WeaponCategory.Axe, hers.Price, body, ToolType.Axe));
        manager.chestTable = chest;
        Open();
        Sold(hers);
        Assert.AreSame(hers, OpenChest().Single().itemScriptableObject);
    }

    [Test]
    public void WhatOrdinaryWorkCannotReach_IsNotAskedFor_AndNeverMissing()
    {
        // No dagger of steel is worth 300, and nobody makes crossbows.
        chest = Table(Iron("Mythril Dagger", 300, WeaponCategory.Dagger), Iron("Crossbow", 50, WeaponCategory.Crossbow));
        manager.chestTable = chest;
        settings.loot = LootMakers.OnlyPlayers;
        BlackMarketBook book = Open();
        for (int i = 0; i < 5; i++)
            Assert.AreEqual("Crossbow, Mythril Dagger", Names(OpenChest()));
        Assert.AreEqual(0, book.Lines.Count, "no wish that nobody could fulfil");
        Sold2(Made("dagger", 0.9f, "Ana", 400));
        Assert.AreEqual("Crossbow, Steel Dagger", Names(OpenChest()), "a golden one that somebody sold answers it all the same");
    }

    /// <summary>Puts a piece in for the class of its worth, whether loot asks for it or not.</summary>
    private void Sold2(ItemSO item)
    {
        var u = new BlackMarketUnit { item = ItemDatabase.Id(item), mark = BlackMarketGoods.MarkOf(item), name = item.Name, maker = "Ana" };
        BlackMarket.Book.Buy(new BlackMarketOffer { kind = BlackMarketGoods.KindOf(item), grade = BlackMarketRules.GradeOf(item.Price), price = 1 }, u);
    }

    [Test]
    public void AnUnpricedItem_AndADesignsTemplate_AskForWhatPlayersReallyMake()
    {
        Assert.IsTrue(BlackMarketGoods.Rolled(rules.TemplateOf(rules.Design("arming_sword")), out string kind, out double worth, out bool priced));
        Assert.AreEqual(Sword, kind);
        Assert.AreEqual(rules.Design("arming_sword").price, worth, 1e-3);
        Assert.IsTrue(priced, "it is what is made after it");
        Assert.IsTrue(BlackMarketGoods.Rolled(Iron("Mine", 0), out kind, out worth, out priced));
        Assert.AreEqual(Sword, kind);
        Assert.Greater(worth, 30d);
        Assert.IsFalse(priced);
        chest = Table(rules.TemplateOf(rules.Design("arming_sword")));
        manager.chestTable = chest;
        Open();
        Sold(Made());
        Assert.AreEqual("Steel Arming sword", Names(OpenChest()));
    }

    [Test]
    public void OnlySomebodysDropAsks_AndOnlyFromTheSourcesThatAreChosen()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        BlackMarketBook book = Open();
        GameObject urn = Keep(new GameObject("Urn"));
        urn.AddComponent<DungeonBreakable>();
        CombatEntity mob = Character("Wolf", CombatEntity.EntityKind.Mob), mobsVictim = Character("Goblin", CombatEntity.EntityKind.Mob);
        var before = new HashSet<ItemPickable>(UnityVersionCompat.FindObjectsByType<ItemPickable>(FindObjectsInactive.Exclude));
        ItemDropManager.Drop(chest, 0, Vector3.zero, null);
        foreach (ItemPickable p in UnityVersionCompat.FindObjectsByType<ItemPickable>(FindObjectsInactive.Exclude))
            if (!before.Contains(p))
                Keep(p.gameObject);
        Assert.AreEqual(0, book.Lines.Count, "nobody: a tree, a rock, a scripted drop");
        OpenChest(chest, mob, mobsVictim.gameObject);
        Assert.AreEqual(0, book.Lines.Count, "a mob that kills a mob asks for nothing");
        OpenChest(chest, ben, urn);
        Assert.AreEqual(0, book.Lines.Count, "urns are off from the start");
        settings.askedBy |= BlackMarketSources.Breakables;
        OpenChest(chest, ben, urn);
        Assert.AreEqual(1, book.Lines[0].allAsked);
        OpenChest(chest, ben, mob.gameObject);
        Assert.AreEqual(2, book.Lines[0].allAsked, "a mob a player killed");
        settings.askedBy &= ~BlackMarketSources.Mobs;
        OpenChest(chest, ben, mob.gameObject);
        Assert.AreEqual(2, book.Lines[0].allAsked);
        OpenChest();
        Assert.AreEqual(3, book.Lines[0].allAsked, "a chest");
    }

    [Test]
    public void APileIsOneFind()
    {
        Blade knives = Iron("Throwing Knives", 50, WeaponCategory.Thrown, 10);
        chest = Table();
        chest.guaranteed.Add(new ItemDropEntry { item = knives, quantity = new DropAmount(25, 25) });
        manager.chestTable = chest;
        BlackMarketBook book = Open();
        Assert.AreEqual("Throwing Knives x10, Throwing Knives x10, Throwing Knives x5", Names(OpenChest()));
        BlackMarketLine l = book.Lines.SingleOrDefault();
        if (BlackMarketGoods.DesignsOf("weapon:Thrown").Count > 0)
            Assert.AreEqual(3, l.allAsked, "asked once for each pickup, not for each knife");
        else
            Assert.IsNull(l);
    }

    [Test]
    public void OfAPile_OneIsAPlayers_AndTheRestStays()
    {
        ItemSO hers = Made(BlackMarketGoods.DesignsOf("weapon:Thrown")[0].id);
        Blade knives = Iron("Throwing Knives", hers.Price, WeaponCategory.Thrown, 10);
        chest = Table();
        chest.guaranteed.Add(new ItemDropEntry { item = knives, quantity = new DropAmount(10, 10) });
        manager.chestTable = chest;
        Open();
        Sold(hers);
        List<ItemPickable> lies = OpenChest();
        Assert.AreEqual(1, lies.Count(p => p.itemScriptableObject == hers));
        Assert.AreEqual(9, lies.Where(p => p.itemScriptableObject == knives).Sum(p => p.quantity), "nobody finds less than without the market");
        Assert.AreEqual(10, OpenChest().Sum(p => p.quantity));
        settings.loot = LootMakers.OnlyPlayers;
        for (int i = 1; i < BlackMarketRules.HandedOver; i++)
        {
            Sold(Made(hers is ICraftedItem c ? c.Record.designId : null));
            OpenChest();
        }
        Assert.AreEqual(0, OpenChest().Count, "players make them now");
        Sold(Made(((ICraftedItem)hers).Record.designId));
        Assert.AreEqual(1, OpenChest().Count);
    }

    [Test]
    public void ATableCanGiveAPlayersPieceOnTop()
    {
        ItemSO potion = Keep(ScriptableObject.CreateInstance<Thing>()).Is("Potion", 5, body);
        chest = Table(potion);
        chest.playersChance = 1f;
        chest.playersGear = GearGroups.Weapons;
        manager.chestTable = chest;
        BlackMarketBook book = Open();
        Assert.AreEqual("Potion", Names(OpenChest()));
        Assert.AreEqual(1, book.Lines.Count, "nobody has one: some weapon is wanted now");
        Assert.AreEqual(GearGroups.Weapons, BlackMarketGoods.GroupOf(book.Lines[0].kind));
        Sold(Made());
        Assert.AreEqual("Potion, Steel Arming sword", Names(OpenChest()));
        chest.playersGear = GearGroups.Armour;
        BlackMarket.Apply();
        Sold(Made("kettle_hat"));
        Assert.AreEqual("Potion, Steel Kettle hat", Names(OpenChest()));
        Sold(Made("kettle_hat"));
        manager.dropChanceMultiplier = 0f;
        Assert.AreEqual(0, OpenChest().Count, "Drop Chance 0: nothing drops at all");
    }

    [Test]
    public void ATableInsideAnother_GivesItsOneThingMoreToo()
    {
        ItemSO potion = Keep(ScriptableObject.CreateInstance<Thing>()).Is("Potion", 5, body);
        ItemDropTable common = Table(potion);
        common.playersChance = 1f;
        common.playersGear = GearGroups.Weapons;
        chest = Table();
        chest.rolls = new DropAmount(1, 1);
        chest.nothingChance = 0f;
        chest.groups.Add(new ItemDropGroup { table = common });
        manager.chestTable = chest;
        Open();
        Sold(Made());
        Assert.AreEqual("Potion, Steel Arming sword", Names(OpenChest()));
        Sold(Made());
        chest.nothingChance = 1f;
        Assert.AreEqual(0, OpenChest().Count, "it did not come up this time");
    }

    [Test]
    public void NothingIsLookedFor_ThatNothingAsksFor()
    {
        ItemDropTable urns = Table(Iron()), mobs = Table(Iron("Iron Axe", 50, WeaponCategory.Axe)), own = Table(Iron("Iron Mace", 50, WeaponCategory.Mace));
        manager.chestTable = Table(Iron("Iron Spear", 50, WeaponCategory.Spear), Iron("Iron Dagger", 20, WeaponCategory.Dagger));
        manager.breakableTable = urns;
        manager.mobTable = mobs;
        manager.tables.AddRange(new[] { urns, mobs, own });
        manager.blockedItems.Add(manager.chestTable.guaranteed[1].item);
        BlackMarketBook book = Open();
        Assert.IsNotNull(BlackMarket.Book);
        CollectionAssert.AreEquivalent(new[] { "weapon:Axe", "weapon:Mace", "weapon:Spear" }, book.Sought().Select(l => l.Key), "not the urns' sword (they do not ask), not the dagger that never drops");
        settings.askedBy = BlackMarketSources.Chests | BlackMarketSources.Breakables;
        BlackMarket.Apply();
        Assert.IsNotNull(BlackMarket.Book);
        CollectionAssert.AreEquivalent(new[] { "weapon:Sword", "weapon:Mace", "weapon:Spear" }, book.Sought().Select(l => l.Key), "and now not the mobs' axe");
    }

    [Test]
    public void ARingWithAPower_StaysInTheChest_AndAPlayersRingComesWithIt()
    {
        Plate ring = Keep(ScriptableObject.CreateInstance<Plate>()).Is("Ring Of Might", ArmorSlotType.Ring, 100, body);
        ring.EquipEffects.Add(null);
        chest = Table(ring);
        manager.chestTable = chest;
        settings.loot = LootMakers.OnlyPlayers;
        BlackMarketBook book = Open();
        CraftDesign design = BlackMarketGoods.DesignsOf("jewel:Ring")[0];
        Assert.AreEqual("Ring Of Might", Names(OpenChest()));
        Assert.AreEqual(1, book.Lines[0].allAsked);
        for (int i = 0; i < 5; i++)
        {
            Sold(Made(design.id, 0.5f, "Ana", 150));
            Assert.AreEqual("Ring Of Might, Steel " + design.Name, Names(OpenChest()));
        }
        Assert.AreEqual("Ring Of Might", Names(OpenChest()));
    }

    [Test]
    public void TwoSwordsInOneChest_AreTwoDifferentPieces()
    {
        chest = Table(Iron(), Iron("Bronze Sword", 40));
        manager.chestTable = chest;
        Open();
        ItemSO a = Made(), b = Made("arming_sword", 0.7f);
        Sold(a);
        Sold(b);
        CollectionAssert.AreEquivalent(new[] { a, b }, OpenChest().Select(p => p.itemScriptableObject).ToArray());
    }

    [Test]
    public void WithSavedCharacters_APieceComesOutOnlyWhenTheStoreIsWrittenWithoutIt()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        bool works = false;
        int inStoreWhenWritten = -1;
        BlackMarketBook book = Open(() =>
        {
            inStoreWhenWritten = BlackMarket.Book.Stock.Count;
            return works;
        });
        ItemSO hers = Made();
        Sold(hers);
        bool was = GameNet.PersistenceHooks.ServerManaged;
        try
        {
            GameNet.PersistenceHooks.ServerManaged = true;
            Assert.AreEqual("Iron Sword", Names(OpenChest()), "it could not be written: the table's own");
            Assert.AreEqual(1, book.Stock.Count, "and hers waits on");
            Assert.AreEqual(0, inStoreWhenWritten, "what was to be written did not hold it any more");
            works = true;
            Assert.AreSame(hers, OpenChest().Single().itemScriptableObject);
            Assert.AreEqual(0, book.Stock.Count);
        }
        finally
        {
            GameNet.PersistenceHooks.ServerManaged = was;
        }
    }

    [Test]
    public void WithSavedCharacters_NotEveryMobOfARaidWritesTheWorld()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        int written = 0;
        BlackMarketBook book = Open(() => ++written > 0);
        for (int i = 0; i < 20; i++)
            book.Ask(Sword, 2);
        for (int i = 0; i < 8; i++)
            Sold(Made());
        bool was = GameNet.PersistenceHooks.ServerManaged;
        try
        {
            GameNet.PersistenceHooks.ServerManaged = true;
            string[] found = Enumerable.Range(0, 8).Select(i => Names(OpenChest(null, Player("Raider " + i)))).ToArray();
            int players = found.Count(n => n == "Steel Arming sword");
            Assert.That(players, Is.InRange(3, 5), "in one moment only a few");
            Assert.AreEqual(8 - players, found.Count(n => n == "Iron Sword"), "the others find the table's own");
            Assert.AreEqual(players, written);
            Assert.AreEqual(8 - players, book.Stock.Count, "and the pieces wait");
        }
        finally
        {
            GameNet.PersistenceHooks.ServerManaged = was;
        }
        Assert.AreEqual("Steel Arming sword", Names(OpenChest()), "without saved characters nothing is written for a find");
    }

    [Test]
    public void WhoListensAndFails_LosesNobodysPiece()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        BlackMarketBook book = Open();
        ItemSO hers = Made();
        Sold(hers);
        void Fails() => throw new InvalidOperationException("(this is meant to happen)");
        BlackMarket.Changed += Fails;
        try
        {
            TestCompat.ExpectLog(LogType.Exception, new System.Text.RegularExpressions.Regex("meant to happen"));
            Assert.AreSame(hers, OpenChest().Single().itemScriptableObject, "out of the store, and into the world");
            Assert.AreEqual(0, book.Stock.Count);
        }
        finally
        {
            BlackMarket.Changed -= Fails;
        }
    }

    [Test]
    public void WhateverGoesWrong_NothingIsLost()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        BlackMarketBook book = Open(() => throw new InvalidOperationException("(this is meant to happen)"));
        ItemSO hers = Made();
        Sold(hers);
        bool was = GameNet.PersistenceHooks.ServerManaged;
        try
        {
            GameNet.PersistenceHooks.ServerManaged = true;
            TestCompat.ExpectLog(LogType.Exception, new System.Text.RegularExpressions.Regex("meant to happen"));
            Assert.AreEqual("Iron Sword", Names(OpenChest()), "the players still get what the table gave");
            Assert.AreEqual(1, book.Stock.Count, "and the piece is back in the store");
        }
        finally
        {
            GameNet.PersistenceHooks.ServerManaged = was;
        }
    }

    [Test]
    public void WhatCannotBePutDown_GoesBackIntoTheStore()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        BlackMarketBook book = Open();
        Sold(Made());
        ItemSO potion = Keep(ScriptableObject.CreateInstance<Thing>()).Is("Potion", 5, body);
        var items = new List<ItemStack> { new ItemStack(potion, 1), new ItemStack(chest.guaranteed[0].item, 1) };
        ItemDropManager.Supplier.Supply(new LootDrop(chest, 0, 1f, null, ben), items);
        Assert.AreEqual(0, book.Stock.Count);
        Assert.IsNotNull(items[0].from, "the player's piece is put down first: what fails after it cannot take it along");
        ItemStack instead = ItemDropManager.Supplier.Returned(items[0]);
        Assert.AreSame(chest.guaranteed[0].item, instead.item, "the table's own takes its place");
        Assert.AreEqual(1, book.Stock.Count);
    }

    [Test]
    public void APieceNobodyKnowsHere_StandsInNobodysWay()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        BlackMarketBook book = Open();
        BlackMarketUnit dead = Sold(Made());
        dead.item = "crafted:" + new string('0', 32);
        ItemSO good = Made();
        Sold(good);
        TestCompat.ExpectLog(LogType.Warning, new System.Text.RegularExpressions.Regex("unknown on this machine"));
        Assert.AreSame(good, OpenChest().Single().itemScriptableObject);
        Assert.AreEqual(1, book.Save.lost.Count);
    }

    [Test]
    public void WhoFindsIt_IsToldWhoMadeIt()
    {
        chest = Table(Iron());
        manager.chestTable = chest;
        Open();
        var told = new List<(CombatEntity to, string text)>();
        void Hear(CombatEntity to, string text, HubWorld.HubMessageKind kind) => told.Add((to, text));
        HubWorld.HubWorldMessages.Sent += Hear;
        try
        {
            Sold(Made());
            OpenChest();
            Assert.AreEqual(1, told.Count);
            Assert.AreSame(ben, told[0].to);
            StringAssert.Contains("Ana", told[0].text);
            Sold(Made(), PlayerKeys.Of(ben));
            OpenChest();
            StringAssert.Contains("Your own", told[1].text);
            settings.tellWho = false;
            Sold(Made());
            OpenChest();
            Assert.AreEqual(2, told.Count);
        }
        finally
        {
            HubWorld.HubWorldMessages.Sent -= Hear;
        }
    }

    [Test]
    public void EveryKindHasAName_AndItsDesignsFindTheirWayToIt()
    {
        string[] kinds = BlackMarketGoods.Kinds.ToArray();
        Assert.Greater(kinds.Length, 20);
        foreach (string k in kinds)
        {
            Assert.AreNotEqual(GearGroups.None, BlackMarketGoods.GroupOf(k), k);
            StringAssert.IsMatch("^[A-Z][A-Za-z' ]+$", BlackMarketGoods.NameOf(k), k);
        }
        foreach (CraftDesign d in rules.Designs)
        {
            string kind = BlackMarketGoods.KindOf(d);
            if (kind == null)
                continue;
            ItemSO made = Made(d.id);
            Assert.AreEqual(kind, BlackMarketGoods.KindOf(made), $"{d.Name}: what is made after it is of its kind");
            Assert.IsTrue(BlackMarketGoods.CanBeMade(kind, BlackMarketRules.From(BlackMarketRules.GradeOf(made.Price))), $"{d.Name}: an ordinary one can be asked for");
        }
    }
}
#endif
