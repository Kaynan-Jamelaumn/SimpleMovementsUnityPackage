using System;
using System.Collections.Generic;
using System.Linq;
using GameNet;
using UnityEngine;

/// <summary>
/// The pages the clerk shows: what is on offer, one good, what the player could sell, their own offers and orders, what waits for them. All of it is text from
/// the book; nothing an offer names is made to show it, and nobody's key is ever in it.
/// </summary>
public static partial class PlayerMarketService
{
    private static PlayerMarketAnswer Page(CombatEntity player, string key, string place, PlayerMarketQuestion q)
    {
        PlayerMarketBook book = PlayerMarket.Book;
        if (book == null)
            return new PlayerMarketAnswer { closed = PlayerMarket.Closed };
        PlayerMarketSettings s = PlayerMarketSettings.Instance;
        PlayerMarketBox box = book.Box(key, place);
        var a = new PlayerMarketAnswer
        {
            show = q.show ?? "", currency = s.Money.NetworkKey, fee = s.fee, tax = s.tax, feeOnOrders = s.feeOnOrders, orders = s.orders, own = book.CountOf(key), mostOwn = book.Rules.mostOfOne,
            waiting = box == null ? 0 : box.lots.Count + (box.money > 0 ? 1 : 0), wanted = book.Orders.Where(o => o.place == place && o.owner != key).Select(o => o.kind).Distinct().Count(),
            alone = !NetAuthority.IsNetworked, bagIsLost = !PersistenceHooks.ServerManaged,
        };
        switch (q.show)
        {
            case PlayerMarketPages.Good: GoodPage(a, book, key, place, q); break;
            case PlayerMarketPages.Bag: BagPage(a, book, player, key, place); break;
            case PlayerMarketPages.Mine: MinePage(a, book, key, place); break;
            case PlayerMarketPages.Box: BoxPage(a, box); break;
            case PlayerMarketPages.Wanted: GoodsPage(a, book, player, key, place, q, true); break;
            default: GoodsPage(a, book, player, key, place, q, false); break;
        }
        if (!string.IsNullOrEmpty(q.kind) && (q.show == PlayerMarketPages.Goods || q.show == PlayerMarketPages.Wanted))
            GoodPage(a, book, key, place, q);
        return a;
    }

    /// <summary>The rows from one on. (Somebody bought the last things of the last page: then the page before it.)</summary>
    private static List<T> Part<T>(List<T> all, ref int from)
    {
        from = Mathf.Clamp(from, 0, Mathf.Max(0, (all.Count - 1) / PlayerMarketPages.Length * PlayerMarketPages.Length));
        return all.GetRange(from, Mathf.Min(PlayerMarketPages.Length, all.Count - from));
    }

    /// <summary>The window lets nobody write more than this: more is not looked for either.</summary>
    private const int LongestSearch = 40;

