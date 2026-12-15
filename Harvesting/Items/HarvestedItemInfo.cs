using System.Collections.Generic;
using UnityEngine;

/// <summary>An item that is a material of a creature (a claw of a bear, the liver of a deer).</summary>
public interface IHarvestedItem
{
    /// <summary>The creature's anatomy id ("bear").</summary>
    string AnatomyId { get; }
    /// <summary>The material's id in that anatomy ("claws").</summary>
    string MaterialId { get; }
}

/// <summary>A harvested item that may be a piece kept with a treatment (salted, smoked, dried, pickled, cooked, embalmed).</summary>
public interface IHarvestedTreatment
{
    /// <summary>The treatment's id in the Harvest Settings ("salted"); empty for a fresh piece.</summary>
    string TreatmentId { get; }
}

/// <summary>
/// What every harvested item shares: the value each copy keeps (<see cref="HarvestItemCode"/>: its quality, marks and
/// freshness), its tooltip lines, its price by quality and what it gives an alchemy vessel.
/// </summary>
public static class HarvestedItemInfo
{
    /// <summary>The name of a piece of <paramref name="m"/> kept with <paramref name="t"/> ("Salted haunch"); the material's name for none.</summary>
    public static string TreatedName(HarvestMaterial m, HarvestTreatment t) =>
        t == null || string.IsNullOrWhiteSpace(t.displayName) ? m.Name : $"{t.displayName.Trim()} {m.Name.ToLowerInvariant()}";

    /// <summary>The description of a piece: the material's (or where it comes from), and for a kept piece what the treatment did.</summary>
    public static string TreatedDescription(HarvestAnatomyData a, HarvestMaterial m, HarvestTreatment t)
    {
        string text = string.IsNullOrWhiteSpace(m.description) ? $"From {(a != null ? HarvestText.Capital(a.Name.ToLowerInvariant()) : "a creature")}." : m.description;
        return t != null && !string.IsNullOrWhiteSpace(t.description) ? text + " " + t.description.Trim() : text;
    }

    /// <summary>
    /// The value of a copy of <paramref name="instance"/> (0 = none kept): <paramref name="fromTop"/> 0 is the copy used,
    /// sold or shown next (the last of its values), 1 the one after it.
    /// </summary>
    public static int CodeOf(InventoryItem instance, int fromTop = 0)
    {
        if (instance == null || fromTop < 0)
            return 0;
        List<int> d = instance.DurabilityList;
        return d != null && fromTop < d.Count ? d[d.Count - 1 - fromTop] : 0;
    }

    /// <summary>The quality of a copy of <paramref name="instance"/> (the next one by default; copies without a value count as <see cref="HarvestItemCode.UnknownQuality"/>).</summary>
    public static double QualityOf(InventoryItem instance, int fromTop = 0) => HarvestItemCode.QualityOf(CodeOf(instance, fromTop));

    /// <summary>A copy's price factor: a ruined piece fetches a tenth, a pristine one the full price.</summary>
    public static float ValueFactor(InventoryItem instance, int fromTop = 0) =>
        (float)HarvestItemCode.ValueFactor(QualityOf(instance, fromTop)) * DiscoveryFactor(instance != null ? instance.itemScriptableObject as IHarvestedItem : null);

    /// <summary>
    /// How much more a piece fetches now that its material's discovery is made (its Discovered Value over its Value; 1
    /// before, or without one) - pieces harvested before the discovery included.
    /// </summary>
    public static float DiscoveryFactor(IHarvestedItem item)
    {
        HarvestMaterial m = Material(item, out _);
        if (m == null || m.discoveredValue <= 0f || !m.Discovered)
            return 1f;
        return m.discoveredValue / Mathf.Max(0.01f, m.value);
    }

    /// <summary>The material it is (from the Harvest Database), or null.</summary>
    public static HarvestMaterial Material(IHarvestedItem item, out HarvestAnatomyData anatomy)
    {
        anatomy = item != null ? HarvestDatabase.Instance.Anatomy(item.AnatomyId) : null;
        return anatomy?.Material(item.MaterialId);
    }

    /// <summary>Lines about the material: what it is, where from, how it keeps.</summary>
    public static void ItemTooltip(IHarvestedItem item, List<string> lines)
    {
        HarvestMaterial m = Material(item, out HarvestAnatomyData a);
        if (m == null)
            return;
        lines.Add($"{HarvestText.KindName(m.kind)} · from {(a != null ? HarvestText.Capital(a.Name.ToLowerInvariant()) : "a creature")}");
        if (m.spoilMinutes > 0f)
        {
            HarvestSettings st = HarvestDatabase.Instance.Settings;
            HarvestTreatment kept = item is IHarvestedTreatment tr && !string.IsNullOrEmpty(tr.TreatmentId) ? st.Treatment(tr.TreatmentId) : null;
            if (kept != null)
                lines.Add($"<color=#9aa0a6>{kept.displayName}: it keeps about {kept.shelfLife:0.#} times as long.</color>");
            if (st.spoilInInventory)
                lines.Add($"<color=#9aa0a6>Perishable: it starts to turn after about {HarvestText.Minutes(HarvestFreshness.LifeMinutes(st, m, kept) * (1.0 - st.spoilingBelow))} " +
                          $"in a bag at 20 °C{(kept == null ? " (less in the heat, more in the cold); salt, smoke or dry it to keep it" : "")}.</color>");
            else
                lines.Add($"<color=#9aa0a6>Perishable: on the carcass it starts to turn after about {HarvestText.Minutes(m.spoilMinutes * (1.0 - st.spoilingBelow))} at 20 °C.</color>");
        }
        lines.Add($"<color=#{RarityColour(m.Rarity)}>{m.Rarity}</color>");
        // What it is good for, as far as this machine's player knows.
        HarvestSkillData d = HarvestKnowledge.Local != null ? HarvestKnowledge.Local.Data : null;
        HarvestSettings s = HarvestDatabase.Instance.Settings;
        string anatomyId = a != null ? a.id : item.AnatomyId;
        HarvestUse known = d != null ? HarvestSkills.KnownUses(s, d, anatomyId, m) : m.ObviousUses();
        bool more = d != null ? HarvestSkills.HasUnknownUses(s, d, anatomyId, m) : (m.Uses & ~known) != HarvestUse.None;
        string uses = known != HarvestUse.None ? "Good for " + HarvestSkills.UsesWords(known) + (more ? " - and maybe more" : "") : more ? "What is it good for? Try it." : "No known use.";
        lines.Add($"<color=#9aa0a6>{uses}</color>");
        if (m.Discovered && m.discoveredValue > 0f)
            lines.Add("<color=#c9b38a>Sought after since a recent discovery.</color>");
    }

