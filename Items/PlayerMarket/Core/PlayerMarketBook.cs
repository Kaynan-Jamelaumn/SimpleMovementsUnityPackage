using System;
using System.Collections.Generic;

/// <summary>What came of putting something up: so much was traded at once; the rest waits, or came back.</summary>
public sealed class PlayerMarketDeal
{
    /// <summary>Pieces that changed hands at once, what the buyers paid for them, and what the city took of it.</summary>
    public int count;
    public long sum, tax;
    /// <summary>What the city took for what stands there now.</summary>
    public long fee;
    /// <summary>The offer or order that stands now (0 = none: everything was traded, or was not to wait).</summary>
    public long id;
    /// <summary>What belongs to the player who asked, and lies in their box since this deal.</summary>
    public readonly List<PlayerMarketLot> lots = new List<PlayerMarketLot>();
    public long money;
    /// <summary>Whom else it concerned (their keys), with what happened to them.</summary>
    public readonly List<(string owner, PlayerMarketNews news)> others = new List<(string, PlayerMarketNews)>();
}

/// <summary>What so many pieces cost now.</summary>
public struct PlayerMarketQuote
{
    /// <summary>So many can be had (fewer than asked for when there are no more).</summary>
    public int count;
    public long sum;
    /// <summary>The price of the dearest piece among them.</summary>
    public int dearest;
}

/// <summary>What a good usually fetches, and how sure that is.</summary>
public struct PlayerMarketUsual
{
    /// <summary>The middle price of the last sales (0 = none was ever sold), and what the very last one was.</summary>
    public int price, last;
    /// <summary>By so many sales, each between two others.</summary>
    public int sales;
    /// <summary>Is that enough to call it usual?</summary>
    public bool IsSure => sales >= PlayerMarketRules.EnoughSales;
}

/// <summary>
/// The book of the market: who sells what, who looks for what, and what waits for whom. Only rules, no scene: the game, the editor and the tests
/// use the same.
/// <para>Goods and money come in from a character and go out to one; everything between happens in here, so nothing can get lost or appear twice.
/// The better price is always served first, among equals the older one, and the price is that of who stood there first: who asks less than somebody
/// already pays gets what they pay. Nobody trades with themselves.</para>
/// </summary>
public sealed class PlayerMarketBook
{
    private PlayerMarketRules rules;

    public PlayerMarketBook(PlayerMarketRules rules, PlayerMarketSave save = null)
    {
        this.rules = rules ?? new PlayerMarketRules();
        Save = save ?? new PlayerMarketSave();
        Repair();
    }

    public PlayerMarketRules Rules
    {
        get => rules;
        set => rules = value ?? new PlayerMarketRules();
    }

    /// <summary>The book as it is saved.</summary>
    public PlayerMarketSave Save { get; }

    /// <summary>Goes up with every change: what is shown or saved can tell whether it is still right.</summary>
    public int Revision { get; private set; } = 1;

    /// <summary>The market's clock: hours somebody played in this world.</summary>
    public double Now => Save.hours;
    public IReadOnlyList<PlayerMarketOffer> Offers => Save.offers;
    public IReadOnlyList<PlayerMarketOrder> Orders => Save.orders;
    public IReadOnlyList<PlayerMarketBox> Boxes => Save.boxes;

    // ------------------------------------------------------------------ reading a save

