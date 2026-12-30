using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>Which sense a cue comes to. Serialized as numbers: add at the END.</summary>
public enum CraftSenseKind : byte { Sound, Smell, Sight }

/// <summary>One thing the cook hears, smells or sees at the hearth, and how much it asks of them.</summary>
[Serializable]
public sealed class CraftSense
{
    public CraftSenseKind kind;
    /// <summary>0 a plain fact, 1 worth heeding, 2 act now.</summary>
    public int urgency;
    public string text = "";
}

/// <summary>
/// What a cook notices at the hearth - the senses cooks work by before any thermometer. Every cue is read off the state the
/// heat model keeps (what the last step boiled off, ran out, browned and charred; the pan's, the pot's and the faces' heat):
/// nothing is a timer.
/// <list type="bullet">
/// <item><b>Sound</b>: a wet face on a hot pan sizzles as its water boils off - loud while the face is wet, dying to a hiss as a
/// crust dries it (the sound tells a practised cook the sear is under way); water hitting hot fat spits; fat dripping onto embers
/// flares; a pot ticks, simmers, boils and, under a lid at a hard boil, rattles.</item>
/// <item><b>Smell</b>: browning meat smells savoury, sugar of caramel; char smells sharp before it shows; smoking fat stings;
/// a pot catching on the bottom smells burnt before it tastes so; herbs and meat scent the steam.</item>
/// <item><b>Sight</b>: steam, the surface of the water (still, trembling, simmering, boiling), fat shimmering before it smokes,
/// scum, the water running low, meat greying in a pan too cool to brown it, beads of juice rising on an unseared top face once the
/// heat has come through (a cue for turning it).</item>
/// </list>
/// Practice decides what is noticed (<see cref="Practised"/>, <see cref="Expert"/>): a novice notices what is loud, smoking or
/// burning; a practised cook the quieter cues and what they mean; an expert also judges the heat by them, to some ten degrees.
/// The bands are tuning values set to kitchen experience: oil shimmers some 20-30 °C below its smoke point; poaching water trembles
/// at about 70-85 °C; a simmer is about 85-99 °C.
/// </summary>
public static class CraftSenses
{
    /// <summary>The practice from which the quieter cues are noticed, and from which the heat is judged by them.</summary>
    public const double Practised = 0.25, Expert = 0.6;
    /// <summary>The most cues told at once (the most pressing first).</summary>
    public const int MostCues = 6;
    /// <summary>
    /// Water boiling off on a pan - off the faces, and the juice the heat squeezes out onto the iron - g/s, for a hiss, a gentle, a
    /// steady and a loud sizzle (tuning values set to the model's own rates: a steak in a hot pan sizzles steadily).
    /// </summary>
    public const double Hiss = 0.01, Gentle = 0.03, Steady = 0.08, Loud = 0.2;
    /// <summary>A face layer with no more than this share of its water left is drying to a crust: the sizzle turns to a crackle.</summary>
    public const double Crusting = 0.6;

    /// <summary>What a cook of <paramref name="skill"/> (0 - 1) notices at <paramref name="w"/> now, the most pressing first.</summary>
    public static List<CraftSense> Read(CraftHearthWork w, double skill)
    {
        var cues = new List<CraftSense>(10);
        if (w == null)
            return cues;
        skill = double.IsNaN(skill) ? 0 : CraftCooking.Clamp01(skill);
        bool practised = skill >= Practised, expert = skill >= Expert;
        if (w.vessel == CraftCookVessel.Pan)
            Frying(w, cues, w.panT, w.panFat, practised, expert, "pan");
        else if (w.vessel == CraftCookVessel.Grill)
            Grill(w, cues, practised);
        else if (w.water > 0.05)
            Pot(w, cues, practised, expert);
        else
            DryPot(w, cues, practised, expert);
        Pieces(w, cues, practised, expert);
        Fire(w, cues);
        var ordered = new List<CraftSense>(MostCues);
        for (int u = 2; u >= 0 && ordered.Count < MostCues; u--)
            foreach (CraftSense c in cues)
                if (c.urgency == u && ordered.Count < MostCues)
                    ordered.Add(c);
        return ordered;
    }

