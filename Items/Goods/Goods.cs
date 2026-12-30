using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The everyday things of the world as items: what lies on a table or stands on a shelf can be taken, eaten, drunk and sold. An item is
/// made of its id ("goods:bread") on every machine alike, so it can be carried, dropped, traded, saved and sent without an asset. What
/// things there are, and what a jar or a flask turns out to hold, is in the project's <see cref="GoodsTable"/>, else as built in
/// (<see cref="GoodsDefaults"/>).
/// </summary>
public static class Goods
{
    public const string Prefix = "goods:";
    /// <summary>Coins: "money:gold", "money:silver", "money:copper" - they go into the wallet, not into the bag.</summary>
    public const string MoneyPrefix = "money:";

    private static readonly Dictionary<string, Good> byId = new Dictionary<string, Good>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, LooseThing> things = new Dictionary<string, LooseThing>(StringComparer.OrdinalIgnoreCase);
    private static readonly List<Good> all = new List<Good>();
    private static readonly List<LooseThing> allThings = new List<LooseThing>();
    private static readonly Dictionary<string, ItemSO> made = new Dictionary<string, ItemSO>(StringComparer.OrdinalIgnoreCase);
    private static readonly Source source = new Source();
    private static bool read;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Reload();

    // Registered when anything first uses them (tools and Edit Mode too) and again before each play session.
    static Goods() => ItemDatabase.AddSource(source);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterSource() => ItemDatabase.AddSource(source);

    private sealed class Source : IRuntimeItemSource
    {
        public bool Owns(string id) => id != null && id.StartsWith(Prefix, StringComparison.Ordinal);
        public ItemSO Find(string id) => Own(id);
        // Every machine makes the item of the id alone.
        public string Export(string id) => null;
        public ItemSO Import(string id, string definition) => Own(id);
    }

    // ------------------------------------------------------------------ what there is

    /// <summary>Reads the table again at the next use (it was changed).</summary>
    public static void Reload()
    {
        read = false;
        made.Clear();
    }

    /// <summary>Destroys the items made so far (the editor, before scripts are loaded anew). Never while the game runs: bags hold them.</summary>
    internal static void Forget()
    {
        if (Application.isPlaying)
            return;
        foreach (ItemSO item in made.Values)
            if (item != null)
                UnityEngine.Object.DestroyImmediate(item);
        Reload();
    }

    private static void Read()
    {
        if (read)
            return;
        read = true;
        byId.Clear();
        things.Clear();
        all.Clear();
        allThings.Clear();
        foreach (Good g in GoodsDefaults.Goods())
            Add(g);
        foreach (LooseThing t in GoodsDefaults.Things())
            Add(t);
        GoodsTable table = GoodsTable.Instance;
        if (table == null)
            return;
        foreach (Good g in table.goods)
            if (g != null && !string.IsNullOrWhiteSpace(g.id))
                Add(g);
        foreach (LooseThing t in table.things)
            if (t != null && !string.IsNullOrWhiteSpace(t.id))
                Add(t);
    }

    private static void Add(Good g)
    {
        if (byId.TryGetValue(g.id, out Good was))
            all[all.IndexOf(was)] = g;
        else
            all.Add(g);
        byId[g.id] = g;
    }

    private static void Add(LooseThing t)
    {
        if (things.TryGetValue(t.id, out LooseThing was))
            allThings[allThings.IndexOf(was)] = t;
        else
            allThings.Add(t);
        things[t.id] = t;
    }

    /// <summary>Every everyday thing.</summary>
    public static IReadOnlyList<Good> All
    {
        get
        {
            Read();
            return all;
        }
    }

    /// <summary>Everything that stands about and what it turns out to be.</summary>
    public static IReadOnlyList<LooseThing> Things
    {
        get
        {
            Read();
            return allThings;
        }
    }

    /// <summary>The thing with an id (null = there is none).</summary>
    public static Good Find(string id)
    {
        Read();
        return id != null && byId.TryGetValue(Bare(id), out Good g) ? g : null;
    }

    /// <summary>What a model calls <paramref name="id"/> (null = nothing special: it is the item of the same id).</summary>
    public static LooseThing Thing(string id)
    {
        Read();
        return id != null && things.TryGetValue(id, out LooseThing t) ? t : null;
    }

    private static string Bare(string id) => id.StartsWith(Prefix, StringComparison.Ordinal) ? id.Substring(Prefix.Length) : id;

