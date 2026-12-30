using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// An item whose copies spoil with a shelf life of its own rather than a harvested material's (a cooked dish): it ages exactly as a
/// harvested piece does - its copies' values carry their freshness (<see cref="HarvestItemCode"/>) - in bags, chests, on the
/// ground, packed away and while its owner is logged out.
/// </summary>
public interface IPerishableItem
{
    /// <summary>Real minutes a copy keeps at 20 °C (0: it does not spoil).</summary>
    double ShelfLifeMinutes { get; }
    /// <summary>A key of its own, for the dither that spreads its copies' spoiling (its item id).</summary>
    string PerishKey { get; }
}

/// <summary>
/// Spoiling of harvested pieces away from the carcass, item by item: which items spoil, how long their pieces keep, and what
/// a stretch of time does to a stack's values. The plain rules are <see cref="HarvestFreshness"/>; this connects them to
/// the item assets (a harvested item names its creature, its material and the treatment that kept it) and to the clock.
/// Used by the <see cref="HarvestFreshnessService"/> (bags, chests, the ground), by a character coming back from being
/// away (<see cref="IItemTimeAging"/>) and by the Preserving Storage.
/// </summary>
public static class HarvestAging
{
    /// <summary>
    /// The material a harvested item is and the treatment that kept it (null for a fresh piece). False for any other item and
    /// for one whose material the Harvest Database no longer has.
    /// </summary>
    public static bool Describe(ItemSO item, out HarvestMaterial material, out HarvestTreatment treatment)
    {
        material = null;
        treatment = null;
        if (!(item is IHarvestedItem h))
            return false;
        material = HarvestedItemInfo.Material(h, out _);
        if (material == null)
            return false;
        string kept = HarvestItems.TreatmentOf(item);
        if (kept.Length > 0)
            treatment = HarvestDatabase.Instance.Settings.Treatment(kept);
        return true;
    }

    /// <summary>Real minutes a piece of <paramref name="item"/> keeps at 20 °C in the inventory (0 = it never spoils, or is no harvested piece or dish).</summary>
    public static double LifeMinutes(ItemSO item)
    {
        if (item is IPerishableItem p)
            return Math.Max(0.0, p.ShelfLifeMinutes);
        return Describe(item, out HarvestMaterial m, out HarvestTreatment t) ? HarvestFreshness.LifeMinutes(HarvestDatabase.Instance.Settings, m, t) : 0.0;
    }

    /// <summary>Is <paramref name="item"/> something whose copies can spoil (a harvested piece or a perishable dish)?</summary>
    public static bool Perishes(ItemSO item) => item is IHarvestedItem || item is IPerishableItem;

    /// <summary>Do the pieces of <paramref name="item"/> spoil in the inventory (the settings allow it and the material spoils)?</summary>
    public static bool Spoils(ItemSO item) => HarvestDatabase.Instance.Settings.spoilInInventory && LifeMinutes(item) > 0.0;

    /// <summary>The treatment that keeps pieces of <paramref name="item"/> (null for a fresh piece or an unknown treatment).</summary>
    public static HarvestTreatment TreatmentOf(ItemSO item) => Describe(item, out _, out HarvestTreatment t) ? t : null;

    /// <summary>
    /// Ages the values of one stack of <paramref name="count"/> pieces by <paramref name="effectiveMinutes"/> (the time that counts
    /// toward spoiling: see <see cref="HarvestFreshness.EffectiveMinutes"/>) in <paramref name="pass"/>. Pieces with no value of
    /// their own are given one first. Nothing happens for an item that does not spoil.
    /// </summary>
    public static HarvestAgeResult Age(ItemSO item, IList<int> codes, int count, double effectiveMinutes, long pass)
    {
        var none = new HarvestAgeResult();
        HarvestSettings s = HarvestDatabase.Instance.Settings;
        if (codes == null || !s.spoilInInventory)
            return none;
        if (item is IPerishableItem p)
        {
            double keeps = p.ShelfLifeMinutes;
            if (!(keeps > 0.0))
                return none;
            HarvestFreshness.Pad(codes, count);
            return HarvestFreshness.Age(codes, keeps, effectiveMinutes, pass, HarvestFreshness.SaltOf("dish/" + (p.PerishKey ?? "")));
        }
        if (!Describe(item, out HarvestMaterial m, out HarvestTreatment t))
            return none;
        double life = HarvestFreshness.LifeMinutes(s, m, t);
        if (life <= 0.0)
            return none;
        HarvestFreshness.Pad(codes, count);
        return HarvestFreshness.Age(codes, life, effectiveMinutes, pass, HarvestFreshness.SaltOf(Key(item, m)));
    }

    /// <summary>
    /// A stack came back after <paramref name="awaySeconds"/> real seconds away from the rules (a saved character, logged out):
    /// ages its pieces by the share of that time the settings count, at the settings' default temperature. True when a value changed.
    /// </summary>
    public static bool AgeAway(ItemSO item, IList<int> values, int count, double awaySeconds)
    {
        HarvestSettings s = HarvestDatabase.Instance.Settings;
        if (values == null || !s.spoilInInventory)
            return false;
        double minutes = HarvestFreshness.OfflineMinutes(s, awaySeconds);
        if (minutes <= 0.0)
            return false;
        double effective = HarvestFreshness.EffectiveMinutes(s, minutes, s.defaultTemperature, 1.0);
        HarvestAgeResult r = Age(item, values, count, effective, HarvestFreshness.PassIndex(UnixSeconds(), s.agingPassSeconds));
        return r.changed > 0 || r.upgraded > 0;
    }

    /// <summary>
    /// A stack kept where the <see cref="HarvestFreshnessService"/> does not reach (packed in a bag, see <see cref="ContainerItems"/>)
    /// is aged by <paramref name="seconds"/> of play at once, at the database's default temperature (a bag keeps the weather off).
    /// True when a value changed.
    /// </summary>
    public static bool AgeInPlay(ItemSO item, IList<int> values, int count, double seconds)
    {
        HarvestSettings s = HarvestDatabase.Instance.Settings;
        if (values == null || !s.spoilInInventory || !(seconds > 0.0))
            return false;
        double effective = HarvestFreshness.EffectiveMinutes(s, seconds / 60.0, s.defaultTemperature, 1.0);
        HarvestAgeResult r = Age(item, values, count, effective, HarvestFreshness.PassIndex(UnixSeconds(), s.agingPassSeconds));
        return r.changed > 0 || r.upgraded > 0;
    }

    private static string Key(ItemSO item, HarvestMaterial m)
    {
        var h = (IHarvestedItem)item;
        return h.AnatomyId + "/" + m.id + "~" + HarvestItems.TreatmentOf(item);
    }

    /// <summary>The time now in seconds since 1970 (UTC): the grid the passes of the dither stand on.</summary>
    public static double UnixSeconds() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    /// <summary>The air temperature at <paramref name="at"/> (the Weather System's, else the database's default).</summary>
    public static float TemperatureAt(Vector3 at)
    {
        WeatherSystem w = WeatherSystem.Instance;
        return w != null ? w.WeatherAt(at).Temperature : HarvestDatabase.Instance.Settings.defaultTemperature;
    }
}
