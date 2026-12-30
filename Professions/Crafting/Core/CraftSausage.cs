using System;
using System.Collections.Generic;

/// <summary>The grinder's plate: coarse (about 8 mm holes) or fine (about 4.5 mm).</summary>
public enum CraftGrindPlate : byte { Coarse, Fine }

/// <summary>What goes into a sausage: lean, fat, blood, grain (a blood sausage's filler).</summary>
public enum CraftSausagePart : byte { Lean, Fat, Blood, Grain }

/// <summary>One ingredient of a sausage: the raw item and how much of it.</summary>
[Serializable]
public sealed class CraftSausageInput
{
    public CraftKitchenIngredient source = new CraftKitchenIngredient();
    public CraftSausagePart part;
    public int count = 1;
    /// <summary>kg (all the copies).</summary>
    public double mass;
}

/// <summary>
/// A sausage made by hand at the butcher's bench, step by step - everything that makes a good one or a bad one is a thing the cook
/// does or fails to do:
/// <list type="bullet">
/// <item><b>Cold</b>: meat and fat are kept near freezing. Every pass through the grinder and every minute of kneading warms the
/// mix (the crank's friction, the cook's hands); above about 7-14 °C the fat smears instead of cutting clean and the sausage turns
/// out greasy and crumbly. The cold box chills the mix back down (to 3 °C over some quarter of an hour of kitchen time).</item>
/// <item><b>Grind</b>: once through the coarse plate, or on through the fine one; cranking hard is quick but warms it more.</item>
/// <item><b>Salt</b>: about 1.5-2.2 % of the mass is the usual measure - too little and the meat does not bind, too much and it is
/// harsh.</item>
/// <item><b>Mix</b>: kneading with the salt draws out the meat's proteins until the mix turns sticky and holds together (the bind);
/// it takes salt to happen at all.</item>
/// <item><b>Stuff</b>: into casings - cleaned intestines, which hold so many kilograms each - firmly but not too tight: loose leaves
/// air pockets, tight bursts the casing (now, or later when the inside boils on the fire).</item>
/// <item><b>Link</b>: twisted into links of a size the cook chooses.</item>
/// </list>
/// A blood sausage is blood, fat and grain stirred together and stuffed, never ground; it is cooked by poaching it gently.
/// The temperatures, the warming per pass and per kneading, the bind and the ideals are tuning values of a plausible size
/// (charcuterie practice keeps the mix below about 4 °C and salts at 1.5-2 %).
/// </summary>
public sealed class CraftSausageWork
{
    public const double ColdBox = 3.0;
    /// <summary>The cold box's time constant, kitchen seconds.</summary>
    public const double ChillTau = 600;
    /// <summary>Fat begins to smear above this, smears freely at <see cref="SmearAt"/>, °C.</summary>
    public const double SmearFrom = 7, SmearAt = 14;
    /// <summary>Filling one copy of cleaned intestines cases, kg.</summary>
    public const double CasingKg = 4.0;
    public const double MinLink = 0.06, MaxLink = 0.3;
    public const int MostParts = 8;
    /// <summary>Kitchen seconds each step takes (a pass through the grinder, a round of kneading, stuffing, linking).</summary>
    public const double GrindSeconds = 120, MixSeconds = 60, StuffSeconds = 180, LinkSeconds = 120;

    public readonly List<CraftSausageInput> parts = new List<CraftSausageInput>();
    /// <summary>Casings brought: their item and copies, and the kilograms they case.</summary>
    public CraftKitchenIngredient casing = new CraftKitchenIngredient();
    public int casings;
    public bool blood;
    /// <summary>The batch is made (<see cref="Begin"/>): nothing more is laid out, the work goes on.</summary>
    public bool begun;
    /// <summary>The mix, °C.</summary>
    public double temperature = 12;
    public double ambient = 20;
    /// <summary>0 not ground, 1 through the coarse plate, 2 through the fine.</summary>
    public int ground;
    public int passes;
    /// <summary>Smeared fat, 0-1.</summary>
    public double smear;
    /// <summary>Salt, a share of the mass (0.018 is 1.8 %).</summary>
    public double salt;
    public bool salted;
    /// <summary>How well the mix holds together, 0-1.</summary>
    public double bind;
    public int kneads;
    /// <summary>Stuffed: the kilograms in casings, the share of air pockets, how tight (0-1); burst on stuffing, kg lost.</summary>
    public double stuffed, air, tight, burstKg;
    public int links;
    public double linkKg;
    public double clock;
    public string said = "";

    public double Mass
    {
        get
        {
            double s = 0;
            foreach (CraftSausageInput p in parts) s += p.mass;
            return s;
        }
    }

