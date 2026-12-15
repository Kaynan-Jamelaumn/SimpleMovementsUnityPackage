using System;
using System.Collections.Generic;

/// <summary>How the yolk of a cooked egg is: still runny, thick and jammy, set, or overcooked dry. Serialized as numbers: add at the END.</summary>
public enum CraftYolk : byte { Runny, Jammy, Set, Chalky }

/// <summary>
/// Eggs at the hearth. An egg is a piece like any other to the heat (<see cref="CraftCookPiece"/>): its middle three layers are the
/// yolk, the rest the white. Whole in its shell it is boiled; cracked, it is fried in the pan or poached in water; beaten, it is
/// scrambled (stirred as it sets) or left flat for an omelette. What the cook gets is named by what the heat did.
/// <para>The heats are McGee's (On Food and Cooking, 2004, chapter 2): the white starts to set at about 62 °C and is firm by
/// 80 °C; the yolk thickens from about 65 °C and sets at 70 °C. Held hotter and longer the white turns rubbery and the yolk dry
/// and crumbly, and the iron of the yolk meets the sulphur the hot white gives off as a grey-green film of ferrous sulphide.</para>
/// </summary>
public static class CraftEggs
{
    /// <summary>The white begins to set, and is firm, °C.</summary>
    public const double WhiteSets = 62, WhiteFirm = 80;
    /// <summary>The yolk thickens, and sets, °C.</summary>
    public const double YolkThickens = 65, YolkSets = 70;
    /// <summary>
    /// The yolk's middle below this still runs: a few degrees short of <see cref="YolkThickens"/> the yolk round it, which is
    /// hotter, has already thickened - the egg is jammy (a tuning heat: in this kitchen a hen's egg from a cold larder, lowered into
    /// a boiling pot, is runny at six minutes and jammy at seven to eight, as Serious Eats' timings for eggs from the fridge have it).
    /// </summary>
    public const double YolkRuns = 62;
    /// <summary>
    /// The yolk's middle this hot: the egg has been in the boil far too long - dry, crumbly, ringed grey-green. A tuning heat: in
    /// this kitchen a hen's egg reaches it after about a quarter of an hour at a full boil (fourteen minutes from a warm kitchen,
    /// fifteen from a cold larder), where nine to twelve minutes make it hard-boiled.
    /// </summary>
    public const double Overcooked = 90;
    /// <summary>Beaten egg whose curds have all been this hot has squeezed its water out: it weeps, and turns rubbery (a tuning heat).</summary>
    public const double Rubbery = 85;
    /// <summary>
    /// An egg out of its shell, kg: a large hen's egg about 50 g, a duck's about 70 g, a goose's about 145 g (USDA FoodData
    /// Central's portions of whole raw egg).
    /// </summary>
    public const double HenEgg = 0.05, DuckEgg = 0.07, GooseEgg = 0.145;
    /// <summary>Stirs that make beaten egg scrambled eggs, not an omelette.</summary>
    public const int Scrambled = 2;
    /// <summary>Fat in the pan, kg, that keeps an egg from sticking to the iron (about a teaspoonful: a tuning value).</summary>
    public const double Greased = 0.003;
    /// <summary>Seconds at a hard, rolling boil that tear a poached egg's white into rags (a tuning value: poach at a bare simmer).</summary>
    public const double Rags = 30;
    /// <summary>Vinegar in the poaching water, g per kg, that keeps the white neat (about a spoonful to a litre: a tuning value).</summary>
    public const double NeatVinegar = 0.5;

    /// <summary>One egg out of its shell, kg, by its item's words (a duck's, a goose's, else a hen's).</summary>
    public static double Mass(string words)
    {
        string w = (words ?? "").ToLowerInvariant();
        if (w.Contains("goose")) return GooseEgg;
        if (w.Contains("duck")) return DuckEgg;
        return HenEgg;
    }

    // ------------------------------------------------------------------ the layers
    /// <summary>The least heat any part of the yolk has reached, °C (the middle three layers).</summary>
    public static double YolkPeak(CraftCookPiece p)
    {
        int mid = CraftCookPiece.Nodes / 2;
        return Math.Min(p.peak[mid - 1], Math.Min(p.peak[mid], p.peak[mid + 1]));
    }

