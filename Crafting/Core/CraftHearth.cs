using System;
using System.Collections.Generic;

/// <summary>
/// The hearth's fire: wood that burns down, a bed of embers that glows hotter the more it burns. Its numbers are tuning values
/// of a plausible size: glowing embers run some 600-1000 °C, and a wood fire that eats two kilograms an hour gives about ten
/// kilowatts, a quarter of it reaching a pan hung low over it.
/// </summary>
[Serializable]
public sealed class CraftKitchenFire
{
    /// <summary>The embers of a fire burning at its fullest, °C.</summary>
    public const double HottestEmbers = 850;
    /// <summary>Wood a fire burns at its fullest, kg per second (2.2 kg an hour).</summary>
    public const double BurnAtFull = 2.2 / 3600.0;
    /// <summary>Wood one armful adds, kg.</summary>
    public const double Armful = 1.5;
    /// <summary>The most wood the hearth holds, kg.</summary>
    public const double MostWood = 8;

    /// <summary>Wood left, kg.</summary>
    public double fuel;
    /// <summary>How hard it burns, 0 (out) - 1.</summary>
    public double level;

    /// <summary>The temperature of its embers, °C (the air's when it is out).</summary>
    public double Embers(double ambient) => ambient + (HottestEmbers - ambient) * Math.Pow(CraftCooking.Clamp01(level), 0.8);

    /// <summary>Burns for <paramref name="dt"/> s: it flares up within a minute or so of wood going on and dies down over a few.</summary>
    public void Step(double dt)
    {
        double target = fuel > 1e-6 ? CraftCooking.Clamp01(1.25 * fuel / (fuel + Armful)) : 0;
        double tau = target > level ? 40.0 : 150.0;
        level += (target - level) * (1 - Math.Exp(-dt / tau));
        if (level < 1e-4 && fuel <= 0) level = 0;
        fuel = Math.Max(0, fuel - BurnAtFull / 1.15 * (0.15 + level) * dt);
    }
}

/// <summary>
/// What filled the cook's box with a seasoning that is food in its own right (milk): the item it came from and what a kilogram of it
/// sates, fetches and keeps, and its copies' quality - carried into the dish it is poured into.
/// </summary>
[Serializable]
public sealed class CraftBoxSource
{
    public string itemId = "";
    /// <summary>The item's name, lowercase ("milk", "goat milk").</summary>
    public string name = "";
    /// <summary>Food and price a kilogram brings; real minutes it keeps at 20 °C (0: it does not spoil).</summary>
    public double foodPerKg, valuePerKg, lifeMinutes;
    /// <summary>The copies' quality, 0 - 1.</summary>
    public double quality = 0.6;
}

/// <summary>
/// One cook's place at a hearth (<see cref="CraftStation"/>'s kitchen): the fire, a vessel over it - a cast-iron pan, a grill
/// over the embers, or a pot of water or fat - the pieces in or on it, and a board to rest them on. Everything is physics:
/// <list type="bullet">
/// <item>The embers radiate to the vessel hung <see cref="height"/> above them (a disc's view factor R² / (R² + H²)); the pan and the
/// pot each keep their own heat and lose it to the air.</item>
/// <item>A piece in the pan touches it through one face and sees the air with the other; on the grill one face sees the embers;
/// in water both faces are held at the water's heat, which never passes the boil while there is water - fat in a dry pot does
/// (frying), and a pot boiled dry scorches what is in it.</item>
/// <item>Fat runs out of fatty pieces into the vessel; bones give their gelatine to the water; grain soaks the water up.</item>
/// </list>
/// Nothing is decided by a recipe: what the cook serves is named by what the heat did (<see cref="CraftDish"/>).
/// </summary>
public sealed class CraftHearthWork
{
    // the hearth's things: sizes of real kitchen ware, tuning values where said
    /// <summary>Radius of the bed of embers, m.</summary>
    public const double EmberRadius = 0.2;
    /// <summary>Emissivity of embers and sooty iron or food together (embers about 0.9, sooty iron or food about 0.8).</summary>
    public const double Emissivity = 0.7;
    public const double LowestHang = 0.05, HighestHang = 0.45;
    /// <summary>A cast-iron pan of 26 cm: its mass, kg, and the area of its bottom, m².</summary>
    public const double PanMass = 2.4, PanArea = 0.053;
    public const double IronHeat = 460;
    /// <summary>
    /// W/(m²·K) between a pan and a piece lying in it (dry), and greased with fat: a few hundred is what is reported for contact
    /// frying; these are tuning values in that range.
    /// </summary>
    public const double ContactDry = 350, ContactGreased = 500;
    /// <summary>The grill's bars, m².</summary>
    public const double GrillArea = 0.12;
    /// <summary>A pot: its iron, kg, its bottom and mouth, m², and what it holds, litres.</summary>
    public const double PotMass = 2.0, PotArea = 0.05, PotLitres = 6;
    /// <summary>
    /// W/(m²·K) from water to a piece in it: still, simmering, at a rolling boil; and from frying fat. Typical sizes for natural and
    /// boiling convection around food (tuning values).
    /// </summary>
    public const double WaterStill = 300, WaterSimmer = 500, WaterBoiling = 800, FryingFat = 450;
    /// <summary>W/(m²·K) of air on a piece's open face.</summary>
    public const double AirOnFood = 10;
    public const double WaterHeat = 4186, FatHeat = 2000;
    /// <summary>The most pieces the hearth works with at once.</summary>
    public const int MostPieces = 12;
    /// <summary>Seconds without stirring after which a thick pot starts to catch on the bottom.</summary>
    public const double StirEvery = 90;
    /// <summary>
    /// What the steam under a pan's lid gives the top of the food, W/m²K (a tuning value: steam condensing out of the air under the
    /// lid - far more than dry air's few watts, far less than pure steam's thousands).
    /// </summary>
    public const double LidSteam = 200;

