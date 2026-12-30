using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A kind of dish in the cook's book: one note however often it is served and however it turned out.</summary>
[Serializable]
public class CraftCookNote
{
    [Tooltip("The kind of dish, plainly: 'grilled venison haunch', 'carrot soup', 'bone broth'.")]
    public string family = "";
    [Tooltip("The course it makes in a meal (main, staple, soup, sweet).")]
    public CraftCourse course;
    public int timesServed;
    [Tooltip("The best cooking score yet (0 - 1) and the best taste (0 - 1).")]
    public float bestScore, bestTaste;
    [Tooltip("What the best one was called.")]
    public string bestName = "";
    public long firstUtc, lastUtc;
}

/// <summary>
/// The cook's book (kept in the crafting journal, JsonUtility-friendly): the dishes they have served, by kind; the feats they
/// have done; the seasonings they have tasted in their own dishes. Bounded: the least served of a full book makes room.
/// </summary>
[Serializable]
public class CraftCookbookData
{
    public List<CraftCookNote> dishes = new List<CraftCookNote>();
    [Tooltip("Feats done (ids, see CraftCookbook.Feats).")]
    public List<string> feats = new List<string>();
    [Tooltip("Seasonings that came through in a dish the cook served (ids).")]
    public List<string> seasonings = new List<string>();
    [Tooltip("Dishes served in all (each serving at the hearth; jars of fat are not dishes).")]
    public int served;

    /// <summary>The most kinds of dish the book keeps, the most seasonings (the catalogue is smaller), the longest family name.</summary>
    public const int MaxDishes = 80, MaxSeasonings = 40, MaxFamily = 60;

    /// <summary>Puts right what an older or hand-edited journal holds: missing lists, unknown feats, too many notes.</summary>
    public void Repair()
    {
        dishes ??= new List<CraftCookNote>();
        feats ??= new List<string>();
        seasonings ??= new List<string>();
        dishes.RemoveAll(n => n == null || string.IsNullOrEmpty(n.family));
        while (dishes.Count > MaxDishes) dishes.RemoveAt(CraftCookbook.Weakest(this));
        feats.RemoveAll(f => CraftCookbook.Feat(f) == null);
        for (int i = feats.Count - 1; i > 0; i--)
            if (feats.IndexOf(feats[i]) < i) feats.RemoveAt(i);
        seasonings.RemoveAll(string.IsNullOrEmpty);
        if (seasonings.Count > MaxSeasonings) seasonings.RemoveRange(MaxSeasonings, seasonings.Count - MaxSeasonings);
        if (served < 0) served = 0;
    }
}

/// <summary>A feat a cook does once and keeps: its id, its title and what it was.</summary>
public sealed class CraftCookFeat
{
    public readonly string id, title, text;

    public CraftCookFeat(string id, string title, string text)
    {
        this.id = id;
        this.title = title;
        this.text = text;
    }
}

/// <summary>
/// What one dish showed as it was served: the feats it does and the lessons its mistakes teach. Worked out by the serving
/// itself (<see cref="CraftKitchenServe"/>), before the pot is emptied.
/// </summary>
public sealed class CraftCookReview
{
    public readonly List<string> feats = new List<string>();
    public readonly List<string> lessons = new List<string>();

    public void Feat(string id)
    {
        if (!feats.Contains(id)) feats.Add(id);
    }

    public void Lesson(string id)
    {
        if (!lessons.Contains(id)) lessons.Add(id);
    }
}

/// <summary>What filing a dish in the cookbook did: the lines for the cook, the feats newly done, the practice it is worth.</summary>
public sealed class CraftCookRecord
{
    public readonly List<string> lines = new List<string>();
    public readonly List<string> feats = new List<string>();
    /// <summary>The first dish of its kind in the book; the best of its kind yet (not the first).</summary>
    public bool newDish, best;
    /// <summary>Experience in cookery the dish and its feats are worth (<see cref="CraftCookbook.Record"/>).</summary>
    public double experience;
}

