using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// The names of all things that can be ordered at the player market, also of those nobody sells: the project's own items, what every machine can make from
/// its id (everyday things, herbs, brews, crops, hides, bars...), and the designs of forged gear. Only the names: such a thing is made when it is looked at.
/// The window lists them, and the server makes nothing for a client that is neither among them nor in the book (<see cref="Has"/>).
/// </summary>
public static class PlayerMarketCatalogue
{
    /// <summary>A kind of thing, its name, and the shop category it is listed under.</summary>
    public readonly struct Entry
    {
        public readonly string kind, name;
        private readonly Func<string> sort;
        /// <summary>Whose it is, or what for: "boar", "workshop" (null = the project's own item).</summary>
        internal readonly string of;

        public Entry(string kind, string name, Func<string> sort, string of = null)
        {
            this.kind = kind;
            this.name = name;
            this.sort = sort;
            this.of = of;
        }

        public string Sort => sort();

        /// <summary>The same with what tells it from others of its name: "Pork haunch (boar)".</summary>
        internal Entry Apart => new Entry(kind, $"{name} ({of})", sort, of);
    }

    private static List<Entry> all;
    private static HashSet<string> kinds;
    private static Dictionary<string, string> apart;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    internal static void Forget()
    {
        all = null;
        kinds = null;
        apart = null;
    }

    /// <summary>Is this one of them, spelled exactly so?</summary>
    public static bool Has(string kind) => kind != null && (kinds ??= new HashSet<string>(All.Select(e => e.kind), StringComparer.Ordinal)).Contains(kind);