    public CraftCookVessel vessel = CraftCookVessel.Pan;
    public readonly CraftKitchenFire fire = new CraftKitchenFire();
    public readonly List<CraftCookPiece> pieces = new List<CraftCookPiece>();
    /// <summary>How high the vessel hangs over the embers, m.</summary>
    public double height = 0.2;
    public double ambient = 20;
    /// <summary>Where water boils here, °C.</summary>
    public double boil = 100;
    /// <summary>The pan's temperature, °C.</summary>
    public double panT = 20;
    /// <summary>Fat that has run into the pan, kg.</summary>
    public double panFat;
    /// <summary>The pot's contents: temperature, water and fat (kg), gelatine drawn from bones (kg), flavour drawn from the pieces.</summary>
    public double potT = 20, water, fatPool, gelatin, flavour;
    public bool lid;
    /// <summary>Burnt on the bottom: 0 - 1 and more.</summary>
    public double scorch;
    /// <summary>The fat in the pan or the pot has smoked: 0 - 1 and more (it turns acrid).</summary>
    public double fatSmoked;
    /// <summary>Seconds since the pot was last stirred.</summary>
    public double sinceStirred;
    /// <summary>Seconds at a hard, rolling boil (it clouds a stock).</summary>
    public double hardBoil;
    /// <summary>Kitchen seconds since the work began.</summary>
    public double clock;
    /// <summary>What happened in the last steps a cook would notice (the water boiling, the fat smoking, the fire dying).</summary>
    public readonly List<string> events = new List<string>();
    /// <summary>What the pot's liquid holds for the tongue and the nose: salt, sugar, acid, savour, scents (<see cref="CraftFlavour"/>).</summary>
    public readonly CraftTaste liquor = new CraftTaste();
    /// <summary>The cook's seasonings at hand, grams by seasoning id: a copy taken from the bag goes in whole, measures come out of it.</summary>
    public readonly Dictionary<string, double> box = new Dictionary<string, double>(StringComparer.Ordinal);
    /// <summary>Times the cook has tasted; whether a tasting found it too salty.</summary>
    public int tastings;
    public bool tastedTooSalty;
    /// <summary>A drop of water skittered across the iron: the cook made sure the pan was hot.</summary>
    public bool sawSkitter;
    /// <summary>
    /// Grey scum the proteins of meat and bones throw up as their water heats (0 - 1): skimmed off, the broth stays clear; left, a
    /// hard boil churns it in and clouds it.
    /// </summary>
    public double scum;
    /// <summary>The cook skimmed the pot.</summary>
    public bool skimmed;
    /// <summary>The pot boils hard: more than a third of a gram of steam a second (a rolling boil; under a lid, it rattles).</summary>
    public bool rolling;
    /// <summary>A small random source for how truly a cook's hand measures (seeded: the same steps give the same pinch).</summary>
    public uint seed = 0x9E3779B9u;
    /// <summary>What filled the box with each seasoning that is food in its own right (milk), by seasoning id.</summary>
    public readonly Dictionary<string, CraftBoxSource> boxFrom = new Dictionary<string, CraftBoxSource>(StringComparer.Ordinal);
    /// <summary>
    /// Milk in the pot, kg as poured (<see cref="CraftMilk"/>): its water is in <see cref="water"/>, so boiling it down leaves it
    /// richer; what it sates and fetches, the real minutes it keeps (0: it does not spoil), its quality, the items it came from and
    /// the name of the last one ("goat milk").
    /// </summary>
    public double milk, milkFood, milkValue, milkLife, milkQuality;
    public readonly List<string> milkFrom = new List<string>();
    public string milkWord = "";
    /// <summary>The skin on the milk (0 - 1); the froth rising up the pot (it boils over at 1).</summary>
    public double skin, froth;
    /// <summary>The share of the milk acid and heat have curdled (0 - 1).</summary>
    public double curdled;
    /// <summary>The milk boiled over.</summary>
    public bool boiledOver;

    private bool wasBoiling, wasSmoking, wasLit, wasDry, hadWater, wasBurning, wasCatching, wasScummy, wasFrothing, wasCurdled;
    // the scum the pot has thrown up so far (once the proteins near the surface are out, little more comes)
    private double scumMade;

    public CraftHearthWork(CraftCookVessel vessel, double ambient, double boil = 100)
    {
        this.vessel = vessel;
        this.ambient = ambient;
        this.boil = boil;
        panT = potT = ambient;
    }

    /// <summary>The disc of embers seen from the vessel: R² / (R² + H²).</summary>
    public double ViewFactor => EmberRadius * EmberRadius / (EmberRadius * EmberRadius + height * height);

    /// <summary>The pot holds liquid (water, or fat to fry in).</summary>
    public bool HasLiquid => water > 0.05 || fatPool > 0.05;

    /// <summary>The pot is at the boil (water in it, held at the boil).</summary>
    public bool Boiling => vessel == CraftCookVessel.Pot && water > 0.05 && potT >= boil - 0.25;

    /// <summary>The vessel's own temperature: the pan's, the pot's contents', or the embers' for a grill.</summary>
    public double VesselT => vessel == CraftCookVessel.Pan ? panT : vessel == CraftCookVessel.Pot ? potT : fire.Embers(ambient);

    /// <summary>What lies flat on the pan or the grill covers so much of it, m².</summary>
    public double Covered
    {
        get
        {
            double s = 0;
            foreach (CraftCookPiece p in pieces)
                if (!p.resting) s += p.footprint;
            return s;
        }
    }

    /// <summary>What is in the pot takes so much room, litres.</summary>
    public double Filled
    {
        get
        {
            double s = water + fatPool / 0.9;
            foreach (CraftCookPiece p in pieces)
                if (!p.resting) s += p.mass / Math.Max(100, p.food.density) * 1000.0;
            return s;
        }
    }

    // ------------------------------------------------------------------ what the cook does
    /// <summary>Can <paramref name="p"/> go in or on the vessel? False with the reason.</summary>
    public bool CanPlace(CraftCookPiece p, out string why) => CanPlace(p, false, out why);

    /// <summary>As <see cref="CanPlace(CraftCookPiece, out string)"/>; <paramref name="already"/>: it is one of the pieces here (off the heat), going back on.</summary>
    private bool CanPlace(CraftCookPiece p, bool already, out string why)
    {
        why = "";
        if (p == null)
        {
            why = "There is nothing to put on.";
            return false;
        }
        if (!already && pieces.Count >= MostPieces)
        {
            why = "There is no room for more: serve something first.";
            return false;
        }
        CraftFoodKind k = p.food.kind;
        if (k == CraftFoodKind.Egg)
        {
            if (p.cut != CraftCut.Whole && p.cut != CraftCut.Cracked && p.cut != CraftCut.Beaten)
            {
                why = "An egg is boiled whole in its shell, or cracked, or beaten.";
                return false;
            }
            if (p.cut == CraftCut.Whole && vessel != CraftCookVessel.Pot)
            {
                why = "An egg in its shell is boiled: put it in the pot, or crack it into the pan.";
                return false;
            }
            if (vessel == CraftCookVessel.Grill)
            {
                why = "It would run through the bars: fry it in the pan.";
                return false;
            }
            if (vessel == CraftCookVessel.Pot && p.cut != CraftCut.Whole && water <= 0.05 && fatPool <= 0.05)
            {
                why = "In a dry pot an egg only sticks and burns: fry it in the pan, poach it in water, or fry it in deep fat.";
                return false;
            }
        }
        else if (p.cut == CraftCut.Cracked || p.cut == CraftCut.Beaten)
        {
            why = "Only an egg is cracked or beaten.";
            return false;
        }
        if (vessel != CraftCookVessel.Pot)
        {
            if (k == CraftFoodKind.Bone) { why = "Bones give their goodness to water: put them in a pot."; return false; }
            if (k == CraftFoodKind.Blood) { why = "Blood would run everywhere: cook it in a pot, or in a casing."; return false; }
            if (p.food.needsWater) { why = "Dry grain only scorches on the heat: simmer it in a pot of water."; return false; }
            double area = vessel == CraftCookVessel.Pan ? PanArea : GrillArea;
            if (Covered - (already && !p.resting ? p.footprint : 0) + p.footprint > area * 1.05)
            {
                why = vessel == CraftCookVessel.Pan ? "The pan is full: there is no room to lay it flat." : "The grill is full.";
                return false;
            }
            return true;
        }
        double own = p.mass / Math.Max(100, p.food.density) * 1000.0;
        if (Filled - (already && !p.resting ? own : 0) + own > PotLitres)
        {
            why = "The pot is full.";
            return false;
        }
        return true;
    }

