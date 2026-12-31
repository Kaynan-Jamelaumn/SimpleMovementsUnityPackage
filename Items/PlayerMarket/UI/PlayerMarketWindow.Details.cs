using System;
using System.Collections.Generic;
using System.Linq;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The right side of the player market's window: what is chosen in the list, what there is to know about it, and what can be done with it - buy it, order it,
/// put it up for sale or sell it at once, ask another price, take it back - and in the last tab what waits and what happened.
/// </summary>
public partial class PlayerMarketWindow
{
    /// <summary>An offer of the chosen good: a line that is filled again and again.</summary>
    private sealed class OfferLine
    {
        public RuneButton button;
        public TextMeshProUGUI name, under;
        public LedgerUI.Sum price;
        public PlayerMarketOfferRow row;
    }

    private const int MostOrdersShown = 5;
    /// <summary>How wide the text about a thing is, and the line above the buttons; and how high the first may become before it is scrolled (less beside a list of offers).</summary>
    private const float AboutWidth = 400f, RemarkWidth = 422f, MostAbout = 150f, LittleAbout = 66f;

    // what is chosen
    private int offersFrom;
    private bool ordering;
    private long offer;
    /// <summary>How good an ordered thing must be: 0 = any will do, else the so-manieth word for it. Begins with "Good": who asks for anything gets the worst there is.</summary>
    private int grade = UsualGrade;
    private const int UsualGrade = 2;
    private string filledFor = "";

    // the parts, from top to bottom
    private RectTransform details, choose, aboutBox, sides, offersBox, offersFoot, gradeRow, totalRow;
    private LedgerUI.Slot picture;
    private TextMeshProUGUI title, subtitle, about, offersPage, gradeText, totalWord, remark;
    private LedgerUI.Facts facts;
    private RuneButton forSale, toOrder, offersBack, offersOn, act, other;
    private RectTransform offersList;
    private readonly List<OfferLine> offerLines = new List<OfferLine>();
    private PlayerMarketAmount amount;
    private PlayerMarketPriceField price;
    private LedgerUI.Sum total;
    private Action onAct, onOther;

    // ------------------------------------------------------------------ building

    private void BuildDetails(Transform page)
    {
        RectTransform card = LedgerUI.Note(page, "Details", 20, 0f);
        InventoryUIFactory.Size(card, 462f, -1f, 0f);
        choose = LedgerUI.Empty(card, LedgerArt.Sign.Pouch, out TextMeshProUGUI hint, out _);
        hint.text = "Choose something on the left.";

        details = UITheme.Column("Chosen", card, 0, 8f);
        details.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
        RectTransform head = LedgerUI.Row("Head", details, 88f, 16f);
        picture = LedgerUI.NewSlot(head, 88f);
        RectTransform words = UITheme.Column("Words", head, 0, 4f);
        words.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
        InventoryUIFactory.Size(words, 80f, -1f, 1f);
        title = LedgerUI.Paragraph(words, "", 21f, LedgerUI.Ink, LedgerUI.Face.Bold);
        title.lineSpacing = 0f;
        title.alignment = TextAlignmentOptions.MidlineLeft;
        // (As high as it is, one line or two, so that it stands in the middle of the picture. What is longer is written smaller.)
        InventoryUIFactory.Size(LedgerUI.Shrinks(title, 14f), -1f, -1f, 1f);
        subtitle = LedgerUI.Shrinks(LedgerUI.Label(words, "", 15.5f, LedgerUI.Soft, LedgerUI.Face.Body, -1f, 24f), 12.5f);
        facts = LedgerUI.NewFacts(details);
        RectTransform text = LedgerUI.Scroll(details, "About", out _);
        aboutBox = (RectTransform)text.parent.parent;
        about = LedgerUI.Paragraph(text, "", 15.5f, LedgerUI.Soft);

        sides = LedgerUI.Row("Sides", details, 38f, 6f);
        forSale = LedgerUI.Button(sides, "For Sale", () => TurnSide(false), LedgerUI.Look.Choice, -1f, 38f, 16f);
        toOrder = LedgerUI.Button(sides, "Order", () => TurnSide(true), LedgerUI.Look.Choice, -1f, 38f, 16f);
        offersList = LedgerUI.Scroll(details, "Offers", out _);
        offersBox = (RectTransform)offersList.parent.parent;
        offersFoot = LedgerUI.Row("Pages", details, 32f, 8f);
        UITheme.Spacer(offersFoot);
        offersBack = LedgerUI.IconButton(offersFoot, RuneIcon.ChevronLeft, () => TurnOffers(-1), LedgerUI.Look.Paper, 30f);
        offersPage = LedgerUI.Label(offersFoot, "", 15f, LedgerUI.Soft, LedgerUI.Face.Body, 150f, 30f, TextAlignmentOptions.Center);
        offersOn = LedgerUI.IconButton(offersFoot, RuneIcon.ChevronRight, () => TurnOffers(1), LedgerUI.Look.Paper, 30f);
        UITheme.Spacer(offersFoot);

        // (What is free lies here: the buttons keep their place, whatever is written above them.)
        RectTransform rest = InventoryUIFactory.Rect("Rest", details);
        rest.gameObject.AddComponent<LayoutElement>().flexibleHeight = 0.001f;

        gradeRow = LedgerUI.Row("Grade", details, 42f, 6f);
        LedgerUI.Label(gradeRow, "How good", 17f, LedgerUI.Soft);
        LedgerUI.IconButton(gradeRow, RuneIcon.ChevronLeft, () => TurnGrade(-1), LedgerUI.Look.Paper, 38f);
        gradeText = LedgerUI.Label(gradeRow, "", 16.5f, LedgerUI.Ink, LedgerUI.Face.Bold, 176f, 38f, TextAlignmentOptions.Center);
        LedgerUI.IconButton(gradeRow, RuneIcon.ChevronRight, () => TurnGrade(1), LedgerUI.Look.Paper, 38f);
        amount = new PlayerMarketAmount(details, ShowButtons);
        price = new PlayerMarketPriceField(details, "Price each", ShowButtons);
        LedgerUI.Rule(details);
        totalRow = LedgerUI.Row("Total", details, 36f, 10f);
        totalWord = LedgerUI.Label(totalRow, "", 18f, LedgerUI.Ink, LedgerUI.Face.Bold, 200f, 36f);
        total = LedgerUI.NewSum(totalRow, 27f, LedgerUI.Ink, -1f, 36f);
        remark = LedgerUI.Paragraph(details, "", 15.5f, LedgerUI.Soft);
        act = LedgerUI.Button(details, "Buy", () => onAct?.Invoke(), LedgerUI.Look.Gold, -1f, 56f, 21f, null, LedgerUI.Face.Head);
        other = LedgerUI.Button(details, "Take Back", () => onOther?.Invoke(), LedgerUI.Look.Paper, -1f, 46f, 17f);
    }

