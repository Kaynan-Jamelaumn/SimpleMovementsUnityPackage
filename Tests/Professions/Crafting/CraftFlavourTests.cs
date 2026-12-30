#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// Taste (pure C#): what food brings, what seasoning and the heat do to it, and how a taster judges a mouthful. The expected values
/// are the culinary bands the judge was set to (savoury food salted at about 6-12 g a kilo), the conservation of what dissolves
/// (salt only moves between a piece and its pot), and the plain kitchen facts the model was built to show: a potato boiled in salted
/// water comes out seasoned, salt meat boiled gives its salt up, a pot boiled down grows saltier, herbs fade in an open pot.
/// </summary>
public class CraftFlavourTests
{
    private static CraftSeasoning Salt => CraftSeasonings.Get(CraftSeasonings.Salt);

    private static CraftCookPiece Steak(double kg = 0.3, string cut = "backstrap", double start = 5)
    {
        var p = CraftCookPiece.Raw("deer_backstrap", "Backstrap", 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, cut), kg, CraftCut.Slices, start, 0.8);
        p.source = new CraftKitchenIngredient { itemId = "deer_backstrap", name = "Backstrap", meat = "venison", part = "backstrap", food = 30, weight = kg, value = 4, lifeMinutes = 600 };
        p.source.codes.Add(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, HarvestItemCode.Steps));
        p.Flavour("backstrap venison");
        return p;
    }

    private static CraftCookPiece Produce(CraftFoodKind kind, string id, string name, double kg)
    {
        var p = CraftCookPiece.Raw(id, name, 3, CraftFoodProfiles.ForProduce(kind, id), kg, CraftCut.Diced, 15, 0.7);
        p.source = new CraftKitchenIngredient { itemId = id, name = name, part = id, food = 8, weight = kg / 3, value = 1, lifeMinutes = 6000 };
        return p;
    }

    private static CraftHearthWork HotPan()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pan, 20);
        w.AddWood();
        w.AddWood();
        w.Hang(0.2);
        w.Advance(240);
        return w;
    }

    private static void Keep(CraftHearthWork w, double seconds)
    {
        for (int i = 0; i < (int)seconds; i++)
        {
            w.Advance(1);
            if (w.panT > 225 && w.height < 0.4) w.Hang(w.height + 0.05);
            else if (w.panT < 195 && w.height > 0.15) w.Hang(w.height - 0.05);
        }
    }

    /// <summary>A pot of <paramref name="litres"/> of water brought to the boil.</summary>
    private static CraftHearthWork Pot(double litres, double height = 0.25)
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(height);
        w.AddWater(litres);
        for (int i = 0; i < 60 && !w.Boiling; i++) { w.Advance(60); if (w.fire.fuel < 2) w.AddWood(); }
        Assume.That(w.Boiling, Is.True, "the pot came to the boil");
        return w;
    }

    /// <summary>Keeps the pot going: wood on, water topped up below <paramref name="least"/> litres, stirred.</summary>
    private static void Simmer(CraftHearthWork w, double seconds, double least = 1.0)
    {
        for (int i = 0; i < (int)(seconds / 60); i++)
        {
            w.Advance(60);
            if (w.fire.fuel < 2) w.AddWood();
            if (w.water < least) w.AddWater(0.5);
            w.Stir();
        }
    }

    private static CraftTasteSample Mouthful(double saltPerKg, double kg = 1)
    {
        var t = new CraftTaste { salt = saltPerKg * kg, glutamate = 0.2 * kg, nucleotide = kg };
        return CraftFlavour.Sample(t, kg, 0.5, 0, 0, false);
    }

    // ------------------------------------------------------------------ the judge
    [Test]
    public void TheSaltBandsAreTheKitchensOwn()
    {
        Assert.That(CraftFlavour.SaltScore(0), Is.EqualTo(0));
        Assert.That(CraftFlavour.SaltScore(9), Is.EqualTo(1));
        Assert.That(CraftFlavour.SaltScore(16), Is.LessThan(CraftFlavour.SaltScore(12)));
        Assert.That(CraftFlavour.SaltScore(30), Is.EqualTo(0));
        CraftTasteFault F(double salt) => CraftFlavour.Judge(Mouthful(salt)).fault;
        Assert.That(F(1), Is.EqualTo(CraftTasteFault.Unsalted));
        Assert.That(F(4), Is.EqualTo(CraftTasteFault.UnderSalted));
        Assert.That(F(9), Is.EqualTo(CraftTasteFault.None));
        Assert.That(F(14), Is.EqualTo(CraftTasteFault.Salty));
        Assert.That(F(25), Is.EqualTo(CraftTasteFault.TooSalty));
        Assert.That(CraftFlavour.Judge(Mouthful(9)).score, Is.GreaterThan(CraftFlavour.Judge(Mouthful(4)).score));
    }

    [Test]
    public void ANoviceTastesTheWorstOfItAndAnExpertByHowMuch()
    {
        CraftTasteVerdict v = CraftFlavour.Judge(Mouthful(3.5));
        Assert.That(v.Tell(0.1), Is.EqualTo("Bland."));
        Assert.That(v.Tell(0.4), Does.Contain("more salt"));
        Assert.That(v.Tell(0.4), Does.Not.Contain(" g "), "a journeyman knows it wants salt, not how much");
        Assert.That(v.Tell(0.9), Does.Contain("about 5.5 g more salt"));
        CraftTasteVerdict salty = CraftFlavour.Judge(Mouthful(18, 2));
        Assert.That(salty.Tell(0.9), Does.Contain("kg more water"));
    }

    [Test]
    public void MeatAndKelpTasteMoreSavouryTogetherThanEitherAlone()
    {
        // glutamate and the nucleotides of meat taste far stronger together than apart (Yamaguchi 1967)
        double Umami(bool meat, bool kelp)
        {
            var t = new CraftTaste();
            if (meat) t.AddScaled(CraftFlavour.Natural(CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, "haunch"), "venison", 0.5), 1);
            if (kelp) t.Add(CraftSeasonings.Get("kelp"), 10);
            return CraftFlavour.Sample(t, 1.0, 0, 0, 0, false).umami;
        }
        Assert.That(Umami(true, true), Is.GreaterThan(Umami(true, false) + Umami(false, true)));
    }

    [Test]
    public void PoisonIsNeverASeasoning()
    {
        CraftSeasoning night = CraftSeasonings.Find("Nightshade Berries");
        Assert.That(night, Is.Not.Null);
        Assert.That(night.poison, Is.True);
        CraftHearthWork w = Pot(1.0);
        string said = w.Season(night, 5, -1, 1.0, out double used);
        Assert.That(used, Is.EqualTo(0));
        Assert.That(said, Does.Contain("deadly"));
        Assert.That(w.liquor.bitter, Is.EqualTo(0));
        foreach (string name in new[] { "Mandrake Root", "Comfrey Leaves", "wormwood", "poppy pod", "Dreamshade Berries" })
            Assert.That(CraftSeasonings.Find(name)?.poison, Is.True, name);
        Assert.That(CraftSeasonings.Find("dried sage")?.id, Is.EqualTo("sage"), "a plain word in front is still sage");
        Assert.That(CraftSeasonings.Find("Rock Salt")?.id, Is.EqualTo(CraftSeasonings.Salt));
        Assert.That(CraftSeasonings.Find("Iron Ore"), Is.Null);
    }

    // ------------------------------------------------------------------ at the pan
    [Test]
    public void ASaltedSteakTastesBetterThanAPlainOne()
    {
        CraftDishServing Cook(double salt)
        {
            CraftHearthWork w = HotPan();
            CraftCookPiece p = Steak();
            w.Place(p);
            if (salt > 0) w.Season(Salt, salt, 0, 1.0, out _);
            for (int i = 0; i < 5; i++) { Keep(w, 90); w.Flip(0); }
            return CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
        }
        CraftDishServing plain = Cook(0), salted = Cook(2.0);
        Assert.That(plain.taste.fault, Is.EqualTo(CraftTasteFault.Unsalted));
        Assert.That(salted.taste.fault, Is.EqualTo(CraftTasteFault.None), salted.dish.description);
        Assert.That(salted.taste.score, Is.GreaterThan(plain.taste.score + 0.3));
        Assert.That(salted.score, Is.GreaterThan(plain.score));
        Assert.That(salted.dish.name, Does.EndWith("pan-fried venison backstrap"), "salt is not named: a dish is expected to have it");
        Assert.That(salted.dish.description, Does.Contain("Well seasoned"));
        Assert.That(plain.dish.description, Does.Contain("Unsalted"));
        Assert.That(salted.dish.Id, Is.Not.EqualTo(plain.dish.Id), "a seasoned dish is another dish");
    }

    [Test]
    public void AHerbThatComesThroughIsNamedAndTooMuchOfAFlowerSpoilsIt()
    {
        CraftDishServing Cook(string herb, double grams)
        {
            CraftHearthWork w = HotPan();
            CraftCookPiece p = Steak();
            w.Place(p);
            w.Season(Salt, 2.0, 0, 1.0, out _);
            for (int i = 0; i < 5; i++) { Keep(w, 90); w.Flip(0); }
            w.Rest(0);
            w.Season(CraftSeasonings.Get(herb), grams, 0, 1.0, out _); // a herb laid on as it rests keeps its scent
            return CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
        }
        CraftDishServing sage = Cook("sage", 1.5);
        Assert.That(sage.dish.name, Does.EndWith("venison backstrap with sage"));
        Assert.That(sage.dish.description, Does.Contain("Fragrant with sage"));
        CraftDishServing soap = Cook("lavender", 6);
        Assert.That(soap.taste.fault, Is.EqualTo(CraftTasteFault.Perfumed));
        Assert.That(soap.dish.name, Does.StartWith("Soapy "));
        Assert.That(soap.score, Is.LessThan(sage.score));
    }

    [Test]
    public void AHoneyGlazeBrownsFasterAndTastesOfCaramel()
    {
        double Cook(bool glaze, out CraftDishServing s)
        {
            CraftHearthWork w = HotPan();
            CraftCookPiece p = Steak();
            w.Place(p);
            if (glaze) w.Season(CraftSeasonings.Get("honey"), 15, 0, 1.0, out _);
            for (int i = 0; i < 4; i++) { Keep(w, 60); w.Flip(0); }
            s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
            return p.Brown;
        }
        double plain = Cook(false, out CraftDishServing ps), glazed = Cook(true, out CraftDishServing gs);
        Assert.That(glazed, Is.GreaterThan(plain * 1.3));
        Assert.That(gs.taste.sample.caramel, Is.GreaterThan(ps.taste.sample.caramel));
        Assert.That(gs.taste.sample.sweet, Is.False, "glazed meat is still judged as meat");
    }

    [Test]
    public void RawFleshIsNotTastedAndCookedFleshIs()
    {
        var cold = new CraftHearthWork(CraftCookVessel.Pan, 20);
        cold.Place(Steak());
        Assert.That(cold.CanTaste(0, out _), Is.False);
        Assert.That(cold.Taste(0, 1.0), Does.Contain("not cooked enough"));
        Assert.That(cold.tastings, Is.EqualTo(0));
        CraftHearthWork hot = HotPan();
        hot.Place(Steak());
        for (int i = 0; i < 5; i++) { Keep(hot, 90); hot.Flip(0); }
        Assert.That(hot.CanTaste(0, out string why), Is.True, why);
        Assert.That(hot.Taste(0, 0.1), Does.StartWith("You taste it. "));
        Assert.That(hot.tastings, Is.EqualTo(1));
    }

    [Test]
    public void ANovicesPinchVariesAndAMastersDoesNot()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        double lo = double.MaxValue, hi = 0;
        for (int i = 0; i < 200; i++)
        {
            double g = w.Measured(2, 0);
            lo = Math.Min(lo, g);
            hi = Math.Max(hi, g);
        }
        Assert.That(hi - lo, Is.GreaterThan(0.8), "a novice's hand is up to a third off either way");
        Assert.That(lo, Is.GreaterThanOrEqualTo(2 * 0.65 - 1e-9));
        Assert.That(hi, Is.LessThanOrEqualTo(2 * 1.35 + 1e-9));
        Assert.That(w.Measured(2, 1), Is.EqualTo(2).Within(1e-12));
    }

    [Test]
    public void TheSpiceBoxHoldsADozenSeasonings()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pan, 20);
        for (int i = 0; i < 20; i++) w.Fill("s" + i, 10);
        Assert.That(w.box.Count, Is.EqualTo(12));
        w.Fill("s0", 5);
        Assert.That(w.InBox("s0"), Is.EqualTo(15));
        w.Spend("s0", 20);
        Assert.That(w.InBox("s0"), Is.EqualTo(0));
        Assert.That(w.box.ContainsKey("s0"), Is.False);
    }

    // ------------------------------------------------------------------ in the pot
    [Test]
    public void APotatoBoiledInSaltedWaterTakesUpTheSaltAndNoSaltIsMadeOrLost()
    {
        CraftHearthWork w = Pot(2.0);
        w.Season(Salt, 20, -1, 1.0, out double used);
        Assert.That(used, Is.EqualTo(20).Within(1e-9));
        CraftCookPiece potato = Produce(CraftFoodKind.Root, "potato", "Potato", 0.45);
        double before = w.liquor.salt + potato.taste.salt;
        w.Place(potato);
        Simmer(w, 1800);
        Assert.That(potato.taste.salt / CraftKitchenServe.Eaten(potato), Is.GreaterThan(3), "the potato is seasoned through");
        Assert.That(w.liquor.salt, Is.LessThan(20));
        Assert.That(w.liquor.salt + potato.taste.salt, Is.EqualTo(before).Within(1e-6), "salt only moves");
        CraftDishServing s = CraftKitchenServe.ServePiece(potato, CraftCookVessel.Pot, true, false, w);
        Assert.That(s.taste.fault, Is.Not.EqualTo(CraftTasteFault.Unsalted));
    }

    [Test]
    public void SaltMeatBoiledGivesItsSaltToTheWater()
    {
        CraftHearthWork w = Pot(2.0);
        CraftCookPiece ham = Steak(0.5, "haunch");
        ham.Flavour("venison haunch", "salted");
        double start = ham.taste.salt / ham.mass;
        Assert.That(start, Is.GreaterThan(30), "salt meat is some 4 % salt");
        w.Place(ham);
        Simmer(w, 3600);
        Assert.That(ham.taste.salt / ham.mass, Is.LessThan(start * 0.7));
        Assert.That(w.liquor.salt, Is.GreaterThan(0));
    }

    [Test]
    public void ChangingTheWaterOfSaltMeatMakesALessSaltyPot()
    {
        // the salt the first water drew out goes down the drain with it; what is left in the meat comes out more slowly (the meat
        // holds far more salt than the water early on, so a change of water hardly hurries it - the bowl is what it spares)
        double PotSalt(bool change, out CraftHearthWork w)
        {
            w = Pot(2.0);
            CraftCookPiece ham = Steak(0.5, "haunch");
            ham.Flavour("venison haunch", "salted");
            w.Place(ham);
            Simmer(w, 1800);
            if (change)
            {
                Assert.That(w.Drain(), Does.StartWith("You pour off"));
                Assert.That(w.water, Is.EqualTo(0));
                Assert.That(w.liquor.salt, Is.EqualTo(0), "the salt the water took went with it");
                w.AddWater(2.0);
            }
            Simmer(w, 1800);
            return CraftKitchenServe.PotSample(w).salt;
        }
        double once = PotSalt(false, out _), changed = PotSalt(true, out CraftHearthWork drained);
        Assert.That(changed, Is.LessThan(once * 0.9));
        Assert.That(drained.events, Has.No.Member("The pot has boiled dry!"), "poured off is not boiled dry");
        Assert.That(new CraftHearthWork(CraftCookVessel.Pan, 20).Drain(), Is.EqualTo("Only a pot is drained."));
    }

    [Test]
    public void BoilingAPotDownConcentratesItsSalt()
    {
        CraftHearthWork w = Pot(3.0, 0.15);
        w.Season(Salt, 15, -1, 1.0, out _);
        double before = CraftKitchenServe.PotSample(w).salt;
        while (w.water > 1.5 && w.clock < 6 * 3600) { w.Advance(60); if (w.fire.fuel < 2) w.AddWood(); }
        Assert.That(w.water, Is.LessThanOrEqualTo(1.5));
        Assert.That(CraftKitchenServe.PotSample(w).salt, Is.GreaterThan(before * 1.8));
    }

    [Test]
    public void HerbsFadeInAnOpenPotAndALidKeepsThem()
    {
        double Left(bool lid)
        {
            CraftHearthWork w = Pot(2.0);
            w.Lid(lid);
            w.Season(CraftSeasonings.Get("sage"), 3, -1, 1.0, out _);
            Simmer(w, 5400);
            return w.liquor.AromaOf("sage");
        }
        double open = Left(false), lidded = Left(true), start = 3 * 0.35;
        Assert.That(open, Is.LessThan(start * 0.35));
        Assert.That(lidded, Is.GreaterThan(open * 1.5));
    }

    [Test]
    public void AnOverSaltedPotIsSavedByAsMuchWaterAsTheExpertSays()
    {
        CraftHearthWork w = Pot(1.0);
        w.Place(Produce(CraftFoodKind.Root, "potato", "Potato", 0.45));
        w.Season(Salt, 30, -1, 1.0, out _);
        w.Advance(60);
        CraftTasteVerdict v = CraftFlavour.Judge(CraftKitchenServe.PotSample(w));
        Assert.That(v.fault, Is.EqualTo(CraftTasteFault.TooSalty));
        Assert.That(CraftKitchenServe.ServePot(w).dish.name, Does.StartWith("Over-salted"));
        double more = v.sample.kg * (v.sample.salt / CraftFlavour.SaltIdeal - 1);
        Assert.That(v.Tell(1.0), Does.Contain($"{more:0.#} kg more water"));
        w.AddWater(more);
        Assert.That(CraftFlavour.Judge(CraftKitchenServe.PotSample(w)).fault, Is.EqualTo(CraftTasteFault.None));
    }

    [Test]
    public void SkimmingKeepsAPotClear()
    {
        (CraftHearthWork, CraftDishServing) Cook(bool skim)
        {
            CraftHearthWork w = Pot(2.0);
            w.Lid(true);
            w.Place(Steak(1.0, "shank"));
            for (int i = 0; i < 40; i++)
            {
                Simmer(w, 60);
                if (skim && i == 25) w.Skim();
            }
            return (w, CraftKitchenServe.ServePot(w));
        }
        (CraftHearthWork left, CraftDishServing grey) = Cook(false);
        (CraftHearthWork skimmed, CraftDishServing clear) = Cook(true);
        Assert.That(left.scum, Is.GreaterThanOrEqualTo(0.5), "meat throws up scum as it heats");
        Assert.That(skimmed.scum, Is.LessThan(0.2), "skimmed once it has come up, little more comes");
        Assert.That(grey.dish.description, Does.Contain("Grey scum"));
        Assert.That(clear.dish.description, Does.Not.Contain("Grey scum"));
        Assert.That(clear.score, Is.GreaterThan(grey.score));
    }

    [Test]
    public void StewedFruitIsJudgedAsASweetDishAndHoneySweetensIt()
    {
        CraftHearthWork w = Pot(0.5);
        w.Place(Produce(CraftFoodKind.Fruit, "apple", "Apple", 0.6));
        Simmer(w, 900, 0.3);
        CraftTasteVerdict plain = CraftFlavour.Judge(CraftKitchenServe.PotSample(w));
        Assert.That(plain.sample.sweet, Is.True);
        w.Season(CraftSeasonings.Get("honey"), 40, -1, 1.0, out _);
        CraftTasteVerdict sweetened = CraftFlavour.Judge(CraftKitchenServe.PotSample(w));
        Assert.That(sweetened.sample.sugar, Is.GreaterThan(plain.sample.sugar));
        Assert.That(sweetened.seasoning, Is.GreaterThanOrEqualTo(plain.seasoning));
        Assert.That(sweetened.fault, Is.Not.EqualTo(CraftTasteFault.NotSweet));
    }
}
#endif