    public double MassOf(CraftSausagePart part)
    {
        double s = 0;
        foreach (CraftSausageInput p in parts) if (p.part == part) s += p.mass;
        return s;
    }

    /// <summary>The share of fat in it (fat tissue counted at its fat, lean at a few per cent).</summary>
    public double FatShare
    {
        get
        {
            double m = Mass;
            if (m <= 0) return 0;
            double fat = 0;
            foreach (CraftSausageInput p in parts)
                fat += p.mass * (p.part == CraftSausagePart.Fat ? 0.8 : p.part == CraftSausagePart.Lean ? 0.05 : p.part == CraftSausagePart.Blood ? 0.002 : 0.02);
            return fat / m;
        }
    }

    public bool Stuffed => stuffed > 0;
    public bool Linked => links > 0;

    /// <summary>Can the parts make a sausage? (Lean meat, or blood for a blood sausage; casings enough for some of it.)</summary>
    public bool CanBegin(out string why)
    {
        why = "";
        if (parts.Count == 0)
        {
            why = "Lay the meat on the bench first.";
            return false;
        }
        if (parts.Count > MostParts)
        {
            why = "That is more than one batch.";
            return false;
        }
        bool lean = MassOf(CraftSausagePart.Lean) > 0, bl = MassOf(CraftSausagePart.Blood) > 0;
        if (!lean && !bl)
        {
            why = "A sausage needs lean meat - or blood, for a blood sausage.";
            return false;
        }
        if (lean && bl)
        {
            why = "Make a meat sausage or a blood sausage, not both in one.";
            return false;
        }
        if (casings <= 0)
        {
            why = "There is nothing to stuff it into: bring cleaned intestines for casings.";
            return false;
        }
        if (Mass < MinLink)
        {
            why = "There is too little for even one sausage.";
            return false;
        }
        return true;
    }

    public void Begin()
    {
        begun = true;
        blood = MassOf(CraftSausagePart.Blood) > 0;
        said = blood
            ? "Blood, fat and grain are on the bench: salt it, stir it together, and stuff it."
            : "The meat is on the bench: keep it cold, grind it, salt and knead it, then stuff it.";
    }

    /// <summary><paramref name="seconds"/> of kitchen time with the mix sitting out on the bench: it warms toward the room.</summary>
    public void Wait(double seconds)
    {
        if (seconds > 0 && !Stuffed)
            Pass(Math.Min(seconds, 6 * 3600));
    }

    private void Pass(double seconds)
    {
        // the mix drifts toward the room while it is out of the cold box
        temperature += (ambient - temperature) * (1 - Math.Exp(-seconds / 3600.0));
        clock += seconds;
    }

    /// <summary>Into the cold box for <paramref name="minutes"/> kitchen minutes.</summary>
    public string Chill(double minutes)
    {
        if (Stuffed) return "It is stuffed already: there is no need.";
        double s = CraftCooking.Clamp(minutes, 1, 60) * 60;
        temperature = ColdBox + (temperature - ColdBox) * Math.Exp(-s / ChillTau);
        clock += s;
        return said = $"Into the cold box: the mix is {Feel(temperature)}.";
    }

    /// <summary>Through the grinder: <paramref name="speed"/> 0 (slow) - 1 (cranked hard).</summary>
    public string Grind(CraftGrindPlate plate, double speed)
    {
        if (blood) return said = "Blood is not ground: stir it.";
        if (Stuffed) return said = "It is stuffed already.";
        if (passes >= 3) return said = "It has been through the grinder enough: any more and it is paste.";
        speed = CraftCooking.Clamp01(speed);
        double warm = (plate == CraftGrindPlate.Fine ? 2.5 : 1.5) + 2.5 * speed;
        temperature += warm;
        double sm = CraftCooking.Smooth(SmearFrom, SmearAt, temperature) * (0.45 + 0.55 * speed) * 0.6;
        smear = CraftCooking.Clamp01(smear + sm * (1 - smear));
        ground = Math.Max(ground, plate == CraftGrindPlate.Fine ? 2 : 1);
        passes++;
        Pass(GrindSeconds * (1.3 - 0.6 * speed));
        string how = sm > 0.15 ? "The fat smears greasy through the plate." : sm > 0.03 ? "It comes through a little soft." : "It comes through in clean, cold strands.";
        return said = $"Through the {(plate == CraftGrindPlate.Fine ? "fine" : "coarse")} plate. {how} It is {Feel(temperature)}.";
    }