    /// <summary>Puts <paramref name="p"/> in or on the vessel (already checked by <see cref="CanPlace"/>).</summary>
    public void Place(CraftCookPiece p)
    {
        if (p == null)
            return;
        p.resting = false;
        p.restCore = double.NaN;
        pieces.Add(p);
    }

    public string AddWood()
    {
        if (fire.fuel >= CraftKitchenFire.MostWood - 0.01)
            return "The hearth is stacked as full as it goes.";
        fire.fuel = Math.Min(CraftKitchenFire.MostWood, fire.fuel + CraftKitchenFire.Armful);
        return fire.level < 0.05 ? "You lay the wood and light it." : "You put more wood on the fire.";
    }

    public void Hang(double metres) => height = CraftCooking.Clamp(metres, LowestHang, HighestHang);

    public string Flip(int index)
    {
        if (!Has(index)) return "There is no such piece.";
        if (vessel == CraftCookVessel.Pot && !pieces[index].resting) return "It is in the pot: stir instead.";
        pieces[index].flipped = !pieces[index].flipped;
        return "You turn it over.";
    }

    public string Rest(int index)
    {
        if (!Has(index)) return "There is no such piece.";
        CraftCookPiece p = pieces[index];
        if (p.resting)
        {
            if (!CanPlace(p, true, out string why)) return why;
            p.resting = false;
            p.restCore = double.NaN;
            return "You put it back on the heat.";
        }
        p.resting = true;
        p.restCore = p.CorePeak; // what it climbs on the board from here is carry-over heat
        return "You lift it onto the board to rest.";
    }

    /// <summary>
    /// The lid on or off the pot - or the pan: covered, a pan keeps the steam of what is in it, which cooks its top (it sets the top
    /// of an egg's white, and stops anything browning on top).
    /// </summary>
    public string Lid(bool on)
    {
        if (vessel == CraftCookVessel.Grill) return "A grill has no lid.";
        lid = on;
        if (vessel == CraftCookVessel.Pan) return on ? "You cover the pan." : "You take the cover off the pan.";
        return on ? "You put the lid on." : "You take the lid off.";
    }

    /// <summary>Pours in <paramref name="litres"/> of cold water (the pot cools by what it adds).</summary>
    public string AddWater(double litres)
    {
        if (vessel != CraftCookVessel.Pot) return vessel == CraftCookVessel.Pan ? "Water in a hot pan would only spit: that is for the pot." : "Not on the grill.";
        double room = PotLitres - Filled;
        double add = Math.Min(Math.Max(0, litres), room);
        if (add < 0.01) return "The pot is full.";
        double c = PotCapacity();
        potT = (c * potT + add * WaterHeat * ambient) / (c + add * WaterHeat);
        water += add;
        return $"You pour in {Litres(add)} of water.";
    }

    /// <summary>
    /// Stirs the pot (nothing catches on the bottom; froth on milk falls back and its skin is stirred in) - or in the pan, beaten egg
    /// as it sets, pushing the set curds in from the hot iron (stirred, it is scrambled eggs).
    /// </summary>
    public string Stir()
    {
        if (vessel == CraftCookVessel.Pan)
        {
            int eggs = 0;
            foreach (CraftCookPiece p in pieces)
            {
                if (p.resting || p.food.kind != CraftFoodKind.Egg || p.cut != CraftCut.Beaten) continue;
                CraftEggs.Stir(p);
                eggs++;
            }
            return eggs > 0 ? "You stir the eggs, pushing the set curds in from the edge of the pan." : "You shake the pan: nothing sticks.";
        }
        if (vessel != CraftCookVessel.Pot) return "There is nothing to stir on a grill.";
        sinceStirred = 0;
        bool frothing = froth >= 0.2, skinned = skin >= 0.2;
        froth *= 0.3;
        skin = 0;
        if (frothing) return "You stir the pot and the froth on the milk falls back.";
        return skinned ? "You stir the pot, and the skin on the milk with it." : "You stir the pot, scraping the bottom.";
    }

    /// <summary>A drop of water flicked onto the pan: how it behaves tells how hot the pan is (Leidenfrost from about 190 °C).</summary>
    public string WaterDrop()
    {
        if (vessel == CraftCookVessel.Pot) return water > 0.05 ? "It falls into the water." : (potT > 150 ? "It hisses and is gone." : "It sits in the bottom of the pot.");
        double t = vessel == CraftCookVessel.Pan ? panT : fire.Embers(ambient) * ViewFactor;
        if (t < 95) return "The drop just sits there.";
        if (t < 150) return "It sizzles and slowly boils away.";
        if (t < 190) return "It spits and vanishes at once.";
        sawSkitter = true;
        if (t < 260) return "It balls up and skitters across the iron without boiling.";
        return "It skitters and the iron smokes: very hot.";
    }

    // ------------------------------------------------------------------ seasoning and tasting
    /// <summary>The most of a seasoning one action adds, grams (a good handful; a splash of a liquid).</summary>
    public const double MostSeasoning = 200;
    /// <summary>The most of a liquid poured in one go, grams (a jug: a litre of milk).</summary>
    public const double MostPour = 1000;

    /// <summary>
    /// Pours <paramref name="grams"/> of <paramref name="s"/> into the pot as its liquid: its water and its taste join the pot's, it
    /// cools the pot by what it adds, and milk is counted as milk - with what its jug sates, fetches and keeps (<see cref="boxFrom"/>).
    /// </summary>
    private void Pour(CraftSeasoning s, double grams)
    {
        double kg = Math.Max(0, grams) / 1000.0;
        if (!(kg > 0)) return;
        double c = PotCapacity();
        potT = (c * potT + kg * WaterHeat * ambient) / (c + kg * WaterHeat);
        liquor.Add(s, grams);
        water += kg * s.water;
        if (s.id != CraftMilk.Id) return;
        double was = milk;
        milk += kg;
        if (boxFrom.TryGetValue(s.id, out CraftBoxSource from) && from != null)
        {
            milkFood += kg * Math.Max(0, from.foodPerKg);
            milkValue += kg * Math.Max(0, from.valuePerKg);
            if (from.lifeMinutes > 0) milkLife = milkLife > 0 ? Math.Min(milkLife, from.lifeMinutes) : from.lifeMinutes;
            milkQuality = (milkQuality * was + CraftCooking.Clamp01(from.quality) * kg) / Math.Max(1e-9, milk);
            if (!string.IsNullOrEmpty(from.itemId) && !milkFrom.Contains(from.itemId) && milkFrom.Count < 4) milkFrom.Add(from.itemId);
            milkWord = from.name ?? "";
        }
        else
            milkQuality = (milkQuality * was + 0.6 * kg) / Math.Max(1e-9, milk);
    }