    // ------------------------------------------------------------------ the vessels
    private static void Frying(CraftHearthWork w, List<CraftSense> cues, double t, double fat, bool practised, bool expert, string vessel)
    {
        double steam = 0;
        int on = 0;
        bool crusting = false;
        foreach (CraftCookPiece p in w.pieces)
        {
            if (p.resting) continue;
            on++;
            // juice falling on the iron boils the harder the hotter the iron is
            steam += (p.steaming + p.weeping * CraftCooking.Smooth(100, 260, t)) * 1000;
            double downMoist = p.flipped ? p.moist[CraftCookPiece.Nodes - 1] : p.moist[0];
            crusting |= downMoist <= Crusting && (p.flipped ? p.faceB : p.faceA) > 110;
        }
        bool greased = fat > 0.003;
        if (on > 0 && t > 105)
        {
            string sound = steam >= Loud ? "A loud, fierce sizzle" : steam >= Steady ? "A steady sizzle" : steam >= Gentle ? "A gentle sizzle"
                : steam >= Hiss ? "A faint hiss" : "";
            if (practised && crusting)
                sound = sound.Length > 0 ? sound + ", turning to a drier crackle: a crust is forming" : "A dry crackle: a crust is forming";
            if (sound.Length > 0)
                Add(cues, CraftSenseKind.Sound, 0, sound + (expert ? $" - by the sound, the {vessel} is about {Tens(t)} °C." : "."));
            if (greased && t > 150 && steam >= Gentle)
                Add(cues, CraftSenseKind.Sound, 0, "The fat spits and crackles.");
        }
        else if (on > 0 && t < 100)
            Add(cues, CraftSenseKind.Sound, practised ? 1 : 0, practised ? $"Not a sound from the {vessel}: it is not hot enough to sear." : "It sits there quietly.");
        if (greased)
        {
            if (t >= CraftCooking.SmokePoint)
                Add(cues, CraftSenseKind.Sight, 2, w.fatSmoked >= 0.3 ? "The fat smokes and the smoke stings: it is turning acrid." : "The fat is smoking.");
            else if (t >= CraftCooking.SmokePoint - 30)
                Add(cues, CraftSenseKind.Sight, practised ? 1 : 0, practised ? "The fat shimmers: hot enough to sear - and close to smoking." : "The fat shimmers.");
            else if (practised && t >= 130)
                Add(cues, CraftSenseKind.Sight, 0, "The fat runs thin and loose across the iron.");
            else if (practised && on > 0 && t < 120)
                Add(cues, CraftSenseKind.Sight, 1, "The fat lies still: the iron is not hot yet.");
        }
        else if (t >= 260)
            Add(cues, CraftSenseKind.Sight, 1, $"The bare iron starts to smoke.");
        if (on == 0 && practised && t >= 150 && t < CraftCooking.SmokePoint && !greased)
            Add(cues, CraftSenseKind.Sight, 0, "A haze of heat rises off the empty iron.");
    }

    private static void Grill(CraftHearthWork w, List<CraftSense> cues, bool practised)
    {
        double drip = 0;
        foreach (CraftCookPiece p in w.pieces)
            if (!p.resting) drip += p.dripping * 1000;
        if (drip >= 0.1)
            Add(cues, CraftSenseKind.Sight, 1, "Fat drips onto the embers and flames lick up around the meat.");
        else if (drip >= 0.01)
            Add(cues, CraftSenseKind.Sound, 0, practised ? "Fat drips onto the embers and spits: the meat is rendering." : "Fat drips and spits on the embers.");
    }

