using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>
/// The course a dish is served as, from what is in it (no recipe decides it): flesh is a main course, grain, roots and greens a
/// staple, a soup or broth its own course, fruit or honey a sweet. Serialized as numbers: add at the END.
/// </summary>
public enum CraftCourse : byte { None, Main, Staple, Soup, Sweet }

/// <summary>What a meal's effect changes (the item maps it onto the status system). Serialized as numbers: add at the END.</summary>
public enum CraftMealStat : byte
{
    /// <summary>Percent more from every gain of health (regeneration, potions, heals).</summary>
    HealthGain,
    /// <summary>Percent more from every gain of stamina.</summary>
    StaminaGain,
    /// <summary>Percent more from every gain of mana.</summary>
    ManaGain,
    /// <summary>Sanity points, spread over the time.</summary>
    Sanity,
    /// <summary>Body heat points, spread over the time (negative: it cools).</summary>
    BodyHeat,
    /// <summary>Percent change of how fast hunger drains (negative: slower).</summary>
    HungerDrain,
    /// <summary>Percent change of how fast thirst drains (positive: faster).</summary>
    ThirstDrain,
}

/// <summary>One effect of eating a dish: what it changes, by how much, for how long, under which name.</summary>
public sealed class CraftMealEffect
{
    public CraftMealStat stat;
    /// <summary>Effects of the same name refresh instead of stacking: two main courses do not make twice the main course.</summary>
    public string name = "";
    /// <summary>Percent for the gains and drains; points spread over <see cref="seconds"/> for sanity and body heat.</summary>
    public float amount;
    public float seconds;

    public bool Percent => stat != CraftMealStat.Sanity && stat != CraftMealStat.BodyHeat;

    /// <summary>The tooltip line: "Main course: +15% health gains for 15 min".</summary>
    public string Line => CraftMeal.Describe(this);
}

/// <summary>
/// What dishes do to whoever eats them, beyond feeding and slaking: each course, a delicious taste, salt and the seasonings'
/// virtues. Every number is a tuning value for the game (none of them is a measurement); the reason each effect exists is on
/// <see cref="CraftMeal"/>. The dish only records what it is (its course, taste, salt, virtues); these values turn that into
/// effects, so they can be changed without changing a single dish.
/// </summary>
[Serializable]
public class CraftMealSettings
{
    [Tooltip("Dishes give the effects of their course, taste and seasonings. Off: dishes only feed and slake, as before.")]
    public bool enabled = true;

    [Header("Portion")]
    [Tooltip("Food points of a full meal. A smaller portion's effects last less (down to a quarter of the time) and give fewer " +
             "points; a soup is measured by its bowl instead (its heat is in its weight).")]
    [Min(1f)] public float mealFood = 40f;

    [Header("Main course: meat, fish, organs, sausages, a stew of meat")]
    [Tooltip("Percent more health from every gain (regeneration, potions, heals) while it lasts.")]
    [Range(0f, 200f)] public float mainHealthGain = 15f;
    [Tooltip("Percent slower hunger while it lasts: protein and fat keep you full longer.")]
    [Range(0f, 90f)] public float mainSatiety = 25f;
    [Tooltip("Seconds a full main course lasts.")]
    [Min(0f)] public float mainSeconds = 900f;

    [Header("Staple: grain, roots, greens, porridge, a stew without much meat")]
    [Tooltip("Percent more stamina from every gain while it lasts: starch refills the muscles' store of sugar.")]
    [Range(0f, 200f)] public float stapleStaminaGain = 20f;
    [Tooltip("Seconds a full staple lasts.")]
    [Min(0f)] public float stapleSeconds = 600f;

    [Header("Soup: soups and broths")]
    [Tooltip("Body heat points a hot bowl gives over its time (50 is the reference temperature). The game does not follow a " +
             "dish cooling after it is served: a bowl warms whenever it is eaten.")]
    [Range(0f, 50f)] public float soupWarmth = 8f;
    [Tooltip("Seconds a bowl's warmth takes to spread.")]
    [Min(0f)] public float soupSeconds = 300f;

