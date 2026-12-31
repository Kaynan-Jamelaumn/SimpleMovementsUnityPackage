using System;
using System.Collections.Generic;
using System.Linq;
using GameNet;
using GameNet.Persistence;
using GameNet.Security;
using UnityEngine;

/// <summary>
/// The clerk's work, where the game rules run: puts up, sells, buys, orders, takes back, hands over - and shows the pages (PlayerMarketService.Pages.cs). The
/// window only says which slot, which offer, how many and what price it saw; everything else is looked up here. How goods and money get in and out safely is
/// <see cref="PlayerMarketFlows"/>' business, who trades with whom is the book's (<see cref="PlayerMarketBook"/>).
/// </summary>
public static partial class PlayerMarketService
{
    /// <summary>What a question can ask to be done (<see cref="PlayerMarketQuestion.act"/>).</summary>
    public const string PutUp = "sell", SellNow = "now", Buy = "buy", BuyFrom = "from", OrderIt = "order", NewPrice = "price", TakeBack = "cancel", Collect = "take";
    /// <summary>The market all clerks share. (The book can keep several: each lot, order and box says in which it is.)</summary>
    internal const string Common = "";
    /// <summary>With saved characters everything handed out is written to disk first: so many at once, and so many a second, for all players together.</summary>
    private const double WritesAtOnce = 4d, WritesPerSecond = 3d;
    private const int MostRemembered = 1000;

    private static readonly Dictionary<string, PlayerMarketAnswer> last = new Dictionary<string, PlayerMarketAnswer>();
    private static readonly Queue<string> remembered = new Queue<string>();
    private static ValueMoveBudget writes;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    internal static void Forget()
    {
        last.Clear();
        remembered.Clear();
        writes = null;
    }

    /// <summary>Answers a window's question.</summary>
    public static string Answer(CombatEntity player, string question)
    {
        PlayerMarketQuestion q = null;
        try
        {
            q = string.IsNullOrEmpty(question) ? null : JsonUtility.FromJson<PlayerMarketQuestion>(question);
        }
        catch (Exception)
        {
            // (Whoever wrote that: it is no question. The first page is shown all the same.)
        }
        return JsonUtility.ToJson(Answer(player, q ?? new PlayerMarketQuestion()));
    }

    public static PlayerMarketAnswer Answer(CombatEntity player, PlayerMarketQuestion q)
    {
        if (player == null)
            return new PlayerMarketAnswer { closed = "Nobody is there." };
        if (PlayerMarket.Book == null)
            return new PlayerMarketAnswer { closed = PlayerMarket.Closed };
        string key = PlayerKeys.Of(player);
        if (key == null)
            return new PlayerMarketAnswer { closed = "You play without a character of your own, so nothing can be kept for you here. Is it in the game in another window already? Leave, and choose another one." };
        PlayerMarketAnswer done = null;
        if (!string.IsNullOrEmpty(q.act))
        {
            // (A lost answer is asked for again: the same click never does anything twice.)
            string click = string.IsNullOrEmpty(q.click) || q.click.Length > 64 ? null : q.click;
            if (click != null && last.TryGetValue(key, out PlayerMarketAnswer before) && before.click == click)
                done = before;
            else
            {
                done = new PlayerMarketAnswer { click = click ?? "" };
                done.message = Do(player, key, q, out done.done);
                if (click != null)
                    Remember(key, done);
            }
        }
        PlayerMarketAnswer page = Page(player, key, Common, q);
        if (done != null)
        {
            page.message = done.message;
            page.done = done.done;
            page.click = done.click;
        }
        return page;
    }

    private static void Remember(string key, PlayerMarketAnswer done)
    {
        if (!last.ContainsKey(key))
            remembered.Enqueue(key);
        last[key] = done;
        while (remembered.Count > MostRemembered)
            last.Remove(remembered.Dequeue());
    }

