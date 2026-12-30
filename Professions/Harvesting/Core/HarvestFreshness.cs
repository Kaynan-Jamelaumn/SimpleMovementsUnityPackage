using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A way of keeping harvested pieces from spoiling: salting, smoking, drying, pickling, cooking, embalming. A kept piece is
/// its own item (the material's id with "~" and the treatment's id: "harvest:deer/haunch~salted"), so kept and fresh pieces
/// never share a stack; it keeps the freshness it had when it was treated and spoils <see cref="shelfLife"/> times slower.
/// What a treatment does is data (Harvest Settings ▸ Treatments); where it is done is a Preserving Storage (a salting
/// barrel, a smoker, a drying rack, a stove) or a script (<see cref="HarvestPreservation.Treat"/>).
/// </summary>
[Serializable]
public class HarvestTreatment
{
    [Tooltip("Stable id (salted, smoked...): part of the id of every item it makes.")]
    public string id = "salted";
    [Tooltip("The word in front of the item's name (\"Salted deer haunch\").")]
    public string displayName = "Salted";
    [TextArea(1, 3)] public string description = "";
    [Tooltip("The kinds of material it works on. Pieces that never spoil cannot be treated whatever is listed.")]
    public List<HarvestMaterialKind> kinds = new List<HarvestMaterialKind>();
    [Tooltip("A treated piece spoils this many times slower than a fresh one of its kind.")]
    [Min(1f)] public float shelfLife = 10f;
    [Tooltip("What the treatment itself costs the piece's quality (× 0.95 = a twentieth lost).")]
    [Range(0.3f, 1.5f)] public float quality = 0.95f;
    [Tooltip("The price of a treated piece against a fresh one.")]
    [Min(0.1f)] public float value = 1.15f;
    [Tooltip("How much a bite of it sates against a fresh piece (0 = not food any more).")]
    [Min(0f)] public float food = 0.9f;
    [Tooltip("The weight of a treated piece against a fresh one (drying loses water, a jar adds its own).")]
    [Min(0.1f)] public float weight = 0.9f;
    [Tooltip("A piece fresher than this can be treated; one further gone is past saving.")]
    [Range(0f, 1f)] public float minFreshness = 0.5f;
    [Tooltip("Real minutes a Preserving Storage takes to treat one batch of pieces (the storage's Batch Size says how many; the pieces " +
             "finish one by one over that time). 0 = at once.")]
    [Min(0f)] public float processMinutes = 20f;

    public HarvestTreatment() { }

    public HarvestTreatment(string id, string displayName, string description, float shelfLife, float quality, float value, float food, float weight,
        float minFreshness, float processMinutes, params HarvestMaterialKind[] kinds)
    {
        this.id = id;
        this.displayName = displayName;
        this.description = description;
        this.shelfLife = shelfLife;
        this.quality = quality;
        this.value = value;
        this.food = food;
        this.weight = weight;
        this.minFreshness = minFreshness;
        this.processMinutes = processMinutes;
        this.kinds = new List<HarvestMaterialKind>(kinds);
    }

    /// <summary>Does it work on materials of <paramref name="kind"/>?</summary>
    public bool Applies(HarvestMaterialKind kind) => kinds != null && kinds.Contains(kind);

    public HarvestTreatment Clone()
    {
        var c = (HarvestTreatment)MemberwiseClone();
        c.kinds = kinds != null ? new List<HarvestMaterialKind>(kinds) : new List<HarvestMaterialKind>();
        return c;
    }
}

/// <summary>
/// The treatments and what treating a piece does. The numbers are tuning defaults chosen so that each method has its own
/// character (salt is quick and cheap, smoke adds value, drying keeps longest but shrinks the piece, cooking buys a little
/// time and feeds more, embalming is the alchemist's way); they are not measurements of real food: edit them in the settings.
/// </summary>
public static class HarvestPreservation
{
    /// <summary>Between a material's id and a treatment's id in an item id.</summary>
    public const char IdSeparator = '~';

    private static List<HarvestTreatment> builtIn;

