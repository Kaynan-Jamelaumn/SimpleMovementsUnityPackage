#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>One thing to try: a button, with what it would do just now - or why it can do nothing.</summary>
internal sealed class PlayerMarketTry
{
    public string name, tooltip, says;
    public bool can;
    public Func<(string, MessageType)> act;
}

/// <summary>
/// To see the player market work for somebody who is alone (buttons of its window, only while the game runs, where the rules run): things to sell, pretended
/// strangers who sell, buy and order, a day that passes. Strangers deal in the book itself, with goods and money from nowhere. What the player gets of it
/// comes as from real players, message and money too.
/// </summary>
internal static class PlayerMarketTrying
{
    /// <summary>The keys of strangers begin with this. No player's does.</summary>
    public const string Stranger = "stranger:";
    private const int Much = 1000;
    private const double Day = 24d;

    // (Another one at each press: what a thing usually fetches is told by sales between different people.)
    private static readonly string[] names = { "Bram", "Cleo", "Dara", "Edda", "Finn", "Gwen" };
    private static readonly string[] plain = { "craftstock:Metal:Wrought iron", "craftstock:Metal:Copper", "craftstock:Wood:ash", "goods:bread", "goods:candle" };
    private static readonly string[] spoils = { "harvest:deer/haunch", "harvest:boar/haunch", "harvest:rabbit/haunch" };
    private static readonly string[] wears = { "agri:tool/hoe", "agri:tool/sickle", "agri:tool/shovel" };
    private static int who, what;

    private static (string, MessageType) No(string why) => (why, MessageType.Warning);

    // ------------------------------------------------------------------ what can be tried

    /// <summary>What can be tried just now, and why the rest cannot. (The market is open.)</summary>
    public static List<PlayerMarketTry> Look(PlayerMarketBook b)
    {
        CombatEntity me = AnimalDirector.LocalPlayer();
        InventoryManager bag = me != null ? InventoryManager.For(me) : null;
        string key = PlayerKeys.Of(me), nobody = me == null ? "No player of this machine is here." : key == null ? "You play without a character of your own." : null;
        const string full = "All places of the strangers are in use.";
        PlayerMarketOrder wish = MyOrder(b, key);
        PlayerMarketOffer offer = MyOffer(b, key);
        string noOrder = nobody;
        InventoryItem carried = nobody == null ? Carried(b, bag, key, out noOrder) : null;
        bool strangers = b.Offers.Any(o => IsStranger(o.owner)) || b.Orders.Any(o => IsStranger(o.owner)) || b.Boxes.Any(x => IsStranger(x.owner));
        int others = b.Offers.Select(o => o.owner).Concat(b.Orders.Select(o => o.owner)).Concat(b.Boxes.Where(x => x.lots.Count > 0).Select(x => x.owner)).Distinct().Count(k => k != key && !IsStranger(k));

        var list = new List<PlayerMarketTry>();
        void Add(string name, string tooltip, string why, string does, Func<(string, MessageType)> act) =>
            list.Add(new PlayerMarketTry { name = name, tooltip = tooltip, can = why == null, says = why ?? does, act = act });
        Add("Give Me Things And Money", "A pile of bars (all alike), fresh meat (it differs, and spoils) and a used tool into your bag, and money into your purse.",
            me == null ? nobody : bag == null || !bag.IsAuthoritative ? "You have no bag here." : null, $"Bars, fresh meat, a used tool and {PlayerMarketService.Amount(Much)}.", Give);
        Add("A Stranger Sells Something", "What you ordered, when you ordered something. Else something of their own: bars, one of your project's items, a forged piece, meat, a used tool.",
            Next(b, false) == null ? full : null, wish != null ? $"What you ordered: {wish.name}." : "Each time something else.", Sell);
        Add("A Stranger Buys What I Offer", "Half of what you put up last, and at last all of it. You read of it in the game, and the money comes by itself, as from a real player.",
            nobody ?? (offer == null ? "You offer nothing." : null), offer != null ? $"{PlayerMarketService.Pieces(Half(offer.lot.count), offer.lot.name)} for {PlayerMarketService.Amount((long)Half(offer.lot.count) * offer.price)}." : "", Buy);
        Add("A Stranger Orders What I Carry", "Half of a stack in your bag. At the clerk you can sell it to them at once.",
            noOrder ?? (Next(b, true) == null ? full : null), carried != null ? $"{PlayerMarketService.Pieces(Half(carried.stackCurrent), carried.itemScriptableObject.Name)}." : "", Order);
        Add("Let A Day Pass", "The player market's clock goes on by 24 hours of play: what stood too long ends, what spoils gets older. For the rest of the game no time passes.",
            null, others == 0 ? "24 hours of play, for the player market only." : $"24 hours of play, also for the things of {PlayerMarketPage.Some(others, "other player")}.", Pass);
        Add("Send The Strangers Away", "With their offers, their orders and what waits for them. What is yours stays, also what you bought from them. (What things usually cost is remembered too: only Start Over forgets that.)",
            strangers ? null : "None is here.", "With all that is theirs.", SendAway);
        return list;
    }