    /// <summary>The least heat any part of the white has reached, °C (every layer but the yolk's).</summary>
    public static double WhitePeak(CraftCookPiece p)
    {
        int mid = CraftCookPiece.Nodes / 2;
        double m = double.MaxValue;
        for (int i = 0; i < CraftCookPiece.Nodes; i++)
            if (i < mid - 1 || i > mid + 1) m = Math.Min(m, p.peak[i]);
        return m;
    }

    /// <summary>The mean of the heat each layer has reached, °C (beaten egg: its curds as a whole).</summary>
    public static double MeanPeak(CraftCookPiece p)
    {
        double s = 0;
        for (int i = 0; i < CraftCookPiece.Nodes; i++) s += p.peak[i] * CraftCookPiece.Share[i];
        return s;
    }

    /// <summary>
    /// A cracked egg's white where it spreads out round the yolk, °C: the least heat the white on one side of the yolk has reached,
    /// on whichever side has had the most (the side lying on the iron; both alike in water). It is thin, and sets from below.
    /// </summary>
    public static double SpreadPeak(CraftCookPiece p)
    {
        int mid = CraftCookPiece.Nodes / 2;
        double below = double.MaxValue, above = double.MaxValue;
        for (int i = 0; i < mid - 1; i++) below = Math.Min(below, p.peak[i]);
        for (int i = mid + 2; i < CraftCookPiece.Nodes; i++) above = Math.Min(above, p.peak[i]);
        return Math.Max(below, above);
    }

    /// <summary>
    /// The film of white over a cracked egg's yolk, °C: the face that has had the least heat. In the pan it sees no heat but what
    /// climbs up through the yolk, unless the pan is covered (the steam sets it) or the egg is turned.
    /// </summary>
    public static double FilmPeak(CraftCookPiece p) => Math.Min(p.peak[0], p.peak[CraftCookPiece.Nodes - 1]);

    /// <summary>A cracked egg's spread white has set; the film over its yolk has.</summary>
    public static bool SpreadSet(CraftCookPiece p) => SpreadPeak(p) >= WhiteSets;
    public static bool FilmSet(CraftCookPiece p) => FilmPeak(p) >= WhiteSets;

    /// <summary>
    /// The white has set all through: beaten, every part of it; cracked, where it spreads and over the yolk; whole, every layer of it.
    /// </summary>
    public static bool WhiteSet(CraftCookPiece p) =>
        p.cut == CraftCut.Beaten ? p.CorePeak >= WhiteSets
        : p.cut == CraftCut.Cracked ? SpreadSet(p) && FilmSet(p)
        : WhitePeak(p) >= WhiteSets;

    public static CraftYolk YolkOf(double yolkPeak) =>
        yolkPeak < YolkRuns ? CraftYolk.Runny : yolkPeak < YolkSets ? CraftYolk.Jammy : yolkPeak < Overcooked ? CraftYolk.Set : CraftYolk.Chalky;

    /// <summary>The colour of the face that browned most (a fried egg browns underneath only), and the worst char.</summary>
    public static CraftBrowning Underneath(CraftCookPiece p) =>
        CraftCooking.BrowningOf(Math.Max(p.brownA, p.brownB), Math.Max(p.charA, p.charB));

    /// <summary>
    /// Stirs beaten egg in the pan: the set curds are pushed in from the hot iron and the liquid egg runs under them, so its layers
    /// mix - their heat now, the heat each has reached, their water, and the germs: what survives in the mixture is the share of
    /// each layer's germs that survived there (a curd the heat sterilised does not make the raw egg it is stirred into any safer).
    /// </summary>
    public static void Stir(CraftCookPiece p)
    {
        if (p == null) return;
        int n = CraftCookPiece.Nodes;
        double t = 0, peak = 0, alive = 0, moist = 0;
        for (int i = 0; i < n; i++)
        {
            double w = CraftCookPiece.Share[i];
            t += p.t[i] * w; peak += p.peak[i] * w; alive += Math.Pow(10.0, -p.kill[i]) * w; moist += p.moist[i] * w;
        }
        double kill = alive > 1e-12 ? Math.Min(12.0, -Math.Log10(alive)) : 12.0;
        for (int i = 0; i < n; i++)
        {
            p.t[i] = t; p.peak[i] = peak; p.kill[i] = kill; p.moist[i] = moist;
        }
        p.faceA = p.faceB = t;
        p.stirred++;
    }