    /// <summary>The line above the buttons: what goes with the sum, what is wrong with it, or what the button asks.</summary>
    private void Remark(string text, Color ink)
    {
        remark.text = text;
        remark.color = ink;
        On(remark, text.Length > 0);
        // (All of it has to be seen: when the column is full, the description above gives way.)
        if (text.Length > 0)
            InventoryUIFactory.Size(remark, -1f, Mathf.Ceil(remark.GetPreferredValues(text, RemarkWidth, 10000f).y));
    }

    private void Total(string word, long sum, bool enough = true)
    {
        Need(totalRow);
        totalWord.text = word;
        total.Show(sum, money, "", enough ? LedgerUI.Ink : LedgerUI.Red);
    }

    // ------------------------------------------------------------------ another thing was chosen

    private void NewDetails()
    {
        offersFrom = 0;
        ordering = false;
        offer = 0;
        grade = UsualGrade;
        filledFor = "";
        amount.Within(1);
        amount.Set(1);
        price.Set(0);
        ToTop();
        ShowDetails();
    }

    /// <summary>Another list, another text: they are read from their beginning.</summary>
    private void ToTop() => offersList.anchoredPosition = ((RectTransform)about.transform.parent).anchoredPosition = Vector2.zero;

    private void TurnSide(bool order)
    {
        Unsure();
        ToTop();
        ordering = order;
        filledFor = "";
        ShowDetails();
    }

    private void TurnOffers(int by)
    {
        Unsure();
        ToTop();
        offersFrom = Mathf.Max(0, offersFrom + by * PlayerMarketPages.Length);
        offer = 0;
        Look();
    }

    private void TurnGrade(int by)
    {
        Unsure();
        int most = Good != null ? PlayerMarketGoods.Grades(Good.kind).Count : 0;
        grade = (grade + by + most + 1) % (most + 1);
        filledFor = "";
        ShowDetails();
    }

    /// <summary>The page of the chosen good, when it is there.</summary>
    private PlayerMarketGoodPage Good => tab == Tab.Buy && view != null && chosen.Length > 0 && view.good.kind.Length > 0 ? view.good : null;

    /// <summary>How good an ordered thing must be at least.</summary>
    private float Least => grade > 0 && Good != null ? PlayerMarketGoods.Grades(Good.kind)[grade - 1].from : 0f;

    // ------------------------------------------------------------------ showing

    private static void On(Component c, bool on)
    {
        if (c.gameObject.activeSelf != on)
            c.gameObject.SetActive(on);
    }

