using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// What a dish is: a piece cooked whole, a pot of stew, soup, broth or porridge, rendered fat, cracklings, a sausage, fresh cheese
/// curdled from milk. Serialized as numbers: add at the END.
/// </summary>
public enum CraftDishForm : byte { Piece, Stew, Soup, Broth, Porridge, RenderedFat, Cracklings, Sausage, BloodSausage, Cheese }

/// <summary>
/// How it was cooked (<see cref="Fresh"/>: not at all - a sausage just made, still raw; <see cref="Curdled"/>: milk heated with acid
/// until it set into curds). Serialized as numbers: add at the END.
/// </summary>
public enum CraftDishMethod : byte { Seared, PanFried, Grilled, Boiled, Stewed, Fried, Rendered, Poached, Fresh, Curdled }

/// <summary>
/// One ingredient as the cook took it from the bag: the raw item and what a copy of it is worth (food, drink, weight, price, the
/// minutes it keeps fresh), the words its dish is named with (the meat of its creature - "venison", "pork" - and the part -
/// "haunch", "potato"), and the values of the copies taken (<see cref="HarvestItemCode"/>: their quality, marks and freshness).
/// </summary>
[Serializable]
public sealed class CraftKitchenIngredient
{
    public string itemId = "";
    /// <summary>The item whose icon and model a dish of it shows: its own id, or for a dish (a sausage) the dish's own icon (empty: its id).</summary>
    public string icon = "";
    public string name = "";
    /// <summary>The meat's word ("venison"; empty for produce and dishes).</summary>
    public string meat = "";
    /// <summary>The part's word ("haunch", "liver", "potato").</summary>
    public string part = "";
    public double food, drink, weight, value;
    /// <summary>Real minutes a copy keeps at 20 °C (0: it does not spoil).</summary>
    public double lifeMinutes;
    /// <summary>Kept already (salted, smoked, dried, pickled): fewer germs, less water.</summary>
    public bool kept;
    /// <summary>The creature carries trichinae (a pig, a boar, a bear...): its flesh must be cooked through.</summary>
    public bool carrier;
    /// <summary>A sausage's fill (0 loose, 1 even, 2 tight): a tight one bursts when it boils inside.</summary>
    public byte fill = 1;
    /// <summary>The values of the copies taken, one each.</summary>
    public readonly List<int> codes = new List<int>();
    /// <summary>Its copies have been taken from the bag (<see cref="codes"/> are theirs); until then they are only spoken for.</summary>
    public bool taken;
    /// <summary>
    /// The values the copies had in the bag, as they were (a farm crop's own values, before they were read as a harvested
    /// piece's for <see cref="codes"/>): what goes back to the bag if the dish cannot be made after all. Null until taken.
    /// </summary>
    [NonSerialized] public List<int> bagCodes;

    /// <summary>The item a dish of it shows.</summary>
    public string Looks => string.IsNullOrEmpty(icon) ? itemId : icon;
}

/// <summary>
/// A dish as an item (<c>"dish:"</c> and the first 128 bits of the SHA-256 of its text, in hex): everything that makes it what it is - its form, how it was
/// cooked, its name and description, what a serving sates, slakes, weighs, fetches and how long it keeps, whether it can carry
/// trichinae, what went into it. Only what is the same for every copy is in it (so two steaks cooked alike stack); each copy's
/// own quality and marks are its value (<see cref="HarvestItemCode"/>). The text is canonical: one dish, one text, one id.
/// </summary>
[Serializable]
public sealed class CraftDish
{
    public const string Prefix = "dish:";
    /// <summary>The text's format: 2 adds the meal (course, taste, salt, virtues). A dish made before reads and writes as 1, so its id stays.</summary>
    public const int Version = 2, FirstVersion = 1;
    public const int MaxChars = 1600;
    public const int MaxIngredients = 8;
    public const int MaxIdLength = 128;
    public const int MaxName = 80;
    public const int MaxDescription = 320;
    /// <summary>Hex digits of the id's hash (the first 128 bits of the SHA-256, as every runtime item named by its hash).</summary>
    public const int HashChars = 32;

    public CraftDishForm form;
    public CraftDishMethod method;
    public string name = "";
    public string description = "";
    /// <summary>The item whose icon and model it shows (its main ingredient).</summary>
    public string icon = "";
    /// <summary>A serving: food, drink, kg, price.</summary>
    public float food, drink, weight, value;
    /// <summary>Real minutes a serving keeps at 20 °C (0: it does not spoil).</summary>
    public float shelfMinutes;
    /// <summary>It may carry live trichinae (a carrier's flesh not cooked through): eating it risks parasites.</summary>
    public bool parasites;
    /// <summary>A sausage's fill: 0 loose, 1 even, 2 tight (a tight one bursts when it boils inside).</summary>
    public byte fill;
    /// <summary>The meat it is mostly of ("venison"; empty when none): a sausage cooked later is named by it.</summary>
    public string meat = "";
    /// <summary>What went into it: the raw items' ids, sorted, each once.</summary>
    public readonly List<string> ingredients = new List<string>();
    /// <summary>The format its text is written in: <see cref="Version"/>, or <see cref="FirstVersion"/> for a dish made before meals (no meal in it).</summary>
    public int format = Version;
    /// <summary>The course it is served as (<see cref="CraftMeal"/>).</summary>
    public CraftCourse course;
    /// <summary>What a taster made of it, 0 - 1; how thirsty its salt makes you, and its seasonings' virtues, 0 - 1 (<see cref="CraftMeal.Mark"/>).</summary>
    public float taste, salty, warming, cooling, calming, mana;

    public CraftDish Clone()
    {
        var d = new CraftDish
        {
            form = form, method = method, name = name, description = description, icon = icon, food = food, drink = drink,
            weight = weight, value = value, shelfMinutes = shelfMinutes, parasites = parasites, fill = fill, meat = meat,
            format = format, course = course, taste = taste, salty = salty, warming = warming, cooling = cooling, calming = calming, mana = mana,
        };
        d.ingredients.AddRange(ingredients);
        return d;
    }

    /// <summary>The item id of this dish.</summary>
    public string Id => Prefix + Hex(Encode());

