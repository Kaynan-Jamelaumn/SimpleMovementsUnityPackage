using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GameNet;
using RuneMagic;
using UnityEngine;

/// <summary>
/// What an item is to the market between players: whether it may be sold, as what it is traded, how good a copy is, and what there is to say about it.
/// All of that is written into the lot when it is put up (<see cref="PlayerMarketLot"/>): a page of the market shows text, nobody has to make a
/// forged sword again to say that there is one.
/// </summary>
public static class PlayerMarketGoods
{
    /// <summary>What forged gear is traded as: its design, whatever it is made of. What has an id of its own for each piece goes by its name.</summary>
    public const string DesignPrefix = "design:";
    private const string PiecePrefix = "piece:", DishPrefix = "dish:";
    /// <summary>With a tenth of its uses gone it is a used one.</summary>
    private const float AsNew = 0.9f;
    private const int LongestAbout = 600;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => sample = null;

    // ------------------------------------------------------------------ may it be sold

    /// <summary>Why nobody can sell or order an item here (null = everybody can).</summary>
    public static string WhyNot(ItemSO item)
    {
        if (item == null)
            return "That is not there any more.";
        // What it really is lies somewhere else and does not wait for a buyer: never, whatever a project says about selling it.
        switch (item)
        {
            case ContainerSO bag when bag.IsPacked:
                return "Empty it first.";
            case SeveredLimbItemSO _:
                return "Nobody here deals in such things.";
            case GrimoireItemSO _:
                return "A grimoire finds its way back to its mage.";   // (who gets it again after a respawn: it could be sold for ever)
        }
        PlayerMarketSettings s = PlayerMarketSettings.Instance;
        if (!item.CanBeSold || item is MiscItemSO misc && misc.IsQuestItem || s != null && s.IsNotTraded(item))
            return $"{item.Name} cannot be sold.";
        CurrencyDefinition money = s != null ? s.Money : CurrencyDefinition.Default;
        if (money.IsItemBacked && money.BackingItem == item)
            return "That is money.";
        // The book holds names only: there must be one, short enough for the network, that leads back to the item.
        string id = ItemDatabase.Id(item);
        return string.IsNullOrEmpty(id) || !InventoryNetRules.IsValidItemId(id) || ItemDatabase.Item(id) == null ? $"{item.Name} is not in the Item Database: it cannot be kept here." : null;
    }

    /// <summary>Why a stack cannot be sold as it is (null = it can).</summary>
    public static string WhyNot(InventoryItem stack)
    {
        ItemSO item = stack != null && stack.stackCurrent > 0 ? stack.itemScriptableObject : null;
        string why = WhyNot(item);
        if (why != null)
            return why;
        if (item is LivestockItemSO && AnimalItemCode.TryCrated(AnimalToolkit.CodeOf(stack, 0), out _, out _, out _, out _))
            return "Let the animal out first: it would not live that long in a crate.";
        if (stack.loadedRounds > 0)
            return "Unload it first.";
        return item.MaxDurability > 1 && stack.durability < 0.5f ? "It is worn out." : null;
    }

    /// <summary>Makes sure this machine still knows the item after a restart. Before it leaves the bag; false = it must not.</summary>
    public static bool Keep(ItemSO item) => CraftItems.Keep(item);

    // ------------------------------------------------------------------ what it is traded as

    /// <summary>What a player made of a design, also when jewels were fixed on it since (null = no such thing).</summary>
    private static CraftedItemRecord MadeBy(ItemSO item) => item != null && CraftSetGearItems.GearOf(item) is ICraftedItem made ? made.Record : null;