    /// <summary>The words somebody looks for.</summary>
    internal static string[] Words(string search)
    {
        search ??= "";
        return search.Substring(0, Math.Min(LongestSearch, search.Length)).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Does a text hold every word that is looked for ("steel sw")?</summary>
    internal static bool Matches(string text, string[] words)
    {
        foreach (string word in words)
            if ((text ?? "").IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0)
                return false;
        return true;
    }

    // ------------------------------------------------------------------ all goods

    /// <summary>What is for sale - or (<paramref name="wanted"/>) what others have ordered: first what the player could bring from their bag.</summary>
    private static void GoodsPage(PlayerMarketAnswer a, PlayerMarketBook book, CombatEntity player, string key, string place, PlayerMarketQuestion q, bool wanted)
    {
        var rows = new Dictionary<string, PlayerMarketGoodRow>();
        var newest = new Dictionary<string, long>();
        PlayerMarketGoodRow Row(string kind, string name, string sort, long id)
        {
            if (!rows.TryGetValue(kind, out PlayerMarketGoodRow r))
                rows[kind] = r = new PlayerMarketGoodRow { kind = kind, name = name, sort = sort };
            newest[kind] = newest.TryGetValue(kind, out long last) ? Math.Max(last, id) : id;
            return r;
        }
        string[] looked = Words(q.search);
        bool Shown(string name, string words, string sort) =>
            (string.IsNullOrEmpty(q.sort) || string.Equals(sort, q.sort, StringComparison.OrdinalIgnoreCase)) && (looked.Length == 0 || Matches(name + " " + words, looked));
        foreach (PlayerMarketOffer o in book.Offers)
        {
            if (o.place != place || !book.CanBeHad(o))
                continue;
            string name = PlayerMarketGoods.NameOf(o.lot.kind, o.lot.name);
            if (!Shown(name + " " + o.lot.name, o.lot.words, o.lot.sort))
                continue;
            PlayerMarketGoodRow r = Row(o.lot.kind, name, o.lot.sort, o.id);
            if (r.count == 0 || o.price < r.from)
            {
                r.from = o.price;
                r.look = o.lot.look;
            }
            r.count += o.lot.count;
            if (o.owner == key)
                r.mine += o.lot.count;
        }
        foreach (PlayerMarketOrder o in book.Orders)
        {
            string name = PlayerMarketGoods.NameOf(o.kind, o.name);
            if (o.place != place || o.owner == key && wanted || !Shown(name, "", o.sort) || !wanted && !rows.ContainsKey(o.kind))
                continue;
            PlayerMarketGoodRow r = Row(o.kind, name, o.sort, o.id);
            r.pays = Math.Max(r.pays, o.price);
            r.wanted += o.count;
        }
        IEnumerable<PlayerMarketGoodRow> sorted = rows.Values.OrderBy(r => r.name, StringComparer.OrdinalIgnoreCase);
        if (wanted)
        {
            Dictionary<string, int> carried = Carried(player);
            foreach (PlayerMarketGoodRow r in rows.Values)
                r.have = carried.TryGetValue(r.kind, out int n) ? n : 0;
            sorted = sorted.Where(r => r.wanted > 0).OrderByDescending(r => r.have > 0).ThenByDescending(r => (long)r.pays * r.wanted);
        }
        else if (q.order == PlayerMarketPages.Cheapest)
            sorted = sorted.OrderBy(r => r.from);
        else if (q.order == PlayerMarketPages.Newest)
            sorted = sorted.OrderByDescending(r => newest[r.kind]);
        List<PlayerMarketGoodRow> all = sorted.ToList();
        a.from = q.from;
        a.all = all.Count;
        a.goods = Part(all, ref a.from);
    }

    /// <summary>What a player carries of each kind of thing that can be sold.</summary>
    private static Dictionary<string, int> Carried(CombatEntity player)
    {
        var all = new Dictionary<string, int>();
        InventoryManager bag = InventoryManager.For(player);
        if (bag != null)
            foreach (InventoryItem stack in bag.GetBagItems())
                if (PlayerMarketGoods.WhyNot(stack) == null)
                {
                    string kind = PlayerMarketGoods.KindOf(stack.itemScriptableObject);
                    all[kind] = (all.TryGetValue(kind, out int n) ? n : 0) + stack.stackCurrent;
                }
        return all;
    }

    // ------------------------------------------------------------------ one good

    private static void GoodPage(PlayerMarketAnswer a, PlayerMarketBook book, string key, string place, PlayerMarketQuestion q)
    {
        PlayerMarketGoodPage p = a.good;
        PlayerMarketSettings s = PlayerMarketSettings.Instance;
        p.kind = q.kind ?? "";
        if (!IsKind(book, p.kind))
            return;
        List<PlayerMarketOffer> offers = book.OffersOf(p.kind, place);
        List<PlayerMarketOrder> orders = book.OrdersOf(p.kind, place);
        string known = offers.Count > 0 ? offers[0].lot.name : orders.Count > 0 ? orders[0].name : "", name = "";
        // (A client wrote the kind. What stands here is known; for anything else the game is asked whether there is such a thing.)
        p.canOrder = s.orders && PlayerMarketGoods.CanOrder(ref p.kind, out name);
        p.name = PlayerMarketGoods.NameOf(p.kind, known.Length > 0 ? known : name);

        // (What is all alike is bought by number: at the same price it is one line, whoever sells it.)
        var rows = new List<PlayerMarketOfferRow>();
        var alike = new Dictionary<int, PlayerMarketOfferRow>();
        foreach (PlayerMarketOffer o in offers)
        {
            bool mine = o.owner == key, plain = o.lot.IsPlain && !mine;
            if (plain && alike.TryGetValue(o.price, out PlayerMarketOfferRow same))
            {
                same.count += o.lot.count;
                if (same.by.Length > 0 && same.by != o.by)
                    same.by = "several players";
                continue;
            }
            var row = new PlayerMarketOfferRow
            {
                id = plain ? 0 : o.id, price = o.price, count = o.lot.count, name = o.lot.name, words = o.lot.words, about = o.lot.about, look = o.lot.look, worth = o.lot.worth,
                mine = mine, by = s.showNames ? o.by : "",
            };
            rows.Add(row);
            if (plain)
                alike[o.price] = row;
        }
        p.from = q.fromOffer;
        p.all = rows.Count;
        p.offers = Part(rows, ref p.from);
        p.look = offers.Count > 0 ? offers[0].lot.look : "";

        foreach (PlayerMarketOrder o in orders)
        {
            p.wanted += o.count;
            PlayerMarketOfferRow last = p.orders.Count > 0 ? p.orders[p.orders.Count - 1] : null;
            bool mine = o.owner == key;
            if (last != null && last.price == o.price && last.least == o.least && !last.mine && !mine && !s.showNames)
                last.count += o.count;
            else if (p.orders.Count < PlayerMarketPages.Length)
                p.orders.Add(new PlayerMarketOfferRow { id = o.id, price = o.price, count = o.count, name = o.name, least = o.least, mine = mine, by = s.showNames ? o.by : "" });
        }
        // (Of things that are not alike - swords - the usual price is told for each piece, by what it is worth: see the rows.)
        bool each = PlayerMarketGoods.Grades(p.kind).Count > 0;
        PlayerMarketUsual u = each ? new PlayerMarketUsual() : book.Usual(p.kind, place);
        (p.usual, p.last, p.sales) = (u.price, u.last, u.sales);
        if (each)
            foreach (PlayerMarketOfferRow r in p.offers)
            {
                PlayerMarketUsual such = book.Usual(p.kind, place, r.worth);
                r.usual = such.IsSure ? such.price : 0;
            }
    }

    // ------------------------------------------------------------------ what the player could sell

    private static void BagPage(PlayerMarketAnswer a, PlayerMarketBook book, CombatEntity player, string key, string place)
    {
        InventoryManager inventory = InventoryManager.For(player);
        if (inventory == null)
            return;
        foreach (InventoryItem stack in inventory.GetBagItems())
        {
            InventorySlotRef slot = inventory.SlotRefOf(inventory.FindSlotHolding(stack.gameObject));
            var row = new PlayerMarketBagRow { area = (int)slot.Area, index = slot.index, count = stack.stackCurrent, name = stack.itemScriptableObject.Name, item = ItemDatabase.Id(stack.itemScriptableObject) ?? "" };
            row.reason = PlayerMarketGoods.WhyNot(stack) ?? "";
            if (row.reason.Length == 0)
                Look(row, book, stack, key, place);
            a.bag.Add(row);
        }
        a.bag = a.bag.OrderBy(r => r.reason.Length > 0).ThenBy(r => r.name, StringComparer.OrdinalIgnoreCase).ToList();
        a.all = a.bag.Count;
    }

    /// <summary>What the clerk says to a stack that may be sold: what is special about it, what others ask and pay.</summary>
    private static void Look(PlayerMarketBagRow row, PlayerMarketBook book, InventoryItem stack, string key, string place)
    {
        PlayerMarketGoods.BestFirst(stack);
        PlayerMarketLot lot = PlayerMarketGoods.LotOf(stack, stack.stackCurrent, book.Now, false);
        row.kind = lot.kind;
        row.name = PlayerMarketCatalogue.NameOf(lot.kind) ?? row.name;
        row.words = lot.words;
        row.worth = lot.worth;
        List<PlayerMarketOffer> others = book.OffersOf(lot.kind, place, key);
        PlayerMarketOffer like = others.Find(o => lot.IsPlain ? o.lot.IsPlain : !o.lot.special && !lot.special && Math.Abs(o.lot.quality - lot.quality) < 0.1f);
        row.lowest = like != null ? like.price : 0;
        PlayerMarketUsual u = book.Usual(lot.kind, place, lot.worth);
        (row.usual, row.sales) = (u.price, u.sales);
        // Proposed: what the cheapest one like it costs - unless that is a bait, far below what such things fetch. Else the usual price, else what is fair.
        double fair = Math.Round(lot.worth * (PlayerMarketGoods.DesignOf(lot.kind) != null ? PlayerMarketRules.FairForMade : PlayerMarketRules.Fair));
        row.price = row.lowest > 0 && row.lowest >= (u.IsSure ? u.price : fair) * 0.75 ? row.lowest : u.IsSure ? u.price : (int)Math.Max(1d, Math.Min(PlayerMarketRules.DearestPiece, fair));

        // Who would take it at once: with ten pelts of which six are good, six go to somebody who ordered good ones.
        if (lot.special || book.OrdersOf(lot.kind, place, key).Count == 0)
            return;
        int most = 0;
        float before = float.NaN;
        for (int n = lot.count; n > most; n--)
        {
            float quality = PlayerMarketGoods.QualityOfBest(stack, n);
            if (quality == before)
                continue;   // (the same people would take them)
            before = quality;
            int sold = book.Bids(lot.kind, place, n, key, quality).count;
            if (sold <= most)
                continue;
            most = sold;
            row.bids.Clear();
            int left = sold;
            foreach (PlayerMarketOrder o in book.OrdersOf(lot.kind, place, key, quality))
            {
                int take = Math.Min(left, o.count);
                if (take <= 0)
                    break;
                left -= take;
                PlayerMarketBid last = row.bids.Count > 0 ? row.bids[row.bids.Count - 1] : null;
                if (last != null && last.price == o.price)
                    last.count += take;
                else
                    row.bids.Add(new PlayerMarketBid { price = o.price, count = take });
            }
        }
    }

    // ------------------------------------------------------------------ the player's own

    private static void MinePage(PlayerMarketAnswer a, PlayerMarketBook book, string key, string place)
    {
        foreach (PlayerMarketOffer o in book.Offers)
            if (o.owner == key && o.place == place)
                a.mine.Add(new PlayerMarketMineRow { id = o.id, kind = o.lot.kind, name = PlayerMarketCatalogue.NameOf(o.lot.kind) ?? o.lot.name, words = o.lot.words, look = o.lot.look, price = o.price, count = o.lot.count, first = o.first, left = book.Left(o.at) });
        foreach (PlayerMarketOrder o in book.Orders)
            if (o.owner == key && o.place == place)
                a.mine.Add(new PlayerMarketMineRow { id = o.id, order = true, kind = o.kind, name = PlayerMarketCatalogue.NameOf(o.kind) ?? o.name, price = o.price, count = o.count, first = o.first, left = book.Left(o.at), least = o.least });
        a.mine = a.mine.OrderBy(m => m.order).ThenBy(m => m.name, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.id).ToList();
        a.all = a.mine.Count;
    }

    private static void BoxPage(PlayerMarketAnswer a, PlayerMarketBox box)
    {
        if (box == null)
            return;
        a.money = box.money;
        foreach (PlayerMarketLot l in box.lots)
            a.box.Add(new PlayerMarketBoxRow { kind = l.kind, name = PlayerMarketCatalogue.NameOf(l.kind) ?? l.name, words = l.words, look = l.look, count = l.count });
        for (int i = box.news.Count - 1; i >= 0; i--)
            a.news.Add(PlayerMarketPlayers.InWords(box.news[i]));
        a.all = a.box.Count;
    }
}