    /// <summary>Whatever a file says, the book is sound afterwards. What is damaged beyond use is left out; money and goods that can be read are kept.</summary>
    private void Repair()
    {
        PlayerMarketSave s = Save;
        s.version = PlayerMarketSave.CurrentVersion;
        s.hours = Finite(s.hours);
        s.offers ??= new List<PlayerMarketOffer>();
        s.orders ??= new List<PlayerMarketOrder>();
        s.boxes ??= new List<PlayerMarketBox>();
        s.prices ??= new List<PlayerMarketPrice>();
        var ids = new HashSet<long>();
        s.next = Math.Max(1, s.next);
        void Number(ref long id)
        {
            if (id <= 0 || !ids.Add(id))
            {
                while (!ids.Add(s.next))
                    s.next++;
                id = s.next;
            }
            s.next = Math.Max(s.next, id + 1);
        }
        s.currency ??= "";
        s.offers.RemoveAll(o => o == null || string.IsNullOrEmpty(o.owner) || !Sound(o.lot));
        // (Goods whose price cannot be read must not be for sale for next to nothing: they go back to their owner.)
        List<PlayerMarketOffer> broken = s.offers.FindAll(o => o.price < 1 || o.price > PlayerMarketRules.DearestPiece || o.lot.count > PlayerMarketRules.MostPieces);
        s.offers.RemoveAll(broken.Contains);
        foreach (PlayerMarketOffer o in s.offers)
        {
            Number(ref o.id);
            o.place ??= "";
            o.by ??= "";
            o.first = Math.Max(o.first, o.lot.count);
            o.brought = Sum(o.brought);
            o.at = Math.Min(Finite(o.at), s.hours);
        }
        s.orders.RemoveAll(o => o == null || string.IsNullOrEmpty(o.owner) || string.IsNullOrEmpty(o.kind) || o.count <= 0 || o.count > PlayerMarketRules.MostPieces || o.price < 1 || o.price > PlayerMarketRules.DearestPiece);
        foreach (PlayerMarketOrder o in s.orders)
        {
            Number(ref o.id);
            o.place ??= "";
            o.by ??= "";
            o.name ??= "";
            o.sort ??= "";
            o.first = Math.Max(o.first, o.count);
            o.at = Math.Min(Finite(o.at), s.hours);
            o.least = o.least > 0f ? Math.Min(1f, o.least) : 0f;
        }
        var boxes = new Dictionary<string, PlayerMarketBox>();
        var kept = new List<PlayerMarketBox>();
        foreach (PlayerMarketBox b in s.boxes)
        {
            if (b == null || string.IsNullOrEmpty(b.owner))
                continue;
            b.place ??= "";
            b.money = Sum(b.money);
            b.lots ??= new List<PlayerMarketLot>();
            b.lots.RemoveAll(l => !Sound(l));
            b.news ??= new List<PlayerMarketNews>();
            b.news.RemoveAll(n => n == null);
            if (boxes.TryGetValue(b.owner + "\n" + b.place, out PlayerMarketBox first))
            {
                first.money = Sum(first.money + b.money);
                first.lots.AddRange(b.lots);
                first.news.AddRange(b.news);
                continue;
            }
            boxes[b.owner + "\n" + b.place] = b;
            kept.Add(b);
        }
        s.boxes = kept;
        foreach (PlayerMarketOffer o in broken)
            Put(Open(o.owner, o.place ?? ""), o.lot);
        s.prices.RemoveAll(p => p == null || string.IsNullOrEmpty(p.kind));
        foreach (PlayerMarketPrice p in s.prices)
        {
            p.place ??= "";
            p.sales ??= new List<PlayerMarketSale>();
            p.sales.RemoveAll(x => x == null || x.price <= 0 || x.count <= 0);
            foreach (PlayerMarketSale x in p.sales)
            {
                x.at = Math.Min(Finite(x.at), s.hours);
                x.worth = (float)Finite(x.worth);
            }
        }
        s.taken = Sum(s.taken);
    }

    private bool Sound(PlayerMarketLot l)
    {
        if (l == null || string.IsNullOrEmpty(l.item) || l.count <= 0)
            return false;
        l.values ??= new List<int>();
        if (l.values.Count > l.count)
            l.values.RemoveRange(0, l.values.Count - l.count);
        if (string.IsNullOrEmpty(l.kind))
            l.kind = l.item;
        if (string.IsNullOrEmpty(l.name))
            l.name = l.item;
        l.quality = l.quality >= 0f ? Math.Min(1f, l.quality) : -1f;
        l.worth = (float)Finite(l.worth);
        l.words ??= "";
        l.about ??= "";
        l.sort ??= "";
        l.look ??= "";
        l.since = l.since >= 0d ? Math.Min(l.since, Save.hours) : -1d;
        return true;
    }

    private static long Sum(long v) => Math.Max(0, Math.Min(v, PlayerMarketRules.MostMoney));

    private static double Finite(double v) => v > 0d && !double.IsInfinity(v) ? v : 0d;

    // ------------------------------------------------------------------ time

