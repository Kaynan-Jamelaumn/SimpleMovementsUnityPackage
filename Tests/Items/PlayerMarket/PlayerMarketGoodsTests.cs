#if UNITY_INCLUDE_TESTS
using System.Linq;
using NUnit.Framework;

/// <summary>
/// Edit Mode tests of what things are to the player market: the server looks up only kinds the window can name, spelled as they are, and nothing is made for a
/// name that a client thought up.
/// </summary>
[Category("RequiresEngine")]
public class PlayerMarketGoodsTests
{
    [SetUp]
    [TearDown]
    public void Anew() => PlayerMarketCatalogue.Forget();

    [Test]
    public void OnlyWhatTheWindowCanNameIsAKind()
    {
        Assert.Greater(PlayerMarketCatalogue.All.Count, 500);
        Assert.IsTrue(PlayerMarketCatalogue.All.All(e => PlayerMarketCatalogue.Has(e.kind)));
        Assert.IsTrue(PlayerMarketCatalogue.Has("design:arming_sword"));
        foreach (string made in new[] { null, "", "design:Arming_SWORD", "craftstock:999:ANYBODY IS A THIEF", "craftstock:Fasteners:77", "agri:produce/ wheat", "grimoire:1:A name" })
            Assert.IsFalse(PlayerMarketCatalogue.Has(made), made);
    }

    [Test]
    public void ARawMaterialIsNamedAsItsDefinitionIs()
    {
        CraftRules rules = CraftDatabase.Instance.Rules;
        CraftOreDefinition ore = rules.Ores[0];
        CraftStockItemSO shouted = CraftItems.Stock(rules, CraftStockKind.Ore, ore.id.ToUpperInvariant());
        Assert.AreEqual("craftstock:Ore:" + ore.id, shouted.RuntimeId);
        Assert.AreSame(shouted, CraftItems.Stock(rules, CraftStockKind.Ore, ore.id));
        Assert.AreEqual("craftstock:Metal:Wrought iron", CraftItems.Stock(rules, CraftStockKind.Metal, "WROUGHT IRON").RuntimeId);
        Assert.IsNull(CraftItems.Stock(rules, (CraftStockKind)999, "anything"));
        Assert.IsNull(CraftItems.Stock(rules, CraftStockKind.Fasteners, "77"));
    }

    [Test]
    public void WhatFarmersSmithsAndHuntersHaveIsListed()
    {
        string[] farm = AgriDefaults.Tools().Select(t => AgriIds.Tool(t.id)).Concat(AgriDefaults.Containers().Select(t => AgriIds.Container(t.id))).ToArray();
        Assert.Greater(farm.Length, 5);
        foreach (string kind in farm.Concat(new[] { AnimalIds.Product("egg"), AnimalIds.Product("milk"), "craftstock:Fasteners:Rivet", "craftstock:Metal:Gold wire", "harvest:deer/haunch" }))
            Assert.IsTrue(PlayerMarketCatalogue.Has(kind), kind);
        Assert.IsFalse(PlayerMarketCatalogue.Has("harvest:deer/hide"), "who skins a deer has a worked piece for the tannery: this one nobody ever carries");
    }

    [Test]
    public void GoodsOfTheSameNameSayWhichTheyAre()
    {
        // (The project's own items keep their names, whatever they are.)
        string[] names = PlayerMarketCatalogue.All.Where(e => e.kind.Contains(":")).Select(e => e.name.ToLowerInvariant()).ToArray();
        Assert.AreEqual(names.Length, names.Distinct().Count(), string.Join(", ", names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)));
        string haunch = PlayerMarketGoods.NameOf("harvest:boar/haunch", "Pork haunch");
        StringAssert.StartsWith("Pork haunch (", haunch);
        Assert.AreNotEqual(haunch, PlayerMarketGoods.NameOf("harvest:pig/haunch", "Pork haunch"));
        Assert.AreEqual("Venison haunch", PlayerMarketGoods.NameOf("harvest:deer/haunch", "Venison haunch"), "a name of its own stays as it is");
    }

    [Test]
    public void ASearchIsReadAsFarAsTheWindowWrites()
    {
        Assert.AreEqual(new[] { "steel", "sw" }, PlayerMarketService.Words("  steel sw "));
        Assert.AreEqual(0, PlayerMarketService.Words(null).Length);
        Assert.LessOrEqual(PlayerMarketService.Words(string.Join(" ", Enumerable.Repeat("e", 400))).Length, 20);
        Assert.IsTrue(PlayerMarketService.Matches("Steel arming sword", PlayerMarketService.Words("SW steel")));
        Assert.IsFalse(PlayerMarketService.Matches("Steel arming sword", PlayerMarketService.Words("steel bow")));
    }
}
#endif