/// <summary>
/// The cookbook: what a cook has made, done and learnt at the hearth.
/// <para><b>Dishes.</b> Every serving is filed under its kind (<see cref="CraftDishServing.family"/>: "grilled venison haunch",
/// "carrot soup" - the dish's name without how it turned out), with how often it was served and the best one yet.</para>
/// <para><b>Feats</b> (<see cref="Feats"/>) are done once and kept: real technique (a medium-rare steak under a brown crust, a
/// tough cut stewed until it falls apart, a broth skimmed and simmered clear, a pot saved from too much salt), the seasonings'
/// virtues, a full book - and the odd honest failure (a burnt offering).</para>
/// <para><b>Lessons</b> (<see cref="Lessons"/>) are insights in the crafting journal, each taught once, when the cook makes the
/// mistake: what really happened, in kitchen science (germs and trichinae, carry-over heat, the Maillard reaction, collagen,
/// smoke points, scum and cloudy stock, pectin, salt).</para>
/// <para><b>Practice.</b> A served dish is finished work in cookery: <c>per dish × (0.5 + score) × work × 1 / (1 + times
/// served / repeats halve)</c> - the crafting mastery's own rule for items - where a piece is a quarter of an ordinary item's
/// work by its portion and a pot from three tenths to seven tenths by how many different things went in and how many bowls
/// it gave (tuning values). Variety teaches; the same quick dish again and again does not. Each new feat teaches like an
/// insight.</para>
/// </summary>
public static class CraftCookbook
{
    // ------------------------------------------------------------------ the feats
    public static readonly IReadOnlyList<CraftCookFeat> Feats = new List<CraftCookFeat>
    {
        new CraftCookFeat("first_dish", "First dish", "you served your first dish"),
        new CraftCookFeat("perfect_sear", "The perfect sear", "pink in the middle - rare or medium-rare - under a golden-brown crust, nothing burnt"),
        new CraftCookFeat("low_and_slow", "Low and slow", "a tough cut cooked until its gristle melted and it fell apart"),
        new CraftCookFeat("golden_cracklings", "Golden cracklings", "fat cooked until its grease ran out and it crisped golden"),
        new CraftCookFeat("blood_pudding", "Blood pudding", "blood cooked gently until it set"),
        new CraftCookFeat("nose_to_tail", "Nose to tail", "an organ cooked well and safely: nothing of the animal wasted"),
        new CraftCookFeat("cooked_through", "Cooked through", "flesh that can carry trichinae, cooked until none could live in it"),
        new CraftCookFeat("tender_crisp", "Tender-crisp", "vegetables taken off the heat while still tender-crisp"),
        new CraftCookFeat("plump_sausage", "Plump and whole", "a sausage cooked through without bursting its casing"),
        new CraftCookFeat("clear_broth", "Clear as amber", "a rich bone broth, skimmed and simmered so it stayed clear"),
        new CraftCookFeat("hearty_stew", "Hearty stew", "a good stew of three different things or more"),
        new CraftCookFeat("saved_the_pot", "Saved the pot", "you tasted a pot too salty, and put it right"),
        new CraftCookFeat("seasoned_to_taste", "Seasoned to taste", "a dish a taster could hardly fault"),
        new CraftCookFeat("tasters_spoon", "The taster's spoon", "you tasted a pot three times as it cooked, and it showed"),
        new CraftCookFeat("fire_in_the_belly", "Fire in the belly", "a dish hot enough to warm you through"),
        new CraftCookFeat("cool_as_frost", "Cool as frost", "a dish cool enough to fight the heat"),
        new CraftCookFeat("calm_in_a_bowl", "Calm in a bowl", "a dish fragrant enough to soothe"),
        new CraftCookFeat("mages_supper", "A mage's supper", "a dish rich enough in silverleaf or moonbloom to feed the mind"),
        new CraftCookFeat("sweet_tooth", "Sweet tooth", "a sweet dish a taster loved"),
        new CraftCookFeat("burnt_offering", "Burnt offering", "you served something burnt black - every cook does, once"),
        new CraftCookFeat("cooks_tour", "A cook's tour", "ten different dishes in your cookbook"),
        new CraftCookFeat("banquet", "A banquet's worth", "twenty-five different dishes in your cookbook"),
        new CraftCookFeat("spice_box", "A spice box", "five different seasonings tasted in your own dishes"),
        new CraftCookFeat("spice_road", "The spice road", "ten different seasonings tasted in your own dishes"),
        new CraftCookFeat("four_courses", "Four courses", "a main course, a staple, a soup and a sweet in your cookbook"),
        new CraftCookFeat("signature_dish", "Signature dish", "one dish served ten times, the best of them excellent"),
        new CraftCookFeat("perfect_egg", "The perfect egg", "a white set all through round a runny or jammy yolk, nothing burnt"),
        new CraftCookFeat("soft_scramble", "Soft and creamy", "eggs stirred over a gentle heat into soft, creamy curds"),
        new CraftCookFeat("cheesemaker", "Cheesemaker", "hot milk and a splash of acid, curdled into fresh cheese"),
    };

    private static readonly Dictionary<string, CraftCookFeat> featById = ById();

    private static Dictionary<string, CraftCookFeat> ById()
    {
        var d = new Dictionary<string, CraftCookFeat>(StringComparer.Ordinal);
        foreach (CraftCookFeat f in Feats) d[f.id] = f;
        return d;
    }