    /// <summary>Somebody played on for so many hours: what stood long enough ends, and goes back to its owner's box.</summary>
    public void Advance(double hours)
    {
        if (!(hours > 0d) || double.IsInfinity(hours))
            return;
        Save.hours += hours;
        if (!(rules.lasts > 0d))
            return;
        for (int i = Save.offers.Count - 1; i >= 0; i--)
        {
            if (Now - Save.offers[i].at >= rules.lasts)
                End(Save.offers[i], PlayerMarketEvent.OfferEnded);
        }
        for (int i = Save.orders.Count - 1; i >= 0; i--)
            if (Now - Save.orders[i].at >= rules.lasts)
                End(Save.orders[i], PlayerMarketEvent.OrderEnded);
    }

    /// <summary>Hours until an offer or an order put up at a time ends (-1 = never).</summary>
    public double Left(double at) => rules.lasts > 0d ? Math.Max(0d, rules.lasts - (Now - at)) : -1d;

    /// <summary>
    /// Looks after what spoils: <paramref name="age"/> makes such a lot, in an offer or a box, as old as it is by now, and says whether it has gone bad: then
    /// its offer ends. (Growing older is no change that has to be saved: it comes to the same whenever it is reckoned.)
    /// </summary>
    public void Freshen(Predicate<PlayerMarketLot> age)
    {
        for (int i = Save.offers.Count - 1; i >= 0; i--)
        {
            PlayerMarketOffer o = Save.offers[i];
            if (o.lot.since >= 0d && o.lot.since < Now && age(o.lot))
                End(o, PlayerMarketEvent.WentBad);
        }
        foreach (PlayerMarketBox b in Save.boxes)
            foreach (PlayerMarketLot l in b.lots)
                if (l.since >= 0d && l.since < Now)
                    age(l);
        Forget();
    }

    /// <summary>
    /// Who makes the game has changed something: names are written anew, and what is not to be traded any more goes back to its owners.
    /// <paramref name="name"/> tells what a lot is called now (null = as it was), <paramref name="may"/> and <paramref name="mayBeOrdered"/> whether it may stand here.
    /// </summary>
    public void Sweep(Func<PlayerMarketLot, string> name, Predicate<PlayerMarketLot> may, Predicate<string> mayBeOrdered)
    {
        for (int i = Save.offers.Count - 1; i >= 0; i--)
        {
            PlayerMarketOffer o = Save.offers[i];
            Rename(o.lot, name);
            if (!may(o.lot))
                End(o, PlayerMarketEvent.NotTraded);
        }
        for (int i = Save.orders.Count - 1; i >= 0; i--)
            if (!mayBeOrdered(Save.orders[i].kind))
                End(Save.orders[i], PlayerMarketEvent.NotTraded);
        foreach (PlayerMarketBox b in Save.boxes)
            foreach (PlayerMarketLot l in b.lots)
                Rename(l, name);
    }

    private void Rename(PlayerMarketLot lot, Func<PlayerMarketLot, string> name)
    {
        string now = name(lot);
        if (string.IsNullOrEmpty(now) || now == lot.name)
            return;
        lot.name = now;
        Revision++;
    }

    /// <summary>Everything of the owners whom <paramref name="who"/> means is taken away: their offers, their orders, their boxes. (Only pretended players are cleared up like that.)</summary>
    public void Remove(Predicate<string> who)
    {
        int gone = Save.offers.RemoveAll(o => who(o.owner)) + Save.orders.RemoveAll(o => who(o.owner)) + Save.boxes.RemoveAll(b => who(b.owner));
        if (gone > 0)
            Revision++;
    }

    /// <summary>An offer or an order ends by itself: goods or money go into the owner's box, with a line that says why.</summary>
    private void End(PlayerMarketOffer o, PlayerMarketEvent why)
    {
        Save.offers.Remove(o);
        PlayerMarketBox box = Open(o.owner, o.place);
        Tell(box, why, o.lot.name, o.lot.count, 0);
        Put(box, o.lot);
        Revision++;
    }

    private void End(PlayerMarketOrder o, PlayerMarketEvent why)
    {
        Save.orders.Remove(o);
        PlayerMarketBox box = Open(o.owner, o.place);
        long back = (long)o.count * o.price;
        Tell(box, why, o.name, o.count, back);
        box.money += back;
        Revision++;
    }