    /// <summary>
    /// Seasons with <paramref name="grams"/> of <paramref name="s"/>: piece <paramref name="target"/>, or (-1) the pot's liquid - on a
    /// pan, a grill or a pot with nothing to cook in, every piece on the heat, by how much of the iron each covers. Most of what is
    /// sprinkled on a piece stays on it (<see cref="CraftFlavour.Sticks"/>); honey on a piece glazes it. A cooking fat goes into the
    /// vessel instead. Measured as truly as <paramref name="skill"/> (0 - 1) measures (<see cref="Measured"/>), and never more than
    /// <paramref name="most"/> grams (what there is to take: a hand cannot shake out more than the jar holds). Returns what the cook
    /// sees; <paramref name="used"/> is what went in, grams (0 when nothing did). Taking it from the box is the caller's.
    /// </summary>
    public string Season(CraftSeasoning s, double grams, int target, double skill, out double used, double most = double.PositiveInfinity)
    {
        used = 0;
        if (s == null) return "There is no such seasoning.";
        if (s.poison) return s.refusal;
        if (target >= 0 && !Has(target)) return "There is no such piece.";
        if (double.IsNaN(most) || !(most > 0)) return $"There is no {s.name} to take.";
        double want = CraftCooking.Clamp(double.IsNaN(grams) ? 0 : grams, 0.05, MostSeasoning);
        double g = Math.Min(Measured(want, skill), most);
        string amount = CraftFlavour.Amount(g, s);
        if (s.pours)
        {
            // a liquid poured as the pot's liquid (milk): it goes into the pot, empty or not
            if (vessel != CraftCookVessel.Pot) return $"{CraftKitchenServe.Capital(s.name)} is poured into a pot, not onto the {(vessel == CraftCookVessel.Pan ? "pan" : "grill")}.";
            double room = (PotLitres - Filled) * 1000.0;
            if (room < 10) return "The pot is full.";
            double gp = Measured(CraftCooking.Clamp(double.IsNaN(grams) ? 0 : grams, 10, MostPour), skill);
            gp = Math.Min(gp, Math.Min(room, most));
            Pour(s, gp);
            used = gp;
            return $"You pour {CraftFlavour.Amount(gp, s)} of {s.name} into the pot.";
        }
        if (s.cookingFat)
        {
            if (vessel == CraftCookVessel.Grill) return "Fat on the grill would only drip into the fire and flare.";
            if (vessel == CraftCookVessel.Pan) panFat += g / 1000.0;
            else fatPool += g / 1000.0;
            used = g;
            return $"You put {amount} of {s.name} in the {(vessel == CraftCookVessel.Pan ? "pan" : "pot")}: it melts and spreads.";
        }
        bool liquid = vessel == CraftCookVessel.Pot && water > 0.05;
        if (target < 0 && liquid)
        {
            liquor.Add(s, g);
            water += g * s.water / 1000.0;
            used = g;
            return $"You stir {amount} of {s.name} into the pot.";
        }
        if (target < 0 && DrainedCurds)
        {
            // fresh cheese is salted once the whey is off: what is worked into the curds stays in them
            liquor.Add(s, g);
            used = g;
            return $"You work {amount} of {s.name} into the curds.";
        }
        var onHeat = new List<CraftCookPiece>();
        if (target >= 0) onHeat.Add(pieces[target]);
        else
            foreach (CraftCookPiece p in pieces)
                if (!p.resting) onHeat.Add(p);
        if (onHeat.Count == 0)
            return "There is nothing on the heat to season.";
        double area = 0;
        foreach (CraftCookPiece p in onHeat) area += p.footprint;
        foreach (CraftCookPiece p in onHeat)
        {
            double share = area > 0 ? p.footprint / area : 1.0 / onHeat.Count;
            bool inLiquid = liquid && !p.resting;
            double stays = inLiquid ? 1.0 : CraftFlavour.Sticks;
            if (inLiquid)
            {
                liquor.Add(s, g * share); // seasoning a piece in the pot seasons the pot
                water += g * share * s.water / 1000.0;
            }
            else
            {
                p.taste.Add(s, g * share * stays);
                if (s.sugar > 0) p.glaze += g * share * stays * s.sugar;
            }
        }
        used = g;
        string what = target >= 0 ? pieces[target].name : onHeat.Count == 1 ? onHeat[0].name : "everything on the heat";
        return $"You season {Lower(what)} with {amount} of {s.name}.";
    }

    /// <summary>
    /// What a hand measuring <paramref name="grams"/> really gives at <paramref name="skill"/> (0 - 1): a novice's measure is up to
    /// about a third off either way, a journeyman's a sixth, a master's true (a tuning spread).
    /// </summary>
    public double Measured(double grams, double skill)
    {
        double spread = 0.35 * Math.Pow(1 - CraftCooking.Clamp01(skill), 1.5);
        return grams * (1 + spread * (2 * Random01() - 1));
    }

    private double Random01()
    {
        uint x = seed == 0 ? 0x9E3779B9u : seed;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        seed = x;
        return (x & 0xFFFFFF) / (double)0x1000000;
    }

    /// <summary>Seasoning of <paramref name="id"/> in the box, grams.</summary>
    public double InBox(string id) => !string.IsNullOrEmpty(id) && box.TryGetValue(id, out double g) ? g : 0;

    /// <summary>The most different seasonings the box holds, and the most of one, grams (a jar's worth).</summary>
    public const int MostSpices = 12;
    public const double MostOfASpice = 2000;

    /// <summary>
    /// Puts <paramref name="grams"/> of <paramref name="id"/> into the box (a copy from the bag): false when there is no room for it.
    /// <paramref name="from"/>: what the copy was, for a seasoning that is food in its own right (milk).
    /// </summary>
    public bool Fill(string id, double grams, CraftBoxSource from = null)
    {
        if (string.IsNullOrEmpty(id) || !(grams > 0)) return false;
        if (box.Count >= MostSpices && !box.ContainsKey(id)) return false;
        if (InBox(id) >= MostOfASpice) return false;
        box[id] = Math.Min(MostOfASpice, InBox(id) + grams);
        if (from != null) boxFrom[id] = from;
        return true;
    }

    /// <summary>Takes <paramref name="grams"/> of <paramref name="id"/> out of the box (as much as there is).</summary>
    public void Spend(string id, double grams)
    {
        if (!box.TryGetValue(id ?? "", out double g)) return;
        g -= Math.Max(0, grams);
        if (g <= 0.01) box.Remove(id);
        else box[id] = g;
    }