    [Header("Sweet: stewed fruit, honeyed dishes")]
    [Tooltip("Sanity points a sweet gives over its time: comfort.")]
    [Range(0f, 100f)] public float sweetSanity = 10f;
    [Min(0f)] public float sweetSeconds = 300f;

    [Header("Taste")]
    [Tooltip("Sanity points a delicious dish gives over its time (a taster's score of 0.6 and up; all of it at 0.9). The same dish " +
             "again while its delight still runs gives none: the second plate never tastes like the first.")]
    [Range(0f, 100f)] public float deliciousSanity = 12f;
    [Min(0f)] public float deliciousSeconds = 600f;
    [Tooltip("Percent faster thirst after a salty dish (12 g of salt a kilo and up; all of it at 25).")]
    [Range(0f, 200f)] public float saltyThirst = 30f;
    [Min(0f)] public float saltySeconds = 600f;

    [Header("The seasonings' virtues")]
    [Tooltip("Body heat points a warming dish gives over the time (fire pepper, ginger, dragontongue, emberroot).")]
    [Range(0f, 50f)] public float warmingHeat = 12f;
    [Tooltip("Body heat points a cooling dish takes away over the time (frostmint).")]
    [Range(0f, 50f)] public float coolingHeat = 12f;
    [Tooltip("Sanity points a calming dish gives over the time (chamomile, lavender).")]
    [Range(0f, 100f)] public float calmingSanity = 15f;
    [Tooltip("Percent more mana from every gain while it lasts (silverleaf, moonbloom).")]
    [Range(0f, 200f)] public float manaGain = 25f;
    [Tooltip("Seconds a seasoning's virtue lasts.")]
    [Min(0f)] public float virtueSeconds = 600f;

    [Header("A full meal")]
    [Tooltip("Eating a main course, a staple, a soup and a sweet, each while the others still run, makes a full meal: this many " +
             "sanity points over its time...")]
    [Range(0f, 100f)] public float feastSanity = 15f;
    [Tooltip("...and this many percent more health from every gain.")]
    [Range(0f, 200f)] public float feastHealthGain = 10f;
    [Min(0f)] public float feastSeconds = 900f;
}

/// <summary>
/// The meal: which course a dish is, what its taste and seasonings did, and the effects of eating it. Why each effect exists
/// (the sizes are tuning values, <see cref="CraftMealSettings"/>):
/// <list type="bullet">
/// <item>A main course keeps you full longer and helps you mend: protein is the most satiating of the nutrients and fat slows
/// the stomach's emptying (Paddon-Jones et al. 2008, Am J Clin Nutr 87:1558S); protein is what tissue is rebuilt from.</item>
/// <item>A staple gives stamina: starch refills the glycogen muscles work on (the basis of the sports guidelines on
/// carbohydrate, e.g. Burke et al. 2011, J Sports Sci 29:S17).</item>
/// <item>A soup warms: a 0.4 kg bowl at 60 °C brings about 40 kJ of heat (0.4 kg × 4.18 kJ/(kg·K) × 23 K) into a body at 37 °C,
/// and slakes thirst with its water.</item>
/// <item>A sweet comforts, and a delicious dish lifts the mood; the same dish again soon does not (sensory-specific satiety:
/// Rolls et al. 1981, Physiol Behav 27:137).</item>
/// <item>A salty dish makes you thirsty: salt raises the blood's osmolality, which is what thirst answers.</item>
/// <item>Fire pepper and ginger feel warming (capsaicin and gingerol act on the heat receptor TRPV1), mint cooling (menthol acts on
/// the cold receptor TRPM8): the game turns the feeling into body heat. Chamomile and lavender are the calming herbs of folk
/// medicine (the trials show modest effects); silverleaf and moonbloom are the world's own mana herbs.</item>
/// </list>
/// </summary>
public static class CraftMeal
{
    public const string MainName = "Main course", StapleName = "Staple", SoupName = "Soup", SweetName = "Sweet";
    public const string DelightPrefix = "Delicious", SaltyName = "Salty";
    public const string WarmingName = "Warming", CoolingName = "Cooling", CalmingName = "Calming", ManaName = "Mana";
    public const string FeastName = "Full meal";
    /// <summary>A bowl, kg: a soup's portion is measured by it (its heat is in its weight).</summary>
    public const double Bowl = 0.4;
    /// <summary>The shortest share of the time a small portion's effects last.</summary>
    public const double LeastPortion = 0.25;
    /// <summary>The taster's score where delight begins (well seasoned), and where it is whole (tuning values).</summary>
    public const double DelightFrom = 0.6, DelightFull = 0.9;
    /// <summary>Salt as eaten where a dish starts to make you thirsty, and where it does most, g/kg (12 is the top of "well seasoned").</summary>
    public const double SaltyFrom = 12, SaltyFull = 25;
    /// <summary>The most delights of different dishes that run at once (a varied meal is a pleasure; ten plates are not ten pleasures).</summary>
    public const int MostDelights = 3;