    /// <summary>Can this be handed over at all? (An item that was taken out of the game cannot: its offers wait, unseen, until it is back.)</summary>
    public Predicate<PlayerMarketLot> Known { get; set; }

    public bool CanBeHad(PlayerMarketOffer o) => Known == null || Known(o.lot);

    // ------------------------------------------------------------------ what stands there

    /// <summary>
    /// What can be had of a good, the cheapest first. <paramref name="but"/>: not from this player. <paramref name="least"/>: at least so good, and nothing
    /// special about it (what somebody who orders it gets); -1 = everything. <paramref name="plain"/>: only what is all alike (what is bought by number).
    /// </summary>
    public List<PlayerMarketOffer> OffersOf(string kind, string place, string but = null, float least = -1f, bool plain = false)
    {
        List<PlayerMarketOffer> of = Save.offers.FindAll(o => o.lot.kind == kind && o.place == place && o.owner != but && (!plain || o.lot.IsPlain) && (least < 0f || !o.lot.special && !(least > 0f && o.lot.quality < least)) && CanBeHad(o));
        of.Sort((a, b) => a.price != b.price ? a.price.CompareTo(b.price) : a.id.CompareTo(b.id));
        return of;
    }

    /// <summary>Who looks for a good, the best paid first (<paramref name="but"/>: not this player; <paramref name="quality"/>: whom a piece made so well is good enough for).</summary>
    public List<PlayerMarketOrder> OrdersOf(string kind, string place, string but = null, float quality = 1f)
    {
        List<PlayerMarketOrder> of = Save.orders.FindAll(o => o.kind == kind && o.place == place && o.owner != but && !(quality < o.least && o.least > 0f));
        of.Sort((a, b) => a.price != b.price ? b.price.CompareTo(a.price) : a.id.CompareTo(b.id));
        return of;
    }

    /// <summary>What so many pieces cost this player now, from the cheapest on (<paramref name="atMost"/>: none dearer than that).</summary>
    public PlayerMarketQuote Quote(string kind, string place, int count, string buyer, float least = 0f, bool plain = false, int atMost = int.MaxValue)
    {
        var q = new PlayerMarketQuote();
        foreach (PlayerMarketOffer o in OffersOf(kind, place, buyer, least, plain))
        {
            int n = Math.Min(o.lot.count, count - q.count);
            if (n <= 0 || o.price > atMost)
                break;
            q.count += n;
            q.sum += (long)n * o.price;
            q.dearest = o.price;
        }
        return q;
    }

    /// <summary>
    /// What so many pieces bring this player now, from the best paid on (before the city's tax; dearest = the least one of the prices).
    /// <paramref name="atLeast"/>: nobody who pays less.
    /// </summary>
    public PlayerMarketQuote Bids(string kind, string place, int count, string seller, float quality = 1f, int atLeast = 0)
    {
        var q = new PlayerMarketQuote();
        foreach (PlayerMarketOrder o in OrdersOf(kind, place, seller, quality))
        {
            int n = Math.Min(o.count, count - q.count);
            if (n <= 0 || o.price < atLeast)
                break;
            q.count += n;
            q.sum += (long)n * o.price;
            q.dearest = o.price;
        }
        return q;
    }

    /// <summary>How many places a player uses: offers, orders, and goods that wait to be taken along (not those that cannot be: see <see cref="Known"/>).</summary>
    public int CountOf(string owner)
    {
        int n = 0;
        foreach (PlayerMarketBox b in Save.boxes)
            if (b.owner == owner)
                foreach (PlayerMarketLot l in b.lots)
                    if (Known == null || Known(l))
                        n++;
        foreach (PlayerMarketOffer o in Save.offers)
            if (o.owner == owner)
                n++;
        foreach (PlayerMarketOrder o in Save.orders)
            if (o.owner == owner)
                n++;
        return n;
    }