    private static string Do(CombatEntity player, string key, PlayerMarketQuestion q, out bool done)
    {
        done = false;
        switch (q.act)
        {
            case PutUp: return Sell(player, key, q, false, out done);
            case SellNow: return Sell(player, key, q, true, out done);
            case Buy: return BuyByNumber(player, key, q, out done);
            case BuyFrom: return BuyOne(player, key, q, out done);
            case OrderIt: return Order(player, key, q, out done);
            case NewPrice: return Reprice(player, key, q, out done);
            case TakeBack: return Cancel(player, key, q, out done);
            case Collect: return Take(player, key, out done);
        }
        return "That cannot be done here.";
    }

    // ------------------------------------------------------------------ words and numbers

    private static CurrencyDefinition Money => PlayerMarketSettings.Instance != null ? PlayerMarketSettings.Instance.Money : CurrencyDefinition.Default;

    internal static string Amount(long sum) => Money.Format((int)Math.Max(0L, Math.Min(int.MaxValue, sum)));

    internal static string Pieces(int count, string name) => count == 1 ? name : $"{count:#,0} {name}";

    /// <summary>
    /// Is a kind that a client wrote one the window can name, or one that stands in the book or was sold there? Anything else is not even looked up: from some ids
    /// things are made that nobody ever had, with whatever name stands in them.
    /// </summary>
    private static bool IsKind(PlayerMarketBook book, string kind) =>
        PlayerMarketCatalogue.Has(kind) || book.Offers.Any(o => o.lot.kind == kind) || book.Orders.Any(o => o.kind == kind) || book.Save.prices.Any(p => p.kind == kind);

    private static string Are(int count) => count == 1 ? "is" : "are";

    /// <summary>Why nobody can pay so much for so many (null = somebody can).</summary>
    private static string TooMuch(int count, int price)
    {
        if (count <= 0)
            return "How many?";
        if (count > PlayerMarketRules.MostPieces)
            return $"No more than {PlayerMarketRules.MostPieces:#,0} at once.";
        if (price <= 0)
            return "At what price?";
        return price > PlayerMarketRules.DearestPiece || (long)count * price > Math.Min(int.MaxValue, (long)Money.MaxAmount) ? "Nobody can pay that much." : null;
    }

    private static string NoRoom(PlayerMarketBook book, string key) => book.CountOf(key) >= book.Rules.mostOfOne
        ? $"All your {book.Rules.mostOfOne} places are in use: offers, orders, and things that wait for you. Take something back first." : "The player market is full. Come back later.";

    /// <summary>The least somebody may offer for a thing in an order: what a merchant pays for one just good enough. For less nobody would bring it.</summary>
    internal static int LeastPrice(string kind, float least) => (int)Math.Max(1d, Math.Round(PlayerMarketGoods.WorthOf(kind, least) * PlayerMarketRules.Merchant));

    // ------------------------------------------------------------------ in and out

    /// <summary>Puts what found no place into a player's box, in the world it came from. False = that world is not open any more.</summary>
    private static bool Keep(string world, string key, PlayerMarketBox what)
    {
        PlayerMarketBook book = PlayerMarket.BookOf(world);
        if (book == null)
            return false;
        foreach (PlayerMarketLot lot in what.lots)
            book.PutBack(key, Common, lot, 0);
        book.PutBack(key, Common, null, what.money);
        PlayerMarket.Touch();
        return true;
    }

