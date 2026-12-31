using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What an item is to the Black Market. Loot asks for things by their KIND ("weapon:Sword", "wear:Helmet"), never for one certain item: any
/// sword a player made answers a chest that would have held an iron sword. This class names the kind of every item and of every crafting
/// design, says what a rolled item is worth, which items are too special to be swapped, and what a player really made.
/// </summary>
public static class BlackMarketGoods
{
    private const string Weapon = "weapon:", Tool = "tool:", Wear = "wear:", Jewel = "jewel:";
    /// <summary>A staff that shoots or hits harder with Intelligence is another thing than a woodworker's quarterstaff.</summary>
    private const string MageStaff = Weapon + "MageStaff";

    /// <summary>What a perfect piece of ordinary metal is worth against its design's price (see <see cref="CraftEvaluator"/>).</summary>
    private const double Perfect = 1.7;

    private static CraftRules known;
    private static readonly Dictionary<string, List<CraftDesign>> designs = new Dictionary<string, List<CraftDesign>>();
    private static readonly Dictionary<ItemSO, CraftDesign> templates = new Dictionary<ItemSO, CraftDesign>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Forget();

    /// <summary>The crafting designs changed: they are looked at again.</summary>
    public static void Forget()
    {
        known = null;
        designs.Clear();
        templates.Clear();
    }

    // ------------------------------------------------------------------ kinds

    /// <summary>The kind of an item (null = the market does not deal in it: materials, food, bags, quest things...).</summary>
    public static string KindOf(ItemSO item)
    {
        // (Gear with jewels on it is what it was without them.)
        item = item != null ? CraftSetGearItems.GearOf(item) : null;
        if (item is WeaponSO weapon)
            return KindOf(weapon.Category, weapon.ToolType, weapon.IsRanged || weapon.Scaling == WeaponScaling.Intelligence);
        return item is EquippableSO ? KindOf(SlotTypeHelper.RequiredSlot(item)) : null;
    }

    /// <summary>The kind of what is made after a design (null = none the market deals in).</summary>
    public static string KindOf(CraftDesign d) =>
        d == null ? null : d.IsWeaponLike ? KindOf(d.weaponCategory, d.toolType, d.scaling == WeaponScaling.Intelligence) : KindOf(SlotTypeHelper.ArmorSlotTypeToSlotType(d.armorSlot));

    private static string KindOf(WeaponCategory category, ToolType tool, bool ofAMage)
    {
        // (What fells trees or breaks rock is looked for as a tool, also when it is an axe to fight with: a battle axe would be of no use to its finder.)
        if (tool != ToolType.None)
            return Tool + tool;
        switch (category)
        {
            case WeaponCategory.None:
            case WeaponCategory.Other:
            case WeaponCategory.Tool: return null;
            case WeaponCategory.Shield: return Wear + SlotType.Shield;
            case WeaponCategory.Staff: return ofAMage ? MageStaff : Weapon + category;
            default: return Weapon + category;
        }
    }

    private static string KindOf(SlotType slot)
    {
        if (!SlotTypeHelper.IsArmorSlot(slot))
            return null;
        return (slot == SlotType.Ring || slot == SlotType.Amulet || slot == SlotType.Trinket ? Jewel : Wear) + slot;
    }

    /// <summary>What a kind belongs to.</summary>
    public static GearGroups GroupOf(string kind)
    {
        if (string.IsNullOrEmpty(kind)) return GearGroups.None;
        if (kind.StartsWith(Weapon, StringComparison.Ordinal)) return GearGroups.Weapons;
        if (kind.StartsWith(Tool, StringComparison.Ordinal)) return GearGroups.Tools;
        if (kind.StartsWith(Jewel, StringComparison.Ordinal)) return GearGroups.Jewellery;
        if (kind == Wear + nameof(SlotType.Shield)) return GearGroups.Shields;
        return kind.StartsWith(Wear, StringComparison.Ordinal) ? GearGroups.Armour : GearGroups.None;
    }

    /// <summary>A kind in words, for several of them: "Swords", "Boots".</summary>
    public static string NameOf(string kind)
    {
        switch (kind)
        {
            case Weapon + nameof(WeaponCategory.Fist): return "Fist Weapons";
            case Weapon + nameof(WeaponCategory.Staff): return "Staves";
            case MageStaff: return "Mage's Staves";
            case Weapon + nameof(WeaponCategory.Thrown): return "Throwing Weapons";
            case Tool + nameof(ToolType.Axe): return "Woodcutter's Axes";
            case Tool + nameof(ToolType.PickAxe): return "Pickaxes";
            case Tool + nameof(ToolType.Fishingrod): return "Fishing Rods";
            case Wear + nameof(SlotType.Armor): return "Chestplates";
            case Wear + nameof(SlotType.Shoulders): return "Shoulder Guards";
            case Wear + nameof(SlotType.Wrist): return "Bracers";
        }
        string name = kind != null ? kind.Substring(kind.IndexOf(':') + 1) : "";
        return name.EndsWith("s", StringComparison.Ordinal) ? name : name + "s";
    }

    // ------------------------------------------------------------------ what players can make

    private static void Look()
    {
        CraftRules rules = CraftDatabase.Instance.Rules;
        if (ReferenceEquals(rules, known))
            return;
        Forget();
        known = rules;
        foreach (CraftDesign d in rules.Designs)
        {
            string kind = KindOf(d);
            if (kind == null)
                continue;
            if (!designs.TryGetValue(kind, out List<CraftDesign> of))
                designs[kind] = of = new List<CraftDesign>();
            of.Add(d);
            ItemSO template = rules.TemplateOf(d);
            if (template != null && (!templates.TryGetValue(template, out CraftDesign other) || d.price < other.price))
                templates[template] = d;
        }
        foreach (List<CraftDesign> of in designs.Values)
            of.Sort((a, b) => a.price.CompareTo(b.price));
    }

