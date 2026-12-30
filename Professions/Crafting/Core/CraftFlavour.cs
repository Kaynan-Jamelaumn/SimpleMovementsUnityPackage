using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>What kind of scent a seasoning gives: for the words, and for how fast heat drives it off. Add at the END.</summary>
public enum CraftAromaKind : byte { Herb, Floral, Spice, Earthy, Sea, Sharp, Sweet, Cool }

/// <summary>A virtue a seasoning gives a dish to whoever eats it (see the meal's effects). Serialized as numbers: add at the END.</summary>
public enum CraftVirtue : byte { None, Warming, Cooling, Calming, Mana }

/// <summary>The worst thing about how a dish tastes (what a cook would fix first). Serialized as numbers: add at the END.</summary>
public enum CraftTasteFault : byte { None, Unsalted, UnderSalted, Salty, TooSalty, TooSour, Bitter, Fiery, Cloying, Perfumed, NotSweet }

/// <summary>
/// A seasoning: what one gram of it brings to food. Grams for what can be weighed (salt, sugar, acid, glutamate, fat, water);
/// a sensory scale for the rest, counted per kilogram of the dish: 1 unit of bitterness in a kilogram is clearly bitter, 1 of
/// pungency warm, 2 hot, 4 fiery; 1 unit of scent in a kilogram comes through plainly. The sources of the weighable numbers are on
/// <see cref="CraftSeasonings"/>; the sensory ones are tuning values, chosen so that the usual amounts a cook uses (a pinch of
/// chopped chilli, a few sage leaves, a pinch of lavender) taste as they do in a kitchen.
/// </summary>
public sealed class CraftSeasoning
{
    public string id = "";
    /// <summary>As the cook says it: "salt", "sage".</summary>
    public string name = "";
    /// <summary>The item names (lowercase) it is, exactly.</summary>
    public string[] names = Array.Empty<string>();
    /// <summary>The usual measure, grams, and its word ("a pinch", "a spoonful", "a splash").</summary>
    public double measure = 1;
    public string measureWord = "pinch";
    /// <summary>Per gram: grams of salt, sugar, fruit acid, vinegar's acetic acid, free glutamate, fat and water.</summary>
    public double salt, sugar, acid, vinegar, glutamate, fat, water;
    /// <summary>Per gram: nucleotides (what makes glutamate taste far stronger: meat, mushrooms), bitterness, pungency and scent, units.</summary>
    public double nucleotide, bitter, pungent, aroma;
    public CraftAromaKind kind;
    /// <summary>Seconds at the boil in an open pot for half its scent to go (a lid keeps it three times as long).</summary>
    public double aromaHalfLife = 1800;
    /// <summary>Its scent and heat are in an oil: water draws them out of what they are on only slowly.</summary>
    public bool oily;
    public CraftVirtue virtue;
    /// <summary>Not food: refused, with <see cref="refusal"/>.</summary>
    public bool poison;
    public string refusal = "";
    /// <summary>A fat for the vessel (it greases the pan rather than flavouring a piece).</summary>
    public bool cookingFat => fat > 0.5;
    /// <summary>A liquid poured into the pot as its liquid, by the cupful or the jug (milk), not sprinkled onto food.</summary>
    public bool pours;
}

/// <summary>
/// The seasonings a kitchen knows, matched by the item's name (exactly, so "Saltpetre" and "Void Salt" are never salt). Weighable
/// numbers come from tables, rounded: sugar in honey about 82 g in 100 g (USDA FoodData Central); table vinegar 4-8 % acetic acid
/// (5 % taken); sea water 3.5 % salt; free glutamate of mushrooms about 40-180 mg in 100 g and of kombu kelp 1600-3200 mg dried
/// (the Umami Information Center's tables; this fresh deep-sea kelp is taken at a quarter of dried). Poisons are refused: the
/// kitchen does not put nightshade, mandrake or poppy into food.
/// </summary>
public static class CraftSeasonings
{
    /// <summary>The kitchen's own salt (the larder): what a Season step with no item means.</summary>
    public const string Salt = "salt";
    /// <summary>Rendered fat from the kitchen's own jars (a dish of rendered fat used to grease the pan).</summary>
    public const string Dripping = "dripping";