    /// <summary>The built-in treatments (fresh copies).</summary>
    public static List<HarvestTreatment> Defaults()
    {
        const HarvestMaterialKind Meat = HarvestMaterialKind.Meat, Fat = HarvestMaterialKind.Fat, Organ = HarvestMaterialKind.Organ,
            Gland = HarvestMaterialKind.Gland, Hide = HarvestMaterialKind.Hide, Tendon = HarvestMaterialKind.Tendon, Other = HarvestMaterialKind.Other,
            Blood = HarvestMaterialKind.Blood;
        return new List<HarvestTreatment>
        {
            new HarvestTreatment("salted", "Salted", "Packed in salt: it keeps for a long time, and a hide cured in salt waits for the tannery.",
                10f, 0.95f, 1.15f, 0.9f, 0.9f, 0.5f, 20f, Meat, Fat, Organ, Hide),
            new HarvestTreatment("smoked", "Smoked", "Cured over a smouldering fire: it keeps, it weighs less and cooks pay more for it.",
                16f, 0.98f, 1.35f, 1f, 0.7f, 0.45f, 30f, Meat, Fat, Organ),
            new HarvestTreatment("dried", "Dried", "Cut thin and dried in the air: it keeps longest of all and weighs a third, but it is tough.",
                30f, 0.9f, 1.2f, 0.75f, 0.4f, 0.5f, 45f, Meat, Organ, Gland, Tendon, Other, Blood),
            new HarvestTreatment("pickled", "Pickled", "Sealed in brine and vinegar: it keeps well and the jar adds weight.",
                12f, 0.95f, 1.1f, 0.85f, 1.2f, 0.5f, 15f, Meat, Organ),
            new HarvestTreatment("cooked", "Cooked", "Cooked through: it feeds more and keeps a little longer.",
                2.5f, 1f, 1.1f, 1.25f, 1f, 0.4f, 5f, Meat, Fat, Organ, Blood),
            new HarvestTreatment("embalmed", "Embalmed", "Steeped in an alchemist's preservative: it hardly spoils at all, and is no longer fit to eat.",
                100f, 0.92f, 1.5f, 0f, 1f, 0.3f, 10f, Meat, Fat, Organ, Gland, Hide, HarvestMaterialKind.Feathers, Tendon, HarvestMaterialKind.Essence, Other, Blood),
        };
    }