    /// <summary>Shows what is chosen, or what waits.</summary>
    private void ShowDetails()
    {
        bool open = view != null && view.closed.Length == 0;
        Row row = Chosen;
        bool something = open && (tab == Tab.Waiting || tab == Tab.Buy && Good != null || tab != Tab.Buy && row != null);
        On(details, something);
        On(choose, open && !something && tab != Tab.Waiting);
        onAct = onOther = null;
        if (!something)
            return;
        needed.Clear();
        On(act, true);
        facts.Begin();
        switch (tab)
        {
            case Tab.Buy: ShowGood(Good, row); break;
            case Tab.Sell: ShowBag((PlayerMarketBagRow)row.what); break;
            case Tab.Mine: ShowMine((PlayerMarketMineRow)row.what); break;
            default: ShowWaiting(); break;
        }
        facts.End();
        ShowButtons();
        // (What nobody asked for goes now. Nothing is switched off and on again on the way: who writes in a field would be thrown out of it whenever the window looks.)
        foreach (Component c in new Component[] { aboutBox, sides, offersBox, offersFoot, gradeRow, amount.Row, price.Row, totalRow, other })
            if (!needed.Contains(c))
                On(c, false);
    }

    /// <summary>The parts of the right side the chosen thing needs.</summary>
    private readonly HashSet<Component> needed = new HashSet<Component>();

    private void Need(Component part, bool on = true)
    {
        if (on)
            needed.Add(part);
        else
            needed.Remove(part);
        On(part, on);
    }

    private void Head(string name, string under, Sprite sprite, string kind = "")
    {
        title.text = name;
        On(subtitle, under.Length > 0);
        subtitle.text = under;
        picture.Show(sprite, false, SignOf(kind));
        picture.Count(0);
    }

    private void About(string text, bool rich)
    {
        Need(aboutBox, !string.IsNullOrEmpty(text));
        about.richText = rich;
        about.text = rich ? LedgerUI.OnPaper(text) : text ?? "";
        // (Beside a list of offers it takes no more than it needs: the rest is theirs.)
        float high = about.GetPreferredValues(about.text, AboutWidth, 10000f).y + 12f;
        LayoutElement box = aboutBox.GetComponent<LayoutElement>();
        box.minHeight = 0f;
        box.preferredHeight = Mathf.Min(high, tab == Tab.Buy && Good.offers.Count > 2 ? LittleAbout : MostAbout);
        box.flexibleHeight = tab == Tab.Buy ? 0f : 1f;
    }

    /// <summary>What things of this kind fetch, as far as anybody knows.</summary>
    private void Usually(int usual, int last, int sales)
    {
        if (sales <= 0)
            facts.Say("Usual price", "none sold yet");
        else if (sales < PlayerMarketRules.EnoughSales)
            facts.Money("Last sold for", last, money);
        else
            facts.Money("Usual price", usual, money);
    }

    // ------------------------------------------------------------------ a good: buying and ordering

    private void ShowGood(PlayerMarketGoodPage g, Row row)
    {
        CraftDesign design = PlayerMarketGoods.DesignOf(g.kind);
        ItemSO item = design == null ? PlayerMarketGoods.ItemOf(g.kind) : null;
        Head(g.name.Length > 0 ? g.name : row != null ? row.name : chosenName, PlayerMarketGoods.SortOf(g.kind), PlayerMarketPictures.Of(g.kind, g.look), g.kind);
        IReadOnlyList<(string word, float from)> grades = PlayerMarketGoods.Grades(g.kind);
        if (grades.Count == 0)
            Usually(g.usual, g.last, g.sales);
        if (item != null && item.Price > 0f)
            facts.Money(grades.Count > 0 ? "A merchant pays at most" : "A merchant pays about", (long)Math.Round(item.Price * PlayerMarketRules.Merchant), money);
        if (PlayerMarketGoods.KeepsFor(g.kind) is string keeps)
            facts.Say("Keeps for", $"{keeps} of play");

        PlayerMarketOfferRow picked = Picked(g);
        // (In its line there is no room for all of that.)
        if (goods != Goods.Wanted && !ordering && picked != null && picked.usual > 0)
            facts.Money("Such ones fetch", picked.usual, money);
        if (picked != null && picked.about.Length > 0)
            About(Whole(picked), false);
        else if (item != null)
            About(string.Join("\n", PlayerMarketGoods.Tooltip(item, null, 1).Prepend(item.Description).Where(l => !string.IsNullOrWhiteSpace(l))), true);
        else
            About(design != null ? "Forged by a player. What it is made of and how well it is made tells what it can do." : "", false);

        Need(offersBox);
        if (goods == Goods.Wanted)
        {
            // (Who looks at what others look for has something to sell. To order one too, there are the other two lists.)
            ordering = true;
            ShowOfferLines(g.orders);
            act.Text = "Sell Yours";
            onAct = SellYours;
            return;
        }
        Need(sides);
        forSale.Text = g.all > 0 ? $"For Sale  {Many(g.all)}" : "For Sale";
        toOrder.Text = g.wanted > 0 ? $"Order  ({Many(g.wanted)} wanted)" : "Order";
        On(toOrder, g.canOrder);
        if (!g.canOrder)
            ordering = false;
        // (Nobody sells it: then it can only be ordered.)
        else if (g.all == 0 && filledFor.Length == 0)
            ordering = true;
        forSale.Chosen = !ordering;
        toOrder.Chosen = ordering;
        if (ordering)
            ShowOrdering(g, grades);
        else
            ShowOffers(g);
    }