    private static readonly List<CraftSeasoning> all = new List<CraftSeasoning>
    {
        new CraftSeasoning { id = Salt, name = "salt", names = N("salt", "rock salt", "sea salt", "table salt", "coarse salt", "kitchen salt"), salt = 1.0, measure = 1, measureWord = "pinch" },
        new CraftSeasoning { id = "seawater", name = "sea water", names = N("seawater", "sea water"), salt = 0.035, water = 0.965, measure = 50, measureWord = "splash" },
        new CraftSeasoning { id = "honey", name = "honey", names = N("honey", "wild honey", "honeycomb"), sugar = 0.82, water = 0.17, aroma = 0.02, kind = CraftAromaKind.Sweet, aromaHalfLife = 2400, measure = 15, measureWord = "spoonful" },
        new CraftSeasoning { id = "vinegar", name = "vinegar", names = N("vinegar", "wine vinegar", "cider vinegar"), vinegar = 0.05, water = 0.94, aroma = 0.01, kind = CraftAromaKind.Sharp, aromaHalfLife = 900, measure = 15, measureWord = "splash" },
        new CraftSeasoning { id = "sourfruit", name = "sourfruit", names = N("sourfruit", "sour fruit"), acid = 0.06, sugar = 0.02, water = 0.85, aroma = 0.03, kind = CraftAromaKind.Sharp, aromaHalfLife = 1500, measure = 20, measureWord = "squeeze" },
        new CraftSeasoning { id = "fire_pepper", name = "fire pepper", names = N("fire pepper", "chilli", "chili", "hot pepper", "red pepper"), pungent = 0.4, aroma = 0.05, kind = CraftAromaKind.Spice, aromaHalfLife = 2400, oily = true, virtue = CraftVirtue.Warming, measure = 2, measureWord = "pinch" },
        new CraftSeasoning { id = "ginger", name = "ginger", names = N("ginger root", "ginger"), pungent = 0.05, aroma = 0.12, kind = CraftAromaKind.Spice, aromaHalfLife = 3000, virtue = CraftVirtue.Warming, measure = 5, measureWord = "slice" },
        new CraftSeasoning { id = "dragontongue", name = "dragontongue", names = N("dragontongue"), pungent = 0.3, aroma = 0.15, kind = CraftAromaKind.Spice, aromaHalfLife = 2400, virtue = CraftVirtue.Warming, measure = 1, measureWord = "pinch" },
        new CraftSeasoning { id = "emberroot", name = "emberroot", names = N("emberroot"), pungent = 0.25, aroma = 0.1, kind = CraftAromaKind.Spice, aromaHalfLife = 3000, virtue = CraftVirtue.Warming, measure = 3, measureWord = "slice" },
        new CraftSeasoning { id = "sage", name = "sage", names = N("sage leaves", "sage"), aroma = 0.35, bitter = 0.02, kind = CraftAromaKind.Herb, aromaHalfLife = 2700, measure = 1, measureWord = "few leaves" },
        new CraftSeasoning { id = "harefoot_clover", name = "clover", names = N("harefoot clover", "clover"), aroma = 0.1, sugar = 0.01, kind = CraftAromaKind.Herb, aromaHalfLife = 1200, measure = 2, measureWord = "pinch" },
        new CraftSeasoning { id = "nettle", name = "nettle", names = N("stinging nettle", "nettle", "nettles"), aroma = 0.05, glutamate = 0.0003, kind = CraftAromaKind.Herb, aromaHalfLife = 1800, measure = 10, measureWord = "handful" },
        new CraftSeasoning { id = "silverleaf", name = "silverleaf", names = N("silverleaf"), aroma = 0.2, kind = CraftAromaKind.Herb, aromaHalfLife = 1500, virtue = CraftVirtue.Mana, measure = 1, measureWord = "leaf" },
        new CraftSeasoning { id = "lavender", name = "lavender", names = N("lavender", "lavender sprigs", "lavender flowers"), aroma = 0.8, bitter = 0.06, kind = CraftAromaKind.Floral, aromaHalfLife = 900, oily = true, virtue = CraftVirtue.Calming, measure = 0.5, measureWord = "pinch" },
        new CraftSeasoning { id = "rose", name = "rose", names = N("rose petals", "rose"), aroma = 0.5, kind = CraftAromaKind.Floral, aromaHalfLife = 700, oily = true, measure = 1, measureWord = "pinch" },
        new CraftSeasoning { id = "chamomile", name = "chamomile", names = N("chamomile", "chamomile flowers"), aroma = 0.25, bitter = 0.05, kind = CraftAromaKind.Floral, aromaHalfLife = 900, virtue = CraftVirtue.Calming, measure = 1, measureWord = "pinch" },
        new CraftSeasoning { id = "marigold", name = "marigold", names = N("marigold", "marigold flowers", "marigold petals"), aroma = 0.08, bitter = 0.02, kind = CraftAromaKind.Floral, aromaHalfLife = 1200, measure = 1, measureWord = "pinch" },
        new CraftSeasoning { id = "moonbloom", name = "moonbloom", names = N("moonbloom", "moonpetal"), aroma = 0.3, bitter = 0.03, kind = CraftAromaKind.Floral, aromaHalfLife = 1200, virtue = CraftVirtue.Mana, measure = 0.5, measureWord = "pinch" },
        new CraftSeasoning { id = "frostmint", name = "frostmint", names = N("frostmint", "frostbloom"), aroma = 0.4, kind = CraftAromaKind.Cool, aromaHalfLife = 900, virtue = CraftVirtue.Cooling, measure = 1, measureWord = "pinch" },
        new CraftSeasoning { id = "mushroom", name = "mushroom", names = N("glowcap mushroom", "glowcap", "mushroom", "mushrooms", "giantcap"), glutamate = 0.001, nucleotide = 0.004, aroma = 0.03, water = 0.9, kind = CraftAromaKind.Earthy, aromaHalfLife = 7200, measure = 20, measureWord = "handful" },
        new CraftSeasoning { id = "kelp", name = "kelp", names = N("deepsea kelp", "kelp", "kombu", "seaweed"), glutamate = 0.008, salt = 0.03, aroma = 0.02, kind = CraftAromaKind.Sea, aromaHalfLife = 7200, measure = 5, measureWord = "strip" },
        new CraftSeasoning { id = "tallow", name = "tallow", names = N("bear tallow", "tallow", "butter", "suet"), fat = 1.0, measure = 15, measureWord = "spoonful" },
        new CraftSeasoning { id = Dripping, name = "dripping", names = N(), fat = 1.0, measure = 15, measureWord = "spoonful" },
        // milk is poured as the pot's liquid (CraftMilk): whole milk's water, fat and lactose - a fifth as sweet as sugar
        new CraftSeasoning { id = CraftMilk.Id, name = "milk", names = N("milk", "cow milk", "cow's milk", "goat milk", "goat's milk", "sheep milk", "sheep's milk", "fresh milk", "jug of milk"),
            water = CraftMilk.Water, fat = 0.033, sugar = 0.048 * 0.2, salt = 0.001, measure = 250, measureWord = "cup", pours = true },
        // not food: refused with the reason a cook would give
        Poison("nightshade", "Nightshade is deadly: it does not go in food.", "nightshade", "nightshade berries", "deadly nightshade"),
        Poison("mandrake", "Mandrake is poison: its alkaloid would sicken whoever ate it.", "mandrake", "mandrake root"),
        Poison("bitterroot", "Bitterroot is poisonous: it does not go in food.", "bitterroot"),
        Poison("dreamshade", "Dreamshade berries bring deep sleep: not for the pot.", "dreamshade berries", "dreamshade"),
        Poison("poppy", "Poppy latex brings sleep: it has no place in food.", "poppy pod", "poppy"),
        Poison("wormwood", "Wormwood is a bitter medicine, not a seasoning: too much of it harms.", "wormwood"),
        Poison("comfrey", "Comfrey heals from the outside: eaten, it harms the liver.", "comfrey", "comfrey leaves"),
    };

    private static readonly Dictionary<string, CraftSeasoning> byName = Index();
    private static readonly Dictionary<string, CraftSeasoning> byId = IndexIds();

    private static string[] N(params string[] names) => names;

    private static CraftSeasoning Poison(string id, string why, params string[] names) =>
        new CraftSeasoning { id = id, name = id, names = names, poison = true, refusal = why, bitter = 1 };

    private static Dictionary<string, CraftSeasoning> Index()
    {
        var d = new Dictionary<string, CraftSeasoning>(StringComparer.Ordinal);
        foreach (CraftSeasoning s in all)
            foreach (string n in s.names)
                d[n] = s;
        return d;
    }

    private static Dictionary<string, CraftSeasoning> IndexIds()
    {
        var d = new Dictionary<string, CraftSeasoning>(StringComparer.Ordinal);
        foreach (CraftSeasoning s in all)
            d[s.id] = s;
        return d;
    }

    /// <summary>Every seasoning the kitchen knows (poisons too: they are refused by name).</summary>
    public static IReadOnlyList<CraftSeasoning> All => all;