    /// <summary>
    /// Goods and money leave a player, and the book does something with them - at once, or in a moment, when a database has answered. By then the player may
    /// be gone: nothing of them is touched in <paramref name="act"/>, which returns why it could not be done (null = it is).
    /// </summary>
    private static PlayerMarketFlow In(CombatEntity player, string key, InventoryItem stack, PlayerMarketLot lot, long pay, Func<PlayerMarketBook, PlayerMarketLot, string> act, Func<string> told)
    {
        string world = PlayerMarket.World;
        if (pay > int.MaxValue)
            return PlayerMarketFlow.No($"You need {Amount(pay)}.");
        return PlayerMarketFlows.In(player, key, Money, stack, lot, (int)pay, goods =>
        {
            PlayerMarketBook book = PlayerMarket.BookOf(world);
            if (book == null)
                return "The player market has closed.";
            string why;
            int before = book.Revision;
            try
            {
                why = act(book, goods);
            }
            catch (Exception e)
            {
                // (Something failed after the book had it, a line of news: it is done all the same. Else the player would get it back, and the book has it too.)
                Debug.LogException(e);
                why = book.Revision == before ? "Something went wrong." : null;
            }
            PlayerMarket.Touch();
            return why;
        }, what => Keep(world, key, what), told);
    }

    /// <summary>
    /// Hands over what waits in a player's box: some lots and so much money, as far as there is room (<paramref name="lots"/> null = everything).
    /// <paramref name="after"/>: it follows a deed of the player, or comes by itself, and is not counted as one more.
    /// </summary>
    private static PlayerMarketFlow Out(CombatEntity player, string key, List<PlayerMarketLot> lots, long money, bool after)
    {
        string world = PlayerMarket.World;
        return PlayerMarketFlows.Out(player, key, Money, () =>
        {
            PlayerMarketBook book = PlayerMarket.BookOf(world);
            PlayerMarketBox box = book?.Box(key, Common);
            if (box == null)
                return null;
            var what = new PlayerMarketBox { owner = key };
            if (lots == null)
                (lots, money) = (box.lots.ToList(), box.money);
            // (The purse and one write of the world take no more than this.)
            what.money = book.TakeOut(key, Common, Math.Min(int.MaxValue, money));
            foreach (PlayerMarketLot lot in lots)
                if (book.TakeOut(key, Common, lot, lot.count) is PlayerMarketLot part)
                {
                    what.lots.Add(part);
                    try
                    {
                        PlayerMarketGoods.Age(part, book.Now);
                    }
                    catch (Exception e)
                    {
                        // (It is out of the box already: it goes to the player as old as it was.)
                        Debug.LogException(e);
                    }
                }
            PlayerMarket.Touch();
            return what;
        }, what => Keep(world, key, what), MayWrite, PlayerMarket.WriteNow, after);
    }

    /// <summary>
    /// May something be handed out now that has to be on disk first? It stops the game for some milliseconds, so there is a limit for all players together:
    /// who comes too fast finds it in the box.
    /// </summary>
    private static string MayWrite() => (writes ??= new ValueMoveBudget(MonotonicClock.NowMs, WritesAtOnce, WritesPerSecond)).TryStart(0) ? null : "One moment...";

    /// <summary>What a deal brought to a player goes to them at once; what cannot waits (as an addition to a sentence: empty = they have it all).</summary>
    private static string HandOver(CombatEntity player, string key, PlayerMarketDeal deal)
    {
        if (deal.lots.Count == 0 && deal.money <= 0)
            return "";
        PlayerMarketFlow f = Out(player, key, deal.lots, deal.money, true);
        bool all = f.done && f.rest.lots.Count == 0 && f.rest.money <= 0;
        return all ? "" : $" {(f.done ? "The rest" : "It")} waits for you here. ({f.text})";
    }

    /// <summary>A deal was made: the others hear of it, and who runs the server can read of it.</summary>
    internal static void Made(PlayerMarketDeal deal, string who, string what)
    {
        PlayerMarket.Note($"{who} {what}");
        foreach ((string owner, PlayerMarketNews news) in deal.others)
            PlayerMarketPlayers.Heard(owner, news);
    }

    /// <summary>How many of a thing have room in a player's bag.</summary>
    internal static int Fits(InventoryManager bag, ItemSO item, int count)
    {
        if (bag == null || item == null)
            return 0;
        if (bag.HasEnoughSpace(item, count))
            return count;
        int least = 0, most = count - 1;
        while (least < most)
        {
            int half = least + (most - least + 1) / 2;
            if (bag.HasEnoughSpace(item, half))
                least = half;
            else
                most = half - 1;
        }
        return least;
    }

