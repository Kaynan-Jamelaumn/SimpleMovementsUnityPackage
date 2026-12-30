using System;
using System.Collections.Generic;

/// <summary>
/// How fresh a piece has to be, and what that does to it: the share of its quality that freshness takes (a piece at the very
/// end of its shelf life keeps 1 - <see cref="weight"/> of its quality) and where "starting to turn" and "spoiled" begin.
/// The Harvest Database hands its settings' numbers to <see cref="HarvestItemCode.Rules"/>, so every reader of a piece's value
/// sees the same ones.
/// </summary>
public struct HarvestFreshnessRules
{
    /// <summary>How much freshness counts: quality × (1 - this + this × freshness).</summary>
    public double weight;
    /// <summary>Freshness below which a piece is "starting to turn".</summary>
    public double spoilingBelow;
    /// <summary>Freshness at or below which a piece is spoiled.</summary>
    public double spoiledAtOrBelow;

    /// <summary>The rules a Harvest Settings asset starts with.</summary>
    public static HarvestFreshnessRules Default => new HarvestFreshnessRules { weight = 0.75, spoilingBelow = 0.45, spoiledAtOrBelow = 0.05 };

    /// <summary>What a piece of <paramref name="freshness"/> (0-1) keeps of its quality.</summary>
    public double FreshFactor(double freshness) => 1.0 - weight * (1.0 - HarvestMath.Clamp01(freshness));

    /// <summary>The time marks (starting to turn, spoiled) of a piece of <paramref name="freshness"/>.</summary>
    public HarvestMarks TimeMarks(double freshness)
    {
        if (freshness <= spoiledAtOrBelow) return HarvestMarks.Spoiled;
        return freshness < spoilingBelow ? HarvestMarks.Spoiling : HarvestMarks.None;
    }

    /// <summary>Is a piece of <paramref name="freshness"/> past usefulness (spoiled)?</summary>
    public bool IsSpoiled(double freshness) => freshness <= spoiledAtOrBelow;
}

/// <summary>
/// The value each harvested piece keeps in its copy of the item (the inventory item's durability list, one value per
/// piece, like a potion's strength): its quality and its marks - and, for a piece that spoils, how fresh it still is. It
/// survives stacking, splitting, dropping, storage, saves and the network, so a stack of claws remembers which are pristine
/// and which cracked, and a stack of steaks which have begun to turn.
/// <para>Two layouts, told apart by bit 30 of the value minus 2:</para>
/// <list type="bullet">
/// <item><b>Plain</b> (every piece of something that never spoils, and every piece harvested before spoiling in the
/// inventory existed): 2 + quality (0-1000, 10 bits) + marks (<see cref="HarvestMarks"/>, 20 bits) shifted by 10, at most
/// 1,073,741,802.</item>
/// <item><b>Aged</b> (a piece that spoils): 2 + 2^30 + quality (0-60, 6 bits, steps of 1/60: the quality of the piece when
/// it was perfectly fresh) + the 18 marks that are not time shifted by 6 + freshness (0-60, 6 bits, 60 = fresh) shifted by
/// 24, at most 2,097,151,998. The two time marks (starting to turn, spoiled) are not stored: they follow from the freshness,
/// and the quality a reader sees is the stored one times what the freshness leaves of it (<see cref="HarvestFreshnessRules"/>),
/// so everything that already reads a piece's quality - the price, the food it gives, what it brews - sees it spoil.</item>
/// </list>
/// <para>0 and 1 (what the inventory gives a copy with no value of its own: bought, looted from a table, dropped by an Item
/// Spawner) are pieces without a value: they count as <see cref="UnknownQuality"/> and fresh.</para>
/// </summary>
public static class HarvestItemCode
{
    /// <summary>The quality of a piece that carries no value (bought or dropped by a loot table).</summary>
    public const double UnknownQuality = 0.6;

    /// <summary>Steps of an aged piece's quality and of its freshness (both run 0..<see cref="Steps"/>).</summary>
    public const int Steps = 60;

    private const int AgedFlag = 1 << 30;
    private const int AgedQualityBits = 6, AgedMarksShift = 6, AgedLevelShift = 24;
    private const int AgedMarksMask = (1 << 18) - 1;
    private const int AgedQualityMask = (1 << AgedQualityBits) - 1;
    private const int AgedLevelMask = 63 << AgedLevelShift;