    /// <summary>The seasoning with this id (null when none).</summary>
    public static CraftSeasoning Get(string id) => !string.IsNullOrEmpty(id) && byId.TryGetValue(id, out CraftSeasoning s) ? s : null;

    /// <summary>
    /// The seasoning an item is, by any of <paramref name="names"/> (its name, its species' or preset's name): exactly, or with a
    /// plain word in front ("dried sage", "fresh ginger"). Null for anything else.
    /// </summary>
    public static CraftSeasoning Find(params string[] names)
    {
        if (names == null) return null;
        foreach (string raw in names)
        {
            string n = Normal(raw);
            if (n.Length == 0) continue;
            if (byName.TryGetValue(n, out CraftSeasoning s)) return s;
            foreach (string lead in Leads)
                if (n.StartsWith(lead, StringComparison.Ordinal) && byName.TryGetValue(n.Substring(lead.Length), out s))
                    return s;
        }
        return null;
    }

    private static readonly string[] Leads = { "dried ", "fresh ", "wild ", "ground ", "crushed ", "chopped ", "a pinch of ", "a jar of " };

    private static string Normal(string s)
    {
        s = (s ?? "").Trim().ToLowerInvariant().Replace('_', ' ');
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        return s;
    }
}

/// <summary>A scent on or in food: the seasoning it came from and how much of it is left, units.</summary>
public sealed class CraftAromaNote
{
    public string id = "";
    public double units;
}

/// <summary>
/// What is in food for the tongue and the nose, as amounts (not concentrations): grams of salt, sugar, acid, vinegar's acetic acid,
/// free glutamate and fat; units of nucleotides, bitterness and pungency; the scents of the seasonings by what they came from. A
/// piece and the liquid of a pot each hold one; what is judged is the amount over the kilograms of the dish as it is eaten - so
/// boiling a pot down makes it saltier by itself.
/// </summary>
public sealed class CraftTaste
{
    /// <summary>The most different scents kept (the faintest goes when more come).</summary>
    public const int MostAromas = 8;

    public double salt, sugar, acid, vinegar, glutamate, nucleotide, bitter, pungent, fat;
    public readonly List<CraftAromaNote> aromas = new List<CraftAromaNote>();

    public CraftTaste Clone()
    {
        var t = new CraftTaste();
        t.AddScaled(this, 1.0);
        return t;
    }

    /// <summary>Adds <paramref name="grams"/> of <paramref name="s"/> (its fat too: the caller sends a cooking fat to the vessel instead).</summary>
    public void Add(CraftSeasoning s, double grams)
    {
        if (s == null || !(grams > 0)) return;
        salt += s.salt * grams;
        sugar += s.sugar * grams;
        acid += s.acid * grams;
        vinegar += s.vinegar * grams;
        glutamate += s.glutamate * grams;
        nucleotide += s.nucleotide * grams;
        bitter += s.bitter * grams;
        pungent += s.pungent * grams;
        fat += s.fat * grams;
        if (s.aroma > 0) AddAroma(s.id, s.aroma * grams);
    }

    public void AddAroma(string id, double units)
    {
        if (string.IsNullOrEmpty(id) || !(units > 0)) return;
        foreach (CraftAromaNote a in aromas)
            if (a.id == id) { a.units += units; return; }
        aromas.Add(new CraftAromaNote { id = id, units = units });
        if (aromas.Count > MostAromas)
        {
            int weakest = 0;
            for (int i = 1; i < aromas.Count; i++)
                if (aromas[i].units < aromas[weakest].units) weakest = i;
            aromas.RemoveAt(weakest);
        }
    }

    /// <summary>Adds <paramref name="f"/> times <paramref name="o"/>.</summary>
    public void AddScaled(CraftTaste o, double f)
    {
        if (o == null || !(f > 0)) return;
        salt += o.salt * f; sugar += o.sugar * f; acid += o.acid * f; vinegar += o.vinegar * f; glutamate += o.glutamate * f;
        nucleotide += o.nucleotide * f; bitter += o.bitter * f; pungent += o.pungent * f; fat += o.fat * f;
        foreach (CraftAromaNote a in o.aromas) AddAroma(a.id, a.units * f);
    }

    /// <summary>Keeps only <paramref name="f"/> of everything (what fell off, what was eaten).</summary>
    public void Scale(double f)
    {
        f = CraftCooking.Clamp01(f);
        salt *= f; sugar *= f; acid *= f; vinegar *= f; glutamate *= f; nucleotide *= f; bitter *= f; pungent *= f; fat *= f;
        foreach (CraftAromaNote a in aromas) a.units *= f;
    }

    /// <summary>All the scents together, units.</summary>
    public double AromaTotal
    {
        get
        {
            double s = 0;
            foreach (CraftAromaNote a in aromas) s += a.units;
            return s;
        }
    }

    /// <summary>The scents of one kind, units.</summary>
    public double Aroma(CraftAromaKind k)
    {
        double s = 0;
        foreach (CraftAromaNote a in aromas)
        {
            CraftSeasoning def = CraftSeasonings.Get(a.id);
            if (def != null && def.kind == k) s += a.units;
        }
        return s;
    }

    /// <summary>
    /// Scents fade in heat - they are oils that steam carries off: <paramref name="dt"/> seconds at <paramref name="celsius"/>, each
    /// at its own half-life at the boil, slower in the cool (ten times slower at 60 °C and below), three times slower under a lid
    /// (<paramref name="keep"/> 3). Above 160 °C, on a dry face, a herb also scorches: part of what goes turns bitter.
    /// </summary>
    public void Fade(double dt, double celsius, double keep = 1.0)
    {
        if (!(dt > 0) || aromas.Count == 0) return;
        double warm = celsius <= 60 ? 0.1 : celsius >= 100 ? Math.Pow(2.0, (Math.Min(celsius, 250) - 100) / 20.0) : 0.1 + 0.9 * (celsius - 60) / 40.0;
        for (int i = aromas.Count - 1; i >= 0; i--)
        {
            CraftAromaNote a = aromas[i];
            CraftSeasoning def = CraftSeasonings.Get(a.id);
            double hl = (def != null ? def.aromaHalfLife : 1800) * Math.Max(1.0, keep);
            double lost = a.units * (1 - Math.Exp(-Math.Log(2.0) * dt * warm / hl));
            a.units -= lost;
            if (celsius > 160 && def != null && (def.kind == CraftAromaKind.Herb || def.kind == CraftAromaKind.Floral))
                bitter += lost * 0.2 * CraftCooking.Smooth(160, 220, celsius);
            if (a.units < 1e-6) aromas.RemoveAt(i);
        }
    }

    /// <summary>The scent from <paramref name="id"/> left, units.</summary>
    public double AromaOf(string id)
    {
        foreach (CraftAromaNote a in aromas)
            if (a.id == id) return a.units;
        return 0;
    }
}

