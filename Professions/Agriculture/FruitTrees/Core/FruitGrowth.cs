using System;
using UnityEngine;

/// <summary>A part of a fruit's life on its spot of the tree.</summary>
public enum FruitStage : byte
{
    /// <summary>Nothing there: picked, gone, or not its season.</summary>
    Empty,
    /// <summary>A bud, a flower, a wilting flower.</summary>
    Flower,
    /// <summary>A small green fruit, growing.</summary>
    Green,
    Colouring,
    Ripe,
    Overripe,
    /// <summary>On the ground under the tree, rotting.</summary>
    Fallen,
}

/// <summary>What was done to the fruit of a spot.</summary>
public enum FruitDeed : byte
{
    /// <summary>Taken by a hand (off the tree or off the ground): the spot is empty and starts afresh.</summary>
    Picked,
    /// <summary>Shaken off: it lies under the tree.</summary>
    Shaken,
}

/// <summary>What was last done to one spot, and when (farm time, game hours). A spot without a mark lives its own life.</summary>
public struct FruitMark
{
    public int Spot;
    public FruitDeed Deed;
    public double At;
    /// <summary>How ripe the fruit was then (0-1): what lies on the ground goes on from there.</summary>
    public float Ripeness;

    public FruitMark(int spot, FruitDeed deed, double at, float ripeness = 0f)
    {
        Spot = spot;
        Deed = deed;
        At = at;
        Ripeness = ripeness;
    }
}

/// <summary>How the fruit of one spot is now.</summary>
public struct SpotState
{
    public FruitStage Stage;
    /// <summary>0-1 through the stage.</summary>
    public float Progress;
    /// <summary>How big it is (1 = full-grown); a flower: how far open.</summary>
    public float Growth;
    /// <summary>How ripe, on the scale of <see cref="FruitLook.Ripeness"/>.</summary>
    public float Ripeness;

    /// <summary>Can a hand take it: coloured (or nearly), and not rotten yet?</summary>
    public bool CanBePicked => (Stage == FruitStage.Colouring || Stage == FruitStage.Ripe || Stage == FruitStage.Overripe || Stage == FruitStage.Fallen) &&
        Ripeness >= FruitGrowth.PickableFrom && Ripeness <= FruitGrowth.PickableUntil;

    /// <summary>Does it hang on the tree, a fruit already?</summary>
    public bool Hangs => Stage >= FruitStage.Green && Stage <= FruitStage.Overripe;

    /// <summary>How the tree draws it; <paramref name="ground"/>: where it lies when it has fallen (in the tree's space).</summary>
    public FruitLook Look(Vector3 ground)
    {
        switch (Stage)
        {
            case FruitStage.Empty: return FruitLook.Nothing;
            case FruitStage.Flower: return new FruitLook(FruitShow.Flower, Growth, Ripeness);
            case FruitStage.Fallen: return new FruitLook(FruitShow.Fallen, Growth, Ripeness, ground);
            default: return new FruitLook(FruitShow.Fruit, Growth, Ripeness);
        }
    }
}

/// <summary>What of the rules is the same for every tree: the pace, the seasons, the calendar.</summary>
public struct FruitRules
{
    /// <summary>How fast everything grows (2 = twice as fast).</summary>
    public float Speed;
    /// <summary>Trees blossom, bear and shed their leaves with the farm's calendar; else they bear the whole year round.</summary>
    public bool Seasons;
    public int DaysPerSeason;
    /// <summary>The season of the first day.</summary>
    public Season StartSeason;

    public static FruitRules Default => new FruitRules { Speed = 1f, Seasons = false, DaysPerSeason = 12, StartSeason = Season.Spring };

    /// <summary>Seasons since the first day of the first spring (0 = that day, 4 = a year later) at a farm time.</summary>
    public double SeasonsAt(double hours) => Math.Max(0.0, hours) / 24.0 / Math.Max(1, DaysPerSeason) + (int)StartSeason;
}