    public static bool IsStranger(string key) => key.StartsWith(Stranger, StringComparison.Ordinal);

    private static int Half(int count) => (count + 1) / 2;

    /// <summary>The next stranger who has a place left (null = none has).</summary>
    private static string Next(PlayerMarketBook b, bool order)
    {
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[(who + i) % names.Length];
            if (b.HasRoom(Stranger + name, order))
                return name;
        }
        return null;
    }

    /// <summary>What I put up last, and somebody can buy.</summary>
    private static PlayerMarketOffer MyOffer(PlayerMarketBook b, string key) =>
        b.Offers.Where(o => o.owner == key && o.place == PlayerMarketService.Common && b.CanBeHad(o)).OrderByDescending(o => o.id).FirstOrDefault();

    /// <summary>What I ordered first, and a stranger can bring.</summary>
    private static PlayerMarketOrder MyOrder(PlayerMarketBook b, string key) =>
        b.Orders.Where(o => o.owner == key && o.place == PlayerMarketService.Common && (PlayerMarketGoods.DesignOf(o.kind) != null || PlayerMarketGoods.ItemOf(o.kind) is ItemSO i && (o.least <= 0f || Copies(i, 1, o.least) != null)))
            .OrderBy(o => o.id).FirstOrDefault();

    /// <summary>A stack in my bag that can be ordered, and that nobody has ordered yet (null = there is none: <paramref name="why"/>).</summary>
    private static InventoryItem Carried(PlayerMarketBook b, InventoryManager bag, string key, out string why)
    {
        why = PlayerMarketSettings.Instance.orders ? "You carry nothing they could order." : "Orders are turned off (page Settings).";
        if (bag == null || !PlayerMarketSettings.Instance.orders)
            return null;
        foreach (InventoryItem stack in bag.GetBagItems())
        {
            string kind = PlayerMarketGoods.KindOf(stack.itemScriptableObject);
            if (PlayerMarketGoods.WhyNot(stack) != null || !PlayerMarketGoods.CanOrder(ref kind, out _) || PlayerMarketGoods.LotOf(stack, 1, b.Now, false).special)
                continue;
            if (b.OrdersOf(kind, PlayerMarketService.Common, key).Count == 0)
            {
                why = null;
                return stack;
            }
            why = "All you carry is ordered already.";
        }
        return null;
    }

    // ------------------------------------------------------------------ for me

    private static (string, MessageType) Give()
    {
        CombatEntity me = AnimalDirector.LocalPlayer();
        InventoryManager bag = me != null ? InventoryManager.For(me) : null;
        CurrencyWallet purse = me != null ? CurrencyWallet.For(me) : null;
        if (bag == null || !bag.IsAuthoritative || purse == null)
            return No("There is no player of this machine with a bag and a purse here.");
        ItemSO bars = First(plain), meat = First(spoils), tool = First(wears);
        var got = new List<string>();
        bool room = true;
        foreach ((ItemSO item, int count, List<int> values) in new[] { (bars, 10, null), (meat, 5, meat != null ? Copies(meat, 5, 0.8f) : null), (tool, 1, tool != null ? Used(tool) : null) })
        {
            int left = item != null ? bag.AddItem(item, count, values) : count;
            if (left < count)
                got.Add(PlayerMarketService.Pieces(count - left, item.Name));
            room &= item == null || left == 0;
        }
        bool paid = purse.TryAdd(PlayerMarketSettings.Instance.Money, Much);
        string text = (got.Count > 0 ? $"In your bag: {string.Join(", ", got)}. " : "") + (room ? "" : "Your bag is full. ") + (paid ? $"In your purse: {PlayerMarketService.Amount(Much)} more." : "Your purse takes no more money.");
        return (text, got.Count > 0 || paid ? MessageType.Info : MessageType.Warning);
    }

    private static (string, MessageType) Pass()
    {
        PlayerMarketBook b = PlayerMarket.Book;
        if (b == null)
            return No(PlayerMarket.Closed);
        int offers = b.Offers.Count, orders = b.Orders.Count;
        PlayerMarket.Pass(Day);
        PlayerMarket.Touch();
        offers -= b.Offers.Count;
        orders -= b.Orders.Count;
        string ended = offers + orders == 0 ? "Nothing ended." : $"{(offers > 0 ? PlayerMarketPage.Some(offers, "offer") : "")}{(offers > 0 && orders > 0 ? " and " : "")}{(orders > 0 ? PlayerMarketPage.Some(orders, "order") : "")} ended: the goods, or the money, wait for their owners.";
        return ($"{Day:0} hours of play later. {ended}", MessageType.Info);
    }

    // ------------------------------------------------------------------ strangers

    private static (string, MessageType) Sell()
    {
        PlayerMarketBook b = PlayerMarket.Book;
        string name = b != null ? Next(b, false) : null;
        if (name == null)
            return No(b == null ? PlayerMarket.Closed : "All places of the strangers are in use: send them away.");
        string me = PlayerKeys.Of(AnimalDirector.LocalPlayer());
        PlayerMarketOrder wish = MyOrder(b, me);
        (ItemSO item, List<int> values, int count) = wish != null ? Wished(wish, name) : Something(name);
        if (PlayerMarketGoods.WhyNot(item) != null || !PlayerMarketGoods.Keep(item))
            return No("A stranger finds nothing to sell here.");
        PlayerMarketLot lot = PlayerMarketGoods.LotOf(PlayerMarketGoods.Sample(item, values, count), count, b.Now);
        string of = lot.name;
        int price = wish != null ? wish.price : Priced(lot.worth * (PlayerMarketGoods.DesignOf(lot.kind) != null ? PlayerMarketRules.FairForMade : PlayerMarketRules.Fair) * Random.Range(0.85f, 1.15f));
        PlayerMarketDeal deal = b.Sell(Stranger + name, name, PlayerMarketService.Common, lot, price, true, b.Rules.Fee((long)count * price));
        string news = (deal.count > 0 ? $"sells {PlayerMarketService.Pieces(deal.count, of)} for {PlayerMarketService.Amount(deal.sum)}" : "") + (deal.count > 0 && deal.id != 0 ? " and " : "") +
                      (deal.id != 0 ? $"puts up {PlayerMarketService.Pieces(count - deal.count, of)} at {Each(price, count - deal.count)}" : "");
        Done(deal, name, news);
        string then = deal.others.Exists(o => o.owner == me) ? " You ordered that: it waits for you at the clerk." : wish != null && deal.count > 0 ? " Somebody pays more for it than you." : deal.id != 0 ? $" Buy {(count - deal.count == 1 ? "it" : "some")} at the clerk." : "";
        return ($"{name} {news}.{then}", MessageType.Info);
    }

    private static (string, MessageType) Buy()
    {
        PlayerMarketBook b = PlayerMarket.Book;
        PlayerMarketOffer o = b != null ? MyOffer(b, PlayerKeys.Of(AnimalDirector.LocalPlayer())) : null;
        if (o == null)
            return No(b == null ? PlayerMarket.Closed : "You offer nothing.");
        string name = names[who % names.Length], of = o.lot.name;
        int count = Half(o.lot.count);
        long sum = (long)count * o.price;
        PlayerMarketDeal deal = b.BuyFrom(Stranger + name, PlayerMarketService.Common, o.id, count, o.price, sum);
        string news = $"buys {PlayerMarketService.Pieces(count, of)} for {PlayerMarketService.Amount(sum)}";
        Done(deal, name, news);
        return ($"{name} {news}. {(deal.tax > 0 ? $"{PlayerMarketService.Amount(sum - deal.tax)} of it is yours" : "All of it is yours")}: the money and a message come within 20 seconds.", MessageType.Info);
    }

    private static (string, MessageType) Order()
    {
        PlayerMarketBook b = PlayerMarket.Book;
        CombatEntity me = AnimalDirector.LocalPlayer();
        string key = PlayerKeys.Of(me), name = b != null ? Next(b, true) : null, why = "No player of this machine is here.";
        InventoryItem stack = b != null && key != null ? Carried(b, InventoryManager.For(me), key, out why) : null;
        if (stack == null || name == null)
            return No(b == null ? PlayerMarket.Closed : why ?? "All places of the strangers are in use: send them away.");
        string kind = PlayerMarketGoods.KindOf(stack.itemScriptableObject);
        PlayerMarketGoods.CanOrder(ref kind, out string of);
        float worth = PlayerMarketGoods.LotOf(stack, 1, b.Now, false).worth;
        PlayerMarketUsual usual = b.Usual(kind, PlayerMarketService.Common, worth);
        // (Less than others ask, or the stranger would buy from them. When that is less than anybody may pay: so many that some are still wanted.)
        int price = usual.IsSure ? usual.price : Priced(worth * PlayerMarketRules.Fair), least = PlayerMarketService.LeastPrice(kind, 0f);
        List<PlayerMarketOffer> others = b.OffersOf(kind, PlayerMarketService.Common, null, 0f);
        price = Mathf.Max(least, others.Count > 0 ? Mathf.Min(price, others[0].price - 1) : price);
        int count = Mathf.Min(PlayerMarketRules.MostPieces, Half(stack.stackCurrent) + others.Where(o => o.price <= price).Sum(o => o.lot.count));
        long sum = (long)count * price, fee = b.Rules.OrderFee(sum);
        PlayerMarketDeal deal = b.Buy(Stranger + name, name, PlayerMarketService.Common, kind, of, PlayerMarketGoods.SortOf(kind), 0f, count, price, sum, true, fee);
        string news = (deal.count > 0 ? $"buys {PlayerMarketService.Pieces(deal.count, of)} for {PlayerMarketService.Amount(deal.sum)}" : "") + (deal.count > 0 && deal.id != 0 ? " and " : "") +
                      (deal.id != 0 ? $"orders {PlayerMarketService.Pieces(count - deal.count, of)} at {Each(price, count - deal.count)}" : "");
        Done(deal, name, news);
        return ($"{name} {news}.{(deal.id != 0 ? " Sell to them at the clerk." : "")}", MessageType.Info);
    }

    private static (string, MessageType) SendAway()
    {
        PlayerMarketBook b = PlayerMarket.Book;
        if (b == null)
            return No(PlayerMarket.Closed);
        b.Remove(IsStranger);
        PlayerMarket.Touch();
        return ("The strangers are gone. What is yours is still there.", MessageType.Info);
    }

    /// <summary>A stranger made a deal: whom it concerns hears of it as of any other, and next time it is another stranger.</summary>
    private static void Done(PlayerMarketDeal deal, string name, string news)
    {
        who++;
        PlayerMarketService.Made(deal, name, news);
        PlayerMarket.Touch();
    }

    private static string Each(int price, int count) => PlayerMarketService.Amount(price) + (count == 1 ? "" : " each");

    private static int Priced(double price) => (int)Math.Max(1d, Math.Min(PlayerMarketRules.DearestPiece, Math.Round(price)));

    // ------------------------------------------------------------------ things from nowhere

    /// <summary>The first of these that the market takes (null = it takes none: a project can bind them to items of its own).</summary>
    private static ItemSO First(IEnumerable<string> ids) => ids.Select(ItemDatabase.Item).FirstOrDefault(i => PlayerMarketGoods.WhyNot(i) == null);

    private static ItemSO Any(IEnumerable<string> ids) => First(ids.OrderBy(_ => Random.value));

    /// <summary>What a stranger has to sell: at each press another kind of thing.</summary>
    private static (ItemSO item, List<int> values, int count) Something(string maker)
    {
        for (int i = 0; i < 5; i++)
        {
            ItemSO item = null;
            float quality = Random.Range(0.45f, 0.95f);
            int kind = what++ % 5;
            switch (kind)
            {
                case 0: item = Any(plain); break;
                case 1: item = Own(); break;
                case 2: item = AnyDesign() is CraftDesign d ? Forge(d, maker, quality) : null; break;
                case 3: item = Any(spoils); break;
                case 4: item = Any(wears); break;
            }
            if (PlayerMarketGoods.WhyNot(item) != null)
                continue;
            int count = item.StackMax > 1 ? Random.Range(1, Mathf.Min(20, item.StackMax) + 1) : 1;
            return (item, kind == 4 ? Used(item) : Copies(item, count, quality), count);
        }
        return default;
    }

    /// <summary>What somebody ordered, as good as they want it.</summary>
    private static (ItemSO item, List<int> values, int count) Wished(PlayerMarketOrder o, string maker)
    {
        float quality = Mathf.Clamp01(Mathf.Max(0.7f, o.least + 0.05f));
        ItemSO item = PlayerMarketGoods.DesignOf(o.kind) is CraftDesign d ? Forge(d, maker, quality) : PlayerMarketGoods.ItemOf(o.kind);
        int count = item != null ? Mathf.Clamp(o.count, 1, Mathf.Max(1, item.StackMax)) : 0;
        return (item, Copies(item, count, quality), count);
    }

    /// <summary>One of the project's own items.</summary>
    private static ItemSO Own()
    {
        List<ItemDatabase.Entry> all = ItemDatabase.Instance != null ? ItemDatabase.Instance.items : null;
        for (int i = 0; i < 20 && all != null && all.Count > 0; i++)
        {
            ItemSO item = all[Random.Range(0, all.Count)].item;
            if (PlayerMarketGoods.WhyNot(item) == null)
                return item;
        }
        return null;
    }

    /// <summary>What the copies of a thing keep that are so good (null = they have no better and worse).</summary>
    private static List<int> Copies(ItemSO item, int count, float quality)
    {
        int code;
        switch (item)
        {
            case IHarvestedItem _: return HarvestItems.Codes(item, count, quality, HarvestMarks.None, 1d);
            case BrewedPotionSO _: code = BrewedPotionSO.Encode(1d, quality); break;
            case IAgriProduce _: code = AgriItemCode.Produce(quality, 0.5f, ProduceStage.Ripe, false); break;
            case IAnimalProductItem _: code = AnimalItemCode.Product(quality, 0); break;
            case AnimalFeedSO _: code = AnimalItemCode.Feed(quality); break;
            default: return null;
        }
        return Enumerable.Repeat(code, count).ToList();
    }

    /// <summary>One copy of something that wears, with a third of its uses gone.</summary>
    private static List<int> Used(ItemSO item) => item.MaxDurability > 1 ? new List<int> { Mathf.Max(1, item.MaxDurability * 2 / 3) } : null;

    // ------------------------------------------------------------------ a forged piece

    /// <summary>A design made of metal or wood; a weapon only when one can fight with it.</summary>
    private static CraftDesign AnyDesign()
    {
        CraftRules rules = CraftDatabase.Instance.Rules;
        List<CraftDesign> fit = rules.Designs.Where(d => d.kind != CraftDesignKind.Jewelry && d.components.Any(c => c != null && !c.supply && (c.kind == CraftPieceKind.Metal || c.kind == CraftPieceKind.Wood)) &&
                                                         (!d.IsWeaponLike || rules.TemplateOf(d) is WeaponSO w && WeaponSO.IsUsable(w.NormalAction))).ToList();
        return fit.Count > 0 ? fit[Random.Range(0, fit.Count)] : null;
    }

    /// <summary>A finished piece out of thin air: steel and ash, so well made. The numbers are the design's own.</summary>
    private static ItemSO Forge(CraftDesign d, string maker, float quality)
    {
        CraftRules rules = CraftDatabase.Instance.Rules;
        bool steel = d.components.Any(c => c != null && !c.supply && c.kind == CraftPieceKind.Metal);
        var r = new CraftedItemRecord
        {
            id = Guid.NewGuid().ToString("N"), designId = d.id, name = steel && d.Name.Length > 1 ? $"Steel {char.ToLowerInvariant(d.Name[0])}{d.Name.Substring(1)}" : d.Name, maker = maker, utc = DateTime.UtcNow.Ticks,
            quality = quality, tier = CraftEvaluator.TierName(quality), material = steel ? "steel" : "", inspected = true, weight = 1.5f, price = d.price * (0.3f + 1.4f * quality) + 10f, durability = Mathf.Max(1, d.durability),
            damageMin = d.damageMin, damageMax = d.damageMax, critChance = d.critChance, critMultiplier = d.critMultiplier, knockback = d.knockback, toolDamage = d.toolDamage, defense = d.defense, magicDefense = d.magicDefense,
        };
        foreach (CraftComponentSpec c in d.components)
        {
            if (c == null || c.supply || c.kind != CraftPieceKind.Metal && c.kind != CraftPieceKind.Wood)
                continue;
            double length = Math.Max(20f, (c.shape.lengthMin + c.shape.lengthMax) * 0.5f);
            double width = c.shape.profile.Count > 0 ? Math.Max(4f, c.shape.profile.Max(p => p.width)) : 30, thickness = c.shape.profile.Count > 0 ? Math.Max(2f, c.shape.profile.Max(p => p.thickness)) : 6;
            CraftPiece part = c.kind == CraftPieceKind.Metal ? CraftDefaults.Bar(rules, length, width, thickness, ("iron", 0.994), ("carbon", 0.006)) : CraftDefaults.WoodBlank(rules, "ash", length, width, thickness);
            if (part == null)
                continue;
            part.intentDesign = d.id;
            part.intentRole = c.role;
            for (int i = 0; i < Mathf.Max(1, c.count); i++)
                r.componentJson.Add(JsonUtility.ToJson(part));
        }
        return CraftItems.Build(rules, r);
    }
}
#endif