    // ------------------------------------------------------------------ what the cook finds
    /// <summary>What cutting into the egg shows.</summary>
    public static string Inside(CraftCookPiece p)
    {
        if (p.cut == CraftCut.Beaten)
        {
            double mean = MeanPeak(p);
            if (p.CorePeak < WhiteSets - 2) return "Liquid egg runs out of it.";
            if (mean < 72) return "It is soft and creamy inside.";
            if (mean < Rubbery) return "It is set right through.";
            return "It is dry and rubbery, weeping water.";
        }
        string yolk;
        switch (YolkOf(YolkPeak(p)))
        {
            case CraftYolk.Runny: yolk = "The yolk runs out, golden and liquid."; break;
            case CraftYolk.Jammy: yolk = "The yolk is thick and jammy, set at its edge."; break;
            case CraftYolk.Set: yolk = "The yolk is set, pale gold."; break;
            default: yolk = p.cut == CraftCut.Whole ? "The yolk is dry and crumbly, ringed grey-green." : "The yolk is dry and crumbly."; break;
        }
        if (p.cut == CraftCut.Cracked && SpreadSet(p) && !FilmSet(p)) return yolk + " A film of white over the yolk is still clear.";
        return WhiteSet(p) ? yolk : yolk + " The white is still clear and runny in places.";
    }

    /// <summary>What a touch tells (a spoon on the shell, a finger on the yolk), as finely as <paramref name="skill"/> (0 - 1) reads it.</summary>
    public static string Feel(CraftCookPiece p, double skill)
    {
        if (p.cut == CraftCut.Whole)
        {
            int minutes = (int)Math.Round(p.seconds / 60.0);
            return skill >= CraftSenses.Practised
                ? $"The shell gives nothing away: it has been in {minutes} minute{(minutes == 1 ? "" : "s")}. Lift one out and cut it to be sure."
                : "The shell gives nothing away.";
        }
        if (p.cut == CraftCut.Beaten)
        {
            double mean = MeanPeak(p);
            if (p.CorePeak < WhiteSets - 2) return "It is still liquid in places.";
            if (mean < 72) return skill >= CraftSenses.Practised ? "Soft, wet curds: take it off now and it finishes on the plate." : "Soft, wet curds.";
            if (mean < 80) return "It has set into tender curds.";
            return "It is dry and firm.";
        }
        if (p.cut == CraftCut.Cracked && SpreadSet(p) && !FilmSet(p)) return "The white has set underneath, but over the yolk it is still clear and loose.";
        if (!WhiteSet(p)) return "The white is still clear and runny.";
        switch (YolkOf(YolkPeak(p)))
        {
            case CraftYolk.Runny: return "The white has set; the yolk wobbles, still liquid.";
            case CraftYolk.Jammy: return skill >= CraftSenses.Practised ? "The yolk gives under your finger, thick, just beginning to set." : "The yolk is soft.";
            case CraftYolk.Set: return "The yolk is firm.";
            default: return "It is firm all through: the yolk has gone hard.";
        }
    }

    /// <summary>Is the egg undercooked: its white not set, or germs alive where they are?</summary>
    public static bool Undercooked(CraftCookPiece p) => !WhiteSet(p) || p.GermsLeft > 0;