    /// <summary>All there is to say about an offer: what stands in its line, and what its tooltip says.</summary>
    private static string Whole(PlayerMarketOfferRow o)
    {
        // (The tooltip of forged gear begins as its line does, with how well it is made: that is said once.)
        string made = o.words.Split('(')[0];
        int next = o.about.IndexOf('\n');
        string about = made.Length == 0 || !o.about.StartsWith(made, StringComparison.Ordinal) ? o.about : next >= 0 ? o.about.Substring(next + 1) : "";
        return $"{o.words}\n{about}".Trim();
    }

    /// <summary>The offer that is chosen: what is all alike is bought by number, from the cheapest on (its first line stands for all).</summary>
    private PlayerMarketOfferRow Picked(PlayerMarketGoodPage g)
    {
        PlayerMarketOfferRow r = offer != 0 ? g.offers.Find(o => o.id == offer && !o.mine) : null;
        return r ?? g.offers.Find(o => o.id == 0) ?? g.offers.Find(o => !o.mine);
    }

    private void ShowOffers(PlayerMarketGoodPage g)
    {
        PlayerMarketOfferRow picked = Picked(g);
        offer = picked != null ? picked.id : 0;
        Need(offersFoot, g.all > PlayerMarketPages.Length && g.offers.Exists(o => o.id != 0 && !o.mine));   // (what is all alike is bought from the cheapest on: the dearer pages would reckon wrongly)
        offersFrom = g.from;
        offersPage.text = $"{g.from + 1} - {g.from + g.offers.Count} of {g.all}";
        offersBack.interactable = g.from > 0;
        offersOn.interactable = g.from + g.offers.Count < g.all;
        ShowOfferLines(g.offers);
        bool any = picked != null;
        Need(amount.Row, any);
        On(act, any);
        if (any)
            amount.Within(picked.id == 0 ? g.offers.Where(o => o.id == 0).Sum(o => o.count) : picked.count);
        act.Text = "Buy";
        onAct = Buy;
    }

    private void ShowOfferLines(List<PlayerMarketOfferRow> offers)
    {
        while (offerLines.Count < offers.Count)
        {
            var l = new OfferLine();
            l.button = LedgerUI.ListRow(offersList, 48f, () => Pick(l.row), 8f);
            LedgerUI.Words(l.button.face, 16.5f, 14f, out l.name, out l.under);
            l.price = LedgerUI.NewSum(l.button.face, 19f, LedgerUI.Ink, 0f, 34f);
            offerLines.Add(l);
        }
        for (int i = 0; i < offerLines.Count; i++)
        {
            OfferLine l = offerLines[i];
            l.row = i < offers.Count ? offers[i] : null;
            On(l.button, l.row != null);
            if (l.row == null)
                continue;
            PlayerMarketOfferRow o = l.row;
            string from = o.mine ? "yours" : o.by.Length > 0 ? $"from {o.by}" : "";
            l.name.text = ordering ? $"{Many(o.count)} wanted" : o.words.Length > 0 && o.count == 1 ? o.name : $"{Many(o.count)} {(o.count == 1 ? "piece" : "pieces")}";
            l.under.text = ordering ? Join(o.least > 0f ? "at least " + WordFor(o.least) : "", o.mine ? "yours" : o.by.Length > 0 ? $"for {o.by}" : "")
                : Join(o.words, from);
            On(l.under, l.under.text.Length > 0);
            l.name.color = o.mine ? LedgerUI.Soft : LedgerUI.Ink;
            l.price.Show(o.price, money);
        }
    }

    private static string Join(params string[] parts) => string.Join("  ·  ", parts.Where(p => p.Length > 0));

    private string WordFor(float least)
    {
        string word = "";
        foreach ((string w, float from) in PlayerMarketGoods.Grades(Good != null ? Good.kind : ""))
            if (least >= from - 1e-4f)
                word = w;
        return word.Length > 0 ? word : $"{least * 100:0}%";
    }

    private void Pick(PlayerMarketOfferRow o)
    {
        if (o == null || ordering || o.mine || busy)
            return;
        Unsure();
        offer = o.id;
        amount.Set(1);
        ShowDetails();
    }

    /// <summary>What so many cost: of one offer, or of what is all alike from the cheapest on.</summary>
    private long Cost(PlayerMarketGoodPage g, int n)
    {
        PlayerMarketOfferRow picked = Picked(g);
        if (picked == null)
            return 0;
        if (picked.id != 0)
            return (long)picked.price * n;
        long sum = 0;
        foreach (PlayerMarketOfferRow o in g.offers.Where(o => o.id == 0))
        {
            int some = Math.Min(n, o.count);
            sum += (long)some * o.price;
            n -= some;
        }
        return sum;
    }

