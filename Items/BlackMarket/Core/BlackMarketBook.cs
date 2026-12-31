using System;
using System.Collections.Generic;

/// <summary>
/// The book of the Black Market: what loot asked for, what players sold, the pieces that wait to be found, and the dealer's purse. Only
/// rules, no scene: the game, the editor and the tests use the same.
/// </summary>
public sealed class BlackMarketBook
{
    private readonly Dictionary<string, BlackMarketLine> lines = new Dictionary<string, BlackMarketLine>();
    private readonly HashSet<string> sought = new HashSet<string>();
    private readonly HashSet<string> held = new HashSet<string>();
    private BlackMarketRules rules;

    public BlackMarketBook(BlackMarketRules rules, BlackMarketSave save = null)
    {
        this.rules = rules ?? new BlackMarketRules();
        Save = save ?? new BlackMarketSave();
        Repair();
    }

    public BlackMarketRules Rules
    {
        get => rules;
        set => rules = value ?? new BlackMarketRules();
    }

    /// <summary>The book as it is saved.</summary>
    public BlackMarketSave Save { get; }

    /// <summary>Goes up with every change: what is shown or saved can tell whether it is still right.</summary>
    public int Revision { get; private set; } = 1;

    /// <summary>The market's clock: hours the game has run.</summary>
    public double Now => Save.hours;
    /// <summary>What the dealer can pay (only when his purse is limited).</summary>
    public double Purse => Save.purse;
    /// <summary>Every piece that waits to be found, the oldest first.</summary>
    public IReadOnlyList<BlackMarketUnit> Stock => Save.stock;
    public IReadOnlyList<BlackMarketLine> Lines => Save.lines;

    // ------------------------------------------------------------------ reading a save

    /// <summary>Whatever a file says, the book is sound afterwards.</summary>
    private void Repair()
    {
        BlackMarketSave s = Save;
        s.version = BlackMarketSave.CurrentVersion;
        s.hours = Finite(s.hours);
        s.lines ??= new List<BlackMarketLine>();
        s.stock ??= new List<BlackMarketUnit>();
        s.lost ??= new List<BlackMarketUnit>();
        s.lines.RemoveAll(l => l == null || string.IsNullOrEmpty(l.kind) || lines.ContainsKey(Key(l.kind, l.grade)) || !Add(l));
        foreach (BlackMarketLine l in s.lines)
        {
            l.asked = Finite(l.asked);
            l.sold = Finite(l.sold);
            l.at = Math.Min(Finite(l.at), s.hours);
            l.askedAt = double.IsNaN(l.askedAt) ? -1d : Math.Min(l.askedAt, s.hours);
        }
        // (What could not be made the last time may be known again: a design put back, a file copied over.)
        s.stock.AddRange(s.lost);
        s.lost.Clear();
        s.stock.RemoveAll(u => u == null || string.IsNullOrEmpty(u.item) || string.IsNullOrEmpty(u.mark) || string.IsNullOrEmpty(u.kind) || !held.Add(u.mark));
        foreach (BlackMarketUnit u in s.stock)
            u.at = Math.Min(Finite(u.at), s.hours);
        if (!(s.purse >= 0d) || double.IsInfinity(s.purse))
            s.purse = Math.Max(0d, rules.purseStart);
    }

    private static double Finite(double v) => v > 0d && !double.IsInfinity(v) ? v : 0d;

    private static string Key(string kind, int grade) => kind + "@" + grade;

    private bool Add(BlackMarketLine l)
    {
        lines[Key(l.kind, l.grade)] = l;
        return true;
    }

    // ------------------------------------------------------------------ time

    /// <summary>The game ran on for so many hours.</summary>
    public void Advance(double hours)
    {
        if (!(hours > 0d) || double.IsInfinity(hours))
            return;
        Save.hours += hours;
        Earn(hours * rules.pursePerHour);
    }

    private void Earn(double money)
    {
        if (rules.limitedPurse && money > 0d && Save.purse < rules.purseMost)
            Save.purse = Math.Min(rules.purseMost, Save.purse + money);
    }

    // ------------------------------------------------------------------ what is asked for

    /// <summary>What the project's drop tables can ask for (kind and price class): this is wanted before anybody has opened a chest.</summary>
    public void Seek(IEnumerable<KeyValuePair<string, int>> can)
    {
        sought.Clear();
        foreach (KeyValuePair<string, int> l in can)
            sought.Add(Key(l.Key, l.Value));
    }