    /// <summary>Salt worked in: <paramref name="percent"/> of the mass.</summary>
    public string Salt(double percent)
    {
        if (Stuffed) return said = "It is stuffed already.";
        salt = CraftCooking.Clamp(percent, 0, 5) / 100.0;
        salted = true;
        return said = $"You weigh out the salt: {percent:0.0} % of the mass ({Mass * salt * 1000:0} g).";
    }

    /// <summary>A round of kneading (<paramref name="strokes"/>: how long).</summary>
    public string Mix(int strokes)
    {
        if (Stuffed) return said = "It is stuffed already.";
        if (!blood && ground == 0) return said = "Grind it first.";
        int n = Math.Max(1, Math.Min(60, strokes));
        double saltWorks = CraftCooking.Smooth(0.006, 0.018, salt);
        bind += (1 - bind) * (1 - Math.Exp(-0.06 * n * saltWorks));
        temperature += 0.06 * n;
        if (!blood)
            smear = CraftCooking.Clamp01(smear + CraftCooking.Smooth(SmearFrom + 3, SmearAt + 4, temperature) * 0.01 * n);
        kneads += n;
        Pass(MixSeconds * n / 20.0);
        string feel = blood ? (bind > 0.5 ? "It is stirred smooth." : "It is still streaky.")
            : bind > 0.85 ? "It is very sticky and pulls in strands: a strong bind (more makes it rubbery)."
            : bind > 0.55 ? "It turns sticky and clings to your hand: it binds."
            : saltWorks < 0.2 ? "It stays loose and wet: without salt it will not bind."
            : "It is still loose.";
        return said = feel + $" It is {Feel(temperature)}.";
    }

    /// <summary>Stuffs all of it into the casings at <paramref name="pressure"/> (0 loose - 1 as tight as it goes).</summary>
    public string Stuff(double pressure)
    {
        if (Stuffed) return said = "It is stuffed already.";
        if (!blood && ground == 0) return said = "Grind it first.";
        pressure = CraftCooking.Clamp01(pressure);
        double can = casings * CasingKg;
        double mass = Math.Min(Mass, can);
        tight = pressure;
        air = CraftCooking.Clamp01((0.55 - pressure) * 1.3) + (1 - bind) * 0.1;
        burstKg = pressure > 0.9 ? mass * (pressure - 0.9) * 1.5 : 0;
        stuffed = mass - burstKg;
        Pass(StuffSeconds);
        string how = pressure > 0.9 ? "The casing splits as it fills: some of it is lost." : pressure > 0.8 ? "It fills tight and shiny." : pressure >= 0.45 ? "It fills firm and even." : "It fills loose: air pockets show under the skin.";
        string left = Mass > can + 1e-6 ? $" The casings take only {can:0.#} kg of it; the rest is left over." : "";
        return said = how + left;
    }

    /// <summary>Twists the stuffed casing into links of <paramref name="kg"/> each.</summary>
    public string Link(double kg)
    {
        if (!Stuffed) return said = "Stuff it first.";
        if (Linked) return said = "It is linked already.";
        linkKg = CraftCooking.Clamp(kg, MinLink, MaxLink);
        int n = (int)Math.Floor(stuffed / linkKg + 1e-9);
        int burst = tight > 0.85 ? Math.Max(1, (int)Math.Round(n * (tight - 0.85) * 1.5)) : 0;
        links = Math.Max(0, n - burst);
        Pass(LinkSeconds);
        if (links == 0) return said = "There is not enough for a link of that size.";
        return said = burst > 0 ? $"You twist it into {links} links; {burst} split at the twist (filled too tight)." : $"You twist it into {links} links.";
    }

    /// <summary>How good the work is, 0-1 (before the ingredients' own quality).</summary>
    public double Score
    {
        get
        {
            if (blood)
            {
                double b = Bump(bind, 0.3, 0.5, 1.0, 1.01);
                double s = Bump(salt, 0.004, 0.01, 0.02, 0.035);
                double grain = CraftCooking.Clamp01(MassOf(CraftSausagePart.Grain) / Math.Max(1e-6, Mass) / 0.15);
                return CraftCooking.Clamp01(0.3 * b + 0.3 * s + 0.2 * (1 - air) + 0.2 * (0.5 + 0.5 * grain));
            }
            double cold = 1 - smear;
            double bindS = Bump(bind, 0.3, 0.6, 0.9, 1.0);
            double saltS = Bump(salt, 0.008, 0.015, 0.022, 0.035);
            double fatS = Bump(FatShare, 0.08, 0.2, 0.32, 0.5);
            double airS = 1 - air;
            double grindS = ground == 0 ? 0 : passes > 2 ? 0.7 : 1;
            return CraftCooking.Clamp01(0.25 * cold + 0.2 * bindS + 0.2 * saltS + 0.15 * fatS + 0.1 * airS + 0.1 * grindS);
        }
    }