    private void Buy()
    {
        PlayerMarketGoodPage g = Good;
        PlayerMarketOfferRow picked = g != null ? Picked(g) : null;
        if (picked == null || busy)
            return;
        int n = amount.Value;
        long cost = Cost(g, n), id = picked.id;
        if (IsSure(act, $"{Pieces(n, picked.name)} for {Sum(cost)}?"))
            Do(id == 0 ? PlayerMarketService.Buy : PlayerMarketService.BuyFrom, q =>
            {
                q.kind = g.kind;   // (what the question named: another line may be chosen already, whose page is still on its way)
                q.id = id;
                q.count = n;
                q.sum = cost;
            });
    }

    private static string Pieces(int n, string name) => n == 1 ? name : $"{Many(n)} {name}";

    /// <summary>Turns to the player's bag, to what somebody looks for.</summary>
    private void SellYours()
    {
        string kind = chosen;
        Turn(Tab.Sell);
        wish = kind;
    }

    // ------------------------------------------------------------------ ordering

    private void ShowOrdering(PlayerMarketGoodPage g, IReadOnlyList<(string word, float from)> grades)
    {
        Need(offersBox, g.orders.Count > 0);
        ShowOfferLines(g.orders.Take(MostOrdersShown).ToList());
        Need(gradeRow, grades.Count > 0);
        grade = Mathf.Clamp(grade, 0, grades.Count);
        gradeText.text = grade == 0 ? "any will do" : $"at least {grades[grade - 1].word}";
        Need(amount.Row);
        Need(price.Row);
        amount.Within(PlayerMarketRules.MostPieces, false);
        string what = $"order {g.kind} {grade}";
        if (filledFor != what)
        {
            filledFor = what;
            price.Set(Propose(g));
        }
        act.Text = "Order";
        onAct = Order;
    }

    /// <summary>Which price stands there first: a little more than others offer for as good a one, unless that is a bait; else what one usually fetches, else what is fair.</summary>
    private int Propose(PlayerMarketGoodPage g)
    {
        PlayerMarketOfferRow best = g.orders.Find(o => !o.mine && o.least >= Least - 1e-4f);
        double fair = PlayerMarketGoods.WorthOf(g.kind, grade > 0 ? Least : 0.5f) * (PlayerMarketGoods.DesignOf(g.kind) != null ? PlayerMarketRules.FairForMade : PlayerMarketRules.Fair);
        // (Three characters of one player can make a usual price: by itself no more than a multiple of the worth is written here. The usual one stands above.)
        double known = g.sales < PlayerMarketRules.EnoughSales ? Math.Round(fair) : fair < 1d ? g.usual : Math.Min(g.usual, Math.Round(4d * fair + 20d));
        // (And who pays a multiple for something nobody can bring only wants to be copied.)
        double first = best != null && best.price < 2d * Math.Max(1d, known) ? best.price + 1d : known;
        return (int)Math.Min(PlayerMarketRules.DearestPiece, Math.Max(PlayerMarketService.LeastPrice(g.kind, Least), first));
    }

    /// <summary>So many of an order will wait for somebody. Those that are for sale at that price already are bought at once: they cost no fee and use no place.</summary>
    private static int Waits(PlayerMarketGoodPage g, int n, int each)
    {
        // (Of things that are better and worse the page does not say which are good enough: then all of it may wait.)
        bool alike = PlayerMarketGoods.Grades(g.kind).Count == 0;
        return Math.Max(0, n - (alike ? g.offers.Where(o => !o.mine && o.price <= each).Sum(o => o.count) : 0));
    }

    private void Order()
    {
        PlayerMarketGoodPage g = Good;
        if (g == null || busy || price.Value <= 0)
            return;
        int n = amount.Value, each = price.Value;
        float least = Least;
        long pay = (long)n * each, fee = Rules.OrderFee((long)Waits(g, n, each) * each);
        if (IsSure(act, $"Order {Pieces(n, g.name)} for {Sum(pay)}? The money is paid now and waits here{(fee > 0 ? $"; the fee of {Sum(fee)} does not come back" : "")}."))
            Do(PlayerMarketService.OrderIt, q =>
            {
                q.kind = g.kind;
                q.count = n;
                q.price = each;
                q.least = least;
            });
    }

    /// <summary>What the city takes, as the clerk said: for the sums that are shown before anybody clicks.</summary>
    private PlayerMarketRules Rules => new PlayerMarketRules { fee = view.fee, tax = view.tax, feeOnOrders = view.feeOnOrders };

    // ------------------------------------------------------------------ selling