    /// <summary>
    /// The egg dish: its name, its description, how good it is (0 - 1, before its taste) and how it was cooked - boiled in its shell
    /// or poached out of it (<paramref name="inWater"/>), deep-fried (<paramref name="fried"/>), or in the pan. <paramref name="w"/>,
    /// the hearth it was cooked on (null: none): a dry pan sticks, vinegar in the water keeps a poached white neat.
    /// </summary>
    public static void Dish(CraftCookPiece p, bool inWater, bool fried, CraftHearthWork w, string thing,
        out string name, out string description, out double score, out CraftDishMethod method, out string family)
    {
        double yolkPeak = YolkPeak(p);
        CraftYolk yolk = YolkOf(yolkPeak);
        bool set = WhiteSet(p);
        CraftBrowning under = Underneath(p);
        double worstChar = Math.Max(p.charA, p.charB);
        bool burnt = worstChar >= 1.0;
        string yolkWords = YolkWords(yolk, p.cut == CraftCut.Whole);
        if (inWater && p.cut == CraftCut.Whole)
        {
            method = CraftDishMethod.Boiled;
            string style = !set ? "underdone boiled" : yolk == CraftYolk.Runny ? "soft-boiled" : yolk == CraftYolk.Jammy ? "jammy boiled" : yolk == CraftYolk.Set ? "hard-boiled" : "overcooked hard-boiled";
            name = CraftKitchenServe.Capital(style + " " + thing);
            score = !set ? 0.3 : yolk == CraftYolk.Runny ? 0.9 : yolk == CraftYolk.Jammy ? 0.95 : yolk == CraftYolk.Set ? 0.85 : 0.5;
            description = "Boiled in its shell: " + (set ? (WhitePeak(p) >= WhiteFirm ? "the white firm, " : "the white tender, ") : "the white still runny about the yolk, ") + yolkWords + ".";
            family = "boiled " + thing;
            return;
        }
        if (inWater)
        {
            method = CraftDishMethod.Poached;
            if (p.cut == CraftCut.Beaten)
            {
                name = CraftKitchenServe.Capital((set ? "" : "underdone ") + "poached egg ribbons");
                score = set ? 0.6 : 0.3;
                description = "Beaten egg poured into hot water, where it set in soft ribbons.";
                family = "poached egg ribbons";
                return;
            }
            bool ragged = p.tumbled >= Rags;
            bool neat = !ragged && w != null && w.water > 0.05 && w.liquor.vinegar / w.water >= NeatVinegar;
            string style = !set ? "underdone poached" : yolk == CraftYolk.Set ? "hard poached" : yolk == CraftYolk.Chalky ? "overcooked poached" : "poached";
            name = CraftKitchenServe.Capital((ragged && set ? "ragged " : "") + style + " " + thing);
            score = !set ? 0.35 : yolk == CraftYolk.Runny ? 0.95 : yolk == CraftYolk.Jammy ? 0.9 : yolk == CraftYolk.Set ? 0.7 : 0.5;
            if (ragged) score -= 0.15;
            if (neat) score += 0.03;
            description = "Poached out of its shell" + (ragged ? " in water boiling so hard it tore the white into rags" : neat ? ", a splash of vinegar keeping the white neat" : "")
                + ": " + (set ? "the white set, " : "the white still runny, ") + yolkWords + ".";
            score = CraftCooking.Clamp01(score);
            family = "poached " + thing;
            return;
        }
        method = fried ? CraftDishMethod.Fried : CraftDishMethod.PanFried;
        bool stuck = !fried && w != null && w.vessel == CraftCookVessel.Pan && w.panFat < Greased;
        if (p.cut == CraftCut.Beaten)
        {
            double mean = MeanPeak(p);
            bool runny = p.CorePeak < WhiteSets;
            if (p.stirred >= Scrambled)
            {
                string style = runny ? "runny scrambled" : mean < 72 ? "soft scrambled" : mean < 80 ? "scrambled" : mean < Rubbery ? "dry scrambled" : "rubbery scrambled";
                name = CraftKitchenServe.Capital((burnt ? "burnt " : "") + style + " " + Plural(thing));
                score = runny ? 0.35 : mean < 72 ? 0.95 : mean < 80 ? 0.85 : mean < Rubbery ? 0.65 : 0.45;
                description = "Beaten and stirred as it set, " + (runny ? "still liquid in places." : mean < 72 ? "into soft, creamy curds." : mean < 80 ? "into tender curds." : mean < Rubbery ? "into dry curds." : "until the curds turned rubbery and wept water.");
                family = "scrambled " + Plural(thing);
            }
            else
            {
                string egg = thing.Contains("duck") ? "duck egg " : thing.Contains("goose") ? "goose egg " : "";
                string style = runny ? "runny " : mean < Rubbery ? "" : "rubbery ";
                name = CraftKitchenServe.Capital((burnt ? "burnt " : "") + style + egg + "omelette");
                score = runny ? 0.5 : p.CorePeak < 70 ? 0.9 : mean < Rubbery ? 0.85 : 0.5;
                description = "Beaten and left to set flat in the pan" + (under == CraftBrowning.Golden || under == CraftBrowning.Browned ? ", golden underneath" : "")
                    + (runny ? ": it is still runny on top." : p.CorePeak < 70 ? ": creamy on top." : mean < Rubbery ? ": set through." : ": dry and rubbery.");
                family = egg + "omelette";
            }
        }
        else
        {
            // the white spread on the iron sets first; the film over the yolk wants a lid, hot fat spooned over it, or a turn
            bool spread = SpreadSet(p), clear = spread && !FilmSet(p);
            string style;
            if (!spread) style = "underdone fried";
            else if (!p.flipped && !fried) style = yolk == CraftYolk.Runny || yolk == CraftYolk.Jammy ? "sunny-side-up" : "fried";
            else if (fried) style = yolk == CraftYolk.Chalky ? "overcooked deep-fried" : "deep-fried";
            else style = yolk == CraftYolk.Runny ? "over-easy" : yolk == CraftYolk.Jammy ? "over-medium" : yolk == CraftYolk.Set ? "over-hard" : "overcooked fried";
            name = CraftKitchenServe.Capital((burnt ? "burnt " : stuck ? "torn " : "") + style + " " + thing);
            score = !spread ? 0.4 : yolk == CraftYolk.Runny || yolk == CraftYolk.Jammy ? 0.9 : yolk == CraftYolk.Set ? 0.8 : 0.6;
            if (clear) score -= 0.15; // a film of raw white over the yolk
            bool lacy = under == CraftBrowning.Golden || under == CraftBrowning.Browned;
            if (lacy && spread) score += 0.05; // crisp, lacy edges: fried in hot fat
            description = (fried ? "Fried in deep, hot fat" : p.flipped ? "Fried and turned over" : "Fried sunny side up") + (lacy ? ", with crisp, lacy edges" : "")
                + ": " + (!spread ? (p.flipped || fried ? "the white still runny, " : "the white still clear and runny, ") : clear ? "the white set beneath but a film of it still clear over the yolk, " : "the white set, ")
                + yolkWords + "." + (stuck ? " It stuck to the dry iron and tore as it was lifted." : "");
            family = (fried ? "deep-fried " : "fried ") + thing;
        }
        if (stuck) score -= 0.2;
        if (under == CraftBrowning.Dark) score -= 0.15;
        score = CraftCooking.Clamp01(score) * CraftKitchenServe.BurnFactor(worstChar);
    }