    private static HarvestFreshnessRules rules = HarvestFreshnessRules.Default;

    /// <summary>
    /// What freshness does to a piece, for every reader of a code. The Harvest Database sets it from its settings when it
    /// loads; code that has no settings (a script, a test) gets the built-in numbers.
    /// </summary>
    public static HarvestFreshnessRules Rules
    {
        get => rules;
        set => rules = value;
    }

    // ------------------------------------------------------------------ plain pieces
    public static int Encode(double quality, HarvestMarks marks)
    {
        int q = (int)Math.Round(HarvestMath.Clamp01(quality) * 1000.0);
        int m = (int)marks & HarvestMarksInfo.Mask;
        return 2 + (q | (m << 10));
    }

    /// <summary>
    /// Reads a piece's value: its quality as it is now (the stored quality times what its freshness leaves of it) and its
    /// marks (an aged piece's time marks follow from its freshness). False for 0 and 1 (no value) and numbers that are not
    /// piece values.
    /// </summary>
    public static bool TryDecode(int code, out double quality, out HarvestMarks marks)
    {
        quality = UnknownQuality;
        marks = HarvestMarks.None;
        if (code <= 1)
            return false;
        int v = code - 2;
        if ((v & AgedFlag) != 0)
        {
            if (!TryDecodeAged(code, out double fresh, out HarvestMarks stored, out int level))
                return false;
            double f = level / (double)Steps;
            quality = fresh * rules.FreshFactor(f);
            marks = stored | rules.TimeMarks(f);
            return true;
        }
        int q = v & 1023;
        if (q > 1000)
            return false;
        quality = q / 1000.0;
        marks = (HarvestMarks)((v >> 10) & HarvestMarksInfo.Mask);
        return true;
    }

    /// <summary>The quality of a value as it is now (<see cref="UnknownQuality"/> for 0).</summary>
    public static double QualityOf(int code) => TryDecode(code, out double q, out _) ? q : UnknownQuality;

    // ------------------------------------------------------------------ aged pieces (those that spoil)
    /// <summary>Is <paramref name="code"/> a piece that keeps its freshness?</summary>
    public static bool IsAged(int code) => code > 1 && ((code - 2) & AgedFlag) != 0;

    /// <summary>
    /// The value of a piece that spoils: <paramref name="freshQuality"/> is its quality when perfectly fresh (the freshness
    /// takes its share on reading), <paramref name="level"/> how fresh it is (0 spoiled .. <see cref="Steps"/> fresh).
    /// The time marks in <paramref name="marks"/> are dropped: they follow from the level.
    /// </summary>
    public static int EncodeAged(double freshQuality, HarvestMarks marks, int level)
    {
        int q = (int)Math.Round(HarvestMath.Clamp01(freshQuality) * Steps);
        int m = (int)marks & AgedMarksMask;
        int l = level < 0 ? 0 : level > Steps ? Steps : level;
        return 2 + (AgedFlag | q | (m << AgedMarksShift) | (l << AgedLevelShift));
    }

    /// <summary>The same piece with a different freshness level (a plain value is made an aged one, fresh, first).</summary>
    public static int WithLevel(int code, int level)
    {
        if (!TryDecodeAged(IsAged(code) ? code : ToAged(code), out double q, out HarvestMarks stored, out _))
            return code;
        return EncodeAged(q, stored, level);
    }

    /// <summary>
    /// Reads an aged value as it is stored: the quality it had when fresh, its marks without time, its freshness level.
    /// False for a plain value and for numbers that are not values.
    /// </summary>
    public static bool TryDecodeAged(int code, out double freshQuality, out HarvestMarks storedMarks, out int level)
    {
        freshQuality = UnknownQuality;
        storedMarks = HarvestMarks.None;
        level = Steps;
        if (code <= 1)
            return false;
        int v = code - 2;
        if ((v & AgedFlag) == 0)
            return false;
        int q = v & AgedQualityMask;
        int l = (v & AgedLevelMask) >> AgedLevelShift;
        if (q > Steps || l > Steps)
            return false;
        freshQuality = q / (double)Steps;
        storedMarks = (HarvestMarks)((v >> AgedMarksShift) & AgedMarksMask);
        level = l;
        return true;
    }