    /// <summary>Why so many cannot go into a player's bag (null = they can). Who has no room buys nothing: the market is no storehouse.</summary>
    private static string NoSpace(CombatEntity player, string item, int count)
    {
        ItemSO known = ItemDatabase.Item(item);
        if (known == null)
            return "This game does not know it any more.";
        int fits = Fits(InventoryManager.For(player), known, count);
        return fits >= count ? null : fits > 0 ? $"You have room for {fits:#,0} only." : "You have no room for it.";
    }

    // ------------------------------------------------------------------ selling

    /// <summary>Puts pieces of a stack up at a price - or sells them at once to those who ordered such things.</summary>
    private static string Sell(CombatEntity player, string key, PlayerMarketQuestion q, bool now, out bool done)
    {
        done = false;
        PlayerMarketBook book = PlayerMarket.Book;
        InventoryManager bag = InventoryManager.For(player);
        if (bag == null || !bag.IsAuthoritative)
            return "You have no bag.";
        InventorySlot slot = bag.SlotAt(new InventorySlotRef((InventoryArea)q.area, q.index));
        InventoryItem stack = slot != null && slot.heldItem != null ? slot.heldItem.GetComponent<InventoryItem>() : null;
        if (stack == null || stack.itemScriptableObject == null || ItemDatabase.Id(stack.itemScriptableObject) != q.item)
            return "That is not there any more.";
        int count = q.count, price = q.price;
        if (count > stack.stackCurrent)
            return $"You have only {stack.stackCurrent:#,0} in that stack.";
        string why = count <= 0 ? "How many?" : PlayerMarketFlows.WhyNotLeave(bag, stack, count);
        if (why != null)
            return why;

        ItemSO item = stack.itemScriptableObject;
        string name = item.Name, by = PartySystem.NameOf(player);
        PlayerMarketGoods.BestFirst(stack);
        PlayerMarketLot lot = PlayerMarketGoods.LotOf(stack, count, book.Now);
        PlayerMarketQuote bids = lot.special ? new PlayerMarketQuote() : book.Bids(lot.kind, Common, count, key, lot.quality, now ? 0 : price);
        if (now)
        {
            if (bids.count < count)
                return bids.count > 0 ? $"Only {bids.count:#,0} {Are(bids.count)} wanted now." : "Nobody wants it just now.";
            if (bids.sum < q.sum)
                return $"It brings only {Amount(bids.sum)} now.";
            price = bids.dearest;
        }
        why = TooMuch(count, price);
        if (why != null)
            return why;
        int stays = count - bids.count;
        if (stays > 0 && !book.HasRoom(key))
            return NoRoom(book, key);
        if (!PlayerMarketGoods.Keep(item))
            return "That cannot be kept here just now. Try again later.";

        long fee = now ? 0 : book.Rules.Fee((long)stays * price);
        PlayerMarketDeal deal = null;
        PlayerMarketFlow f = In(player, key, stack, lot, fee, (b, goods) =>
        {
            deal = b.Sell(key, by, Common, goods, price, !now, fee);
            Made(deal, by, (deal.count > 0 ? $"sells {Pieces(deal.count, name)} for {Amount(deal.sum)}" : "") + (deal.count > 0 && deal.id != 0 ? " and " : "")
                + (deal.id != 0 ? $"puts up {Pieces(count - deal.count, name)} at {Amount(price)} each" : deal.count == 0 ? $"finds no place for {Pieces(count, name)}" : ""));
            return null;
        }, () => deal.count > 0 ? $"Your {Pieces(count, name)} reached the player market: what {(count == 1 ? "it" : "they")} brought waits for you there." : $"Your {Pieces(count, name)} {Are(count)} for sale at the player market now.");
        if (!f.done)
            return f.text;
        done = true;

        string text = "";
        int waits = count - deal.count;
        if (deal.count > 0)
            text = $"Sold: {Pieces(deal.count, name)} for {Amount(deal.sum)}{(deal.tax > 0 ? $", {Amount(deal.sum - deal.tax)} of it yours" : "")}. ";
        if (deal.id != 0)
            text += $"{Pieces(waits, name)} {Are(waits)} for sale at {Amount(price)}{(waits == 1 ? "" : " each")}{(deal.fee > 0 ? $". The fee was {Amount(deal.fee)}" : "")}.";
        else if (waits > 0)
            text += NoRoom(book, key);
        return text.TrimEnd() + HandOver(player, key, deal);
    }

