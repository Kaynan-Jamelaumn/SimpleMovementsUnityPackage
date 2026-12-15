using System.Collections.Generic;
using UnityEngine;

/// <summary>A piece of gear with jewels fixed on it (<see cref="SetWeaponSO"/>, <see cref="SetArmorSO"/>).</summary>
public interface ISetGear
{
    /// <summary>What it is made of: its gear as it was, and each jewel fixed on it.</summary>
    SetGearParts Parts { get; }
}

/// <summary>
/// What a piece of set gear is made of: its definition and id, the gear as it was (whose numbers it keeps) and each jewel fixed
/// on it - whose own effects it adds when worn, as strong as the jewel is held and whole (<see cref="CraftFixedJewel.Strength"/>).
/// </summary>
public sealed class SetGearParts
{
    public readonly string Id;
    public readonly CraftSetGear Definition;
    /// <summary>The gear as it was before any jewel (a database item or a crafted one).</summary>
    public readonly ItemSO Base;
    /// <summary>The jewels' items, in the order of <see cref="CraftSetGear.jewels"/>.</summary>
    public readonly IReadOnlyList<ItemSO> Jewels;

    public SetGearParts(string id, CraftSetGear definition, ItemSO gear, IReadOnlyList<ItemSO> jewels)
    {
        Id = id;
        Definition = definition;
        Base = gear;
        Jewels = jewels;
    }

    /// <summary>Each jewel's own effects, as strong as it is fixed and whole (numbers scale; a trait is given whole).</summary>
    public void CollectJewelEffects(List<EquipmentEffect> into)
    {
        if (into == null)
            return;
        var own = new List<EquipmentEffect>();
        for (int i = 0; i < Jewels.Count && i < Definition.jewels.Count; i++)
        {
            ItemSO jewel = Jewels[i];
            if (jewel == null)
                continue;
            own.Clear();
            jewel.CollectEquipEffects(own);
            float strength = (float)Definition.jewels[i].Strength;
            foreach (EquipmentEffect e in own)
                if (e != null) into.Add(new ScaledEquipmentEffect(e, strength));
        }
    }

    /// <summary>The gear's own lines (its maker, its quality), then each jewel: what, where, how, and what it gives.</summary>
    public void AppendTooltip(List<string> lines, System.Action<List<string>> ownLines)
    {
        if (Base != null) Base.AppendTooltip(lines);
        else ownLines?.Invoke(lines);
        var own = new List<EquipmentEffect>();
        for (int i = 0; i < Jewels.Count && i < Definition.jewels.Count; i++)
        {
            CraftFixedJewel j = Definition.jewels[i];
            ItemSO jewel = Jewels[i];
            string how = j.method == CraftGearMethod.Solder ? "soldered" : "riveted";
            string hurt = j.harm >= 0.5 ? ", its stone badly hurt" : j.harm > 0.05 ? ", its stone hurt" : "";
            lines.Add($"<color=#ffcc61>{(jewel != null ? jewel.Name : "A jewel")}</color> <color=#9aa0a6>on the {j.site}, {how} {CraftFixedJewel.FixWords(j.fix)}{hurt}</color>");
            if (jewel == null)
                continue;
            own.Clear();
            jewel.CollectEquipEffects(own);
            EquipmentEffect.DescribeAll(own, (float)j.Strength, lines);
        }
    }

    /// <summary>"set with a ruby and a lucky coin".</summary>
    public string SetWithWords()
    {
        var names = new List<string>();
        foreach (ItemSO j in Jewels)
            if (j != null) names.Add(ShortName(j.Name));
        if (names.Count == 0)
            return "set with a jewel";
        return "set with " + (names.Count == 1 ? names[0] : string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1]);
    }

    /// <summary>A jewel as a few words: the stone a crafted jewel is named for ("Gold brooch with a ruby": "a ruby"), else its name.</summary>
    public static string ShortName(string jewelName)
    {
        if (string.IsNullOrEmpty(jewelName))
            return "a jewel";
        int with = jewelName.LastIndexOf(" with ", System.StringComparison.Ordinal);
        if (with >= 0 && with + 6 < jewelName.Length)
            return jewelName.Substring(with + 6);
        string lower = jewelName.ToLowerInvariant();
        return $"{CraftText.A(lower)} {lower}";
    }

    /// <summary>Its name: the gear's, and what is set on it ("Iron sword, set with a ruby").</summary>
    public string Name => Base != null ? $"{Base.Name}, {SetWithWords()}" : SetWithWords();

    /// <summary>The gear's weight with the jewels'.</summary>
    public float Weight
    {
        get
        {
            float w = Base != null ? Base.Weight : 0f;
            foreach (ItemSO j in Jewels)
                if (j != null) w += Mathf.Max(0f, j.Weight);
            return w;
        }
    }

    /// <summary>The gear's value with the jewels' (a hurt stone is worth that much less).</summary>
    public float Price
    {
        get
        {
            float p = Base != null ? Base.Price : 0f;
            for (int i = 0; i < Jewels.Count && i < Definition.jewels.Count; i++)
                if (Jewels[i] != null) p += Mathf.Max(0f, Jewels[i].Price) * (float)(1 - CraftMath.Clamp01(Definition.jewels[i].harm));
            return p;
        }
    }
}

/// <summary>
/// Another effect at a share of its strength: a jewel's effects on the gear it is fixed to. Made at runtime only (never in an
/// asset's list), so it is not offered in the effects' dropdown.
/// </summary>
public sealed class ScaledEquipmentEffect : EquipmentEffect
{
    private readonly EquipmentEffect inner;
    private readonly float factor;

    public ScaledEquipmentEffect(EquipmentEffect inner, float factor)
    {
        this.inner = inner;
        this.factor = Mathf.Clamp01(factor);
    }

    public EquipmentEffect Inner => inner;
    public float Factor => factor;
    public override string MenuName => inner != null ? inner.MenuName : base.MenuName;
    public override EquipmentEffectScope Scope => inner != null ? inner.Scope : base.Scope;
    public override string Describe(float strength = 1f) => inner != null ? inner.Describe(strength * factor) : "";
    public override EquipmentEffectHandle Apply(EquipmentContext ctx, float strength = 1f) => inner?.Apply(ctx, strength * factor);
    public override void Validate(string owner, List<string> errors, List<string> warnings) => inner?.Validate(owner, errors, warnings);
    public override EquipmentEffect Clone() => new ScaledEquipmentEffect(inner?.Clone(), factor);
}