    private void ShowBag(PlayerMarketBagRow r)
    {
        ItemSO item = ItemDatabase.Item(r.item);
        Head(r.name, r.words, item != null ? item.Icon : null, r.kind);
        picture.Count(r.count);
        bool can = r.reason.Length == 0;
        On(act, can);
        if (!can)
            return;
        if (r.lowest > 0)
            facts.Money("Others ask", r.lowest, money);
        if (r.sales <= 0)
            facts.Say("Usual price", "none sold yet");
        else
            facts.Money(r.sales < PlayerMarketRules.EnoughSales ? "The last ones fetched" : "Usual price", r.usual, money);
        facts.Money("A merchant pays about", MerchantPays(r), money);
        if (PlayerMarketGoods.KeepsFor(r.kind) != null)
            facts.Say("While it is for sale", "it goes on spoiling");
        if (item != null)
            About(string.Join("\n", PlayerMarketGoods.Tooltip(item, null, 1).Where(l => !string.IsNullOrWhiteSpace(l))), true);
        Need(amount.Row);
        Need(price.Row);
        amount.Within(r.count);
        if (filledFor != chosen)
        {
            filledFor = chosen;
            price.Set(r.price);
            // (Nine of ten are good enough for who ordered them: then nine are proposed.)
            int wanted = r.bids.Sum(b => b.count);
            amount.Set(wanted > 0 ? wanted : r.count);
        }
        act.Text = "Put Up For Sale";
        onAct = PutUp;
        Need(other, r.bids.Count > 0);
        onOther = SellNow;
    }

    /// <summary>So many of them will wait for a buyer. Those that somebody pays as much for already are sold at once: they cost no fee and use no place.</summary>
    private static int Stays(PlayerMarketBagRow r, int n, int each)
    {
        // (Of things that are better and worse a whole stack may be too poor for who ordered them: then all of it stands there.)
        bool atOnce = n <= r.bids.Sum(b => b.count) || PlayerMarketGoods.Grades(r.kind).Count == 0;
        return Math.Max(0, n - (atOnce ? r.bids.Where(b => b.price >= each).Sum(b => b.count) : 0));
    }

    private static int MerchantPays(PlayerMarketBagRow r) => (int)Math.Round(r.worth * PlayerMarketRules.Merchant);

    /// <summary>What the best of a stack bring at once: so many, for so much.</summary>
    private (int count, long sum) Now(PlayerMarketBagRow r)
    {
        int left = amount.Value;
        long sum = 0;
        foreach (PlayerMarketBid b in r.bids)
        {
            int some = Math.Min(left, b.count);
            sum += (long)some * b.price;
            left -= some;
        }
        return (amount.Value - left, sum);
    }

    private void Sell(PlayerMarketBagRow r, string how, int n, int each, long sum) => Do(how, q =>
    {
        q.item = r.item;
        q.area = r.area;
        q.index = r.index;
        q.count = n;
        q.price = each;
        q.sum = sum;
    });

    private void PutUp()
    {
        if (!(Chosen?.what is PlayerMarketBagRow r) || busy || price.Value <= 0)
            return;
        int n = amount.Value, each = price.Value, fetches = Math.Max(r.usual, Mathf.RoundToInt(r.worth));
        long fee = Rules.Fee((long)Stays(r, n, each) * each);
        string keeps = fee > 0 ? $" The fee of {Sum(fee)} does not come back." : "";
        // (Two prices nobody means: less than any merchant pays - for forged gear less than a dealer does - and the price of all of them for each.)
        // (A dealer is there when the loot takes what players make.)
        bool dealer = PlayerMarketGoods.DesignOf(r.kind) != null && ItemDropManager.Supplier != null;
        double floor = r.worth * (dealer ? 0.6 : PlayerMarketRules.Merchant);
        string question = each < floor ? $"That is little: {(dealer ? "a dealer" : "any merchant")} gives about {Sum((long)Math.Round(floor))} at once. Put {Pieces(n, r.name)} up at {Sum(each)}{(n > 1 ? " each" : "")}?{keeps}"
            : fetches > 0 && each > 3L * fetches ? $"That is much: such things fetch about {Sum(fetches)}{(n > 1 ? " each" : "")}. Put {Pieces(n, r.name)} up at {Sum(each)}{(n > 1 ? " each" : "")}?{keeps}"
            : $"Put {Pieces(n, r.name)} up at {Sum(each)}{(n > 1 ? " each" : "")}?{keeps}";
        if (IsSure(act, question))
            Sell(r, PlayerMarketService.PutUp, n, each, 0);
    }

    private void SellNow()
    {
        if (!(Chosen?.what is PlayerMarketBagRow r) || busy)
            return;
        (int n, long sum) = Now(r);
        if (n > 0 && IsSure(other, $"Sell {Pieces(n, r.name)} for {Sum(sum)}?{(view.tax > 0f ? $" About {Sum(sum - Rules.Tax(sum))} of it is yours." : "")}"))
            Sell(r, PlayerMarketService.SellNow, n, 0, sum);
    }

    // ------------------------------------------------------------------ one's own