    /// <summary>Can piece <paramref name="target"/> (or -1: the pot) be tasted now? False with the reason - raw flesh is not tasted.</summary>
    public bool CanTaste(int target, out string why)
    {
        why = "";
        if (target < 0)
        {
            if (vessel != CraftCookVessel.Pot)
            {
                why = "Taste a piece: only a pot is tasted as a whole.";
                return false;
            }
            bool any = water > 0.05 || DrainedCurds;
            foreach (CraftCookPiece p in pieces)
            {
                if (p.resting) continue;
                any = true;
                if (RawFlesh(p) && potT < 70)
                {
                    why = "There is raw meat in it and it is not hot yet: let it come to a simmer first.";
                    return false;
                }
            }
            if (!any)
            {
                why = "There is nothing in the pot to taste.";
                return false;
            }
            return true;
        }
        if (!Has(target))
        {
            why = "There is no such piece.";
            return false;
        }
        CraftCookPiece q = pieces[target];
        if (q.food.kind == CraftFoodKind.Bone) { why = "Bone: there is nothing to taste."; return false; }
        if (q.food.needsWater && q.soaked < 0.5) { why = "It is still hard grain: it has to soak first."; return false; }
        if (RawFlesh(q)) { why = "It is not cooked enough to taste safely."; return false; }
        return true;
    }

    /// <summary>Flesh not yet safe to put in the mouth: germs alive where they are, a bird or a carrier not cooked through.</summary>
    public static bool RawFlesh(CraftCookPiece p)
    {
        CraftFoodKind k = p.food.kind;
        if (k == CraftFoodKind.Egg)
            return CraftEggs.Undercooked(p);
        if (k != CraftFoodKind.Meat && k != CraftFoodKind.Organ && k != CraftFoodKind.Sausage && k != CraftFoodKind.Blood)
            return false;
        return p.GermsLeft > 0 || p.TrichinaeAlive || (p.food.poultry && p.CorePeak < 70) || (k == CraftFoodKind.Blood && p.CorePeak < 68);
    }

    /// <summary>A mouthful of piece <paramref name="target"/> (or -1: the pot, as it would be served), for the tongue.</summary>
    public CraftTasteSample Mouthful(int target) =>
        target >= 0 ? CraftKitchenServe.PieceSample(pieces[target], this)
        : CraftMilk.OnlyMilk(this) && curdled >= CraftMilk.Split ? CraftMilk.CheeseSample(this)
        : CraftKitchenServe.PotSample(this);

    /// <summary>The pot holds curds of milk alone, the whey strained off them: fresh cheese waiting to be salted and served.</summary>
    public bool DrainedCurds => vessel == CraftCookVessel.Pot && water <= 0.05 && milk > 0.01 && curdled >= CraftMilk.Split && CraftMilk.OnlyMilk(this);

    /// <summary>The cook tastes piece <paramref name="target"/> (or -1: the pot) and is told what it is like, as finely as <paramref name="skill"/> tells it.</summary>
    public string Taste(int target, double skill)
    {
        if (!CanTaste(target, out string why))
            return why;
        CraftTasteVerdict v = CraftFlavour.Judge(Mouthful(target));
        tastings++;
        if (v.fault == CraftTasteFault.TooSalty || v.fault == CraftTasteFault.Salty)
            tastedTooSalty = true;
        return "You taste it. " + v.Tell(skill);
    }

    /// <summary>
    /// Pours the pot's water off, holding back what is in it: what the water took goes with it - salt and savour, gelatin, fat
    /// floating on top, scum. Salt meat is boiled in changes of water this way; boiled roots are drained before they are served dry.
    /// </summary>
    public string Drain()
    {
        if (vessel != CraftCookVessel.Pot) return "Only a pot is drained.";
        if (water <= 0.05) return "There is no water to pour off.";
        double was = water;
        if (milk > 0.01 && curdled >= CraftMilk.Split && CraftMilk.OnlyMilk(this))
        {
            // the whey is strained off the curds: they keep as much of its taste as their weight, and what they are made of
            double curds = CraftMilk.Curds(this);
            liquor.Scale(curds / (curds + water));
            milkFood *= curdled;
            milkValue *= curdled;
            milk *= curdled;
            curdled = 1;
            water = 0;
            froth = skin = 0;
            hadWater = false;
            wasDry = true;
            return $"You strain the curds and pour off {Litres(was)} of whey.";
        }
        string what = CraftMilk.Share(this) >= CraftMilk.Milky ? (curdled >= 0.05 ? "thin, curdling milk" : "milk") : "water";
        water = 0;
        liquor.Scale(0);
        liquor.aromas.Clear();
        // milk goes with the liquid it is in
        milk = milkFood = milkValue = milkLife = 0;
        milkFrom.Clear();
        skin = froth = curdled = 0;
        gelatin = 0;
        flavour = 0;
        fatPool = 0;
        scum = 0;
        hardBoil = 0;
        hadWater = false; // poured off, not boiled dry
        wasDry = true;
        return $"You pour off {Litres(was)} of {what}, holding back what is in the pot.";
    }

    /// <summary>Skims the grey scum off the pot.</summary>
    public string Skim()
    {
        if (vessel != CraftCookVessel.Pot) return "Only a pot is skimmed.";
        if (water <= 0.05) return "There is nothing to skim.";
        bool had = scum >= 0.1, hadSkin = skin >= 0.1;
        scum = 0;
        skimmed |= had;
        if (hadSkin)
        {
            // the skin is the milk's proteins and fat: lifting it off takes a little of the milk with it
            double share = 0.02 * skin;
            milkFood *= 1 - share;
            milk *= 1 - share;
            skin = 0;
        }
        return had && hadSkin ? "You skim the scum and the skin off the top." : hadSkin ? "You lift the skin off the milk." : had ? "You skim the grey scum off the top." : "There is hardly anything to skim yet.";
    }

    /// <summary>
    /// The pot was served as a whole: everything in its liquid went with it - the water and the fat on it, the gelatine, the flavour,
    /// the salt and scents, the scum - and what happened to that pot is no longer this pot's (its scorch, its hard boil, the tastings).
    /// The vessel itself stays as hot as it was.
    /// </summary>
    public void Emptied()
    {
        water = fatPool = gelatin = flavour = scorch = fatSmoked = hardBoil = 0;
        sinceStirred = 0;
        liquor.Scale(0);
        liquor.aromas.Clear();
        scum = scumMade = 0;
        skimmed = rolling = false;
        tastings = 0;
        tastedTooSalty = false;
        wasScummy = wasCatching = false;
        milk = milkFood = milkValue = milkLife = milkQuality = 0;
        milkFrom.Clear();
        milkWord = "";
        skin = froth = curdled = 0;
        boiledOver = wasFrothing = wasCurdled = false;
        hadWater = false; // served, not boiled dry
        wasDry = true;
    }

