#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// The kitchen's rules (pure C#): the heat in a piece, the hearth, the dishes named by what the heat did, the sausage bench and
/// the screen's text. The expected values are the physics' own (no piece gets hotter than the boil while it is wet; a pot of water
/// holds at the boil) and the usual kitchen times the tuning values were set to (a steak in minutes, a whole potato in half an hour,
/// a shank in hours).
/// </summary>
public class CraftKitchenTests
{
    private static CraftCookPiece Steak(double kg = 0.3, string cut = "backstrap", double start = 5)
    {
        var p = CraftCookPiece.Raw("deer_backstrap", "Backstrap", 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, cut), kg, CraftCut.Slices, start, 0.8);
        p.source = new CraftKitchenIngredient { itemId = "deer_backstrap", name = "Backstrap", meat = "venison", part = "backstrap", food = 30, weight = kg, value = 4, lifeMinutes = 600 };
        p.source.codes.Add(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, HarvestItemCode.Steps));
        return p;
    }

    /// <summary>A pan heated and held near 200-225 °C by raising or lowering it, as a cook does.</summary>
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

    // ------------------------------------------------------------------ the heat in a piece
    [Test]
    public void APieceInWarmWaterWarmsTowardIt()
    {
        CraftCookPiece p = Steak();
        var bath = new CraftCookPiece.Face { h = 300, medium = 60, submerged = true };
        for (int i = 0; i < 3600; i++)
            p.Step(1, bath, bath);
        Assert.That(p.CoreNow, Is.InRange(58, 60.01));
        Assert.That(p.CoreNow, Is.LessThanOrEqualTo(p.MeanNow + 1e-6));
    }

    [Test]
    public void AWetPieceInDryHotAirStaysCoolerThanTheAirWhileItSteams()
    {
        // evaporation holds a wet face near the wet-bulb heat of the air (about 27 °C for dry air at 60 °C)
        CraftCookPiece p = Steak();
        for (int i = 0; i < 3600; i++)
            p.Step(1, CraftCookPiece.Face.Air(60, 20), CraftCookPiece.Face.Air(60, 20));
        Assert.That(p.CoreNow, Is.InRange(20, 45));
        Assert.That(p.evaporated, Is.GreaterThan(0));
    }

    [Test]
    public void NoLayerOfWetFleshGetsHotterThanTheBoilWhileItHasWater()
    {
        CraftCookPiece p = Steak(0.6, "haunch");
        var water = new CraftCookPiece.Face { h = 800, medium = 100, submerged = true };
        for (int i = 0; i < 7200; i++)
            p.Step(1, water, water);
        for (int i = 0; i < CraftCookPiece.Nodes; i++)
            Assert.That(p.t[i], Is.LessThanOrEqualTo(100.0001), $"layer {i}");
        Assert.That(p.CoreNow, Is.GreaterThan(99));
    }

    [Test]
    public void TheHeatThatGoesInIsTheHeatThePieceHolds()
    {
        // under water below the boil nothing boils off: what the faces took is all in the piece
        CraftCookPiece p = Steak(0.3, "haunch", 10);
        double before = p.MeanNow;
        var water = new CraftCookPiece.Face { h = 500, medium = 80, submerged = true };
        double joules = 0;
        for (int i = 0; i < 600; i++)
            joules += p.Step(1, water, water);
        double held = (p.MeanNow - before) * p.mass * p.food.heatCapacity;
        Assert.That(joules, Is.EqualTo(held).Within(held * 0.03));
    }

    [Test]
    public void ASteakInAHotPanBrownsAndCooksInMinutes()
    {
        CraftHearthWork w = HotPan();
        CraftCookPiece p = Steak();
        Assert.That(w.CanPlace(p, out string why), Is.True, why);
        w.Place(p);
        for (int i = 0; i < 6; i++)
        {
            Keep(w, 90);
            w.Flip(0);
        }
        Assert.That(p.CorePeak, Is.InRange(35, 60), "core after 9 min");
        Assert.That(p.brownA, Is.GreaterThan(0.55), "the first face is browned");
        Assert.That(p.brownB, Is.GreaterThan(0.55), "the second face is browned");
        Assert.That(p.Char, Is.LessThan(1.0), "not burnt black");
        Assert.That(p.GermsLeft, Is.LessThan(0), "its faces are safe");
        w.Rest(0);
        w.Advance(180);
        Assert.That(p.CorePeak, Is.GreaterThan(45), "it goes on cooking while it rests");
    }

    [Test]
    public void APanThatIsNotHotGreysTheMeatInsteadOfBrowningIt()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pan, 20);
        w.AddWood();
        w.Hang(0.45);
        w.Advance(120);
        Assert.That(w.panT, Is.LessThan(110));
        CraftCookPiece p = Steak();
        w.Place(p);
        w.Advance(300);
        Assert.That(p.brownA, Is.LessThan(0.15));
    }

    [Test]
    public void AWetFaceUnderWaterHardlyBrowns()
    {
        CraftCookPiece p = Steak(1.0, "shank");
        var water = new CraftCookPiece.Face { h = 800, medium = 100, submerged = true };
        for (int i = 0; i < 3 * 3600; i++)
            p.Step(1, water, water);
        Assert.That(p.Brown, Is.LessThan(0.15));
    }

    [Test]
    public void AShankBraisedForHoursFallsApartAndASteakDoesNot()
    {
        CraftCookPiece shank = CraftCookPiece.Raw("s", "Shank", 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, "shank"), 1.0, CraftCut.Diced, 5, 0.8);
        var simmer = new CraftCookPiece.Face { h = 500, medium = 98, submerged = true };
        for (int i = 0; i < 3 * 3600; i++)
            shank.Step(1, simmer, simmer);
        Assert.That(CraftCooking.FleshTexture(shank.Toughness, shank.food.collagen, shank.CollagenLeft), Is.EqualTo(CraftTexture.FallingApart));
        CraftCookPiece quick = CraftCookPiece.Raw("s", "Shank", 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, "shank"), 1.0, CraftCut.Diced, 5, 0.8);
        for (int i = 0; i < 20 * 60; i++)
            quick.Step(1, simmer, simmer);
        Assert.That(quick.Toughness, Is.GreaterThan(3.2), "twenty minutes leaves a shank tough");
    }

    [Test]
    public void AWholePotatoBoilsSoftInAboutHalfAnHour()
    {
        CraftCookPiece p = CraftCookPiece.Raw("p", "Potato", 1, CraftFoodProfiles.ForProduce(CraftFoodKind.Root, "potato"), 0.15, CraftCut.Whole, 15, 0.8);
        var boil = new CraftCookPiece.Face { h = 800, medium = 100, submerged = true };
        for (int i = 0; i < 15 * 60; i++)
            p.Step(1, boil, boil);
        Assert.That(p.FirmCentre, Is.GreaterThan(0.6), "hard in the middle after 15 minutes");
        for (int i = 0; i < 25 * 60; i++)
            p.Step(1, boil, boil);
        Assert.That(p.FirmCentre, Is.LessThan(0.3), "soft after 40 minutes");
    }

    [Test]
    public void GermsDieFasterTheHotterAndTheUsdaTimesAgree()
    {
        // 12 minutes at 60 °C and 72 s at 65.6 °C both give the 7 log kill the table is built on
        double at60 = CraftCooking.GermKillRate(60, false) * 12 * 60;
        double at656 = CraftCooking.GermKillRate(65.6, false) * 72;
        Assert.That(at60, Is.EqualTo(7).Within(0.05));
        Assert.That(at656, Is.EqualTo(7).Within(0.35));
        Assert.That(CraftCooking.GermKillRate(50, false), Is.LessThan(CraftCooking.GermKillRate(55, false)));
        Assert.That(CraftCooking.GermKillRate(60, true), Is.LessThan(CraftCooking.GermKillRate(60, false)), "poultry takes longer");
    }

    [Test]
    public void RareCarrierFleshKeepsItsTrichinaeAndWellDoneDoesNot()
    {
        var pork = CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, "loin");
        pork.parasites = true;
        CraftCookPiece rare = CraftCookPiece.Raw("p", "Loin", 1, pork, 0.3, CraftCut.Slices, 5, 0.8);
        var warm = new CraftCookPiece.Face { h = 500, medium = 50, submerged = true };
        for (int i = 0; i < 3600; i++) rare.Step(1, warm, warm);
        Assert.That(rare.TrichinaeAlive, Is.True);
        CraftCookPiece done = CraftCookPiece.Raw("p", "Loin", 1, pork, 0.3, CraftCut.Slices, 5, 0.8);
        var hot = new CraftCookPiece.Face { h = 500, medium = 72, submerged = true };
        for (int i = 0; i < 3600; i++) done.Step(1, hot, hot);
        Assert.That(done.TrichinaeAlive, Is.False);
    }

    // ------------------------------------------------------------------ the hearth
    [Test]
    public void APotOfWaterComesToTheBoilAndHoldsThere()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood();
        w.AddWood();
        w.Hang(0.12);
        w.AddWater(3);
        w.Advance(40 * 60);
        Assert.That(w.Boiling, Is.True);
        Assert.That(w.potT, Is.LessThanOrEqualTo(100.0001));
        Assert.That(w.events, Does.Contain("The water comes to the boil."));
        Assert.That(w.water, Is.LessThan(3));
    }

    [Test]
    public void APotLeftToBoilDryScorches()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.08);
        w.AddWater(0.3);
        var potato = CraftCookPiece.Raw("p", "Potato", 1, CraftFoodProfiles.ForProduce(CraftFoodKind.Root, "potato"), 0.2, CraftCut.Diced, 15, 0.8);
        w.Place(potato);
        for (int i = 0; i < 60 && w.water > 0.05; i++) { w.Advance(60); if (w.fire.fuel < 2) w.AddWood(); }
        Assert.That(w.water, Is.LessThanOrEqualTo(0.05));
        Assert.That(w.events, Does.Contain("The pot has boiled dry!"));
        for (int i = 0; i < 20; i++) { w.Advance(60); if (w.fire.fuel < 2) w.AddWood(); }
        Assert.That(w.scorch, Is.GreaterThan(0));
    }

    [Test]
    public void TheHearthRefusesWhatDoesNotBelongOnIt()
    {
        var pan = new CraftHearthWork(CraftCookVessel.Pan, 20);
        var bone = CraftCookPiece.Raw("b", "Bones", 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Bone, "bones"), 1, CraftCut.Whole, 10, 0.6);
        Assert.That(pan.CanPlace(bone, out string why), Is.False);
        Assert.That(why, Does.Contain("pot"));
        var grain = CraftCookPiece.Raw("w", "Wheat", 1, CraftFoodProfiles.ForProduce(CraftFoodKind.Grain, "wheat"), 0.5, CraftCut.Whole, 10, 0.6);
        Assert.That(pan.CanPlace(grain, out _), Is.False);
        // the pan holds what lies flat in it
        for (int i = 0; i < 20; i++)
        {
            CraftCookPiece s = Steak();
            if (!pan.CanPlace(s, out why)) break;
            pan.Place(s);
        }
        Assert.That(pan.Covered, Is.LessThanOrEqualTo(CraftHearthWork.PanArea * 1.05 + 1e-9));
        Assert.That(why, Does.Contain("full"));
    }

    [Test]
    public void AWaterDropTellsHowHotThePanIs()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pan, 20);
        Assert.That(w.WaterDrop(), Does.Contain("sits"));
        w.panT = 220;
        Assert.That(w.WaterDrop(), Does.Contain("skitters"));
    }

    [Test]
    public void PokingTellsANoviceLessThanAPractisedCook()
    {
        CraftHearthWork w = HotPan();
        CraftCookPiece p = Steak();
        w.Place(p);
        for (int i = 0; i < 4; i++) { Keep(w, 90); w.Flip(0); }
        var novice = new HashSet<string>();
        var practised = new HashSet<string>();
        for (double core = 30; core <= 75; core += 1)
        {
            for (int i = 0; i < CraftCookPiece.Nodes; i++) p.peak[i] = Math.Max(core, i == CraftCookPiece.Nodes / 2 ? core : core + 10);
            novice.Add(w.Poke(0, 0.1));
            practised.Add(w.Poke(0, 1.0));
        }
        Assert.That(practised.Count, Is.GreaterThan(novice.Count));
    }

    // ------------------------------------------------------------------ dishes
    [Test]
    public void ASteakIsNamedByWhatTheHeatDid()
    {
        CraftHearthWork w = HotPan();
        CraftCookPiece p = Steak();
        w.Place(p);
        for (int i = 0; i < 5; i++) { Keep(w, 90); w.Flip(0); }
        Assert.That(CraftKitchenServe.Ready(p, out string why), Is.True, why);
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false);
        Assert.That(s.dish.name, Does.EndWith("pan-fried venison backstrap"));
        Assert.That(s.dish.form, Is.EqualTo(CraftDishForm.Piece));
        Assert.That(s.codes.Count, Is.EqualTo(1));
        Assert.That(s.dish.food, Is.GreaterThan(30f), "cooked food sates more");
        Assert.That(s.dish.weight, Is.LessThan(0.3f), "it lost juice");
        Assert.That(CraftDish.IsId(s.dish.Id), Is.True);
    }

    [Test]
    public void AThickPieceBrownedOnlyOutsideIsSearedRaw()
    {
        CraftHearthWork w = HotPan();
        CraftCookPiece p = Steak(0.8, "haunch", 3);
        CraftCookPiece whole = CraftCookPiece.Raw(p.itemId, p.name, 1, p.food, 0.8, CraftCut.Whole, 3, 0.8);
        whole.source = p.source;
        w.Place(whole);
        Keep(w, 120);
        w.Flip(0);
        Keep(w, 120);
        Assume.That(whole.CorePeak, Is.LessThan(40), "still raw in the middle");
        Assert.That(whole.Brown, Is.GreaterThanOrEqualTo(0.15), "browned outside");
        CraftDishServing s = CraftKitchenServe.ServePiece(whole, CraftCookVessel.Pan, false, false);
        Assert.That(s.dish.name, Does.StartWith("Seared raw venison"));
        Assert.That(s.dish.name, Does.Not.Contain("pan-fried"), "one word for how it was cooked");
        Assert.That(s.dish.method, Is.EqualTo(CraftDishMethod.Seared));
    }

    [Test]
    public void TwoSteaksCookedAlikeAreTheSameDish()
    {
        CraftDish Cook()
        {
            CraftHearthWork w = HotPan();
            CraftCookPiece p = Steak();
            w.Place(p);
            for (int i = 0; i < 5; i++) { Keep(w, 90); w.Flip(0); }
            return CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false).dish;
        }
        Assert.That(Cook().Id, Is.EqualTo(Cook().Id));
    }

    [Test]
    public void ARawPieceIsNotReadyToServe()
    {
        CraftCookPiece p = Steak();
        Assert.That(CraftKitchenServe.Ready(p, out string why), Is.False);
        Assert.That(why, Does.Contain("cook it first"));
    }

    [Test]
    public void UndercookedFleshComesOutSoiledAndPoisonStaysWhateverTheHeat()
    {
        CraftCookPiece p = Steak();
        p.source.codes[0] = HarvestItemCode.EncodeAged(0.8, HarvestMarks.Poisoned, HarvestItemCode.Steps);
        var warm = new CraftCookPiece.Face { h = 300, medium = 45, submerged = true };
        for (int i = 0; i < 600; i++) p.Step(1, warm, warm);
        Assert.That(p.GermsLeft, Is.GreaterThan(0));
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pot, true, false);
        Assert.That(HarvestItemCode.TryDecode(s.codes[0], out _, out HarvestMarks m), Is.True);
        Assert.That((m & HarvestMarks.Contaminated) != 0, Is.True, "germs lived");
        Assert.That((m & HarvestMarks.Poisoned) != 0, Is.True, "poison stays");
    }

    [Test]
    public void ABetterCookedCopyIsWorthMore()
    {
        int good = CraftKitchenServe.CopyCode(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, 60), 0.9, false, false);
        int poor = CraftKitchenServe.CopyCode(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, 60), 0.2, false, false);
        Assert.That(HarvestItemCode.QualityOf(good), Is.GreaterThan(HarvestItemCode.QualityOf(poor)));
    }

    [Test]
    public void APotOfMeatAndVegetablesIsAStewInBowls()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.25);
        w.AddWater(1.5);
        CraftCookPiece meat = Steak(1.0, "shank");
        meat.cut = CraftCut.Diced;
        var potato = CraftCookPiece.Raw("potato", "Potato", 3, CraftFoodProfiles.ForProduce(CraftFoodKind.Root, "potato"), 0.45, CraftCut.Diced, 15, 0.7);
        potato.source = new CraftKitchenIngredient { itemId = "potato", name = "Potato", part = "potato", food = 8, weight = 0.15, value = 1, lifeMinutes = 6000 };
        w.Place(meat);
        w.Place(potato);
        for (int i = 0; i < 24; i++) { w.Advance(300); if (w.fire.fuel < 2) w.AddWood(); if (w.water < 0.8) w.AddWater(0.5); w.Stir(); }
        Assert.That(CraftKitchenServe.PotReady(w, out string why), Is.True, why);
        CraftDishServing s = CraftKitchenServe.ServePot(w);
        Assert.That(s.dish.name, Does.StartWith("Venison stew with potato"));
        Assert.That(s.dish.form, Is.EqualTo(CraftDishForm.Stew));
        Assert.That(s.codes.Count, Is.GreaterThan(2));
        Assert.That(s.dish.drink, Is.GreaterThan(0f));
    }

    [Test]
    public void GrainSimmeredUntilItSoaksIsAPorridgeNamedByItsGrain()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.25);
        w.AddWater(2);
        var barley = CraftCookPiece.Raw("barley", "Barley", 4, CraftFoodProfiles.ForProduce(CraftFoodKind.Grain, "barley"), 0.5, CraftCut.Whole, 15, 0.7);
        barley.source = new CraftKitchenIngredient { itemId = "barley", name = "Barley", part = "barley", food = 6, weight = 0.125, value = 0.5, lifeMinutes = 60000 };
        w.Place(barley);
        // a thick pot is stirred often (it catches on the bottom when left longer than CraftHearthWork.StirEvery)
        for (int i = 0; i < 80; i++) { w.Advance(60); if (w.fire.fuel < 2) w.AddWood(); if (w.water < 0.8) w.AddWater(0.5); w.Stir(); }
        Assert.That(CraftKitchenServe.PotReady(w, out string why), Is.True, why);
        CraftDishServing s = CraftKitchenServe.ServePot(w);
        Assert.That(s.dish.form, Is.EqualTo(CraftDishForm.Porridge), s.dish.name);
        Assert.That(s.dish.name, Does.StartWith("Barley porridge"), "named by the grain that went in, not a fixed word");
    }

    [Test]
    public void BonesSimmeredLongMakeARichBroth()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.3);
        w.AddWater(2);
        w.Lid(true);
        var bones = CraftCookPiece.Raw("deer_bones", "Bones", 2, CraftFoodProfiles.ForFlesh(CraftFoodKind.Bone, "bones"), 2.0, CraftCut.Whole, 10, 0.7);
        bones.source = new CraftKitchenIngredient { itemId = "deer_bones", name = "Bones", meat = "venison", part = "bones", food = 2, weight = 1, value = 1, lifeMinutes = 3000 };
        w.Place(bones);
        for (int i = 0; i < 6 * 12; i++) { w.Advance(300); if (w.fire.fuel < 2) w.AddWood(); if (w.water < 1.2) w.AddWater(0.5); }
        CraftDishServing s = CraftKitchenServe.ServePot(w);
        Assert.That(s.dish.form, Is.EqualTo(CraftDishForm.Broth));
        Assert.That(s.dish.name, Does.Contain("venison bone broth"));
        Assert.That(w.gelatin, Is.GreaterThan(0));
    }

    [Test]
    public void FatRendersIntoThePanAndIsPouredOffByTheJar()
    {
        CraftHearthWork w = HotPan();
        var fat = CraftCookPiece.Raw("pig_lard", "Lard", 2, CraftFoodProfiles.ForFlesh(CraftFoodKind.Fat, "lard"), 0.6, CraftCut.Diced, 10, 0.7);
        fat.source = new CraftKitchenIngredient { itemId = "pig_lard", name = "Lard", meat = "pork", part = "lard", food = 40, weight = 0.3, value = 2, lifeMinutes = 2000 };
        w.Place(fat);
        for (int i = 0; i < 40; i++) Keep(w, 60);
        Assert.That(w.panFat, Is.GreaterThan(0.1));
        Assert.That(CraftKitchenServe.FatReady(w, out string why), Is.True, why);
        CraftDishServing s = CraftKitchenServe.ServeFat(w);
        Assert.That(s.dish.name, Does.Contain("rendered lard"));
        Assert.That(s.dish.shelfMinutes, Is.GreaterThan(2000f * 10));
        CraftKitchenServe.PourOff(w);
        Assert.That(w.panFat, Is.EqualTo(0));
        CraftDishServing crack = CraftKitchenServe.ServePiece(fat, CraftCookVessel.Pan, false, false);
        Assert.That(crack.dish.form, Is.EqualTo(CraftDishForm.Cracklings));
        // the jars and the cracklings together sate no more than the lard cooked whole would have (the fat's food is counted once)
        double raw = fat.source.food * fat.count * CraftKitchenServe.CookedFood;
        double jars = s.codes.Count * s.dish.food, both = jars + crack.dish.food * crack.codes.Count;
        Assert.That(both, Is.LessThanOrEqualTo(raw + 0.3 * s.dish.food), $"jars {jars:0.0} + cracklings {crack.dish.food * crack.codes.Count:0.0} against {raw:0.0}");
        Assert.That(crack.dish.food * crack.codes.Count, Is.LessThan(raw * 0.6), "most of lard's food ran out with its fat");
        Assert.That(CraftKitchenServe.FatRichness(fat.food), Is.InRange(1.0, 1.4), "pure fat against lard tissue, weight for weight");
    }

    // ------------------------------------------------------------------ the dish text
    [Test]
    public void ADishTextRoundTripsAndOnlyCanonicalTextIsAccepted()
    {
        var d = new CraftDish { form = CraftDishForm.Stew, method = CraftDishMethod.Stewed, name = "Venison stew | with, 100% love", description = "A stew.\nGood.", icon = "deer_haunch", food = 42.123f, drink = 12, weight = 0.4f, value = 3.456f, shelfMinutes = 1500.4f, meat = "Venison" };
        d.ingredients.Add("potato");
        d.ingredients.Add("deer_haunch");
        d.ingredients.Add("potato");
        d.Normalise();
        string text = d.Encode();
        Assert.That(CraftDish.TryDecode(text, out CraftDish back), Is.True);
        Assert.That(back.Encode(), Is.EqualTo(text));
        Assert.That(back.name, Is.EqualTo("Venison stew | with, 100% love"));
        Assert.That(back.ingredients, Is.EqualTo(new[] { "deer_haunch", "potato" }));
        Assert.That(CraftDish.Matches(d.Id, text), Is.True);
        Assert.That(CraftDish.TryDecode(text.Replace("|42.1|", "|42.10|"), out _), Is.False, "a number not in its canonical form");
        Assert.That(CraftDish.TryDecode(text + ",aaa", out _), Is.False, "ingredients out of order");
        Assert.That(CraftDish.TryDecode(text + ",potato", out _), Is.False, "an ingredient twice");
        Assert.That(CraftDish.TryDecode(text.Replace("%7C", "%7c"), out _), Is.False, "lowercase escape");
        Assert.That(CraftDish.TryDecode(new string('x', CraftDish.MaxChars + 1), out _), Is.False);
    }

    [Test]
    public void HostileDishTextsAreRefused()
    {
        var rng = new Random(7);
        var d = new CraftDish { name = "Boiled potato", icon = "potato", food = 10, weight = 0.15f, value = 1 };
        d.ingredients.Add("potato");
        d.Normalise();
        string good = d.Encode();
        for (int n = 0; n < 2000; n++)
        {
            char[] c = good.ToCharArray();
            int at = rng.Next(c.Length);
            c[at] = (char)rng.Next(0, 128);
            string bad = new string(c);
            if (bad == good) continue;
            if (CraftDish.TryDecode(bad, out CraftDish back))
                Assert.That(back.Encode(), Is.EqualTo(bad), "whatever is accepted is canonical");
        }
    }

    // ------------------------------------------------------------------ sausages
    private static CraftSausageWork Batch(double lean = 1.6, double fat = 0.4)
    {
        var s = new CraftSausageWork { temperature = 12, ambient = 20, casings = 1 };
        var meat = new CraftKitchenIngredient { itemId = "pig_shoulder", name = "Shoulder", meat = "pork", part = "shoulder", food = 30, weight = 0.8, value = 3, lifeMinutes = 600, carrier = true };
        for (int i = 0; i < 2; i++) meat.codes.Add(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, 60));
        s.parts.Add(new CraftSausageInput { source = meat, part = CraftSausagePart.Lean, count = 2, mass = lean });
        var lard = new CraftKitchenIngredient { itemId = "pig_lard", name = "Lard", meat = "pork", part = "lard", food = 40, weight = 0.4, value = 2, lifeMinutes = 2000 };
        lard.codes.Add(HarvestItemCode.EncodeAged(0.7, HarvestMarks.None, 60));
        s.parts.Add(new CraftSausageInput { source = lard, part = CraftSausagePart.Fat, count = 1, mass = fat });
        s.casing = new CraftKitchenIngredient { itemId = "pig_intestines", name = "Intestines" };
        return s;
    }

    [Test]
    public void ACarefulCookMakesABetterSausageThanACarelessOne()
    {
        CraftSausageWork good = Batch();
        Assert.That(good.CanBegin(out string why), Is.True, why);
        good.Begin();
        good.Chill(20);
        good.Grind(CraftGrindPlate.Coarse, 0.2);
        good.Chill(10);
        good.Salt(1.8);
        good.Mix(20);
        good.Stuff(0.65);
        good.Link(0.12);
        Assert.That(good.CanFinish(out why), Is.True, why);
        CraftDishServing gs = good.Finish();

        CraftSausageWork bad = Batch();
        bad.Begin();
        bad.temperature = 18;
        bad.Grind(CraftGrindPlate.Fine, 1);
        bad.Grind(CraftGrindPlate.Fine, 1);
        bad.Mix(10);
        bad.Stuff(0.2);
        bad.Link(0.12);
        CraftDishServing bs = bad.Finish();

        Assert.That(gs.score, Is.GreaterThan(bs.score + 0.25));
        Assert.That(gs.dish.name, Is.EqualTo("Fresh pork sausage"));
        Assert.That(bs.dish.name, Does.Contain("greasy"));
        Assert.That(gs.dish.parasites, Is.True, "pork may carry trichinae until it is cooked");
        Assert.That(gs.codes.Count, Is.EqualTo(good.links));
        Assert.That(good.links, Is.EqualTo(16));
    }

    [Test]
    public void SaltIsWhatMakesTheMeatBind()
    {
        CraftSausageWork none = Batch();
        none.Begin();
        none.Chill(20);
        none.Grind(CraftGrindPlate.Coarse, 0.2);
        none.Mix(40);
        CraftSausageWork salted = Batch();
        salted.Begin();
        salted.Chill(20);
        salted.Grind(CraftGrindPlate.Coarse, 0.2);
        salted.Salt(2);
        salted.Mix(40);
        Assert.That(salted.bind, Is.GreaterThan(none.bind + 0.4));
    }

    [Test]
    public void StuffingTooTightBurstsAndTheCasingsHoldOnlySoMuch()
    {
        CraftSausageWork s = Batch(6, 2);
        s.Begin();
        s.Grind(CraftGrindPlate.Coarse, 0.2);
        s.Stuff(1.0);
        Assert.That(s.burstKg, Is.GreaterThan(0));
        Assert.That(s.stuffed + s.burstKg, Is.LessThanOrEqualTo(CraftSausageWork.CasingKg + 1e-9));
    }

    [Test]
    public void ASausageCookedThroughIsSafeAndOneThatIsNotIsNot()
    {
        CraftHearthWork w = HotPan();
        var prof = CraftFoodProfiles.ForSausage(false, 0.25, true);
        var src = new CraftKitchenIngredient { itemId = "dish:x", name = "Fresh pork sausage", meat = "pork", food = 10, weight = 0.12, value = 2, lifeMinutes = 900, carrier = true };
        var raw = CraftCookPiece.Raw("dish:x", "Fresh pork sausage", 1, prof, 0.12, CraftCut.Link, 5, 0.7);
        raw.source = src;
        w.Place(raw);
        Keep(w, 40);
        Assert.That(raw.TrichinaeAlive || raw.GermsLeft > 0, Is.True, "forty seconds is not enough");
        for (int i = 0; i < 16; i++) { Keep(w, 60); w.Flip(0); }
        Assert.That(raw.GermsLeft, Is.LessThan(0));
        Assert.That(raw.TrichinaeAlive, Is.False);
        CraftDishServing s = CraftKitchenServe.ServePiece(raw, CraftCookVessel.Pan, false, false);
        Assert.That(s.dish.name, Does.Contain("pork sausage"));
        Assert.That(s.dish.parasites, Is.False);
    }

    // ------------------------------------------------------------------ the screen
    [Test]
    public void TheScreenShowsWhatCanBeSeenAndRoundTrips()
    {
        CraftHearthWork w = HotPan();
        CraftCookPiece p = Steak();
        p.name = "Back|strap %";
        w.Place(p);
        Keep(w, 60);
        CraftKitchenView v = CraftKitchenView.Of(w, false, "You turn it.", 20);
        Assert.That(v.vesselT, Is.EqualTo(-1000), "no thermometer: no numbers");
        Assert.That(v.pieces[0].core, Is.EqualTo(-1000));
        string text = v.Encode();
        Assert.That(CraftKitchenView.TryDecode(text, out CraftKitchenView back), Is.True);
        Assert.That(back.Encode(), Is.EqualTo(text));
        Assert.That(back.pieces[0].name, Is.EqualTo("Back|strap %"));
        CraftKitchenView t = CraftKitchenView.Of(w, true, "", 20);
        Assert.That(t.vesselT, Is.GreaterThan(100));
        Assert.That(CraftKitchenView.TryDecode(text.Replace("k" + CraftKitchenView.Version + "|", "k" + (CraftKitchenView.Version + 1) + "|"), out _), Is.False, "a screen from another version is refused");
        Assert.That(CraftKitchenView.TryDecode(text + "|1", out _), Is.False);
    }

    // ------------------------------------------------------------------ what goes on the fire
    private static bool FromHarvest(string anatomy, string material, bool casing, out CraftKitchenIngredient ing, out CraftFoodProfile profile, out string why, bool kept = false)
    {
        HarvestAnatomyData a = HarvestDefaults.Anatomy(anatomy);
        Assert.That(a, Is.Not.Null, anatomy);
        HarvestMaterial m = a.Material(material);
        Assert.That(m, Is.Not.Null, $"{anatomy}/{material}");
        ing = new CraftKitchenIngredient { itemId = anatomy + "_" + material, name = m.displayName };
        return CraftFoodProfiles.ForHarvest(m, a.id, a.displayName, m.displayName, kept, casing, ing, out profile, out why);
    }

    [Test]
    public void TheKitchenTakesWhatTheHarvestDatabaseCallsFoodAndBonesForBroth()
    {
        Assert.That(FromHarvest("bear", "haunch", false, out CraftKitchenIngredient ing, out CraftFoodProfile p, out string why), Is.True, why);
        Assert.That(p.kind, Is.EqualTo(CraftFoodKind.Meat));
        Assert.That(ing.meat, Is.EqualTo("bear"));
        Assert.That(ing.carrier && p.parasites, Is.True, "bear flesh carries trichinae");
        Assert.That(FromHarvest("deer", "liver", false, out ing, out p, out why), Is.True, why);
        Assert.That(p.kind, Is.EqualTo(CraftFoodKind.Organ));
        Assert.That(ing.meat, Is.EqualTo("venison"));
        Assert.That(ing.carrier, Is.False);
        // blood is not eaten raw, but the database uses it as food: black pudding, a blood sausage
        Assert.That(FromHarvest("bear", "blood", false, out ing, out p, out why), Is.True, why);
        Assert.That(p.kind, Is.EqualTo(CraftFoodKind.Blood));
        Assert.That(ing.food, Is.EqualTo(HarvestDefaults.Anatomy("bear").Material("blood").foodValue).Within(1e-9), "a vial stills the hunger the database gives a piece");
        Assert.That(ing.carrier, Is.False, "trichinae live in the muscle, not the blood");
        Assert.That(FromHarvest("bear", "suet", false, out _, out p, out why), Is.True, why);
        Assert.That(p.kind, Is.EqualTo(CraftFoodKind.Fat));
        Assert.That(FromHarvest("bear", "pelvis", false, out _, out p, out why), Is.True, why);
        Assert.That(p.kind, Is.EqualTo(CraftFoodKind.Bone), "bones go into broth");
    }

    [Test]
    public void WhatIsNotFoodStaysOffTheFireAndIntestinesAreCasingsOnlyAtTheBench()
    {
        Assert.That(FromHarvest("bear", "intestines", false, out _, out _, out string why), Is.False);
        Assert.That(why, Does.Contain("casings"), "the cook is told what intestines are for");
        Assert.That(FromHarvest("bear", "intestines", true, out _, out _, out why), Is.True, why);
        Assert.That(CraftFoodProfiles.IsCasing(HarvestDefaults.Anatomy("bear").Material("intestines")), Is.True);
        foreach (string notFood in new[] { "stomach", "spleen", "gallbladder", "bladder", "brain", "eyes", "adrenals" })
        {
            Assert.That(FromHarvest("bear", notFood, false, out _, out _, out why), Is.False, notFood);
            Assert.That(FromHarvest("bear", notFood, true, out _, out _, out _), Is.False, $"{notFood} is no casing either");
        }
        HarvestAnatomyData bear = HarvestDefaults.Anatomy("bear");
        foreach (HarvestMaterial m in bear.materials)
            if (m.kind == HarvestMaterialKind.Hide || m.kind == HarvestMaterialKind.Claw || m.kind == HarvestMaterialKind.Tooth)
                Assert.That(FromHarvest("bear", m.id, true, out _, out _, out _), Is.False, m.id);
    }

    [Test]
    public void EveryBuiltInPartTheKitchenTakesIsFoodABoneOrACasing()
    {
        int taken = 0, refused = 0;
        foreach (string id in new[] { "bear", "wolf", "deer", "boar", "rabbit", "sheep", "drake", "troll", "eagle", "salmon", "giant_turtle", "giant_spider", "giant_serpent", "slime", "cerberus", "hydra" })
        {
            HarvestAnatomyData a = HarvestDefaults.Anatomy(id);
            if (a == null) continue;
            foreach (HarvestMaterial m in a.materials)
            {
                var ing = new CraftKitchenIngredient { itemId = id + "_" + m.id, name = m.displayName };
                bool onFire = CraftFoodProfiles.ForHarvest(m, a.id, a.displayName, m.displayName, false, false, ing, out CraftFoodProfile p, out string why);
                bool food = m.edible || (m.Uses & HarvestUse.Food) != 0;
                if (onFire)
                {
                    taken++;
                    Assert.That(food || m.kind == HarvestMaterialKind.Bone, Is.True, $"{id}/{m.id}: only food, or bones for broth");
                    Assert.That(p, Is.Not.Null);
                    Assert.That(ing.part, Is.Not.Empty, $"{id}/{m.id}: its dish is named by the part");
                }
                else
                {
                    refused++;
                    Assert.That(why, Is.Not.Empty, $"{id}/{m.id}: a refusal says why");
                    Assert.That(food && (m.kind == HarvestMaterialKind.Meat || m.kind == HarvestMaterialKind.Fat || m.kind == HarvestMaterialKind.Organ || m.kind == HarvestMaterialKind.Blood), Is.False,
                        $"{id}/{m.id}: food of a kind the hearth cooks is never refused ({why})");
                }
            }
        }
        Assert.That(taken, Is.GreaterThan(20));
        Assert.That(refused, Is.GreaterThan(20));
    }

    [Test]
    public void AKeptPieceCarriesFewerGerms()
    {
        Assert.That(FromHarvest("deer", "haunch", false, out _, out CraftFoodProfile fresh, out string why), Is.True, why);
        Assert.That(FromHarvest("deer", "haunch", false, out CraftKitchenIngredient ing, out CraftFoodProfile kept, out why, kept: true), Is.True, why);
        Assert.That(ing.kept, Is.True);
        Assert.That(kept.germs, Is.EqualTo(Math.Max(0, fresh.germs + CraftKitchenServe.KeptGerms)).Within(1e-12));
        Assert.That(kept.germs, Is.LessThan(fresh.germs).Or.EqualTo(0));
    }

    [Test]
    public void TheBenchScreenShowsTheBatchAndRoundTrips()
    {
        CraftSausageWork s = Batch();
        s.casing = new CraftKitchenIngredient { itemId = "pig_intestines", name = "Pig intestines" };
        s.casings = 2;
        CraftKitchenView open = CraftKitchenView.Of(s, false, 10);
        Assert.That(open.begun, Is.False);
        s.Begin();
        CraftKitchenView v = CraftKitchenView.Of(s, false, 10);
        Assert.That(v.begun, Is.True);
        Assert.That(v.casing, Is.EqualTo("Pig intestines"));
        Assert.That(v.mixT, Is.EqualTo(-1000), "no thermometer: no degrees");
        CraftKitchenPieceView casingLine = v.pieces.Find(x => x.part == CraftKitchenSteps.CasingPart);
        Assert.That(casingLine, Is.Not.Null, "the casings are on the list");
        Assert.That(casingLine.count, Is.EqualTo(2));
        Assert.That(v.pieces.Exists(x => x.part == (int)CraftSausagePart.Fat), Is.True);
        string text = v.Encode();
        Assert.That(CraftKitchenView.TryDecode(text, out CraftKitchenView back), Is.True);
        Assert.That(back.Encode(), Is.EqualTo(text));
        Assert.That(back.begun && back.casing == "Pig intestines", Is.True);
        Assert.That(CraftKitchenView.Of(s, true, 10).mixT, Is.EqualTo((int)Math.Round(s.temperature)));
    }
}
#endif