    /// <summary>What an item is traded as: everything of the same kind stands on one page.</summary>
    public static string KindOf(ItemSO item)
    {
        if (item == null)
            return "";
        CraftedItemRecord made = MadeBy(item);
        if (made != null)
            return DesignPrefix + made.designId;
        string id = ItemDatabase.Id(item) ?? "";
        switch (item)
        {
            case CraftPieceItemSO _: return PiecePrefix + item.Name;
            case CookedFoodSO _: return DishPrefix + item.Name;
            case RuneItemSO _: return RuneItems.Prefix + item.Name;
            // (Four brews that failed have the colour of their very liquid in the id.)
            case BrewedPotionSO _ when id.StartsWith(AlchemyItems.PotionPrefix, StringComparison.Ordinal) && id.IndexOf('#') != id.LastIndexOf('#'): return id.Substring(0, id.LastIndexOf('#'));
            default: return id;
        }
    }

    /// <summary>Has it an id of its own, so that other machines know nothing of it: forged gear, a worked piece, a dish?</summary>
    private static bool IsUnknownElsewhere(ItemSO item) => MadeBy(item) != null || item is CraftPieceItemSO || item is CookedFoodSO;

    /// <summary>What a page of a kind is called: "Arming Sword" for all of them, whatever the pieces are called, and "Pork haunch (boar)" where a pig has one too.</summary>
    public static string NameOf(string kind, string name) => DesignOf(kind)?.Name ?? PlayerMarketCatalogue.NameOf(kind) ?? name;

    /// <summary>The design a kind stands for (null = it is none).</summary>
    public static CraftDesign DesignOf(string kind) =>
        kind != null && kind.StartsWith(DesignPrefix, StringComparison.Ordinal) ? CraftDatabase.Instance.Rules.Design(kind.Substring(DesignPrefix.Length)) : null;

    /// <summary>An item of a kind that every machine can make from the kind alone (null = there is none: a design, a dish, or something this game does not know).</summary>
    public static ItemSO ItemOf(string kind)
    {
        if (string.IsNullOrEmpty(kind) || new[] { DesignPrefix, PiecePrefix, DishPrefix, RuneItems.Prefix }.Any(p => kind.StartsWith(p, StringComparison.Ordinal)))
            return null;
        if (kind.StartsWith(AlchemyItems.PotionPrefix, StringComparison.Ordinal))
        {
            string[] parts = kind.Substring(AlchemyItems.PotionPrefix.Length).Split('#');
            return parts.Length == 2 && int.TryParse(parts[1], out int tier) ? AlchemyItems.Potion(parts[0], tier) : null;
        }
        return ItemDatabase.Item(kind);
    }

    /// <summary>
    /// Can a kind be ordered, and what is it called? What each cook and each rune makes anew cannot: nobody would know what they get. A client wrote the kind:
    /// only what the game itself has is made from it.
    /// </summary>
    public static bool CanOrder(ref string kind, out string name)
    {
        name = "";
        CraftDesign design = DesignOf(kind);
        if (design != null)
        {
            // (A ring's power is its stone's, of which a design says nothing.)
            name = design.Name;
            kind = DesignPrefix + design.id;
            return design.kind != CraftDesignKind.Jewelry;
        }
        // (Any number of runes and sheets can be named, and each would be made and stay: they are not asked for.)
        if (string.IsNullOrEmpty(kind) || kind.StartsWith(RuneItems.Prefix, StringComparison.Ordinal) || kind.StartsWith(WrittenBooks.Prefix, StringComparison.Ordinal))
            return false;
        ItemSO item = ItemOf(kind);
        if (WhyNot(item) != null || item is GrimoireItemSO)
            return false;
        kind = KindOf(item);
        name = item.Name;
        return true;
    }

    // ------------------------------------------------------------------ as the market keeps it

    /// <summary>Puts the best copies of a stack where they are taken first: who sells three of ten pelts sells the three best ones.</summary>
    public static void BestFirst(InventoryItem stack)
    {
        ItemSO item = stack.itemScriptableObject;
        List<int> values = stack.DurabilityList;
        if (item.MaxDurability > 1 || stack.stackCurrent < 2 || values.TrueForAll(v => v <= 1))
            return;
        // (Copies without a value lie at the bottom already. A list longer than the stack is left from an older one: its first ones belong to nobody.)
        if (values.Count > stack.stackCurrent)
            values.RemoveRange(0, values.Count - stack.stackCurrent);
        stack.DurabilityList = values.OrderBy(v => QualityOf(item, v)).ToList();
    }