    /// <summary>
    /// Has this player a place left, and the market one for another offer (or order)? When there are as many orders as there can be, the one with the least
    /// money in it makes room for one with more (<paramref name="sum"/>): orders of one coin must not keep everybody else out.
    /// </summary>
    public bool HasRoom(string owner, bool order = false, long sum = 0) =>
        (order ? Save.orders.Count < PlayerMarketRules.MostOrders || SumOf(Least()) < sum : Save.offers.Count < PlayerMarketRules.MostOffers) && CountOf(owner) < rules.mostOfOne;

    private static long SumOf(PlayerMarketOrder o) => (long)o.count * o.price;

    /// <summary>The order with the least money in it (of several the newest).</summary>
    private PlayerMarketOrder Least()
    {
        PlayerMarketOrder least = Save.orders[0];
        foreach (PlayerMarketOrder o in Save.orders)
            if (SumOf(o) <= SumOf(least))
                least = o;
        return least;
    }

    public PlayerMarketOffer Offer(long id) => Save.offers.Find(o => o.id == id);
    public PlayerMarketOrder Order(long id) => Save.orders.Find(o => o.id == id);

    // ------------------------------------------------------------------ trading (the goods and the money are in the book already)

    /// <summary>
    /// Somebody sells: first to those who look for it and pay the price or more. The rest stands there for others (<paramref name="stay"/>), or goes
    /// back into the seller's box. <paramref name="fee"/>: what was paid in for putting it up; what is not owed in the end comes back.
    /// </summary>
    public PlayerMarketDeal Sell(string seller, string by, string place, PlayerMarketLot lot, int price, bool stay, long fee = 0) => PutUp(seller, by, place, lot, price, stay && HasRoom(seller), fee);

    private PlayerMarketDeal PutUp(string seller, string by, string place, PlayerMarketLot lot, int price, bool stay, long fee)
    {
        var deal = new PlayerMarketDeal();
        place ??= "";
        price = Math.Max(1, price);
        foreach (PlayerMarketOrder o in lot.special ? new List<PlayerMarketOrder>() : OrdersOf(lot.kind, place, seller, lot.quality))
        {
            if (lot.count <= 0 || o.price < price)
                break;
            int n = Math.Min(o.count, lot.count);
            // (The tax is reckoned on all the order has paid so far: selling to it one by one saves nothing.)
            long sum = (long)n * o.price, before = (long)(o.first - o.count) * o.price;
            PlayerMarketLot part = lot.Split(n);
            // (Whoever ordered meat gets it as good as it was brought, whenever they come for it.)
            part.since = -1d;
            o.count -= n;
            if (o.count <= 0)
                Save.orders.Remove(o);
            PlayerMarketBox box = Open(o.owner, place);
            Put(box, part);
            deal.others.Add((o.owner, Tell(box, PlayerMarketEvent.Delivered, part.name, n, sum)));
            Paid(deal, part, place, sum, o.price, before, seller, o.owner);
        }
        if (deal.sum > 0)
        {
            deal.money = deal.sum - deal.tax;
            Open(seller, place).money += deal.money;
        }
        if (lot.count > 0 && stay)
        {
            deal.id = Save.next++;
            Save.offers.Add(new PlayerMarketOffer { id = deal.id, owner = seller, by = by ?? "", place = place, price = price, first = lot.count, at = Now, brought = deal.sum, lot = lot });
        }
        else if (lot.count > 0)
            Lay(deal, seller, place, lot);
        Charge(deal, seller, place, fee, deal.id != 0 ? rules.Fee((long)lot.count * price) : 0);
        Revision++;
        return deal;
    }

    /// <summary>The city takes the fee that is owed; what was paid in beyond it comes back.</summary>
    private void Charge(PlayerMarketDeal deal, string owner, string place, long paid, long owed)
    {
        deal.fee = Math.Min(Math.Max(0, paid), owed);
        Save.taken += deal.fee;
        Back(owner, place, paid - deal.fee, deal);
    }