    /// <summary>
    /// An expert's way with salt (<paramref name="skill"/> at least <see cref="CraftSenses.Expert"/>): a taste, and in one go as much salt
    /// as it wants to be well seasoned (<see cref="CraftFlavour.SaltNeeded"/>) - more on a piece out of liquid, where some falls off
    /// (<see cref="CraftFlavour.Sticks"/>) - measured as truly as their hand measures (<see cref="Measured"/>), and never more than
    /// <paramref name="most"/> grams (the salt there is to take). Piece <paramref name="target"/>, or (-1) the pot. Returns what the
    /// cook sees; <paramref name="used"/> is the salt that went in, grams. Taking it from the box is the caller's.
    /// </summary>
    public string SeasonToTaste(int target, double skill, out double used, double most = double.PositiveInfinity)
    {
        used = 0;
        if (skill < CraftSenses.Expert) return "Only an expert cook seasons by taste in one go: taste it, then salt it.";
        if (!CanTaste(target, out string why)) return why;
        CraftTasteSample s = Mouthful(target);
        CraftTasteVerdict v = CraftFlavour.Judge(s);
        tastings++;
        if (v.fault == CraftTasteFault.TooSalty || v.fault == CraftTasteFault.Salty)
        {
            tastedTooSalty = true;
            return "You taste it: it is salty already - it wants water, not salt.";
        }
        // within the well-seasoned band it is left as it is; below it, it is brought to the band's middle
        double need = CraftFlavour.SaltNeeded(s);
        if (need < 0.05 || s.salt >= (s.sweet ? 0.8 * CraftFlavour.SweetSalt : CraftFlavour.SaltEnough)) return "You taste it: it has salt enough.";
        bool inLiquid = (vessel == CraftCookVessel.Pot && water > 0.05 && (target < 0 || !pieces[target].resting)) || (target < 0 && DrainedCurds);
        double grams = inLiquid ? need : need / CraftFlavour.Sticks;
        string said = Season(CraftSeasonings.Get(CraftSeasonings.Salt), grams, target, skill, out used, most);
        return used > 0 ? "You taste it and salt it to taste. " + said : said;
    }

    private static string Lower(string s) => string.IsNullOrEmpty(s) ? "" : char.ToLowerInvariant(s[0]) + s.Substring(1);

    /// <summary>"1 litre", "1.5 litres", "0.5 litres" (as a cook says it, to a tenth).</summary>
    private static string Litres(double litres)
    {
        string n = litres.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        return n == "1" ? "1 litre" : n + " litres";
    }

    /// <summary>
    /// Pressing the piece: how it gives tells how done it is, as finely as <paramref name="skill"/> (0-1) feels it - a novice tells
    /// soft from springy from firm, a practised cook the steps in between.
    /// </summary>
    public string Poke(int index, double skill)
    {
        if (!Has(index)) return "There is no such piece.";
        CraftCookPiece p = pieces[index];
        CraftFoodKind k = p.food.kind;
        double core = p.CorePeak;
        if (k == CraftFoodKind.Bone) return "Bone: there is nothing to press.";
        if (p.food.softenHalfLife > 0)
        {
            double f = p.FirmCentre;
            if (f > 0.78) return "The knife meets it hard.";
            if (f > 0.5) return skill >= 0.3 ? "The knife goes in against a firm middle." : "It is still firm.";
            if (f > 0.3) return skill >= 0.3 ? "The knife goes in with a little bite left in the middle." : "It is getting softer.";
            if (f > 0.1) return "The knife slides in easily.";
            return p.FirmMean < 0.03 ? "It falls apart at the touch." : "It is soft right through.";
        }
        if (k == CraftFoodKind.Fat)
        {
            double r = p.RenderedShare;
            return r < 0.2 ? "Soft and waxy." : r < 0.6 ? "It has shrunk and gives up its fat when pressed." : "Shrunken and crisp: little fat left in it.";
        }
        if (k == CraftFoodKind.Blood)
            return core < 65 ? "It is still liquid." : core < 72 ? "It has thickened and is setting." : "It has set firm.";
        if (k == CraftFoodKind.Egg)
            return CraftEggs.Feel(p, skill);
        int band = core < 45 ? 0 : core < 52 ? 1 : core < 57 ? 2 : core < 63 ? 3 : core < 68 ? 4 : 5;
        if (skill < 0.25)
            band = band <= 1 ? 0 : band <= 3 ? 3 : 5; // soft, springy, firm
        else if (skill < 0.6)
            band = band == 1 ? 0 : band == 4 ? (core < 65.5 ? 3 : 5) : band;
        switch (band)
        {
            case 0: return "It gives like the flesh at the base of your thumb, hand open: soft.";
            case 1: return "Soft, with the first spring to it.";
            case 2: return "It springs back slowly, soft in the middle.";
            case 3: return skill < 0.25 ? "It springs back when pressed." : "It springs back, with a little give in the middle.";
            case 4: return "Firm, with only a little give.";
            default: return "Firm right through.";
        }
    }

    /// <summary>Cutting the piece open to look: the colour inside (and the juice that runs out is lost).</summary>
    public string CutOpen(int index)
    {
        if (!Has(index)) return "There is no such piece.";
        CraftCookPiece p = pieces[index];
        bool first = !p.cutOpen;
        p.CutOpen();
        return (first ? "You cut into it. " : "") + Inside(p);
    }

    /// <summary>What the inside of a piece looks like.</summary>
    public static string Inside(CraftCookPiece p)
    {
        CraftFoodKind k = p.food.kind;
        double core = p.CorePeak;
        if (p.food.softenHalfLife > 0)
            return p.FirmCentre > 0.6 ? "It is raw and pale in the middle." : p.FirmCentre > 0.3 ? "The middle is still a little glassy." : "It is cooked through.";
        if (k == CraftFoodKind.Fat || k == CraftFoodKind.Bone)
            return "";
        if (k == CraftFoodKind.Blood)
            return core < 70 ? "It runs dark and liquid." : "It has set dark and firm.";
        if (k == CraftFoodKind.Egg)
            return CraftEggs.Inside(p);
        if (k == CraftFoodKind.Sausage)
            return core < 60 ? "Pink and loose in the middle." : core < 70 ? "Pale pink, firming." : "Grey-brown and firm right through.";
        if (core < 40) return "Deep red and cold in the middle.";
        if (core < 50) return "Red and glossy in the middle.";
        if (core < 56) return "Red in the middle, warm.";
        if (core < 61) return "Rosy pink in the middle.";
        if (core < 66) return "Pale pink in the middle.";
        if (core < 70) return "A trace of pink in the middle.";
        return "Grey-brown right through.";
    }

    private bool Has(int index) => index >= 0 && index < pieces.Count;

    // ------------------------------------------------------------------ the heat, step by step
    private double PotCapacity()
    {
        double c = PotMass * IronHeat + water * WaterHeat + fatPool * FatHeat;
        return c;
    }

    /// <summary>Advances <paramref name="seconds"/> of kitchen time in steps of at most a second.</summary>
    public void Advance(double seconds)
    {
        if (!(seconds > 0))
            return;
        seconds = Math.Min(seconds, 6 * 3600);
        while (seconds > 1e-9)
        {
            double dt = Math.Min(1.0, seconds);
            Step(dt);
            seconds -= dt;
        }
    }