    /// <summary>The feat <paramref name="id"/>, or null.</summary>
    public static CraftCookFeat Feat(string id) => !string.IsNullOrEmpty(id) && featById.TryGetValue(id, out CraftCookFeat f) ? f : null;

    // ------------------------------------------------------------------ the lessons
    /// <summary>
    /// The kitchen's insights (id → what the cook now understands), taught once each when the mistake is made; they join the crafting
    /// journal's insights and are practice in cookery. The numbers in them are the usual published ones: 70 °C for two minutes at the
    /// centre (the UK Food Standards Agency's rule for cooking meat safely), 71 °C for game that can carry trichinae (the USDA's), the
    /// Maillard reaction quick above about 140 °C, collagen melting over hours just below the boil, animal fats smoking at about 190 °C;
    /// eggs and milk as McGee gives them (On Food and Cooking, 2004, chapters 1 and 2 - see <see cref="CraftEggs"/> and <see cref="CraftMilk"/>).
    /// </summary>
    public static readonly Dictionary<string, string> Lessons = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["cook_germs"] = "Germs on meat die by heat and time: 70 °C at the centre for two minutes kills them. On a whole cut they live only on its surface, so a well-seared steak may be rare inside; minced meat, sausages, the organs of the gut and birds carry them all through, and must be cooked through.",
        ["cook_trichinae"] = "The flesh of pigs, boars, bears and wolves can carry trichinae, tiny worms coiled in the muscle. Only heat right through kills them - cook such meat to 71 °C at the centre - and do not trust freezing: the bear's kind survives it.",
        ["cook_carryover"] = "Meat lifted off the heat goes on cooking: its hot outside keeps warming its middle, a few degrees in a steak, more in a thick roast. Take it off a little before it is done, and let it rest.",
        ["cook_charred"] = "Browning is sugars and proteins reacting in dry heat - the Maillard reaction, quick above about 140 °C. Push on and they char to bitter carbon: turn the piece sooner, or move it off the fiercest heat.",
        ["cook_maillard"] = "A wet surface cannot brown: until its water has boiled away it stays near 100 °C, and browning wants 140 °C and more. Pat the meat dry, heat the iron until a drop of water skitters across it, and do not crowd the pan.",
        ["cook_collagen"] = "Tough cuts - shoulder, shank, neck - are bound by collagen, which only long, moist heat melts into gelatine: hours just below the boil. Fried quickly they stay tough; stewed slowly they fall apart.",
        ["cook_overcooked"] = "A lean, tender cut cooked well done dries and toughens: as it passes about 65 °C its muscle fibres shrink and squeeze out their juice. Lean meat that is safe pink is best taken off pink.",
        ["cook_mushy"] = "Vegetables boiled too long turn to mush: the pectin that glues their cells together breaks down in the heat. Take them off while the middle still resists the knife a little.",
        ["cook_burst"] = "A sausage packed tight bursts when the water inside it boils: poach sausages gently, below the boil, and brown them afterwards if you like.",
        ["cook_oversalted"] = "Salt cannot be taken out of a dish, only spread thinner: add water, or more of what is in it. A potato does not soak salt up - it only dilutes it with its own water. Taste as you go, and salt a little at a time.",
        ["cook_scum"] = "The grey scum on a pot is protein the heat drives out of meat and bones. Skim it off as it rises: left on, it is churned back in and muddies the broth.",
        ["cook_hard_boil"] = "A stock kept at a rolling boil turns cloudy: the churning beats fat and fine protein into it. Keep it at a bare simmer, the surface just trembling, and it stays clear.",
        ["cook_scorch"] = "A thick pot left unstirred catches: the solids settle on the hot bottom, where no water holds them at 100 °C, and burn. Stir it, and keep the fire under it low.",
        ["cook_smoke_point"] = "Fat heated past its smoke point - about 190 °C for lard and tallow - breaks down: it smokes and turns acrid, and so does what is cooked in it. Lower the heat before the fat smokes.",
        ["cook_variety"] = "The same dish twice is never as good as the first plate: the senses tire of one flavour long before the stomach is full (sensory-specific satiety). A meal of different dishes delights more.",
        ["cook_green_ring"] = "An egg boiled too long turns rubbery, its yolk dry and crumbly and ringed grey-green: the hot white gives off sulphur, which meets the iron of the yolk. Lift eggs out in time - about ten minutes makes them hard - and cool them in cold water.",
        ["cook_rubbery_eggs"] = "Egg sets in steps: the white from about 62 °C, the yolk thickening at 65 and setting at 70. Hotter and longer, its proteins tighten and squeeze their water out, and it turns rubbery and weeps. Cook eggs gently and take them off while they are still soft: they finish on the plate.",
        ["cook_runny_white"] = "Fried sunny side up, the top of an egg's white sees no heat but what climbs up through it, and stays clear and runny. Cover the pan for a minute to steam it, spoon the hot fat over it, or turn the egg over.",
        ["cook_boil_over"] = "Milk boils over because its proteins hold the bubbles of the boil as foam - and a skin on top traps them - so it climbs the pot in seconds. Stir it, keep it below a rolling boil, and never leave it.",
        ["cook_curdled"] = "Acid and hard heat curdle milk: its casein clumps into curds in thin whey. On purpose, with a splash of vinegar in hot milk, that makes fresh cheese; by accident it splits a soup. With anything sour in the pot, add the milk late and keep it below the boil.",
    };

    /// <summary>Is <paramref name="id"/> one of the kitchen's lessons?</summary>
    public static bool IsLesson(string id) => !string.IsNullOrEmpty(id) && Lessons.ContainsKey(id);

    // ------------------------------------------------------------------ the thresholds (tuning values unless they say otherwise)
    /// <summary>A tough cut: its connective tissue on the kitchen's collagen scale (a shoulder 1.1, shanks and neck 1.6 - 1.8).</summary>
    public const double ToughCut = 1.0;
    /// <summary>A lean, tender cut (a tenderloin 0.15, a haunch 0.7): one that is best not cooked well done.</summary>
    public const double TenderCut = 0.6;
    /// <summary>Degrees the middle rose while it rested that a cook notices (a steak typically gains 3 - 5 °C).</summary>
    public const double CarryOver = 2.0;
    /// <summary>Burnt on a piece (<see cref="CraftCookPiece.Char"/>) that teaches, and that is black.</summary>
    public const double Scorched = 0.5, Black = 1.0;
    /// <summary>A pot's scorch, smoked fat and scum that teach (<see cref="CraftHearthWork"/>); its hard boil, seconds, that clouds it.</summary>
    public const double PotLesson = 0.3, Cloudy = 900;
    /// <summary>A rich broth's gelatine share (it sets to a jelly when cold).</summary>
    public const double RichBroth = 0.02;
    /// <summary>A taste a taster can hardly fault; one they love; a sweet they love.</summary>
    public const double Faultless = 0.85, Loved = 0.75, SweetLoved = 0.7;
    /// <summary>The virtue (<see cref="CraftMeal"/>) a feat wants: fire, and the fragrant ones.</summary>
    public const double Fiery = 0.7, Fragrant = 0.6;
    /// <summary>A good dish (its cooking score) for the feats that want one; an excellent one for a signature dish.</summary>
    public const double Good = 0.6, Fair = 0.5, Excellent = 0.85;
    /// <summary>Tastings that make a taster's spoon; different things that make a hearty stew.</summary>
    public const int Tastings = 3, HeartyKinds = 3;
    /// <summary>The book's sizes for the feats: a cook's tour, a banquet; a spice box, the spice road; a signature dish's servings.</summary>
    public const int Tour = 10, Banquet = 25, SpiceBox = 5, SpiceRoad = 10, Signature = 10;
    /// <summary>
    /// The work a dish is against an ordinary crafted item (tuning values): a piece, at a full portion; a pot of one thing, and what each
    /// more different thing adds (up to four more); the bowls that make a pot's full work.
    /// </summary>
    public const double PieceWork = 0.25, PotWork = 0.3, KindWork = 0.1, FullPot = 2;
    /// <summary>The best of a kind is announced when it beats the last best by this much.</summary>
    public const double Better = 0.05;

    // ------------------------------------------------------------------ reviewing a dish
    /// <summary>
    /// What a piece served on its own shows (<paramref name="s"/>: its serving, the method already decided; <paramref name="w"/>: its
    /// hearth, when there is one).
    /// </summary>
    public static CraftCookReview ReviewPiece(CraftCookPiece p, CraftDishServing s, CraftHearthWork w = null)
    {
        var r = new CraftCookReview();
        if (p == null || s?.dish == null)
            return r;
        CraftFoodKind k = p.food.kind;
        CraftDishMethod m = s.dish.method;
        bool dry = m == CraftDishMethod.Grilled || m == CraftDishMethod.PanFried || m == CraftDishMethod.Seared || m == CraftDishMethod.Fried;
        bool undercooked = CraftKitchenServe.IsUndercooked(p);
        bool black = (k == CraftFoodKind.Egg ? Math.Max(p.charA, p.charB) : p.Char) >= Black; // a fried egg burns underneath only
        double core = p.CorePeak;
        CraftBrowning colour = CraftCooking.BrowningOf(p.Brown, p.Char);
        CraftDoneness done = CraftCooking.DonenessOf(core);
        bool flesh = k == CraftFoodKind.Meat || k == CraftFoodKind.Organ || k == CraftFoodKind.Sausage;
        switch (k)
        {
            case CraftFoodKind.Meat:
            case CraftFoodKind.Organ:
            {
                CraftTexture tex = CraftCooking.FleshTexture(p.Toughness, p.food.collagen, p.CollagenLeft);
                // pink inside under a crust that is golden to brown (darker is past its best, and a fierce heat gets there before the middle is
                // pink: a moderate heat and a rest on the board, the carry-over finishing it, is how it is done)
                if (k == CraftFoodKind.Meat && (m == CraftDishMethod.Grilled || m == CraftDishMethod.PanFried)
                    && (done == CraftDoneness.Rare || done == CraftDoneness.MediumRare)
                    && (colour == CraftBrowning.Golden || colour == CraftBrowning.Browned) && !undercooked)
                    r.Feat("perfect_sear");
                if (p.food.collagen >= ToughCut && (tex == CraftTexture.FallingApart || tex == CraftTexture.Tender) && !undercooked && !black)
                    r.Feat("low_and_slow");
                if (k == CraftFoodKind.Organ && !undercooked && !black && s.score >= Fair)
                    r.Feat("nose_to_tail");
                if (dry && p.food.collagen >= ToughCut && (tex == CraftTexture.Tough || tex == CraftTexture.VeryTough))
                    r.Lesson("cook_collagen");
                if (dry && k == CraftFoodKind.Meat && p.food.collagen < TenderCut && done == CraftDoneness.WellDone
                    && !p.food.poultry && !p.food.parasites && !p.food.throughout)
                    r.Lesson("cook_overcooked");
                break;
            }
            case CraftFoodKind.Sausage:
                if (CraftKitchenServe.Burst(p, p.source))
                    r.Lesson("cook_burst");
                else if (!undercooked && !black && s.score >= Fair)
                    r.Feat("plump_sausage");
                break;
            case CraftFoodKind.Fat:
                if (s.dish.form == CraftDishForm.Cracklings && !black && (colour == CraftBrowning.Golden || colour == CraftBrowning.Browned) && s.score >= Good)
                    r.Feat("golden_cracklings");
                break;
            case CraftFoodKind.Blood:
                if (core >= 68 && !black)
                    r.Feat("blood_pudding");
                break;
            case CraftFoodKind.Root:
            case CraftFoodKind.Leaf:
            {
                CraftTexture tex = CraftCooking.ProduceTexture(p.FirmCentre, p.FirmMean);
                if (tex == CraftTexture.TenderCrisp && !black) r.Feat("tender_crisp");
                if (tex == CraftTexture.Mushy) r.Lesson("cook_mushy");
                break;
            }
            case CraftFoodKind.Egg:
            {
                CraftYolk yolk = CraftEggs.YolkOf(CraftEggs.YolkPeak(p));
                bool set = CraftEggs.WhiteSet(p);
                double mean = CraftEggs.MeanPeak(p);
                if (p.cut != CraftCut.Beaten && set && !undercooked && (yolk == CraftYolk.Runny || yolk == CraftYolk.Jammy) && !black && s.score >= Good)
                    r.Feat("perfect_egg");
                if (p.cut == CraftCut.Beaten && p.stirred >= CraftEggs.Scrambled && set && !undercooked && mean < 72 && !black && s.score >= Good)
                    r.Feat("soft_scramble");
                if (p.cut == CraftCut.Whole && yolk == CraftYolk.Chalky) r.Lesson("cook_green_ring");
                if (p.cut == CraftCut.Beaten && mean >= CraftEggs.Rubbery) r.Lesson("cook_rubbery_eggs");
                if (!set && p.cut == CraftCut.Cracked && !p.flipped && m == CraftDishMethod.PanFried) r.Lesson("cook_runny_white");
                break;
            }
        }
        if (p.food.parasites && !p.TrichinaeAlive && !undercooked && !black)
            r.Feat("cooked_through");
        if (p.GermsLeft > 0 && k != CraftFoodKind.Egg) r.Lesson("cook_germs"); // an egg's lesson is its white (cook_runny_white)
        if (p.TrichinaeAlive) r.Lesson("cook_trichinae");
        if (flesh && (m == CraftDishMethod.Grilled || m == CraftDishMethod.PanFried) && colour == CraftBrowning.Pale && core >= 49)
            r.Lesson("cook_maillard");
        if (black) r.Feat("burnt_offering");
        if (p.Char >= Scorched) r.Lesson("cook_charred");
        if (p.resting && !double.IsNaN(p.restCore) && core - p.restCore >= CarryOver) r.Lesson("cook_carryover");
        if (w != null && w.fatSmoked >= PotLesson && w.vessel != CraftCookVessel.Grill) r.Lesson("cook_smoke_point");
        Common(r, s);
        return r;
    }

    /// <summary>What a pot served as one dish shows: its pieces, its liquid, how it was looked after (<paramref name="gelatinShare"/>: the gelatine in its water).</summary>
    public static CraftCookReview ReviewPot(CraftHearthWork w, CraftDishServing s, double gelatinShare)
    {
        var r = new CraftCookReview();
        if (w == null || s?.dish == null)
            return r;
        CraftDish d = s.dish;
        var kinds = new List<string>();
        foreach (CraftCookPiece p in w.pieces)
        {
            if (p.resting) continue;
            CraftFoodKind k = p.food.kind;
            bool undercooked = CraftKitchenServe.IsUndercooked(p);
            if (k != CraftFoodKind.Bone && !kinds.Contains(p.itemId ?? "")) kinds.Add(p.itemId ?? "");
            if ((k == CraftFoodKind.Meat || k == CraftFoodKind.Organ) && p.food.collagen >= ToughCut && !undercooked)
            {
                CraftTexture tex = CraftCooking.FleshTexture(p.Toughness, p.food.collagen, p.CollagenLeft);
                if (tex == CraftTexture.FallingApart || tex == CraftTexture.Tender) r.Feat("low_and_slow");
            }
            if (k == CraftFoodKind.Organ && !undercooked && s.score >= Fair) r.Feat("nose_to_tail");
            if (p.food.parasites && !p.TrichinaeAlive && !undercooked) r.Feat("cooked_through");
            if ((k == CraftFoodKind.Root || k == CraftFoodKind.Leaf) && CraftCooking.ProduceTexture(p.FirmCentre, p.FirmMean) == CraftTexture.Mushy)
                r.Lesson("cook_mushy");
            if (p.GermsLeft > 0) r.Lesson("cook_germs");
            if (p.TrichinaeAlive) r.Lesson("cook_trichinae");
        }
        bool clouded = w.hardBoil > Cloudy;
        if (d.form == CraftDishForm.Broth && gelatinShare >= RichBroth && !clouded && w.scum < PotLesson && w.scorch < PotLesson)
            r.Feat("clear_broth");
        if (d.form == CraftDishForm.Stew && kinds.Count >= HeartyKinds && s.score >= Good)
            r.Feat("hearty_stew");
        CraftTasteVerdict t = s.taste;
        if (t != null && w.tastedTooSalty && t.fault != CraftTasteFault.Salty && t.fault != CraftTasteFault.TooSalty && t.score >= Fair)
            r.Feat("saved_the_pot");
        if (t != null && w.tastings >= Tastings && t.score >= Loved)
            r.Feat("tasters_spoon");
        if (w.scorch >= Black) r.Feat("burnt_offering");
        if (w.scorch >= PotLesson) r.Lesson("cook_scorch");
        if (w.fatSmoked >= PotLesson) r.Lesson("cook_smoke_point");
        if (w.scum >= PotLesson) r.Lesson("cook_scum");
        if (clouded && (d.form == CraftDishForm.Broth || d.form == CraftDishForm.Soup)) r.Lesson("cook_hard_boil");
        if (d.form == CraftDishForm.Cheese && w.scorch < PotLesson && s.score >= Fair) r.Feat("cheesemaker");
        if (w.boiledOver) r.Lesson("cook_boil_over");
        if (d.form != CraftDishForm.Cheese && w.milk > 0.01 && w.curdled >= CraftMilk.Split) r.Lesson("cook_curdled");
        Common(r, s);
        return r;
    }

    /// <summary>What fat poured off shows: only whether it smoked.</summary>
    public static CraftCookReview ReviewFat(CraftHearthWork w)
    {
        var r = new CraftCookReview();
        if (w != null && w.fatSmoked >= PotLesson) r.Lesson("cook_smoke_point");
        return r;
    }

    // the taste and the virtues: the same for every dish
    private static void Common(CraftCookReview r, CraftDishServing s)
    {
        CraftTasteVerdict t = s.taste;
        if (t != null)
        {
            if (t.score >= Faultless) r.Feat("seasoned_to_taste");
            if (t.fault == CraftTasteFault.TooSalty) r.Lesson("cook_oversalted");
        }
        CraftDish d = s.dish;
        if (AtLeast(d.warming, Fiery)) r.Feat("fire_in_the_belly");
        if (AtLeast(d.cooling, Fragrant)) r.Feat("cool_as_frost");
        if (AtLeast(d.calming, Fragrant)) r.Feat("calm_in_a_bowl");
        if (AtLeast(d.mana, Fragrant)) r.Feat("mages_supper");
        if (d.course == CraftCourse.Sweet && t != null && t.score >= SweetLoved) r.Feat("sweet_tooth");
    }

    // a dish's shares are floats rounded to 0.05 (0.7f is a hair under 0.7)
    private static bool AtLeast(float share, double least) => share >= least - 1e-4;

    // ------------------------------------------------------------------ the book
    /// <summary>The kind of dish <paramref name="words"/> name, as the book files it: lower case, single spaces, bounded.</summary>
    public static string FamilyOf(string words)
    {
        string s = (words ?? "").Trim().ToLowerInvariant();
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        if (s.Length > CraftCookbookData.MaxFamily) s = s.Substring(0, CraftCookbookData.MaxFamily).TrimEnd();
        return s;
    }

    /// <summary>The note on <paramref name="family"/> (made when <paramref name="create"/>: the least served of a full book makes room).</summary>
    public static CraftCookNote Note(CraftCookbookData d, string family, bool create = false)
    {
        family = FamilyOf(family);
        if (d == null || family.Length == 0)
            return null;
        d.dishes ??= new List<CraftCookNote>();
        foreach (CraftCookNote n in d.dishes)
            if (n != null && string.Equals(n.family, family, StringComparison.Ordinal)) return n;
        if (!create)
            return null;
        if (d.dishes.Count >= CraftCookbookData.MaxDishes)
            d.dishes.RemoveAt(Weakest(d));
        var note = new CraftCookNote { family = family };
        d.dishes.Add(note);
        return note;
    }

    /// <summary>The note a full book gives up: the least served, and of those the longest unserved.</summary>
    public static int Weakest(CraftCookbookData d)
    {
        int w = 0;
        for (int i = 1; i < d.dishes.Count; i++)
        {
            CraftCookNote a = d.dishes[i], b = d.dishes[w];
            if (a.timesServed < b.timesServed || a.timesServed == b.timesServed && a.lastUtc < b.lastUtc) w = i;
        }
        return w;
    }

    /// <summary>The kinds of dish in the book of each course (none, staple... see <see cref="CraftCourse"/>).</summary>
    public static bool HasCourse(CraftCookbookData d, CraftCourse c)
    {
        if (d?.dishes == null) return false;
        foreach (CraftCookNote n in d.dishes)
            if (n != null && n.course == c) return true;
        return false;
    }

    /// <summary>
    /// The work a served dish is against an ordinary crafted item (see the class notes): a piece by its portion
    /// (<see cref="CraftMeal.Portion"/>); a pot by the different things in it and the bowls it gave; fat poured off is no dish.
    /// </summary>
    public static double Work(CraftDishServing s)
    {
        CraftDish d = s?.dish;
        if (d == null) return 0;
        switch (d.form)
        {
            case CraftDishForm.RenderedFat:
                return 0;
            case CraftDishForm.Stew:
            case CraftDishForm.Soup:
            case CraftDishForm.Broth:
            case CraftDishForm.Porridge:
            case CraftDishForm.Cheese:
            {
                var kinds = new List<string>();
                foreach (string id in d.ingredients)
                    if (!kinds.Contains(id ?? "")) kinds.Add(id ?? "");
                double more = Math.Min(4, Math.Max(0, kinds.Count - 1));
                return (PotWork + KindWork * more) * Math.Min(1.0, s.codes.Count / FullPot);
            }
            default:
                return PieceWork * CraftMeal.Portion(d, null);
        }
    }

    /// <summary>What the next dish of a kind teaches against the first, with <paramref name="served"/> of it served already.</summary>
    public static double Repeat(int served, double repeatsHalve) => 1 / (1 + Math.Max(0, served) / Math.Max(1.0, repeatsHalve));

    /// <summary>
    /// Files a served dish in the book: its kind's note (a new dish, the best one yet), the seasonings that came through, the feats
    /// it and the book now do. Returns the lines for the cook and the practice it is worth: <paramref name="perDish"/> ×
    /// (0.5 + score) × <see cref="Work"/> × <see cref="Repeat"/> for the dish, <paramref name="perFeat"/> for each new feat - the
    /// crafting mastery's per item, repeats halve and per insight (<see cref="CraftMasterySettings"/>). Lessons are not filed here:
    /// they are the journal's insights (<see cref="CraftCookReview.lessons"/>).
    /// </summary>
    public static CraftCookRecord Record(CraftCookbookData d, CraftDishServing s, long utc, double perDish = 1.2, double repeatsHalve = 15, double perFeat = 0.5)
    {
        var rec = new CraftCookRecord();
        if (d == null || s?.dish == null || s.dish.form == CraftDishForm.RenderedFat || s.dish.method == CraftDishMethod.Fresh)
            return rec;
        d.Repair();
        double score = Clamp01(s.score);
        double taste = s.taste != null ? Clamp01(s.taste.score) : 0;
        int before = 0;
        CraftCookNote note = Note(d, string.IsNullOrEmpty(s.family) ? s.dish.name : s.family, true);
        if (note != null)
        {
            before = note.timesServed;
            rec.newDish = before == 0;
            if (rec.newDish)
            {
                note.firstUtc = utc;
                note.course = s.dish.course;
                rec.lines.Add($"Cookbook: a new dish - {note.family}.");
            }
            else if (score >= note.bestScore + Better)
            {
                rec.best = true;
                rec.lines.Add($"Cookbook: your best {note.family} yet.");
            }
            if (rec.newDish || score > note.bestScore)
            {
                note.bestScore = (float)score;
                note.bestName = s.dish.name ?? "";
            }
            note.bestTaste = Math.Max(note.bestTaste, (float)taste);
            note.timesServed = before + 1;
            note.lastUtc = utc;
        }
        d.served++;
        if (s.taste != null)
        {
            Taste(d, s.taste.sample.first);
            Taste(d, s.taste.sample.second);
            Taste(d, s.taste.sample.heat);
        }
        // the feats: the dish's own, then the book's
        var feats = new List<string>();
        if (s.review != null) feats.AddRange(s.review.feats);
        if (d.served == 1) feats.Add("first_dish");
        if (d.dishes.Count >= Tour) feats.Add("cooks_tour");
        if (d.dishes.Count >= Banquet) feats.Add("banquet");
        if (d.seasonings.Count >= SpiceBox) feats.Add("spice_box");
        if (d.seasonings.Count >= SpiceRoad) feats.Add("spice_road");
        if (HasCourse(d, CraftCourse.Main) && HasCourse(d, CraftCourse.Staple) && HasCourse(d, CraftCourse.Soup) && HasCourse(d, CraftCourse.Sweet))
            feats.Add("four_courses");
        if (note != null && note.timesServed >= Signature && note.bestScore >= Excellent) feats.Add("signature_dish");
        foreach (string id in feats)
        {
            CraftCookFeat f = Feat(id);
            if (f == null || d.feats.Contains(id)) continue;
            d.feats.Add(id);
            rec.feats.Add(id);
            rec.lines.Add($"Feat: {f.title} - {f.text}.");
        }
        rec.experience = Math.Max(0, perDish) * (0.5 + score) * Work(s) * Repeat(before, repeatsHalve) + Math.Max(0, perFeat) * rec.feats.Count;
        return rec;
    }

    private static void Taste(CraftCookbookData d, string id)
    {
        if (string.IsNullOrEmpty(id) || CraftSeasonings.Get(id) == null || d.seasonings.Contains(id) || d.seasonings.Count >= CraftCookbookData.MaxSeasonings)
            return;
        d.seasonings.Add(id);
    }

    /// <summary>The book in a few lines, for the journal: how much is in it, the feats done, the dishes most served.</summary>
    public static List<string> Describe(CraftCookbookData d, int most = 5)
    {
        var lines = new List<string>();
        if (d == null || d.served <= 0)
        {
            lines.Add("Your cookbook is empty: serve a dish at the hearth.");
            return lines;
        }
        lines.Add($"{d.served} dish{(d.served == 1 ? "" : "es")} served; {d.dishes.Count} kind{(d.dishes.Count == 1 ? "" : "s")} in your cookbook; {d.feats.Count} of {Feats.Count} feats; {d.seasonings.Count} seasoning{(d.seasonings.Count == 1 ? "" : "s")} tasted.");
        var order = new List<CraftCookNote>(d.dishes);
        order.Sort((a, b) => b.timesServed != a.timesServed ? b.timesServed.CompareTo(a.timesServed) : b.bestScore.CompareTo(a.bestScore));
        for (int i = 0; i < order.Count && i < most; i++)
        {
            CraftCookNote n = order[i];
            lines.Add($"{Capital(n.family)}: served {n.timesServed} time{(n.timesServed == 1 ? "" : "s")}, best {Math.Round(n.bestScore * 100)}% ({n.bestName}).");
        }
        return lines;
    }

    private static double Clamp01(double v) => double.IsNaN(v) ? 0 : Math.Max(0, Math.Min(1, v));

    private static string Capital(string s) => string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);
}
