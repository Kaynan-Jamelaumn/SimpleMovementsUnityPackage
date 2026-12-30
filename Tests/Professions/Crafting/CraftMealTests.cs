#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// The meal (pure C#): the course a served dish is, from what is in it, and what eating it does - a main course keeps you full and
/// mending, a staple gives stamina, a soup warms, a sweet comforts, a delicious dish delights (not twice running), a salty one makes
/// you thirsty, and the seasonings' virtues warm, cool, calm or feed mana. The sizes are tuning values; what is tested is that each
/// dish gets the effects its contents call for, that they follow the portion and the cooking, and that dishes made before meals
/// keep their text, their id and no effects.
/// </summary>
public class CraftMealTests
{
    private static CraftSeasoning G(string id) => CraftSeasonings.Get(id);

    private static CraftCookPiece Steak(double kg = 0.3, double food = 30)
    {
        var p = CraftCookPiece.Raw("deer_backstrap", "Backstrap", 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, "backstrap"), kg, CraftCut.Slices, 5, 0.8);
        p.source = new CraftKitchenIngredient { itemId = "deer_backstrap", name = "Backstrap", meat = "venison", part = "backstrap", food = food, weight = kg, value = 4, lifeMinutes = 600 };
        p.source.codes.Add(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, HarvestItemCode.Steps));
        p.Flavour("backstrap venison");
        return p;
    }

    private static CraftCookPiece Haunch(double kg = 0.6)
    {
        var p = CraftCookPiece.Raw("deer_haunch", "Haunch", 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, "haunch"), kg, CraftCut.Diced, 5, 0.8);
        p.source = new CraftKitchenIngredient { itemId = "deer_haunch", name = "Haunch", meat = "venison", part = "haunch", food = 50, weight = kg, value = 4, lifeMinutes = 600 };
        p.source.codes.Add(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, HarvestItemCode.Steps));
        p.Flavour("haunch venison");
        return p;
    }

    private static CraftCookPiece Produce(CraftFoodKind kind, string id, string name, double kg, double food = 8)
    {
        var p = CraftCookPiece.Raw(id, name, 3, CraftFoodProfiles.ForProduce(kind, id), kg, CraftCut.Diced, 15, 0.7);
        p.source = new CraftKitchenIngredient { itemId = id, name = name, part = id, food = food, weight = kg / 3, value = 1, lifeMinutes = 6000 };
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

    private static CraftMealEffect Find(List<CraftMealEffect> list, CraftMealStat stat, string name = null) =>
        list.Find(e => e.stat == stat && (name == null || e.name == name));

    private static string All(List<CraftMealEffect> list)
    {
        var lines = new List<string>();
        foreach (CraftMealEffect e in list) lines.Add(e.Line);
        return string.Join(" / ", lines);
    }

    private static CraftDish SaltedSteak(double food = 30)
    {
        CraftHearthWork w = HotPan();
        CraftCookPiece p = Steak(0.3, food);
        w.Place(p);
        w.Season(G(CraftSeasonings.Salt), 2, 0, 1.0, out _);
        Keep(w, 150);
        w.Flip(0);
        Keep(w, 150);
        return CraftKitchenServe.ServePiece(p, CraftCookVessel.Pan, false, false, w).dish;
    }

    // ------------------------------------------------------------------ the courses
    [Test]
    public void AMeatDishIsAMainCourseThatKeepsYouFullAndHelpsYouMend()
    {
        CraftDish d = SaltedSteak();
        Assert.That(d.course, Is.EqualTo(CraftCourse.Main));
        List<CraftMealEffect> fx = CraftMeal.Effects(d);
        CraftMealEffect mend = Find(fx, CraftMealStat.HealthGain, CraftMeal.MainName);
        CraftMealEffect full = Find(fx, CraftMealStat.HungerDrain, CraftMeal.MainName);
        Assert.That(mend, Is.Not.Null, All(fx));
        Assert.That(mend.amount, Is.GreaterThan(0));
        Assert.That(full, Is.Not.Null, All(fx));
        Assert.That(full.amount, Is.LessThan(0), "hunger drains slower");
        Assert.That(full.seconds, Is.EqualTo(mend.seconds));
        Assert.That(d.taste, Is.GreaterThan(0.6f), "salted right, it is well seasoned");
        Assert.That(fx.Exists(e => CraftMeal.IsDelight(e.name)), Is.True, "and a well seasoned steak delights: " + All(fx));
    }

    [Test]
    public void GrainRootsAndGreensAreAStapleThatGivesStamina()
    {
        CraftHearthWork w = Pot(1.5);
        CraftCookPiece potato = Produce(CraftFoodKind.Root, "potato", "Potato", 0.3, 30);
        w.Season(G(CraftSeasonings.Salt), 15, -1, 1.0, out _);
        w.Place(potato);
        Simmer(w, 1500);
        CraftDish d = CraftKitchenServe.ServePiece(potato, CraftCookVessel.Pot, true, false, w).dish;
        Assert.That(d.course, Is.EqualTo(CraftCourse.Staple));
        List<CraftMealEffect> fx = CraftMeal.Effects(d);
        Assert.That(Find(fx, CraftMealStat.StaminaGain, CraftMeal.StapleName), Is.Not.Null, All(fx));
        Assert.That(Find(fx, CraftMealStat.HealthGain, CraftMeal.MainName), Is.Null, "a potato is no main course");
        Assert.That(CraftMeal.CourseOfPiece(CraftFoodKind.Leaf, false), Is.EqualTo(CraftCourse.Staple));
        Assert.That(CraftMeal.CourseOfPiece(CraftFoodKind.Grain, false), Is.EqualTo(CraftCourse.Staple));
        Assert.That(CraftMeal.CourseOfPiece(CraftFoodKind.Fruit, true), Is.EqualTo(CraftCourse.Sweet));
        Assert.That(CraftMeal.CourseOfPiece(CraftFoodKind.Root, true), Is.EqualTo(CraftCourse.Sweet), "a honeyed root is a sweet");
        Assert.That(CraftMeal.CourseOfPiece(CraftFoodKind.Sausage, false), Is.EqualTo(CraftCourse.Main));
    }

    [Test]
    public void ASoupWarmsAndAStewIsAMainCourseOnlyWithMeatInIt()
    {
        CraftHearthWork soup = Pot(2.0);
        soup.Place(Produce(CraftFoodKind.Root, "carrot", "Carrot", 0.3));
        soup.Season(G(CraftSeasonings.Salt), 14, -1, 1.0, out _);
        Simmer(soup, 1200, 1.5);
        CraftDish bowl = CraftKitchenServe.ServePot(soup).dish;
        Assert.That(bowl.form, Is.EqualTo(CraftDishForm.Soup));
        Assert.That(bowl.course, Is.EqualTo(CraftCourse.Soup));
        CraftMealEffect warm = Find(CraftMeal.Effects(bowl), CraftMealStat.BodyHeat, CraftMeal.SoupName);
        Assert.That(warm, Is.Not.Null);
        Assert.That(warm.amount, Is.GreaterThan(0));
        Assert.That(bowl.drink, Is.GreaterThan(0), "and slakes");

        CraftHearthWork stew = Pot(1.2);
        stew.Place(Haunch());
        stew.Place(Produce(CraftFoodKind.Root, "potato", "Potato", 0.4));
        Simmer(stew, 3600, 0.6);
        CraftDish meat = CraftKitchenServe.ServePot(stew).dish;
        Assert.That(meat.form, Is.EqualTo(CraftDishForm.Stew));
        Assert.That(meat.course, Is.EqualTo(CraftCourse.Main));

        Assert.That(CraftMeal.CourseOfPot(CraftDishForm.Stew, 0.1, false), Is.EqualTo(CraftCourse.Staple), "a pottage of roots");
        Assert.That(CraftMeal.CourseOfPot(CraftDishForm.Stew, 0.1, true), Is.EqualTo(CraftCourse.Sweet), "stewed fruit");
        Assert.That(CraftMeal.CourseOfPot(CraftDishForm.Porridge, 0.4, false), Is.EqualTo(CraftCourse.Staple));
        Assert.That(CraftMeal.CourseOfPot(CraftDishForm.Broth, 0, false), Is.EqualTo(CraftCourse.Soup));
        Assert.That(CraftMeal.CourseOfPot(CraftDishForm.RenderedFat, 0, false), Is.EqualTo(CraftCourse.None));
    }

    [Test]
    public void StewedFruitWithHoneyIsASweetThatComforts()
    {
        CraftHearthWork w = Pot(0.5);
        w.Place(Produce(CraftFoodKind.Fruit, "apple", "Apple", 0.6, 30));
        Simmer(w, 900, 0.3);
        w.Season(G("honey"), 40, -1, 1.0, out _);
        CraftDish d = CraftKitchenServe.ServePot(w).dish;
        Assert.That(d.course, Is.EqualTo(CraftCourse.Sweet));
        CraftMealEffect comfort = Find(CraftMeal.Effects(d), CraftMealStat.Sanity, CraftMeal.SweetName);
        Assert.That(comfort, Is.Not.Null);
        Assert.That(comfort.amount, Is.GreaterThan(0));
        Assert.That(d.salty, Is.EqualTo(0), "a sweet's salt is not judged as a savoury dish's");
    }

    // ------------------------------------------------------------------ the taste
    [Test]
    public void ADeliciousDishDelightsAndAPlainOneDoesNot()
    {
        Assert.That(CraftMeal.Delight(0.5), Is.EqualTo(0));
        Assert.That(CraftMeal.Delight(CraftMeal.DelightFull), Is.EqualTo(1));
        Assert.That(CraftMeal.Delight(0.8), Is.GreaterThan(CraftMeal.Delight(0.7)));
        var good = new CraftDish { name = "Venison stew", course = CraftCourse.Main, food = 40, weight = 0.4f, value = 2, taste = 0.9f };
        var plain = good.Clone();
        plain.taste = 0.5f;
        CraftMealEffect delight = CraftMeal.Effects(good).Find(e => CraftMeal.IsDelight(e.name));
        Assert.That(delight, Is.Not.Null);
        Assert.That(delight.stat, Is.EqualTo(CraftMealStat.Sanity));
        Assert.That(CraftMeal.Effects(plain).Exists(e => CraftMeal.IsDelight(e.name)), Is.False);
        // the delight carries the dish's name: the same dish again while it runs is known (and given none), another dish is not
        Assert.That(delight.name, Is.EqualTo(CraftMeal.DelightName("Venison stew")));
        Assert.That(CraftMeal.DelightName("Bear stew"), Is.Not.EqualTo(delight.name));
        Assert.That(CraftMeal.IsDelight(CraftMeal.SweetName), Is.False);
        Assert.That(delight.Line, Does.StartWith("Delicious: +"), "the tooltip does not repeat the dish's name");
    }

    [Test]
    public void TheSameDishTwiceDelightsOnceAndAVariedMealDelightsUpToThreeTimes()
    {
        string stew = CraftMeal.DelightName("Venison stew"), soup = CraftMeal.DelightName("Carrot soup"),
            apples = CraftMeal.DelightName("Stewed apple"), steak = CraftMeal.DelightName("Steak");
        var drop = new List<string>();
        Assert.That(CraftMeal.MayDelight(new List<string>(), stew, drop), Is.True);
        Assert.That(drop, Is.Empty);
        Assert.That(CraftMeal.MayDelight(new List<string> { stew }, stew, drop), Is.False, "the second plate never tastes like the first");
        Assert.That(CraftMeal.MayDelight(new List<string> { stew, CraftMeal.SweetName }, soup, drop), Is.True);
        Assert.That(drop, Is.Empty, "a course is no delight to make room for");
        Assert.That(CraftMeal.MayDelight(new List<string> { stew, soup, apples }, steak, drop), Is.True);
        Assert.That(drop, Is.EqualTo(new[] { stew }), "the oldest gives way: no more than " + CraftMeal.MostDelights + " at once");
        Assert.That(CraftMeal.MayDelight(new List<string> { stew }, CraftMeal.SweetName, drop), Is.False, "only a delight is a delight");
    }

    [Test]
    public void ASaltyDishMakesYouThirstyAndAWellSeasonedOneDoesNot()
    {
        CraftHearthWork salty = Pot(1.0);
        salty.Place(Produce(CraftFoodKind.Root, "carrot", "Carrot", 0.3));
        salty.Season(G(CraftSeasonings.Salt), 30, -1, 1.0, out _);
        Simmer(salty, 1200, 0.8);
        CraftDish d = CraftKitchenServe.ServePot(salty).dish;
        CraftMealEffect thirst = Find(CraftMeal.Effects(d), CraftMealStat.ThirstDrain, CraftMeal.SaltyName);
        Assert.That(thirst, Is.Not.Null, d.name);
        Assert.That(thirst.amount, Is.GreaterThan(0), "thirst drains faster");
        Assert.That(CraftMeal.Salty(9), Is.EqualTo(0), "well seasoned food makes nobody thirsty");
        Assert.That(CraftMeal.Salty(30), Is.EqualTo(1));
        Assert.That(CraftMeal.Effects(SaltedSteak()).Exists(e => e.stat == CraftMealStat.ThirstDrain), Is.False);
    }

    // ------------------------------------------------------------------ the virtues
    private static CraftDish Seasoned(string id, double grams, double before, double after, CraftFoodKind kind = CraftFoodKind.Root, string what = "carrot")
    {
        CraftHearthWork w = Pot(1.0);
        w.Place(Produce(kind, what, what, 0.3));
        w.Season(G(CraftSeasonings.Salt), 9, -1, 1.0, out _);
        Simmer(w, before, 0.8);
        w.Season(G(id), grams, -1, 1.0, out _);
        Simmer(w, after, 0.8);
        return CraftKitchenServe.ServePot(w).dish;
    }

    [Test]
    public void FirePepperWarmsAndItsHeatOutlastsTheBoil()
    {
        CraftDish some = Seasoned("fire_pepper", 2, 600, 300);
        CraftDish more = Seasoned("fire_pepper", 5, 600, 300);
        Assert.That(some.warming, Is.GreaterThan(0f));
        Assert.That(more.warming, Is.GreaterThan(some.warming), "more pepper, more warmth");
        CraftMealEffect heat = Find(CraftMeal.Effects(more), CraftMealStat.BodyHeat, CraftMeal.WarmingName);
        Assert.That(heat, Is.Not.Null);
        Assert.That(heat.amount, Is.GreaterThan(0));
        // capsaicin does not boil off: an hour more at the boil leaves most of the warmth
        CraftDish long_ = Seasoned("fire_pepper", 5, 600, 3600);
        Assert.That(long_.warming, Is.GreaterThanOrEqualTo(more.warming * 0.6f), $"{long_.warming} against {more.warming}");
    }

    [Test]
    public void ChamomileCalmsBestAddedAtTheEnd()
    {
        CraftDish late = Seasoned("chamomile", 6, 1200, 300);
        CraftDish early = Seasoned("chamomile", 6, 60, 2700);
        Assert.That(late.calming, Is.GreaterThan(0f));
        Assert.That(early.calming, Is.LessThan(late.calming), "its scent - and its calm - boils away");
        CraftMealEffect calm = Find(CraftMeal.Effects(late), CraftMealStat.Sanity, CraftMeal.CalmingName);
        Assert.That(calm, Is.Not.Null);
        Assert.That(calm.amount, Is.GreaterThan(0));
    }

    [Test]
    public void MintCoolsAndSilverleafFeedsMana()
    {
        CraftDish cool = Seasoned("frostmint", 3, 300, 120, CraftFoodKind.Fruit, "apple");
        CraftMealEffect chill = Find(CraftMeal.Effects(cool), CraftMealStat.BodyHeat, CraftMeal.CoolingName);
        Assert.That(chill, Is.Not.Null, cool.name);
        Assert.That(chill.amount, Is.LessThan(0), "it takes body heat away");
        CraftDish mana = Seasoned("silverleaf", 2, 300, 300, CraftFoodKind.Leaf, "nettle");
        CraftMealEffect gain = Find(CraftMeal.Effects(mana), CraftMealStat.ManaGain, CraftMeal.ManaName);
        Assert.That(gain, Is.Not.Null, mana.name);
        Assert.That(gain.amount, Is.GreaterThan(0));
        Assert.That(CraftMeal.Effects(SaltedSteak()).Exists(e => e.name == CraftMeal.ManaName || e.name == CraftMeal.CoolingName), Is.False, "no herb, no virtue");
    }

    // ------------------------------------------------------------------ portions, settings, a full meal
    [Test]
    public void ASmallerPortionLastsLessAndGivesLess()
    {
        var full = new CraftDish { name = "Stewed apple", course = CraftCourse.Sweet, food = 40, weight = 0.4f, value = 1, taste = 0.9f };
        var small = full.Clone();
        small.food = 20;
        var tiny = full.Clone();
        tiny.food = 1;
        Assert.That(CraftMeal.Portion(full, null), Is.EqualTo(1));
        Assert.That(CraftMeal.Portion(small, null), Is.EqualTo(0.5).Within(1e-6));
        Assert.That(CraftMeal.Portion(tiny, null), Is.EqualTo(CraftMeal.LeastPortion));
        CraftMealEffect a = Find(CraftMeal.Effects(full), CraftMealStat.Sanity, CraftMeal.SweetName);
        CraftMealEffect b = Find(CraftMeal.Effects(small), CraftMealStat.Sanity, CraftMeal.SweetName);
        Assert.That(b.seconds, Is.EqualTo(a.seconds * 0.5f).Within(1f));
        Assert.That(b.amount, Is.EqualTo(a.amount * 0.5f).Within(0.1f), "half the comfort, at the same pace");
        // a percent effect lasts less but is as strong
        var steak = new CraftDish { name = "Steak", course = CraftCourse.Main, food = 20, weight = 0.3f, value = 1 };
        var big = steak.Clone();
        big.food = 40;
        Assert.That(Find(CraftMeal.Effects(steak), CraftMealStat.HealthGain).amount, Is.EqualTo(Find(CraftMeal.Effects(big), CraftMealStat.HealthGain).amount));
        Assert.That(Find(CraftMeal.Effects(steak), CraftMealStat.HealthGain).seconds, Is.LessThan(Find(CraftMeal.Effects(big), CraftMealStat.HealthGain).seconds));
        // a soup's portion is its bowl, not its food
        var broth = new CraftDish { name = "Bone broth", course = CraftCourse.Soup, food = 2, weight = 0.4f, value = 1 };
        Assert.That(CraftMeal.Portion(broth, null), Is.EqualTo(1));
    }

    [Test]
    public void TheSettingsShapeTheEffectsAndRawFoodHasNone()
    {
        var steak = new CraftDish { name = "Steak", course = CraftCourse.Main, food = 40, weight = 0.3f, value = 1 };
        var s = new CraftMealSettings { mainHealthGain = 40, mainSeconds = 120 };
        CraftMealEffect e = Find(CraftMeal.Effects(steak, s), CraftMealStat.HealthGain);
        Assert.That(e.amount, Is.EqualTo(40));
        Assert.That(e.seconds, Is.EqualTo(120));
        Assert.That(e.Line, Is.EqualTo("Main course: +40% health gains for 2 min"));
        Assert.That(CraftMeal.Effects(steak, new CraftMealSettings { enabled = false }), Is.Empty, "off: dishes only feed and slake");
        var raw = steak.Clone();
        raw.method = CraftDishMethod.Fresh;
        Assert.That(CraftMeal.Effects(raw), Is.Empty, "a raw sausage is no meal");
        var fat = steak.Clone();
        fat.course = CraftCourse.None;
        Assert.That(CraftMeal.Effects(fat), Is.Empty, "nor is a jar of fat");
        Assert.That(CraftMeal.Effects(null), Is.Empty);
        Assert.That(CraftMeal.Time(45), Is.EqualTo("45 s"));
        Assert.That(CraftMeal.Time(900), Is.EqualTo("15 min"));
        Assert.That(CraftMeal.Time(5400), Is.EqualTo("1.5 h"));
    }

    [Test]
    public void AFullMealNeedsAllFourCourses()
    {
        var running = new HashSet<string> { CraftMeal.MainName, CraftMeal.StapleName, CraftMeal.SoupName };
        Assert.That(CraftMeal.IsFullMeal(running), Is.False);
        running.Add(CraftMeal.DelightName("Venison stew"));
        Assert.That(CraftMeal.IsFullMeal(running), Is.False, "a delight is no course");
        running.Add(CraftMeal.SweetName);
        Assert.That(CraftMeal.IsFullMeal(running), Is.True);
        List<CraftMealEffect> feast = CraftMeal.FeastEffects();
        Assert.That(feast.TrueForAll(f => f.name == CraftMeal.FeastName), Is.True);
        Assert.That(feast.Exists(f => f.stat == CraftMealStat.Sanity && f.amount > 0), Is.True);
        Assert.That(CraftMeal.FeastEffects(new CraftMealSettings { enabled = false }), Is.Empty);
    }

    // ------------------------------------------------------------------ the dish text
    [Test]
    public void ADishOfTheFirstFormatKeepsItsTextItsIdAndNoMeal()
    {
        // a text written before meals existed, exactly as that version wrote it
        const string old = "d1|1|4|Venison stew|A stew.|deer_haunch|42.1|12|0.4|3.46|1500|0|0|venison|deer_haunch,potato";
        Assert.That(CraftDish.TryDecode(old, out CraftDish d), Is.True);
        Assert.That(d.format, Is.EqualTo(CraftDish.FirstVersion));
        Assert.That(d.Encode(), Is.EqualTo(old), "it writes back as it was");
        Assert.That(CraftDish.Matches(d.Id, old), Is.True, "so its id is the one it always had");
        Assert.That(d.course, Is.EqualTo(CraftCourse.None));
        Assert.That(CraftMeal.Effects(d), Is.Empty, "it feeds as it always did");
        CraftDish copy = d.Clone();
        copy.course = CraftCourse.Main;
        copy.taste = 1;
        copy.Normalise();
        Assert.That(copy.Encode(), Is.EqualTo(old), "a first-format dish cannot carry a meal");
        Assert.That(CraftDish.TryDecode("d1" + old.Substring(2) + "|0", out _), Is.False);
    }

    [Test]
    public void AMealDishTextRoundTripsAndOnlyCanonicalTextIsAccepted()
    {
        var d = new CraftDish
        {
            form = CraftDishForm.Soup, method = CraftDishMethod.Stewed, name = "Carrot soup with chamomile", description = "A soup.", icon = "carrot",
            food = 5, drink = 16.6f, weight = 0.4f, value = 0.62f, course = CraftCourse.Soup, taste = 0.77f, salty = 0.1f, warming = 0.33f, calming = 0.5f, mana = 2f,
        };
        d.ingredients.Add("carrot");
        d.Normalise();
        Assert.That(d.format, Is.EqualTo(CraftDish.Version));
        Assert.That(d.taste, Is.EqualTo(0.75f), "shares to the nearest 0.05");
        Assert.That(d.warming, Is.EqualTo(0.35f));
        Assert.That(d.mana, Is.EqualTo(1f), "no more than whole");
        string text = d.Encode();
        Assert.That(text, Does.StartWith("d2|"));
        Assert.That(CraftDish.TryDecode(text, out CraftDish back), Is.True);
        Assert.That(back.Encode(), Is.EqualTo(text));
        Assert.That(back.course, Is.EqualTo(CraftCourse.Soup));
        Assert.That(back.calming, Is.EqualTo(0.5f));
        Assert.That(CraftDish.TryDecode(text.Replace("|3|0.75|", "|9|0.75|"), out _), Is.False, "no such course");
        Assert.That(CraftDish.TryDecode(text.Replace("|0.75|", "|0.77|"), out _), Is.False, "a share between steps is not canonical");
        Assert.That(CraftDish.TryDecode(text.Replace("|0.75|", "|1.5|"), out _), Is.False, "more than whole");
        Assert.That(CraftDish.TryDecode("d1" + text.Substring(2), out _), Is.False, "a meal text is not read as a first-format one");
        Assert.That(CraftDish.TryDecode(text.Replace("|3|0.75|0.1|0.35|0|0.5|1|", "|"), out _), Is.False, "a second-format text needs its meal");
    }
}
#endif