/// <summary>What a mouthful is like, per kilogram of the dish as eaten (see <see cref="CraftFlavour.Sample"/>).</summary>
public struct CraftTasteSample
{
    /// <summary>g/kg.</summary>
    public double salt, sugar, acid, glutamate, fat;
    /// <summary>Glutamate as it tastes, nucleotides counted (g/kg).</summary>
    public double umami;
    /// <summary>Units per kg.</summary>
    public double bitter, pungent, aroma, floral;
    /// <summary>What the heat gave it, 0 - about 1.5: browning's roast, sugar's caramel, char, acrid smoked fat.</summary>
    public double roast, caramel, burnt, acrid;
    /// <summary>It is a sweet dish (fruit, honey): judged as one.</summary>
    public bool sweet;
    /// <summary>The seasonings that come through, strongest first (ids), and the strongest one's share of the scent.</summary>
    public string first, second;
    /// <summary>The seasoning the heat comes from (the strongest of those that burn), or an empty string.</summary>
    public string heat;
    public double firstUnits, secondUnits;
    /// <summary>The dish's kilograms (to say how much more of something it wants).</summary>
    public double kg;
    /// <summary>
    /// The seasonings' virtues, units per kg: warming is the heat of what burns (capsaicin and gingerol do not boil off) with the
    /// scent of the warming spices; cooling, calming and mana are the scent of their seasonings, which fades in long heat.
    /// </summary>
    public double warming, cooling, calming, mana;
}

/// <summary>A taster's verdict on a mouthful: a score, the worst fault, and the words for it.</summary>
public sealed class CraftTasteVerdict
{
    /// <summary>0 - 1: how good it tastes (the cooking's texture is judged apart).</summary>
    public double score;
    /// <summary>The seasoning's part (salt, or sugar for a sweet dish) and the depth's (savour, roast, scent, warmth, acid), 0 - 1.</summary>
    public double seasoning, depth;
    public CraftTasteFault fault;
    public CraftTasteSample sample;

    /// <summary>A strong fault named in front of the dish ("Over-salted", "Sour"...), or an empty string.</summary>
    public string Prefix
    {
        get
        {
            switch (fault)
            {
                case CraftTasteFault.TooSalty: return "over-salted";
                case CraftTasteFault.TooSour: return "sour";
                case CraftTasteFault.Bitter: return "bitter";
                case CraftTasteFault.Fiery: return "fiery";
                case CraftTasteFault.Cloying: return "sickly-sweet";
                case CraftTasteFault.Perfumed: return sample.first == "lavender" || sample.first == "rose" ? "soapy" : "perfumed";
                default: return "";
            }
        }
    }

    /// <summary>The seasonings that come through, for the dish's name ("sage", "sage and fire pepper"), or an empty string.</summary>
    public string With
    {
        get
        {
            string a = NameOf(sample.first), b = NameOf(sample.second);
            if (a.Length == 0) return "";
            return b.Length == 0 ? a : a + " and " + b;
        }
    }

    /// <summary>The seasonings that come through for their scent - not the one the heat is already named for - or an empty string.</summary>
    public string Scents
    {
        get
        {
            string a = sample.first == sample.heat ? "" : NameOf(sample.first), b = sample.second == sample.heat ? "" : NameOf(sample.second);
            return a.Length == 0 ? b : b.Length == 0 ? a : a + " and " + b;
        }
    }

    /// <summary>The seasonings that come through, as names, strongest first (none, one or two).</summary>
    public List<string> Seasonings
    {
        get
        {
            var l = new List<string>(2);
            string a = NameOf(sample.first), b = NameOf(sample.second);
            if (a.Length > 0) l.Add(a);
            if (b.Length > 0 && b != a) l.Add(b);
            return l;
        }
    }

    private static string NameOf(string id) => CraftSeasonings.Get(id)?.name ?? "";

    /// <summary>One or two sentences for the dish's description, in bands (so dishes alike stack).</summary>
    public string Describe()
    {
        CraftTasteSample s = sample;
        var b = new StringBuilder();
        if (s.sweet)
            b.Append(s.sugar < 40 ? "Hardly sweet." : s.sugar < 80 ? "Lightly sweet." : s.sugar <= 200 ? "Sweet." : "Very sweet.");
        else
            b.Append(s.salt < 3 ? "Unsalted: it tastes flat." : s.salt < 5.5 ? "Under-salted." : s.salt <= 12.5 ? "Well seasoned." : s.salt <= 18 ? "Salty." : "Far too salty.");
        string with = With, heat = NameOf(s.heat), scent = Scents;
        bool warm = s.pungent >= 0.3;
        if (s.pungent >= 2.5) b.Append(heat.Length > 0 ? $" Fiery with {heat}." : " Fiery.");
        else if (s.pungent >= 1.0) b.Append(heat.Length > 0 ? $" Hot with {heat}." : " Hot.");
        else if (warm) b.Append(heat.Length > 0 ? $" Warm with {heat}." : " Warming.");
        if (s.aroma >= 3.0) b.Append(with.Length > 0 ? $" It tastes of nothing but {with}." : " Overpoweringly scented.");
        else if (s.aroma >= 0.25 && (warm ? scent : with).Length > 0) b.Append($" Fragrant with {(warm ? scent : with)}.");
        if (s.umami >= 1.5) b.Append(" Deeply savoury.");
        if (!s.sweet && s.acid >= 6) b.Append(" Sour.");
        else if (s.acid >= 0.8 && (s.fat >= 60 || s.sweet || s.sugar >= 30)) b.Append(" A bright, sharp edge.");
        if (s.bitter >= 1.2) b.Append(" Bitter.");
        return b.ToString();
    }