    /// <summary>How fresh a value is (0 spoiled .. 1 fresh; 1 for a plain value and for no value).</summary>
    public static double FreshnessOf(int code) => TryDecodeAged(code, out _, out _, out int level) ? level / (double)Steps : 1.0;

    /// <summary>The freshness level of an aged value (0..<see cref="Steps"/>), or -1 for any other.</summary>
    public static int LevelOf(int code) => TryDecodeAged(code, out _, out _, out int level) ? level : -1;

    /// <summary>
    /// A plain value as an aged one, so it can age: the same quality (to a sixtieth), the same marks, and the freshness its
    /// time marks told - fresh, starting to turn (about three tenths) or spoiled (about a sixtieth). An aged value is returned
    /// as it is; 0 and 1 become a fresh piece of unknown quality.
    /// </summary>
    public static int ToAged(int code)
    {
        if (IsAged(code))
            return code;
        if (!TryDecode(code, out double quality, out HarvestMarks marks))
            return EncodeAged(UnknownQuality, HarvestMarks.None, Steps);
        int level = (marks & HarvestMarks.Spoiled) != 0 ? 1 : (marks & HarvestMarks.Spoiling) != 0 ? 18 : Steps;
        return EncodeAged(quality, marks & ~HarvestMarksInfo.Time, level);
    }

    /// <summary>
    /// How a stack's pieces keep: "3 fresh, 2 starting to turn, 1 spoiled" (pieces that do not spoil count as fresh).
    /// Empty when there are none.
    /// </summary>
    public static string FreshnessSummary(IList<int> codes)
    {
        if (codes == null || codes.Count == 0)
            return "";
        int fresh = 0, turning = 0, spoiled = 0;
        foreach (int c in codes)
        {
            HarvestMarks time = rules.TimeMarks(FreshnessOf(c));
            if ((time & HarvestMarks.Spoiled) != 0) spoiled++;
            else if ((time & HarvestMarks.Spoiling) != 0) turning++;
            else fresh++;
        }
        var parts = new List<string>(3);
        if (fresh > 0) parts.Add($"{fresh} fresh");
        if (turning > 0) parts.Add($"{turning} starting to turn");
        if (spoiled > 0) parts.Add($"{spoiled} spoiled");
        return string.Join(", ", parts);
    }

    // ------------------------------------------------------------------ stacks
    /// <summary>
    /// How the pieces of a stack's values grade: "2 Pristine, 1 Poor" (best first). Values without a quality count as
    /// unknown.
    /// </summary>
    public static string Summary(IList<int> codes)
    {
        if (codes == null || codes.Count == 0)
            return "";
        var counts = new int[Enum.GetValues(typeof(HarvestGrade)).Length];
        int unknown = 0;
        foreach (int c in codes)
        {
            if (!TryDecode(c, out double q, out _)) { unknown++; continue; }
            counts[(int)HarvestText.Grade(q)]++;
        }
        var parts = new List<string>();
        for (int g = counts.Length - 1; g >= 0; g--)
            if (counts[g] > 0)
                parts.Add($"<color={HarvestText.GradeHex((HarvestGrade)g)}>{counts[g]} {(HarvestGrade)g}</color>");
        if (unknown > 0)
            parts.Add($"{unknown} unknown");
        return string.Join(", ", parts);
    }

    /// <summary>The mean quality of a stack's values (unknown ones as <see cref="UnknownQuality"/>).</summary>
    public static double MeanQuality(IList<int> codes)
    {
        if (codes == null || codes.Count == 0)
            return UnknownQuality;
        double sum = 0;
        foreach (int c in codes) sum += QualityOf(c);
        return sum / codes.Count;
    }

    /// <summary>
    /// What a piece of <paramref name="quality"/> is worth against a perfect one: a ruined piece fetches a tenth, a
    /// pristine one the full price.
    /// </summary>
    public static double ValueFactor(double quality) => 0.1 + 0.9 * Math.Pow(HarvestMath.Clamp01(quality), 1.4);
}