    /// <summary>Every kind players can make.</summary>
    public static IEnumerable<string> Kinds
    {
        get
        {
            Look();
            return designs.Keys;
        }
    }

    /// <summary>The designs of a kind, the cheapest first (empty = players cannot make such a thing).</summary>
    public static IReadOnlyList<CraftDesign> DesignsOf(string kind)
    {
        Look();
        return kind != null && designs.TryGetValue(kind, out List<CraftDesign> of) ? of : (IReadOnlyList<CraftDesign>)Array.Empty<CraftDesign>();
    }

    /// <summary>
    /// Can ordinary work reach such a worth? Without this loot would ask for ever for daggers worth 300 that only a golden blade is worth. (A
    /// jewel's worth is its stone's: anything can be.)
    /// </summary>
    public static bool CanBeMade(string kind, double worth) => DesignsOf(kind).Count > 0 && (GroupOf(kind) == GearGroups.Jewellery || MostWork(kind) > worth);

    /// <summary>What the work in the best piece of a kind is worth.</summary>
    public static double MostWork(string kind)
    {
        IReadOnlyList<CraftDesign> of = DesignsOf(kind);
        return of.Count > 0 ? of[of.Count - 1].price * Perfect : 0d;
    }

    // ------------------------------------------------------------------ what loot asks for

    /// <summary>
    /// The kind and the worth of an item a table gave. The template of a crafting design is what is made after it; an item nobody gave a
    /// price counts as a middling one of its kind (<paramref name="priced"/> false). False = the market has nothing to do with it.
    /// </summary>
    public static bool Rolled(ItemSO item, out string kind, out double worth, out bool priced)
    {
        kind = null;
        worth = 0d;
        priced = true;
        if (item == null)
            return false;
        Look();
        kind = templates.TryGetValue(item, out CraftDesign after) ? KindOf(after) : KindOf(item);
        IReadOnlyList<CraftDesign> of = DesignsOf(kind);
        if (of.Count == 0)
            return false;
        worth = item.Price;
        if (!(worth > 0d))
        {
            priced = after != null;
            worth = (after ?? of[of.Count / 2]).price;
        }
        return true;
    }

    /// <summary>
    /// Has it something a player's piece need not have - a set it belongs to, a power, a trait, an element, a resistance, a mage's touch (a sword
    /// that hits harder with Intelligence)? Then nothing takes its place: who hunts for a set or a boss's own sword finds it as before. (Rings and
    /// amulets nearly always have a power, made ones too: there a player's piece comes on top.)
    /// </summary>
    public static bool IsSpecial(ItemSO item)
    {
        if (item is EquippableSO worn && (worn.IsPartOfArmorSet() || worn.Effects.Count > 0 || worn.EquipEffects.Count > 0))
            return true;
        if (item is ArmorSO armour && (armour.InherentTraits != null && armour.InherentTraits.Count > 0 || armour.ElementalResistances.Exists(r => r != null && r.percent > 0f)))
            return true;
        return item is WeaponSO weapon && (weapon.ElementType != ElementType.None || OfAMage(weapon) || weapon.PassiveEffects.Count > 0 || weapon.WeaponTraits != null && weapon.WeaponTraits.Count > 0);
    }

    /// <summary>A mage's weapon where one would not expect it: staves and wands are made for them, a sword is not.</summary>
    private static bool OfAMage(WeaponSO w) => w.Scaling == WeaponScaling.Intelligence && w.Category != WeaponCategory.Staff && w.Category != WeaponCategory.Wand;

    // ------------------------------------------------------------------ what players made

    /// <summary>What a player made, also when jewels were fixed on it since; null = it was not made by a player.</summary>
    public static CraftedItemRecord MadeBy(ItemSO item) => item != null && CraftSetGearItems.GearOf(item) is ICraftedItem made ? made.Record : null;

    /// <summary>What tells one made piece from every other: the same with and without jewels (null = it was not made by a player).</summary>
    public static string MarkOf(ItemSO item)
    {
        string id = MadeBy(item)?.id;
        return string.IsNullOrEmpty(id) ? null : id.Length > 12 ? id.Substring(0, 12) : id;
    }

    /// <summary>The work in a piece's worth (its design's price, by how well it is made); the rest is what it is made of.</summary>
    public static double WorkIn(ItemSO item, CraftedItemRecord made)
    {
        CraftDesign d = made != null ? CraftDatabase.Instance.Rules.Design(made.designId) : null;
        return d != null ? Math.Min(item.Price, d.price * (0.3 + 1.4 * made.quality)) : item.Price;
    }

    /// <summary>"Good work", "Masterwork".</summary>
    public static string InWords(string quality) => quality != null && quality.EndsWith("work", StringComparison.Ordinal) ? quality : quality + " work";

    /// <summary>The maker's words for how well something is made, the worst first (<see cref="CraftEvaluator.TierName"/>).</summary>
    public static readonly (string word, float from)[] Qualities =
    {
        ("Crude", 0f), ("Poor", 0.2f), ("Serviceable", 0.4f), ("Good", 0.6f), ("Fine", 0.75f), ("Superior", 0.88f), ("Masterwork", 0.95f),
    };
}