    private static void Pot(CraftHearthWork w, List<CraftSense> cues, bool practised, bool expert)
    {
        double t = w.potT;
        if (w.Boiling)
        {
            if (w.rolling && w.lid)
                Add(cues, CraftSenseKind.Sound, 1, "The lid rattles as the steam pushes it up: a hard boil.");
            else if (w.rolling)
                Add(cues, CraftSenseKind.Sight, practised ? 1 : 0, practised ? "A rolling boil churns the pot (it clouds a broth)." : "The pot boils hard and steam billows off it.");
            else
                Add(cues, CraftSenseKind.Sight, 0, w.lid ? "Steam leaks from under the lid." : "The pot is at a gentle boil.");
        }
        else if (t >= 85)
            Add(cues, CraftSenseKind.Sight, 0, expert ? $"Lazy bubbles break the surface: a simmer, about {Tens(t)} °C." : "Lazy bubbles break the surface: a simmer.");
        else if (t >= 70)
            Add(cues, CraftSenseKind.Sight, 0, practised
                ? (expert ? $"The surface trembles and tiny bubbles cling to the bottom: about {Tens(t)} °C, right for poaching." : "The surface trembles and tiny bubbles cling to the bottom.")
                : "Steam rises off the water.");
        else if (t >= 50)
            Add(cues, CraftSenseKind.Sight, 0, practised ? "Wisps of steam rise off the water." : "The water is warm.");
        if (w.scum >= 0.25)
            Add(cues, CraftSenseKind.Sight, practised && w.scum >= 0.5 ? 1 : 0, practised ? "Grey scum gathers on the surface: skim it off." : "Grey foam floats on top.");
        bool solids = false, flesh = false, produce = false;
        foreach (CraftCookPiece p in w.pieces)
        {
            if (p.resting) continue;
            solids = true;
            CraftFoodKind k = p.food.kind;
            if (CraftKitchenServe.IsFlesh(k) || k == CraftFoodKind.Bone) flesh = true;
            else if (k == CraftFoodKind.Root || k == CraftFoodKind.Leaf || k == CraftFoodKind.Fruit) produce = true;
        }
        if (solids && w.water < 0.3)
            Add(cues, CraftSenseKind.Sight, 1, "The water is getting low.");
        Catching(w, cues, practised);
        if (t >= 80 && w.flavour > 0.05)
            Add(cues, CraftSenseKind.Smell, 0, flesh ? "A rich smell of simmering meat rises with the steam." : produce ? "The steam smells of cooking vegetables." : "The steam smells of the pot.");
        string herb = Strongest(w.liquor, w.water);
        if (practised && herb.Length > 0 && t >= 60)
            Add(cues, CraftSenseKind.Smell, 0, $"The steam smells of {herb}.");
        Milk(w, cues, practised);
    }

    /// <summary>Milk in the pot: froth climbing the sides (seen in time by anyone, its cause by a practised eye), a skin, curds.</summary>
    private static void Milk(CraftHearthWork w, List<CraftSense> cues, bool practised)
    {
        if (w.milk <= 0.01) return;
        if (w.froth >= 0.3)
            Add(cues, CraftSenseKind.Sight, 2, practised ? "The milk froths up the side of the pot: stir it, or lift it off the heat!" : "The milk froths up the side of the pot!");
        else if (practised && w.rolling && CraftMilk.Share(w) >= CraftMilk.Milky)
            Add(cues, CraftSenseKind.Sight, 1, "The milk is at a rolling boil: it will climb the pot any moment.");
        if (w.skin >= 0.3)
            Add(cues, CraftSenseKind.Sight, 0, practised ? "A skin has formed on the milk: skim it off, or stir it in." : "A skin has formed on the milk.");
        if (w.curdled >= CraftMilk.Split)
            Add(cues, CraftSenseKind.Sight, CraftMilk.OnlyMilk(w) ? 0 : 1, CraftMilk.OnlyMilk(w) ? "White curds float in clear, yellowish whey." : "The milk has split into curds and whey.");
        else if (practised && w.curdled >= 0.05)
            Add(cues, CraftSenseKind.Sight, 0, "Fine flecks are forming in the milk: it is starting to curdle.");
    }

    private static void DryPot(CraftHearthWork w, List<CraftSense> cues, bool practised, bool expert)
    {
        if (w.fatPool > 0.05)
        {
            Frying(w, cues, w.potT, w.fatPool, practised, expert, "fat");
            return;
        }
        bool any = false;
        foreach (CraftCookPiece p in w.pieces)
            if (!p.resting) any = true;
        if (any && w.potT > 120)
            Add(cues, CraftSenseKind.Sight, 2, "The pot is dry: what is in it is frying on the bare iron.");
        Catching(w, cues, practised);
    }