    /// <summary>
    /// Somebody buys, for at most <paramref name="price"/> each, with the money that was paid in (<paramref name="paid"/>). The cheapest are bought first,
    /// at their own price. For the rest an order stands there (<paramref name="stay"/>; else it is bought by number: only what is all alike). Money that is not
    /// needed goes into the buyer's box. <paramref name="fee"/>: what was paid in for the order.
    /// </summary>
    public PlayerMarketDeal Buy(string buyer, string by, string place, string kind, string name, string sort, float least, int count, int price, long paid, bool stay, long fee = 0)
    {
        var deal = new PlayerMarketDeal();
        place ??= "";
        price = Math.Max(1, price);
        bool plain = !stay;
        // (Before anything is bought: what is bought lies in the box, and must not take the order's place.)
        stay &= HasRoom(buyer, true, (long)count * price);
        foreach (PlayerMarketOffer o in OffersOf(kind, place, buyer, least, plain))
        {
            if (count <= 0 || o.price > price)
                break;
            int n = From(o, buyer, count, ref paid, deal);
            if (n <= 0)
                break;
            count -= n;
        }
        count = (int)Math.Min(count, Math.Max(0, paid) / price);
        long rest = (long)count * price;
        if (count > 0 && stay && (Save.orders.Count < PlayerMarketRules.MostOrders || SumOf(Least()) < rest))
        {
            if (Save.orders.Count >= PlayerMarketRules.MostOrders)
                End(Least(), PlayerMarketEvent.MadeRoom);
            deal.id = Save.next++;
            Save.orders.Add(new PlayerMarketOrder { id = deal.id, owner = buyer, by = by ?? "", place = place, kind = kind, name = name ?? "", sort = sort ?? "", least = least, price = price, count = count, first = count, at = Now });
            paid -= rest;
        }
        Back(buyer, place, paid, deal);
        Charge(deal, buyer, place, fee, deal.id != 0 ? rules.OrderFee(rest) : 0);
        Revision++;
        return deal;
    }

    /// <summary>Somebody buys from one certain offer, for at most <paramref name="price"/> each. Money that is not needed goes into the buyer's box.</summary>
    public PlayerMarketDeal BuyFrom(string buyer, string place, long offer, int count, int price, long paid)
    {
        var deal = new PlayerMarketDeal();
        PlayerMarketOffer o = Offer(offer);
        if (o != null && o.owner != buyer && o.price <= price && CanBeHad(o))
            From(o, buyer, count, ref paid, deal);
        Back(buyer, place ?? "", paid, deal);
        Revision++;
        return deal;
    }

    /// <summary>So many as there are, as are wanted, and as the money is enough for.</summary>
    private int From(PlayerMarketOffer o, string buyer, int count, ref long paid, PlayerMarketDeal deal)
    {
        int n = (int)Math.Min(Math.Min(o.lot.count, count), Math.Max(0, paid) / o.price);
        if (n <= 0)
            return 0;
        long sum = (long)n * o.price;
        paid -= sum;
        PlayerMarketLot part = o.lot.Split(n);
        part.since = -1d;   // (bought: from now on it lies here as it is)
        if (o.lot.count <= 0)
            Save.offers.Remove(o);
        long before = deal.tax;
        Paid(deal, part, o.place, sum, o.price, o.brought, o.owner, buyer);
        o.brought += sum;
        Lay(deal, buyer, o.place, part);
        PlayerMarketBox his = Open(o.owner, o.place);
        long tax = deal.tax - before;
        his.money += sum - tax;
        deal.others.Add((o.owner, Tell(his, PlayerMarketEvent.Sold, part.name, n, sum, tax)));
        return n;
    }

    /// <summary>Goods that are the player's own now: into the box, and named in the deal.</summary>
    private void Lay(PlayerMarketDeal deal, string owner, string place, PlayerMarketLot lot)
    {
        PlayerMarketLot l = Put(Open(owner, place), lot);
        if (!deal.lots.Contains(l))
            deal.lots.Add(l);
    }

    private void Back(string buyer, string place, long paid, PlayerMarketDeal deal)
    {
        if (paid <= 0)
            return;
        Open(buyer, place).money += paid;
        deal.money += paid;
    }

    /// <summary>A sale: the city takes its part (<paramref name="before"/>: what the same offer has brought already), and the price is remembered.</summary>
    private void Paid(PlayerMarketDeal deal, PlayerMarketLot part, string place, long sum, int price, long before, string seller, string buyer)
    {
        long tax = rules.Tax(sum, before);
        deal.count += part.count;
        deal.sum += sum;
        deal.tax += tax;
        Save.taken += tax;
        Remember(part, place, price, seller, buyer);
    }

