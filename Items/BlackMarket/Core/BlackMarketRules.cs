using System;

/// <summary>
/// The numbers of the Black Market and what they mean: price classes, how a price stands, what a piece fetches. The settings
/// (<see cref="BlackMarketSettings"/>) fill in what a project may choose; the rest are the constants here.
/// <para>A price follows what loot ASKED for lately against what players SOLD lately. It is as usual while they sell half of what is asked
/// for; it climbs while they sell less, and falls while they sell more. Both are forgotten in time, so a price that nobody touches comes
/// back to what is usual - but it stays low while pieces of that kind lie in the dealer's store.</para>
/// </summary>
public class BlackMarketRules
{
    /// <summary>What the dealer usually pays for the work in a piece: this part of its worth.</summary>
    public double pays = 0.6;
    /// <summary>How strongly a price answers (0 = never).</summary>
    public double pace = 0.4;
    /// <summary>Hours until a piece he bought can turn up in the loot.</summary>
    public double delivery = 2d / 60d;
    /// <summary>He pays from a purse: what is in it at first, what comes in each hour, and the most that lies in it.</summary>
    public bool limitedPurse;
    public double purseStart = 2000, pursePerHour = 300, purseMost = 10000;

    /// <summary>For what a piece is made of he pays what a merchant does, whatever is wanted: else one could melt gold into a pommel and sell it dearer than it was bought.</summary>
    public const double PaysForMaterial = 0.4;
    /// <summary>Hours of play until about two thirds of what was asked and sold are forgotten.</summary>
    public const double Memory = 12;
    /// <summary>A price is as usual while players bring this part of what loot asks for.</summary>
    public const double Share = 0.5;
    /// <summary>So many asked and sold ones are always reckoned with: a single one does not turn a price over.</summary>
    public const double Calm = 3;
    /// <summary>The price at its lowest and at its highest, against the usual one.</summary>
    public const double Lowest = 0.5, Highest = 1.65;
    /// <summary>So many of each he takes before anybody has asked for one.</summary>
    public const int Reserve = 2;
    /// <summary>The most of one kind in one price class, and of everything together.</summary>
    public const int MostOfOne = 25, MostStock = 300;
    /// <summary>So many hours after loot last asked for something it still counts as wanted (when it stands in none of the project's tables).</summary>
    public const double StillAsked = 100;
    /// <summary>With Only Players the game still makes a thing itself until players have sold so many of its kind and class: chests are handed over, not emptied.</summary>
    public const int HandedOver = 3;
    /// <summary>And of the worth of everything loot asked for and did not find, this part goes into a limited purse: a full server fills it faster than one player.</summary>
    public const double PurseFromMissed = 0.4;

    // ------------------------------------------------------------------ price classes

    /// <summary>Things are wanted and paid in price classes, each three times as dear as the one before (10, 30, 90, 270...): a cheap sword and a dear one are different goods.</summary>
    private const double First = 10, Step = 3;
    public const int HighestGrade = 16;

    /// <summary>The price class of something worth so much (0 = worth less than 10).</summary>
    public static int GradeOf(double worth)
    {
        int g = 0;
        while (g < HighestGrade && worth >= To(g))
            g++;
        return g;
    }

    /// <summary>What a price class begins with...</summary>
    public static double From(int grade) => grade <= 0 ? 0d : First * Math.Pow(Step, grade - 1);

    /// <summary>...and what the next one begins with.</summary>
    public static double To(int grade) => First * Math.Pow(Step, Math.Max(0, grade));

    // ------------------------------------------------------------------ prices

    /// <summary>How a price stands (1 = as usual) when so many were asked for and sold lately and so many lie in store.</summary>
    public double Level(double asked, double sold, int inStore)
    {
        double level = Math.Pow((Share * Math.Max(0d, asked) + Calm) / (Math.Max(Math.Max(0d, sold), inStore) + Calm), Math.Max(0d, pace));
        return Math.Max(Lowest, Math.Min(Highest, level));
    }

    /// <summary>So many more can be sold until the price is as usual again (0 = it is, or it is below).</summary>
    public static int Wanted(double asked, double sold, int inStore) => (int)Math.Max(0d, Math.Ceiling(Share * asked - Math.Max(sold, inStore) - 0.05));

    /// <summary>So many of one kind and price class he lets lie about: a few, and twice what players are to bring of it.</summary>
    public static int Room(double asked) => (int)Math.Min(MostOfOne, Reserve + Math.Floor(2d * Share * Math.Max(0d, asked)));

    /// <summary>
    /// What he pays for a piece bought for a price class: for the work by how the price stands (never more than it is worth), for the material
    /// always the same. A dearer piece than the class holds is paid as the dearest of the class.
    /// </summary>
    public int Pay(in BlackMarketPiece piece, int grade, double level)
    {
        double worth = Math.Max(0d, piece.worth), work = Math.Max(0d, Math.Min(piece.work, worth));
        double pay = work * Math.Min(1d, pays * level) + (worth - work) * Math.Min(PaysForMaterial, pays);
        if (worth > To(grade))
            pay *= To(grade) / worth;
        pay *= Math.Max(0d, Math.Min(1d, piece.condition));
        return (int)Math.Max(1d, Math.Min(int.MaxValue, Math.Round(pay)));
    }
}