    /// <summary>What catches on the bottom is smelt before it is tasted - sooner by a practised nose.</summary>
    private static void Catching(CraftHearthWork w, List<CraftSense> cues, bool practised)
    {
        if (w.scorch >= 0.6)
            Add(cues, CraftSenseKind.Smell, 2, "A burnt smell rises from the pot.");
        else if (w.scorch >= 0.15 || (practised && w.scorch >= 0.05))
            Add(cues, CraftSenseKind.Smell, w.scorch >= 0.15 ? 2 : 1, "Something is starting to catch on the bottom: stir it.");
    }

    // ------------------------------------------------------------------ the pieces
    private static void Pieces(CraftHearthWork w, List<CraftSense> cues, bool practised, bool expert)
    {
        bool burntSmell = false, brownSmell = false, caramelSmell = false, scorchedHerb = false;
        double drip = 0;
        foreach (CraftCookPiece p in w.pieces)
        {
            if (p.resting) continue;
            bool flesh = CraftKitchenServe.IsFlesh(p.food.kind);
            double downChar = p.flipped ? p.charB : p.charA;
            bool open = w.vessel != CraftCookVessel.Pot || w.water <= 0.05;
            // char is smelt before it is seen: a practised nose sooner
            if (!burntSmell && p.charring > 0 && downChar >= (practised ? 0.25 : 0.5))
            {
                Add(cues, CraftSenseKind.Smell, 2, practised ? $"A sharp, burnt smell: the {Low(p.name)} is catching underneath." : "Something is burning!");
                burntSmell = true;
            }
            if (open && p.browning > 0.0005)
            {
                bool sugary = p.glaze > 0 || p.taste.sugar / Math.Max(1e-3, p.mass) >= 20;
                if (sugary && !caramelSmell)
                {
                    Add(cues, CraftSenseKind.Smell, practised && p.glaze > 0 ? 1 : 0, practised && p.glaze > 0
                        ? "The glaze smells of caramel: sugar burns soon after it browns." : "A sweet smell of caramel.");
                    caramelSmell = true;
                }
                else if (!sugary && !brownSmell && practised)
                {
                    Add(cues, CraftSenseKind.Smell, 0, flesh ? "A savoury smell of searing meat." : "A toasty smell of browning.");
                    brownSmell = true;
                }
            }
            if (!scorchedHerb && practised && open && Math.Max(p.faceA, p.faceB) > 160 && HasHerb(p.taste))
            {
                Add(cues, CraftSenseKind.Smell, 1, "The herbs on it smell scorched: they would keep better added late.");
                scorchedHerb = true;
            }
            if (w.vessel == CraftCookVessel.Pan)
                drip += p.dripping * 1000;
            if (p.food.kind == CraftFoodKind.Egg && w.vessel == CraftCookVessel.Pan)
                Egg(w, p, cues, practised);
            if (!open || !flesh) continue;
            double downFace = p.flipped ? p.faceB : p.faceA, upFace = p.flipped ? p.faceA : p.faceB;
            // meat in a pan too cool to brown it stews grey in its own juice
            if (w.vessel == CraftCookVessel.Pan && p.seconds > 60 && downFace < 115 && p.steaming * 1000 >= Gentle && p.BrownDown < 0.1 && w.panT < 150)
                Add(cues, CraftSenseKind.Sight, practised ? 1 : 0, practised
                    ? $"The {Low(p.name)} is greying in its own juice: the pan is not hot enough to brown it."
                    : $"The {Low(p.name)} looks grey and wet.");
            // beads of juice rise on the unseared top once the heat has come through: a cook's sign to turn it
            if (practised && (p.food.kind == CraftFoodKind.Meat || p.food.kind == CraftFoodKind.Organ) && upFace < 65 && p.BrownUp < 0.15
                && p.CoreNow >= 42 && p.CorePeak < 63)
                Add(cues, CraftSenseKind.Sight, 1, $"Beads of juice rise on the top of the {Low(p.name)}: the heat has come through" + (expert ? " - turn it now." : "."));
        }
        if (practised && drip >= 0.02)
            Add(cues, CraftSenseKind.Sight, 0, "Fat runs out into the pan.");
    }