    // ------------------------------------------------------------------ buying

    /// <summary>Buys so many of what is all alike, from the cheapest offers on.</summary>
    private static string BuyByNumber(CombatEntity player, string key, PlayerMarketQuestion q, out bool done)
    {
        done = false;
        PlayerMarketBook book = PlayerMarket.Book;
        string kind = q.kind ?? "";
        List<PlayerMarketOffer> there = book.OffersOf(kind, Common, key, 0f, true);
        if (there.Count == 0)
            return "Somebody was quicker: they are gone.";
        string name = there[0].lot.name, item = there[0].lot.item, sort = there[0].lot.sort, by = PartySystem.NameOf(player);
        PlayerMarketQuote quote = book.Quote(kind, Common, q.count, key, 0f, true);
        if (quote.count < q.count)
            return $"Only {quote.count:#,0} {Are(quote.count)} left.";
        string why = TooMuch(quote.count, quote.dearest) ?? Changed(quote.sum, q.sum) ?? NoSpace(player, item, quote.count);
        if (why != null)
            return why;
        PlayerMarketDeal deal = null;
        PlayerMarketFlow f = In(player, key, null, null, quote.sum, (b, _) =>
        {
            deal = b.Buy(key, by, Common, kind, name, sort, 0f, quote.count, quote.dearest, quote.sum, false);
            Made(deal, by, Bought(deal, name));
            return null;
        }, () => LateBuy(deal, name));
        return Bought(player, key, f, deal, name, out done);
    }

    /// <summary>Buys from one certain offer.</summary>
    private static string BuyOne(CombatEntity player, string key, PlayerMarketQuestion q, out bool done)
    {
        done = false;
        PlayerMarketBook book = PlayerMarket.Book;
        PlayerMarketOffer o = book.Offer(q.id);
        if (o == null || o.place != Common || !book.CanBeHad(o))
            return "Somebody was quicker: it is gone.";
        if (o.owner == key)
            return "That is your own.";
        if (q.count > o.lot.count)
            return $"Only {o.lot.count:#,0} {Are(o.lot.count)} left.";
        long id = q.id, sum = (long)o.price * q.count;
        int count = q.count, price = o.price;
        string name = o.lot.name, by = PartySystem.NameOf(player);
        string why = TooMuch(count, price) ?? Changed(sum, q.sum) ?? NoSpace(player, o.lot.item, count);
        if (why != null)
            return why;
        PlayerMarketDeal deal = null;
        PlayerMarketFlow f = In(player, key, null, null, sum, (b, _) =>
        {
            deal = b.BuyFrom(key, Common, id, count, price, sum);
            Made(deal, by, Bought(deal, name));
            return null;
        }, () => LateBuy(deal, name));
        return Bought(player, key, f, deal, name, out done);
    }

    /// <summary>Cheaper than the player was shown is simply paid; dearer they see first.</summary>
    private static string Changed(long now, long shown) => now > shown ? $"The price changed: it is {Amount(now)} now." : null;

    private static string Bought(PlayerMarketDeal deal, string name) => deal.count > 0 ? $"buys {Pieces(deal.count, name)} for {Amount(deal.sum)}" : $"comes too late for {name}";