/// <summary>
/// The life of the fruit: what hangs on each spot of a tree at any time. It is worked out, not kept: from the tree's number,
/// the spot, the farm clock, and - only for the spots somebody touched - what was done there and when. So a world full of fruit
/// trees costs nothing while nobody is near, needs no saving and no network traffic, and is the same on every machine; a
/// picked spot is empty, flowers again, and bears again.
/// <code>
/// SpotState now = FruitGrowth.At(crop, rules, treeNumber, spot, FarmClock.Now, mark);
/// </code>
/// </summary>
public static class FruitGrowth
{
    /// <summary>Between these it can be picked (see <see cref="SpotState.CanBePicked"/>).</summary>
    public const float PickableFrom = 0.66f, PickableUntil = 0.955f;
    /// <summary>Between these it is ripe: below, not quite yet; above, overripe.</summary>
    public const float RipeFrom = 0.74f, RipeTo = 0.87f;
    // The ripeness each stage runs through, as the fruit's colours do (see FruitLook.Ripeness).
    private const float SetAt = 0f, GreenUntil = 0.52f, ColouredAt = RipeFrom, RipeUntil = RipeTo, OverripeUntil = 0.94f;

    /// <summary>A lasting random number (0-1) of a tree's spot.</summary>
    public static float Chance(int tree, int spot, int what) => (TreeRandom.Hash(tree, spot, what) & 0xFFFFFF) / 16777216f;

    /// <summary>How a spot's fruit is at a farm time (game hours); <paramref name="mark"/>: what was last done to it (null: nothing).</summary>
    public static SpotState At(FruitCrop crop, in FruitRules rules, int tree, int spot, double now, FruitMark? mark = null)
    {
        float speed = Mathf.Max(0.001f, rules.Speed);
        // Every spot has a pace of its own: a tree's fruit do not ripen all at once.
        double day = 24.0 / speed * (0.88f + 0.24f * Chance(tree, spot, 701));
        if (rules.Seasons && !crop.allYear)
            return InSeason(crop, rules, tree, spot, now, mark, day);

        double life = crop.LifeDays * day, since;
        if (mark.HasValue && mark.Value.At <= now)
        {
            since = now - mark.Value.At;
            if (mark.Value.Deed == FruitDeed.Shaken)
            {
                double lies = crop.lyingDays * day;
                if (since < lies)
                    return Lying((float)(since / lies), mark.Value.Ripeness, 1f);
                since -= lies;
            }
        }
        else
            // Untouched: somewhere in a life that began before the world did.
            since = now + Chance(tree, spot, 702) * life;
        since -= Math.Floor(since / life) * life;
        return After(crop, since / day);
    }

    /// <summary>
    /// With the seasons: one crop a year, its flowers, its green fruit and its ripe ones each in their time. A spot picked early
    /// may bear once more, if its crop does.
    /// </summary>
    private static SpotState InSeason(FruitCrop crop, in FruitRules rules, int tree, int spot, double now, FruitMark? mark, double day)
    {
        double season = 24.0 * Math.Max(1, rules.DaysPerSeason), at = rules.SeasonsAt(now);
        double early = (Chance(tree, spot, 703) - 0.5f) * 0.3f;
        // This year's fruit, or last year's that still hang (oranges ripen through the winter).
        for (int year = (int)Math.Floor(at / 4.0); year >= 0 && year >= (int)Math.Floor(at / 4.0) - 1; year--)
        {
            double bloom = year * 4.0 + crop.blossoms + early, from = year * 4.0 + crop.ripeFrom + early, until = year * 4.0 + crop.ripeUntil + early * 0.5;
            double gone = until + (crop.falls ? 0.25 : 0.1);
            if (at < bloom || at >= gone)
                continue;
            if (mark.HasValue && rules.SeasonsAt(mark.Value.At) >= bloom && mark.Value.At <= now)
            {
                double since = now - mark.Value.At;
                if (mark.Value.Deed == FruitDeed.Shaken)
                {
                    double lies = crop.lyingDays * day;
                    if (since < lies)
                        return Lying((float)(since / lies), mark.Value.Ripeness, 1f);
                    since -= lies;
                }
                // Once more, if it would be ripe in time - and only once at a time: it is gone with the others.
                bool again = crop.bearsAgain && rules.SeasonsAt(mark.Value.At) + crop.RegrowDays * day / season < until;
                return again ? After(crop, Math.Min(since / day, crop.LifeDays - 0.0001)) : default;
            }
            double flower = Math.Min(0.35, (from - bloom) * 0.3), colouring = Math.Min(0.25, (from - bloom) * 0.25);
            if (at < bloom + flower)
                return Flowering((float)((at - bloom) / flower));
            if (at < from - colouring)
                return Greening((float)((at - bloom - flower) / (from - colouring - bloom - flower)));
            if (at < from)
                return ColouringUp((float)((at - from + colouring) / colouring));
            double over = Math.Min(0.15, (until - from) * 0.2);
            if (at < until - over)
                return Ripened((float)((at - from) / (until - over - from)));
            if (at < until)
                return Overripening((float)((at - until + over) / over));
            return crop.falls ? Lying((float)((at - until) / (gone - until)), OverripeUntil, 1f) : default;
        }
        return default;
    }