    /// <summary>
    /// An egg in the pan, as it looks: the white going from clear to opaque as it sets (from the edges), the yolk under its film;
    /// a practised eye sees that the top of a sunny-side egg is not setting and what to do.
    /// </summary>
    private static void Egg(CraftHearthWork w, CraftCookPiece p, List<CraftSense> cues, bool practised)
    {
        if (p.cut == CraftCut.Beaten)
        {
            double mean = CraftEggs.MeanPeak(p);
            double bottom0 = p.flipped ? p.peak[CraftCookPiece.Nodes - 1] : p.peak[0];
            if (p.stirred == 0 && p.CorePeak < CraftEggs.WhiteSets && bottom0 >= CraftEggs.WhiteSets + 10 && mean >= 62 && !w.lid && practised)
                Add(cues, CraftSenseKind.Sight, 1, "The omelette has set underneath but is still runny on top: cover the pan, or turn it.");
            else if (p.stirred == 0 && p.CorePeak < CraftEggs.WhiteSets && mean >= 55)
                Add(cues, CraftSenseKind.Sight, 0, practised ? "The egg is setting from the bottom: stir it for scrambled eggs, or leave it for an omelette." : "The egg is setting at the bottom.");
            else if (practised && p.CorePeak >= CraftEggs.WhiteSets && mean >= 74 && mean < CraftEggs.Rubbery)
                Add(cues, CraftSenseKind.Sight, 1, p.stirred >= CraftEggs.Scrambled ? "The curds are set: any longer and they turn dry." : "The omelette has set: any longer and it turns tough.");
            return;
        }
        if (CraftEggs.SpreadSet(p) && !CraftEggs.FilmSet(p) && p.seconds > 45)
            Add(cues, CraftSenseKind.Sight, practised ? 1 : 0, practised && !w.lid
                ? "The white has set underneath but is still clear on top: cover the pan, or turn it."
                : "The white has set at the edges but is still clear on top.");
        else if (CraftEggs.WhiteSet(p) && CraftEggs.YolkOf(CraftEggs.YolkPeak(p)) == CraftYolk.Runny)
            Add(cues, CraftSenseKind.Sight, 0, "The white is set, opaque all over; the yolk still shines.");
    }

    private static void Fire(CraftHearthWork w, List<CraftSense> cues)
    {
        if (w.fire.fuel < 0.3 && w.fire.level > 0.02 && w.fire.level < 0.3)
            Add(cues, CraftSenseKind.Sight, 1, "The fire is burning down to its last embers.");
    }

    // ------------------------------------------------------------------ helpers
    private static void Add(List<CraftSense> cues, CraftSenseKind kind, int urgency, string text) =>
        cues.Add(new CraftSense { kind = kind, urgency = urgency < 0 ? 0 : urgency > 2 ? 2 : urgency, text = text });

    private static string Tens(double celsius) => (Math.Round(celsius / 10.0) * 10).ToString("0", CultureInfo.InvariantCulture);

    private static string Low(string s) => string.IsNullOrEmpty(s) ? "piece" : char.ToLowerInvariant(s[0]) + s.Substring(1);

    private static bool HasHerb(CraftTaste t)
    {
        foreach (CraftAromaNote a in t.aromas)
        {
            CraftSeasoning d = CraftSeasonings.Get(a.id);
            if (d != null && a.units > 0.02 && (d.kind == CraftAromaKind.Herb || d.kind == CraftAromaKind.Floral)) return true;
        }
        return false;
    }

    /// <summary>The seasoning whose scent is plain in a pot's steam (a quarter of a unit a litre), or an empty string.</summary>
    private static string Strongest(CraftTaste liquor, double water)
    {
        string best = "";
        double most = 0.25 * Math.Max(0.1, water);
        foreach (CraftAromaNote a in liquor.aromas)
            if (a.units > most) { most = a.units; best = CraftSeasonings.Get(a.id)?.name ?? ""; }
        return best;
    }
}