    private static string YolkWords(CraftYolk y, bool shell)
    {
        switch (y)
        {
            case CraftYolk.Runny: return "the yolk runny and golden";
            case CraftYolk.Jammy: return "the yolk thick and jammy";
            case CraftYolk.Set: return "the yolk set";
            default: return shell ? "the yolk dry and crumbly, ringed grey-green" : "the yolk dry and crumbly";
        }
    }

    /// <summary>"egg" → "eggs", "duck egg" → "duck eggs" (scrambled eggs are named in the plural, however many went in).</summary>
    private static string Plural(string thing)
    {
        string t = (thing ?? "").Trim();
        if (t.Length == 0) return "eggs";
        return t.EndsWith("s", StringComparison.Ordinal) ? t : t + "s";
    }
}

/// <summary>
/// Milk in the pot. It is poured from the cook's box as a seasoning that is a liquid (<see cref="CraftSeasoning.pours"/>): its
/// water joins the pot's, its fat and sugar its taste, and the pot keeps count of the milk in it (<see cref="CraftHearthWork.milk"/>).
/// Over heat milk does what it does in a kitchen: a skin forms on it, it froths up and boils over, it catches on the bottom, and with
/// acid it curdles - into fresh cheese on purpose, or a split soup by accident.
/// <para>Milk's make-up is the USDA's (FoodData Central, whole milk: about 88 % water, 3.3 % fat, 3.2 % protein - four fifths of it
/// casein - and 4.8 % lactose, which is about a fifth as sweet as sugar). What heat and acid do is McGee's (On Food and Cooking, 2004,
/// chapter 1): a skin of casein and whey proteins forms as the surface dries; the proteins hold the bubbles of a boil as foam,
/// and a skin traps them, so it rises and boils over; acid and heat curdle the casein, which is how fresh cheeses such as paneer
/// and ricotta are made.</para>
/// </summary>
public static class CraftMilk
{
    /// <summary>The seasoning id of milk.</summary>
    public const string Id = "milk";
    /// <summary>Water in milk, mass share.</summary>
    public const double Water = 0.88;
    /// <summary>The share of the pot's liquid that has to be milk for it to skin, froth and curdle (a tuning value).</summary>
    public const double Milky = 0.25;
    /// <summary>A skin forms above this heat on milk left unstirred, °C (the usual kitchen figure: about 70 °C).</summary>
    public const double SkinFrom = 70;
    /// <summary>Seconds a skin takes to form at a simmer (a tuning value); a lid slows it (the surface dries less).</summary>
    public const double SkinSeconds = 120;
    /// <summary>Seconds of a rolling boil from the first froth to boiling over (a tuning value: milk rises fast); a lid doubles the pace.</summary>
    public const double FrothSeconds = 20;
    /// <summary>The share of the pot's liquid a boil-over spills (a tuning value).</summary>
    public const double Spill = 0.15;
    /// <summary>
    /// Acid that curdles hot milk, g per kg of milk (vinegar's acetic or a fruit's acid): fresh cheese is made with about two
    /// tablespoons of 5 % vinegar or lemon juice to a litre of milk at 85-90 °C - some 1.5 g. Below a third of that it does not
    /// curdle; from it, fully (tuning edges about the recipe's amount).
    /// </summary>
    public const double AcidFrom = 0.5, AcidFull = 1.5;
    /// <summary>Hot enough for acid to curdle it, °C: from about 75, fully by 88 (the recipes heat to 85-90 °C).</summary>
    public const double CurdleFrom = 75, CurdleFull = 88;
    /// <summary>Seconds curds take to gather once the milk is hot and sour enough (a tuning value: within a minute).</summary>
    public const double CurdleSeconds = 20;
    /// <summary>Fresh curds a kilogram of milk gives, drained, kg (acid-set fresh cheese yields some 120-150 g a litre: 0.13 taken).</summary>
    public const double CurdYield = 0.13;
    /// <summary>
    /// The share of milk's food the curds keep: its fat and most of its protein, little of its sugar - about two thirds, by the Atwater
    /// factors on its make-up (fat 9 kcal a gram, protein and sugar 4).
    /// </summary>
    public const double CurdFood = 0.67;
    /// <summary>Fat in fresh curds, mass share (milk's fat, most of which they keep, in an eighth of its weight).</summary>
    public const double CurdFat = 0.24;
    /// <summary>A serving of fresh cheese, kg.</summary>
    public const double CheesePortion = 0.1;
    /// <summary>The share of milk in the liquid of a pot that makes a porridge a milk porridge and a soup a creamy one.</summary>
    public const double Creamy = 0.3;
    /// <summary>Curdled this far, milk in a pot with food in it has split into curds and whey.</summary>
    public const double Split = 0.3;