    private static string LateBuy(PlayerMarketDeal deal, string name) => deal.count > 0
        ? $"You bought {Pieces(deal.count, name)}: {(deal.count == 1 ? "it waits" : "they wait")} for you at the player market." : $"{name}: somebody was quicker. Your money waits for you at the player market.";

    private static string Bought(CombatEntity player, string key, PlayerMarketFlow f, PlayerMarketDeal deal, string name, out bool done)
    {
        done = f.done && deal.count > 0;
        if (!f.done)
            return f.text;
        return (deal.count > 0 ? $"You bought {Pieces(deal.count, name)} for {Amount(deal.sum)}." : "Somebody was quicker: they are gone.") + HandOver(player, key, deal);
    }

    // ------------------------------------------------------------------ ordering

    /// <summary>Orders so many of a good, for so much each: what is offered for that or less is bought at once, the rest waits for whoever brings it.</summary>
    private static string Order(CombatEntity player, string key, PlayerMarketQuestion q, out bool done)
    {
        done = false;
        PlayerMarketBook book = PlayerMarket.Book;
        if (!PlayerMarketSettings.Instance.orders)
            return "Nothing can be ordered here.";
        string kind = q.kind, by = PartySystem.NameOf(player), name = "";
        if (!IsKind(book, kind) || !PlayerMarketGoods.CanOrder(ref kind, out name))
            return "That cannot be ordered.";
        int count = q.count, price = q.price;
        string why = TooMuch(count, price);
        if (why != null)
            return why;
        float least = PlayerMarketGoods.Grades(kind).Count > 0 && q.least > 0f ? Mathf.Min(1f, q.least) : 0f;
        int merchants = LeastPrice(kind, least);
        if (price < merchants)
            return $"Any merchant pays {Amount(merchants)} for it: nobody would bring it for less.";
        int there = book.Quote(kind, Common, count, key, least, false, price).count;
        if (there < count && !book.HasRoom(key, true, (long)(count - there) * price))
            return NoRoom(book, key);
        long pay = (long)count * price, fee = book.Rules.OrderFee((long)(count - there) * price);
        string sort = PlayerMarketGoods.SortOf(kind);
        PlayerMarketDeal deal = null;
        PlayerMarketFlow f = In(player, key, null, null, pay + fee, (b, _) =>
        {
            deal = b.Buy(key, by, Common, kind, name, sort, least, count, price, pay, true, fee);
            Made(deal, by, (deal.count > 0 ? Bought(deal, name) + (deal.id != 0 ? " and " : "") : "") + (deal.id != 0 ? $"orders {Pieces(count - deal.count, name)} at {Amount(price)} each" : ""));
            return null;
        }, () => $"Your order for {Pieces(count, name)} reached the player market.");
        if (!f.done)
            return f.text;
        done = true;
        string text = deal.count > 0 ? $"You bought {Pieces(deal.count, name)} at once for {Amount(deal.sum)}. " : "";
        int waits = count - deal.count;
        if (deal.id != 0)
            text += $"{Pieces(waits, name)} {Are(waits)} ordered at {Amount(price)}{(waits == 1 ? "" : " each")}{(deal.fee > 0 ? $". The fee was {Amount(deal.fee)}" : "")}.";
        else if (waits > 0)
            text += "There is no place for the order just now: its money came back.";
        return text.TrimEnd() + HandOver(player, key, deal);
    }

    // ------------------------------------------------------------------ the player's own

