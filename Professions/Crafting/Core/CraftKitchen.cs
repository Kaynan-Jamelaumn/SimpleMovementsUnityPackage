using System;
using System.Collections.Generic;

/// <summary>
/// What a piece of food is, as far as the heat is concerned: lean flesh, an organ, fat, blood, bone (only for stock), a root or
/// tuber, leaves, a fruit or pod, dry grain - or what the kitchen made of them (sausage meat in its casing) - or an egg from the
/// farm. Serialized as numbers: add at the END.
/// </summary>
public enum CraftFoodKind : byte { Meat, Organ, Fat, Blood, Bone, Root, Leaf, Fruit, Grain, Sausage, Egg }

/// <summary>What a piece is cooked in or on at the hearth. Serialized as numbers: add at the END.</summary>
public enum CraftCookVessel : byte { Pan, Grill, Pot }

/// <summary>
/// How a piece is cut before it goes on: whole, thick, in slices, thin, or diced; a sausage as a link; an egg cracked out of its
/// shell (to fry or poach) or beaten (to scramble, or an omelette). Serialized as numbers: add at the END.
/// </summary>
public enum CraftCut : byte { Whole, Thick, Slices, Thin, Diced, Link, Cracked, Beaten }

/// <summary>
/// What a piece is made of, for the heat and for the cook: its conductivity, density and heat capacity, its water and fat, how
/// much connective tissue makes it tough, where germs can be in it and how many, and - produce and grain - how fast it softens.
/// <para>The thermal numbers are typical of their kind of food (the tables of the ASHRAE Handbook - Refrigeration, chapter
/// "Thermal Properties of Foods": lean beef about 0.45-0.5 W/m·K, 1050-1090 kg/m³, 3.5 kJ/kg·K and three quarters water; fat
/// tissue about 0.2 W/m·K; potatoes and carrots a little more conductive and wetter). The rest are tuning values, said so
/// where they are.</para>
/// </summary>
[Serializable]
public sealed class CraftFoodProfile
{
    public CraftFoodKind kind = CraftFoodKind.Meat;
    /// <summary>W/(m·K).</summary>
    public double conductivity = 0.48;
    /// <summary>kg/m³.</summary>
    public double density = 1070;
    /// <summary>J/(kg·K).</summary>
    public double heatCapacity = 3500;
    /// <summary>Mass share of water.</summary>
    public double water = 0.74;
    /// <summary>Mass share of fat.</summary>
    public double fat = 0.05;
    /// <summary>
    /// Connective tissue (collagen) that makes it tough until long, wet heat dissolves it: 0 none (liver) .. about 2.5 (tripe).
    /// A tuning scale: a tenderloin 0.15, a haunch 0.7, a shoulder 1.1, shanks and neck 1.6-1.8.
    /// </summary>
    public double collagen = 0.8;
    /// <summary>Germs can be anywhere in it, not only on its surface (minced meat, the organs of the gut, a piece pierced or soiled).</summary>
    public bool throughout;
    /// <summary>Germs at the start, log10 per gram (a clean, fresh cut about 2: on its surface only).</summary>
    public double germs = 2.0;
    /// <summary>A bird: its germs need longer at the same heat (see <see cref="CraftCooking.PoultryFactor"/>).</summary>
    public bool poultry;
    /// <summary>Its flesh may carry trichinae (bear, boar, pig, wolf...): only enough heat for long enough kills them.</summary>
    public bool parasites;
    /// <summary>Produce and grain: the half-life of its firmness at 100 °C, seconds (0: it does not soften that way).</summary>
    public double softenHalfLife;
    /// <summary>Dry grain: it cooks only in a pot of water, which it soaks up.</summary>
    public bool needsWater;
    /// <summary>Salt in it (cured meat, sausage), mass share.</summary>
    public double salt;

    public CraftFoodProfile Clone() => (CraftFoodProfile)MemberwiseClone();

    /// <summary>Thermal diffusivity, m²/s.</summary>
    public double Diffusivity => conductivity / Math.Max(1.0, density * heatCapacity);
}

/// <summary>
/// The rates of what heat does to food, and the words for it. Where a number comes from a measurement it says so; the others are
/// tuning values chosen to give the usual cooking times, and say that.
/// </summary>
public static class CraftCooking
{
    /// <summary>Latent heat of boiling water, J/kg.</summary>
    public const double LatentHeat = 2.257e6;
    /// <summary>Stefan-Boltzmann constant, W/(m²·K⁴).</summary>
    public const double Sigma = 5.670374e-8;
    /// <summary>Kelvin at 0 °C.</summary>
    public const double Kelvin = 273.15;

    // ------------------------------------------------------------------ germs and parasites
    /// <summary>
    /// Seconds at 60 °C for one tenfold kill of the germs of meat (Salmonella): the USDA FSIS "Appendix A" (1999) table for cooked
    /// beef gives a 7-log kill in 12 minutes at 60 °C, 4 minutes at 62.8 °C and 72 seconds at 65.6 °C - 12 min / 7 = 103 s.
    /// </summary>
    public const double GermD60 = 12.0 * 60.0 / 7.0;
    /// <summary>°C for a tenfold change in the kill rate: the times of the same table fall tenfold for every 10 °F (5.56 °C).</summary>
    public const double GermZ = 5.56;
    /// <summary>
    /// A bird's germs need this many times longer at the same heat. Rounded: the USDA asks 74 °C for poultry against 70 °C
    /// for beef held a moment, about two and a half times the time at a given heat on the same 5.56 °C slope (a tuning value).
    /// </summary>
    public const double PoultryFactor = 2.5;
    /// <summary>Below this nothing is killed (germs grow there instead), °C.</summary>
    public const double GermFloor = 50.0;
    /// <summary>
    /// °C for a tenfold change in the time that kills trichinae, fitted to the US rule for pork (9 CFR 318.10): 21 hours at
    /// 49 °C, 30 minutes at 54.4 °C, 2 minutes at 58.9 °C, 1 minute at 60 °C, at once at 62.2 °C.
    /// </summary>
    public const double TrichinaeZ = 3.7;
    /// <summary>Minutes at 60 °C that kill trichinae (the same rule).</summary>
    public const double TrichinaeMinutesAt60 = 1.0;

    /// <summary>Tenfold kills of germs per second at <paramref name="celsius"/> (a bird's slower by <see cref="PoultryFactor"/>).</summary>
    public static double GermKillRate(double celsius, bool poultry)
    {
        if (!(celsius >= GermFloor))
            return 0;
        return Math.Pow(10.0, (Math.Min(celsius, 100.0) - 60.0) / GermZ) / (GermD60 * (poultry ? PoultryFactor : 1.0));
    }

    /// <summary>The share of the trichinae-killing dose (1 = all dead) a second at <paramref name="celsius"/> gives.</summary>
    public static double TrichinaeKillRate(double celsius)
    {
        if (!(celsius >= 45.0))
            return 0;
        return Math.Pow(10.0, (Math.Min(celsius, 100.0) - 60.0) / TrichinaeZ) / (TrichinaeMinutesAt60 * 60.0);
    }

    // ------------------------------------------------------------------ flesh
    /// <summary>
    /// The share of a piece's mass the heat squeezes out as juice once its flesh has been at <paramref name="peak"/> °C. The shape
    /// follows the proteins as they set (Tornberg 2005, "Effects of heat on meat proteins", Meat Science 70: myosin from about
    /// 40-50 °C, the collagen of the connective tissue shrinking near 60-65 °C, actin near 70-80 °C): little below 50 °C, then
    /// steeply to about a third by 80 °C. The points are a rounded fit, a tuning table.
    /// </summary>
    public static double JuiceLoss(double peak) => Table(peak, JuiceT, JuiceL);
    private static readonly double[] JuiceT = { 40, 50, 55, 60, 65, 70, 75, 80, 90, 100 };
    private static readonly double[] JuiceL = { 0, 0.04, 0.07, 0.11, 0.16, 0.21, 0.26, 0.30, 0.34, 0.36 };