    /// <summary>
    /// The copies a stack gives next, as the market keeps them, with everything there is to say about them. Read it before they leave the bag.
    /// <paramref name="now"/>: the hour of the market's clock. <paramref name="whole"/>: also what only its tooltip tells.
    /// </summary>
    public static PlayerMarketLot LotOf(InventoryItem stack, int count, double now, bool whole = true)
    {
        ItemSO item = stack.itemScriptableObject;
        var lot = new PlayerMarketLot
        {
            item = ItemDatabase.Id(item) ?? "", kind = KindOf(item), name = item.Name, count = count, sort = SortOf(item),
            look = LookOf(item), worth = WorthOf(stack, count), values = TradeExchange.UnitDurabilities(stack, count), rounds = stack.loadedRounds,
        };
        if (item.MaxDurability > 1)
        {
            float full = InventoryItem.StartingDurability(item);
            lot.special = lot.values.Exists(v => v < full * AsNew);
            // (As new says nothing. With a worn piece among them all keep what they have.)
            if (lot.values.TrueForAll(v => v >= full))
                lot.values.Clear();
        }
        // (Who drops iron ore notes a 1 on every lump, a shop notes nothing: it is the same ore. Below two uses 0 and 1 say nothing.)
        else if (lot.values.TrueForAll(v => v <= 1))
            lot.values.Clear();
        if (CraftSetGearItems.GearOf(item) != item)
            lot.special = true;   // (jewels are fixed on it: it is worth more than who orders such a thing thinks of)
        if (item is IItemPlayAging food && food.AgesInPlay)
            lot.since = now;
        Describe(lot, item);
        if (whole && IsUnknownElsewhere(item))
            lot.about = About(item, lot.values, count);
        return lot;
    }

    /// <summary>How good it is and what there is to say about it, as it is now.</summary>
    private static void Describe(PlayerMarketLot lot, ItemSO item)
    {
        lot.quality = WorstOf(item, lot.values, lot.count);
        lot.words = Words(item, lot.values, lot.count);
    }

    /// <summary>
    /// Makes something that spoils as old as it is by now: the hours that were played since it was put up are hours it lay in a bag. True = all of it has
    /// spoiled. Rarely: its rounding goes by passes of half a minute.
    /// </summary>
    public static bool Age(PlayerMarketLot lot, double now)
    {
        double seconds = (now - lot.since) * 3600d;
        if (lot.since < 0d || seconds < 60d || !(ItemDatabase.Item(lot.item) is ItemSO item) || !(item is IItemPlayAging food) || !food.AgesInPlay)
            return false;
        lot.since = now;
        if (food.AgeInPlay(lot.values, lot.count, seconds))
            Describe(lot, item);
        return lot.values.Count >= lot.count && lot.values.TrueForAll(IsSpoiled);
    }

    private static bool IsSpoiled(int value) => HarvestItemCode.LevelOf(value) is int level && level >= 0 && HarvestItemCode.Rules.IsSpoiled(level / (double)HarvestItemCode.Steps);

    /// <summary>How long a kind of thing keeps, in words ("2 h 15"; null = for ever).</summary>
    public static string KeepsFor(string kind) => ItemOf(kind) is ItemSO item && item is IItemPlayAging food && food.AgesInPlay ? HarvestText.Minutes(HarvestAging.LifeMinutes(item)) : null;

    /// <summary>What one piece is worth by itself: its price, by its wear and its quality (of several that differ: on average).</summary>
    private static float WorthOf(InventoryItem stack, int count)
    {
        ItemSO item = stack.itemScriptableObject;
        float price = Mathf.Max(0f, item.Price);
        if (item.MaxDurability > 1)
            return price * Mathf.Lerp(0.1f, 1f, Mathf.Clamp01(stack.durability / item.MaxDurability));
        if (!(item is IItemInstanceValue byCopy))
            return price;
        float sum = 0f;
        int some = Mathf.Min(count, 100);
        for (int i = 0; i < some; i++)
            sum += Mathf.Max(0f, byCopy.InstanceValueFactor(stack, i));
        return price * sum / Mathf.Max(1, some);
    }