    /// <summary>The built-in treatment with this id (shared: do not change it), or null.</summary>
    public static HarvestTreatment Builtin(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        builtIn ??= Defaults();
        foreach (HarvestTreatment t in builtIn)
            if (string.Equals(t.id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                return t;
        return null;
    }

    // ------------------------------------------------------------------ item ids
    /// <summary>"harvest:deer/haunch" and "salted" as "harvest:deer/haunch~salted" (the id itself for no treatment).</summary>
    public static string TreatedId(string itemId, string treatmentId) =>
        string.IsNullOrEmpty(treatmentId) ? itemId : itemId + IdSeparator + treatmentId;

    /// <summary>
    /// Splits "deer/haunch~salted" into "deer/haunch" and "salted" (the treatment is empty when there is none).
    /// </summary>
    public static string SplitTreatment(string idWithTreatment, out string treatmentId)
    {
        treatmentId = "";
        if (string.IsNullOrEmpty(idWithTreatment))
            return idWithTreatment;
        int at = idWithTreatment.IndexOf(IdSeparator);
        if (at < 0)
            return idWithTreatment;
        treatmentId = idWithTreatment.Substring(at + 1);
        return idWithTreatment.Substring(0, at);
    }

    // ------------------------------------------------------------------ treating a piece
    /// <summary>
    /// Can a piece with this <paramref name="code"/> of material <paramref name="m"/> be treated with <paramref name="t"/>? False
    /// with why: it never spoils, the method does not work on that kind, or it is too far gone.
    /// </summary>
    public static bool CanTreat(HarvestTreatment t, HarvestMaterial m, int code, out string why)
    {
        why = "";
        if (t == null || m == null)
        {
            why = "There is no such way of keeping it.";
            return false;
        }
        if (m.spoilMinutes <= 0f)
        {
            why = $"{m.Name} does not spoil: there is nothing to keep.";
            return false;
        }
        if (!t.Applies(m.kind))
        {
            why = $"{t.displayName} does not work on {HarvestText.KindName(m.kind).ToLowerInvariant()}.";
            return false;
        }
        double f = HarvestItemCode.FreshnessOf(code);
        if (HarvestItemCode.Rules.IsSpoiled(f))
        {
            why = "It has spoiled: it is too late.";
            return false;
        }
        if (f < t.minFreshness)
        {
            why = "It is too far gone to be saved now.";
            return false;
        }
        return true;
    }

    /// <summary>
    /// The value of a piece after <paramref name="t"/>: its fresh quality times the treatment's, the same freshness (a treated
    /// piece is as fresh as it was, and spoils slower from there), the same marks.
    /// </summary>
    public static int Treat(HarvestTreatment t, int code)
    {
        int aged = HarvestItemCode.ToAged(code);
        if (t == null || !HarvestItemCode.TryDecodeAged(aged, out double q, out HarvestMarks marks, out int level))
            return aged;
        return HarvestItemCode.EncodeAged(q * t.quality, marks, level);
    }

    /// <summary>
    /// How many pieces a station finishes in a pass of <paramref name="elapsedMinutes"/>: a run treats up to
    /// <paramref name="batch"/> pieces in <paramref name="processMinutes"/>, so the work done is <c>batch × elapsed / process</c>
    /// pieces; <paramref name="carry"/> keeps the fraction from pass to pass (so a half-piece a pass still makes a piece in two),
    /// and is not banked while there is nothing to treat (time spent idle is not saved up) nor past one batch. At most
    /// <paramref name="treatable"/>. A <paramref name="processMinutes"/> of 0 treats everything at once.
    /// </summary>
    public static int PiecesToTreat(ref double carry, int treatable, double elapsedMinutes, double processMinutes, int batch)
    {
        if (treatable <= 0 || batch <= 0 || double.IsNaN(elapsedMinutes) || double.IsNaN(carry))
        {
            carry = 0.0;
            return 0;
        }
        if (processMinutes <= 0.0)
        {
            carry = 0.0;
            return treatable;
        }
        carry += batch * Math.Max(0.0, Math.Min(elapsedMinutes, 1e6)) / processMinutes;
        if (carry > batch)
            carry = batch; // a station that sat idle does not catch up on more than one run
        int n = (int)Math.Floor(carry + 1e-9);
        if (n > treatable)
            n = treatable;
        carry -= n;
        if (carry < 0.0)
            carry = 0.0;
        return n;
    }

    /// <summary>
    /// Takes up to <paramref name="max"/> pieces that <paramref name="t"/> can keep out of <paramref name="codes"/> (the stack's
    /// values, the piece used next last: it is taken first) and adds them, treated, to <paramref name="treated"/>. Pieces that
    /// cannot be kept (spoiled, too far gone) stay where they are. Returns how many were taken.
    /// </summary>
    public static int TakeTreatable(IList<int> codes, HarvestTreatment t, HarvestMaterial m, int max, IList<int> treated)
    {
        if (codes == null || treated == null || max <= 0)
            return 0;
        int taken = 0;
        for (int i = codes.Count - 1; i >= 0 && taken < max; i--)
        {
            if (!CanTreat(t, m, codes[i], out _))
                continue;
            treated.Add(Treat(t, codes[i]));
            codes.RemoveAt(i);
            taken++;
        }
        return taken;
    }

    /// <summary>How many of <paramref name="codes"/> can be kept by <paramref name="t"/> (see <see cref="CanTreat"/>).</summary>
    public static int CountTreatable(IList<int> codes, HarvestTreatment t, HarvestMaterial m)
    {
        if (codes == null)
            return 0;
        int n = 0;
        foreach (int c in codes)
            if (CanTreat(t, m, c, out _))
                n++;
        return n;
    }
}

/// <summary>What an aging pass did to a stack's pieces.</summary>
public struct HarvestAgeResult
{
    /// <summary>Pieces looked at.</summary>
    public int pieces;
    /// <summary>Pieces whose value changed.</summary>
    public int changed;
    /// <summary>Plain values made aged ones (the first time a piece is aged).</summary>
    public int upgraded;
    /// <summary>Pieces that began to turn in this pass.</summary>
    public int newlyTurning;
    /// <summary>Pieces that spoiled in this pass.</summary>
    public int newlySpoiled;

    public void Add(HarvestAgeResult o)
    {
        pieces += o.pieces;
        changed += o.changed;
        upgraded += o.upgraded;
        newlyTurning += o.newlyTurning;
        newlySpoiled += o.newlySpoiled;
    }
}

/// <summary>
/// Spoiling of harvested pieces outside the carcass, in the bag, a chest or on the ground: how long a piece keeps, how much
/// time passes for it, and how a stack's pieces lose their freshness. Plain rules: no Unity, no clock of its own.
/// <para>A piece's freshness is one of 61 levels in its value (<see cref="HarvestItemCode"/>), so a pass cannot subtract a
/// fraction of a level. It rounds the way a dither does: the whole levels the time costs, and one more with the probability
/// of the fraction - but not by a random number. The "chance" is a point that walks round the unit circle by the golden
/// ratio every pass (a fixed offset per piece), and the point lands in the last <i>fraction</i> of the circle that often and
/// no oftener: a piece's levels lost over many passes follow the time passed to within a level or two, instead of wandering
/// like coin flips would, identical pieces lose their levels together, and a given stack, pass and time always give the same
/// result (tests, replays, the server and a client's preview agree).</para>
/// </summary>
public static class HarvestFreshness
{
    private const double Golden = 0.6180339887498949;

    /// <summary>
    /// Real minutes a piece of <paramref name="m"/> keeps at 20 °C in the inventory, treated with <paramref name="t"/> (null: fresh):
    /// its Spoil Minutes × the settings' shelf-life scale × the treatment's shelf life. 0 = it never spoils.
    /// </summary>
    public static double LifeMinutes(HarvestSettings s, HarvestMaterial m, HarvestTreatment t)
    {
        if (m == null || m.spoilMinutes <= 0f)
            return 0.0;
        double scale = s != null ? Math.Max(0.01, s.inventoryShelfLifeScale) : 1.0;
        double kept = t != null ? Math.Max(1.0, t.shelfLife) : 1.0;
        return m.spoilMinutes * scale * kept;
    }

    /// <summary>
    /// The minutes that count toward spoiling after <paramref name="realMinutes"/> at <paramref name="temperature"/> °C in a place
    /// that keeps things <paramref name="containerFactor"/> times as fast as the open air (1 = the open air, 0.2 = a cold cellar,
    /// 0 = a freezer): the rate doubles for every Doubling Degrees above 20 °C and stops at freezing.
    /// </summary>
    public static double EffectiveMinutes(HarvestSettings s, double realMinutes, float temperature, double containerFactor)
    {
        if (realMinutes <= 0.0 || containerFactor <= 0.0)
            return 0.0;
        return realMinutes * HarvestCarcass.SpoilRate(s ?? HarvestSettings.Defaults(), temperature) * containerFactor;
    }

    /// <summary>
    /// The real minutes of a character's time away that count as spoiling time: the away time up to the settings' cap, times the
    /// settings' share.
    /// </summary>
    public static double OfflineMinutes(HarvestSettings s, double awaySeconds)
    {
        if (s == null || awaySeconds <= 0.0 || s.offlineSpoilShare <= 0f || s.offlineSpoilMaxHours <= 0f)
            return 0.0;
        double capped = Math.Min(awaySeconds, s.offlineSpoilMaxHours * 3600.0);
        return capped / 60.0 * s.offlineSpoilShare;
    }

    /// <summary>The number of the pass at <paramref name="unixSeconds"/> on a grid of <paramref name="passSeconds"/>: passes on the same grid are consecutive numbers.</summary>
    public static long PassIndex(double unixSeconds, double passSeconds) =>
        passSeconds > 0.0 ? (long)Math.Floor(unixSeconds / passSeconds) : 0L;

    /// <summary>
    /// Real minutes until a piece of freshness <paramref name="level"/> starts to turn, with a shelf life of
    /// <paramref name="lifeMinutes"/> at 20 °C (<paramref name="rate"/> 1; 2 twice as fast): 0 when it already has, infinity when
    /// nothing is going on (it never spoils, or the rate is 0).
    /// </summary>
    public static double MinutesUntilTurning(int level, double lifeMinutes, double rate = 1.0)
    {
        if (lifeMinutes <= 0.0 || rate <= 1e-9)
            return double.PositiveInfinity;
        double left = (level / (double)HarvestItemCode.Steps - HarvestItemCode.Rules.spoilingBelow) * lifeMinutes;
        return left <= 0.0 ? 0.0 : left / rate;
    }

    /// <summary>
    /// Ages the pieces of one stack in place: each loses the freshness that <paramref name="effectiveMinutes"/> costs a piece
    /// with a shelf life of <paramref name="lifeMinutes"/>. A plain value becomes an aged one first. <paramref name="pass"/> is the
    /// number of the pass (<see cref="PassIndex"/>) and <paramref name="salt"/> tells material from material.
    /// </summary>
    public static HarvestAgeResult Age(IList<int> codes, double lifeMinutes, double effectiveMinutes, long pass, int salt = 0)
    {
        var r = new HarvestAgeResult();
        if (codes == null)
            return r;
        r.pieces = codes.Count;
        if (lifeMinutes <= 0.0 || effectiveMinutes <= 0.0 || double.IsNaN(effectiveMinutes) || double.IsInfinity(effectiveMinutes))
            return r;
        double cost = HarvestItemCode.Steps * effectiveMinutes / lifeMinutes; // levels this pass costs
        double whole = Math.Floor(cost);
        double part = cost - whole;
        HarvestFreshnessRules rules = HarvestItemCode.Rules;
        for (int i = 0; i < codes.Count; i++)
        {
            int code = codes[i];
            int aged = code;
            if (!HarvestItemCode.IsAged(code))
            {
                aged = HarvestItemCode.ToAged(code);
                r.upgraded++;
            }
            if (!HarvestItemCode.TryDecodeAged(aged, out double fresh, out HarvestMarks marks, out int level))
                continue; // not a value of ours: left alone
            int next = level;
            if (level > 0)
            {
                // The point's offset belongs to the piece (its material and its value without the level), so identical pieces move together.
                double u = Frac(Offset(salt, aged & ~(63 << 24)) + pass * Golden);
                double drop = whole + (u >= 1.0 - part ? 1.0 : 0.0);
                next = drop >= level ? 0 : level - (int)drop;
            }
            if (next != level)
            {
                HarvestMarks before = rules.TimeMarks(level / (double)HarvestItemCode.Steps);
                HarvestMarks after = rules.TimeMarks(next / (double)HarvestItemCode.Steps);
                if ((after & HarvestMarks.Spoiled) != 0 && (before & HarvestMarks.Spoiled) == 0) r.newlySpoiled++;
                else if (after != HarvestMarks.None && before == HarvestMarks.None) r.newlyTurning++;
            }
            int result = next != level || aged != code ? HarvestItemCode.EncodeAged(fresh, marks, next) : code;
            if (result != code)
            {
                codes[i] = result;
                r.changed++;
            }
        }
        return r;
    }

    /// <summary>
    /// The value of a piece just taken from a carcass that was <paramref name="freshness"/> fresh: <paramref name="harvestedQuality"/>
    /// is its quality as the harvest worked it out (the carcass's freshness already counts in it, and so do the time marks in
    /// <paramref name="marks"/>). From here the piece ages by itself, and a reader sees the quality it was harvested with: the
    /// stored quality is the harvested one with the freshness taken back out, and the freshness is kept as a level.
    /// </summary>
    public static int CodeForHarvested(double harvestedQuality, HarvestMarks marks, double freshness)
    {
        int level = (int)Math.Round(HarvestMath.Clamp01(freshness) * HarvestItemCode.Steps);
        double factor = HarvestItemCode.Rules.FreshFactor(level / (double)HarvestItemCode.Steps);
        double fresh = factor > 0.05 ? harvestedQuality / factor : harvestedQuality;
        return HarvestItemCode.EncodeAged(fresh, marks, level);
    }

    /// <summary>
    /// Gives the pieces of a stack of <paramref name="count"/> that have no value (a list shorter than the stack: pieces bought,
    /// looted from a table, or harvested before spoiling in the inventory existed) a fresh one of unknown quality, so they can age
    /// like the others. The new values go at the bottom: the piece used next stays last. Returns how many were added.
    /// </summary>
    public static int Pad(IList<int> codes, int count)
    {
        if (codes == null || count <= codes.Count)
            return 0;
        int missing = count - codes.Count;
        int fresh = HarvestItemCode.ToAged(0);
        for (int i = 0; i < missing; i++)
            codes.Insert(0, fresh);
        return missing;
    }

    private static double Frac(double x) => x - Math.Floor(x);

    /// <summary>A number in [0, 1) from a material and a value: the same pair always gives the same.</summary>
    private static double Offset(int salt, int value)
    {
        unchecked
        {
            uint h = (uint)salt * 0x9E3779B1u + (uint)value * 0x85EBCA6Bu;
            h ^= h >> 15; h *= 0x2C1B3C6Du;
            h ^= h >> 12; h *= 0x297A2D39u;
            h ^= h >> 15;
            return (h >> 8) / 16777216.0;
        }
    }

    /// <summary>A stable number for a material's id, to pass to <see cref="Age"/> as the salt.</summary>
    public static int SaltOf(string materialKey)
    {
        unchecked
        {
            int h = (int)2166136261;
            if (materialKey != null)
                foreach (char c in materialKey)
                    h = (h ^ c) * 16777619;
            return h;
        }
    }
}