    /// <summary>Can the links be taken off the bench?</summary>
    public bool CanFinish(out string why)
    {
        why = "";
        if (!Stuffed) { why = "It is not stuffed yet."; return false; }
        if (!Linked) { why = "Twist it into links first."; return false; }
        return true;
    }

    /// <summary>The links as raw sausages: the dish and a value per link. Every part and casing copy is used up.</summary>
    public CraftDishServing Finish()
    {
        var d = new CraftDish
        {
            form = blood ? CraftDishForm.BloodSausage : CraftDishForm.Sausage,
            method = CraftDishMethod.Fresh,
            fill = (byte)(tight > 0.8 ? 2 : tight >= 0.45 ? 1 : 0),
        };
        string meat = "";
        double most = 0, food = 0, value = 0, life = double.MaxValue;
        bool anyLife = false, parasites = false;
        var qualities = new List<double>();
        HarvestMarks carried = HarvestMarks.None;
        bool soiled = false;
        foreach (CraftSausageInput p in parts)
        {
            d.ingredients.Add(p.source.itemId);
            food += p.source.food * p.count;
            value += p.source.value * p.count;
            if (p.source.lifeMinutes > 0) { life = Math.Min(life, p.source.lifeMinutes); anyLife = true; }
            parasites |= p.source.carrier;
            if (p.part == CraftSausagePart.Lean && p.mass > most && p.source.meat.Length > 0) { most = p.mass; meat = p.source.meat; }
            for (int i = 0; i < p.count; i++)
            {
                int code = i < p.source.codes.Count ? p.source.codes[i] : 0;
                qualities.Add(HarvestItemCode.QualityOf(code));
                if (HarvestItemCode.TryDecode(code, out _, out HarvestMarks m))
                {
                    carried |= m & (HarvestMarks.Poisoned | HarvestMarks.Tainted);
                    soiled |= (m & (HarvestMarks.Contaminated | HarvestMarks.GutShot | HarvestMarks.Spoiled)) != 0;
                }
            }
        }
        if (casing != null && casing.itemId.Length > 0) d.ingredients.Add(casing.itemId);
        d.meat = blood ? "" : meat;
        double score = Score;
        string quality = smear > 0.35 ? "greasy " : bind < 0.3 && !blood ? "crumbly " : "";
        d.name = blood ? "Fresh " + quality + "blood sausage" : "Fresh " + quality + (meat.Length > 0 ? meat + " " : "") + "sausage";
        d.description = (blood ? "Blood, fat and grain in a casing" : $"{(ground == 2 ? "Finely" : "Coarsely")} ground {(meat.Length > 0 ? meat : "meat")} in a casing")
            + $", {linkKg * 1000:0} g a link. Raw: cook it through before eating.";
        int n = Math.Max(1, links);
        double used = stuffed / Math.Max(1e-6, Mass); // what of the batch went into casings
        d.food = (float)(food * used / n);
        d.weight = (float)linkKg;
        d.value = (float)Math.Max(0.01, value * used / n * (1.2 + 0.6 * Math.Round(score * 4) / 4));
        d.shelfMinutes = anyLife ? (float)(life * (salt >= 0.015 ? 1.5 : 1.0)) : 0;
        d.parasites = parasites;
        d.icon = parts.Count > 0 ? parts[0].source.Looks : "";
        d.Normalise();
        var s = new CraftDishServing { dish = d, score = score };
        double raw = qualities.Count > 0 ? Mean(qualities) : HarvestItemCode.UnknownQuality;
        HarvestMarks marks = carried | (soiled ? HarvestMarks.Contaminated : HarvestMarks.None);
        int each = HarvestItemCode.EncodeAged(raw * (0.4 + 0.6 * score), marks, HarvestItemCode.Steps);
        for (int i = 0; i < links; i++) s.codes.Add(each);
        s.said = $"{links} × {d.name}.";
        return s;
    }

    /// <summary>How cold the mix feels.</summary>
    public static string Feel(double celsius) =>
        celsius < 2 ? "near freezing" : celsius < 6 ? "ice cold" : celsius < 10 ? "cold" : celsius < 15 ? "cool" : celsius < 22 ? "at room warmth" : "warm";

    private static double Bump(double v, double a, double b, double c, double d) => CraftKitchenServe.Bump(v, a, b, c, d);

    private static double Mean(List<double> v)
    {
        double s = 0;
        foreach (double x in v) s += x;
        return v.Count > 0 ? s / v.Count : 0;
    }
}