    /// <summary>
    /// How tough the fibres of flesh are once it has been at <paramref name="peak"/> °C against raw (1): firmer as myosin sets
    /// (40-50 °C), and again, more, as actin sets and the fibres shrink (65-80 °C) - the two steps of Tornberg 2005; their sizes are tuning values.
    /// </summary>
    public static double FibreToughness(double peak) => 1.0 + 0.25 * Smooth(40, 50, peak) + 0.45 * Smooth(65, 80, peak);

    /// <summary>
    /// The half-life of a piece's connective tissue at <paramref name="celsius"/>, seconds: none dissolves below 60 °C; at 90 °C half
    /// in an hour and a half, twice as long for every 8 °C cooler. Tuning values that give the usual braising times (shin and neck
    /// tender after two and a half to three hours at a simmer; about eight hours at 70 °C).
    /// </summary>
    public static double CollagenHalfLife(double celsius) =>
        celsius < 60.0 ? double.PositiveInfinity : 5400.0 * Math.Pow(2.0, (90.0 - Math.Min(celsius, 100.0)) / 8.0);

    // ------------------------------------------------------------------ produce and grain
    /// <summary>
    /// How fast produce softens at <paramref name="celsius"/> with a half-life of <paramref name="halfLifeAt100"/> s at 100 °C: none
    /// below 60 °C, ten times slower for every 20 °C cooler (a tuning slope, about the activation energies reported for the
    /// softening of potatoes and carrots near the boil). Per second.
    /// </summary>
    public static double SoftenRate(double celsius, double halfLifeAt100)
    {
        if (halfLifeAt100 <= 0 || !(celsius >= 60.0))
            return 0;
        return Math.Log(2.0) / (halfLifeAt100 * Math.Pow(10.0, (100.0 - Math.Min(celsius, 120.0)) / 20.0));
    }

    // ------------------------------------------------------------------ the surface
    private const double GasConstant = 8.314;
    /// <summary>
    /// Browning (the Maillard reaction) per second at a surface at <paramref name="celsius"/>: 1 = well browned. An Arrhenius
    /// rate with 100 kJ/mol (within the range reported for Maillard browning) set to brown a dry surface well in two minutes at
    /// 150 °C; a wet surface held at 100 °C hardly browns at all. The 150 °C / two minutes are tuning values.
    /// </summary>
    public static double BrownRate(double celsius)
    {
        if (!(celsius > 80.0))
            return 0;
        double k = celsius + Kelvin;
        return Math.Exp(-100000.0 / GasConstant * (1.0 / k - 1.0 / (150.0 + Kelvin))) / 120.0;
    }

    /// <summary>
    /// Charring per second at a surface at <paramref name="celsius"/>: 1 = burnt black. An Arrhenius rate with 150 kJ/mol set to
    /// burn a surface black in a minute at 230 °C - nothing to speak of below 170 °C, seconds above 260 °C (tuning values).
    /// </summary>
    public static double CharRate(double celsius)
    {
        if (!(celsius > 150.0))
            return 0;
        double k = celsius + Kelvin;
        return Math.Exp(-150000.0 / GasConstant * (1.0 / k - 1.0 / (230.0 + Kelvin))) / 60.0;
    }

    // ------------------------------------------------------------------ fat
    /// <summary>Lard begins to smoke near this heat, °C (a commonly cited figure: animal fats about 190-205 °C).</summary>
    public const double SmokePoint = 190.0;
    /// <summary>
    /// The share of the fat still in a piece that runs out per second at <paramref name="celsius"/>, for a piece
    /// <paramref name="thickness"/> m thick: none until the fat melts (about 45 °C), the most once the cells burst at the boil
    /// (105 °C): half of it in 40 minutes for 2 cm dice, faster for smaller pieces. Tuning values that give the hour or two a pot of
    /// diced fat takes to render.
    /// </summary>
    public static double RenderRate(double celsius, double thickness)
    {
        double size = Clamp(0.02 / Math.Max(0.002, thickness), 0.2, 3.0);
        return Math.Log(2.0) / 2400.0 * Smooth(45, 105, celsius) * size;
    }

    // ------------------------------------------------------------------ bones
    /// <summary>
    /// The share of a bone's collagen still in it that goes into the water per second at <paramref name="celsius"/>: none below
    /// 70 °C; at 95 °C half of it in three hours, twice as long for every 8 °C cooler. Tuning values that give the usual times of a
    /// stock (three to four hours for a light one, six to eight for a rich one).
    /// </summary>
    public static double GelatinRate(double celsius) =>
        celsius < 70.0 ? 0 : Math.Log(2.0) / (10800.0 * Math.Pow(2.0, (95.0 - Math.Min(celsius, 100.0)) / 8.0));

    /// <summary>Mass share of a bone that is collagen a stock can draw out (a rounded figure: fresh bone is about a fifth collagen).</summary>
    public const double BoneCollagen = 0.18;

    // ------------------------------------------------------------------ grain
    /// <summary>
    /// The share of the water it still lacks that grain soaks up per second in water at <paramref name="celsius"/>: slow in the
    /// cold, half of it in a quarter of an hour near the boil (whole wheat simmered for about an hour). Tuning values.
    /// </summary>
    public static double SoakRate(double celsius) => Math.Log(2.0) / 900.0 * (0.08 + 0.92 * Smooth(30, 95, celsius));

    /// <summary>Water whole grain takes up when cooked, kg per kg of grain (about two and a quarter: a cup of wheat to three of water).</summary>
    public const double GrainWater = 2.2;

    // ------------------------------------------------------------------ what a cook calls it
    /// <summary>How done flesh is, from the least heat its middle has reached (common culinary doneness temperatures).</summary>
    public static CraftDoneness DonenessOf(double corePeak)
    {
        if (corePeak < 40) return CraftDoneness.Raw;
        if (corePeak < 49) return CraftDoneness.Blue;
        if (corePeak < 54) return CraftDoneness.Rare;
        if (corePeak < 58) return CraftDoneness.MediumRare;
        if (corePeak < 63) return CraftDoneness.Medium;
        if (corePeak < 68) return CraftDoneness.MediumWell;
        return CraftDoneness.WellDone;
    }