    private static readonly CraftMealSettings defaults = new CraftMealSettings();

    // ------------------------------------------------------------------ what a dish is
    /// <summary>The course of a piece of <paramref name="kind"/> served on its own (a sweet one - fruit, or anything honeyed - is a sweet).</summary>
    public static CraftCourse CourseOfPiece(CraftFoodKind kind, bool sweet)
    {
        switch (kind)
        {
            case CraftFoodKind.Meat:
            case CraftFoodKind.Organ:
            case CraftFoodKind.Sausage:
            case CraftFoodKind.Blood:
            case CraftFoodKind.Fat:
            case CraftFoodKind.Egg:
                return CraftCourse.Main;
            case CraftFoodKind.Bone:
                return CraftCourse.None;
            default:
                return sweet ? CraftCourse.Sweet : CraftCourse.Staple;
        }
    }

    /// <summary>
    /// The course of a bowl from a pot: a soup or broth is its own course, porridge a staple; a stew is a main course when a quarter
    /// of what is in it is flesh, a sweet when it is sweet with little flesh, otherwise a staple.
    /// </summary>
    public static CraftCourse CourseOfPot(CraftDishForm form, double fleshShare, bool sweet)
    {
        switch (form)
        {
            case CraftDishForm.Soup:
            case CraftDishForm.Broth:
                return CraftCourse.Soup;
            case CraftDishForm.Porridge:
                return CraftCourse.Staple;
            case CraftDishForm.Stew:
                return fleshShare >= 0.25 ? CraftCourse.Main : sweet ? CraftCourse.Sweet : CraftCourse.Staple;
            case CraftDishForm.Cheese:
                return CraftCourse.Main;
            default:
                return CraftCourse.None;
        }
    }

    /// <summary>How warming a mouthful is, 0 - 1: the heat of what burns (it does not boil off) with the scent of the warming spices.</summary>
    public static double Warming(CraftTasteSample s) => CraftCooking.Smooth(0.15, 1.5, s.warming);
    /// <summary>How cooling, calming, rich in mana a mouthful is, 0 - 1 (by the scent of those seasonings: it fades in long heat).</summary>
    public static double Cooling(CraftTasteSample s) => CraftCooking.Smooth(0.1, 1.0, s.cooling);
    public static double Calming(CraftTasteSample s) => CraftCooking.Smooth(0.1, 0.8, s.calming);
    public static double Mana(CraftTasteSample s) => CraftCooking.Smooth(0.05, 0.6, s.mana);
    /// <summary>How thirsty a dish of <paramref name="salt"/> g/kg makes you, 0 - 1.</summary>
    public static double Salty(double salt) => CraftCooking.Smooth(SaltyFrom, SaltyFull, salt);
    /// <summary>How much a dish of taste <paramref name="taste"/> delights, 0 - 1.</summary>
    public static double Delight(double taste) => CraftCooking.Smooth(DelightFrom, DelightFull, taste);

    /// <summary>Records on <paramref name="d"/> what it is as a meal: its course and what the taster found (taste, salt, virtues).</summary>
    public static void Mark(CraftDish d, CraftCourse course, CraftTasteVerdict taste)
    {
        if (d == null) return;
        d.course = course;
        if (taste == null) return;
        CraftTasteSample s = taste.sample;
        d.taste = (float)CraftCooking.Clamp01(taste.score);
        d.salty = (float)Salty(s.sweet ? 0 : s.salt);
        d.warming = (float)Warming(s);
        d.cooling = (float)Cooling(s);
        d.calming = (float)Calming(s);
        d.mana = (float)Mana(s);
    }