    /// <summary>"Food", "Drink", "Tableware"... in words for a tooltip.</summary>
    public static string KindName(GoodKind kind)
    {
        switch (kind)
        {
            case GoodKind.Food: return "Food";
            case GoodKind.Drink: return "Drink";
            case GoodKind.Tableware: return "Tableware";
            case GoodKind.Light: return "Light";
            case GoodKind.Tool: return "Tool";
            case GoodKind.Valuable: return "Valuable";
            default: return "Curio";
        }
    }

    // ------------------------------------------------------------------ items

    /// <summary>
    /// The item of an id: an everyday thing ("bread", "goods:bread"), an alchemy ingredient, a brew ("potion:healing_draught#0"), produce,
    /// a stock material, a book... The project's own asset comes first where the game knows one. Null = there is no such item.
    /// </summary>
    public static ItemSO Item(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || IsMoney(id))
            return null;
        if (id.IndexOf(':') < 0 || id.StartsWith(Prefix, StringComparison.Ordinal))
            return Own(id);
        if (id.StartsWith(AlchemyItems.IngredientPrefix, StringComparison.Ordinal))
            return AlchemyItems.Ingredient(id.Substring(AlchemyItems.IngredientPrefix.Length));
        if (id.StartsWith(AlchemyItems.PotionPrefix, StringComparison.Ordinal))
        {
            string[] parts = id.Substring(AlchemyItems.PotionPrefix.Length).Split('#');
            if (parts.Length < 3)
                return AlchemyItems.Potion(parts[0], parts.Length > 1 && int.TryParse(parts[1], out int tier) ? tier : 0);
        }
        // (Asked directly, so that tools find them too: the Item Database only knows them once the game runs.)
        if (AgriItems.IsAgriId(id))
            return AgriItems.Resolve(id);
        if (WrittenBooks.IsId(id))
            return WrittenBooks.Resolve(id);
        if (id.StartsWith("craftstock:", StringComparison.Ordinal))
        {
            string[] parts = id.Split(':');
            return parts.Length == 3 && Enum.TryParse(parts[1], true, out CraftStockKind kind) && CraftDatabase.Instance != null
                ? CraftItems.Stock(CraftDatabase.Instance.Rules, kind, parts[2]) : null;
        }
        return ItemDatabase.Item(id);
    }

    private static ItemSO Own(string id)
    {
        id = Bare(id);
        if (made.TryGetValue(id, out ItemSO known) && known != null)
            return known;
        Good g = Find(id);
        if (g == null)
            return null;
        Sprite picture = g.icon != null ? g.icon : GoodsLook.Icon(g.id);
        GameObject model = g.model != null ? g.model : GoodsLook.Model(g.id);
        ItemSO item;
        if (g.IsMeal)
        {
            var meal = ScriptableObject.CreateInstance<GoodFoodSO>();
            meal.Setup(g, Prefix + g.id, picture, model);
            item = meal;
        }
        else
        {
            var thing = ScriptableObject.CreateInstance<GoodItemSO>();
            thing.Setup(g, Prefix + g.id, picture, model);
            item = thing;
        }
        item.hideFlags = HideFlags.DontSave;
        ((UnityEngine.Object)item).name = g.id;
        made[g.id] = item;
        return item;
    }

    // ------------------------------------------------------------------ what a thing turns out to be

    /// <summary>Is it money rather than an item?</summary>
    public static bool IsMoney(string id) => id != null && id.StartsWith(MoneyPrefix, StringComparison.Ordinal);

    /// <summary>What coins of a kind are called ("Gold Coins").</summary>
    public static string MoneyName(string id, int count)
    {
        string metal = id.Substring(MoneyPrefix.Length);
        return $"{char.ToUpperInvariant(metal[0])}{metal.Substring(1)} {(count == 1 ? "Coin" : "Coins")}";
    }

    /// <summary>What a number of coins is worth in the project's money (at least 1).</summary>
    public static int MoneyWorth(string id, int count) => Mathf.Max(1, Mathf.RoundToInt(count * GoodsDefaults.CoinValue(id.Substring(MoneyPrefix.Length))));

    /// <summary>
    /// What a thing turns out to be: one of its finds, always the same for the same <paramref name="number"/> - so all players of a
    /// session find the same. The id may be changed so that it names one single item (a written sheet gets a number). False = nobody can
    /// take it.
    /// </summary>
    public static bool Choose(LooseThing thing, string id, uint number, out string what, out ItemSO item)
    {
        item = null;
        what = id;
        if (thing == null)
            return !string.IsNullOrEmpty(id);
        if (!thing.canBeTaken)
            return false;
        float sum = 0f;
        foreach (Find f in thing.finds)
            if (f != null && f.share > 0f && (f.item != null || !string.IsNullOrWhiteSpace(f.id)))
                sum += f.share;
        if (sum <= 0f)
            return !string.IsNullOrEmpty(id);
        float at = new BookDice(number, 0x46696E64u).Value() * sum;
        foreach (Find f in thing.finds)
        {
            if (f == null || f.share <= 0f || (f.item == null && string.IsNullOrWhiteSpace(f.id)))
                continue;
            item = f.item;
            what = f.id;
            at -= f.share;
            if (at < 0f)
                break;
        }
        if (item == null && what.StartsWith(WrittenBooks.Prefix, StringComparison.Ordinal) && what.IndexOf(':', WrittenBooks.Prefix.Length) < 0)
            what = WrittenBooks.IdOf(what.Substring(WrittenBooks.Prefix.Length), BookDice.Mix(number, 0x53686565u));
        return true;
    }

    /// <summary>
    /// Puts items into a player's bag, and what does not fit in front of their feet (where the rules run). Returns how many went into the bag.
    /// </summary>
    public static int Give(Component player, ItemSO item, int count, bool dropTheRest = true)
    {
        if (player == null || item == null || count <= 0)
            return 0;
        InventoryManager bag = InventoryManager.For(player);
        if (bag != null && !bag.IsAuthoritative)
            return 0;   // a client's own copy: the server gives it
        int left = bag != null ? bag.AddItem(item, count) : count;
        if (left > 0 && dropTheRest)
            ItemHandler.SpawnWorldItem(item, left, null, player.transform.position + player.transform.forward * 0.6f + Vector3.up * 0.6f, player.gameObject);
        return count - left;
    }

    /// <summary>Pays coins into a player's wallet (where the rules run). False when it could not take them.</summary>
    public static bool Pay(Component player, string id, int count, out int worth)
    {
        worth = MoneyWorth(id, count);
        CurrencyWallet wallet = player != null ? CurrencyWallet.For(player) : null;
        return wallet != null && wallet.TryAdd(wallet.DefaultCurrency, worth);
    }

    /// <summary>
    /// The name of the item of an id ("Healing Draught", "Gold Coins"), without making the item where that is possible. Null = there is no
    /// such item.
    /// </summary>
    public static string NameOf(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        if (IsMoney(id))
            return MoneyName(id, 2);
        if (id.IndexOf(':') < 0 || id.StartsWith(Prefix, StringComparison.Ordinal))
            return Find(id)?.name;
        if (id.StartsWith(WrittenBooks.Prefix, StringComparison.Ordinal))
        {
            // (Without a number it is a kind of sheet, not yet one of them.)
            string kind = id.Substring(WrittenBooks.Prefix.Length);
            return kind.IndexOf(':') >= 0 ? WrittenBooks.TitleOf(id) : WrittenBooks.Kind(kind) != null ? $"Written Sheet ({kind})" : null;
        }
        if (id.StartsWith(AlchemyItems.IngredientPrefix, StringComparison.Ordinal))
        {
            AlchemyDefaults.IngredientPreset preset = AlchemyDefaults.Ingredient(id.Substring(AlchemyItems.IngredientPrefix.Length));
            if (preset != null)
                return preset.name;
        }
        else if (id.StartsWith(AlchemyItems.PotionPrefix, StringComparison.Ordinal))
        {
            string[] parts = id.Substring(AlchemyItems.PotionPrefix.Length).Split('#');
            AlchemyOutcome outcome = AlchemyDatabase.Instance.Rules.Outcome(parts[0]);
            return outcome != null && outcome.producesItems ? outcome.TierName(parts.Length > 1 && int.TryParse(parts[1], out int tier) ? tier : 0) : null;
        }
        else if (id.StartsWith(AgriIds.Prefix + "produce/", StringComparison.Ordinal))
        {
            PlantSpeciesData plant = AgricultureDatabase.Instance.Species(id.Substring(AgriIds.Prefix.Length + 8));
            if (plant != null)
                return plant.Produce.name;
        }
        ItemSO item = Item(id);
        return item == null ? null : string.IsNullOrWhiteSpace(item.Name) ? ((UnityEngine.Object)item).name : item.Name;
    }
}