    /// <summary>
    /// What the cook tastes, as finely as their practice tells it (<paramref name="skill"/> 0 - 1): a novice the worst of it, a
    /// journeyman what it wants, an expert by how much.
    /// </summary>
    public string Tell(double skill)
    {
        CraftTasteSample s = sample;
        var parts = new List<string>();
        if (skill < 0.25)
        {
            switch (fault)
            {
                case CraftTasteFault.TooSalty: case CraftTasteFault.Salty: return "Salty!";
                case CraftTasteFault.Unsalted: case CraftTasteFault.UnderSalted: return "Bland.";
                case CraftTasteFault.TooSour: return "Sour!";
                case CraftTasteFault.Bitter: return "Bitter.";
                case CraftTasteFault.Fiery: return "It burns your mouth!";
                case CraftTasteFault.Cloying: return "Far too sweet.";
                case CraftTasteFault.Perfumed: return "It tastes like perfume.";
                case CraftTasteFault.NotSweet: return "Not sweet enough.";
            }
            return score >= 0.75 ? "It tastes good." : "It is all right.";
        }
        bool expert = skill >= 0.6;
        double kg = Math.Max(0.05, s.kg);
        if (s.sweet)
        {
            if (s.sugar < 60)
                parts.Add(expert ? $"It wants about {Grams((80 - s.sugar) * kg / 0.82)} more honey" : "It wants more sweetness"); // honey is about 82 % sugar
            else if (s.sugar > 250)
                parts.Add("It is far too sweet");
            if (s.salt < 0.5 && s.sugar >= 40)
                parts.Add(expert ? "a tiny pinch of salt would wake the sweetness" : "a pinch of salt would help");
        }
        else if (s.salt < 5.5)
            parts.Add(expert ? $"It wants about {Grams(CraftFlavour.SaltNeeded(s))} more salt" : s.salt < 3 ? "It wants salt" : "It wants a little more salt");
        else if (s.salt > 12.5)
        {
            double water = s.salt > 0 ? kg * (s.salt / CraftFlavour.SaltIdeal - 1) : 0;
            parts.Add(expert ? $"About {s.salt - CraftFlavour.SaltIdeal:0} g a kilo too salty: about {water:0.#} kg more water or food would bring it back" : s.salt > 18 ? "It is far too salty: thin it out" : "A touch too salty");
        }
        else
            parts.Add("The salt is right");
        if (!s.sweet && s.acid < 0.5 && (s.fat >= 60 || s.sugar >= 40))
            parts.Add(expert ? "a splash of acid (vinegar, sourfruit) would lift it" : "it could do with a little sourness");
        else if (s.acid > (s.sweet ? 10 : 6))
            parts.Add("too sour");
        if (s.bitter >= 1.2) parts.Add("bitter");
        string heat = NameOf(s.heat);
        if (s.pungent >= 2.5) parts.Add(heat.Length > 0 ? $"fiery hot with {heat}" : "fiery hot");
        else if (s.pungent >= 1.0) parts.Add(heat.Length > 0 ? $"hot with {heat}" : "hot");
        else if (s.pungent >= 0.3) parts.Add("pleasantly warm");
        string with = With;
        if (s.aroma >= 3.0) parts.Add(with.Length > 0 ? $"the {with} drowns everything" : "the scent drowns everything");
        else if (s.aroma >= 0.25 && with.Length > 0) parts.Add($"the {with} {(with.Contains(" and ") ? "come" : "comes")} through");
        else if (expert && s.aroma < 0.1 && !s.sweet) parts.Add("no herb or spice comes through");
        if (s.umami >= 1.5) parts.Add("deeply savoury");
        else if (expert && s.umami < 0.3 && !s.sweet) parts.Add("it lacks savour (mushroom, kelp or long-simmered bones would give it)");
        if (s.burnt >= 0.5) parts.Add("it tastes burnt");
        if (s.acrid >= 0.5) parts.Add("acrid from smoked fat");
        return CraftKitchenServe.Capital(string.Join("; ", parts)) + ".";
    }

    private static string Grams(double g) => g >= 10 ? $"{g:0} g" : g >= 1 ? $"{g:0.#} g" : "a pinch";
}

/// <summary>
/// Taste: what food is like before it is seasoned, how it changes as it cooks, and how a taster judges it.
/// <list type="bullet">
/// <item><b>What food brings</b> (<see cref="Natural"/>): rounded table values - its own sodium as salt (lean meat about 60 mg in
/// 100 g, USDA), sugars (USDA FoodData Central: carrot 4.7 g, cabbage 3.2 g, tomato 2.6 g, apple 10.4 g, grapes 15.5 g in
/// 100 g), fruit acids (tomato about 0.4 %, apple 0.5 %, strawberry 0.8 %), free glutamate (the Umami Information Center: ripe
/// tomato 140-250 mg in 100 g, cabbage 30-50, potato and carrot about 30, beef and chicken 10-40, pork 10-20). Meat and mushrooms
/// carry nucleotides as well, and glutamate with nucleotides tastes several times stronger than either alone (Yamaguchi 1967):
/// that is why meat with mushrooms, or kelp in a broth, tastes so much more savoury.</item>
/// <item><b>What cooking does</b>: in a pot, salt, sugar, acid and savour pass between the liquid and what is in it until they
/// are even (<see cref="ExchangeRate"/>) - a potato boiled in salted water comes out seasoned, salt meat boiled gives its salt
/// up; water that boils off leaves its salt behind; vinegar's acid goes with the steam, if more slowly than the water; scents
/// fade with heat (herbs added late keep theirs); browning gives roast, browned sugar caramel, char bitterness.</item>
/// <item><b>The judge</b> (<see cref="Judge"/>): savoury food is best salted at about 6-12 g a kilo (the usual salt of soups and
/// cooked meats, about 0.6-1.2 %), too salty past about 16 and inedible past 30; sweet food wants 90-180 g of sugar a kilo and a
/// pinch of salt; a little acid lifts rich or sweet food; bitterness, fierce heat and too much scent take away. The bands are
/// tuning values set to those culinary ranges.</item>
/// </list>
/// </summary>
public static class CraftFlavour
{
    /// <summary>The middle of the savoury salt band, g/kg (what a practised cook seasons to).</summary>
    public const double SaltIdeal = 9.0;
    /// <summary>The salt a sweet dish wants, g/kg (a pinch: it brings out sweetness).</summary>
    public const double SweetSalt = 1.5;
    /// <summary>The bottom of the well-seasoned savoury band, g/kg (the salt table's full marks run from here to 12): salt enough.</summary>
    public const double SaltEnough = 6.0;
    /// <summary>The share of a seasoning sprinkled on a piece that stays on it (the rest falls into the pan): a tuning value.</summary>
    public const double Sticks = 0.85;
    /// <summary>The salt a kept piece carries, g/kg: packed in salt (salt pork and salt fish run 3-6 % and more), smoked (brined first), dried, pickled.</summary>
    public const double SaltedSalt = 40, SmokedSalt = 25, DriedSalt = 20, PickledSalt = 25;
    /// <summary>Vinegar's acetic acid in pickled food, g/kg (pickles are kept below pH 4.6 by about half a per cent of it).</summary>
    public const double PickledVinegar = 6;
    /// <summary>Glutamate a kilogram of bone gives its broth as its collagen comes out, g (a tuning value: a long stock about 0.3 g a litre).</summary>
    public const double BoneGlutamate = 0.3;
    /// <summary>
    /// Acetic acid leaves a boiling pot this many times as fast as the water does, share for share: from a weak solution it is a
    /// little less volatile than water (a rounded relative volatility).
    /// </summary>
    public const double VinegarVolatility = 0.55;