    private void ShowMine(PlayerMarketMineRow r)
    {
        Head(r.name, r.words, PlayerMarketPictures.Of(r.kind, r.look), r.kind);
        picture.Count(r.count);
        if (r.order)
        {
            facts.Money(r.first > 1 ? "You pay, for each" : "You pay", r.price, money);
            facts.Say("Ordered", $"{Many(r.first)}{(r.first > r.count ? $", {Many(r.count)} still to come" : "")}");
            if (r.least > 0f)
                facts.Say("How good", $"at least {PlayerMarketGoods.Grades(r.kind).LastOrDefault(g => r.least >= g.from - 1e-4f).word ?? $"{r.least * 100:0}%"}");
        }
        else
        {
            facts.Money(r.first > 1 ? "You ask, for each" : "You ask", r.price, money);
            if (r.first > 1)
                facts.Say("Sold", $"{Many(r.first - r.count)} of {Many(r.first)}");
        }
        int hours = (int)Math.Ceiling(r.left);
        facts.Say("Stands here", r.left < 0d ? "until somebody comes" : hours == 1 ? "1 more hour of play" : $"{Many(hours)} more hours of play");
        Need(other);
        other.Text = sure == other ? other.Text : "Take Back";
        onOther = TakeBack;
        On(act, !r.order);
        Need(price.Row, !r.order);
        if (r.order)
            return;
        if (filledFor != chosen)
        {
            filledFor = chosen;
            price.Set(r.price);
        }
        act.Text = "Ask This Price";
        onAct = NewPrice;
    }

    private void NewPrice()
    {
        if (!(Chosen?.what is PlayerMarketMineRow r) || busy || price.Value <= 0)
            return;
        int each = price.Value;
        long fee = Rules.Fee((long)r.count * each);
        if (IsSure(act, $"Ask {Sum(each)}{(r.count > 1 ? " each" : "")} from now on?{(fee > 0 ? $" It costs the fee again: {Sum(fee)}." : "")}"))
            Do(PlayerMarketService.NewPrice, q =>
            {
                q.id = r.id;
                q.price = each;
            });
    }

    private void TakeBack()
    {
        if (!(Chosen?.what is PlayerMarketMineRow r) || busy)
            return;
        if (IsSure(other, r.order ? $"Take the order back? Your {Sum((long)r.count * r.price)} come back." : $"Take {Pieces(r.count, r.name)} back?{(view.fee > 0f ? " The fee does not come back." : "")}"))
            Do(PlayerMarketService.TakeBack, q => q.id = r.id);
    }

    // ------------------------------------------------------------------ what waits

    private void ShowWaiting()
    {
        bool something = view.money > 0 || view.box.Count > 0;
        int things = view.box.Sum(r => r.count);
        Head(something ? "It waits for you" : "Nothing waits for you", things == 0 ? "" : things == 1 ? "1 thing" : $"{Many(things)} things", LedgerUI.Coin(money));
        if (view.money > 0)
            facts.Money("Money", view.money, money);
        About(view.news.Count > 0 ? "What happened lately:\n" + string.Join("\n", view.news.Select(n => "•  " + n)) : "What you sell is paid to you wherever you are." + (view.orders ? " What you ordered is laid here when somebody brings it." : ""), false);
        On(act, something);
        act.Text = "Take Everything";
        onAct = () =>
        {
            if (!busy)
                Do(PlayerMarketService.Collect, q => { });
        };
    }

    // ------------------------------------------------------------------ sums and buttons