    public static string DonenessWord(CraftDoneness d)
    {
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

    /// <summary>The colour of a surface from its browning and char.</summary>
    public static CraftBrowning BrowningOf(double brown, double charred)
    {
        if (charred >= 1.0) return CraftBrowning.Charred;
        if (charred >= 0.35 || brown >= 3.0) return CraftBrowning.Dark;
        if (brown >= 0.55) return CraftBrowning.Browned;
        if (brown >= 0.15) return CraftBrowning.Golden;
        return CraftBrowning.Pale;
    }

    /// <summary>The texture of flesh from its toughness (<see cref="CraftCookPiece.Toughness"/>) and the connective tissue left.</summary>
    public static CraftTexture FleshTexture(double toughness, double collagen, double collagenLeft)
    {
        if (collagen >= 0.9 && collagenLeft < 0.15) return CraftTexture.FallingApart;
        if (toughness < 1.55) return CraftTexture.Tender;
        if (toughness < 2.3) return CraftTexture.Firm;
        if (toughness < 3.2) return CraftTexture.Tough;
        return CraftTexture.VeryTough;
    }

    /// <summary>The texture of produce or grain from the firmness left in its middle (1 raw).</summary>
    public static CraftTexture ProduceTexture(double firmCentre, double firmMean)
    {
        if (firmMean < 0.03) return CraftTexture.Mushy;
        if (firmCentre < 0.1) return CraftTexture.Soft;
        if (firmCentre < 0.3) return CraftTexture.Tender;
        if (firmCentre < 0.5) return CraftTexture.TenderCrisp;
        if (firmCentre < 0.78) return CraftTexture.Firm;
        return CraftTexture.Crunchy;
    }

    public static string TextureWord(CraftTexture t)
    {
        switch (t)
        {
            case CraftTexture.FallingApart: return "falling apart";
            case CraftTexture.Tender: return "tender";
            case CraftTexture.Firm: return "firm";
            case CraftTexture.Tough: return "tough";
            case CraftTexture.VeryTough: return "very tough";
            case CraftTexture.Mushy: return "mushy";
            case CraftTexture.Soft: return "soft";
            case CraftTexture.TenderCrisp: return "tender-crisp";
            case CraftTexture.Crunchy: return "hard";
            default: return "firm";
        }
    }

    public static string BrowningWord(CraftBrowning b)
    {
        switch (b)
        {
            case CraftBrowning.Golden: return "golden";
            case CraftBrowning.Browned: return "browned";
            case CraftBrowning.Dark: return "dark";
            case CraftBrowning.Charred: return "charred";
            default: return "pale";
        }
    }

    // ------------------------------------------------------------------ small maths
    public static double Clamp(double v, double a, double b) => v < a ? a : v > b ? b : v;
    public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    /// <summary>0 at or below <paramref name="a"/>, 1 at or above <paramref name="b"/>, smoothly in between.</summary>
    public static double Smooth(double a, double b, double v)
    {
        if (b <= a) return v >= b ? 1 : 0;
        double t = Clamp01((v - a) / (b - a));
        return t * t * (3 - 2 * t);
    }

    /// <summary>Linear interpolation in a table (flat beyond its ends).</summary>
    public static double Table(double x, double[] xs, double[] ys)
    {
        if (double.IsNaN(x)) return ys[0];
        if (x <= xs[0]) return ys[0];
        for (int i = 1; i < xs.Length; i++)
            if (x <= xs[i])
                return ys[i - 1] + (ys[i] - ys[i - 1]) * (x - xs[i - 1]) / (xs[i] - xs[i - 1]);
        return ys[ys.Length - 1];
    }

    /// <summary>A 1-0 bump: 1 between <paramref name="b"/> and <paramref name="c"/>, falling to 0 at <paramref name="a"/> and <paramref name="d"/>.</summary>
    public static double Bump(double v, double a, double b, double c, double d)
    {
        if (v <= a || v >= d) return 0;
        if (v < b) return (v - a) / Math.Max(1e-9, b - a);
        if (v <= c) return 1;
        return (d - v) / Math.Max(1e-9, d - c);
    }
}

/// <summary>How done flesh is (by the least heat its middle reached). Serialized as numbers: add at the END.</summary>
public enum CraftDoneness : byte { Raw, Blue, Rare, MediumRare, Medium, MediumWell, WellDone }

/// <summary>The colour of a cooked surface. Serialized as numbers: add at the END.</summary>
public enum CraftBrowning : byte { Pale, Golden, Browned, Dark, Charred }

/// <summary>How cooked food feels in the mouth. Serialized as numbers: add at the END.</summary>
public enum CraftTexture : byte { Tender, Firm, Tough, VeryTough, FallingApart, Crunchy, TenderCrisp, Soft, Mushy }

/// <summary>
/// The default make-up of food by its kind and, for flesh and organs, by the cut or organ it is (by words in its id or name).
/// </summary>
public static class CraftFoodProfiles
{
    /// <summary>
    /// The profile of a harvested piece: <paramref name="kind"/> its kind of food, <paramref name="cutWords"/> its material's id and
    /// name ("haunch", "Bear tongue"), <paramref name="fatShare"/> its fat (0: the kind's own).
    /// </summary>
    public static CraftFoodProfile ForFlesh(CraftFoodKind kind, string cutWords, double fatShare = 0)
    {
        string w = (cutWords ?? "").ToLowerInvariant();
        var p = new CraftFoodProfile { kind = kind };
        switch (kind)
        {
            case CraftFoodKind.Organ:
                p.conductivity = 0.47; p.density = 1060; p.heatCapacity = 3600; p.water = 0.75; p.fat = 0.04;
                p.collagen = Pick(w, 0.5, ("liver", 0.05), ("brain", 0.0), ("sweetbread", 0.1), ("kidney", 0.35), ("heart", 0.6), ("spleen", 0.5),
                    ("lung", 0.9), ("tongue", 1.5), ("gizzard", 2.0), ("stomach", 2.2), ("tripe", 2.2), ("intestine", 2.2), ("gut", 2.2), ("bladder", 2.0),
                    ("eye", 1.0), ("egg", 0.0));
                // the guts carry what they held: their germs are in every fold, not only on the outside
                p.throughout = Has(w, "intestine", "stomach", "gut", "bladder", "tripe", "lung");
                p.germs = p.throughout ? 4.0 : 2.0;
                if (Has(w, "egg")) { p.water = 0.76; p.fat = 0.10; p.throughout = true; p.germs = 1.5; }
                break;
            case CraftFoodKind.Fat:
                // fat tissue: four fifths fat, a little water; marrow is softer still
                p.conductivity = 0.21; p.density = 920; p.heatCapacity = 2600; p.water = 0.12; p.fat = 0.82; p.collagen = 0.3; p.germs = 2.0;
                if (Has(w, "marrow")) { p.water = 0.1; p.fat = 0.85; p.collagen = 0.0; }
                break;
            case CraftFoodKind.Blood:
                p.conductivity = 0.5; p.density = 1060; p.heatCapacity = 3600; p.water = 0.8; p.fat = 0.0; p.collagen = 0.0;
                p.throughout = true; p.germs = 3.0;
                break;
            case CraftFoodKind.Bone:
                p.conductivity = 0.6; p.density = 1500; p.heatCapacity = 1800; p.water = 0.2; p.fat = 0.1; p.collagen = 0.0; p.germs = 2.0;
                break;
            default:
                // lean flesh, by the cut: the muscles that work hardest have the most connective tissue
                p.kind = CraftFoodKind.Meat;
                p.conductivity = 0.48; p.density = 1070; p.heatCapacity = 3500; p.water = 0.74; p.fat = 0.05;
                p.collagen = Pick(w, 0.8, ("tenderloin", 0.15), ("backstrap", 0.3), ("loin", 0.35), ("saddle", 0.4), ("breast", 0.3), ("fillet", 0.25),
                    ("haunch", 0.7), ("rump", 0.6), ("thigh", 0.8), ("leg", 0.9), ("shoulder", 1.1), ("rib", 1.0), ("brisket", 1.5), ("trimming", 1.0),
                    ("neck", 1.6), ("shank", 1.8), ("cheek", 1.7), ("tail", 1.6), ("flank", 1.2), ("belly", 1.0));
                p.germs = 2.0;
                break;
        }
        if (fatShare > 0)
            p.fat = CraftCooking.Clamp(fatShare, 0, 0.95);
        return p;
    }

