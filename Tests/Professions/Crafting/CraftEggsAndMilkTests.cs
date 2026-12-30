#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// Eggs and milk at the hearth (pure C#). Eggs: boiled in the shell they are runny, jammy, hard and at last overcooked on the
/// clock real cooks use; cracked into the pan the white sets from the iron while the film over the yolk wants a lid or a turn;
/// beaten they are scrambled when stirred and an omelette when left; poached they want a simmer, not a rolling boil. Milk: a skin,
/// froth that boils over, a bottom that catches, and acid with heat that curdles it - into fresh cheese on purpose, a split pot by
/// accident. The heat is the kitchen's own simulation; the bands are McGee's heats with tuning values where noted.
/// </summary>
public class CraftEggsAndMilkTests
{
    private static CraftSeasoning G(string id) => CraftSeasonings.Get(id);

    private static CraftCookPiece Egg(CraftCut cut, double startC = 5, string words = "egg", int count = 1)
    {
        var p = CraftCookPiece.Raw("egg", "Egg", count, CraftFoodProfiles.ForEgg(words), CraftEggs.Mass(words) * count, cut, startC, 0.8);
        p.source = new CraftKitchenIngredient { itemId = "egg", name = "Egg", part = words, food = 10, weight = 0.1, value = 1, lifeMinutes = 6000 };
        for (int i = 0; i < count; i++) p.source.codes.Add(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, HarvestItemCode.Steps));
        p.Flavour(words);
        return p;
    }

    private static CraftHearthWork Pot(double litres, int armfuls = 3, double height = 0.25)
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        for (int i = 0; i < armfuls; i++) w.AddWood();
        w.Hang(height);
        w.AddWater(litres);
        for (int i = 0; i < 60 && !w.Boiling; i++) { w.Advance(60); if (w.fire.fuel < 2) w.AddWood(); }
        Assume.That(w.Boiling, Is.True, "the pot came to the boil");
        return w;
    }

    // a pot kept going a second at a time: wood on when it runs low
    private static void Hold(CraftHearthWork w, double seconds, double least = 1.5)
    {
        for (int i = 0; i < (int)seconds; i++)
        {
            w.Advance(1);
            if (w.fire.fuel < least) w.AddWood();
        }
    }

    private static CraftHearthWork Pan(double fatGrams = 10)
    {
        var w = new CraftHearthWork(CraftCookVessel.Pan, 20);
        w.AddWood(); w.AddWood(); w.Hang(0.3); w.Advance(240);
        if (fatGrams > 0) w.Season(G(CraftSeasonings.Dripping), fatGrams, -1, 1.0, out _);
        return w;
    }

    // the pan held between lo and hi °C by raising and lowering it over the fire, wood on when it runs low
    private static void Keep(CraftHearthWork w, double seconds, double hi = 170, double lo = 150)
    {
        for (int i = 0; i < (int)seconds; i++)
        {
            w.Advance(1);
            if (w.fire.fuel < 1.5) w.AddWood();
            if (w.panT > hi && w.height < 0.45) w.Hang(w.height + 0.02);
            else if (w.panT < lo && w.height > 0.12) w.Hang(w.height - 0.02);
        }
    }

    private static CraftHearthWork MilkPot(double litres, string from = "milk", string name = "milk")
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.25);
        w.Fill(CraftMilk.Id, litres * 1030, new CraftBoxSource { itemId = from, name = name, foodPerKg = 5, valuePerKg = 2, lifeMinutes = 2000, quality = 0.7 });
        for (double left = litres * 1000; left > 1; )
        {
            w.Season(G(CraftMilk.Id), Math.Min(left, CraftHearthWork.MostPour), -1, 1.0, out double used);
            Assume.That(used, Is.GreaterThan(0), "the milk went in");
            left -= used;
        }
        return w;
    }

    // hot milk stirred every half minute (so it neither skins nor catches) until it reaches the heat given
    private static void HeatStirred(CraftHearthWork w, double toC)
    {
        for (int s = 0; s < 3600 && w.potT < toC; s++)
        {
            w.Advance(1);
            if (w.fire.fuel < 2) w.AddWood();
            if (s % 30 == 0) w.Stir();
        }
        Assume.That(w.potT, Is.GreaterThanOrEqualTo(toC), "the milk came up to heat");
    }

    private static CraftDishServing Boiled(double startC, int minutes)
    {
        CraftHearthWork w = Pot(2);
        CraftCookPiece p = Egg(CraftCut.Whole, startC);
        Assert.That(w.CanPlace(p, out string why), Is.True, why);
        w.Place(p);
        Hold(w, minutes * 60);
        return CraftKitchenServe.ServePiece(p, CraftCookVessel.Pot, true, false, w);
    }

    // ------------------------------------------------------------------ boiled
    [Test]
    public void AnEggFromTheLarderIsRunnyAtSixMinutesJammyAtSevenOrEightAndHardFromNine()
    {
        // Serious Eats' timings for an egg from the fridge lowered into boiling water: 6 runny, 7 jammy, 9-11 hard
        Assert.That(Boiled(5, 6).dish.name, Does.StartWith("Soft-boiled egg"));
        Assert.That(Boiled(5, 7).dish.name, Does.StartWith("Jammy boiled egg"));
        Assert.That(Boiled(5, 8).dish.name, Does.StartWith("Jammy boiled egg"));
        Assert.That(Boiled(5, 10).dish.name, Does.StartWith("Hard-boiled egg"));
        Assert.That(Boiled(5, 12).dish.name, Does.StartWith("Hard-boiled egg"), "twelve minutes is still a good hard-boiled egg");
        // from a warm kitchen it is done a minute sooner
        Assert.That(Boiled(20, 6).dish.name, Does.StartWith("Jammy boiled egg"));
        Assert.That(Boiled(20, 4).dish.name, Does.StartWith("Soft-boiled egg"));
    }

    [Test]
    public void AnEggBoiledAQuarterOfAnHourIsDryRingedGreyGreenAndTeachesItsLesson()
    {
        CraftDishServing s = Boiled(5, 15);
        Assert.That(s.dish.name, Does.StartWith("Overcooked hard-boiled egg"));
        Assert.That(s.dish.description, Does.Contain("grey-green"));
        Assert.That(s.review.lessons, Does.Contain("cook_green_ring"));
        Assert.That(s.score, Is.LessThan(Boiled(5, 10).score), "worse than an egg taken out in time");
    }

    [Test]
    public void ASoftOrJammyBoiledEggIsThePerfectEggAndAMain()
    {
        CraftDishServing s = Boiled(5, 7);
        Assert.That(s.review.feats, Does.Contain("perfect_egg"), s.dish.name + " " + s.score);
        Assert.That(s.dish.course, Is.EqualTo(CraftCourse.Main));
        Assert.That(s.family, Is.EqualTo("boiled egg"));
        Assert.That(s.said, Does.Not.Contain("not cooked enough"), "the shell kept the germs on the outside, where the boil killed them");
        Assert.That(Boiled(5, 4).dish.name, Does.StartWith("Underdone boiled egg"), "four minutes from the larder leaves the white runny");
    }

    // ------------------------------------------------------------------ fried
    [Test]
    public void FriedUncoveredTheWhiteSetsOnTheIronButStaysClearOverTheYolkAndIsNotSafe()
    {
        CraftHearthWork w = Pan();
        Keep(w, 60);
        CraftCookPiece p = Egg(CraftCut.Cracked, 20);
        Assert.That(w.CanPlace(p, out string why), Is.True, why);
        w.Place(p);
        Keep(w, 150);
        Assert.That(CraftEggs.SpreadSet(p), Is.True, "the white spread on the iron has set");
        Assert.That(CraftEggs.FilmSet(p), Is.False, "the film over the yolk sees no heat but what climbs through it");
        Assert.That(CraftEggs.YolkOf(CraftEggs.YolkPeak(p)), Is.EqualTo(CraftYolk.Runny));
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
        Assert.That(s.dish.name, Does.StartWith("Sunny-side-up egg"));
        Assert.That(s.dish.description, Does.Contain("still clear over the yolk"));
        Assert.That(s.said, Does.Contain("not cooked enough to be safe"));
        Assert.That(s.review.lessons, Does.Contain("cook_runny_white"));
        Assert.That(s.review.feats, Does.Not.Contain("perfect_egg"));
        Assert.That(w.Poke(0, 0.5), Does.Contain("still clear"));
    }

    [Test]
    public void CoveringThePanForAMinuteSetsTheTopAndKillsWhatWasOnIt()
    {
        CraftHearthWork w = Pan();
        Keep(w, 60);
        CraftCookPiece p = Egg(CraftCut.Cracked, 20);
        w.Place(p);
        Keep(w, 90);
        Assert.That(w.Lid(true), Does.Contain("cover the pan"));
        Keep(w, 60);
        Assert.That(CraftEggs.WhiteSet(p), Is.True, "the steam under the lid set the film over the yolk");
        Assert.That(p.GermsLeft, Is.LessThanOrEqualTo(0));
        Assert.That(CraftEggs.YolkOf(CraftEggs.YolkPeak(p)), Is.EqualTo(CraftYolk.Runny), "a minute's steam does not reach the yolk");
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
        Assert.That(s.dish.name, Does.StartWith("Sunny-side-up egg"));
        Assert.That(s.said, Does.Not.Contain("not cooked enough"));
        Assert.That(s.review.feats, Does.Contain("perfect_egg"), s.dish.name + " " + s.score);
        Assert.That(s.review.lessons, Does.Not.Contain("cook_runny_white"));
    }

    [Test]
    public void TurnedOverAnEggIsOverEasyInSecondsAndItsYolkSetsTheLongerItGoes()
    {
        CraftHearthWork w = Pan();
        Keep(w, 60);
        CraftCookPiece p = Egg(CraftCut.Cracked, 20);
        w.Place(p);
        Keep(w, 120);
        Assert.That(w.Flip(0), Does.Contain("turn"));
        Keep(w, 20);
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
        Assert.That(s.dish.name, Does.StartWith("Over-easy egg"));
        Assert.That(s.said, Does.Not.Contain("not cooked enough"));
        double yolk = CraftEggs.YolkPeak(p);
        Keep(w, 120);
        Assert.That(CraftEggs.YolkPeak(p), Is.GreaterThan(yolk + 5), "the yolk keeps climbing towards set");
    }

    [Test]
    public void AnEggCrackedIntoADryPanSticksAndTears()
    {
        CraftHearthWork greased = Pan(), dry = Pan(0);
        foreach (CraftHearthWork w in new[] { greased, dry })
        {
            Keep(w, 60);
            w.Place(Egg(CraftCut.Cracked, 20));
            Keep(w, 90); w.Lid(true); Keep(w, 60);
        }
        CraftDishServing torn = CraftKitchenServe.ServePiece(dry.pieces[0], CraftCookVessel.Pan, false, false, dry);
        CraftDishServing good = CraftKitchenServe.ServePiece(greased.pieces[0], CraftCookVessel.Pan, false, false, greased);
        Assert.That(torn.dish.name, Does.StartWith("Torn "));
        Assert.That(torn.dish.description, Does.Contain("stuck"));
        Assert.That(torn.score, Is.LessThan(good.score - 0.1));
    }

    // ------------------------------------------------------------------ beaten
    [Test]
    public void StirredAsTheySetBeatenEggsAreScrambledLeftFlatAndCoveredTheyAreAnOmelette()
    {
        CraftHearthWork a = Pan(), b = Pan();
        Keep(a, 60, 150, 120); Keep(b, 60, 150, 120);
        CraftCookPiece stirred = Egg(CraftCut.Beaten, 20, "egg", 3), flat = Egg(CraftCut.Beaten, 20, "egg", 3);
        a.Place(stirred); b.Place(flat);
        for (int t = 1; t <= 110; t++) { Keep(a, 1, 150, 120); if (t % 10 == 0) Assert.That(a.Stir(), Does.Contain("stir the eggs")); }
        Keep(b, 90, 150, 120); b.Lid(true); Keep(b, 90, 150, 120);
        CraftDishServing s1 = CraftKitchenServe.ServePiece(stirred, CraftCookVessel.Pan, false, false, a);
        CraftDishServing s2 = CraftKitchenServe.ServePiece(flat, CraftCookVessel.Pan, false, false, b);
        Assert.That(s1.family, Is.EqualTo("scrambled eggs"), s1.dish.name);
        Assert.That(s1.dish.name, Does.Contain("scrambled eggs").IgnoreCase);
        Assert.That(s2.family, Is.EqualTo("omelette"), s2.dish.name);
        Assert.That(s2.dish.name, Does.StartWith("Omelette"));
        Assert.That(s1.dish.course, Is.EqualTo(CraftCourse.Main));
    }

    [Test]
    public void AnOmeletteLeftUncoveredSetsUnderneathButStaysRunnyOnTop()
    {
        CraftHearthWork w = Pan();
        Keep(w, 60, 150, 120);
        CraftCookPiece p = Egg(CraftCut.Beaten, 20, "egg", 3);
        w.Place(p);
        Keep(w, 180, 150, 120);
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
        Assert.That(s.dish.name, Does.StartWith("Runny omelette"));
        Assert.That(s.said, Does.Contain("not cooked enough to be safe"));
        List<CraftSense> cues = CraftSenses.Read(w, 0.5);
        Assert.That(cues.Exists(c => c.text.Contains("cover the pan, or turn it")), Is.True, string.Join(" / ", cues.ConvertAll(c => c.text)));
    }

    [Test]
    public void StirringRawEggIntoSetCurdsDoesNotMakeTheRawEggSafe()
    {
        // what survives a stir is the share of each layer's germs that survived there, not the mean of their logarithms
        CraftCookPiece p = Egg(CraftCut.Beaten, 20, "egg", 3);
        for (int i = 0; i < CraftCookPiece.Nodes; i++)
            p.kill[i] = i < 3 ? 12 : 0; // the layers on the iron sterilised, the rest raw
        CraftEggs.Stir(p);
        Assert.That(p.stirred, Is.EqualTo(1));
        Assert.That(p.GermsLeft, Is.GreaterThan(0.8), "four fifths of the egg is still raw: it is as good as raw");
        for (int i = 1; i < CraftCookPiece.Nodes; i++)
            Assert.That(p.kill[i], Is.EqualTo(p.kill[0]), "stirred, it is all one");
        for (int i = 0; i < CraftCookPiece.Nodes; i++)
            p.kill[i] = 12;
        CraftEggs.Stir(p);
        Assert.That(p.GermsLeft, Is.LessThan(0), "all of it cooked, all of it safe");
    }

    // seconds the stirred eggs spend soft and safe at once, served each second they could be
    private static int SoftAndSafe(CraftHearthWork w, int seconds)
    {
        CraftCookPiece p = Egg(CraftCut.Beaten, 20, "egg", 3);
        w.Place(p);
        int good = 0;
        for (int t = 1; t <= seconds; t++)
        {
            w.Advance(1);
            if (t % 10 == 0) w.Stir();
            if (p.stirred >= CraftEggs.Scrambled && CraftEggs.WhiteSet(p) && CraftEggs.MeanPeak(p) < 72 && p.GermsLeft <= 0) good++;
        }
        return good;
    }

    [Test]
    public void OverAGentleHeatScrambledEggsStaySoftAndSafeForMinutesOverAHighOneForSeconds()
    {
        var gentle = new CraftHearthWork(CraftCookVessel.Pan, 20);
        gentle.AddWood(); gentle.Hang(0.35); gentle.Advance(300);
        gentle.Season(G(CraftSeasonings.Dripping), 10, -1, 1.0, out _);
        CraftHearthWork hot = Pan();
        Keep(hot, 60, 150, 130);
        int slow = SoftAndSafe(gentle, 480), fast = SoftAndSafe(hot, 300);
        Assert.That(slow, Is.GreaterThanOrEqualTo(60), "a gentle heat gives the cook a minute or more");
        Assert.That(fast, Is.LessThan(25), "a hot pan races through soft curds in seconds");
    }

    [Test]
    public void ScrambledEggsCookedTooLongTurnRubberyAndTeachTheirLesson()
    {
        CraftHearthWork w = Pan();
        Keep(w, 60, 150, 120);
        CraftCookPiece p = Egg(CraftCut.Beaten, 20, "egg", 3);
        w.Place(p);
        for (int t = 1; t <= 240; t++) { Keep(w, 1, 150, 120); if (t % 10 == 0) w.Stir(); }
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
        Assert.That(s.dish.name, Does.Contain("Rubbery scrambled eggs"));
        Assert.That(s.review.lessons, Does.Contain("cook_rubbery_eggs"));
        Assert.That(s.review.feats, Does.Not.Contain("soft_scramble"));
    }

    // ------------------------------------------------------------------ poached
    [Test]
    public void AnEggPoachedThreeMinutesHasASetWhiteRoundARunnyYolkAndVinegarKeepsItNeat()
    {
        CraftHearthWork w = Pot(2);
        w.Season(G("vinegar"), 30, -1, 1.0, out _); // about a spoonful to a litre
        CraftCookPiece p = Egg(CraftCut.Cracked, 5);
        Assert.That(w.CanPlace(p, out string why), Is.True, why);
        w.Place(p);
        Hold(w, 180);
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pot, true, false, w);
        Assert.That(s.dish.name, Does.StartWith("Poached egg"));
        Assert.That(s.dish.method, Is.EqualTo(CraftDishMethod.Poached));
        Assert.That(s.dish.description, Does.Contain("vinegar keeping the white neat"));
        Assert.That(s.family, Is.EqualTo("poached egg"));
    }

    [Test]
    public void AnEggPoachedInAHardRollingBoilIsTornToRags()
    {
        CraftHearthWork w = Pot(2, 5, 0.1);
        CraftCookPiece p = Egg(CraftCut.Cracked, 5);
        w.Place(p);
        Hold(w, 180, 4);
        Assume.That(p.tumbled, Is.GreaterThanOrEqualTo(CraftEggs.Rags), "the pot boiled hard");
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pot, true, false, w);
        Assert.That(s.dish.name, Does.StartWith("Ragged poached egg"));
        Assert.That(s.dish.description, Does.Contain("rags"));
    }

    // ------------------------------------------------------------------ where an egg goes
    [Test]
    public void AnEggInItsShellIsBoiledAndNothingButAnEggIsCrackedOrBeaten()
    {
        var pan = new CraftHearthWork(CraftCookVessel.Pan, 20);
        var grill = new CraftHearthWork(CraftCookVessel.Grill, 20);
        var dryPot = new CraftHearthWork(CraftCookVessel.Pot, 20);
        Assert.That(pan.CanPlace(Egg(CraftCut.Whole), out string why), Is.False);
        Assert.That(why, Does.Contain("boiled"));
        Assert.That(grill.CanPlace(Egg(CraftCut.Cracked), out why), Is.False);
        Assert.That(why, Does.Contain("bars"));
        Assert.That(dryPot.CanPlace(Egg(CraftCut.Cracked), out why), Is.False);
        Assert.That(why, Does.Contain("dry pot"));
        Assert.That(pan.CanPlace(Egg(CraftCut.Slices), out why), Is.False);
        var steak = CraftCookPiece.Raw("deer_backstrap", "Backstrap", 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, "backstrap"), 0.3, CraftCut.Beaten, 5, 0.8);
        Assert.That(pan.CanPlace(steak, out why), Is.False);
        Assert.That(why, Does.Contain("Only an egg"));
        Assert.That(pan.CanPlace(Egg(CraftCut.Beaten), out why), Is.True, why);
        Assert.That(grill.Lid(true), Does.Contain("no lid"));
        Assert.That(CraftEggs.Mass("Duck egg"), Is.EqualTo(CraftEggs.DuckEgg));
        Assert.That(CraftEggs.Mass("goose egg"), Is.EqualTo(CraftEggs.GooseEgg));
        Assert.That(CraftEggs.Mass("Egg"), Is.EqualTo(CraftEggs.HenEgg));
    }

    // ------------------------------------------------------------------ milk
    [Test]
    public void MilkLeftOnTheHeatSkinsFrothsUpBoilsOverAndCatches()
    {
        CraftHearthWork w = MilkPot(1);
        Assert.That(w.milk, Is.EqualTo(1.0).Within(0.01));
        Assert.That(w.water, Is.EqualTo(CraftMilk.Water).Within(0.01), "milk is mostly water, and its water is the pot's");
        double before = 0;
        bool frothed = false;
        for (int s = 0; s < 1200 && !w.boiledOver; s++)
        {
            w.Advance(1);
            if (w.fire.fuel < 2) w.AddWood();
            if (w.events.Contains("The milk froths up the pot!")) frothed = true;
            if (!w.boiledOver) before = w.water;
        }
        Assert.That(w.boiledOver, Is.True, "milk left at the boil climbs the pot and runs over");
        Assert.That(frothed, Is.True, "it froths up first");
        Assert.That(w.skin, Is.GreaterThan(0.5), "left unstirred, a skin formed long before the boil");
        Assert.That(w.water, Is.LessThan(before * 0.9), "some of it ran over the rim");
        Assert.That(w.events, Does.Contain("The milk boils over and hisses on the fire!"));
        Hold(w, 120);
        Assert.That(w.scorch, Is.GreaterThan(0.05), "milk left unstirred catches on the bottom");
        CraftKitchenServe.PotReady(w, out string why);
        CraftCookReview r = CraftCookbook.ReviewPot(w, new CraftDishServing { dish = new CraftDish { form = CraftDishForm.Soup }, score = 0.5 }, 0);
        Assert.That(r.lessons, Does.Contain("cook_boil_over"));
    }

    [Test]
    public void StirringKnocksTheFrothBackAndSkimmingLiftsTheSkin()
    {
        CraftHearthWork w = MilkPot(1);
        w.froth = 0.6; w.skin = 0.8;
        Assert.That(w.Stir(), Does.Contain("froth"));
        Assert.That(w.froth, Is.LessThan(0.2));
        Assert.That(w.skin, Is.EqualTo(0));
        w.skin = 0.8;
        double milk = w.milk;
        Assert.That(w.Skim(), Does.Contain("skin"));
        Assert.That(w.skin, Is.EqualTo(0));
        Assert.That(w.milk, Is.LessThan(milk), "the skin is the milk's proteins and fat: lifting it takes a little of the milk");
    }

    [Test]
    public void HotMilkAndASplashOfVinegarCurdleIntoFreshCheese()
    {
        CraftHearthWork w = MilkPot(2);
        HeatStirred(w, 86);
        w.Season(G("vinegar"), 60, -1, 1.0, out _); // two tablespoons to a litre
        for (int s = 0; s < 120; s++) { w.Advance(1); if (s % 30 == 0) w.Stir(); }
        Assert.That(w.curdled, Is.GreaterThan(0.9));
        Assert.That(w.events, Does.Contain("White curds gather in the yellowish whey."));
        Assert.That(CraftKitchenServe.PotReady(w, out string why), Is.True, why);
        Assert.That(w.Drain(), Does.Contain("strain the curds"));
        Assert.That(w.water, Is.EqualTo(0));
        CraftDishServing s1 = CraftKitchenServe.ServePot(w);
        Assert.That(s1.dish.form, Is.EqualTo(CraftDishForm.Cheese));
        Assert.That(s1.dish.method, Is.EqualTo(CraftDishMethod.Curdled));
        Assert.That(s1.dish.name, Does.Contain("Fresh cheese"));
        Assert.That(s1.dish.name, Does.Not.Contain("vinegar"), "the acid that curdled it is how it was made, not a seasoning");
        // two litres of milk give some 260 g of fresh curds: two or three portions of a tenth of a kilogram
        Assert.That(s1.codes.Count, Is.InRange(2, 3));
        Assert.That(s1.dish.food, Is.GreaterThan(0f));
        Assert.That(s1.dish.course, Is.EqualTo(CraftCourse.Main));
        Assert.That(s1.review.feats, Does.Contain("cheesemaker"));
        Assert.That(s1.family, Is.EqualTo("fresh cheese"));
    }

    [Test]
    public void TooLittleAcidOnlyBeginsToCurdleTheMilkAndPouringItOffLosesIt()
    {
        CraftHearthWork w = MilkPot(2);
        HeatStirred(w, 86);
        w.Season(G("vinegar"), 10, -1, 1.0, out _);
        for (int s = 0; s < 120; s++) { w.Advance(1); if (s % 30 == 0) w.Stir(); }
        Assert.That(w.curdled, Is.LessThan(0.05));
        Assert.That(CraftKitchenServe.PotReady(w, out string why), Is.False);
        Assert.That(why, Does.Contain("curdles into fresh cheese"));
        Assert.That(w.Drain(), Does.Contain("of milk"));
        Assert.That(w.milk, Is.EqualTo(0), "un-curdled milk goes with the liquid poured off");
    }

    [Test]
    public void SaltWorkedIntoTheDrainedCurdsSeasonsTheCheeseAndGoatsMilkMakesGoatsCheese()
    {
        CraftHearthWork w = MilkPot(2, "goat_milk", "Goat milk");
        HeatStirred(w, 86);
        w.Season(G("vinegar"), 60, -1, 1.0, out _);
        for (int s = 0; s < 120; s++) { w.Advance(1); if (s % 30 == 0) w.Stir(); }
        w.Drain();
        Assert.That(w.DrainedCurds, Is.True);
        Assert.That(w.CanTaste(-1, out string why), Is.True, why);
        Assert.That(w.Taste(-1, 0.5), Does.Contain("You taste it"));
        Assert.That(w.Season(G(CraftSeasonings.Salt), 2.5, -1, 1.0, out double used), Does.Contain("into the curds"));
        Assert.That(used, Is.GreaterThan(0));
        CraftDishServing s1 = CraftKitchenServe.ServePot(w);
        Assert.That(s1.dish.name, Does.StartWith("Fresh goat's cheese"));
        Assert.That(s1.taste.fault, Is.Not.EqualTo(CraftTasteFault.Unsalted), s1.dish.description);
        Assert.That(s1.dish.ingredients, Does.Contain("goat_milk"));
    }

    [Test]
    public void MilkInAPotWithSomethingSourSplitsAndTeachesItsLesson()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.25);
        w.AddWater(1);
        w.Fill(CraftMilk.Id, 1000);
        w.Season(G(CraftMilk.Id), 1000, -1, 1.0, out _);
        var carrot = CraftCookPiece.Raw("carrot", "Carrot", 3, CraftFoodProfiles.ForProduce(CraftFoodKind.Root, "carrot"), 0.3, CraftCut.Diced, 15, 0.7);
        carrot.source = new CraftKitchenIngredient { itemId = "carrot", name = "Carrot", part = "carrot", food = 4, weight = 0.1, value = 0.5, lifeMinutes = 6000 };
        w.Place(carrot);
        w.Season(G("sourfruit"), 60, -1, 1.0, out _);
        for (int i = 0; i < 25; i++) { w.Advance(60); if (w.fire.fuel < 2) w.AddWood(); w.Stir(); }
        Assert.That(w.curdled, Is.GreaterThanOrEqualTo(CraftMilk.Split));
        Assert.That(CraftKitchenServe.PotReady(w, out string why), Is.True, why);
        CraftDishServing s = CraftKitchenServe.ServePot(w);
        Assert.That(s.dish.name, Does.StartWith("Curdled"), s.dish.name);
        Assert.That(s.review.lessons, Does.Contain("cook_curdled"));
        Assert.That(s.dish.form, Is.Not.EqualTo(CraftDishForm.Cheese));
    }

    [Test]
    public void GrainSimmeredInMilkIsAMilkPorridge()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.25);
        w.AddWater(1);
        w.Fill(CraftMilk.Id, 1000);
        w.Season(G(CraftMilk.Id), 1000, -1, 1.0, out _);
        var barley = CraftCookPiece.Raw("barley", "Barley", 4, CraftFoodProfiles.ForProduce(CraftFoodKind.Grain, "barley"), 0.5, CraftCut.Whole, 15, 0.7);
        barley.source = new CraftKitchenIngredient { itemId = "barley", name = "Barley", part = "barley", food = 6, weight = 0.125, value = 0.5, lifeMinutes = 60000 };
        w.Place(barley);
        for (int i = 0; i < 80; i++) { w.Advance(60); if (w.fire.fuel < 2) w.AddWood(); if (w.water < 0.8) w.AddWater(0.5); w.Stir(); }
        Assert.That(CraftKitchenServe.PotReady(w, out string why), Is.True, why);
        CraftDishServing s = CraftKitchenServe.ServePot(w);
        Assert.That(s.dish.form, Is.EqualTo(CraftDishForm.Porridge), s.dish.name);
        Assert.That(s.dish.name, Does.Contain("milk"), s.dish.name);
        Assert.That(s.family, Does.Contain("milk"));
        Assert.That(s.dish.ingredients, Does.Contain("barley"));
    }

    // ------------------------------------------------------------------ what the cook sees, and what travels
    [Test]
    public void APractisedCookIsWarnedAsTheMilkFrothsAndWhenAnEggIsStillClearOnTop()
    {
        CraftHearthWork w = MilkPot(1);
        w.froth = 0.5;
        List<CraftSense> cues = CraftSenses.Read(w, 0.5);
        CraftSense froth = cues.Find(c => c.text.Contains("froths up"));
        Assert.That(froth, Is.Not.Null);
        Assert.That(froth.urgency, Is.EqualTo(2), "act now");
        Assert.That(froth.text, Does.Contain("stir it"));

        CraftHearthWork pan = Pan();
        Keep(pan, 60);
        pan.Place(Egg(CraftCut.Cracked, 20));
        Keep(pan, 120);
        cues = CraftSenses.Read(pan, 0.5);
        Assert.That(cues.Exists(c => c.text.Contains("cover the pan, or turn it")), Is.True, string.Join(" / ", cues.ConvertAll(c => c.text)));
        cues = CraftSenses.Read(pan, 0.0);
        Assert.That(cues.Exists(c => c.text.Contains("cover the pan")), Is.False, "a novice sees it, but not what to do about it");
    }

    [Test]
    public void TheScreenShowsTheMilkAndItsCurdsAndACheeseKeepsItsFormOnTheWire()
    {
        CraftHearthWork w = MilkPot(2);
        HeatStirred(w, 86);
        w.Season(G("vinegar"), 60, -1, 1.0, out _);
        for (int s = 0; s < 120; s++) { w.Advance(1); if (s % 30 == 0) w.Stir(); }
        CraftKitchenView v = CraftKitchenView.Of(w, true, "", 1, 0.5);
        Assert.That(v.milk, Is.InRange(15, 18), "about 1.8 litres of the pot's water is milk's");
        Assert.That(v.curdled, Is.True);
        Assert.That(CraftKitchenView.TryDecode(v.Encode(), out CraftKitchenView back), Is.True);
        Assert.That(back.milk, Is.EqualTo(v.milk));
        Assert.That(back.curdled, Is.True);

        CraftDishServing s1 = CraftKitchenServe.ServePot(w);
        Assert.That(CraftDish.TryDecode(s1.dish.Encode(), out CraftDish d), Is.True);
        Assert.That(d.form, Is.EqualTo(CraftDishForm.Cheese));
        Assert.That(d.method, Is.EqualTo(CraftDishMethod.Curdled));
        Assert.That(d.name, Is.EqualTo(s1.dish.name));
    }
}
#endif