    /// <summary>
    /// What a kind of thing is worth when it is so good (0 to 1), as far as that can be told without a piece in hand: for forged gear by its design, what it is
    /// made of left aside.
    /// </summary>
    public static float WorthOf(string kind, float quality)
    {
        quality = Mathf.Clamp01(quality);
        CraftDesign design = DesignOf(kind);
        if (design != null)
            return design.price * (0.3f + 1.4f * quality);
        ItemSO item = ItemOf(kind);
        return item == null ? 0f : Mathf.Max(0f, item.Price) * (Grades(kind).Count > 0 ? Mathf.Max(0.1f, quality) : 1f);
    }

    // ------------------------------------------------------------------ where it is listed

    /// <summary>The shop category an item is listed under ("Weapons").</summary>
    public static string SortOf(ItemSO item) => ItemCategoryDatabase.Default.Resolve(item).Top is ItemCategory top ? top.DisplayName : "";

    /// <summary>The shop category of a kind of thing. A design stands where the item stands that its pieces are modelled on, else where such things usually do.</summary>
    public static string SortOf(string kind)
    {
        CraftDesign design = DesignOf(kind);
        ItemSO item = design != null ? CraftDatabase.Instance.Rules.TemplateOf(design) : ItemOf(kind);
        if (item != null)
            return SortOf(item);
        if (design == null)
            return "";
        string usual = design.kind == CraftDesignKind.Jewelry ? "Accessories" : design.IsWeaponLike ? "Weapons" : "Armor";
        return ItemCategoryDatabase.Default.TopCategories().Exists(c => c.DisplayName == usual) ? usual : "";
    }

    // ------------------------------------------------------------------ how good

    /// <summary>How good a copy is, 0 to 1 (-1 = there is no better or worse, or nobody knows yet).</summary>
    public static float QualityOf(ItemSO item, int value)
    {
        CraftedItemRecord made = MadeBy(item);
        if (made != null)
            return made.inspected ? made.quality : -1f;   // (whoever sells one that nobody has tried must not learn here how good it is)
        switch (item)
        {
            case BrewedPotionSO _ when BrewedPotionSO.TryDecode(value, out double strength, out double purity): return (float)BrewedPotionSO.QualityOf(strength, purity);
            case IAgriProduce _ when AgriItemCode.TryProduce(value, out float grown, out _, out _, out _): return grown;
            case IAnimalProductItem _ when AnimalItemCode.TryProduct(value, out float given, out _): return given;
            case AnimalFeedSO _ when AnimalItemCode.TryFeed(value, out float feed): return feed;
            case IHarvestedItem _:
            case IPerishableItem _: return HarvestItemCode.TryDecode(value, out double cut, out _) ? (float)cut : -1f;
            default: return -1f;
        }
    }

    /// <summary>How good the worst of the best so many copies of a stack is (see <see cref="BestFirst"/>).</summary>
    public static float QualityOfBest(InventoryItem stack, int count)
    {
        ItemSO item = stack.itemScriptableObject;
        List<int> values = stack.DurabilityList;
        return QualityOf(item, values.Count >= count && count > 0 ? values[values.Count - count] : 0);
    }

    private static float WorstOf(ItemSO item, List<int> values, int count)
    {
        // (Copies without a value: a potion from a shop, a piece nobody looked at.)
        float worst = values.Count < count ? QualityOf(item, 0) : float.MaxValue;
        foreach (int v in values)
            worst = Mathf.Min(worst, QualityOf(item, v));
        return Mathf.Clamp(worst, -1f, 1f);
    }

    private static readonly (string word, float from)[] craftWords = GradeWords(CraftEvaluator.TierName, 0.4f, 0.6f, 0.75f, 0.88f, 0.95f);
    private static (string word, float from)[] harvestWords, farmWords, percents;

    private static (string word, float from)[] GradeWords(Func<double, string> name, params float[] from) => from.Select(f => (name(f + 0.001), f)).ToArray();