    // ------------------------------------------------------------------ what food brings
    /// <summary>
    /// What <paramref name="kg"/> of food of <paramref name="p"/> brings before any seasoning (<paramref name="words"/>: its item's
    /// name, its meat and part; <paramref name="treatment"/>: how it was kept - "salted", "smoked", "dried", "pickled"). A herb or
    /// spice placed as a piece brings its seasoning's taste (<paramref name="herb"/>).
    /// </summary>
    public static CraftTaste Natural(CraftFoodProfile p, string words, double kg, string treatment = "", CraftSeasoning herb = null)
    {
        var t = new CraftTaste();
        if (p == null || !(kg > 0))
            return t;
        string w = " " + (words ?? "").ToLowerInvariant() + " ";
        switch (p.kind)
        {
            case CraftFoodKind.Meat:
            case CraftFoodKind.Organ:
                t.salt = 1.6;
                t.glutamate = Has(w, "pork", "pig", "boar") ? 0.12 : Has(w, "chicken", "duck", "goose", "poultry") ? 0.3 : Has(w, "beef", "cow") ? 0.25 : 0.2;
                t.nucleotide = 1.0;
                if (p.kind == CraftFoodKind.Organ) { t.bitter = Has(w, "liver", "kidney") ? 0.2 : 0.1; t.glutamate += 0.1; }
                break;
            case CraftFoodKind.Fat:
                t.salt = 0.3;
                break;
            case CraftFoodKind.Blood:
                t.salt = 6.0; t.bitter = 0.2; t.nucleotide = 0.2;
                break;
            case CraftFoodKind.Bone:
                break;
            case CraftFoodKind.Sausage:
                t.salt = p.salt > 0 ? p.salt * 1000 : 18; t.glutamate = 0.2; t.nucleotide = 1.0;
                break;
            case CraftFoodKind.Root:
                t.salt = 0.15;
                if (Has(w, "carrot")) { t.sugar = 47; t.glutamate = 0.33; }
                else if (Has(w, "parsnip")) { t.sugar = 48; t.glutamate = 0.2; }
                else if (Has(w, "beet")) { t.sugar = 68; t.glutamate = 0.2; t.bitter = 0.05; }
                else if (Has(w, "turnip")) { t.sugar = 38; t.glutamate = 0.2; t.bitter = 0.1; }
                else { t.sugar = 8; t.glutamate = 0.3; }
                break;
            case CraftFoodKind.Leaf:
                t.salt = 0.4; t.sugar = 32; t.glutamate = 0.5; t.bitter = 0.15;
                break;
            case CraftFoodKind.Fruit:
                if (Has(w, "tomato")) { t.sugar = 26; t.acid = 4; t.glutamate = 1.8; }
                else if (Has(w, "apple", "pear")) { t.sugar = 104; t.acid = 5; }
                else if (Has(w, "grape")) { t.sugar = 155; t.acid = 6; }
                else if (Has(w, "strawberr", "berry")) { t.sugar = 49; t.acid = 8; }
                else if (Has(w, "bean", "pod", "pea")) { t.sugar = 33; t.glutamate = 0.4; }
                else { t.sugar = 60; t.acid = 4; }
                break;
            case CraftFoodKind.Grain:
                t.sugar = 4; t.glutamate = 0.1;
                break;
            case CraftFoodKind.Egg:
                // whole egg: sodium about 140 mg in 100 g (USDA FoodData Central) - 3.6 g of salt a kilo; a little free glutamate
                t.salt = 3.6; t.sugar = 3.7; t.glutamate = 0.25; t.nucleotide = 0.1;
                break;
        }
        if (p.kind != CraftFoodKind.Bone)
            t.fat = 1000 * CraftCooking.Clamp01(p.fat);
        switch ((treatment ?? "").ToLowerInvariant())
        {
            case "salted": t.salt += SaltedSalt; break;
            case "smoked": t.salt += SmokedSalt; break;
            case "dried": t.salt += DriedSalt; break;
            case "pickled": t.salt += PickledSalt; t.vinegar += PickledVinegar; break;
        }
        if (herb != null && !herb.poison)
        {
            // a herb or spice laid on as a piece is all seasoning
            t.salt = 0; t.sugar = 0; t.acid = 0; t.glutamate = 0; t.bitter = 0; t.nucleotide = 0;
            t.Add(herb, 1000);
            t.fat = 1000 * CraftCooking.Clamp01(p.fat);
        }
        var scaled = new CraftTaste();
        scaled.AddScaled(t, kg);
        return scaled;
    }

    // ------------------------------------------------------------------ in the pot
    /// <summary>
    /// The share of the way to an even taste with the liquid around it that a piece <paramref name="thickness"/> m thick goes per
    /// second at <paramref name="celsius"/>: half the way in a quarter of an hour for 2 cm dice at the boil; four times as long for
    /// a piece twice as thick (diffusion: the time grows with the square of the distance); half as fast for every 25 °C cooler
    /// (salt's diffusivity in food grows a few times over from room heat to the boil). Tuning values in that shape.
    /// </summary>
    public static double ExchangeRate(double celsius, double thickness)
    {
        double size = Math.Max(0.1, thickness / (0.02 / Math.Sqrt(3.0)));
        double t = Math.Min(100.0, Math.Max(0.0, celsius));
        return Math.Log(2.0) / (900.0 * size * size * Math.Pow(2.0, (100.0 - t) / 25.0));
    }

    /// <summary>
    /// <paramref name="dt"/> seconds of exchange between a piece (<paramref name="piece"/>, holding <paramref name="pieceWater"/> kg of
    /// water) and the liquid (<paramref name="liquid"/>, <paramref name="liquidWater"/> kg of water): what dissolves moves toward one
    /// even strength in all the water; scents (oils) move as fast where they are not <see cref="CraftSeasoning.oily"/>, a fifth as
    /// fast where they are; pungency and bitterness at half speed. Nothing is made or lost.
    /// </summary>
    public static void Exchange(CraftTaste piece, double pieceWater, CraftTaste liquid, double liquidWater, double rate, double dt)
    {
        if (piece == null || liquid == null || !(pieceWater > 1e-6) || !(liquidWater > 1e-6) || !(rate > 0) || !(dt > 0))
            return;
        double f = 1 - Math.Exp(-rate * dt);
        double share = pieceWater / (pieceWater + liquidWater);
        Move(ref piece.salt, ref liquid.salt, share, f);
        Move(ref piece.sugar, ref liquid.sugar, share, f);
        Move(ref piece.acid, ref liquid.acid, share, f);
        Move(ref piece.vinegar, ref liquid.vinegar, share, f);
        Move(ref piece.glutamate, ref liquid.glutamate, share, f);
        Move(ref piece.nucleotide, ref liquid.nucleotide, share, f);
        Move(ref piece.pungent, ref liquid.pungent, share, f * 0.5);
        Move(ref piece.bitter, ref liquid.bitter, share, f * 0.5);
        // scents: each toward even - those the piece has, then those only the liquid has (no list is made: this runs every second)
        for (int i = 0; i < piece.aromas.Count; i++)
            Even(piece, liquid, piece.aromas[i].id, share, f);
        for (int i = 0; i < liquid.aromas.Count; i++)
        {
            string id = liquid.aromas[i].id;
            if (piece.AromaOf(id) <= 0) Even(piece, liquid, id, share, f);
        }
    }