    /// <summary>
    /// The profile of produce by what part of the plant it is and its name. Half-lives of firmness at 100 °C are tuning values that
    /// give the usual boiling times (a 3 cm piece of potato soft through in about twenty minutes, carrot in fifteen, cabbage leaves in
    /// eight, a tomato falling apart in a few); whole grain soaks up water first and simmers for about an hour.
    /// </summary>
    public static CraftFoodProfile ForProduce(CraftFoodKind kind, string words)
    {
        string w = (words ?? "").ToLowerInvariant();
        var p = new CraftFoodProfile { kind = kind, collagen = 0, fat = 0.002, germs = 1.0 };
        switch (kind)
        {
            case CraftFoodKind.Root:
                p.conductivity = 0.55; p.density = 1080; p.heatCapacity = 3600; p.water = 0.79; p.softenHalfLife = 120;
                if (Has(w, "carrot", "parsnip", "beet", "turnip")) { p.conductivity = 0.6; p.density = 1040; p.heatCapacity = 3800; p.water = 0.88; p.softenHalfLife = 160; }
                if (Has(w, "mandrake", "emberroot")) { p.softenHalfLife = 200; }
                break;
            case CraftFoodKind.Leaf:
                p.conductivity = 0.5; p.density = 900; p.heatCapacity = 3900; p.water = 0.92; p.softenHalfLife = 150;
                break;
            case CraftFoodKind.Grain:
                p.conductivity = 0.15; p.density = 780; p.heatCapacity = 1600; p.water = 0.12; p.fat = 0.02; p.softenHalfLife = 900; p.needsWater = true;
                break;
            default:
                p.kind = CraftFoodKind.Fruit;
                p.conductivity = 0.5; p.density = 1000; p.heatCapacity = 3800; p.water = 0.88; p.softenHalfLife = 120;
                if (Has(w, "tomato")) { p.water = 0.94; p.density = 980; p.softenHalfLife = 40; }
                if (Has(w, "grape", "berry", "strawberr")) { p.water = 0.85; p.softenHalfLife = 35; }
                if (Has(w, "apple", "pear")) { p.water = 0.84; p.density = 850; p.softenHalfLife = 120; }
                if (Has(w, "bean", "pod", "pea")) { p.water = 0.9; p.density = 950; p.softenHalfLife = 150; }
                break;
        }
        return p;
    }

    /// <summary>
    /// A sausage: minced meat and fat (or blood, fat and grain) in a casing - germs anywhere in it, not only on its faces, and more of
    /// them than in a whole cut (mincing spreads what was on the surface through it). <paramref name="parasites"/>: a carrier's
    /// flesh is in it.
    /// </summary>
    public static CraftFoodProfile ForSausage(bool blood, double fatShare, bool parasites)
    {
        var p = new CraftFoodProfile
        {
            kind = CraftFoodKind.Sausage, conductivity = 0.45, density = 1050, heatCapacity = 3300, throughout = true, germs = 3.0,
            parasites = parasites, collagen = 0.2,
        };
        p.fat = CraftCooking.Clamp(fatShare, 0.05, 0.45);
        p.water = blood ? 0.7 : CraftCooking.Clamp(0.72 - 0.8 * p.fat, 0.35, 0.7);
        if (blood) p.collagen = 0; // still a sausage to the heat: it sets as its blood cooks
        return p;
    }

    /// <summary>
    /// An egg from the farm (<paramref name="words"/>: its item's name and product id - a hen's, a duck's, a goose's). Whole egg without
    /// its shell, from the USDA's FoodData Central: a hen's about 76 % water and 10 % fat, a duck's or a goose's 70-71 % water and
    /// about 13-14 % fat. The heat numbers are typical of egg (the white conducts about 0.55 W/m·K, the yolk about 0.4; some
    /// 1035 kg/m³ and 3.3 kJ/kg·K for the two together). Germs are on the shell and in the white, and the white keeps them from
    /// the yolk (a simplification: an egg is rarely infected inside), so a whole or cracked egg is safe once its white has set; beaten,
    /// they are anywhere (<see cref="CraftCookPiece.Raw"/>). The count of germs is a tuning value.
    /// </summary>
    public static CraftFoodProfile ForEgg(string words)
    {
        string w = (words ?? "").ToLowerInvariant();
        var p = new CraftFoodProfile
        {
            kind = CraftFoodKind.Egg, conductivity = 0.5, density = 1035, heatCapacity = 3300, water = 0.76, fat = 0.10, collagen = 0,
            germs = 1.0, throughout = false,
        };
        if (Has(w, "duck", "goose")) { p.water = 0.71; p.fat = 0.135; }
        return p;
    }

    /// <summary>
    /// What a harvested part is to the kitchen: <paramref name="m"/> its material in the Harvest Database, of the creature
    /// <paramref name="anatomyId"/> called <paramref name="creatureName"/>, as the item <paramref name="itemName"/> (<paramref name="kept"/>:
    /// salted, smoked or dried). Meat, fat, organs and blood that the database calls food (edible, or used as food: blood) go on the
    /// fire; bones go into broth; with <paramref name="casing"/>, cleaned intestines (<see cref="IsCasing"/>) are casings for the
    /// butcher's bench, food or not. Fills <paramref name="ing"/>'s words (the meat, the part), whether it is a carrier's flesh and,
    /// when the item stills no hunger of its own, the hunger the database gives a piece; gives its profile to the heat. False, with
    /// the reason, for everything else: a hide, a horn, a gland, a spleen nobody eats, a stomach, a tendon.
    /// </summary>
    public static bool ForHarvest(HarvestMaterial m, string anatomyId, string creatureName, string itemName, bool kept, bool casing,
        CraftKitchenIngredient ing, out CraftFoodProfile profile, out string why)
    {
        profile = null;
        why = "";
        string shown = string.IsNullOrWhiteSpace(itemName) ? m != null ? m.displayName : "It" : itemName;
        if (m == null || ing == null)
        {
            why = $"{shown} is not known to the Harvest Database.";
            return false;
        }
        CraftFoodKind kind;
        switch (m.kind)
        {
            case HarvestMaterialKind.Meat: case HarvestMaterialKind.Tendon: kind = CraftFoodKind.Meat; break;
            case HarvestMaterialKind.Fat: kind = CraftFoodKind.Fat; break;
            case HarvestMaterialKind.Organ: kind = CraftFoodKind.Organ; break;
            case HarvestMaterialKind.Blood: kind = CraftFoodKind.Blood; break;
            case HarvestMaterialKind.Bone: kind = CraftFoodKind.Bone; break;
            default:
                why = $"{shown} is not food.";
                return false;
        }
        // what the Harvest Database calls food (edible raw, or eaten cooked: blood); bones only go into broth
        bool food = m.edible || (m.Uses & HarvestUse.Food) != 0;
        bool isCasing = IsCasing(m) || (itemName ?? "").ToLowerInvariant().Contains("casing");
        if (!food && kind != CraftFoodKind.Bone && !(casing && isCasing))
        {
            why = isCasing ? $"{shown}: cleaned, they are casings - lay them out at the butcher's bench." : $"{shown} is not food.";
            return false;
        }
        if (food && ing.food <= 0)
            ing.food = Math.Max(0, m.foodValue); // a part kept as a material (blood in its vial): the hunger the database gives a piece
        string part = !string.IsNullOrWhiteSpace(m.displayName) ? m.displayName : m.id;
        profile = ForFlesh(kind, m.id + " " + part);
        ing.meat = CraftKitchenServe.MeatOf(anatomyId, creatureName);
        ing.part = (part ?? "").Trim().ToLowerInvariant();
        ing.carrier = CraftKitchenServe.CarriesTrichinae(anatomyId) && (kind == CraftFoodKind.Meat || kind == CraftFoodKind.Organ);
        profile.parasites = ing.carrier;
        profile.poultry = CraftKitchenServe.IsPoultry(anatomyId);
        ing.kept = kept;
        if (kept)
            profile.germs = Math.Max(0, profile.germs + CraftKitchenServe.KeptGerms); // salted, smoked, dried: few germs left on it
        return true;
    }

    /// <summary>Cleaned intestines: an organ of the gut (its id or name says intestines, gut or casing) - what sausages are stuffed into.</summary>
    public static bool IsCasing(HarvestMaterial m)
    {
        if (m == null || m.kind != HarvestMaterialKind.Organ)
            return false;
        string words = (m.id + " " + m.displayName).ToLowerInvariant();
        return words.Contains("intestine") || words.Contains("gut") || words.Contains("casing");
    }

    private static bool Has(string w, params string[] any)
    {
        foreach (string a in any)
            if (w.Contains(a)) return true;
        return false;
    }