    /// <summary>What an order can ask for ("Good", from 0.6 on), in the words this kind of thing is judged by. Empty = there is no better or worse.</summary>
    public static IReadOnlyList<(string word, float from)> Grades(string kind)
    {
        if (DesignOf(kind) != null)
            return craftWords;
        switch (ItemOf(kind))
        {
            case IHarvestedItem _:
            case IPerishableItem _: return harvestWords ??= GradeWords(q => HarvestText.GradeName(HarvestText.Grade(q)), 0.35f, 0.55f, 0.75f, 0.9f);
            case IAgriProduce _:
            case AnimalFeedSO _: return farmWords ??= GradeWords(q => AgriItemCode.Grade((float)q), 0.32f, 0.52f, 0.72f, 0.88f);
            case BrewedPotionSO _:
            case IAnimalProductItem _: return percents ??= GradeWords(q => $"{q * 100:0}%", 0.25f, 0.5f, 0.75f, 0.9f);
            default: return Array.Empty<(string, float)>();
        }
    }

    // ------------------------------------------------------------------ in words

    /// <summary>
    /// What is special about some copies, in one line: "Fine (85%), fresh for 2 h 29", "Good work (63%), by Bram, 80 of 120 uses left"; of several that
    /// differ from the best down. Empty = nothing.
    /// </summary>
    private static string Words(ItemSO item, List<int> values, int count)
    {
        var parts = new List<string>();
        string own = OfAll(item);
        if (own.Length > 0)
            parts.Add(own);
        if (values.Count > 0)
        {
            List<int> sorted = values.OrderBy(v => item.MaxDurability > 1 ? v : QualityOf(item, v)).ToList();
            int low = sorted[0], high = sorted[sorted.Count - 1];
            string worst = values.Count < count && item.MaxDurability <= 1 ? "" : Grade(item, low), best = Grade(item, high), state = State(item, low);
            string grade = worst == best ? best : worst.Length == 0 ? $"up to {best}" : $"{best} down to {worst}";
            if (grade.Length > 0)
                parts.Add(grade);
            if (state.Length > 0)
                parts.Add(state);
        }
        return string.Join(", ", parts);
    }

    /// <summary>What is true of every copy: it stands in no value.</summary>
    private static string OfAll(ItemSO item)
    {
        if (item is RuneItemSO rune)
            return $"rank {rune.Rank}, quality {rune.Quality:0}, energy {rune.Energy:0}";
        CraftedItemRecord made = MadeBy(item);
        if (made == null)
            return "";
        string work = !made.inspected ? "not tried yet" : $"{made.tier}{(made.tier.EndsWith("work", StringComparison.Ordinal) ? "" : " work")} ({made.quality * 100:0}%)";
        return string.IsNullOrEmpty(made.maker) ? work : $"{work}, by {made.maker}";
    }

    /// <summary>How good one copy is ("" = there is no better or worse).</summary>
    private static string Grade(ItemSO item, int value)
    {
        if (item.MaxDurability > 1 || MadeBy(item) != null)
            return "";
        float q = QualityOf(item, value);
        if (q < 0f)
            return "";
        string percent = $"{q * 100:0}%";
        switch (item)
        {
            case IHarvestedItem _:
            case IPerishableItem _: return $"{HarvestText.GradeName(HarvestText.Grade(q))} ({percent})";
            case IAgriProduce _:
            case AnimalFeedSO _: return $"{AgriItemCode.Grade(q)} ({percent})";
            default: return $"quality {percent}";
        }
    }