    /// <summary>All of them, by name.</summary>
    public static IReadOnlyList<Entry> All
    {
        get
        {
            if (all != null)
                return all;
            all = new List<Entry>();
            // (A module whose database is broken must not take the others' things away.)
            foreach (Action part in new Action[] { Own, Everyday, Brews, Crops, Animals, Materials, Pieces, Designs })
                try
                {
                    part();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            TellApart();
            all.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            return all;
        }
    }

    /// <summary>Some names stand for several goods: pork haunch is a boar's or a pig's, and the forge does not burn the alchemist's charcoal. Those say which they are.</summary>
    private static void TellApart()
    {
        apart = new Dictionary<string, string>(StringComparer.Ordinal);
        var often = new HashSet<string>(all.GroupBy(e => e.name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < all.Count; i++)
            if (all[i].of != null && often.Contains(all[i].name))
            {
                all[i] = all[i].Apart;
                apart[all[i].kind] = all[i].name;
            }
    }

    /// <summary>What a kind is called where all goods stand side by side, when its own name stands for others too (null = its own name does).</summary>
    public static string NameOf(string kind) => kind != null && All.Count > 0 && apart.TryGetValue(kind, out string name) ? name : null;

    /// <summary>The things that match a search and a category, in the order of their names.</summary>
    public static List<Entry> Find(string search, string sort)
    {
        var found = new List<Entry>();
        string[] words = PlayerMarketService.Words(search);
        foreach (Entry e in All)
            if (PlayerMarketService.Matches(e.name, words) && (string.IsNullOrEmpty(sort) || string.Equals(e.Sort, sort, StringComparison.OrdinalIgnoreCase)))
                found.Add(e);
        return found;
    }

    private static void Add(string kind, string name, Func<string> sort, string of = null)
    {
        if (!string.IsNullOrEmpty(kind) && !string.IsNullOrWhiteSpace(name))
            all.Add(new Entry(kind, name, sort, of));
    }

    /// <summary>All of a group are listed where the first of them is: only that one is made to find out.</summary>
    private static Func<string> Like(string kind)
    {
        string known = null;
        return () => known ??= PlayerMarketGoods.SortOf(kind);
    }

    /// <summary>The project's own items.</summary>
    private static void Own()
    {
        if (ItemDatabase.Instance == null)
            return;
        foreach (ItemDatabase.Entry e in ItemDatabase.Instance.items)
            if (e.item != null && PlayerMarketGoods.WhyNot(e.item) == null)
            {
                ItemSO item = e.item;
                Add(PlayerMarketGoods.KindOf(item), item.Name, () => PlayerMarketGoods.SortOf(item));
            }
    }

    private static void Everyday()
    {
        var like = new Dictionary<GoodKind, Func<string>>();
        foreach (Good g in Goods.All)
        {
            string kind = Goods.Prefix + g.id;
            if (!like.TryGetValue(g.kind, out Func<string> sort))
                like[g.kind] = sort = Like(kind);
            Add(kind, g.name, sort, "household");
        }
    }

    private static void Brews()
    {
        Func<string> sort = null;
        foreach (AlchemyDefaults.IngredientPreset p in AlchemyDefaults.Ingredients())
            Add(AlchemyItems.IngredientPrefix + p.id, p.name, sort ??= Like(AlchemyItems.IngredientPrefix + p.id), "alchemy");
        sort = null;
        foreach (AlchemyOutcome o in AlchemyDatabase.Instance.Rules.Outcomes)
            for (int tier = 0; o != null && o.producesItems && tier < Mathf.Max(1, o.tiers.Count); tier++)
                Add($"{AlchemyItems.PotionPrefix}{o.id}#{tier}", o.TierName(tier), sort ??= Like($"{AlchemyItems.PotionPrefix}{o.id}#{tier}"), "alchemy");
    }

    private static void Crops()
    {
        Func<string> food = null, other = null, seeds = null;
        AgricultureDatabase farm = AgricultureDatabase.Instance;
        foreach (PlantSpeciesData p in farm.AllSpecies)
        {
            string produce = AgriIds.Produce(p.id), seed = AgriIds.Seed(p.id);
            bool eaten = (p.Produce.uses & PlantUses.Food) != 0 && p.Produce.nutrition > 0f;
            Add(produce, p.Produce.name, eaten ? food ??= Like(produce) : other ??= Like(produce), "farm");
            Add(seed, p.name + " Seeds", seeds ??= Like(seed), "farm");
        }
        Func<string> soil = null;
        foreach (SoilAmendmentData a in farm.AllAmendments)
            Add(AgriIds.Amendment(a.id), a.name, soil ??= Like(AgriIds.Amendment(a.id)), "farm");
        Func<string> gear = null;
        foreach ((string kind, string name) in AgriDefaults.Tools().Select(t => (AgriIds.Tool(t.id), t.name)).Concat(AgriDefaults.Instruments().Select(t => (AgriIds.Instrument(t.id), t.name)))
                     .Concat(AgriDefaults.Containers().Select(t => (AgriIds.Container(t.id), t.name))))
            Add(kind, name, gear ??= Like(kind), "farm");
    }

    private static void Animals()
    {
        Func<string> sort = null, gear = null, food = null, other = null;
        AnimalDatabase farm = AnimalDatabase.Instance;
        foreach (AnimalToolData t in farm.AllTools)
            if (t.IsItem(AnimalIds.Tool(t.id)))
                Add(AnimalIds.Tool(t.id), t.DisplayName, gear ??= Like(AnimalIds.Tool(t.id)), "stable");
        foreach (AnimalProductSpec p in farm.AllSpecies.SelectMany(s => s.products).GroupBy(p => p.id).Select(g => g.First()))
            Add(AnimalIds.Product(p.id), p.DisplayName, p.edible ? food ??= Like(AnimalIds.Product(p.id)) : other ??= Like(AnimalIds.Product(p.id)), "stable");
        foreach (AnimalFoodData f in farm.AllFoods)
            if (f.IsItem(AnimalIds.Feed(f.id)))
                Add(AnimalIds.Feed(f.id), f.name, sort ??= Like(AnimalIds.Feed(f.id)), "feed");
    }

    /// <summary>What the workshops start with. Ores and rough stones go by what they look like: what they are nobody is told here.</summary>
    private static void Materials()
    {
        CraftRules rules = CraftDatabase.Instance.Rules;
        void Stock(CraftStockKind kind, string id, string name, ref Func<string> sort) => Add($"craftstock:{kind}:{id}", name, sort ??= Like($"craftstock:{kind}:{id}"), "workshop");
        Func<string> bars = null, ores = null, gems = null, hides = null, cloth = null, wood = null, logs = null, fuel = null, supplies = null, agents = null;
        foreach (var m in CraftDefaults.StockMetals())
            Stock(CraftStockKind.Metal, m.name, m.name + " bar", ref bars);
        foreach (CraftOreDefinition o in rules.Ores)
            Stock(CraftStockKind.Ore, o.id, CraftText.Capital(CraftItems.Unnamed(o.observation)), ref ores);
        foreach (CraftGemDefinition g in rules.Gems)
            Stock(CraftStockKind.Gem, g.id, CraftText.Capital(CraftItems.Unnamed(g.observation)), ref gems);
        foreach (CraftHideDefinition h in rules.Hides)
            if (h.textile)
                Stock(CraftStockKind.Hide, h.id, $"Raw {h.Name.ToLowerInvariant()}", ref cloth);
            else
                Stock(CraftStockKind.Hide, h.id, $"Raw {h.Name.ToLowerInvariant()}", ref hides);
        foreach (CraftWoodDefinition w in rules.Woods)
        {
            Stock(CraftStockKind.Wood, w.id, w.Name + " blank", ref wood);
            Stock(CraftStockKind.Log, w.id, w.Name + " log", ref logs);
        }
        foreach (CraftFuel f in rules.Fuels)
            Stock(CraftStockKind.Fuel, f.id, !string.IsNullOrEmpty(f.item) ? f.item : f.Name, ref fuel);
        foreach (CraftSupplyDefinition s in rules.Supplies)
            Stock(CraftStockKind.Supply, s.id, !string.IsNullOrEmpty(s.item) ? s.item : s.Name, ref supplies);
        foreach (CraftTanningAgent t in rules.Agents)
            Stock(CraftStockKind.Agent, t.id, !string.IsNullOrEmpty(t.item) ? t.item : t.Name, ref agents);
        foreach (string m in CraftDefaults.JewelleryMetals)
            foreach (var f in CraftDefaults.JewelleryForms)
                Stock(CraftStockKind.Metal, $"{m} {f.suffix}", $"{m} {f.suffix}", ref bars);
        foreach (CraftFastenerKind f in Enum.GetValues(typeof(CraftFastenerKind)))
            Stock(CraftStockKind.Fasteners, f.ToString(), $"Iron {f.ToString().ToLowerInvariant()}s", ref supplies);
    }

    /// <summary>What is taken from animals and creatures.</summary>
    private static void Pieces()
    {
        Func<string> food = null, other = null;
        foreach (HarvestAnatomyData a in HarvestDatabase.Instance.Anatomies)
            foreach (HarvestMaterial m in a.materials)
            {
                if (HarvestCarcass.IsHide(m) && !string.IsNullOrWhiteSpace(m.craftHide))
                    continue;   // (whoever skins it has a worked piece for the tannery: nobody ever carries this one)
                string kind = HarvestItems.IdOf(a.id, m.id);
                Add(kind, m.Name, m.IsFood ? food ??= Like(kind) : other ??= Like(kind), a.Name.ToLowerInvariant());
            }
    }

    private static void Designs()
    {
        foreach (CraftDesign d in CraftDatabase.Instance.Rules.Designs)
        {
            if (d.kind == CraftDesignKind.Jewelry)
                continue;
            string kind = PlayerMarketGoods.DesignPrefix + d.id;
            Add(kind, d.Name, () => PlayerMarketGoods.SortOf(kind));
        }
    }
}