    /// <summary>The colour of a rarity (hex, for rich text): grey, green, blue, purple, orange.</summary>
    public static string RarityColour(HarvestRarity r)
    {
        switch (r)
        {
            case HarvestRarity.Uncommon: return "7fd17f";
            case HarvestRarity.Rare: return "6fa8ff";
            case HarvestRarity.Exotic: return "c08cff";
            case HarvestRarity.Legendary: return "ffa64d";
            default: return "b8bcc2";
        }
    }

    /// <summary>
    /// "This piece · Fine (82%)", what marked it (the fight told apart from the harvest), and for a stack how its pieces
    /// grade ("3 Fine, 1 Poor").
    /// </summary>
    public static void InstanceTooltip(InventoryItem instance, List<string> lines)
    {
        if (instance == null)
            return;
        int code = CodeOf(instance);
        if (!HarvestItemCode.TryDecode(code, out double quality, out HarvestMarks marks))
            return;
        lines.Add($"<b>This piece</b> · {HarvestText.Quality(quality)}");
        string story = HarvestMarksInfo.Story(marks);
        if (story.Length > 0)
            lines.Add($"<color=#c9b38a>{story}.</color>");
        if (HarvestItemCode.TryDecodeAged(code, out _, out _, out int level))
            lines.Add(FreshnessLine(instance.itemScriptableObject, level));
        List<int> codes = instance.DurabilityList;
        if (instance.stackCurrent > 1 && codes != null && codes.Count > 1)
        {
            lines.Add($"<color=#9aa0a6>This stack: {HarvestItemCode.Summary(codes)}</color>");
            string keeping = HarvestItemCode.FreshnessSummary(codes);
            if (keeping.Length > 0 && codes.Exists(HarvestItemCode.IsAged))
                lines.Add($"<color=#9aa0a6>It keeps: {keeping}</color>");
            lines.Add("<color=#9aa0a6>Pieces of a stack keep their own quality and freshness: the next one is shown.</color>");
        }
    }

    /// <summary>How fresh a piece of freshness <paramref name="level"/> (0-60) is, and when it starts to turn (at 20 °C: warmer is faster, a cold place slower).</summary>
    public static string FreshnessLine(ItemSO item, int level)
    {
        HarvestFreshnessRules rules = HarvestItemCode.Rules;
        double f = level / (double)HarvestItemCode.Steps;
        if (rules.IsSpoiled(f))
            return "<color=#f0a090>Spoiled: it has rotted.</color>";
        string percent = $"{f * 100:0}%";
        if (f < rules.spoilingBelow)
            return $"<color=#e0b060>Freshness {percent}: starting to turn.</color>";
        double left = HarvestFreshness.MinutesUntilTurning(level, HarvestAging.LifeMinutes(item));
        return double.IsInfinity(left)
            ? $"<color=#9aa0a6>Freshness {percent}.</color>"
            : $"<color=#9aa0a6>Freshness {percent}: starts to turn in about {HarvestText.Minutes(left)} at 20 °C.</color>";
    }

    /// <summary>What a piece of <paramref name="m"/> gives an alchemy vessel (null when it gives nothing).</summary>
    public static AlchemyIngredientProfile AlchemyProfile(HarvestMaterial m)
    {
        if (m?.alchemy == null || m.alchemy.Count == 0)
            return null;
        var p = new AlchemyIngredientProfile
        {
            dissolveSeconds = m.kind == HarvestMaterialKind.Fat ? 30f : 18f, form = "whole", canBeGround = m.kind != HarvestMaterialKind.Fat,
            hardness = m.kind == HarvestMaterialKind.Bone || m.kind == HarvestMaterialKind.Claw || m.kind == HarvestMaterialKind.Tooth ? 0.8f : 0.2f,
            temperature = 20f, observation = $"the {m.Name.ToLowerInvariant()} sinks and clouds the liquid",
        };
        foreach (HarvestAlchemyRelease r in m.alchemy)
            if (r != null && !string.IsNullOrWhiteSpace(r.substance) && r.amount > 0f)
                p.releases.Add(new IngredientRelease(r.substance.Trim(), r.amount, r.extractability));
        return p.releases.Count > 0 ? p : null;
    }

    /// <summary>A kind of crafting material for a harvested one (shops sort materials by it).</summary>
    public static MaterialKind MaterialKindOf(HarvestMaterialKind k)
    {
        switch (k)
        {
            case HarvestMaterialKind.Hide: return MaterialKind.Leather;
            case HarvestMaterialKind.Essence: return MaterialKind.Essence;
            default: return MaterialKind.MonsterPart;
        }
    }
}