    private static string Reprice(CombatEntity player, string key, PlayerMarketQuestion q, out bool done)
    {
        done = false;
        PlayerMarketBook book = PlayerMarket.Book;
        PlayerMarketOffer o = book.Offer(q.id);
        if (o == null || o.owner != key)
            return "That does not stand here any more.";
        int price = q.price;
        string name = o.lot.name, by = PartySystem.NameOf(player), why = TooMuch(o.lot.count, price) ?? (price == o.price ? $"It costs {Amount(price)} already." : null);
        if (why != null)
            return why;
        long id = q.id, fee = book.Rules.Fee((long)o.lot.count * price);
        PlayerMarketDeal deal = null;
        string Act(PlayerMarketBook b, PlayerMarketLot _)
        {
            deal = b.Reprice(key, id, price, fee);
            if (deal == null)
                return "Somebody was quicker: that does not stand here any more.";
            Made(deal, by, $"asks {Amount(price)} for {name} now{(deal.count > 0 ? $", and sells {deal.count:#,0} at once" : "")}");
            return null;
        }
        if (fee > 0)
        {
            PlayerMarketFlow f = In(player, key, null, null, fee, Act, () => $"{name}: the new price stands at the player market.");
            if (!f.done)
                return f.text;
        }
        else
        {
            why = Act(book, null);
            PlayerMarket.Touch();
            if (why != null)
                return why;
        }
        done = true;
        return (deal.count > 0 ? $"Sold at once: {Pieces(deal.count, name)} for {Amount(deal.sum)}. " : "") + (deal.id != 0 ? $"The new price is {Amount(price)}{(deal.fee > 0 ? $". The fee was {Amount(deal.fee)}" : "")}." : "").TrimEnd()
            + HandOver(player, key, deal);
    }

    private static string Cancel(CombatEntity player, string key, PlayerMarketQuestion q, out bool done)
    {
        done = false;
        PlayerMarketBook book = PlayerMarket.Book;
        PlayerMarketOffer o = book.Offer(q.id);
        string why = o != null && o.owner == key ? NoSpace(player, o.lot.item, o.lot.count) : null;
        if (why != null)
            return why;
        PlayerMarketDeal deal = book.Cancel(key, q.id);
        if (deal == null)
            return "That does not stand here any more.";
        done = true;
        PlayerMarket.Touch();
        Made(deal, PartySystem.NameOf(player), $"takes back {(deal.lots.Count > 0 ? Pieces(deal.lots[0].count, deal.lots[0].name) : $"an order, and {Amount(deal.money)}")}");
        return "Taken back." + HandOver(player, key, deal);
    }

    /// <summary>Hands over everything that waits.</summary>
    private static string Take(CombatEntity player, string key, out bool done)
    {
        done = false;
        // (Asked before anything is counted against how fast everybody together may write.)
        PlayerMarketBox box = PlayerMarket.Book.Box(key, Common);
        if (box == null || box.money <= 0 && box.lots.Count == 0)
            return "Nothing waits for you here.";
        InventoryManager bag = InventoryManager.For(player);
        if (box.money <= 0 && box.lots.All(l => ItemDatabase.Item(l.item) is ItemSO item && Fits(bag, item, 1) <= 0))
            return "You have no room for it.";
        PlayerMarketFlow f = Out(player, key, null, 0, false);
        done = f.done;
        if (!f.done)
            return f.text;
        string goods = string.Join(", ", f.given.lots.Take(5).Select(l => Pieces(l.count, l.name))) + (f.given.lots.Count > 5 ? $" and {f.given.lots.Count - 5} more" : "");
        return (goods.Length > 0 ? $"In your bag: {goods}." : "") + (f.given.money > 0 ? $"{(goods.Length > 0 ? " " : "")}In your purse: {Amount(f.given.money)}." : "")
            + (f.text.Length > 0 ? $" The rest waits for you here. ({f.text})" : "");
    }

    /// <summary>The money that waits for a player who is in the game, wherever they are. So much they have now.</summary>
    internal static long PayOut(CombatEntity player, string key)
    {
        PlayerMarketBox box = PlayerMarket.Book?.Box(key, Common);
        if (box == null || box.money <= 0)
            return 0;
        PlayerMarketFlow f = Out(player, key, new List<PlayerMarketLot>(), box.money, true);
        return f.done ? f.given.money : 0;
    }
}