    /// <summary>How a fruit is some days after its spot was empty.</summary>
    private static SpotState After(FruitCrop crop, double days)
    {
        days -= crop.restDays;
        if (days < 0.0)
            return default;
        if (days < crop.flowerDays)
            return Flowering((float)(days / crop.flowerDays));
        days -= crop.flowerDays;
        if (days < crop.greenDays)
            return Greening((float)(days / crop.greenDays));
        days -= crop.greenDays;
        if (days < crop.colouringDays)
            return ColouringUp((float)(days / crop.colouringDays));
        days -= crop.colouringDays;
        if (days < crop.ripeDays)
            return Ripened((float)(days / crop.ripeDays));
        days -= crop.ripeDays;
        if (days < crop.overripeDays)
            return Overripening((float)(days / crop.overripeDays));
        days -= crop.overripeDays;
        return crop.falls && days < crop.lyingDays ? Lying((float)(days / crop.lyingDays), OverripeUntil, 1f) : default;
    }

    // A flower: a bud that opens, stands open, wilts (its ripeness: 0 a bud, 0.5 open, 1 wilted).
    private static SpotState Flowering(float p) => new SpotState
    {
        Stage = FruitStage.Flower, Progress = p, Growth = Mathf.SmoothStep(0f, 1f, p / 0.35f),
        Ripeness = p < 0.35f ? Mathf.Lerp(0f, 0.4f, p / 0.35f) : p < 0.75f ? Mathf.Lerp(0.4f, 0.65f, (p - 0.35f) / 0.4f) : Mathf.Lerp(0.65f, 1f, (p - 0.75f) / 0.25f),
    };

    private static SpotState Greening(float p) => new SpotState
        { Stage = FruitStage.Green, Progress = p, Growth = Mathf.Lerp(0.16f, 0.94f, 1f - (1f - p) * (1f - p)), Ripeness = Mathf.Lerp(SetAt, GreenUntil, p) };

    private static SpotState ColouringUp(float p) => new SpotState { Stage = FruitStage.Colouring, Progress = p, Growth = Mathf.Lerp(0.94f, 1f, p), Ripeness = Mathf.Lerp(GreenUntil, ColouredAt, p) };

    private static SpotState Ripened(float p) => new SpotState { Stage = FruitStage.Ripe, Progress = p, Growth = 1f, Ripeness = Mathf.Lerp(ColouredAt, RipeUntil, p) };

    private static SpotState Overripening(float p) => new SpotState { Stage = FruitStage.Overripe, Progress = p, Growth = 1f, Ripeness = Mathf.Lerp(RipeUntil, OverripeUntil, p) };

    private static SpotState Lying(float p, float from, float growth) => new SpotState { Stage = FruitStage.Fallen, Progress = p, Growth = growth, Ripeness = Mathf.Lerp(Mathf.Clamp(from, 0.6f, OverripeUntil), 1f, p) };

    // ------------------------------------------------------------------ what a hand gets

    /// <summary>
    /// How good a picked fruit is (0-1): best when it is ripe, less when it is still colouring or already overripe, bruised when it
    /// has lain on the ground; and no two are the same.
    /// </summary>
    public static float Quality(in SpotState fruit, int tree, int spot, double now)
    {
        float r = fruit.Ripeness, own = Chance(tree, spot, 704 + (int)(Math.Floor(now / 24.0) % 1000.0));
        float ripe = r < ColouredAt ? Mathf.Lerp(0.42f, 0.8f, Mathf.InverseLerp(PickableFrom, ColouredAt, r))
            : r <= RipeUntil ? 1f - 0.2f * Mathf.Abs(Mathf.InverseLerp(ColouredAt, RipeUntil, r) * 2f - 0.9f)
            : Mathf.Lerp(0.72f, 0.25f, Mathf.InverseLerp(RipeUntil, PickableUntil, r));
        float q = ripe * Mathf.Lerp(0.8f, 1f, own);
        return Mathf.Clamp01(fruit.Stage == FruitStage.Fallen ? q * 0.8f : q);
    }