    /// <summary>The share of <paramref name="w"/>'s liquid that is milk (0 - 1; boiled down, it is all milk).</summary>
    public static double Share(CraftHearthWork w)
    {
        if (w == null || w.milk <= 0) return 0;
        return CraftCooking.Clamp01(w.milk * Water / Math.Max(0.05, w.water));
    }

    /// <summary>Fresh curds in <paramref name="w"/>'s pot, kg.</summary>
    public static double Curds(CraftHearthWork w) => w == null ? 0 : CurdYield * Math.Max(0, w.milk) * CraftCooking.Clamp01(w.curdled);

    /// <summary>Acid in <paramref name="w"/>'s pot, g per kg of its milk.</summary>
    public static double AcidPerKg(CraftHearthWork w) =>
        w == null || w.milk <= 0.01 ? 0 : (Math.Max(0, w.liquor.acid) + Math.Max(0, w.liquor.vinegar)) / w.milk;

    /// <summary>The pot holds milk and no food: what is in it is milk alone (to curdle into cheese).</summary>
    public static bool OnlyMilk(CraftHearthWork w)
    {
        if (w == null || w.milk <= 0.01) return false;
        foreach (CraftCookPiece p in w.pieces)
            if (!p.resting) return false;
        return true;
    }

    /// <summary>
    /// A mouthful of the fresh cheese in <paramref name="w"/>'s pot: the curds hold as much of the whey's taste as their weight (once
    /// it is poured off, what was seasoned onto them), their own fat; whatever caught on the bottom.
    /// </summary>
    public static CraftTasteSample CheeseSample(CraftHearthWork w)
    {
        double kg = Math.Max(0.01, Curds(w));
        CraftTaste t = w.liquor.Clone();
        if (w.water > 0.05)
            t.Scale(kg / (kg + w.water));
        t.fat = 0;
        CraftTasteSample s = CraftFlavour.Sample(t, kg, 0, Math.Max(0, w.scorch), w.fatSmoked, false, 0);
        s.fat = 1000 * CurdFat;
        return s;
    }