    // ------------------------------------------------------------------ what eating it does
    /// <summary>How much of the time a serving's effects last: its food against a full meal's (a soup: its weight against a bowl's).</summary>
    public static double Portion(CraftDish d, CraftMealSettings s)
    {
        if (d == null) return 0;
        s = s ?? defaults;
        double share = d.course == CraftCourse.Soup ? d.weight / Bowl : d.food / Math.Max(1f, s.mealFood);
        return Math.Max(LeastPortion, Math.Min(1.0, double.IsNaN(share) ? 0 : share));
    }

    /// <summary>
    /// The effects of eating one serving of <paramref name="d"/> (none with the settings off, for a dish of no course - rendered
    /// fat, a raw sausage - or one made before dishes had courses). A smaller portion's effects last less, and its sanity and body
    /// heat are less too (at the same pace); each copy's quality scales the amounts when it is eaten.
    /// </summary>
    public static List<CraftMealEffect> Effects(CraftDish d, CraftMealSettings s = null)
    {
        var list = new List<CraftMealEffect>();
        s = s ?? defaults;
        if (d == null || !s.enabled || d.course == CraftCourse.None || d.method == CraftDishMethod.Fresh)
            return list;
        double portion = Portion(d, s);
        switch (d.course)
        {
            case CraftCourse.Main:
                Add(list, CraftMealStat.HealthGain, MainName, s.mainHealthGain, s.mainSeconds, portion);
                Add(list, CraftMealStat.HungerDrain, MainName, -s.mainSatiety, s.mainSeconds, portion);
                break;
            case CraftCourse.Staple:
                Add(list, CraftMealStat.StaminaGain, StapleName, s.stapleStaminaGain, s.stapleSeconds, portion);
                break;
            case CraftCourse.Soup:
                Add(list, CraftMealStat.BodyHeat, SoupName, s.soupWarmth, s.soupSeconds, portion);
                break;
            case CraftCourse.Sweet:
                Add(list, CraftMealStat.Sanity, SweetName, s.sweetSanity, s.sweetSeconds, portion);
                break;
        }
        double delight = Delight(d.taste);
        if (delight > 0)
            Add(list, CraftMealStat.Sanity, DelightName(d.name), s.deliciousSanity * delight, s.deliciousSeconds, portion);
        if (d.salty > 0)
            Add(list, CraftMealStat.ThirstDrain, SaltyName, s.saltyThirst * d.salty, s.saltySeconds, portion);
        double virtue = s.virtueSeconds;
        if (d.warming > 0) Add(list, CraftMealStat.BodyHeat, WarmingName, s.warmingHeat * d.warming, virtue, portion);
        if (d.cooling > 0) Add(list, CraftMealStat.BodyHeat, CoolingName, -s.coolingHeat * d.cooling, virtue, portion);
        if (d.calming > 0) Add(list, CraftMealStat.Sanity, CalmingName, s.calmingSanity * d.calming, virtue, portion);
        if (d.mana > 0) Add(list, CraftMealStat.ManaGain, ManaName, s.manaGain * d.mana, virtue, portion);
        return list;
    }

    /// <summary>The effects of a full meal (<see cref="IsFullMeal"/>).</summary>
    public static List<CraftMealEffect> FeastEffects(CraftMealSettings s = null)
    {
        var list = new List<CraftMealEffect>();
        s = s ?? defaults;
        if (!s.enabled) return list;
        Add(list, CraftMealStat.Sanity, FeastName, s.feastSanity, s.feastSeconds);
        Add(list, CraftMealStat.HealthGain, FeastName, s.feastHealthGain, s.feastSeconds);
        return list;
    }

    /// <summary>The four courses all still run: a main course, a staple, a soup and a sweet (by the names of the running effects).</summary>
    public static bool IsFullMeal(ICollection<string> running)
    {
        return running != null && running.Contains(MainName) && running.Contains(StapleName) && running.Contains(SoupName) && running.Contains(SweetName);
    }