    /// <summary>The farm's word for how ripe it is (kept with every piece of produce).</summary>
    public static ProduceStage ProduceStageOf(in SpotState fruit) =>
        fruit.Ripeness < ColouredAt ? ProduceStage.Mature : fruit.Ripeness <= RipeUntil ? ProduceStage.Ripe : ProduceStage.Overripe;

    /// <summary>How many pieces a hand takes from a spot.</summary>
    public static int Pieces(FruitCrop crop, int tree, int spot, double now)
    {
        int least = Mathf.Max(1, crop.piecesMin), most = Mathf.Max(least, crop.piecesMax);
        return Mathf.Min(most, least + (int)(Chance(tree, spot, 705 + (int)(Math.Floor(now / 24.0) % 1000.0)) * (most - least + 1)));
    }

    /// <summary>
    /// How long (game hours) a mark matters: after that its spot has borne again and lives on as if nobody had touched it. A mark
    /// this old may be forgotten while nobody is looking.
    /// </summary>
    public static double MattersFor(FruitCrop crop, in FruitRules rules)
    {
        double days = (crop.RegrowDays + (crop.falls ? crop.lyingDays : 0f)) * 1.15 / Math.Max(0.001f, rules.Speed);
        // (With the seasons: a year, and as much as one tree may be behind another.)
        return 24.0 * (rules.Seasons && !crop.allYear ? Math.Max(days, 4.5 * Math.Max(1, rules.DaysPerSeason)) : days);
    }

    /// <summary>
    /// In how many game hours a spot has fruit to pick (0: now; infinity: not within its next crop, or the next year and a half
    /// with the seasons).
    /// </summary>
    public static double RipeIn(FruitCrop crop, in FruitRules rules, int tree, int spot, double now, FruitMark? mark = null)
    {
        if (At(crop, rules, tree, spot, now, mark).CanBePicked)
            return 0.0;
        bool seasons = rules.Seasons && !crop.allYear;
        double day = 24.0 / Mathf.Max(0.001f, rules.Speed);
        // (A step is short against the time it hangs ripe: that is never jumped over.)
        double step = seasons ? Math.Max(1, rules.DaysPerSeason) : day * 0.08, limit = seasons ? 24.0 * 6.0 * Math.Max(1, rules.DaysPerSeason) : crop.LifeDays * 1.3 * day;
        for (double ahead = step; ahead <= limit; ahead += step)
        {
            if (!At(crop, rules, tree, spot, now + ahead, mark).CanBePicked)
                continue;
            double not = ahead - step, yes = ahead;
            for (int i = 0; i < 6; i++)
            {
                double middle = (not + yes) * 0.5;
                if (At(crop, rules, tree, spot, now + middle, mark).CanBePicked)
                    yes = middle;
                else
                    not = middle;
            }
            return yes;
        }
        return double.PositiveInfinity;
    }

    // ------------------------------------------------------------------ the tree's leaves

    /// <summary>
    /// What a tree wears at a farm time, of the foliages it <paramref name="has"/>: always green when the trees do not follow
    /// the seasons (or it is an evergreen); else blossom, green, autumn colours, bare branches, and snow on them.
    /// </summary>
    public static TreeFoliage Wears(FruitCrop crop, in FruitRules rules, int tree, double now, Func<TreeFoliage, bool> has, bool snow)
    {
        if (!rules.Seasons || has == null)
            return TreeFoliage.Green;
        // (Not every tree on the same day.)
        double at = rules.SeasonsAt(now) + (Chance(tree, 0, 706) - 0.5f) * 0.16f;
        double y = at - Math.Floor(at / 4.0) * 4.0;
        bool sheds = has(TreeFoliage.Bare);
        if (!sheds)
            return snow && y > 3.12 && y < 3.88 && has(TreeFoliage.Snowy) ? TreeFoliage.Snowy : TreeFoliage.Green;
        if (y >= 3.08 && y < 3.88)
            return snow && has(TreeFoliage.Winter) ? TreeFoliage.Winter : TreeFoliage.Bare;
        if (y >= 2.86 || y < Math.Min(0.12, crop.blossoms - 0.1))
            return TreeFoliage.Bare;
        if (y >= 2.3 && has(TreeFoliage.Autumn))
            return TreeFoliage.Autumn;
        if (has(TreeFoliage.Blossom) && y >= crop.blossoms - 0.1 && y < crop.blossoms + 0.38)
            return TreeFoliage.Blossom;
        return TreeFoliage.Green;
    }
}
