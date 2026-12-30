#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// The cook's senses (pure C#): every cue is read off the heat model's state, and practice decides what is noticed. The expected
/// orders are the kitchen's own: a hotter pan sizzles louder, fat shimmers before it smokes, burning is smelt before it is seen
/// (sooner by a practised nose), a pot's surface goes from steaming to trembling to simmering to boiling as it heats.
/// </summary>
public class CraftSensesTests
{
    private const double Novice = 0.1, Journeyman = 0.4, Master = 0.9;

    private static CraftCookPiece Steak(double kg = 0.3, string cut = "backstrap")
    {
        var p = CraftCookPiece.Raw("deer_backstrap", "Backstrap", 1, CraftFoodProfiles.ForFlesh(CraftFoodKind.Meat, cut), kg, CraftCut.Slices, 5, 0.8);
        p.source = new CraftKitchenIngredient { itemId = "deer_backstrap", name = "Backstrap", meat = "venison", part = "backstrap", food = 30, weight = kg, value = 4, lifeMinutes = 600 };
        p.source.codes.Add(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, HarvestItemCode.Steps));
        return p;
    }

    /// <summary>A pan brought to about <paramref name="celsius"/>, a steak laid in it and the pan held there for <paramref name="seconds"/>.</summary>
    private static CraftHearthWork PanAt(double celsius, double seconds, out CraftCookPiece steak, bool fat = false)
    {
        var w = new CraftHearthWork(CraftCookVessel.Pan, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.15);
        for (int i = 0; i < 1800 && w.panT < celsius; i++) w.Advance(1);
        if (fat) w.Season(CraftSeasonings.Get("tallow"), 15, -1, 1.0, out _);
        steak = Steak();
        w.Place(steak);
        Hold(w, celsius, seconds);
        return w;
    }

    private static void Hold(CraftHearthWork w, double celsius, double seconds)
    {
        for (int s = 0; s < (int)seconds; s++)
        {
            w.Advance(1);
            if (w.panT > celsius + 8 && w.height < 0.45) w.Hang(w.height + 0.02);
            else if (w.panT < celsius - 8 && w.height > 0.05) w.Hang(w.height - 0.02);
        }
    }

    private static CraftSense Find(List<CraftSense> cues, string words)
    {
        foreach (CraftSense c in cues)
            if (c.text.IndexOf(words, StringComparison.Ordinal) >= 0) return c;
        return null;
    }

    private static string All(List<CraftSense> cues)
    {
        var parts = new List<string>();
        foreach (CraftSense c in cues) parts.Add($"[{c.kind}/{c.urgency}] {c.text}");
        return string.Join(" ", parts);
    }

    private static int Loudness(List<CraftSense> cues)
    {
        CraftSense c = Find(cues, "sizzle") ?? Find(cues, "hiss");
        if (c == null) return 0;
        return c.text.StartsWith("A loud") ? 4 : c.text.StartsWith("A steady") ? 3 : c.text.StartsWith("A gentle") ? 2 : 1;
    }

    // ------------------------------------------------------------------ the pan
    [Test]
    public void AHotPanSizzlesAndACoolOneIsSilent()
    {
        CraftHearthWork hot = PanAt(210, 60, out _);
        List<CraftSense> heard = CraftSenses.Read(hot, Novice);
        Assert.That(Find(heard, "sizzle"), Is.Not.Null, All(heard));
        Assert.That(Find(heard, "sizzle").kind, Is.EqualTo(CraftSenseKind.Sound));

        var cool = new CraftHearthWork(CraftCookVessel.Pan, 20);
        cool.AddWood();
        cool.Hang(0.45);
        cool.Advance(120);
        cool.Place(Steak());
        cool.Advance(30);
        Assume.That(cool.panT, Is.LessThan(100));
        CraftSense practised = Find(CraftSenses.Read(cool, Journeyman), "Not a sound");
        Assert.That(practised, Is.Not.Null);
        Assert.That(practised.urgency, Is.EqualTo(1));
        Assert.That(Find(CraftSenses.Read(cool, Novice), "quietly").urgency, Is.EqualTo(0));
    }

    [Test]
    public void TheHotterThePanTheLouderTheSizzle()
    {
        int warm = Loudness(CraftSenses.Read(PanAt(150, 45, out _), Novice));
        int hot = Loudness(CraftSenses.Read(PanAt(270, 45, out _), Novice));
        Assert.That(warm, Is.GreaterThan(0));
        Assert.That(hot, Is.GreaterThan(warm));
    }

    [Test]
    public void AnExpertJudgesThePansHeatByItsSoundAndANoviceDoesNot()
    {
        CraftHearthWork w = PanAt(210, 45, out _);
        CraftSense expert = Find(CraftSenses.Read(w, Master), "by the sound");
        Assert.That(expert, Is.Not.Null);
        int at = expert.text.IndexOf("about ", StringComparison.Ordinal) + 6;
        int said = int.Parse(expert.text.Substring(at, expert.text.IndexOf(' ', at) - at));
        Assert.That(said, Is.EqualTo(w.panT).Within(10));
        Assert.That(All(CraftSenses.Read(w, Novice)), Does.Not.Contain("°C"));
    }

    [Test]
    public void FatShimmersBeforeItSmokes()
    {
        CraftHearthWork w = PanAt(175, 20, out _, fat: true);
        Assume.That(w.panT, Is.InRange(CraftCooking.SmokePoint - 30, CraftCooking.SmokePoint - 0.01));
        Assert.That(Find(CraftSenses.Read(w, Journeyman), "shimmers").urgency, Is.EqualTo(1), "a practised cook knows it is close to smoking");
        Assert.That(Find(CraftSenses.Read(w, Novice), "shimmers").urgency, Is.EqualTo(0));
        Hold(w, 235, 60);
        Assume.That(w.panT, Is.GreaterThanOrEqualTo(CraftCooking.SmokePoint));
        Assert.That(Find(CraftSenses.Read(w, Novice), "smok").urgency, Is.EqualTo(2));
    }

    [Test]
    public void BurningIsSmeltBeforeItIsSeenAndSoonerByAPractisedNose()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pan, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.08);
        w.Advance(120);
        CraftCookPiece p = Steak();
        w.Place(p);
        int practised = -1, novice = -1;
        double charWhenNoviceSmelt = -1;
        for (int s = 1; s <= 900 && novice < 0; s++)
        {
            w.Advance(1);
            if (practised < 0 && Find(CraftSenses.Read(w, Journeyman), "burnt smell") != null) practised = s;
            if (novice < 0 && Find(CraftSenses.Read(w, Novice), "burning") != null) { novice = s; charWhenNoviceSmelt = p.Char; }
        }
        Assert.That(practised, Is.GreaterThan(0));
        Assert.That(novice, Is.GreaterThan(0));
        Assert.That(practised, Is.LessThan(novice));
        Assert.That(charWhenNoviceSmelt, Is.LessThan(1.0), "even a novice smells it before the piece is charred");
        Assert.That(w.events, Has.Member("Something smells burnt!"));
    }

    [Test]
    public void BeadsOfJuiceRiseOnTheTopOnceTheHeatHasComeThrough()
    {
        CraftHearthWork w = PanAt(210, 0, out CraftCookPiece p);
        double coreWhenSeen = -1;
        bool noviceSaw = false;
        for (int s = 1; s <= 600 && coreWhenSeen < 0; s++)
        {
            Hold(w, 210, 1);
            if (Find(CraftSenses.Read(w, Journeyman), "Beads of juice") != null) coreWhenSeen = p.CoreNow;
            noviceSaw |= Find(CraftSenses.Read(w, Novice), "Beads of juice") != null;
        }
        Assert.That(coreWhenSeen, Is.GreaterThanOrEqualTo(42), "the heat has come through to the middle");
        Assert.That(noviceSaw, Is.False, "a novice does not notice it");
        Assert.That(Find(CraftSenses.Read(w, Master), "Beads of juice").text, Does.EndWith("turn it now."));
    }

    [Test]
    public void AHoneyGlazeSmellsOfCaramel()
    {
        CraftHearthWork w = PanAt(200, 0, out CraftCookPiece p);
        w.Season(CraftSeasonings.Get("honey"), 15, 0, 1.0, out _);
        Hold(w, 200, 60);
        CraftSense c = Find(CraftSenses.Read(w, Journeyman), "caramel");
        Assert.That(c, Is.Not.Null);
        Assert.That(c.kind, Is.EqualTo(CraftSenseKind.Smell));
        Assert.That(c.urgency, Is.EqualTo(1), "a practised cook knows sugar burns soon after");
    }

    // ------------------------------------------------------------------ the pot
    [Test]
    public void APotsSurfaceTellsItsHeatAsItComesToTheBoil()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.25);
        w.AddWater(2);
        var seen = new List<string>();
        for (int s = 0; s < 3600 && !w.Boiling; s += 10)
        {
            w.Advance(10);
            foreach (CraftSense c in CraftSenses.Read(w, Journeyman))
            {
                string key = c.text.Contains("Wisps") ? "steam" : c.text.Contains("trembles") ? "tremble" : c.text.Contains("simmer") ? "simmer" : c.text.Contains("boil") ? "boil" : "";
                if (key.Length > 0 && !seen.Contains(key)) seen.Add(key);
            }
        }
        w.Advance(10);
        foreach (CraftSense c in CraftSenses.Read(w, Journeyman))
            if (c.text.Contains("boil") && !seen.Contains("boil")) seen.Add("boil");
        Assert.That(seen, Is.EqualTo(new List<string> { "steam", "tremble", "simmer", "boil" }));
    }

    [Test]
    public void AHardBoilUnderALidRattlesIt()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.05);
        w.AddWater(1.0);
        w.Lid(true);
        for (int s = 0; s < 3600 && !w.rolling; s += 10) w.Advance(10);
        Assume.That(w.rolling, Is.True, "a hot fire under a small pot boils it hard");
        CraftSense c = Find(CraftSenses.Read(w, Novice), "lid rattles");
        Assert.That(c, Is.Not.Null);
        Assert.That(c.kind, Is.EqualTo(CraftSenseKind.Sound));
    }

    [Test]
    public void ScumIsSeenAndAPractisedCookKnowsToSkimIt()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.25);
        w.AddWater(2);
        w.Place(Steak(1.0, "shank"));
        for (int s = 0; s < 3600 && w.scum < 0.5; s += 30) { w.Advance(30); if (w.fire.fuel < 2) w.AddWood(); }
        Assume.That(w.scum, Is.GreaterThanOrEqualTo(0.5));
        Assert.That(Find(CraftSenses.Read(w, Journeyman), "skim it off").urgency, Is.EqualTo(1));
        Assert.That(Find(CraftSenses.Read(w, Novice), "Grey foam").urgency, Is.EqualTo(0));
        Assert.That(w.events, Has.Member("Grey scum rises on the pot."));
        w.Skim();
        Assert.That(Find(CraftSenses.Read(w, Journeyman), "scum"), Is.Null);
    }

    [Test]
    public void APotCatchingOnTheBottomIsSmeltBeforeItBurns()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
        w.AddWood(); w.AddWood(); w.AddWood();
        w.Hang(0.2);
        w.AddWater(1.0);
        var barley = CraftCookPiece.Raw("barley", "Barley", 4, CraftFoodProfiles.ForProduce(CraftFoodKind.Grain, "barley"), 0.5, CraftCut.Whole, 15, 0.7);
        w.Place(barley);
        double practised = -1, novice = -1;
        for (int s = 0; s < 4 * 3600 && novice < 0; s += 10)
        {
            w.Advance(10); // never stirred
            if (w.fire.fuel < 2) w.AddWood();
            if (w.water < 0.3) w.AddWater(0.3);
            if (practised < 0 && Find(CraftSenses.Read(w, Journeyman), "catch") != null) practised = w.scorch;
            if (novice < 0 && Find(CraftSenses.Read(w, Novice), "catch") != null) novice = w.scorch;
        }
        Assert.That(practised, Is.GreaterThan(0));
        Assert.That(novice, Is.GreaterThan(practised), "a practised nose catches it sooner");
        Assert.That(novice, Is.LessThan(1.0), "smelt before the pot is burnt");
    }

    // ------------------------------------------------------------------ order and the screen
    [Test]
    public void TheMostPressingCuesComeFirstAndThereAreNoMoreThanSix()
    {
        CraftHearthWork w = PanAt(300, 300, out _, fat: true);
        List<CraftSense> cues = CraftSenses.Read(w, Master);
        Assert.That(cues.Count, Is.InRange(1, CraftSenses.MostCues));
        for (int i = 1; i < cues.Count; i++)
            Assert.That(cues[i].urgency, Is.LessThanOrEqualTo(cues[i - 1].urgency), All(cues));
        Assert.That(cues[0].urgency, Is.EqualTo(2), All(cues));
        Assert.That(CraftSenses.Read(null, 1).Count, Is.EqualTo(0));
        Assert.That(CraftSenses.Read(w, double.NaN), Is.Not.Null);
    }

    [Test]
    public void TheScreenCarriesTheSensesAndTheSpiceBoxAndRoundTrips()
    {
        CraftHearthWork w = PanAt(210, 60, out _);
        w.Fill("sage", 20);
        w.Fill(CraftSeasonings.Salt, 100);
        w.Fill("not-a-seasoning", 5);
        CraftKitchenView v = CraftKitchenView.Of(w, false, "", 20, Journeyman);
        Assert.That(v.senses.Count, Is.GreaterThan(0));
        Assert.That(v.box.Count, Is.EqualTo(2), "only seasonings the kitchen knows are shown");
        Assert.That(v.box[0].Key, Is.EqualTo("sage"), "in the order of their ids");
        Assert.That(v.box[0].Value, Is.EqualTo(200), "tenths of a gram");
        Assert.That(v.box[1].Key, Is.EqualTo(CraftSeasonings.Salt));
        Assert.That(v.box[1].Value, Is.EqualTo(1000));
        string text = v.Encode();
        Assert.That(CraftKitchenView.TryDecode(text, out CraftKitchenView back), Is.True);
        Assert.That(back.Encode(), Is.EqualTo(text));
        Assert.That(back.senses[0].text, Is.EqualTo(v.senses[0].text));
        Assert.That(back.box[1].Value, Is.EqualTo(1000));
        // a screen out of order, with a seasoning nobody knows, or a cue past the most pressing, is not one canonical screen
        Assert.That(CraftKitchenView.TryDecode(text.Replace("|salt|", "|zzz|"), out _), Is.False);
        Assert.That(CraftKitchenView.TryDecode(text.Replace("|" + v.senses[0].urgency + "|" + Esc(v.senses[0].text), "|7|" + Esc(v.senses[0].text)), out _), Is.False);
        Assert.That(CraftKitchenView.TryDecode("k1" + text.Substring(2), out _), Is.False, "the old screen is not read as this one");
    }

    private static string Esc(string s) => s.Replace("%", "%25").Replace("|", "%7C");

    [Test]
    public void TheSpiceBoxHoldsAJarOfEachAndADozenKinds()
    {
        var w = new CraftHearthWork(CraftCookVessel.Pan, 20);
        Assert.That(w.Fill("sage", CraftHearthWork.MostOfASpice + 500), Is.True);
        Assert.That(w.InBox("sage"), Is.EqualTo(CraftHearthWork.MostOfASpice));
        Assert.That(w.Fill("sage", 1), Is.False, "the jar is full");
        for (int i = 0; i < 20; i++) w.Fill("s" + i, 10);
        Assert.That(w.box.Count, Is.EqualTo(CraftHearthWork.MostSpices));
    }

    [Test]
    public void AHandNeverTakesMoreThanTheJarHolds()
    {
        // a novice's hand measures up to a third over: with 2 g left in the jar, 2 g is all that can go in
        CraftSeasoning salt = CraftSeasonings.Get(CraftSeasonings.Salt);
        for (int i = 0; i < 40; i++)
        {
            var w = new CraftHearthWork(CraftCookVessel.Pot, 20);
            w.AddWater(1.0);
            w.Season(salt, 2, CraftKitchenSteps.WholePot, 0.0, out double used, 2.0);
            Assert.That(used, Is.LessThanOrEqualTo(2.0 + 1e-12));
            Assert.That(used, Is.GreaterThan(0));
        }
        var empty = new CraftHearthWork(CraftCookVessel.Pot, 20);
        empty.AddWater(1.0);
        Assert.That(empty.Season(salt, 2, CraftKitchenSteps.WholePot, 0.0, out double none, 0.0), Does.Contain("no salt"));
        Assert.That(none, Is.EqualTo(0));
        // milk poured from a jug with only 300 g left: 300 g, not the cup and a half asked for
        var pot = new CraftHearthWork(CraftCookVessel.Pot, 20);
        pot.Season(CraftSeasonings.Get(CraftMilk.Id), 375, CraftKitchenSteps.WholePot, 0.0, out double poured, 300.0);
        Assert.That(poured, Is.LessThanOrEqualTo(300.0 + 1e-9));
        Assert.That(pot.milk, Is.EqualTo(poured / 1000.0).Within(1e-9));
    }
}
#endif