    /// <summary>Is the seasoning named <paramref name="name"/> an acid that curdles milk (vinegar, sourfruit)?</summary>
    public static bool IsCurdler(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        CraftSeasoning s = CraftSeasonings.Find(name);
        return s != null && (s.vinegar > 0 || s.acid > 0) && s.sugar < 0.1;
    }

    /// <summary>The fresh cheese from <paramref name="w"/>'s pot: the curds strained from the whey, by the portion.</summary>
    public static CraftDishServing ServeCheese(CraftHearthWork w)
    {
        double kg = Curds(w);
        var dish = new CraftDish { form = CraftDishForm.Cheese, method = CraftDishMethod.Curdled };
        foreach (string id in w.milkFrom)
            if (!string.IsNullOrEmpty(id)) dish.ingredients.Add(id);
        dish.icon = w.milkFrom.Count > 0 ? w.milkFrom[0] : "";
        string milkWord = (w.milkWord ?? "").ToLowerInvariant();
        string kind = milkWord.Contains("goat") ? "goat's " : milkWord.Contains("sheep") ? "sheep's " : "";
        CraftTasteVerdict taste = CraftFlavour.Judge(CheeseSample(w));
        double score = 0.85 * CraftCooking.Smooth(0.3, 0.8, w.curdled) + 0.15;
        score *= 1 - 0.6 * CraftCooking.Smooth(0.3, 1.5, w.scorch);
        score = CraftKitchenServe.WithTaste(CraftCooking.Clamp01(score), taste);
        string name = CraftKitchenServe.Capital((w.scorch >= 1.0 ? "scorched " : "") + "fresh " + kind + "cheese");
        // the acid that curdled it is how it was made, not what it was seasoned with: it is not named
        var with = new List<string>();
        foreach (string n in taste.Seasonings)
            if (!IsCurdler(n)) with.Add(n);
        dish.name = w.scorch >= 1.0 ? name : CraftKitchenServe.Tasted(name, taste, false, CraftKitchenServe.Join(with));
        int servings = Math.Max(1, Math.Min(30, (int)Math.Round(kg / CheesePortion)));
        dish.food = (float)(w.milkFood * CraftCooking.Clamp01(w.curdled) * CurdFood / servings);
        dish.drink = 0;
        dish.weight = (float)CheesePortion;
        dish.value = (float)Math.Max(0.01, w.milkValue * (1.1 + 0.6 * Math.Round(score * 4) / 4) / servings);
        dish.shelfMinutes = (float)(w.milkLife > 0 ? w.milkLife * CraftKitchenServe.CookedKeeps : 0);
        dish.description = "Milk heated with a splash of acid until it curdled, the curds strained from the whey." + (w.scorch >= 0.3 ? " The milk caught on the bottom." : "") + " " + taste.Describe();
        CraftMeal.Mark(dish, CraftCourse.Main, taste);
        dish.Normalise();
        var s = new CraftDishServing { dish = dish, score = score, taste = taste, family = CraftCookbook.FamilyOf("fresh " + kind + "cheese") };
        s.review = CraftCookbook.ReviewPot(w, s, 0);
        HarvestMarks marks = w.scorch >= 1.0 ? HarvestMarks.Burned : HarvestMarks.None;
        int each = HarvestItemCode.EncodeAged(Math.Max(0.05, w.milkQuality) * (0.4 + 0.6 * score), marks, HarvestItemCode.Steps);
        for (int i = 0; i < servings; i++)
            s.codes.Add(each);
        s.said = servings == 1 ? $"{dish.name}." : $"{servings} × {dish.name}.";
        return s;
    }
}