    private static double Pick(string w, double fallback, params (string word, double value)[] table)
    {
        foreach ((string word, double value) in table)
            if (w.Contains(word)) return value;
        return fallback;
    }
}

/// <summary>
/// A piece of food over the heat, as a slab the heat crosses from both faces (face A starts down): its temperature through its
/// thickness in <see cref="Nodes"/> layers, solved implicitly each step (a finite-volume backward-Euler scheme, stable at any step),
/// the wet film on each face that holds it at the boil until it has dried (the reason a wet piece greys instead of browning), and
/// what the heat did, layer by layer - the most heat each layer reached, the germs and trichinae it killed, the connective tissue
/// it dissolved, the firmness it took from produce - and on each face the browning and the char.
/// <para>A whole piece is taken as a cube of its mass and density; a cube heats about like a slab of its side over √3 (three
/// directions at once: the first terms of the series for a cube and a slab), and so do dice. Slices are slabs of their thickness.</para>
/// </summary>
public sealed class CraftCookPiece
{
    public const int Nodes = 11;
    /// <summary>
    /// The share of the thickness each layer takes, face to face: thin at the faces, where the heat bites and a crust forms, wider
    /// in the middle, with one layer at the very centre (where a thermometer reads).
    /// </summary>
    public static readonly double[] Share = { 0.035, 0.06, 0.085, 0.11, 0.13, 0.16, 0.13, 0.11, 0.085, 0.06, 0.035 };
    /// <summary>The most water a face's film holds, kg/m².</summary>
    public const double FilmMax = 0.03;
    /// <summary>
    /// Water the inside of wet flesh brings to a hot face, kg/(m²·s): a hot pan dries the face faster than this and it browns; a
    /// pan that is not hot enough cannot, and the piece greys in its own steam. A tuning value.
    /// </summary>
    public const double FilmSupply = 0.0015;
    /// <summary>
    /// A layer with no more than this share of its water left is crust: what water stays is bound in it and it heats past the boil
    /// (a tuning share).
    /// </summary>
    public const double CrustMoist = 0.35;

    public string itemId = "";
    public string name = "";
    public int count = 1;
    public CraftFoodProfile food = new CraftFoodProfile();
    public CraftCut cut;
    /// <summary>kg (all the copies it stands for).</summary>
    public double mass;
    /// <summary>m: the slab the heat crosses.</summary>
    public double thickness;
    /// <summary>m²: what it covers lying flat (a pan holds so much).</summary>
    public double footprint;
    /// <summary>Face B is down (flipped an odd number of times).</summary>
    public bool flipped;
    /// <summary>It was cut open to look inside.</summary>
    public bool cutOpen;
    /// <summary>On the board, off the heat (resting).</summary>
    public bool resting;
    /// <summary>How far the heat had got into the middle (<see cref="CorePeak"/>) when it was lifted off to rest, °C; NaN when it is not resting.</summary>
    public double restCore = double.NaN;
    /// <summary>The quality of the raw piece (its own, freshness counted), 0-1.</summary>
    public double rawQuality = 0.6;
    /// <summary>What it was in the bag: the item, what a copy is worth, the copies' values (for the dish it becomes).</summary>
    public CraftKitchenIngredient source;

    public readonly double[] t = new double[Nodes];
    public readonly double[] peak = new double[Nodes];
    public readonly double[] kill = new double[Nodes];
    public readonly double[] trich = new double[Nodes];
    public readonly double[] collagenLeft = new double[Nodes];
    public readonly double[] firm = new double[Nodes];
    public readonly double[] rendered = new double[Nodes];
    /// <summary>The share of each layer's water still in it (1 = all): a layer boiled dry is crust, and heats past the boil.</summary>
    public readonly double[] moist = new double[Nodes];
    public double filmA, filmB;
    public double brownA, brownB, charA, charB;
    /// <summary>Water lost from its faces (boiled away), kg.</summary>
    public double evaporated;
    /// <summary>Juice let out by cutting it open, kg.</summary>
    public double cutLoss;
    /// <summary>Grain: the share of the water it can take that it has soaked up.</summary>
    public double soaked;
    /// <summary>The share of its fat already run out and poured off into jars (<see cref="CraftKitchenServe.PourOff"/>): no pot gets it back.</summary>
    public double poured;
    /// <summary>Bone: the share of its collagen gone into the water.</summary>
    public double gelatin;
    /// <summary>Kitchen seconds it has spent in or on the vessel.</summary>
    public double seconds;
    /// <summary>Times the cook stirred it in the pan (a beaten egg stirred as it sets is scrambled; left alone, an omelette).</summary>
    public int stirred;
    /// <summary>Kitchen seconds it spent in water at a hard, rolling boil (it tears a poached egg's white into rags).</summary>
    public double tumbled;
    /// <summary>The face temperatures after the last step, °C (A, B).</summary>
    public double faceA, faceB;
    /// <summary>What is in it for the tongue and the nose (<see cref="CraftFlavour"/>): its own taste, and what it was seasoned with.</summary>
    public readonly CraftTaste taste = new CraftTaste();
    /// <summary>Sugar brushed or spooned onto its faces, g (honey): a glaze browns - and burns - faster.</summary>
    public double glaze;
    /// <summary>
    /// What the heat is doing to it, per second (for the cook's senses, <see cref="CraftSenses"/>): water boiled or steamed off its
    /// faces, kg (the steam); juice the heat squeezes out, kg (on a hot pan it boils off at once: most of the sizzle); fat run out,
    /// kg (dripping, spitting); browning and char added, both faces together. Steam and juice are evened over some seconds, as
    /// an ear hears them; the rest are the last step's.
    /// </summary>
    public double steaming, weeping, dripping, browning, charring;
    /// <summary>The seconds over which steam and juice are evened for the ear.</summary>
    public const double Ear = 8;

    private readonly double[] lower = new double[Nodes], diag = new double[Nodes], upper = new double[Nodes], rhs = new double[Nodes], old = new double[Nodes];
    private readonly double[] cap = new double[Nodes], link = new double[Nodes];

    /// <summary>
    /// The mass the slab stands for over the mass of the slab itself: 1 for slices; a cube heats at its centre like a slab a
    /// √3 part of its side (the three pairs of faces add their rates), so a slab that thin holds only part of the cube's mass and its
    /// heat and steam are scaled up by this for the vessel's balance.
    /// </summary>
    public double Bulk => mass / Math.Max(1e-9, food.density * thickness * footprint);

    /// <summary>The slab thickness of a piece of <paramref name="mass"/> kg cut so.</summary>
    public static double ThicknessOf(CraftCut cut, double mass, double density)
    {
        switch (cut)
        {
            case CraftCut.Thick: return 0.04;
            case CraftCut.Slices: return 0.025;
            case CraftCut.Thin: return 0.01;
            case CraftCut.Diced: return 0.02 / Math.Sqrt(3.0);
            case CraftCut.Link:
            {
                // a sausage: a cylinder five times as long as it is thick heats like a slab of its diameter over √2 (two directions)
                double v = Math.Max(1e-7, mass) / Math.Max(100.0, density);
                double d = Math.Pow(v / (Math.PI / 4 * 5), 1.0 / 3.0);
                return Math.Max(0.004, d / Math.Sqrt(2.0));
            }
            // an egg cracked into the pan stands about a centimetre and a half where the yolk is (the slow part); beaten, it lies in
            // soft curds about a centimetre deep (rounded kitchen sizes)
            case CraftCut.Cracked: return 0.015;
            case CraftCut.Beaten: return 0.01;
            default:
                double side = Math.Pow(Math.Max(1e-6, mass) / Math.Max(100.0, density), 1.0 / 3.0);
                return Math.Max(0.004, side / Math.Sqrt(3.0));
        }
    }