    /// <summary>Somebody takes an offer or an order of their own back: the goods, or the money, lie in their box then. Null = it is not there (any more), or not theirs.</summary>
    public PlayerMarketDeal Cancel(string owner, long id)
    {
        PlayerMarketOffer offer = Offer(id);
        if (offer != null && offer.owner == owner)
        {
            Save.offers.Remove(offer);
            var deal = new PlayerMarketDeal();
            Lay(deal, owner, offer.place, offer.lot);
            Revision++;
            return deal;
        }
        PlayerMarketOrder order = Order(id);
        if (order != null && order.owner == owner)
        {
            Save.orders.Remove(order);
            var deal = new PlayerMarketDeal();
            Back(owner, order.place, (long)order.count * order.price, deal);
            Revision++;
            return deal;
        }
        return null;
    }

    /// <summary>
    /// Another price for an offer of one's own: as if it were taken back and put up again, behind those who ask the same already. It keeps its place, however
    /// many the owner uses by now. Null = it is not there (any more), or not theirs: then the fee is still the caller's.
    /// </summary>
    public PlayerMarketDeal Reprice(string owner, long id, int price, long fee = 0)
    {
        PlayerMarketOffer offer = Offer(id);
        if (offer == null || offer.owner != owner)
            return null;
        Save.offers.Remove(offer);
        int first = offer.first;
        PlayerMarketDeal deal = PutUp(owner, offer.by, offer.place, offer.lot, price, true, fee);
        PlayerMarketOffer now = deal.id != 0 ? Offer(deal.id) : null;
        if (now != null)
        {
            now.first = Math.Max(first, now.first);
            now.brought += offer.brought;
        }
        return deal;
    }

    // ------------------------------------------------------------------ boxes

    /// <summary>What waits for a player at a market (null = nothing).</summary>
    public PlayerMarketBox Box(string owner, string place) => Save.boxes.Find(b => b.owner == owner && b.place == place);

    private PlayerMarketBox Open(string owner, string place)
    {
        PlayerMarketBox b = Box(owner, place);
        if (b == null)
            Save.boxes.Add(b = new PlayerMarketBox { owner = owner, place = place });
        return b;
    }

    /// <summary>Lays a lot into a box, to the same goods when that is possible. The lot it is part of now.</summary>
    private static PlayerMarketLot Put(PlayerMarketBox box, PlayerMarketLot lot)
    {
        foreach (PlayerMarketLot l in box.lots)
            if (l.Join(lot))
                return l;
        box.lots.Add(lot);
        return lot;
    }

    private PlayerMarketNews Tell(PlayerMarketBox box, PlayerMarketEvent what, string name, int count, long sum, long tax = 0)
    {
        PlayerMarketNews last = box.news.Count > 0 ? box.news[box.news.Count - 1] : null;
        // (Fifty customers for one offer are one line.)
        if (last != null && last.what == what && last.name == name && what <= PlayerMarketEvent.Delivered)
        {
            last.count += count;
            last.sum += sum;
            last.tax += tax;
            last.at = Now;
        }
        else
        {
            box.news.Add(new PlayerMarketNews { what = what, name = name, count = count, sum = sum, tax = tax, at = Now });
            if (box.news.Count > PlayerMarketRules.MostNews)
                box.news.RemoveAt(0);
        }
        return new PlayerMarketNews { what = what, name = name, count = count, sum = sum, tax = tax, at = Now };
    }

    /// <summary>Takes so many pieces of a lot out of a player's box, to hand them over (null = it does not lie there).</summary>
    public PlayerMarketLot TakeOut(string owner, string place, PlayerMarketLot lot, int count)
    {
        PlayerMarketBox box = Box(owner, place);
        if (box == null || lot == null || count <= 0 || !box.lots.Contains(lot))
            return null;
        PlayerMarketLot part = lot.Split(count);
        if (lot.count <= 0)
            box.lots.Remove(lot);
        Clean(box);
        Revision++;
        return part;
    }

    /// <summary>Takes money out of a player's box (as much as there is): so much was taken.</summary>
    public long TakeOut(string owner, string place, long money)
    {
        PlayerMarketBox box = Box(owner, place);
        if (box == null || money <= 0)
            return 0;
        money = Math.Max(0, Math.Min(money, box.money));
        box.money -= money;
        Clean(box);
        Revision++;
        return money;
    }