    /// <summary>The name of a dish's delight: the same dish again while it runs gives none.</summary>
    public static string DelightName(string dish) => DelightPrefix + " (" + (dish ?? "").Trim() + ")";

    /// <summary>
    /// May a dish's delight <paramref name="name"/> start, with <paramref name="running"/> the delights running (oldest first)? Not
    /// while the same dish's still runs - the second plate never tastes like the first. Otherwise yes, and <paramref name="drop"/>
    /// gets the oldest to end so that no more than <see cref="MostDelights"/> run.
    /// </summary>
    public static bool MayDelight(IList<string> running, string name, List<string> drop)
    {
        drop?.Clear();
        if (!IsDelight(name)) return false;
        int count = 0;
        if (running != null)
            foreach (string r in running)
            {
                if (r == name) { drop?.Clear(); return false; }
                if (IsDelight(r)) count++;
            }
        if (running != null && drop != null)
            foreach (string r in running)
            {
                if (count < MostDelights) break;
                if (!IsDelight(r) || drop.Contains(r)) continue;
                drop.Add(r);
                count--;
            }
        return true;
    }

    /// <summary>Is <paramref name="effectName"/> a dish's delight?</summary>
    public static bool IsDelight(string effectName) =>
        effectName != null && effectName.StartsWith(DelightPrefix + " (", StringComparison.Ordinal) && effectName.EndsWith(")", StringComparison.Ordinal);

    /// <summary>"Main course", "Staple"... (empty for none).</summary>
    public static string CourseWord(CraftCourse c)
    {
        switch (c)
        {
            case CraftCourse.Main: return "main course";
            case CraftCourse.Staple: return "staple";
            case CraftCourse.Soup: return "soup";
            case CraftCourse.Sweet: return "sweet";
            default: return "";
        }
    }

    /// <summary>The tooltip line of <paramref name="e"/>: "Main course: +15% health gains for 15 min".</summary>
    public static string Describe(CraftMealEffect e)
    {
        if (e == null) return "";
        string who = IsDelight(e.name) ? DelightPrefix : e.name;
        string a = Number(Math.Abs(e.amount));
        string time = Time(e.seconds);
        string sign = e.amount < 0 ? "-" : "+";
        switch (e.stat)
        {
            case CraftMealStat.HealthGain: return $"{who}: {sign}{a}% health gains for {time}";
            case CraftMealStat.StaminaGain: return $"{who}: {sign}{a}% stamina gains for {time}";
            case CraftMealStat.ManaGain: return $"{who}: {sign}{a}% mana gains for {time}";
            case CraftMealStat.Sanity: return $"{who}: {sign}{a} sanity over {time}";
            case CraftMealStat.BodyHeat: return $"{who}: {sign}{a} body heat over {time}";
            case CraftMealStat.HungerDrain: return $"{who}: hunger {a}% {(e.amount < 0 ? "slower" : "faster")} for {time}";
            case CraftMealStat.ThirstDrain: return $"{who}: thirst {a}% {(e.amount < 0 ? "slower" : "faster")} for {time}";
            default: return who;
        }
    }

    private static void Add(List<CraftMealEffect> list, CraftMealStat stat, string name, double amount, double seconds, double portion = 1)
    {
        // points come at the full pace for the portion's share of the time: a smaller portion gives fewer
        if (stat == CraftMealStat.Sanity || stat == CraftMealStat.BodyHeat) amount *= portion;
        seconds *= portion;
        if (!(Math.Abs(amount) >= 0.05) || !(seconds >= 1)) return;
        list.Add(new CraftMealEffect { stat = stat, name = name, amount = (float)Math.Round(amount, 1), seconds = (float)Math.Round(seconds) });
    }

    private static string Number(double v) => v.ToString(v >= 10 ? "0" : "0.#", CultureInfo.InvariantCulture);

    /// <summary>"45 s", "10 min", "1.5 h".</summary>
    public static string Time(double seconds)
    {
        if (!(seconds > 0)) return "0 s";
        if (seconds < 90) return $"{Math.Round(seconds):0} s";
        double min = seconds / 60;
        if (min < 90) return $"{Math.Round(min):0} min";
        return (min / 60).ToString("0.#", CultureInfo.InvariantCulture) + " h";
    }
}