    /// <summary>A raw piece at <paramref name="startCelsius"/>: <paramref name="mass"/> kg of <paramref name="profile"/> cut so.</summary>
    public static CraftCookPiece Raw(string itemId, string name, int count, CraftFoodProfile profile, double mass, CraftCut cut, double startCelsius, double rawQuality)
    {
        var p = new CraftCookPiece
        {
            itemId = itemId ?? "", name = name ?? "", count = Math.Max(1, count), food = profile ?? new CraftFoodProfile(), cut = cut,
            mass = Math.Max(1e-4, mass), rawQuality = CraftCooking.Clamp01(rawQuality),
        };
        // copies cooked as one piece each keep their own size: three potatoes whole are three potatoes, not one the size of all three
        p.thickness = ThicknessOf(cut, p.mass / p.count, p.food.density);
        // lying flat: a whole piece shows the face of its cube, slices and dice their face, side by side
        // (a cracked egg's white spreads about half a centimetre thick round its yolk: it covers that much of the pan)
        double side = cut == CraftCut.Whole ? p.thickness * Math.Sqrt(3.0) : cut == CraftCut.Diced ? 0.02 : cut == CraftCut.Cracked ? 0.005 : p.thickness; // a link: its slab
        p.footprint = p.mass / (p.food.density * side);
        // beaten, an egg's yolk and white are one: whatever germs it had are all through it, not kept out of the yolk by the white
        if (p.food.kind == CraftFoodKind.Egg && cut == CraftCut.Beaten)
            p.food.throughout = true;
        for (int i = 0; i < Nodes; i++)
        {
            p.t[i] = p.peak[i] = startCelsius;
            p.collagenLeft[i] = 1.0;
            p.firm[i] = 1.0;
            p.moist[i] = 1.0;
        }
        p.faceA = p.faceB = startCelsius;
        double wet = p.food.water > 0.5 ? 0.01 : 0.002;
        p.filmA = p.filmB = wet;
        p.Flavour(p.name);
        return p;
    }

    /// <summary>
    /// Sets its taste to what its food brings before any seasoning (<see cref="CraftFlavour.Natural"/>): <paramref name="words"/> its
    /// name, meat and part; <paramref name="treatment"/> how it was kept; <paramref name="herb"/> the seasoning a herb laid on as a piece is.
    /// </summary>
    public void Flavour(string words, string treatment = "", CraftSeasoning herb = null)
    {
        CraftTaste t = CraftFlavour.Natural(food, words, mass, treatment, herb);
        taste.Scale(0);
        taste.aromas.Clear();
        taste.AddScaled(t, 1.0);
    }

    /// <summary>
    /// How much a glaze speeds browning and char: none without one; about double with a honey glaze as thick as a cook brushes on
    /// (some 0.04 g of sugar a square centimetre: a tuning value). Sugar browns at lower heat than meat's own browning, and burns soon after.
    /// </summary>
    public double GlazeFactor => glaze > 0 ? CraftCooking.Smooth(0, 400, glaze / Math.Max(1e-6, 2 * footprint * Bulk)) : 0;

    /// <summary>The heat a face sees: a convective coefficient to a medium, and radiation from a glowing source.</summary>
    public struct Face
    {
        /// <summary>W/(m²·K) to <see cref="medium"/>.</summary>
        public double h;
        public double medium;
        /// <summary>Emissivity times view factor toward <see cref="source"/> (0: none).</summary>
        public double radiate;
        public double source;
        /// <summary>The face is under water (or in fat below the boil): no film can boil off it.</summary>
        public bool submerged;
        /// <summary>The face is open to the air: a wet face steams off water below the boil too, and is cooled by it.</summary>
        public bool open;

        /// <summary>Still air at <paramref name="celsius"/>: convection, and radiation to the room (a moist face radiates about 0.9).</summary>
        public static Face Air(double celsius, double h = 10) => new Face { h = h, medium = celsius, open = true, radiate = 0.9, source = celsius };
    }

    /// <summary>
    /// One step of <paramref name="dt"/> kitchen seconds with face A and face B seeing <paramref name="a"/> and <paramref name="b"/>
    /// (whichever is down: the caller sorts that by <see cref="flipped"/>). Returns the heat that went into the piece, W (A + B).
    /// <paramref name="boil"/> is where water boils, °C.
    /// </summary>
    public double Step(double dt, Face a, Face b, double boil = 100.0) => Step(dt, a, b, out double qa, out double qb, boil);

    /// <summary>
    /// One step, with the heat that went in through each face, W (<paramref name="qA"/>, <paramref name="qB"/>), for the vessel's
    /// own balance: what the pan or the water gave, it no longer has.
    /// </summary>
    public double Step(double dt, Face a, Face b, out double qA, out double qB, double boil = 100.0)
    {
        qA = qB = 0;
        if (!(dt > 0))
            return 0;
        double wasEvaporated = evaporated, wasRendered = RenderedShare, wasBrown = brownA + brownB, wasChar = charA + charB, wasLoss = CookingLoss;
        int n = Nodes;
        for (int i = 0; i < n; i++)
        {
            double w = thickness * Share[i];
            cap[i] = food.density * food.heatCapacity * w / dt;
            // to the next layer: the two half layers in series (a dried crust conducts less than wet flesh)
            link[i] = i < n - 1 ? 1.0 / (0.5 * w / Conduct(i) + 0.5 * thickness * Share[i + 1] / Conduct(i + 1)) : 0;
        }
        double dx = thickness * Share[0]; // the face layers
        double half = 2.0 * Conduct(0) / dx;
        Array.Copy(t, old, n);

        Robin(a, faceA, out double hA, out double envA);
        Robin(b, faceB, out double hB, out double envB);
        double halfB = 2.0 * Conduct(n - 1) / dx;
        double uA = 1.0 / (1.0 / Math.Max(1e-6, hA) + 1.0 / half);
        double uB = 1.0 / (1.0 / Math.Max(1e-6, hB) + 1.0 / halfB);
        double wetness = CraftCooking.Clamp01((food.water - 0.1) / 0.65);
        // a crust slows the water coming to the face but does not stop it: the steam of the layers under it still finds its way out
        double supplyA = FilmSupply * wetness * (0.3 + 0.7 * CraftCooking.Smooth(CrustMoist, 1.0, moist[0])) * dt;
        double supplyB = FilmSupply * wetness * (0.3 + 0.7 * CraftCooking.Smooth(CrustMoist, 1.0, moist[n - 1])) * dt;
        // a wet face open to the air steams below the boil as well (from its last temperature): a sink on the face
        double steamA = Steaming(a, faceA, filmA + supplyA, dt), steamB = Steaming(b, faceB, filmB + supplyB, dt);
        double airA = envA - steamA * CraftCooking.LatentHeat / dt / Math.Max(1e-6, hA);
        double airB = envB - steamB * CraftCooking.LatentHeat / dt / Math.Max(1e-6, hB);
        Solve(uA, airA, uB, airB);

        // a wet face that would pass the boil is held there while its water lasts: what arrives beyond what the inside takes boils
        // the film off. Once the film cannot take it the face dries, rises past the boil and browns, still boiling off what water
        // the inside brings it (a sink on the face, not heat put into the flesh).
        FaceMode mA = Wants(a, filmA + supplyA, t[0] + uA * (airA - t[0]) / half, boil);
        FaceMode mB = Wants(b, filmB + supplyB, t[n - 1] + uB * (airB - t[n - 1]) / halfB, boil);
        double needA = 0, needB = 0;
        if (mA == FaceMode.Pinned || mB == FaceMode.Pinned)
        {
            Array.Copy(old, t, n);
            Solve(mA == FaceMode.Pinned ? half : uA, mA == FaceMode.Pinned ? boil : airA,
                mB == FaceMode.Pinned ? halfB : uB, mB == FaceMode.Pinned ? boil : airB);
            if (mA == FaceMode.Pinned)
            {
                needA = Math.Max(0, hA * (envA - boil) - half * (boil - t[0])) * dt / CraftCooking.LatentHeat;
                if (needA > filmA + supplyA) mA = FaceMode.Drying;
            }
            if (mB == FaceMode.Pinned)
            {
                needB = Math.Max(0, hB * (envB - boil) - halfB * (boil - t[n - 1])) * dt / CraftCooking.LatentHeat;
                if (needB > filmB + supplyB) mB = FaceMode.Drying;
            }
            if (mA == FaceMode.Drying || mB == FaceMode.Drying)
            {
                Array.Copy(old, t, n);
                double sinkA = mA == FaceMode.Drying ? (filmA + supplyA) * CraftCooking.LatentHeat / dt : 0;
                double sinkB = mB == FaceMode.Drying ? (filmB + supplyB) * CraftCooking.LatentHeat / dt : 0;
                double eA = mA == FaceMode.Drying ? envA - sinkA / Math.Max(1e-6, hA) : airA;
                double eB = mB == FaceMode.Drying ? envB - sinkB / Math.Max(1e-6, hB) : airB;
                Solve(mA == FaceMode.Pinned ? half : uA, mA == FaceMode.Pinned ? boil : eA,
                    mB == FaceMode.Pinned ? halfB : uB, mB == FaceMode.Pinned ? boil : eB);
            }
        }
        double fA = Settle(mA, dt, ref filmA, supplyA, needA, steamA, hA, envA, airA, uA, half, 0, dx, boil, out qA);
        double fB = Settle(mB, dt, ref filmB, supplyB, needB, steamB, hB, envB, airB, uB, halfB, n - 1, dx, boil, out qB);
        double bulk = Bulk;
        qA *= footprint * bulk;
        qB *= footprint * bulk;
        faceA = fA;
        faceB = fB;

        // a layer's water boils before the layer gets hotter than the boil: the heat beyond drives it off as steam, until the layer
        // is dry enough to be crust (some water stays bound in it) and heats on
        double perLayer = food.density * food.water * footprint * bulk;
        if (perLayer > 1e-12)
        {
            for (int i = 0; i < n; i++)
            {
                if (!(t[i] > boil) || moist[i] <= CrustMoist) continue;
                double w = thickness * Share[i];
                double holds = perLayer * w; // kg of water in the whole layer
                double layer = food.density * food.heatCapacity * w * footprint * bulk;
                double steam = Math.Min((moist[i] - CrustMoist) * holds, (t[i] - boil) * layer / CraftCooking.LatentHeat);
                t[i] -= steam * CraftCooking.LatentHeat / layer;
                moist[i] -= steam / holds;
                evaporated += steam;
            }
        }

        Cook(dt);
        double g = GlazeFactor;
        brownA += CraftCooking.BrownRate(fA) * Dryness(mA) * dt * (1 + g);
        brownB += CraftCooking.BrownRate(fB) * Dryness(mB) * dt * (1 + g);
        charA += CraftCooking.CharRate(fA) * dt * (1 + 1.5 * g);
        charB += CraftCooking.CharRate(fB) * dt * (1 + 1.5 * g);
        // a seasoning's scent on its faces fades in their heat (in a pot, the pot's liquid keeps the scents: it is faded there)
        if (!a.submerged && !b.submerged)
            taste.Fade(dt, 0.5 * (fA + fB));
        seconds += dt;
        double steamNow = Math.Max(0, evaporated - wasEvaporated) / dt;
        double juiceNow = Math.Max(0, (CookingLoss - wasLoss) * mass / dt - steamNow);
        double even = Math.Min(1.0, dt / Ear);
        steaming += (steamNow - steaming) * even;
        weeping += (juiceNow - weeping) * even;
        dripping = Math.Max(0, RenderedShare - wasRendered) * mass * food.fat / dt;
        browning = Math.Max(0, brownA + brownB - wasBrown) / dt;
        charring = Math.Max(0, charA + charB - wasChar) / dt;
        return qA + qB;
    }