    /// <summary>Everything loot can ask for now (kind and price class).</summary>
    public List<KeyValuePair<string, int>> Sought()
    {
        var all = new HashSet<string>(sought);
        foreach (BlackMarketLine l in Save.lines)
            if (IsSought(l.kind, l.grade))
                all.Add(Key(l.kind, l.grade));
        var list = new List<KeyValuePair<string, int>>();
        foreach (string k in all)
        {
            int at = k.LastIndexOf('@');
            list.Add(new KeyValuePair<string, int>(k.Substring(0, at), int.Parse(k.Substring(at + 1), System.Globalization.CultureInfo.InvariantCulture)));
        }
        list.Sort((a, b) => a.Key != b.Key ? string.CompareOrdinal(a.Key, b.Key) : a.Value.CompareTo(b.Value));
        return list;
    }

    /// <summary>The line of a kind in a price class (null = nobody ever asked for it or sold it).</summary>
    public BlackMarketLine Line(string kind, int grade) => kind != null && lines.TryGetValue(Key(kind, grade), out BlackMarketLine l) ? l : null;

    /// <summary>Can loot still ask for it: it stands in a drop table, or something asked for it not long ago?</summary>
    public bool IsSought(string kind, int grade)
    {
        if (sought.Contains(Key(kind, grade)))
            return true;
        BlackMarketLine l = Line(kind, grade);
        return l != null && l.askedAt >= 0d && Now - l.askedAt <= BlackMarketRules.StillAsked;
    }

    private double Faded(double v, BlackMarketLine l) => v * Math.Exp(-Math.Max(0d, Now - l.at) / BlackMarketRules.Memory);

    /// <summary>What was asked for and sold lately, and what lies in store.</summary>
    private void Read(string kind, int grade, out double asked, out double sold, out int inStore)
    {
        BlackMarketLine l = Line(kind, grade);
        asked = l != null ? Faded(l.asked, l) : 0d;
        sold = l != null ? Faded(l.sold, l) : 0d;
        inStore = 0;
        foreach (BlackMarketUnit u in Save.stock)
            if (u.grade == grade && u.kind == kind)
                inStore++;
    }

    /// <summary>How the price of a kind in a class stands (1 = as usual).</summary>
    public double Level(string kind, int grade)
    {
        Read(kind, grade, out double asked, out double sold, out int inStore);
        return rules.Level(asked, sold, inStore);
    }

    /// <summary>So many more can be sold before the price is as usual again.</summary>
    public int Wanted(string kind, int grade)
    {
        Read(kind, grade, out double asked, out double sold, out int inStore);
        return BlackMarketRules.Wanted(asked, sold, inStore);
    }

    private BlackMarketLine Count(string kind, int grade)
    {
        BlackMarketLine l = Line(kind, grade);
        if (l == null)
        {
            l = new BlackMarketLine { kind = kind, grade = grade };
            Save.lines.Add(l);
            Add(l);
        }
        l.asked = Faded(l.asked, l);
        l.sold = Faded(l.sold, l);
        l.at = Now;
        return l;
    }

    /// <summary>Loot asked for one. There was none (<paramref name="missed"/>: what it would have been worth): that pays for the next ones.</summary>
    public void Ask(string kind, int grade, double missed = 0d)
    {
        BlackMarketLine l = Count(kind, grade);
        l.asked += 1d;
        l.askedAt = Now;
        l.allAsked++;
        Earn(missed * BlackMarketRules.PurseFromMissed);
        Revision++;
    }

    // ------------------------------------------------------------------ what waits to be found

    /// <summary>Has it arrived where loot can find it?</summary>
    public bool IsThere(BlackMarketUnit u) => Now - u.at >= rules.delivery - 1e-9;

    /// <summary>
    /// The piece that has waited longest for a kind and price class (it stays where it is until <see cref="TakeOut"/>). Pieces of a higher class
    /// that nothing asks for any more answer too. <paramref name="fits"/> may refuse one. Null = there is none.
    /// </summary>
    public BlackMarketUnit Find(string kind, int grade, Predicate<BlackMarketUnit> fits)
    {
        foreach (bool better in new[] { false, true })
            foreach (BlackMarketUnit u in Save.stock.ToArray())
                if (u.kind == kind && (better ? u.grade > grade && !IsSought(kind, u.grade) : u.grade == grade) && IsThere(u) && fits(u))
                    return u;
        return null;
    }