    private void Step(double dt)
    {
        fire.Step(dt);
        double embers = fire.Embers(ambient);
        double f = ViewFactor;
        double ek = embers + CraftCooking.Kelvin;
        switch (vessel)
        {
            case CraftCookVessel.Pan: StepPan(dt, ek, f); break;
            case CraftCookVessel.Grill: StepGrill(dt, embers, f); break;
            default: StepPot(dt, ek, f); break;
        }
        foreach (CraftCookPiece p in pieces)
            if (p.resting)
                p.Step(dt, CraftCookPiece.Face.Air(ambient, AirOnFood), CraftCookPiece.Face.Air(ambient, AirOnFood), boil);
        sinceStirred += dt;
        clock += dt;
        Notice(embers);
    }

    private void StepPan(double dt, double ek, double f)
    {
        double pk = panT + CraftCooking.Kelvin;
        double gain = PanArea * Emissivity * CraftCooking.Sigma * f * (ek * ek * ek * ek - pk * pk * pk * pk);
        // the pan's top where nothing lies on it, and its sides, lose heat to the air (seasoned iron radiates about 0.6)
        double open = 0.03 + Math.Max(0, PanArea - Covered);
        double ak = ambient + CraftCooking.Kelvin;
        double loss = open * (12 * (panT - ambient) + 0.6 * CraftCooking.Sigma * (pk * pk * pk * pk - ak * ak * ak * ak));
        double contact = panFat > 0.01 ? ContactGreased : ContactDry;
        double food = 0;
        // covered, the steam of what is in the pan stays under the lid and condenses on its cooler top, which it heats far better than
        // dry air would (a tuning coefficient: steam mixed with the air under the lid - a covered fried egg's top sets in about a minute)
        double underLid = Math.Min(boil, 0.5 * (panT + ambient));
        foreach (CraftCookPiece p in pieces)
        {
            if (p.resting) continue;
            var down = new CraftCookPiece.Face { h = contact, medium = panT };
            CraftCookPiece.Face up = lid
                ? new CraftCookPiece.Face { h = LidSteam, medium = underLid, radiate = 0.9, source = underLid }
                : CraftCookPiece.Face.Air(ambient, AirOnFood);
            double before = p.RenderedShare;
            if (!p.flipped) { p.Step(dt, down, up, out double qa, out _, boil); food += qa; }
            else { p.Step(dt, up, down, out _, out double qb, boil); food += qb; }
            panFat += Math.Max(0, p.RenderedShare - before) * p.mass * p.food.fat;
        }
        double cap = PanMass * IronHeat + panFat * FatHeat;
        panT += (gain - loss - food) * dt / cap;
        if (panFat > 0.005 && panT > CraftCooking.SmokePoint)
            fatSmoked += (panT - CraftCooking.SmokePoint) / 40.0 * dt / 60.0;
    }

    private void StepGrill(double dt, double embers, double f)
    {
        // the hot air rising off the embers warms the bars' underside a little (a tuning share)
        double hotAir = ambient + (embers - ambient) * 0.25 * f;
        foreach (CraftCookPiece p in pieces)
        {
            if (p.resting) continue;
            var down = new CraftCookPiece.Face { h = 15, medium = hotAir, radiate = Emissivity * f, source = embers, open = true };
            CraftCookPiece.Face up = CraftCookPiece.Face.Air(ambient, AirOnFood);
            if (!p.flipped) p.Step(dt, down, up, boil);
            else p.Step(dt, up, down, boil);
        }
    }

    private void StepPot(double dt, double ek, double f)
    {
        double tk = potT + CraftCooking.Kelvin;
        double gain = PotArea * Emissivity * CraftCooking.Sigma * f * (ek * ek * ek * ek - tk * tk * tk * tk);
        // the mouth loses more than the sides: steam carries heat off an open pot well below the boil (tuning values)
        double loss = PotArea * (lid ? 6 : 30) * (potT - ambient) + 0.08 * 10 * (potT - ambient);
        bool wet = water > 0.05;
        bool frying = !wet && fatPool > 0.05;
        double h = wet ? (potT >= boil - 0.25 ? WaterBoiling : potT >= 85 ? WaterSimmer : WaterStill) : FryingFat;
        double food = 0;
        double solids = 0, proteins = 0;
        bool thick = false;
        foreach (CraftCookPiece p in pieces)
        {
            if (p.resting) continue;
            solids += p.mass;
            double before = p.RenderedShare;
            if (wet || frying)
            {
                var face = new CraftCookPiece.Face { h = h, medium = potT, submerged = wet || potT < boil };
                p.Step(dt, face, face, out double qa, out double qb, boil);
                food += qa + qb;
            }
            else
            {
                // nothing to cook in: it lies on the hot iron of the bottom
                var down = new CraftCookPiece.Face { h = ContactDry, medium = potT };
                CraftCookPiece.Face up = lid ? new CraftCookPiece.Face { h = 6, medium = (potT + ambient) * 0.5 } : CraftCookPiece.Face.Air(ambient, AirOnFood);
                if (!p.flipped) { p.Step(dt, down, up, out double qa, out _, boil); food += qa; }
                else { p.Step(dt, up, down, out _, out double qb, boil); food += qb; }
            }
            fatPool += Math.Max(0, p.RenderedShare - before) * p.mass * p.food.fat;
            CraftFoodKind k = p.food.kind;
            if (wet && k == CraftFoodKind.Bone)
            {
                double was = p.gelatin;
                p.gelatin += (1 - p.gelatin) * (1 - Math.Exp(-CraftCooking.GelatinRate(potT) * dt));
                gelatin += (p.gelatin - was) * p.mass * CraftCooking.BoneCollagen;
                // with the collagen comes the savour of the bone and the scraps of meat on it
                liquor.glutamate += (p.gelatin - was) * p.mass * CraftFlavour.BoneGlutamate;
                liquor.nucleotide += (p.gelatin - was) * p.mass * 0.5;
            }
            bool shell = k == CraftFoodKind.Egg && p.cut == CraftCut.Whole; // an egg in its shell takes nothing from the water, nor gives
            if (wet && rolling)
                p.tumbled += dt;
            if (wet && !shell)
            {
                // salt, sugar, acid and savour pass between the piece's water and the pot's until they are even
                CraftFlavour.Exchange(p.taste, p.mass * Math.Max(0.05, p.food.water), liquor, water, CraftFlavour.ExchangeRate(potT, p.thickness), dt);
                if (k == CraftFoodKind.Meat || k == CraftFoodKind.Organ || k == CraftFoodKind.Bone || k == CraftFoodKind.Blood || k == CraftFoodKind.Sausage)
                    proteins += p.mass;
            }
            if (p.food.needsWater)
            {
                double was = p.soaked;
                if (wet)
                {
                    double next = p.soaked + (1 - p.soaked) * (1 - Math.Exp(-CraftCooking.SoakRate(potT) * dt));
                    double want = (next - was) * p.mass * CraftCooking.GrainWater;
                    double take = Math.Min(want, Math.Max(0, water - 0.02));
                    p.soaked = was + (want > 0 ? (next - was) * take / want : 0);
                    water -= take;
                }
                thick |= p.soaked > 0.5;
            }
            if (k == CraftFoodKind.Blood)
                thick = true;
            if (wet && potT >= 80 && k != CraftFoodKind.Bone && !shell)
                flavour += p.mass * dt / 3600.0 * CraftCooking.Smooth(80, 98, potT); // the pieces give the water their taste over an hour or so
        }
        // milk catches on the bottom as a thick pot does: it has to be stirred
        if (wet && CraftMilk.Share(this) >= CraftMilk.Milky)
            thick = true;
        double cap = PotCapacity(); // the pieces keep their own heat (what they took is counted in food)
        potT += (gain - loss - food) * dt / cap;
        rolling = false;
        if (wet && potT > boil)
        {
            // the boil holds it: the heat beyond boils water off (a lid sends most of the steam back down)
            double excess = (potT - boil) * cap;
            potT = boil;
            double boiledOff = excess / CraftCooking.LatentHeat * (lid ? 0.3 : 1.0);
            CraftFlavour.BoilOff(liquor, Math.Min(boiledOff, water), water);
            water = Math.Max(0, water - boiledOff);
            rolling = excess / dt / CraftCooking.LatentHeat > 0.00035;
            if (rolling && !lid)
                hardBoil += dt * (1 + 2 * Math.Min(1.0, scum)); // a rolling boil (more than a third of a gram of steam a second); scum left in clouds it faster
        }
        if (wet)
        {
            // scents go with the steam (a lid keeps them three times as long)
            liquor.Fade(dt, potT, lid ? 3.0 : 1.0);
            // the proteins of meat and bones come out as their water heats and set into grey scum on top (a tuning rate: most of it
            // in the quarter of an hour the pot takes to come up, as much as a kilogram of meat or bone to two litres gives)
            double most = Math.Min(1.5, proteins / Math.Max(0.5, water) * 2);
            if (proteins > 0 && potT > 55 && scumMade < most)
            {
                double more = Math.Min(most - scumMade, dt / 900.0 * CraftCooking.Smooth(55, 80, potT) * Math.Min(1.0, most));
                scumMade += more;
                scum = Math.Min(1.0, scum + more);
            }
        }
        if (wet && milk > 0.01)
            StepMilk(dt);
        if (fatPool > 0.005 && potT > CraftCooking.SmokePoint)
            fatSmoked += (potT - CraftCooking.SmokePoint) / 40.0 * dt / 60.0;
        // what catches on the bottom: a thick pot left unstirred, or a pot with nothing left to cook in
        if (thick && sinceStirred > StirEvery && potT > 90)
            scorch += (potT - 90) / 10.0 * dt / 600.0;
        if (!wet && !frying && solids > 0 && potT > 150)
            scorch += (potT - 150) / 50.0 * dt / 300.0;
    }