    /// <summary>Puts the values in their canonical form (rounded, clamped, the ingredients sorted and each once).</summary>
    public void Normalise()
    {
        name = Clip(name, MaxName);
        description = Clip(description, MaxDescription);
        icon = Clip(icon, MaxIdLength);
        meat = Clip(meat, 32).ToLowerInvariant();
        food = Round(Clamp(food, 0, 1000), 0.1f);
        drink = Round(Clamp(drink, 0, 1000), 0.1f);
        weight = Round(Clamp(weight, 0.01f, 100), 0.01f);
        value = Round(Clamp(value, 0.01f, 100000), 0.01f);
        shelfMinutes = (float)Math.Round(Clamp(shelfMinutes, 0, 10000000));
        if (fill > 2) fill = 2;
        if (format != FirstVersion) format = Version;
        if (format == FirstVersion || (byte)course > (byte)CraftCourse.Sweet)
            course = CraftCourse.None;
        taste = Share(taste); salty = Share(salty); warming = Share(warming); cooling = Share(cooling); calming = Share(calming); mana = Share(mana);
        if (format == FirstVersion)
            taste = salty = warming = cooling = calming = mana = 0; // a dish of the first format has no meal: it keeps its text and id
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string s in ingredients)
            if (!string.IsNullOrEmpty(s) && s.Length <= MaxIdLength && set.Count < MaxIngredients) set.Add(s);
        ingredients.Clear();
        ingredients.AddRange(set);
    }

    /// <summary>The canonical text.</summary>
    public string Encode()
    {
        var b = new StringBuilder(256);
        bool first = format == FirstVersion;
        b.Append('d').Append(first ? FirstVersion : Version).Append('|')
            .Append((int)form).Append('|').Append((int)method).Append('|')
            .Append(Escape(name)).Append('|').Append(Escape(description)).Append('|').Append(Escape(icon)).Append('|')
            .Append(Num(food)).Append('|').Append(Num(drink)).Append('|').Append(Num(weight)).Append('|').Append(Num(value)).Append('|')
            .Append(Num(shelfMinutes)).Append('|').Append(parasites ? '1' : '0').Append('|').Append(fill).Append('|')
            .Append(Escape(meat)).Append('|');
        if (!first)
            b.Append((int)course).Append('|').Append(Num(taste)).Append('|').Append(Num(salty)).Append('|').Append(Num(warming)).Append('|')
                .Append(Num(cooling)).Append('|').Append(Num(calming)).Append('|').Append(Num(mana)).Append('|');
        for (int i = 0; i < ingredients.Count; i++)
        {
            if (i > 0) b.Append(',');
            b.Append(Escape(ingredients[i]));
        }
        return b.ToString();
    }

    /// <summary>Reads a dish's text: false for anything that is not one dish's canonical text.</summary>
    public static bool TryDecode(string text, out CraftDish dish)
    {
        dish = null;
        if (string.IsNullOrEmpty(text) || text.Length > MaxChars)
            return false;
        string[] f = text.Split('|');
        bool first = f.Length == 15 && f[0] == "d" + FirstVersion;
        if (!first && (f.Length != 22 || f[0] != "d" + Version))
            return false;
        var d = new CraftDish { format = first ? FirstVersion : Version };
        if (!Small(f[1], (int)CraftDishForm.Cheese, out int form) || !Small(f[2], (int)CraftDishMethod.Curdled, out int method))
            return false;
        d.form = (CraftDishForm)form;
        d.method = (CraftDishMethod)method;
        if (!TryUnescape(f[3], out d.name) || !TryUnescape(f[4], out d.description) || !TryUnescape(f[5], out d.icon))
            return false;
        if (!Float(f[6], out d.food) || !Float(f[7], out d.drink) || !Float(f[8], out d.weight) || !Float(f[9], out d.value) || !Float(f[10], out d.shelfMinutes))
            return false;
        if (f[11] != "0" && f[11] != "1")
            return false;
        d.parasites = f[11] == "1";
        if (!Small(f[12], 2, out int fill))
            return false;
        d.fill = (byte)fill;
        if (!TryUnescape(f[13], out d.meat))
            return false;
        int at = 14;
        if (!first)
        {
            if (!Small(f[14], (int)CraftCourse.Sweet, out int course))
                return false;
            d.course = (CraftCourse)course;
            if (!Float(f[15], out d.taste) || !Float(f[16], out d.salty) || !Float(f[17], out d.warming) || !Float(f[18], out d.cooling)
                || !Float(f[19], out d.calming) || !Float(f[20], out d.mana))
                return false;
            at = 21;
        }
        if (f[at].Length > 0)
        {
            foreach (string part in f[at].Split(','))
            {
                if (!TryUnescape(part, out string id) || id.Length == 0)
                    return false;
                d.ingredients.Add(id);
            }
        }
        if (d.name.Length == 0)
            return false;
        // canonical only: a text that normalises to another is not this dish's
        string again = d.Encode();
        var n = d.Clone();
        n.Normalise();
        if (again != text || n.Encode() != text)
            return false;
        dish = d;
        return true;
    }

    /// <summary>Is <paramref name="id"/> the id of <paramref name="text"/>?</summary>
    public static bool Matches(string id, string text) => id != null && text != null && id == Prefix + Hex(text);

    /// <summary>Is <paramref name="id"/> a dish id (the prefix and 64 lowercase hex digits)?</summary>
    public static bool IsId(string id)
    {
        if (id == null || id.Length != Prefix.Length + HashChars || !id.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        for (int i = Prefix.Length; i < id.Length; i++)
        {
            char c = id[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ the text's pieces
    private static string Hex(string text)
    {
        using (var sha = SHA256.Create())
        {
            byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            var b = new StringBuilder(HashChars);
            for (int i = 0; i < HashChars / 2; i++) b.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
            return b.ToString();
        }
    }

    private static string Num(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static bool Float(string s, out float v)
    {
        v = 0;
        if (string.IsNullOrEmpty(s) || s.Length > 12)
            return false;
        foreach (char c in s)
            if (!((c >= '0' && c <= '9') || c == '.'))
                return false;
        return float.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v);
    }

    private static bool Small(string s, int max, out int v)
    {
        v = 0;
        if (string.IsNullOrEmpty(s) || s.Length > 1 || s[0] < '0' || s[0] > '9')
            return false;
        v = s[0] - '0';
        return v <= max;
    }

    /// <summary>'%', '|', ',' and characters below a space as %XX; everything else as it is.</summary>
    public static string Escape(string s)
    {
        if (string.IsNullOrEmpty(s))
            return "";
        var b = new StringBuilder(s.Length + 8);
        foreach (char c in s)
        {
            if (c == '%' || c == '|' || c == ',' || c < ' ')
                b.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else
                b.Append(c);
        }
        return b.ToString();
    }

    public static bool TryUnescape(string s, out string value)
    {
        value = "";
        if (s == null)
            return false;
        var b = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '|' || c == ',' || c < ' ')
                return false;
            if (c != '%')
            {
                b.Append(c);
                continue;
            }
            if (i + 2 >= s.Length || !HexDigit(s[i + 1], out int hi) || !HexDigit(s[i + 2], out int lo))
                return false;
            int code = hi * 16 + lo;
            if (!(code == '%' || code == '|' || code == ',' || code < ' '))
                return false; // only what Escape escapes, so the text stays canonical
            b.Append((char)code);
            i += 2;
        }
        value = b.ToString();
        return true;
    }

    private static bool HexDigit(char c, out int v)
    {
        v = c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
        return v >= 0;
    }

    private static string Clip(string s, int max)
    {
        s = (s ?? "").Trim();
        return s.Length <= max ? s : s.Substring(0, max).TrimEnd();
    }

    private static float Clamp(float v, float lo, float hi) => float.IsNaN(v) ? lo : v < lo ? lo : v > hi ? hi : v;

    private static float Round(float v, float step) => (float)(Math.Round(v / step) * step);

    // a share, 0 - 1, to the nearest 0.05 (few steps, so dishes alike stay alike)
    private static float Share(float v) => Round(Clamp(v, 0, 1), 0.05f);
}

/// <summary>What serving gives: the dish, one value per copy made, and what the cook is told.</summary>
public sealed class CraftDishServing
{
    public CraftDish dish;
    /// <summary>One value per copy made (<see cref="HarvestItemCode"/>).</summary>
    public readonly List<int> codes = new List<int>();
    public string said = "";
    /// <summary>The score of the cooking, 0-1 (what a judge would give it, before the ingredients' own quality), its taste counted.</summary>
    public double score;
    /// <summary>What a taster made of it (<see cref="CraftFlavour.Judge"/>); null for what is not tasted (rendered fat).</summary>
    public CraftTasteVerdict taste;
    /// <summary>
    /// The kind of dish, plainly - what the cookbook files it under: its name without how it turned out ("grilled venison haunch",
    /// "carrot soup", "bone broth"; <see cref="CraftCookbook.FamilyOf"/>).
    /// </summary>
    public string family = "";
    /// <summary>What the dish showed as it was served: the feats it does and the lessons its mistakes teach (<see cref="CraftCookbook"/>).</summary>
    public CraftCookReview review;
}

/// <summary>
/// Serving at the hearth: what the heat did, named and valued. No recipe decides anything - a dish is classified by its state:
/// how far the heat got into the middle (<see cref="CraftCooking.DonenessOf"/>), the colour of its faces, its texture, the juice it
/// kept, what dissolved into the pot. The cooking's score (0-1) weighs what a cook cares about - tender, juicy, tasty, not burnt,
/// cooked enough - and each copy's quality is its own raw quality times <c>0.4 + 0.6 · score</c>. Germs that survived mark a copy
/// as soiled (it makes whoever eats it ill); poison and taint stay whatever the heat did.
/// <para>The numbers are tuning values unless they say otherwise: cooked food sates a quarter more than raw (cooking makes food
/// more digestible); a cooked dish keeps two and a half times as long as its rawest ingredient; rendered fat forty times.</para>
/// </summary>
public static class CraftKitchenServe
{
    /// <summary>Cooked food sates this much more than raw (a tuning value).</summary>
    public const double CookedFood = 1.25;
    /// <summary>A cooked dish keeps this many times as long as its rawest ingredient, rendered fat this many (tuning values).</summary>
    public const double CookedKeeps = 2.5, FatKeeps = 40;
    /// <summary>A serving of stew, soup, broth or porridge, kg.</summary>
    public const double Bowl = 0.4;
    /// <summary>Drink a kilogram of water in a bowl gives (a tuning value: a bowl of soup slakes like a draught).</summary>
    public const double DrinkPerKg = 50;
    /// <summary>Rendered fat is served by the jar, kg.</summary>
    public const double FatJar = 0.2;
    /// <summary>Germs (log10 per gram) a gut-soiled copy adds, and what a kept one takes away (salt, smoke, drying).</summary>
    public const double SoiledGerms = 2.0, KeptGerms = -2.0;
    /// <summary>
    /// Food energy per gram of fat, and of protein or carbohydrate, kcal: the Atwater general factors (9 and 4). What the heat runs
    /// out of a piece as fat takes that share of its food with it - into the pan, or into a jar when it is poured off.
    /// </summary>
    public const double FatKcal = 9, LeanKcal = 4;

    /// <summary>The share of a food's energy that is in its fat (by the Atwater factors; what is neither water nor fat counted lean).</summary>
    public static double FatEnergyShare(CraftFoodProfile f)
    {
        if (f == null)
            return 0;
        double fat = CraftCooking.Clamp01(f.fat), lean = Math.Max(0, 1 - CraftCooking.Clamp01(f.water) - fat);
        double e = FatKcal * fat + LeanKcal * lean;
        return e > 0 ? FatKcal * fat / e : 0;
    }

    /// <summary>How much more pure fat sates than the tissue it ran out of, weight for weight (by the Atwater factors): lard about 1.2, fatty belly nearer 2.</summary>
    public static double FatRichness(CraftFoodProfile f)
    {
        if (f == null)
            return 1;
        double fat = CraftCooking.Clamp01(f.fat), lean = Math.Max(0, 1 - CraftCooking.Clamp01(f.water) - fat);
        double e = FatKcal * fat + LeanKcal * lean;
        return e > 0 ? FatKcal / e : 1;
    }

    // ------------------------------------------------------------------ a piece cooked whole
    /// <summary>Can <paramref name="p"/> be served as it is? False (with the reason) for a piece the heat has not reached yet.</summary>
    public static bool Ready(CraftCookPiece p, out string why)
    {
        why = "";
        if (p == null)
        {
            why = "There is no such piece.";
            return false;
        }
        bool touched = p.seconds >= 20 && (p.CorePeak >= 30 || p.Brown >= 0.1 || p.MeanNow >= 40);
        if (!touched)
        {
            why = $"{p.name} has hardly been near the heat: cook it first, or take it off.";
            return false;
        }
        if (p.food.kind == CraftFoodKind.Bone)
        {
            why = "Bones are not eaten: serve the pot (their broth) instead.";
            return false;
        }
        return true;
    }

    /// <summary>
    /// A piece served on its own from <paramref name="vessel"/> (<paramref name="inWater"/>: it was cooked in water); <paramref name="w"/>,
    /// the hearth it was cooked on, when there is one (smoked fat in its pan is tasted).
    /// </summary>
    public static CraftDishServing ServePiece(CraftCookPiece p, CraftCookVessel vessel, bool inWater, bool fried, CraftHearthWork w = null)
    {
        CraftKitchenIngredient src = p.source ?? new CraftKitchenIngredient { name = p.name };
        CraftFoodKind kind = p.food.kind;
        var dish = new CraftDish { icon = src.Looks };
        dish.ingredients.Add(src.itemId);
        CraftDishMethod method = vessel == CraftCookVessel.Grill ? CraftDishMethod.Grilled
            : vessel == CraftCookVessel.Pan ? CraftDishMethod.PanFried
            : fried ? CraftDishMethod.Fried
            : !inWater ? CraftDishMethod.PanFried
            : (p.food.collagen > 0 && p.CollagenLeft < 0.45 ? CraftDishMethod.Stewed : CraftDishMethod.Boiled);
        dish.method = method;
        dish.form = CraftDishForm.Piece;
        double score;
        string name;
        double core = p.CorePeak;
        bool charred = p.Char >= 1.0;
        CraftBrowning colour = CraftCooking.BrowningOf(p.Brown, p.Char);
        string methodWord = MethodWord(method);
        string thing = Thing(src, p);
        string eggFamily = null;
        switch (kind)
        {
            case CraftFoodKind.Root:
            case CraftFoodKind.Leaf:
            case CraftFoodKind.Fruit:
            case CraftFoodKind.Grain:
            {
                CraftTexture tex = CraftCooking.ProduceTexture(p.FirmCentre, p.FirmMean);
                score = ProduceScore(kind, p.FirmCentre, p.FirmMean) * BurnFactor(p.Char);
                string texWord = tex == CraftTexture.TenderCrisp || tex == CraftTexture.Soft || tex == CraftTexture.Tender ? "" : CraftCooking.TextureWord(tex) + " ";
                name = Capital((charred ? "charred " : texWord) + methodWord + " " + thing);
                dish.description = $"{Capital(methodWord)} {thing}: {CraftCooking.TextureWord(tex)}" + (colour >= CraftBrowning.Golden ? $", {CraftCooking.BrowningWord(colour)} outside." : ".");
                break;
            }
            case CraftFoodKind.Fat:
            {
                double r = p.RenderedShare;
                score = Bump(r, 0.5, 0.75, 1.01, 1.02) * 0.6 + Bump(p.Brown, 0.3, 0.8, 2.5, 4.0) * 0.4;
                score *= BurnFactor(p.Char);
                dish.form = r >= 0.55 ? CraftDishForm.Cracklings : CraftDishForm.Piece;
                name = dish.form == CraftDishForm.Cracklings
                    ? Capital((charred ? "burnt " : "") + (src.meat.Length > 0 ? src.meat + " " : "") + "cracklings")
                    : Capital((charred ? "charred " : "") + methodWord + " " + thing);
                dish.description = dish.form == CraftDishForm.Cracklings
                    ? "Fat cooked until its grease ran out and it crisped."
                    : $"{Capital(methodWord)} {thing}, still soft with its fat.";
                break;
            }
            case CraftFoodKind.Egg:
            {
                CraftEggs.Dish(p, inWater, fried, w, thing, out name, out string told, out score, out CraftDishMethod how, out eggFamily);
                dish.method = how;
                dish.description = told;
                charred = Math.Max(p.charA, p.charB) >= 1.0;
                break;
            }
            case CraftFoodKind.Blood:
            {
                bool set = core >= 68;
                score = (set ? 0.7 : 0.25) + 0.3 * Bump(core, 68, 72, 85, 98);
                name = set ? "Blood pudding" : "Warm blood";
                dish.description = set ? "Blood cooked until it set." : "Blood warmed but not set.";
                break;
            }
            default:
            {
                // flesh: meat, an organ, a sausage
                CraftDoneness done = CraftCooking.DonenessOf(core);
                score = FleshScore(p, method);
                bool pot = method == CraftDishMethod.Boiled || method == CraftDishMethod.Stewed;
                string doneWord = pot || kind == CraftFoodKind.Organ ? "" : DoneWord(done, kind);
                bool searedRaw = !charred && core < 40 && p.Brown >= 0.15; // browned outside, raw within: seared, whatever it was seared in
                string front = charred ? "charred " : searedRaw ? "seared raw " : doneWord.Length > 0 ? doneWord + " " : "";
                string burst = kind == CraftFoodKind.Sausage && Burst(p, src) ? "burst " : "";
                name = Capital(front + burst + (searedRaw ? "" : methodWord + " ") + thing);
                if (core < 40 && p.Brown >= 0.15) dish.method = CraftDishMethod.Seared;
                dish.description = $"{Capital(methodWord)} {thing}" + (colour >= CraftBrowning.Golden && !pot ? $", {CraftCooking.BrowningWord(colour)} outside" : "")
                    + ". " + CraftHearthWork.Inside(p) + " " + Capital(CraftCooking.TextureWord(CraftCooking.FleshTexture(p.Toughness, p.food.collagen, p.CollagenLeft))) + ".";
                break;
            }
        }
        // the taste: what a taster makes of it counts in the score, names a strong fault and the seasonings, and is described
        CraftTasteVerdict taste = CraftFlavour.Judge(PieceSample(p, w));
        score = WithTaste(score, taste);
        name = Tasted(name, taste, charred, null);
        dish.description = dish.description + " " + taste.Describe();
        dish.name = name;
        // a serving is one copy: what it sates, weighs, fetches and how long it keeps (from the classification, so alike stacks)
        double loss = Math.Round(CraftCooking.Clamp01(p.CookingLoss) * 20) / 20;
        double lossMass = kind == CraftFoodKind.Fat && dish.form == CraftDishForm.Cracklings ? Math.Max(loss, 0.5) : loss;
        bool undercooked = IsUndercooked(p);
        // the fat the heat ran out of it stayed in the vessel (or went into a jar): its share of the food went with it
        double keptFood = 1 - CraftCooking.Clamp01(p.RenderedShare) * FatEnergyShare(p.food);
        dish.food = (float)(src.food * keptFood * (undercooked ? 1.0 : CookedFood) * (charred ? 0.85 : 1.0));
        dish.weight = (float)Math.Max(0.01, src.weight * (1 - lossMass));
        dish.value = (float)Math.Max(0.01, src.value * (1.2 + 0.6 * Math.Round(score * 4) / 4));
        dish.shelfMinutes = (float)(src.lifeMinutes <= 0 ? 0 : src.lifeMinutes * (undercooked ? 1.0 : CookedKeeps));
        dish.parasites = p.TrichinaeAlive;
        CraftMeal.Mark(dish, CraftMeal.CourseOfPiece(kind, taste.sample.sweet), taste);
        dish.Normalise();
        string family = kind == CraftFoodKind.Blood ? "blood pudding"
            : kind == CraftFoodKind.Egg ? eggFamily
            : dish.form == CraftDishForm.Cracklings ? (src.meat.Length > 0 ? src.meat + " " : "") + "cracklings"
            : methodWord + " " + thing;
        var s = new CraftDishServing { dish = dish, score = score, taste = taste, family = CraftCookbook.FamilyOf(family) };
        s.review = CraftCookbook.ReviewPiece(p, s, w);
        bool germs = p.GermsLeft > 0;
        foreach (int code in Codes(src, p.count))
            s.codes.Add(CopyCode(code, score, germs, charred));
        s.said = $"{Count(p.count, dish.name)}" + (dish.parasites ? " (it was not cooked through: a carrier's flesh may still hold trichinae)" : "") + (germs ? " (not cooked enough to be safe)" : "") + ".";
        return s;
    }

    /// <summary>Has the heat left the piece unsafe or raw (germs alive, or flesh that never reached rare)?</summary>
    public static bool IsUndercooked(CraftCookPiece p)
    {
        CraftFoodKind k = p.food.kind;
        if (k == CraftFoodKind.Root || k == CraftFoodKind.Leaf || k == CraftFoodKind.Fruit || k == CraftFoodKind.Grain)
            return p.FirmCentre > 0.85;
        if (k == CraftFoodKind.Egg)
            return CraftEggs.Undercooked(p);
        return p.GermsLeft > 0 || p.CorePeak < 40;
    }

    /// <summary>A sausage split its casing: filled tight and boiled inside.</summary>
    public static bool Burst(CraftCookPiece p, CraftKitchenIngredient src)
    {
        double hottest = 0;
        for (int i = 0; i < CraftCookPiece.Nodes; i++) hottest = Math.Max(hottest, p.peak[i]);
        int fill = src != null ? src.fill : 1;
        return fill >= 2 ? hottest >= 92 : fill == 1 && hottest >= 99.5 && p.CorePeak >= 85;
    }

    // ------------------------------------------------------------------ the pot as a whole
    /// <summary>Can the pot be served as one dish? False with the reason.</summary>
    public static bool PotReady(CraftHearthWork w, out string why)
    {
        why = "";
        if (w == null || w.vessel != CraftCookVessel.Pot)
        {
            why = "Only a pot is served as a whole.";
            return false;
        }
        bool any = false;
        foreach (CraftCookPiece p in w.pieces)
            if (!p.resting) any = true;
        if (!any)
        {
            if (w.milk > 0.01 && w.curdled >= CraftMilk.Split && CraftMilk.Curds(w) >= 0.02)
                return true; // fresh cheese: the curds are strained from the whey
            why = w.milk > 0.01
                ? (w.curdled > 0.05 ? "The milk has only begun to curdle: it wants more heat, or a little more acid."
                    : "There is only milk in the pot: heated with a splash of vinegar or sourfruit it curdles into fresh cheese - or cook something in it.")
                : w.water > 0.05 ? "There is only water in the pot." : "The pot is empty.";
            return false;
        }
        if (w.water <= 0.05 && w.fatPool <= 0.05)
        {
            why = "There is no liquid in the pot: serve the pieces one by one.";
            return false;
        }
        if (w.water <= 0.05)
        {
            why = "That is frying fat, not a stew: serve the pieces one by one.";
            return false;
        }
        if (w.potT < 70 && w.clock < 300)
        {
            why = "The pot has not cooked yet.";
            return false;
        }
        return true;
    }

    /// <summary>The pot served as one dish: stew, soup, broth or porridge, in bowls - or milk curdled alone, fresh cheese.</summary>
    public static CraftDishServing ServePot(CraftHearthWork w)
    {
        if (CraftMilk.OnlyMilk(w))
            return CraftMilk.ServeCheese(w);
        double flesh = 0, produce = 0, bone = 0, grain = 0, fat = 0, blood = 0;
        double food = 0, value = 0, shelf = double.MaxValue, scoreMass = 0, scoreSum = 0;
        bool parasites = false, germs = false, anyShelf = false;
        CraftKitchenIngredient main = null;
        double mainMass = 0, grainMass = 0;
        string grainWord = "";
        var meats = new List<string>();
        var veg = new List<string>();
        var dish = new CraftDish();
        var qualities = new List<double>();
        HarvestMarks carried = HarvestMarks.None;
        foreach (CraftCookPiece p in w.pieces)
        {
            if (p.resting) continue;
            CraftKitchenIngredient src = p.source ?? new CraftKitchenIngredient { name = p.name };
            dish.ingredients.Add(src.itemId);
            CraftFoodKind k = p.food.kind;
            double m = p.mass;
            switch (k)
            {
                case CraftFoodKind.Bone: bone += m; break;
                case CraftFoodKind.Grain: grain += m; break;
                case CraftFoodKind.Fat: fat += m; break;
                case CraftFoodKind.Blood: blood += m; break;
                case CraftFoodKind.Root: case CraftFoodKind.Leaf: case CraftFoodKind.Fruit: produce += m; break;
                default: flesh += m; break;
            }
            if (k != CraftFoodKind.Bone)
                food += src.food * p.count * CookedFood * (1 - CraftCooking.Clamp01(p.poured) * FatEnergyShare(p.food)); // fat poured off is in jars, not in the pot
            value += src.value * p.count;
            if (src.lifeMinutes > 0) { shelf = Math.Min(shelf, src.lifeMinutes); anyShelf = true; }
            parasites |= p.TrichinaeAlive;
            germs |= p.GermsLeft > 0;
            double sc = k == CraftFoodKind.Bone ? 0.6 : PieceScoreInPot(p);
            scoreSum += sc * m;
            scoreMass += m;
            foreach (int code in Codes(src, p.count))
            {
                qualities.Add(HarvestItemCode.QualityOf(code));
                if (HarvestItemCode.TryDecode(code, out _, out HarvestMarks mk))
                    carried |= mk & (HarvestMarks.Poisoned | HarvestMarks.Tainted);
                if (Spoiled(code)) germs = true;
            }
            string word = k == CraftFoodKind.Root || k == CraftFoodKind.Leaf || k == CraftFoodKind.Fruit ? src.part : src.meat;
            if (k == CraftFoodKind.Bone) word = src.meat;
            if (k == CraftFoodKind.Egg) word = string.IsNullOrEmpty(src.part) ? "egg" : src.part;
            if (!string.IsNullOrEmpty(word))
            {
                List<string> list = k == CraftFoodKind.Root || k == CraftFoodKind.Leaf || k == CraftFoodKind.Fruit ? veg : meats;
                if (!list.Contains(word) && k != CraftFoodKind.Bone) list.Add(word);
            }
            if (k == CraftFoodKind.Grain && m > grainMass && !string.IsNullOrEmpty(src.part)) { grainMass = m; grainWord = src.part; }
            if (k != CraftFoodKind.Bone && m > mainMass) { mainMass = m; main = src; }
            if (main == null && k == CraftFoodKind.Bone) main = src;
        }
        // milk poured in: what it sates and fetches, and where it came from
        food += Math.Max(0, w.milkFood);
        value += Math.Max(0, w.milkValue);
        if (w.milkLife > 0) { shelf = Math.Min(shelf, w.milkLife); anyShelf = true; }
        foreach (string id in w.milkFrom)
            if (!string.IsNullOrEmpty(id)) dish.ingredients.Add(id);
        bool creamy = CraftMilk.Share(w) >= CraftMilk.Creamy;
        bool split = w.milk > 0.01 && w.curdled >= CraftMilk.Split;
        double solids = flesh + produce + grain + fat + blood;
        double water = w.water;
        double gelatinShare = water > 0 ? w.gelatin / water : 0;
        string boneMeat = "";
        foreach (CraftCookPiece p in w.pieces)
            if (!p.resting && p.food.kind == CraftFoodKind.Bone && p.source != null && p.source.meat.Length > 0) { boneMeat = p.source.meat; break; }
        double soaked = 0;
        foreach (CraftCookPiece p in w.pieces)
            if (!p.resting && p.food.needsWater) soaked = Math.Max(soaked, p.soaked);
        // the taste of a bowl: the liquid and what is in it, together
        CraftTasteVerdict taste = CraftFlavour.Judge(PotSample(w));
        List<string> seasoned = taste.Seasonings;
        string name, family;
        if (grain > 0 && soaked >= 0.5 && grain * 2 >= flesh + produce)
        {
            dish.form = CraftDishForm.Porridge;
            string porridge = grainWord.Length > 0 ? Capital(grainWord + " porridge") : "Porridge"; // named by its grain (wheat, barley, oats...)
            List<string> with = Merge(Merge(creamy ? new List<string> { "milk" } : new List<string>(), Merge(meats, veg)), seasoned);
            name = with.Count > 0 ? porridge + " with " + Join(with) : porridge;
            family = porridge + (creamy ? " with milk" : "");
        }
        else if (solids <= 0.02 && bone > 0)
        {
            dish.form = CraftDishForm.Broth;
            string strength = gelatinShare >= 0.02 ? "rich " : gelatinShare < 0.008 ? "thin " : "";
            string cloud = w.hardBoil > 900 ? "cloudy " : "";
            name = Capital(strength + cloud + (boneMeat.Length > 0 ? boneMeat + " " : "") + "bone broth") + (seasoned.Count > 0 ? " with " + Join(seasoned) : "");
            family = (boneMeat.Length > 0 ? boneMeat + " " : "") + "bone broth";
        }
        else if (water > 2.0 * solids)
        {
            dish.form = CraftDishForm.Soup;
            string cream = creamy ? "creamy " : "";
            name = Capital(cream + Join(Merge(meats, veg)) + " soup") + (seasoned.Count > 0 ? " with " + Join(seasoned) : "");
            family = cream + Join(Merge(meats, veg)) + " soup";
        }
        else
        {
            dish.form = CraftDishForm.Stew;
            List<string> with = Merge(creamy ? new List<string> { "milk" } : new List<string>(), meats.Count > 0 ? Merge(veg, seasoned) : seasoned);
            name = taste.sample.sweet && meats.Count == 0
                ? "Stewed " + Join(veg) + (with.Count > 0 ? " with " + Join(with) : "") // fruit stewed soft is named as a cook names it
                : Capital(Join(meats.Count > 0 ? meats : veg) + " stew") + (with.Count > 0 ? " with " + Join(with) : "");
            family = (taste.sample.sweet && meats.Count == 0 ? "stewed " + Join(veg) : Join(meats.Count > 0 ? meats : veg) + " stew") + (creamy ? " with milk" : "");
        }
        if (split) name = "Curdled " + Lower(name); // acid and the boil split the milk into curds and whey
        if (w.scorch >= 1.0) name = "Burnt " + Lower(name);
        else if (w.fatSmoked >= 1.0) name = "Acrid " + Lower(name);
        else name = Tasted(name, taste, false, "");
        dish.name = name;
        dish.method = CraftDishMethod.Stewed;
        dish.icon = main != null ? main.Looks : "";
        int servings = (int)Math.Round((solids + water) / Bowl);
        servings = Math.Max(1, Math.Min(30, servings));
        double broth = 0.6 + 0.4 * CraftCooking.Clamp01(gelatinShare / 0.02) - (w.hardBoil > 900 ? 0.15 : 0);
        double flavour = CraftCooking.Clamp01(w.flavour / Math.Max(0.2, water * 0.5));
        double score = scoreMass > 0 ? scoreSum / scoreMass : 0.5;
        score = 0.6 * score + 0.25 * broth + 0.15 * flavour;
        score *= 1 - 0.6 * CraftCooking.Smooth(0.3, 1.5, w.scorch);
        score *= 1 - 0.5 * CraftCooking.Smooth(0.3, 1.5, w.fatSmoked);
        score *= 1 - ScumCost * CraftCooking.Smooth(0.3, 1.0, w.scum); // grey scum left on it: muddy and cloudy
        if (split) score *= 0.7; // grainy curds in thin whey
        if (w.skin >= 0.5) score *= 0.95; // a leathery skin on the milk
        score = WithTaste(CraftCooking.Clamp01(score), taste);
        dish.food = (float)((food + w.gelatin * 40) / servings);
        dish.drink = (float)(water / servings * DrinkPerKg);
        dish.weight = (float)Bowl;
        dish.value = (float)Math.Max(0.01, value * (1.1 + 0.6 * Math.Round(score * 4) / 4) / servings);
        dish.shelfMinutes = anyShelf ? (float)(shelf * (germs ? 1.0 : CookedKeeps)) : 0;
        dish.parasites = parasites;
        dish.description = Describe(dish.form, w, gelatinShare, taste.sample.sweet && meats.Count == 0)
            + (split ? " The milk in it has split into curds and whey." : creamy ? " It is made with milk." : "")
            + (w.skin >= 0.5 ? " A skin has formed on top." : "") + " " + taste.Describe();
        CraftMeal.Mark(dish, CraftMeal.CourseOfPot(dish.form, solids > 0 ? flesh / solids : 0, taste.sample.sweet && meats.Count == 0), taste);
        dish.Normalise();
        var s = new CraftDishServing { dish = dish, score = score, taste = taste, family = CraftCookbook.FamilyOf(family) };
        s.review = CraftCookbook.ReviewPot(w, s, gelatinShare);
        double raw = qualities.Count > 0 ? Mean(qualities) : HarvestItemCode.UnknownQuality;
        HarvestMarks marks = carried | (germs ? HarvestMarks.Contaminated : HarvestMarks.None) | (w.scorch >= 1.0 ? HarvestMarks.Burned : HarvestMarks.None);
        int each = HarvestItemCode.EncodeAged(raw * (0.4 + 0.6 * score), marks, HarvestItemCode.Steps);
        for (int i = 0; i < servings; i++)
            s.codes.Add(each);
        s.said = $"{Count(servings, dish.name, "bowl")}" + (parasites ? " (some flesh in it was not cooked through: it may hold trichinae)" : "") + (germs ? " (not cooked enough to be safe)" : "") + ".";
        return s;
    }

    // ------------------------------------------------------------------ fat run out into the vessel
    /// <summary>The fat run out into the pan, or a dry pot, by the jar: false (with the reason) when there is too little.</summary>
    public static bool FatReady(CraftHearthWork w, out string why)
    {
        why = "";
        double kg = w == null ? 0 : w.vessel == CraftCookVessel.Pan ? w.panFat : w.vessel == CraftCookVessel.Pot && w.water <= 0.05 ? w.fatPool : 0;
        if (kg < FatJar * 0.5)
        {
            why = w != null && w.vessel == CraftCookVessel.Pot && w.water > 0.05 ? "The fat floats on the water: skim it off a dry pot." : "There is not enough fat to pour off.";
            return false;
        }
        return true;
    }

    /// <summary>The fat poured off: rendered fat, by the jar (what the fattiest piece was gives its name).</summary>
    public static CraftDishServing ServeFat(CraftHearthWork w)
    {
        double kg = w.vessel == CraftCookVessel.Pan ? w.panFat : w.fatPool;
        CraftKitchenIngredient from = null;
        CraftCookPiece fattest = null;
        double most = 0;
        foreach (CraftCookPiece p in w.pieces)
        {
            double gave = Math.Max(0, p.RenderedShare - p.poured) * p.mass * p.food.fat;
            if (gave > most) { most = gave; from = p.source; fattest = p; }
        }
        bool fatPiece = from != null && from.part.Length > 0;
        var dish = new CraftDish { form = CraftDishForm.RenderedFat, method = CraftDishMethod.Rendered, icon = from != null ? from.Looks : "" };
        if (from != null) dish.ingredients.Add(from.itemId);
        bool acrid = w.fatSmoked >= 1.0;
        string fatWord = fatPiece && IsFatWord(from.part) ? from.part : (from != null && from.meat.Length > 0 ? from.meat + " dripping" : "dripping");
        dish.name = Capital((acrid ? "acrid " : "") + "rendered " + fatWord);
        dish.description = acrid ? "Fat run out of meat over the fire; it smoked and turned acrid." : "Fat run out of meat over the fire and poured off: it keeps for months.";
        int jars = Math.Max(1, (int)Math.Floor(kg / FatJar + 0.25));
        double score = 1 - 0.7 * CraftCooking.Smooth(0.3, 1.5, w.fatSmoked);
        double foodPerKg = from != null && from.weight > 0 ? from.food / from.weight : 30;
        // rendered fat is the richest food there is: more than the tissue it ran out of, weight for weight (by the Atwater factors)
        dish.food = (float)(foodPerKg * FatJar * FatRichness(fattest?.food));
        dish.weight = (float)FatJar;
        dish.value = (float)Math.Max(0.01, (from != null && from.weight > 0 ? from.value / from.weight : 2) * FatJar * 2.0 * score);
        dish.shelfMinutes = (float)(from != null && from.lifeMinutes > 0 ? from.lifeMinutes * FatKeeps : 0);
        dish.Normalise();
        var s = new CraftDishServing { dish = dish, score = score, family = CraftCookbook.FamilyOf("rendered " + fatWord), review = CraftCookbook.ReviewFat(w) };
        int each = HarvestItemCode.EncodeAged(0.5 + 0.5 * score, acrid ? HarvestMarks.Burned : HarvestMarks.None, HarvestItemCode.Steps);
        for (int i = 0; i < jars; i++) s.codes.Add(each);
        s.said = $"You pour off {Count(jars, dish.name, "jar")}.";
        return s;
    }

    /// <summary>
    /// The fat poured off the vessel into jars: what each piece has run out so far is gone from it for good (a pot served later
    /// does not get it back), and the pan or the pot holds none.
    /// </summary>
    public static void PourOff(CraftHearthWork w)
    {
        if (w == null)
            return;
        foreach (CraftCookPiece p in w.pieces)
            p.poured = Math.Max(p.poured, CraftCooking.Clamp01(p.RenderedShare));
        if (w.vessel == CraftCookVessel.Pan) w.panFat = 0;
        else w.fatPool = 0;
    }

    private static bool IsFatWord(string part)
    {
        string p = part.ToLowerInvariant();
        return p.Contains("lard") || p.Contains("fat") || p.Contains("tallow") || p.Contains("suet") || p.Contains("dripping");
    }

    // ------------------------------------------------------------------ the scores
    /// <summary>Flesh: tender, juicy, tasty; not burnt; cooked enough.</summary>
    public static double FleshScore(CraftCookPiece p, CraftDishMethod method)
    {
        double tender = CraftCooking.Clamp01((3.6 - p.Toughness) / 2.1);
        if (p.food.collagen >= 0.9 && p.CollagenLeft < 0.15) tender = 1.0; // it falls apart: as tender as flesh gets
        double juicy = CraftCooking.Clamp01(1 - (p.CookingLoss - 0.08) / 0.27);
        bool pot = method == CraftDishMethod.Boiled || method == CraftDishMethod.Stewed;
        double flavour = pot ? 0.6 : 0.25 + 0.75 * Bump(p.Brown, 0.25, 0.8, 3.0, 6.0);
        double score = p.food.kind == CraftFoodKind.Organ ? 0.25 * tender + 0.45 * juicy + 0.3 * flavour : 0.35 * tender + 0.35 * juicy + 0.3 * flavour;
        score *= BurnFactor(p.Char);
        double core = p.CorePeak;
        if (core < 40) score *= 0.5;
        else if (core < 49) score *= 0.8;
        if (p.food.kind == CraftFoodKind.Sausage && core < 68) score *= 0.6; // a sausage is eaten cooked through
        if (p.food.poultry && core < 70) score *= 0.6;
        return CraftCooking.Clamp01(score);
    }

    /// <summary>Produce: soft but whole is best; hard or mush less so.</summary>
    public static double ProduceScore(CraftFoodKind kind, double firmCentre, double firmMean)
    {
        if (kind == CraftFoodKind.Grain)
            return 0.3 + 0.7 * Bump(1 - firmCentre, 0.6, 0.85, 1.01, 1.02);
        if (kind == CraftFoodKind.Leaf || kind == CraftFoodKind.Fruit)
            return 0.35 + 0.65 * Bump(1 - firmCentre, 0.3, 0.5, 0.85, 1.0);
        return 0.35 + 0.65 * Bump(1 - firmCentre, 0.55, 0.72, 0.95, 1.0) * (firmMean < 0.02 ? 0.6 : 1.0);
    }

    private static double PieceScoreInPot(CraftCookPiece p)
    {
        CraftFoodKind k = p.food.kind;
        if (k == CraftFoodKind.Root || k == CraftFoodKind.Leaf || k == CraftFoodKind.Fruit || k == CraftFoodKind.Grain)
            return ProduceScore(k, p.FirmCentre, p.FirmMean);
        if (k == CraftFoodKind.Fat || k == CraftFoodKind.Blood)
            return 0.6;
        if (k == CraftFoodKind.Egg)
            return CraftEggs.WhiteSet(p) ? 0.7 : 0.3;
        return FleshScore(p, CraftDishMethod.Stewed);
    }

    // ------------------------------------------------------------------ taste
    /// <summary>
    /// How much of a dish's score hangs on its taste: the cooking's score is taken down by up to this share for food that tastes of
    /// nothing, by none for food a taster would call perfect (a tuning share - the cooking matters most, but salt and a herb lift
    /// plain food as much as a cook would expect).
    /// </summary>
    public const double TasteWeight = 0.25;
    /// <summary>The most grey scum left on a pot takes off its cooking score (a tuning share).</summary>
    public const double ScumCost = 0.1;

    /// <summary>The cooking's <paramref name="score"/> with the taste counted: <c>score · (1 - TasteWeight · (1 - taste))</c>.</summary>
    public static double WithTaste(double score, CraftTasteVerdict taste) =>
        taste == null ? score : CraftCooking.Clamp01(score * (1 - TasteWeight * (1 - CraftCooking.Clamp01(taste.score))));

    /// <summary>Is <paramref name="k"/> flesh (meat, an organ, a sausage, blood)?</summary>
    public static bool IsFlesh(CraftFoodKind k) =>
        k == CraftFoodKind.Meat || k == CraftFoodKind.Organ || k == CraftFoodKind.Sausage || k == CraftFoodKind.Blood;

    /// <summary>What is left of <paramref name="p"/> to eat, kg: its mass less what the cooking took, with the water a grain soaked up.</summary>
    public static double Eaten(CraftCookPiece p) =>
        Math.Max(1e-3, p.mass * (1 - CraftCooking.Clamp01(p.CookingLoss)) + (p.food.needsWater ? p.mass * CraftCooking.GrainWater * CraftCooking.Clamp01(p.soaked) : 0));

    /// <summary>The share of browning that is browned sugar - caramel - in food of <paramref name="sugar"/> g a kilo (a tuning curve).</summary>
    public static double CaramelShare(double sugar) => CraftCooking.Smooth(5, 60, sugar);

    /// <summary>
    /// A mouthful of <paramref name="p"/> as it would be served from <paramref name="w"/> (null: on its own): its taste over what is
    /// left of it to eat, its browning and char, the smoke of burnt fat in a pan. A fruit with 40 g of sugar a kilo, a root, leaf or
    /// grain with 90, is judged as a sweet dish.
    /// </summary>
    public static CraftTasteSample PieceSample(CraftCookPiece p, CraftHearthWork w = null)
    {
        double kg = Eaten(p);
        double sugar = p.taste.sugar / kg;
        CraftFoodKind k = p.food.kind;
        bool sweet = k == CraftFoodKind.Fruit ? sugar >= 40 : (k == CraftFoodKind.Root || k == CraftFoodKind.Leaf || k == CraftFoodKind.Grain) && sugar >= 90;
        double acrid = w != null && w.vessel == CraftCookVessel.Pan ? w.fatSmoked : 0;
        CraftTasteSample s = CraftFlavour.Sample(p.taste, kg, p.Brown, p.Char, acrid, sweet, CaramelShare(sugar));
        s.fat = FatLeft(p) / kg; // what ran out into the pan is not in the mouthful
        return s;
    }

    /// <summary>The fat still in <paramref name="p"/>, g (what the heat ran out of it is in the vessel).</summary>
    public static double FatLeft(CraftCookPiece p) => 1000 * CraftCooking.Clamp01(p.food.fat) * p.mass * (1 - CraftCooking.Clamp01(p.RenderedShare));

    /// <summary>
    /// A bowl from <paramref name="w"/>'s pot: the liquid and every piece in it (bones are not eaten; their savour is in the liquid)
    /// over the pot's whole weight, the pieces' browning by their weight, what caught on the bottom, smoked fat. Judged as a sweet
    /// dish when there is little flesh in it and it is sweet - mostly fruit with 40 g of sugar a kilo, or anything with 90.
    /// </summary>
    public static CraftTasteSample PotSample(CraftHearthWork w)
    {
        CraftTaste t = w.liquor.Clone();
        double kg = Math.Max(0, w.water), flesh = 0, fruit = 0, solids = 0, brown = 0, charred = 0;
        double fat = w.liquor.fat + 1000 * Math.Max(0, w.fatPool);
        foreach (CraftCookPiece p in w.pieces)
        {
            if (p.resting || p.food.kind == CraftFoodKind.Bone) continue;
            double m = Eaten(p);
            t.AddScaled(p.taste, 1.0);
            fat += FatLeft(p);
            kg += m;
            solids += m;
            if (IsFlesh(p.food.kind)) flesh += m;
            if (p.food.kind == CraftFoodKind.Fruit) fruit += m;
            brown += p.Brown * m;
            charred += p.Char * m;
        }
        kg = Math.Max(1e-3, kg);
        double sugar = t.sugar / kg;
        bool sweet = flesh < 0.25 * Math.Max(1e-6, solids) && (sugar >= 90 || (sugar >= 40 && fruit >= 0.5 * solids));
        // a pot's browning is its pieces', thinned by the liquid; what caught on the bottom tastes burnt through it
        double colour = brown / kg, burnt = charred / kg + Math.Max(0, w.scorch);
        CraftTasteSample s = CraftFlavour.Sample(t, kg, colour, burnt, w.fatSmoked, sweet, CaramelShare(sugar));
        s.fat = fat / kg;
        return s;
    }

    /// <summary>
    /// <paramref name="name"/> with its taste: a strong fault in front ("Over-salted ...") - not bitterness when the name already says
    /// it is <paramref name="burnt"/> - and the seasonings that come through after ("... with sage"), unless <paramref name="with"/>
    /// is given (an empty string: the caller named them already).
    /// </summary>
    public static string Tasted(string name, CraftTasteVerdict v, bool burnt, string with)
    {
        if (v == null) return name;
        string front = burnt && v.fault == CraftTasteFault.Bitter ? "" : v.Prefix;
        string after = with ?? Join(v.Seasonings);
        string n = after.Length > 0 ? name + " with " + after : name;
        return front.Length > 0 ? Capital(front + " " + Lower(n)) : n;
    }

    /// <summary>Char takes a dish's score down: a little colour is flavour, black is bitter.</summary>
    public static double BurnFactor(double charred) => 1 - 0.7 * CraftCooking.Smooth(0.3, 1.5, charred);

    /// <summary>1 between <paramref name="b"/> and <paramref name="c"/>, rising from <paramref name="a"/> and falling to <paramref name="d"/>.</summary>
    public static double Bump(double v, double a, double b, double c, double d)
    {
        if (v <= a || v >= d) return 0;
        if (v < b) return (v - a) / Math.Max(1e-9, b - a);
        if (v <= c) return 1;
        return (d - v) / Math.Max(1e-9, d - c);
    }

    // ------------------------------------------------------------------ each copy
    /// <summary>The copies' values as taken, padded to <paramref name="count"/> with unknown ones.</summary>
    private static List<int> Codes(CraftKitchenIngredient src, int count)
    {
        var list = new List<int>(count);
        for (int i = 0; i < count; i++)
            list.Add(src != null && i < src.codes.Count ? src.codes[i] : 0);
        return list;
    }

    private static bool Spoiled(int code) =>
        HarvestItemCode.IsAged(code) && HarvestItemCode.Rules.IsSpoiled(HarvestItemCode.FreshnessOf(code))
        || (HarvestItemCode.TryDecode(code, out _, out HarvestMarks m) && (m & HarvestMarks.Spoiled) != 0);

    /// <summary>
    /// A copy's value: its raw quality (freshness counted) times <c>0.4 + 0.6 · score</c>, fresh as a dish; poison and taint carried
    /// over, soiled when germs lived through the heat or it had already rotted, burned when charred.
    /// </summary>
    public static int CopyCode(int rawCode, double score, bool germs, bool charred)
    {
        double q = HarvestItemCode.QualityOf(rawCode);
        HarvestMarks marks = HarvestMarks.None;
        if (HarvestItemCode.TryDecode(rawCode, out _, out HarvestMarks m))
            marks = m & (HarvestMarks.Poisoned | HarvestMarks.Tainted);
        if (germs || Spoiled(rawCode))
            marks |= HarvestMarks.Contaminated;
        if (charred)
            marks |= HarvestMarks.Burned;
        return HarvestItemCode.EncodeAged(q * (0.4 + 0.6 * CraftCooking.Clamp01(score)), marks, HarvestItemCode.Steps);
    }

    // ------------------------------------------------------------------ words
    /// <summary>The meat of a creature as a cook names it.</summary>
    public static string MeatOf(string anatomyId, string creatureName)
    {
        switch ((anatomyId ?? "").ToLowerInvariant())
        {
            case "deer": return "venison";
            case "boar": case "pig": return "pork";
            case "cow": return "beef";
            case "sheep": return "mutton";
            case "goat": return "goat";
            case "horse": return "horse";
            case "rabbit": return "rabbit";
            case "chicken": return "chicken";
            case "duck": return "duck";
            case "giant_turtle": return "turtle";
            case "giant_spider": return "spider";
            case "giant_serpent": return "serpent";
            case "salmon": return "salmon";
        }
        string n = (creatureName ?? anatomyId ?? "").Trim().ToLowerInvariant();
        return n.Length > 0 ? n : "meat";
    }

    /// <summary>Creatures whose flesh carries trichinae (pigs, boars, bears; the flesh-eaters of the wilds).</summary>
    public static bool CarriesTrichinae(string anatomyId)
    {
        switch ((anatomyId ?? "").ToLowerInvariant())
        {
            case "pig": case "boar": case "bear": case "wolf": case "cerberus": case "hydra": return true;
            default: return false;
        }
    }

    /// <summary>Birds: their flesh is cooked through (salmonella), never served pink.</summary>
    public static bool IsPoultry(string anatomyId)
    {
        switch ((anatomyId ?? "").ToLowerInvariant())
        {
            case "chicken": case "duck": case "eagle": return true;
            default: return false;
        }
    }

    public static string MethodWord(CraftDishMethod m)
    {
        switch (m)
        {
            case CraftDishMethod.Seared: return "seared";
            case CraftDishMethod.PanFried: return "pan-fried";
            case CraftDishMethod.Grilled: return "grilled";
            case CraftDishMethod.Boiled: return "boiled";
            case CraftDishMethod.Stewed: return "stewed";
            case CraftDishMethod.Fried: return "fried";
            case CraftDishMethod.Rendered: return "rendered";
            case CraftDishMethod.Poached: return "poached";
            case CraftDishMethod.Curdled: return "curdled";
            default: return "fresh";
        }
    }

    private static string DoneWord(CraftDoneness d, CraftFoodKind kind)
    {
        if (kind == CraftFoodKind.Sausage)
            return d >= CraftDoneness.MediumWell ? "" : "pink";
        switch (d)
        {
            case CraftDoneness.Raw: return "raw";
            case CraftDoneness.Blue: return "blue";
            case CraftDoneness.Rare: return "rare";
            case CraftDoneness.MediumRare: return "medium-rare";
            case CraftDoneness.Medium: return "medium";
            case CraftDoneness.MediumWell: return "medium-well";
            default: return "well-done";
        }
    }

    /// <summary>"venison haunch", "potato", "venison sausage".</summary>
    private static string Thing(CraftKitchenIngredient src, CraftCookPiece p)
    {
        string part = (src.part ?? "").Trim().ToLowerInvariant();
        string meat = (src.meat ?? "").Trim().ToLowerInvariant();
        if (p.food.kind == CraftFoodKind.Sausage)
            return (meat.Length > 0 ? meat + " " : "") + "sausage";
        if (part.Length == 0)
            part = (src.name ?? p.name ?? "").Trim().ToLowerInvariant();
        if (meat.Length == 0 || part.Contains(meat))
            return part.Length > 0 ? part : "food";
        return meat + " " + part;
    }

    private static string Describe(CraftDishForm form, CraftHearthWork w, double gelatinShare, bool sweet = false)
    {
        string body = gelatinShare >= 0.02 ? "It sets to a jelly when cold." : gelatinShare >= 0.008 ? "Its broth has body." : sweet ? "" : "Its broth is thin.";
        string clear = w.hardBoil > 900 ? " Boiled hard, it is cloudy." : "";
        string scum = w.scum >= 0.5 ? " Grey scum floats on it." : "";
        string burnt = w.scorch >= 1.0 ? " It caught on the bottom and tastes burnt." : w.scorch >= 0.3 ? " A little caught on the bottom." : "";
        switch (form)
        {
            case CraftDishForm.Broth: return "Bones simmered in water. " + body + clear + scum + burnt;
            case CraftDishForm.Porridge: return "Grain simmered until it took up the water." + scum + burnt;
            case CraftDishForm.Soup: return "A thin soup, served by the bowl. " + body + clear + scum + burnt;
            default: return (sweet ? "Fruit stewed soft, served by the bowl." + (body.Length > 0 ? " " : "") : "A stew, served by the bowl. ") + body + scum + burnt;
        }
    }

    private static List<string> Merge(List<string> a, List<string> b)
    {
        var all = new List<string>(a);
        foreach (string s in b) if (!all.Contains(s)) all.Add(s);
        return all;
    }

    /// <summary>"a", "a and b", "a, b and c".</summary>
    public static string Join(List<string> words)
    {
        if (words.Count == 0) return "";
        if (words.Count == 1) return words[0];
        var b = new StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            if (i > 0) b.Append(i == words.Count - 1 ? " and " : ", ");
            b.Append(words[i]);
        }
        return b.ToString();
    }

    private static string Count(int n, string name, string unit = null)
    {
        if (unit == null)
            return n == 1 ? name : $"{n} × {name}";
        return n == 1 ? $"A {unit} of {Lower(name)}" : $"{n} {unit}s of {Lower(name)}";
    }

    public static string Capital(string s)
    {
        s = (s ?? "").Trim();
        return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    private static string Lower(string s) => string.IsNullOrEmpty(s) ? "" : char.ToLowerInvariant(s[0]) + s.Substring(1);

    private static double Mean(List<double> v)
    {
        double s = 0;
        foreach (double x in v) s += x;
        return v.Count > 0 ? s / v.Count : 0;
    }
}