    /// <summary>It could not be handed over after all: it lies in the box again.</summary>
    public void PutBack(string owner, string place, PlayerMarketLot lot, long money)
    {
        PlayerMarketBox box = Open(owner, place);
        if (lot != null && lot.count > 0)
            Put(box, lot);
        box.money += Math.Max(0, money);
        Clean(box);
        Revision++;
    }

    /// <summary>What happened long ago is forgotten, and boxes in which nothing lies any more.</summary>
    private void Forget()
    {
        for (int i = Save.boxes.Count - 1; i >= 0; i--)
        {
            PlayerMarketBox b = Save.boxes[i];
            if (b.news.RemoveAll(n => Now - n.at > PlayerMarketRules.NewsLast) > 0)
                Clean(b);
        }
    }

    private void Clean(PlayerMarketBox box)
    {
        if (box.IsEmpty)
            Save.boxes.Remove(box);
    }

    // ------------------------------------------------------------------ prices

    private void Remember(PlayerMarketLot part, string place, int price, string seller, string buyer)
    {
        PlayerMarketPrice p = Save.prices.Find(x => x.kind == part.kind && x.place == place);
        if (p == null)
        {
            Save.prices.Add(p = new PlayerMarketPrice { kind = part.kind, place = place });
            if (Save.prices.Count > PlayerMarketRules.MostPrices)
            {
                // (Whose last sale is longest ago.)
                int oldest = 0;
                for (int i = 0; i < Save.prices.Count - 1; i++)
                    if (LastSale(Save.prices[i]) < LastSale(Save.prices[oldest]))
                        oldest = i;
                Save.prices.RemoveAt(oldest);
            }
        }
        int pair = Pair(seller, buyer);
        p.sales.RemoveAll(s => s.pair == pair);
        p.sales.Add(new PlayerMarketSale { at = Now, price = price, count = part.count, worth = part.worth, pair = pair });
        if (p.sales.Count > PlayerMarketRules.MostSales)
            p.sales.RemoveRange(0, p.sales.Count - PlayerMarketRules.MostSales);
    }

    private static double LastSale(PlayerMarketPrice p) => p.sales.Count > 0 ? p.sales[p.sales.Count - 1].at : -1d;

    /// <summary>A number for two players, the same whoever of them sells (and the same after a restart).</summary>
    private static int Pair(string a, string b)
    {
        if (string.CompareOrdinal(a, b) > 0)
            (a, b) = (b, a);
        uint hash = 2166136261;
        foreach (char c in a + "\n" + b)
            hash = (hash ^ c) * 16777619;
        return (int)hash;
    }

    /// <summary>
    /// What a piece of a good usually fetches, by its last sales: the middle one of them, not the average, so that one gift between friends or one fool's
    /// price changes nothing. <paramref name="worth"/>: what the piece is worth by itself - a better sword is reckoned dearer than those that were sold.
    /// </summary>
    public PlayerMarketUsual Usual(string kind, string place, float worth = 0f)
    {
        var usual = new PlayerMarketUsual();
        PlayerMarketPrice p = Save.prices.Find(x => x.kind == kind && x.place == place);
        if (p == null || p.sales.Count == 0)
            return usual;
        bool byWorth = worth > 0f && p.sales.Exists(s => s.worth > 0f);
        // (Each sale counts the same, however many pieces it was: else one big one between friends would make the price.)
        var prices = new List<double>();
        foreach (PlayerMarketSale s in p.sales)
            if (!byWorth || s.worth > 0f)
                prices.Add(byWorth ? s.price * (double)worth / s.worth : s.price);
        usual.last = Whole(prices[prices.Count - 1]);
        usual.sales = prices.Count;
        prices.Sort();
        usual.price = Whole(prices.Count % 2 == 1 ? prices[prices.Count / 2] : (prices[prices.Count / 2 - 1] + prices[prices.Count / 2]) * 0.5);
        return usual;
    }

    private static int Whole(double price) => (int)Math.Max(1d, Math.Min(PlayerMarketRules.DearestPiece, Math.Round(price)));
}