    /// <summary>Any piece that waits and is right (<paramref name="chance"/> gives numbers from 0 to 1). Null = there is none.</summary>
    public BlackMarketUnit FindAny(Predicate<BlackMarketUnit> right, Predicate<BlackMarketUnit> fits, Func<double> chance)
    {
        List<BlackMarketUnit> some = Save.stock.FindAll(u => IsThere(u) && right(u));
        while (some.Count > 0)
        {
            int i = Math.Min(some.Count - 1, (int)(chance() * some.Count));
            if (fits(some[i]))
                return some[i];
            some.RemoveAt(i);
        }
        return null;
    }

    /// <summary>It was found: it leaves the store.</summary>
    public void TakeOut(BlackMarketUnit u)
    {
        if (!Save.stock.Remove(u))
            return;
        held.Remove(u.mark);
        BlackMarketLine l = Line(u.kind, u.grade);
        if (l != null)
            l.allFound++;
        Revision++;
    }

    /// <summary>It could not be handed out after all: it lies where it lay.</summary>
    public void PutBack(BlackMarketUnit u)
    {
        if (u == null || !held.Add(u.mark))
            return;
        int i = Save.stock.FindIndex(o => o.at >= u.at);
        Save.stock.Insert(i < 0 ? Save.stock.Count : i, u);
        BlackMarketLine l = Line(u.kind, u.grade);
        if (l != null)
            l.allFound = Math.Max(0, l.allFound - 1);
        Revision++;
    }

    /// <summary>Its item is unknown here: it is kept, but no longer in anybody's way.</summary>
    public void SetAside(BlackMarketUnit u)
    {
        if (!Save.stock.Remove(u))
            return;
        Save.lost.Add(u);
        Revision++;
    }

    // ------------------------------------------------------------------ players sell

    /// <summary>Does the market hold this very piece already (a crafted piece exists once: a second one is a copy)?</summary>
    public bool Holds(string mark) => held.Contains(mark);

    /// <summary>
    /// What the dealer says to a piece. It fills the demand of its own price class or of a lower one, whichever pays best; for a lower one
    /// he pays no more than a piece of that class is worth.
    /// </summary>
    public BlackMarketOffer Offer(in BlackMarketPiece piece)
    {
        var best = new BlackMarketOffer { kind = piece.kind, reason = "" };
        int own = BlackMarketRules.GradeOf(piece.worth);
        bool full = false;
        for (int g = own; g >= 0; g--)
        {
            if (!IsSought(piece.kind, g))
                continue;
            Read(piece.kind, g, out double lately, out double sold, out int inStore);
            if (inStore >= BlackMarketRules.Room(lately))
            {
                full = true;
                continue;
            }
            double level = rules.Level(lately, sold, inStore);
            int pay = rules.Pay(piece, g, level);
            if (pay <= best.price)
                continue;
            best.price = pay;
            best.grade = g;
            best.level = level;
        }
        if (best.price > 0 && Save.stock.Count >= BlackMarketRules.MostStock)
            best.reason = "My storehouse is full. Come back later.";
        else if (best.price > 0 && rules.limitedPurse && best.price > Save.purse)
            best.reason = "I have not that much money left. Come back later.";
        else if (best.price > 0)
            return best;
        else if (full)
            best.reason = "I have enough of these. Come back later.";
        else
            best.reason = AnyAbove(piece.kind, own) ? "Only dearer ones are wanted." : "Nobody looks for such things here.";
        best.price = 0;
        return best;
    }

    private bool AnyAbove(string kind, int grade)
    {
        for (int g = grade + 1; g <= BlackMarketRules.HighestGrade; g++)
            if (IsSought(kind, g))
                return true;
        return false;
    }

    /// <summary>A sale went through: the piece goes into the store, the money leaves the purse.</summary>
    public void Buy(in BlackMarketOffer offer, BlackMarketUnit u)
    {
        BlackMarketLine l = Count(offer.kind, offer.grade);
        l.sold += 1d;
        l.allSold++;
        l.allPaid += offer.price;
        if (rules.limitedPurse)
            Save.purse = Math.Max(0d, Save.purse - offer.price);
        u.kind = offer.kind;
        u.grade = offer.grade;
        u.paid = offer.price;
        u.at = Now;
        if (held.Add(u.mark))
            Save.stock.Add(u);
        Revision++;
    }

    /// <summary>Everything on its way arrives now (a button in the editor).</summary>
    public void DeliverNow()
    {
        foreach (BlackMarketUnit u in Save.stock)
            u.at = Math.Min(u.at, Now - rules.delivery);
        Revision++;
    }
}