    private static void Even(CraftTaste piece, CraftTaste liquid, string id, double share, double f)
    {
        CraftSeasoning def = CraftSeasonings.Get(id);
        double g = def != null && def.oily ? 0.2 : 1.0;
        double p = piece.AromaOf(id), l = liquid.AromaOf(id);
        double flow = (share * (p + l) - p) * Math.Min(1.0, f * g);
        if (flow > 0) { Take(liquid, id, flow); piece.AddAroma(id, flow); }
        else if (flow < 0) { Take(piece, id, -flow); liquid.AddAroma(id, -flow); }
    }

    private static void Move(ref double piece, ref double liquid, double share, double f)
    {
        double total = piece + liquid;
        double flow = (share * total - piece) * Math.Min(1.0, f);
        piece += flow;
        liquid -= flow;
    }

    private static void Take(CraftTaste t, string id, double units)
    {
        foreach (CraftAromaNote a in t.aromas)
            if (a.id == id) { a.units = Math.Max(0, a.units - units); return; }
    }

    /// <summary>Water boiled off a pot (<paramref name="boiledOff"/> of <paramref name="water"/> kg): vinegar's acid goes with it, a little more slowly.</summary>
    public static void BoilOff(CraftTaste liquid, double boiledOff, double water)
    {
        if (liquid == null || !(boiledOff > 0) || !(water > 1e-6)) return;
        liquid.vinegar *= 1 - Math.Min(1.0, boiledOff / water * VinegarVolatility);
    }

    // ------------------------------------------------------------------ a mouthful
    /// <summary>
    /// A mouthful of <paramref name="kg"/> kilograms of food holding <paramref name="t"/>, with what the heat gave it:
    /// <paramref name="brown"/> and <paramref name="charred"/> (its faces' browning and char), <paramref name="caramelShare"/> (the
    /// share of the browning that is browned sugar - caramel - not roast), <paramref name="acrid"/> (fat smoked in the vessel).
    /// <paramref name="sweet"/>: judge it as a sweet dish.
    /// </summary>
    public static CraftTasteSample Sample(CraftTaste t, double kg, double brown, double charred, double acrid, bool sweet, double caramelShare = 0)
    {
        var s = new CraftTasteSample { kg = Math.Max(1e-3, kg), sweet = sweet };
        if (t == null)
            return s;
        double k = 1.0 / s.kg;
        s.salt = Math.Max(0, t.salt * k);
        s.sugar = Math.Max(0, t.sugar * k);
        s.acid = Math.Max(0, (t.acid + t.vinegar) * k);
        s.glutamate = Math.Max(0, t.glutamate * k);
        s.fat = Math.Max(0, t.fat * k);
        double nuc = Math.Max(0, t.nucleotide * k);
        // glutamate with nucleotides tastes up to three times stronger (Yamaguchi's synergy, kept modest here: a tuning share)
        s.umami = s.glutamate * (1 + 2 * CraftCooking.Smooth(0.05, 0.5, nuc));
        s.bitter = Math.Max(0, t.bitter * k);
        s.pungent = Math.Max(0, t.pungent * k);
        double floral = 0, aroma = 0, hot = 0;
        string first = "", second = "", heat = "";
        double u1 = 0, u2 = 0;
        foreach (CraftAromaNote a in t.aromas)
        {
            double u = a.units * k;
            aroma += u;
            CraftSeasoning def = CraftSeasonings.Get(a.id);
            if (def != null && def.kind == CraftAromaKind.Floral) floral += u;
            if (def != null)
                switch (def.virtue)
                {
                    case CraftVirtue.Warming: s.warming += u; break;
                    case CraftVirtue.Cooling: s.cooling += u; break;
                    case CraftVirtue.Calming: s.calming += u; break;
                    case CraftVirtue.Mana: s.mana += u; break;
                }
            if (def != null && def.pungent > 0 && u * def.pungent / Math.Max(1e-9, def.aroma) > hot) { hot = u * def.pungent / Math.Max(1e-9, def.aroma); heat = a.id; }
            if (u > u1) { second = first; u2 = u1; first = a.id; u1 = u; }
            else if (u > u2) { second = a.id; u2 = u; }
        }
        // a seasoning comes through when its scent is plain (one that burns, when its heat is)
        s.heat = s.pungent >= 0.25 ? heat : "";
        s.first = u1 >= 0.15 ? first : s.heat;
        s.second = s.first.Length > 0 && u2 >= 0.15 && u2 >= u1 * 0.3 ? second : "";
        if (s.heat.Length > 0 && s.first != s.heat && s.second != s.heat)
            s.second = s.heat; // the heat's own seasoning is always named
        s.firstUnits = u1;
        s.secondUnits = u2;
        s.aroma = aroma;
        s.floral = floral;
        s.warming += s.pungent;
        double colour = Math.Min(1.5, Math.Max(0, brown));
        double c = CraftCooking.Clamp01(caramelShare);
        s.caramel = colour * c;
        s.roast = colour * (1 - c);
        s.burnt = Math.Max(0, charred);
        s.acrid = Math.Max(0, acrid);
        // char tastes bitter, and so does smoked fat
        s.bitter += 1.2 * CraftCooking.Smooth(0.4, 1.5, s.burnt) + 0.8 * CraftCooking.Smooth(0.3, 1.5, s.acrid);
        return s;
    }

    /// <summary>Salt to add to bring a savoury mouthful to <see cref="SaltIdeal"/>, grams (0 when it has enough).</summary>
    public static double SaltNeeded(CraftTasteSample s) =>
        Math.Max(0, ((s.sweet ? SweetSalt : SaltIdeal) - s.salt) * Math.Max(0.05, s.kg));