    /// <summary>
    /// What heat does to the milk in the pot (<see cref="CraftMilk"/>): a skin on milk left unstirred above about 70 °C; froth at a
    /// rolling boil, rising faster under a lid or a skin, until it boils over; curds where it is hot and sour enough.
    /// </summary>
    private void StepMilk(double dt)
    {
        double share = CraftMilk.Share(this);
        if (share >= CraftMilk.Milky && sinceStirred > 30 && potT > CraftMilk.SkinFrom - 5)
            skin = Math.Min(1.0, skin + dt / CraftMilk.SkinSeconds * CraftCooking.Smooth(CraftMilk.SkinFrom - 5, CraftMilk.SkinFrom + 15, potT) * (lid ? 0.4 : 1.0));
        if (share >= CraftMilk.Milky && rolling)
            froth += dt / CraftMilk.FrothSeconds * (lid ? 2.0 : 1.0) * (1 + skin);
        else
            froth = Math.Max(0, froth - dt / 8.0);
        if (froth >= 1.0)
            BoilOver();
        double target = CraftCooking.Smooth(CraftMilk.AcidFrom, CraftMilk.AcidFull, CraftMilk.AcidPerKg(this))
            * CraftCooking.Smooth(CraftMilk.CurdleFrom, CraftMilk.CurdleFull, potT);
        if (target > curdled)
            curdled += (target - curdled) * (1 - Math.Exp(-dt / CraftMilk.CurdleSeconds));
    }

    /// <summary>The froth on the milk runs over the rim: some of the pot's liquid is lost onto the hearth, and it damps the fire.</summary>
    private void BoilOver()
    {
        double keep = 1 - CraftMilk.Spill;
        water *= keep;
        liquor.Scale(keep);
        milk *= keep;
        milkFood *= keep;
        milkValue *= keep;
        gelatin *= keep;
        flavour *= keep;
        fatPool *= keep;
        froth = 0.2;
        boiledOver = true;
        fire.level *= 0.6;
        Say("The milk boils over and hisses on the fire!");
    }

    private void Notice(double embers)
    {
        bool boiling = Boiling;
        if (boiling && !wasBoiling) Say("The water comes to the boil.");
        wasBoiling = boiling;
        bool smoking = (vessel == CraftCookVessel.Pan ? panT > CraftCooking.SmokePoint && panFat > 0.005 : vessel == CraftCookVessel.Pot && potT > CraftCooking.SmokePoint && fatPool > 0.005);
        if (smoking && !wasSmoking) Say("The fat is smoking.");
        wasSmoking = smoking;
        bool lit = fire.level > 0.05;
        if (!lit && wasLit) Say("The fire has burnt down.");
        wasLit = lit;
        bool dry = vessel == CraftCookVessel.Pot && water <= 0.05;
        if (dry && !wasDry && hadWater) Say("The pot has boiled dry!");
        wasDry = dry;
        if (water > 0.05) hadWater = true;
        bool burning = false;
        foreach (CraftCookPiece p in pieces)
            if (!p.resting && Math.Max(p.charA, p.charB) >= 0.5) { burning = true; break; }
        if (burning && !wasBurning) Say("Something smells burnt!");
        wasBurning = burning;
        bool catching = scorch >= 0.3;
        if (catching && !wasCatching) Say("The pot is catching on the bottom!");
        wasCatching = catching;
        bool scummy = scum >= 0.3;
        if (scummy && !wasScummy) Say("Grey scum rises on the pot.");
        wasScummy = scummy;
        bool frothing = froth >= 0.4;
        if (frothing && !wasFrothing) Say("The milk froths up the pot!");
        wasFrothing = frothing;
        bool curds = milk > 0.01 && curdled >= CraftMilk.Split;
        if (curds && !wasCurdled) Say(CraftMilk.OnlyMilk(this) ? "White curds gather in the yellowish whey." : "The milk splits into curds and whey!");
        wasCurdled = curds;
    }

    private void Say(string text)
    {
        events.Add(text);
        if (events.Count > 8) events.RemoveAt(0);
    }
}