    /// <summary>What it costs or brings as the numbers stand, and whether it can be done.</summary>
    private void ShowButtons()
    {
        if (view == null || !details.gameObject.activeSelf)
            return;
        if (sure != null)
        {
            if (!busy && Remarked)
                return;
            Unsure();   // (another number was written while the button asked)
        }
        long have = purse != null && money != null ? purse.GetBalance(money) : 0;
        bool can = !busy;
        string note = "", wrong = "";
        if (tab == Tab.Buy && Good is PlayerMarketGoodPage g)
        {
            if (goods == Goods.Wanted)
            {
                int carried = Chosen?.what is PlayerMarketGoodRow wanted ? wanted.have : 0;
                note = carried > 0 ? $"You carry {Many(carried)}. Whoever ordered it has paid already: the money is yours at once." : "";
                wrong = carried > 0 ? "" : bag != null && bag.GetBagItems().Exists(i => i.itemScriptableObject is CraftPieceItemSO && g.name.StartsWith(i.itemScriptableObject.Name, StringComparison.Ordinal))
                    ? "Yours is a piece worked by hand: such pieces are not ordered. Put it up under Sell." : "You carry none of it.";
                foreach (OfferLine l in offerLines)
                    l.button.Chosen = false;
            }
            else if (!ordering && Picked(g) is PlayerMarketOfferRow picked)
            {
                long cost = Cost(g, amount.Value);
                Total("You pay", cost, cost <= have);
                wrong = Enough(cost, have);
                int left = amount.Value;
                foreach (OfferLine l in offerLines)
                    if (l.row != null)
                    {
                        // (Bought by number: the lines it is taken from light up.)
                        l.button.Chosen = picked.id == 0 ? l.row.id == 0 && left > 0 : l.row.id == picked.id;
                        left -= l.row.id == 0 ? l.row.count : 0;
                    }
            }
            else if (ordering)
            {
                foreach (OfferLine l in offerLines)
                    l.button.Chosen = false;
                int each = price.Value, merchants = PlayerMarketService.LeastPrice(g.kind, Least), waits = Waits(g, amount.Value, each);
                long pay = (long)amount.Value * each, fee = Rules.OrderFee((long)waits * each);
                wrong = each <= 0 ? price.Problem : TooMuch(each, pay) ?? (each < merchants ? $"Any merchant pays {Sum(merchants)}: nobody would bring it for less." : Enough(pay + fee, have));
                if (wrong.Length == 0 && waits > 0)
                    wrong = Places();
                note = $"{(fee > 0 ? $"{Sum(fee)} of it is the fee. " : "")}Whoever has it brings it here.";
                Total("You pay now", each > 0 && TooMuch(each, pay) == null ? pay + fee : -1, pay + fee <= have);
            }
            else
                note = g.all > 0 ? "All of them are yours." : "Nobody sells one just now.";
        }
        else if (tab == Tab.Sell && Chosen?.what is PlayerMarketBagRow r)
        {
            if (r.reason.Length > 0)
                wrong = r.reason;
            else
            {
                int each = price.Value, stays = Stays(r, amount.Value, each);
                long whole = (long)amount.Value * each, fee = Rules.Fee((long)stays * each);
                // (Who pays as much for them already pays their own price, now.)
                long brings = (long)stays * each;
                int left = amount.Value - stays;
                foreach (PlayerMarketBid b in r.bids.Where(b => b.price >= each))
                {
                    int some = Math.Min(left, b.count);
                    brings += (long)some * b.price;
                    left -= some;
                }
                Total("When sold, you get", each > 0 && TooMuch(each, whole) == null ? brings - Rules.Tax(brings) : -1);
                note = $"{(fee > 0 ? $"The fee of {Sum(fee)} is paid now. " : "")}{(view.alone ? "You play alone: only another character of yours could buy it here." : "")}".Trim();
                wrong = each <= 0 ? price.Problem : TooMuch(each, whole) ?? Enough(fee, have);
                if (wrong.Length == 0 && stays > 0)
                    wrong = Places();
                (int n, long sum) = Now(r);
                other.Text = $"Sell {(n > 1 ? Many(n) + " " : "")}Now:  {Sum(sum)}";
                other.interactable = !busy && n > 0;
            }
        }
        else if (tab == Tab.Mine && Chosen?.what is PlayerMarketMineRow m)
        {
            other.interactable = !busy;
            if (!m.order)
            {
                int each = price.Value;
                long fee = Rules.Fee((long)m.count * each);
                can &= each != m.price;
                wrong = each <= 0 ? price.Problem : each != m.price ? TooMuch(each, (long)m.count * each) ?? Enough(fee, have) : "";
                note = each != m.price && fee > 0 ? $"Another price costs the fee again: {Sum(fee)}." : "";
            }
        }
        else if (tab == Tab.Waiting && view.bagIsLost && (view.money > 0 || view.box.Count > 0))
            note = "What lies here is kept when the game ends. Your bag is not.";
        Remark(wrong.Length > 0 ? wrong : note, wrong.Length > 0 ? LedgerUI.Red : LedgerUI.Soft);
        act.interactable = can && wrong.Length == 0;
    }

    /// <summary>Does the question of the button still stand there?</summary>
    private bool Remarked => remark.text == sureQuestion && sureNumbers == Numbers;

    private string Numbers => $"{amount.Value} {price.Value}";

    /// <summary>Why nobody could pay that (null = somebody could).</summary>
    private string TooMuch(int each, long together) => each > PlayerMarketRules.DearestPiece || together > Math.Min(int.MaxValue, money != null ? money.MaxAmount : int.MaxValue) ? "Nobody can pay that much." : null;

    private string Enough(long cost, long have) => cost <= have ? "" : $"You need {Sum(cost)}, and have {Sum(have)}.";

    private string Places() => view.own < view.mostOwn ? "" : $"All your {view.mostOwn} places are in use. Take something back or along first.";

    /// <summary>A deed went through: what was chosen may be gone, and the numbers begin anew.</summary>
    private void Done(PlayerMarketQuestion q)
    {
        filledFor = "";
        amount.Set(1);
        if (q.act == PlayerMarketService.PutUp || q.act == PlayerMarketService.SellNow || q.act == PlayerMarketService.TakeBack || q.act == PlayerMarketService.NewPrice)
            Choose("");
    }
}