    private enum FaceMode { Free, Pinned, Drying, Under }

    /// <summary>
    /// A layer's conductivity, W/(m·K): wet flesh conducts as its profile says, a layer dried to crust a little under half as well
    /// (dried meat is reported near 0.2-0.3 W/(m·K) against about 0.45-0.5 fresh).
    /// </summary>
    private double Conduct(int i) => food.conductivity * (0.45 + 0.55 * Math.Min(1.0, moist[i] / 0.7));

    /// <summary>
    /// Water a wet face open to the air steams off in <paramref name="dt"/> s below the boil, kg/m²: the mass transfer that goes
    /// with the face's convection (the Lewis analogy: about h over the heat capacity of air, times the humidity the air could take
    /// at the face's heat - saturation by the Magnus formula - over the room's), no more than the water it has.
    /// </summary>
    private static double Steaming(Face f, double faceCelsius, double water, double dt)
    {
        if (!f.open || f.submerged || !(water > 0) || !(faceCelsius > 25.0) || !(f.h > 0))
            return 0;
        double tc = Math.Min(faceCelsius, 99.0);
        double pv = 610.94 * Math.Exp(17.625 * tc / (tc + 243.04));
        double humid = 0.622 * pv / Math.Max(1000.0, 101325.0 - pv);
        double rate = f.h / 1006.0 * Math.Max(0, humid - 0.008);
        return Math.Min(water, rate * dt);
    }

    /// <summary>
    /// Boils <paramref name="kgPerSquareMetre"/> off a face: the water came from the layer under it, or once that is crust from the
    /// first layer inward that still has water to give.
    /// </summary>
    private void Dry(int index, double kgPerSquareMetre, double dx)
    {
        evaporated += kgPerSquareMetre * footprint * Bulk;
        int step = index == 0 ? 1 : -1;
        double left = kgPerSquareMetre;
        for (int i = index; i >= 0 && i < Nodes && left > 1e-15; i += step)
        {
            double holds = food.density * thickness * Share[i] * food.water;
            if (holds <= 1e-12) break;
            double floor = i == index ? 0 : CrustMoist;
            double give = Math.Min(left, Math.Max(0, moist[i] - floor) * holds);
            moist[i] -= give / holds;
            left -= give;
            if (i - index == 5 * step) break; // no deeper than the middle
        }
    }

    /// <summary>What a face does this step: under water, held at the boil by its film, drying past it, or simply warming.</summary>
    private static FaceMode Wants(Face f, double water, double free, double boil)
    {
        if (f.submerged) return FaceMode.Under;
        return free > boil && water > 1e-9 ? FaceMode.Pinned : FaceMode.Free;
    }

    /// <summary>
    /// Browning goes on where the face is dry: a face wet at the boil or under water browns some twenty times slower (the Maillard
    /// reaction is slow where water is plentiful - a tuning share that keeps a braise or a boiled joint grey).
    /// </summary>
    private static double Dryness(FaceMode m) => m == FaceMode.Free || m == FaceMode.Drying ? 1.0 : 0.05;

    /// <summary>The face's temperature, its film and the heat in through it (W/m²) once the step is solved.</summary>
    private double Settle(FaceMode m, double dt, ref double film, double supply, double need, double steam, double h, double env,
        double air, double u, double half, int index, double dx, double boil, out double q)
    {
        double node = t[index];
        switch (m)
        {
            case FaceMode.Pinned:
                film = Math.Min(FilmMax, film + supply - need);
                Dry(index, need, dx);
                q = h * (env - boil);
                return boil;
            case FaceMode.Drying:
            {
                double water = film + supply;
                Dry(index, water, dx);
                film = 0;
                double e = water * CraftCooking.LatentHeat / Math.Max(1e-9, dt);
                double env2 = env - e / Math.Max(1e-6, h);
                double face = node + u * (env2 - node) / half;
                q = h * (env - face);
                return face;
            }
            case FaceMode.Under:
                film = Math.Max(film, 0.01);
                q = u * (env - node);
                return node + u * (env - node) / half;
            default:
            {
                film = Math.Max(0, Math.Min(FilmMax, film + supply - steam));
                if (steam > 0) Dry(index, steam, dx);
                double face = node + u * (air - node) / half;
                q = h * (env - face);
                return face;
            }
        }
    }