    /// <summary>What else is to be said about one copy: its wear, how fresh it is, what is in it.</summary>
    private static string State(ItemSO item, int value)
    {
        if (item.MaxDurability > 1)
            return value >= InventoryItem.StartingDurability(item) ? "" : value <= 0 ? "worn out" : $"{value} of {item.MaxDurability} uses left";
        if (value <= 1)
            return "";
        switch (item)
        {
            case BrewedPotionSO _: return BrewedPotionSO.TryDecode(value, out double strength, out _) ? $"strength {strength * 100:0}%" : "";
            case IHarvestedItem _:
            case IPerishableItem _: return Freshness(item, value);
            case IAgriProduce _:
                AgriItemCode.TryProduce(value, out _, out _, out ProduceStage stage, out bool lustre);
                return stage == ProduceStage.Rotten ? "rotten" : stage == ProduceStage.Overripe ? "overripe" : lustre ? "a strange lustre" : "";
            case IAnimalProductItem _: return AnimalItemCode.TryProduct(value, out _, out _, out bool rare) && rare ? "a rare one" : "";
            case AnimalFeedSO _: return "";
            case SeedItemSO _: return "saved from a grown plant";   // (what is in them is never told, only what grows from them)
            case WaterContainerSO can: return AgriItemCode.TryWater(value, out float litres, out WaterSourceKind water) && litres > 0.05f ? $"{litres:0.#} of {can.Capacity:0.#} L, {AgriText.Water(water).ToLowerInvariant()}" : "empty";
            default:                                                 // (ore: "From seam 1A2B"; a kind of item of the project's own)
                List<string> lines = Tooltip(item, new[] { value }, 1, false);
                return lines.Count > 0 ? Plain(lines[0]) : "";
        }
    }

    private static string Freshness(ItemSO item, int value)
    {
        int level = HarvestItemCode.LevelOf(value);
        if (level < 0)
            return "";
        double left = HarvestFreshness.MinutesUntilTurning(level, HarvestAging.LifeMinutes(item));
        return IsSpoiled(value) ? "spoiled" : left <= 0d ? "starting to turn" : double.IsInfinity(left) ? "" : $"fresh for {HarvestText.Minutes(left)}";
    }

    /// <summary>
    /// How a made piece is drawn on another player's machine, which does not know it: "design|metal|colour" for forged gear, the id of an item that looks like
    /// it for a dish and a rune. Empty = by its kind.
    /// </summary>
    private static string LookOf(ItemSO item)
    {
        CraftedItemRecord made = MadeBy(item);
        if (made != null)
            return $"{made.designId}|{made.material}|{ColorUtility.ToHtmlStringRGB(made.color)}";
        return item is CookedFoodSO ? CraftDishItems.DishOf(item)?.icon ?? "" : item is RuneItemSO ? ItemDatabase.Id(item) ?? "" : "";
    }

    // ------------------------------------------------------------------ the whole tooltip

    private static InventoryItem sample;

    /// <summary>
    /// A stack that lies in no bag (always the same one): what an item says about one of its copies, it says about this. An item's own panel can show it too.
    /// </summary>
    public static InventoryItem Sample(ItemSO item, IList<int> values, int count)
    {
        if (sample == null)
        {
            var go = new GameObject("[Player Market: a copy to look at]") { hideFlags = HideFlags.HideAndDontSave };
            go.SetActive(false);   // (before the component is on it: it never runs)
            sample = go.AddComponent<InventoryItem>();
        }
        sample.loadedRounds = -1;
        sample.Initialize(item, count, values);
        return sample;
    }

    /// <summary>The lines of an item's own tooltip, as rich text; without <paramref name="whole"/> only what it says about these very copies.</summary>
    public static List<string> Tooltip(ItemSO item, IList<int> values, int count, bool whole = true)
    {
        var lines = new List<string>();
        if (whole)
            item.AppendTooltip(lines);
        if (item is IItemInstanceTooltip copies)
            copies.AppendInstanceTooltip(Sample(item, values, count), lines);
        return lines;
    }

    private static string About(ItemSO item, IList<int> values, int count)
    {
        var text = "";
        foreach (string line in Tooltip(item, values, count).Select(Plain).Where(l => l.Length > 0))
        {
            if (text.Length + line.Length + 1 > LongestAbout)
                break;
            text += (text.Length > 0 ? "\n" : "") + line;
        }
        return text;
    }

    private static string Plain(string rich) => Regex.Replace(rich ?? "", "<[^>]*>", "").Trim();
}