    /// <summary>How well salted a savoury mouthful of <paramref name="salt"/> g/kg is, 0 - 1 (a tuning table on the culinary bands).</summary>
    public static double SaltScore(double salt) => CraftCooking.Table(salt, SaltT, SaltS);
    private static readonly double[] SaltT = { 0, 2, 4, 6, 12, 16, 20, 30 };
    private static readonly double[] SaltS = { 0, 0.08, 0.6, 1, 1, 0.65, 0.3, 0 };

    /// <summary>How well sweetened a sweet mouthful of <paramref name="sugar"/> g/kg is, 0 - 1.</summary>
    public static double SugarScore(double sugar) => CraftCooking.Table(sugar, SugarT, SugarS);
    private static readonly double[] SugarT = { 0, 30, 60, 90, 180, 250, 350 };
    private static readonly double[] SugarS = { 0, 0.2, 0.6, 1, 1, 0.5, 0.1 };

    /// <summary>
    /// The taster's verdict on <paramref name="s"/>: <c>(0.6 · seasoning + 0.4 · depth)</c> times what spoils it. Seasoning is the
    /// salt of savoury food (the sugar of sweet food, with a pinch of salt); depth is savour, roast or caramel, scent, warmth and a
    /// lift of acid, each saturating; sourness, bitterness, fierce heat, overpowering scent and cloying sweetness take away. Char
    /// and smoked fat are told but not counted here: the cooking's own score counts them already.
    /// </summary>
    public static CraftTasteVerdict Judge(CraftTasteSample s)
    {
        var v = new CraftTasteVerdict { sample = s };
        double seasoning;
        if (s.sweet)
            seasoning = SugarScore(s.sugar) * (0.85 + 0.15 * CraftCooking.Bump(s.salt, 0.2, 0.8, 3.5, 8)) * (s.salt > 8 ? 0.6 : 1.0);
        else
            seasoning = SaltScore(s.salt);
        double acidLift = s.sweet ? CraftCooking.Bump(s.acid, 0.5, 2, 6, 10)
            : CraftCooking.Bump(s.acid, 0.3, 0.8, 3, 6) * (s.fat >= 60 || s.sugar >= 30 ? 1.0 : 0.5);
        double warm = CraftCooking.Bump(s.pungent, 0.1, 0.4, 1.6, 3.0);
        double scent = CraftCooking.Bump(s.aroma, 0.05, 0.3, 1.8, 3.2);
        double savour = CraftCooking.Smooth(0.1, 1.6, s.umami);
        double roast = CraftCooking.Smooth(0.1, 0.8, s.roast);
        double caramel = CraftCooking.Smooth(0.05, 0.6, s.caramel);
        double depth = 1 - (1 - 0.5 * (s.sweet ? 0.3 * savour : savour)) * (1 - 0.45 * roast) * (1 - 0.4 * caramel) * (1 - 0.4 * scent)
            * (1 - 0.3 * warm) * (1 - 0.35 * acidLift);
        double spoil = 1.0;
        double sour = s.sweet ? CraftCooking.Smooth(10, 20, s.acid) : CraftCooking.Smooth(6, 15, s.acid);
        double bitter = CraftCooking.Smooth(0.6, 2.5, s.bitter);
        double fiery = CraftCooking.Smooth(3.0, 6.0, s.pungent);
        double perfumed = CraftCooking.Smooth(3.0, 6.0, s.aroma) * (0.6 + 0.4 * CraftCooking.Clamp01(s.floral / Math.Max(1e-6, s.aroma)));
        double cloying = s.sweet ? 0 : CraftCooking.Smooth(100, 200, s.sugar) * (1 - CraftCooking.Smooth(2, 6, s.acid) * 0.6);
        spoil *= 1 - 0.8 * sour;
        spoil *= 1 - 0.7 * bitter;
        spoil *= 1 - 0.7 * fiery;
        spoil *= 1 - 0.6 * perfumed;
        spoil *= 1 - 0.5 * cloying;
        v.seasoning = seasoning;
        v.depth = depth;
        v.score = CraftCooking.Clamp01((0.6 * seasoning + 0.4 * depth) * spoil);
        // the worst fault, as a cook would put it first
        double worst = 0;
        void Fault(CraftTasteFault f, double badness)
        {
            if (badness > worst + 1e-9) { worst = badness; v.fault = f; }
        }
        if (s.sweet)
        {
            if (s.sugar < 60) Fault(CraftTasteFault.NotSweet, 0.35 + 0.3 * (1 - s.sugar / 60));
            if (s.sugar > 250) Fault(CraftTasteFault.Cloying, 0.6);
            if (s.salt > 8) Fault(CraftTasteFault.TooSalty, 0.7);
        }
        else
        {
            if (s.salt < 3) Fault(CraftTasteFault.Unsalted, 0.45);
            else if (s.salt < 5.5) Fault(CraftTasteFault.UnderSalted, 0.25);
            if (s.salt > 18) Fault(CraftTasteFault.TooSalty, 0.75);
            else if (s.salt > 12.5) Fault(CraftTasteFault.Salty, 0.3);
            if (cloying > 0.3) Fault(CraftTasteFault.Cloying, 0.4 + 0.4 * cloying);
        }
        if (sour > 0.05) Fault(CraftTasteFault.TooSour, 0.4 + 0.5 * sour);
        if (bitter > 0.2) Fault(CraftTasteFault.Bitter, 0.35 + 0.5 * bitter);
        if (fiery > 0.05) Fault(CraftTasteFault.Fiery, 0.4 + 0.5 * fiery);
        if (perfumed > 0.05) Fault(CraftTasteFault.Perfumed, 0.4 + 0.5 * perfumed);
        return v;
    }

    private static bool Has(string w, params string[] any)
    {
        foreach (string a in any)
            if (w.Contains(a)) return true;
        return false;
    }

    private static bool StartsWithVowel(string w) => !string.IsNullOrEmpty(w) && "aeiou".IndexOf(char.ToLowerInvariant(w[0])) >= 0;

    /// <summary>Grams as a cook says them ("about 4 g", "a pinch").</summary>
    public static string Amount(double grams, CraftSeasoning s = null)
    {
        if (s != null && s.pours && Math.Abs(grams - s.measure) >= s.measure * 0.25)
            return grams >= 950 ? $"about {(grams / 1000).ToString("0.#", CultureInfo.InvariantCulture)} litre{(grams >= 1450 ? "s" : "")}" : $"about {grams.ToString("0", CultureInfo.InvariantCulture)} ml";
        if (s != null && s.measure > 0 && Math.Abs(grams - s.measure) < s.measure * 0.25)
            return (StartsWithVowel(s.measureWord) ? "an " : "a ") + s.measureWord;
        return grams >= 10 ? $"about {grams.ToString("0", CultureInfo.InvariantCulture)} g" : $"about {grams.ToString("0.#", CultureInfo.InvariantCulture)} g";
    }
}
