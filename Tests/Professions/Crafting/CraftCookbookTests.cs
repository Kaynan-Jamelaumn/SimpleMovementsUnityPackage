#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// The cookbook (pure C#): every served dish is filed under its kind with the best one kept; feats are done once - real technique
/// (a pink steak under a golden-brown crust, a shank stewed until it falls apart, carrots taken off tender-crisp, a broth skimmed
/// and simmered clear, a salty pot saved) and the odd honest failure; mistakes teach their lesson (charring, carry-over heat,
/// overcooking a lean cut, a pale crust, collagen, mush, scum); and a dish is practice - more for better and more varied work.
/// The heat is the kitchen's own simulation; the thresholds are tuning values.
/// </summary>
public class CraftCookbookTests
{
    private static CraftSeasoning G(string id) => CraftSeasonings.Get(id);

    private static CraftCookPiece Meat(string part, double kg, CraftCut cut, string meat = "venison")
    {
        string id = "deer_" + part;
        var p = CraftCookPiece.Raw(id, part, 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, part), kg, cut, 5, 0.8);
        p.source = new CraftKitchenIngredient { itemId = id, name = part, meat = meat, part = part, food = 30, weight = kg, value = 4, lifeMinutes = 600 };
        p.source.codes.Add(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, HarvestItemCode.Steps));
        p.Flavour(part + " " + meat);
        return p;
    }

    private static CraftCookPiece Produce(CraftFoodKind kind, string id, string name, double kg)
    {
        var p = CraftCookPiece.Raw(id, name, 3, CraftFoodProfiles.ForProduce(kind, id), kg, CraftCut.Diced, 15, 0.7);
        p.source = new CraftKitchenIngredient { itemId = id, name = name, part = id, food = 8, weight = kg / 3, value = 1, lifeMinutes = 6000 };
        return p;
    }

    private static CraftCookPiece Bones()
    {
        var b = CraftCookPiece.Raw("deer_bones", "Bones", 2, CraftFoodProfiles.ForFlesh(CraftFoodKind.Bone, "bones"), 2.0, CraftCut.Whole, 10, 0.7);
        b.source = new CraftKitchenIngredient { itemId = "deer_bones", name = "Bones", meat = "venison", part = "bones", food = 2, weight = 1, value = 1, lifeMinutes = 3000 };
        return b;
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

    // the pan held between lo and hi °C by raising and lowering it over the fire
    private static void Keep(CraftHearthWork w, double seconds, double hi = 225, double lo = 195)
    {
        for (int i = 0; i < (int)seconds; i++)
        {
            w.Advance(1);
            if (w.panT > hi && w.height < 0.4) w.Hang(w.height + 0.05);
            else if (w.panT < lo && w.height > 0.15) w.Hang(w.height - 0.05);
        }
    }

    private static CraftHearthWork Pot(double litres)
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.25);
        w.AddWater(litres);
        for (int i = 0; i < 60 && !w.Boiling; i++) { w.Advance(60); if (w.fire.fuel < 2) w.AddWood(); }
        Assume.That(w.Boiling, Is.True, "the pot came to the boil");
        return w;
    }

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

    private static CraftDishServing Steak(CraftCut cut, double secondsASide, double hi, double lo, double rest = 0, double salt = 0)
    {
        CraftHearthWork w = HotPan();
        CraftCookPiece p = Meat("backstrap", 0.3, cut);
        w.Place(p);
        if (salt > 0) w.Season(G(CraftSeasonings.Salt), salt, 0, 1.0, out _);
        Keep(w, secondsASide, hi, lo);
        w.Flip(0);
        Keep(w, secondsASide, hi, lo);
        if (rest > 0)
        {
            w.Rest(0);
            for (int i = 0; i < (int)rest; i++) w.Advance(1);
        }
        return CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
    }

    private static string Of(CraftDishServing s) =>
        $"'{s.dish.name}' feats [{string.Join(", ", s.review.feats)}] lessons [{string.Join(", ", s.review.lessons)}]";

    // a serving as the book sees it, without cooking it
    private static CraftDishServing Served(string family, double score, CraftCourse course = CraftCourse.Main, CraftDishForm form = CraftDishForm.Piece,
        int copies = 1, float food = 40, params string[] ingredients)
    {
        var d = new CraftDish { form = form, method = CraftDishMethod.Grilled, name = CraftKitchenServe.Capital(family), course = course, food = food, weight = 0.3f };
        foreach (string i in ingredients) d.ingredients.Add(i);
        var s = new CraftDishServing { dish = d, score = score, family = family };
        for (int i = 0; i < copies; i++) s.codes.Add(1);
        return s;
    }

    // ------------------------------------------------------------------ the book
    [Test]
    public void TheBookFilesEachKindOfDishOnceAndKeepsTheBest()
    {
        var book = new CraftCookbookData();
        CraftCookRecord first = CraftCookbook.Record(book, Served("grilled venison backstrap", 0.5), 100);
        Assert.That(first.newDish, Is.True);
        Assert.That(first.lines, Has.Some.Contains("a new dish - grilled venison backstrap"));
        CraftCookRecord same = CraftCookbook.Record(book, Served("grilled venison backstrap", 0.52), 200);
        Assert.That(same.newDish || same.best, Is.False, "hardly better: nothing to say");
        CraftCookRecord better = CraftCookbook.Record(book, Served("grilled venison backstrap", 0.8), 300);
        Assert.That(better.best, Is.True);
        Assert.That(better.lines, Has.Some.Contains("your best grilled venison backstrap yet"));
        CraftCookbook.Record(book, Served("grilled venison backstrap", 0.3), 400);
        CraftCookNote n = CraftCookbook.Note(book, "Grilled  Venison Backstrap");
        Assert.That(n, Is.Not.Null, "filed by its kind, whatever the case and spacing");
        Assert.That(book.dishes.Count, Is.EqualTo(1));
        Assert.That(n.timesServed, Is.EqualTo(4));
        Assert.That(n.bestScore, Is.EqualTo(0.8f).Within(1e-6), "a worse one does not undo the best");
        Assert.That(n.firstUtc, Is.EqualTo(100));
        Assert.That(n.lastUtc, Is.EqualTo(400));
        Assert.That(book.served, Is.EqualTo(4));
        Assert.That(CraftCookbook.Describe(book)[0], Does.Contain("4 dishes served"));
    }

    [Test]
    public void VarietyTeachesAndTheSameDishAgainTeachesLess()
    {
        var book = new CraftCookbookData();
        book.feats.Add("first_dish"); // feats aside: the dish alone
        double xp1 = CraftCookbook.Record(book, Served("pan-fried venison backstrap", 0.8), 1).experience;
        Assert.That(xp1, Is.EqualTo(1.2 * 1.3 * CraftCookbook.PieceWork).Within(1e-9), "per dish × (0.5 + score) × a full portion's work");
        for (int i = 1; i < 15; i++) CraftCookbook.Record(book, Served("pan-fried venison backstrap", 0.8), 1 + i);
        double xp16 = CraftCookbook.Record(book, Served("pan-fried venison backstrap", 0.8), 99).experience;
        Assert.That(xp16, Is.EqualTo(xp1 / 2).Within(1e-9), "the sixteenth of the same dish teaches half as much");
        double fresh = CraftCookbook.Record(book, Served("grilled boar loin", 0.8), 100).experience;
        Assert.That(fresh, Is.EqualTo(xp1).Within(1e-9), "a new dish teaches as much as the first");
        Assert.That(CraftCookbook.Record(book, Served("grilled boar loin", 0.2), 101).experience, Is.LessThan(fresh), "worse cooking teaches less");
        // the work: a tiny piece, a pot of one thing, a pot of four things, a single bowl
        double tiny = CraftCookbook.Work(Served("pan-fried liver", 0.8, food: 5));
        double piece = CraftCookbook.Work(Served("pan-fried liver", 0.8));
        double plain = CraftCookbook.Work(Served("carrot soup", 0.8, CraftCourse.Soup, CraftDishForm.Soup, 4, 10, "carrot", "carrot"));
        double rich = CraftCookbook.Work(Served("venison stew", 0.8, CraftCourse.Main, CraftDishForm.Stew, 4, 10, "haunch", "carrot", "leek", "potato"));
        double bowl = CraftCookbook.Work(Served("venison stew", 0.8, CraftCourse.Main, CraftDishForm.Stew, 1, 10, "haunch", "carrot", "leek", "potato"));
        Assert.That(tiny, Is.LessThan(piece));
        Assert.That(plain, Is.EqualTo(CraftCookbook.PotWork).Within(1e-9));
        Assert.That(rich, Is.EqualTo(CraftCookbook.PotWork + 3 * CraftCookbook.KindWork).Within(1e-9));
        Assert.That(bowl, Is.EqualTo(rich / 2).Within(1e-9), "a single bowl is half a pot's work");
        Assert.That(CraftCookbook.Work(Served("rendered lard", 0.9, CraftCourse.None, CraftDishForm.RenderedFat)), Is.EqualTo(0), "fat poured off is no dish");
    }

    [Test]
    public void FeatsAreDoneOnceAndTheBookItselfEarnsSome()
    {
        var book = new CraftCookbookData();
        CraftCookRecord r = CraftCookbook.Record(book, Served("boiled potato", 0.6, CraftCourse.Staple), 1);
        Assert.That(r.feats, Is.EqualTo(new[] { "first_dish" }));
        Assert.That(r.lines, Has.Some.Contains("Feat: First dish"));
        Assert.That(r.experience, Is.EqualTo(1.2 * 1.1 * CraftCookbook.PieceWork + 0.5).Within(1e-9), "a feat teaches like an insight");
        Assert.That(CraftCookbook.Record(book, Served("boiled potato", 0.6, CraftCourse.Staple), 2).feats, Is.Empty, "a feat is done once");
        CraftCookbook.Record(book, Served("venison stew", 0.6, CraftCourse.Main, CraftDishForm.Stew), 3);
        CraftCookbook.Record(book, Served("carrot soup", 0.6, CraftCourse.Soup, CraftDishForm.Soup), 4);
        Assert.That(book.feats, Does.Not.Contain("four_courses"));
        r = CraftCookbook.Record(book, Served("stewed apple", 0.6, CraftCourse.Sweet, CraftDishForm.Stew), 5);
        Assert.That(r.feats, Does.Contain("four_courses"), "a main, a staple, a soup and a sweet");
        for (int i = 0; i < 6; i++) CraftCookbook.Record(book, Served("dish " + i, 0.5), 10 + i);
        Assert.That(book.dishes.Count, Is.EqualTo(10));
        Assert.That(book.feats, Does.Contain("cooks_tour"));
        Assert.That(book.feats, Does.Not.Contain("banquet"));
        // a dish's own feats come from its review; the seasonings that came through are counted
        CraftDishServing s = Served("sage soup", 0.7, CraftCourse.Soup, CraftDishForm.Soup);
        s.review = new CraftCookReview();
        s.review.Feat("clear_broth");
        s.review.Feat("no_such_feat");
        s.taste = new CraftTasteVerdict { sample = new CraftTasteSample { first = "sage", second = "rose", heat = "fire_pepper" } };
        r = CraftCookbook.Record(book, s, 30);
        Assert.That(r.feats, Is.EqualTo(new[] { "clear_broth" }), "unknown feats are not done");
        Assert.That(book.seasonings, Is.EquivalentTo(new[] { "sage", "rose", "fire_pepper" }));
        s.taste = new CraftTasteVerdict { sample = new CraftTasteSample { first = "nettle", second = "chamomile", heat = "no_such_spice" } };
        r = CraftCookbook.Record(book, s, 31);
        Assert.That(book.seasonings.Count, Is.EqualTo(5), "only seasonings there are");
        Assert.That(r.feats, Does.Contain("spice_box"));
        // ten servings of one dish, the best excellent: a signature dish
        for (int i = 0; i < 9; i++) CraftCookbook.Record(book, Served("roast boar", i == 4 ? 0.9 : 0.6), 40 + i);
        r = CraftCookbook.Record(book, Served("roast boar", 0.6), 50);
        Assert.That(r.feats, Does.Contain("signature_dish"));
    }

    [Test]
    public void AFullBookMakesRoomByForgettingTheLeastServedDish()
    {
        var book = new CraftCookbookData();
        for (int i = 0; i < CraftCookbookData.MaxDishes; i++)
        {
            CraftCookbook.Record(book, Served("dish " + i, 0.5), 100 + i);
            if (i != 7) CraftCookbook.Record(book, Served("dish " + i, 0.5), 1000 + i); // all but dish 7 served twice
        }
        Assert.That(book.dishes.Count, Is.EqualTo(CraftCookbookData.MaxDishes));
        CraftCookbook.Record(book, Served("a new one", 0.5), 5000);
        Assert.That(book.dishes.Count, Is.EqualTo(CraftCookbookData.MaxDishes), "bounded");
        Assert.That(CraftCookbook.Note(book, "dish 7"), Is.Null, "the least served went");
        Assert.That(CraftCookbook.Note(book, "a new one"), Is.Not.Null);
        Assert.That(CraftCookbook.FamilyOf(new string('x', 200)).Length, Is.EqualTo(CraftCookbookData.MaxFamily));
    }

    [Test]
    public void RepairPutsRightABrokenBook()
    {
        var book = new CraftCookbookData { dishes = null, feats = new List<string> { "banquet", "banquet", "made_up", null }, seasonings = null, served = -3 };
        book.Repair();
        Assert.That(book.dishes, Is.Not.Null);
        Assert.That(book.seasonings, Is.Not.Null);
        Assert.That(book.feats, Is.EqualTo(new[] { "banquet" }));
        Assert.That(book.served, Is.EqualTo(0));
        book.dishes.Add(null);
        book.dishes.Add(new CraftCookNote { family = "" });
        for (int i = 0; i < CraftCookbookData.MaxDishes + 5; i++) book.dishes.Add(new CraftCookNote { family = "d" + i, timesServed = i });
        book.Repair();
        Assert.That(book.dishes.Count, Is.EqualTo(CraftCookbookData.MaxDishes));
        Assert.That(book.dishes.TrueForAll(n => n.timesServed >= 5), Is.True, "the least served gave way");
        Assert.That(CraftCookbook.Record(null, Served("x", 0.5), 1).lines, Is.Empty, "no book, nothing filed");
    }

    // ------------------------------------------------------------------ technique at the hearth
    [Test]
    public void APinkSteakUnderAGoldenBrownCrustIsThePerfectSearAndRestingFinishesIt()
    {
        // a moderate pan (170 - 190 °C), five and a half minutes a side, four minutes on the board
        CraftDishServing s = Steak(CraftCut.Slices, 330, 190, 170, rest: 240, salt: 2);
        Assert.That(s.review.feats, Does.Contain("perfect_sear"), Of(s));
        Assert.That(s.review.lessons, Does.Contain("cook_carryover"), "it climbed on the board: " + Of(s));
        Assert.That(s.family, Is.EqualTo("pan-fried venison backstrap"));
        // the same steak over a fierce pan: the crust is dark before the middle is pink
        CraftDishServing fierce = Steak(CraftCut.Slices, 270, 225, 195, rest: 240, salt: 2);
        Assert.That(fierce.review.feats, Does.Not.Contain("perfect_sear"), Of(fierce));
        // and taken off raw in the middle
        CraftDishServing raw = Steak(CraftCut.Slices, 150, 190, 170, salt: 2);
        Assert.That(raw.review.feats, Does.Not.Contain("perfect_sear"), Of(raw));
        Assert.That(raw.review.lessons, Does.Not.Contain("cook_carryover"), "it never rested");
    }

    [Test]
    public void AThinLeanCutCookedHotTeachesOvercookingAndAPaleOneTeachesBrowning()
    {
        CraftDishServing over = Steak(CraftCut.Thin, 150, 225, 195);
        Assert.That(over.dish.name, Does.Contain("well-done").IgnoreCase);
        Assert.That(over.review.lessons, Does.Contain("cook_overcooked"), Of(over));
        CraftDishServing pale = Steak(CraftCut.Thin, 90, 190, 170);
        Assert.That(pale.review.lessons, Does.Contain("cook_maillard"), Of(pale));
        Assert.That(pale.review.lessons, Does.Not.Contain("cook_overcooked"), "medium is not overcooked");
    }

    [Test]
    public void ABurntSteakIsABurntOfferingAndTeachesCharring()
    {
        CraftHearthWork w = HotPan();
        CraftCookPiece p = Meat("backstrap", 0.3, CraftCut.Slices);
        w.Place(p);
        Keep(w, 600, 300, 280);
        CraftDishServing s = CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w);
        Assert.That(s.review.feats, Does.Contain("burnt_offering"), Of(s));
        Assert.That(s.review.lessons, Does.Contain("cook_charred"), Of(s));
        Assert.That(s.review.lessons, Does.Contain("cook_germs"), "black outside and raw within: " + Of(s));
        Assert.That(s.review.feats, Does.Not.Contain("perfect_sear"));
    }

    [Test]
    public void AToughCutFriedStaysToughButStewedForHoursFallsApart()
    {
        CraftHearthWork pan = HotPan();
        CraftCookPiece fried = Meat("shank", 0.4, CraftCut.Slices);
        pan.Place(fried);
        Keep(pan, 150);
        pan.Flip(0);
        Keep(pan, 150);
        CraftDishServing tough = CraftKitchenServe.ServePiece(fried, CraftCookVessel.Pan, false, false, pan);
        Assert.That(tough.review.lessons, Does.Contain("cook_collagen"), Of(tough));
        Assert.That(tough.review.feats, Does.Not.Contain("low_and_slow"));

        CraftHearthWork pot = Pot(2.5);
        pot.Season(G(CraftSeasonings.Salt), 20, -1, 1.0, out _);
        CraftCookPiece shank = Meat("shank", 0.8, CraftCut.Diced);
        pot.Place(shank);
        Simmer(pot, 3 * 3600, 1.2);
        pot.Place(Produce(CraftFoodKind.Root, "carrot", "Carrot", 0.3));
        pot.Place(Produce(CraftFoodKind.Root, "potato", "Potato", 0.4));
        Simmer(pot, 1500, 1.2);
        CraftDishServing stew = CraftKitchenServe.ServePot(pot);
        Assert.That(stew.review.feats, Does.Contain("low_and_slow"), Of(stew));
        Assert.That(stew.review.lessons, Does.Contain("cook_scum"), "never skimmed: " + Of(stew));
        Assert.That(stew.family, Is.EqualTo("venison stew"), "the stew's kind, without its vegetables and seasonings");
    }

    [Test]
    public void CarrotsTakenOffInTimeAreTenderCrispAndBoiledOnTheyTurnToMush()
    {
        CraftDishServing Carrot(int minutes)
        {
            CraftHearthWork w = Pot(1.5);
            w.Season(G(CraftSeasonings.Salt), 12, -1, 1.0, out _);
            CraftCookPiece c = Produce(CraftFoodKind.Root, "carrot", "Carrot", 0.3);
            w.Place(c);
            Simmer(w, minutes * 60);
            return CraftKitchenServe.ServePiece(c, CraftCookVessel.Pot, true, false, w);
        }
        CraftDishServing crisp = Carrot(10), mush = Carrot(40), hard = Carrot(4);
        Assert.That(crisp.review.feats, Does.Contain("tender_crisp"), Of(crisp));
        Assert.That(mush.review.lessons, Does.Contain("cook_mushy"), Of(mush));
        Assert.That(mush.review.feats, Does.Not.Contain("tender_crisp"));
        Assert.That(hard.review.feats, Does.Not.Contain("tender_crisp"), Of(hard));
        Assert.That(crisp.family, Is.EqualTo("boiled carrot"));
        Assert.That(mush.family, Is.EqualTo(crisp.family), "one kind of dish however it turned out");
    }

    [Test]
    public void ABrothSkimmedAndSimmeredGentlyStaysClear()
    {
        CraftDishServing Broth(bool care)
        {
            var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
            w.AddWood(); w.AddWood(); w.AddWood();
            w.Hang(0.3);
            w.AddWater(2);
            if (!care) w.Lid(true);
            w.Place(Bones());
            for (int i = 0; i < 6 * 12; i++)
            {
                w.Advance(300);
                if (w.fire.fuel < 2) w.AddWood();
                if (w.water < 1.2) w.AddWater(0.5);
                if (care && w.scum >= 0.1) w.Skim();
                if (care && w.rolling && w.height < 0.6) w.Hang(w.height + 0.05);
            }
            return CraftKitchenServe.ServePot(w);
        }
        CraftDishServing clear = Broth(true), muddy = Broth(false);
        Assert.That(clear.dish.form, Is.EqualTo(CraftDishForm.Broth));
        Assert.That(clear.review.feats, Does.Contain("clear_broth"), Of(clear));
        Assert.That(clear.review.lessons, Does.Not.Contain("cook_scum"));
        Assert.That(muddy.review.feats, Does.Not.Contain("clear_broth"), Of(muddy));
        Assert.That(muddy.review.lessons, Does.Contain("cook_scum"), Of(muddy));
        Assert.That(clear.family, Is.EqualTo("venison bone broth"));
    }

    [Test]
    public void ASaltyPotDilutedInTimeIsSavedAndAnExpertSaltsByTasteInOneGo()
    {
        CraftHearthWork w = Pot(1.5);
        w.Season(G(CraftSeasonings.Salt), 45, -1, 1.0, out _);
        w.Place(Produce(CraftFoodKind.Root, "carrot", "Carrot", 0.3));
        w.Place(Produce(CraftFoodKind.Leaf, "leek", "Leek", 0.3));
        Simmer(w, 900);
        Assert.That(w.Taste(-1, 1.0), Does.Contain("too salty"));
        Assert.That(w.tastedTooSalty, Is.True);
        w.AddWater(3.5);
        Simmer(w, 300, 3.0);
        CraftDishServing saved = CraftKitchenServe.ServePot(w);
        Assert.That(saved.taste.fault, Is.Not.EqualTo(CraftTasteFault.Salty).And.Not.EqualTo(CraftTasteFault.TooSalty), saved.dish.name);
        Assert.That(saved.review.feats, Does.Contain("saved_the_pot"), Of(saved));

        CraftHearthWork ruined = Pot(1.5);
        ruined.Season(G(CraftSeasonings.Salt), 60, -1, 1.0, out _);
        ruined.Place(Produce(CraftFoodKind.Root, "carrot", "Carrot", 0.3));
        Simmer(ruined, 900);
        CraftDishServing salty = CraftKitchenServe.ServePot(ruined);
        Assert.That(salty.review.lessons, Does.Contain("cook_oversalted"), Of(salty));
        Assert.That(salty.review.feats, Does.Not.Contain("saved_the_pot"), "never tasted, never saved");

        CraftHearthWork plain = Pot(1.5);
        plain.Place(Produce(CraftFoodKind.Root, "carrot", "Carrot", 0.3));
        Simmer(plain, 900);
        Assert.That(plain.SeasonToTaste(-1, 0.3, out double none), Does.Contain("Only an expert"));
        Assert.That(none, Is.EqualTo(0));
        string said = plain.SeasonToTaste(-1, CraftSenses.Expert, out double used);
        Assert.That(used, Is.GreaterThan(1), said);
        Assert.That(plain.Taste(-1, 1.0), Does.Contain("The salt is right"), "an expert's hand: within the well-seasoned band");
        Assert.That(plain.SeasonToTaste(-1, 1.0, out double again), Does.Contain("salt enough"));
        Assert.That(again, Is.EqualTo(0));
    }

    [Test]
    public void EmptyingThePotForgetsWhatThatPotWas()
    {
        CraftHearthWork w = Pot(1.5);
        w.Season(G(CraftSeasonings.Salt), 30, -1, 1.0, out _);
        w.Season(G("sage"), 3, -1, 1.0, out _);
        w.Place(Meat("haunch", 0.5, CraftCut.Diced));
        Simmer(w, 1200);
        w.Taste(-1, 1.0);
        Assume.That(w.liquor.salt, Is.GreaterThan(0));
        w.pieces.Clear();
        w.Emptied();
        Assert.That(w.water, Is.EqualTo(0));
        Assert.That(w.liquor.salt, Is.EqualTo(0), "the salt went out with the soup");
        Assert.That(w.liquor.aromas, Is.Empty);
        Assert.That(w.tastings, Is.EqualTo(0));
        Assert.That(w.tastedTooSalty, Is.False);
        Assert.That(w.scum, Is.EqualTo(0));
        w.AddWater(1);
        w.Advance(5);
        Assert.That(w.events, Has.None.Contains("boiled dry"), "served, not boiled dry");
    }

    [Test]
    public void AHotPepperPotIsFireInTheBelly()
    {
        CraftHearthWork w = Pot(1.5);
        w.Season(G(CraftSeasonings.Salt), 14, -1, 1.0, out _);
        w.Place(Meat("haunch", 0.5, CraftCut.Diced));
        Simmer(w, 1800);
        w.Season(G("fire_pepper"), 4, -1, 1.0, out _);
        Simmer(w, 300);
        CraftDishServing s = CraftKitchenServe.ServePot(w);
        Assert.That(s.dish.warming, Is.GreaterThanOrEqualTo((float)CraftCookbook.Fiery), s.dish.name);
        Assert.That(s.review.feats, Does.Contain("fire_in_the_belly"), Of(s));
    }

    // ------------------------------------------------------------------ the catalogues
    [Test]
    public void EveryFeatAndLessonIsWrittenOnceAndTheReviewsUseOnlyThem()
    {
        var ids = new HashSet<string>();
        foreach (CraftCookFeat f in CraftCookbook.Feats)
        {
            Assert.That(ids.Add(f.id), Is.True, "one feat per id: " + f.id);
            Assert.That(f.title, Is.Not.Empty);
            Assert.That(f.text, Is.Not.Empty);
            Assert.That(CraftCookbook.Feat(f.id), Is.SameAs(f));
            Assert.That(CraftCookbook.IsLesson(f.id), Is.False, "feats and lessons do not share ids");
        }
        foreach (KeyValuePair<string, string> l in CraftCookbook.Lessons)
        {
            Assert.That(l.Key, Does.StartWith("cook_"), "a kitchen lesson cannot be mistaken for a smith's insight");
            Assert.That(l.Value.Length, Is.GreaterThan(60));
        }
        Assert.That(CraftCookbook.IsLesson("cook_germs"), Is.True);
        Assert.That(CraftCookbook.IsLesson("burning"), Is.False);
        // every id the reviews hand out is in a catalogue
        var seen = new List<CraftDishServing>
        {
            Steak(CraftCut.Slices, 330, 190, 170, 240, 2), Steak(CraftCut.Thin, 150, 225, 195), Steak(CraftCut.Thin, 90, 190, 170),
        };
        foreach (CraftDishServing s in seen)
        {
            foreach (string f in s.review.feats) Assert.That(CraftCookbook.Feat(f), Is.Not.Null, f);
            foreach (string l in s.review.lessons) Assert.That(CraftCookbook.IsLesson(l), Is.True, l);
        }
    }
}
#endif