    /// <summary>Radiation folded into the convective coefficient (linearised at the face's last temperature).</summary>
    private static void Robin(Face f, double lastFace, out double h, out double env)
    {
        double hr = 0;
        if (f.radiate > 0)
        {
            double ts = lastFace + CraftCooking.Kelvin, tr = f.source + CraftCooking.Kelvin;
            hr = f.radiate * CraftCooking.Sigma * (ts * ts + tr * tr) * (ts + tr);
        }
        h = Math.Max(0, f.h) + hr;
        env = h > 1e-9 ? (Math.Max(0, f.h) * f.medium + hr * f.source) / h : f.medium;
    }

    /// <summary>The tridiagonal system of one implicit step (the Thomas algorithm).</summary>
    private void Solve(double uA, double envA, double uB, double envB)
    {
        int n = Nodes;
        for (int i = 0; i < n; i++)
        {
            double left = i > 0 ? link[i - 1] : 0, right = i < n - 1 ? link[i] : 0;
            lower[i] = -left;
            upper[i] = -right;
            diag[i] = cap[i] + left + right;
            rhs[i] = cap[i] * t[i];
        }
        diag[0] += uA;
        rhs[0] += uA * envA;
        diag[n - 1] += uB;
        rhs[n - 1] += uB * envB;
        for (int i = 1; i < n; i++)
        {
            double m = lower[i] / diag[i - 1];
            diag[i] -= m * upper[i - 1];
            rhs[i] -= m * rhs[i - 1];
        }
        t[n - 1] = rhs[n - 1] / diag[n - 1];
        for (int i = n - 2; i >= 0; i--)
            t[i] = (rhs[i] - upper[i] * t[i + 1]) / diag[i];
    }

    /// <summary>What a step at the new temperatures did, layer by layer.</summary>
    private void Cook(double dt)
    {
        double collagenRate = Math.Log(2.0);
        for (int i = 0; i < Nodes; i++)
        {
            double ti = t[i];
            if (ti > peak[i]) peak[i] = ti;
            kill[i] = Math.Min(12, kill[i] + CraftCooking.GermKillRate(ti, food.poultry) * dt);
            if (food.parasites)
                trich[i] = Math.Min(12, trich[i] + CraftCooking.TrichinaeKillRate(ti) * dt);
            double hl = CraftCooking.CollagenHalfLife(ti);
            if (!double.IsInfinity(hl))
                collagenLeft[i] *= Math.Exp(-collagenRate * dt / hl);
            if (food.softenHalfLife > 0)
            {
                // grain softens only as far as it has soaked up its water
                double rate = CraftCooking.SoftenRate(ti, food.softenHalfLife) * (food.needsWater ? soaked : 1.0);
                firm[i] *= Math.Exp(-rate * dt);
            }
            if (food.kind == CraftFoodKind.Fat || food.fat > 0.3)
                rendered[i] += (1 - rendered[i]) * (1 - Math.Exp(-CraftCooking.RenderRate(ti, thickness) * dt));
        }
    }

    // ------------------------------------------------------------------ what it is like now
    /// <summary>The least heat any layer has reached, °C: the middle of a piece heated from both faces.</summary>
    public double CorePeak
    {
        get
        {
            double m = double.MaxValue;
            for (int i = 0; i < Nodes; i++) m = Math.Min(m, peak[i]);
            return m;
        }
    }

    /// <summary>The middle layer now, °C (what a thermometer pushed into the middle shows).</summary>
    public double CoreNow => t[Nodes / 2];

    /// <summary>The mean temperature, °C.</summary>
    public double MeanNow
    {
        get
        {
            double s = 0;
            for (int i = 0; i < Nodes; i++) s += t[i] * Share[i];
            return s;
        }
    }

    /// <summary>The face that is down now: its browning, char and temperature.</summary>
    public double BrownDown => flipped ? brownB : brownA;
    public double BrownUp => flipped ? brownA : brownB;

    /// <summary>The tenfold kills of germs where they are: on the faces, or (minced, organs of the gut, pierced) anywhere at all.</summary>
    public double GermKills
    {
        get
        {
            if (food.throughout)
            {
                double m = double.MaxValue;
                for (int i = 0; i < Nodes; i++) m = Math.Min(m, kill[i]);
                return m;
            }
            return Math.Min(kill[0], kill[Nodes - 1]);
        }
    }

    /// <summary>Germs left, log10 per gram (below 0: fewer than one a gram).</summary>
    public double GermsLeft => food.germs - GermKills;

    /// <summary>Trichinae may still live in it (a carrier's flesh not held hot enough for long enough in every layer).</summary>
    public bool TrichinaeAlive
    {
        get
        {
            if (!food.parasites) return false;
            for (int i = 0; i < Nodes; i++)
                if (trich[i] < 1.0) return true;
            return false;
        }
    }

    /// <summary>The share of its mass it has lost: juice the heat squeezed out, water boiled off its faces, what a cut let out.</summary>
    public double CookingLoss
    {
        get
        {
            if (food.kind == CraftFoodKind.Fat || food.kind == CraftFoodKind.Bone || food.kind == CraftFoodKind.Grain)
                return CraftCooking.Clamp01((evaporated + cutLoss) / Math.Max(1e-6, mass));
            double squeeze = 0;
            if (food.kind == CraftFoodKind.Meat || food.kind == CraftFoodKind.Organ || food.kind == CraftFoodKind.Sausage)
            {
                for (int i = 0; i < Nodes; i++) squeeze += CraftCooking.JuiceLoss(peak[i]) * Share[i];
                if (food.kind == CraftFoodKind.Sausage)
                    squeeze *= 0.6; // bound by salt in its casing: it holds its juice better
            }
            return CraftCooking.Clamp(squeeze + (evaporated + cutLoss) / Math.Max(1e-6, mass), 0, 0.6);
        }
    }

    /// <summary>The connective tissue left, the mean of the layers (1 = all of it).</summary>
    public double CollagenLeft
    {
        get
        {
            double s = 0;
            for (int i = 0; i < Nodes; i++) s += collagenLeft[i] * Share[i];
            return s;
        }
    }

    /// <summary>How tough the flesh is: its fibres (by the heat they reached) times its connective tissue (what is left of it).</summary>
    public double Toughness
    {
        get
        {
            double fibre = 0;
            for (int i = 0; i < Nodes; i++) fibre += CraftCooking.FibreToughness(peak[i]) * Share[i];
            return fibre * (1 + food.collagen * CollagenLeft);
        }
    }

    /// <summary>Produce: the firmness left in its middle (the firmest layer) and on average.</summary>
    public double FirmCentre
    {
        get
        {
            double m = 0;
            for (int i = 0; i < Nodes; i++) m = Math.Max(m, firm[i]);
            return m;
        }
    }

    public double FirmMean
    {
        get
        {
            double s = 0;
            for (int i = 0; i < Nodes; i++) s += firm[i] * Share[i];
            return s;
        }
    }

    /// <summary>Fat: the share of its fat that has run out.</summary>
    public double RenderedShare
    {
        get
        {
            double s = 0;
            for (int i = 0; i < Nodes; i++) s += rendered[i] * Share[i];
            return s;
        }
    }

    /// <summary>The mean browning and char of its two faces.</summary>
    public double Brown => (brownA + brownB) * 0.5;
    public double Char => (charA + charB) * 0.5;

    /// <summary>Cuts it open to look inside: the juice that runs out is lost (a twentieth of what it still holds, once).</summary>
    public void CutOpen()
    {
        if (cutOpen)
            return;
        cutOpen = true;
        if (food.kind == CraftFoodKind.Meat || food.kind == CraftFoodKind.Organ || food.kind == CraftFoodKind.Sausage)
            cutLoss += mass * food.water * 0.05 * (1 - CookingLoss);
    }
}
