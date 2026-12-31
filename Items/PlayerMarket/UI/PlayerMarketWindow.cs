using System;
using System.Collections.Generic;
using System.Linq;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The window of the player market: buy (what is for sale, what others look for, everything there is), sell, one's own offers and orders, and what waits.
/// Built from code, in the look of a ledger (<see cref="LedgerUI"/>). It knows nothing by itself: it asks the clerk (<see cref="NPCAsking"/>) - when it opens,
/// when something is chosen, when the bag changed, now and then - and shows the answer. What cannot be undone takes two clicks, and the same click never
/// does anything twice.
/// <para>On the left a list, on the right what is chosen in it (PlayerMarketWindow.Details.cs).</para>
/// </summary>
[DisallowMultipleComponent]
public partial class PlayerMarketWindow : NPCWindow, IExclusivePanel
{
    private enum Tab { Buy, Sell, Mine, Waiting }
    private enum Goods { ForSale, Wanted, Everything }

    private static readonly Vector2 Size = new Vector2(1500f, 900f);
    /// <summary>Seconds until the window looks again by itself, the bag has to be quiet, and nobody has typed.</summary>
    private const float LookEvery = 10f, BagRests = 0.8f, TypingRests = 0.4f;
    /// <summary>Seconds the second click has time.</summary>
    private const float SureSeconds = 10f;
    private const int PicturesAFrame = 2;

    /// <summary>What one line of the list shows.</summary>
    private sealed class Row
    {
        public string key = "", kind = "", look = "", name = "", under = "", note = "";
        /// <summary>How many lie in the slot, and what stands at the end of the line (below 0 = nothing).</summary>
        public int count;
        public long price = -1;
        public bool dim;
        /// <summary>What stands for it when it has no picture.</summary>
        public LedgerArt.Sign sign = LedgerArt.Sign.Pouch;
        /// <summary>What the clerk said about it.</summary>
        public object what;
    }

    /// <summary>A line of the list: made once, filled again and again.</summary>
    private sealed class Line
    {
        public RuneButton button;
        public LedgerUI.Slot slot;
        public TextMeshProUGUI name, under;
        public LedgerUI.Sum price;
        public Row row;
    }

    private readonly NPCAsking asking;
    private PlayerMarketClerk clerk;
    private InventoryManager bag;
    private CurrencyWallet purse;
    private CurrencyDefinition money;

    // what is shown
    private Tab tab;
    private Goods goods;
    private string search = "", sort = "", chosen = "", chosenName = "", shownList = "";
    /// <summary>The kind of thing that is to be chosen in the bag when it is shown.</summary>
    private string wish = "";
    private int order, from;
    private PlayerMarketAnswer view;
    private readonly List<Row> rows = new List<Row>();
    private List<PlayerMarketCatalogue.Entry> found;
    private bool busy, greeted;

    // the parts
    private readonly RuneButton[] tabs = new RuneButton[4], lists = new RuneButton[3];
    private readonly List<(string sort, RuneButton button)> sorts = new List<(string, RuneButton)>();
    private readonly List<Line> lines = new List<Line>();
    private readonly Queue<(Line line, Row row)> pictures = new Queue<(Line, Row)>();
    private RectTransform categories, over, list, nothing, badge, foot;
    private TextMeshProUGUI badgeText, heading, pageText, nothingText, nothingHint;
    private LedgerUI.Sum purseSum;
    private ScrollRect scroll;
    private TMP_InputField searchField;
    private RuneButton orderButton, back, on;
    private RuneMessage message;

    // the second click
    private RuneButton sure;
    private string sureLabel, sureQuestion = "", sureNumbers = "";
    private LedgerUI.Look sureLook;
    private float sureUntil;
    private int typedAt = -10;

    public PlayerMarketWindow() => asking = new NPCAsking(Answered);

    // ------------------------------------------------------------------ opening and closing

    public static void Open(PlayerMarketClerk clerk, NPCInteractionSession session)
    {
        if (clerk != null && session != null)
            NPCWindowCache.Get<PlayerMarketWindow>(session.Canvas, null, null, Create).Show(clerk, session);
    }

    public static void CloseFor(PlayerMarketClerk clerk, NPCInteractionSession session)
    {
        PlayerMarketWindow w = session != null ? NPCWindowCache.TryGet<PlayerMarketWindow>(session.Canvas, null, null) : null;
        if (w != null && ReferenceEquals(w.Session, session))
            w.Unbind();
    }

    private void Show(PlayerMarketClerk who, NPCInteractionSession session)
    {
        Bind(session);
        if (!ReferenceEquals(Session, session))
            return;
        clerk = who;
        bag = session.Inventory;
        if (bag != null)
            bag.InventoryChanged += OnBagChanged;
        purse = session.Wallet;
        if (purse != null)
            purse.BalanceChanged += OnMoneyChanged;
        asking.Forget();
        PlayerMarketPictures.Trim();
        busy = greeted = false;
        view = null;
        money = null;
        goods = Goods.ForSale;
        search = sort = "";
        foreach ((string s, RuneButton button) in sorts)
            button.Chosen = s.Length == 0;
        searchField.SetTextWithoutNotify("");
        purseSum.Show(-1, null);
        badge.gameObject.SetActive(false);
        message.Show("Here players sell to players. What is yours is kept for you.");
        Turn(Tab.Buy);
    }

    protected override void OnUnbound()
    {
        if (bag != null)
            bag.InventoryChanged -= OnBagChanged;
        bag = null;
        if (purse != null)
            purse.BalanceChanged -= OnMoneyChanged;
        purse = null;
        clerk = null;
        asking.Forget();
        pictures.Clear();
        Unsure();
    }

    /// <summary>Escape: first ends the typing, then lets go of what is chosen, then closes.</summary>
    public override void RequestClose()
    {
        bool escape = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        if (escape && Time.frameCount - typedAt <= 1)
            return;
        if (escape && chosen.Length > 0)
            Choose("");
        else
            Leave();
    }

    /// <summary>The button in the corner: back to the NPC's other options (a merchant at the same counter), or the end.</summary>
    private void Leave()
    {
        NPCInteractionSession s = Session;
        if (s != null && clerk != null)
            s.BehaviourFinished(clerk);
        if (s == null || ReferenceEquals(Session, s))
            base.RequestClose();
    }

    private void OnBagChanged()
    {
        if (tab == Tab.Sell)
            Look(BagRests);
    }

    // (On a client the money arrives a moment after the answer to a deed.)
    private void OnMoneyChanged(CurrencyDefinition c, int before, int after) => ShowPurse();

    // ------------------------------------------------------------------ asking

    protected override void Update()
    {
        base.Update();
        if (Session == null)
            return;
        if (IsTyping())
            typedAt = Time.frameCount;
        if (clerk == null || !clerk.isActiveAndEnabled)
        {
            Leave();
            return;
        }
        if (sure != null && Time.unscaledTime > sureUntil)
        {
            Unsure();
            Look();
        }
        if (!asking.IsBusy && sure == null && asking.Quiet > LookEvery)
            Look();
        asking.Update(clerk, CombatEntity.Resolve(Session.Player));
        for (int i = 0; i < PicturesAFrame && pictures.Count > 0; i++)
        {
            (Line line, Row row) = pictures.Dequeue();
            if (ReferenceEquals(line.row, row))
                line.slot.Show(PlayerMarketPictures.Of(row.kind, row.look), row.dim, row.sign);
        }
    }

    /// <summary>The question for what is to be seen now.</summary>
    private PlayerMarketQuestion Seen()
    {
        switch (tab)
        {
            case Tab.Sell: return new PlayerMarketQuestion { show = PlayerMarketPages.Bag };
            case Tab.Mine: return new PlayerMarketQuestion { show = PlayerMarketPages.Mine };
            case Tab.Waiting: return new PlayerMarketQuestion { show = PlayerMarketPages.Box };
            default:
                return new PlayerMarketQuestion
                {
                    show = goods == Goods.Wanted ? PlayerMarketPages.Wanted : PlayerMarketPages.Goods, search = search, sort = sort, order = order, from = goods == Goods.Everything ? 0 : from, kind = chosen,
                    fromOffer = offersFrom,
                };
        }
    }

    private void Look(float rest = 0f) => asking.Look(JsonUtility.ToJson(Seen()), rest);

    /// <summary>The player does something; the answer brings the page with it.</summary>
    private void Do(string act, Action<PlayerMarketQuestion> what)
    {
        PlayerMarketQuestion q = Seen();
        q.act = act;
        q.click = Guid.NewGuid().ToString("N");
        what(q);
        if (!asking.Do(JsonUtility.ToJson(q)))
            return;
        busy = true;
        Unsure();
        message.Show("One moment...");
        ShowButtons();
    }

    private void Answered(string question, string text)
    {
        if (this == null || Session == null)
            return;
        PlayerMarketQuestion q = JsonUtility.FromJson<PlayerMarketQuestion>(question);
        bool deed = !string.IsNullOrEmpty(q.act);
        if (deed)
            busy = false;
        PlayerMarketAnswer a = null;
        try
        {
            a = string.IsNullOrEmpty(text) ? null : JsonUtility.FromJson<PlayerMarketAnswer>(text);
        }
        catch (Exception e)
        {
            Debug.LogException(e, this);
        }
        if (a == null)
        {
            message.Show(deed ? "No answer. Look at My Offers and Waiting For You before you try again." : "The clerk does not answer.", RuneMessage.Tone.Bad);
            ShowButtons();
            return;
        }
        if (deed)
        {
            Unsure();
            message.Show(a.message, a.done ? RuneMessage.Tone.Good : RuneMessage.Tone.Warn);
            if (a.done)
                Done(q);
        }
        // (While a button asks "Sure?" nothing moves under the pointer. And another page may have been turned to meanwhile: it is asked for already.)
        PlayerMarketQuestion now = Seen();
        if (sure != null || q.show != now.show || q.kind != now.kind || q.search != now.search || q.sort != now.sort || q.order != now.order || q.from != now.from || q.fromOffer != now.fromOffer)
        {
            if (sure == null)
                Look();
            ShowButtons();
            return;
        }
        view = a;
        money = CurrencyDefinition.FindByKey(a.currency) ?? CurrencyDefinition.Default;
        // (On the first evening nobody sells anything: then the window shows what there is to order.)
        if (!greeted && tab == Tab.Buy && a.closed.Length == 0)
        {
            greeted = true;
            if (goods == Goods.ForSale && a.all == 0 && a.orders)
            {
                Turn(Goods.Everything);
                return;
            }
        }
        Fill();
    }

    // ------------------------------------------------------------------ pages

    private void Turn(Tab to)
    {
        tab = to;
        wish = "";
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Chosen = i == (int)to;
            InventoryUIFactory.Size(tabs[i], -1f, i == (int)to ? 50f : 44f);
        }
        categories.gameObject.SetActive(to == Tab.Buy);
        over.gameObject.SetActive(to == Tab.Buy);
        heading.gameObject.SetActive(to != Tab.Buy);
        heading.text = to == Tab.Sell ? "What You Carry" : to == Tab.Mine ? "What You Sell And Look For" : "What Is Kept For You";
        foot.gameObject.SetActive(to == Tab.Buy);
        searchField.gameObject.SetActive(to == Tab.Buy);
        from = 0;
        NewList();
    }

    private void Turn(Goods to)
    {
        goods = to;
        from = 0;
        NewList();
    }

    /// <summary>Another list: the old one goes at once, the new one comes with the answer.</summary>
    private void NewList()
    {
        for (int i = 0; i < lists.Length; i++)
            lists[i].Chosen = i == (int)goods;
        orderButton.gameObject.SetActive(goods == Goods.ForSale);
        found = null;
        view = null;
        rows.Clear();
        pictures.Clear();
        foreach (Line l in lines)
            Put(l, null);
        Choose("");
        ShowNothing("The clerk opens the book...", "");
        Look();
    }

    private void TurnPage(int by)
    {
        from = Mathf.Max(0, from + by * PlayerMarketPages.Length);
        if (goods == Goods.Everything && view != null)
            Fill();
        else
            Look();
    }

    private void TurnOrder()
    {
        order = (order + 1) % 3;
        orderButton.Text = order == PlayerMarketPages.Cheapest ? "Cheapest First" : order == PlayerMarketPages.Newest ? "Newest First" : "By Name";
        from = 0;
        Look();
    }

    private void SearchFor(string text, float rest)
    {
        search = text.Trim();
        from = 0;
        found = null;
        if (goods == Goods.Everything && view != null)
            Fill();
        else
            Look(rest);
    }

    private void SortBy(string category)
    {
        sort = category;
        foreach ((string s, RuneButton button) in sorts)
            button.Chosen = s == category;
        from = 0;
        found = null;
        if (goods == Goods.Everything && view != null)
            Fill();
        else
            Look();
    }

    // ------------------------------------------------------------------ the list

    private string Sum(long sum) => (money ?? CurrencyDefinition.Default).Format((int)Math.Max(0L, Math.Min(int.MaxValue, sum)));

    private static string Many(int n) => n.ToString("#,0");

    private void ShowPurse() => purseSum.Show(purse != null && money != null ? purse.GetBalance(money) : -1, money);

    private void Fill()
    {
        PlayerMarketAnswer a = view;
        ShowPurse();
        lists[(int)Goods.Wanted].Text = a.wanted > 0 ? $"Wanted  {a.wanted}" : "Wanted";
        tabs[(int)Tab.Mine].Text = a.mostOwn > 0 ? $"My Offers  {a.own}/{a.mostOwn}" : "My Offers";
        // (All there is stands there to be ordered.)
        On(lists[(int)Goods.Everything], a.orders);
        badge.gameObject.SetActive(a.waiting > 0);
        badgeText.text = a.waiting > 99 ? "99+" : a.waiting.ToString();
        rows.Clear();
        int all = 0;
        if (a.closed.Length == 0)
            switch (tab)
            {
                case Tab.Sell: a.bag.ForEach(r => rows.Add(Of(r))); break;
                case Tab.Mine: a.mine.ForEach(r => rows.Add(Of(r))); break;
                case Tab.Waiting: rows.AddRange(a.box.Select(Of)); break;
                default: all = FillGoods(a); break;
            }

        // (The same lines are filled again: with another list the view goes back to its top.)
        string now = $"{tab}|{goods}|{search}|{sort}|{order}|{from}";
        if (now != shownList)
            scroll.verticalNormalizedPosition = 1f;
        shownList = now;
        while (lines.Count < rows.Count)
            lines.Add(NewLine());
        for (int i = 0; i < lines.Count; i++)
            Put(lines[i], i < rows.Count ? rows[i] : null);
        if (a.closed.Length > 0)
            ShowNothing("The player market is closed.", a.closed);
        else if (rows.Count > 0)
            ShowNothing(null, null);
        else
            WhyEmpty(a);
        bool more = all > PlayerMarketPages.Length;
        On(back, more);
        On(on, more);
        pageText.text = all == 0 ? "" : more ? $"{Many(from + 1)} - {Many(from + rows.Count)} of {Many(all)}" : all == 1 ? "1 kind of thing" : $"{Many(all)} kinds of things";
        back.interactable = from > 0;
        on.interactable = from + rows.Count < all;
        if (wish.Length > 0 && tab == Tab.Sell)
        {
            int mine = rows.FindIndex(r => r.what is PlayerMarketBagRow b && b.kind == wish && b.reason.Length == 0);
            wish = "";
            if (mine >= 0)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);   // (its lines were filled a moment ago: it does not know yet how long it is)
                scroll.verticalNormalizedPosition = 1f - mine / Mathf.Max(1f, rows.Count - 1f);
                Choose(rows[mine].key);
                return;
            }
        }
        ShowDetails();
    }

    private int FillGoods(PlayerMarketAnswer a)
    {
        if (goods != Goods.Everything)
        {
            from = a.from;
            a.goods.ForEach(r => rows.Add(Of(r)));
            return a.all;
        }
        found ??= PlayerMarketCatalogue.Find(search, sort);
        from = Mathf.Clamp(from, 0, Mathf.Max(0, (found.Count - 1) / PlayerMarketPages.Length * PlayerMarketPages.Length));
        foreach (PlayerMarketCatalogue.Entry e in found.Skip(from).Take(PlayerMarketPages.Length))
            rows.Add(new Row { key = e.kind, kind = e.kind, name = e.name, under = e.Sort, sign = LedgerArt.For(e.Sort) });
        return found.Count;
    }

    private Row Of(PlayerMarketGoodRow r)
    {
        var row = new Row { key = r.kind, kind = r.kind, look = r.look, name = r.name, what = r, sign = LedgerArt.For(r.sort) };
        if (goods == Goods.Wanted)
        {
            row.under = $"{Many(r.wanted)} wanted{(r.have > 0 ? $"  ·  you carry {Many(r.have)}" : "")}";
            row.price = r.pays;
            row.note = "up to";
            return row;
        }
        row.under = $"{Many(r.count)} for sale{(r.mine > 0 ? r.mine == r.count ? ", yours" : $", {Many(r.mine)} of them yours" : "")}{(r.wanted > 0 ? $"  ·  {Many(r.wanted)} wanted" : "")}";
        row.price = r.from;
        row.note = "from";
        return row;
    }

    private Row Of(PlayerMarketBagRow r)
    {
        bool can = r.reason.Length == 0;
        int wanted = r.bids.Sum(b => b.count);
        return new Row
        {
            key = $"{r.area}:{r.index}:{r.item}", look = r.item, name = r.name, count = r.count, under = can ? r.words : r.reason, dim = !can, what = r, sign = SignOf(r.kind),
            price = wanted > 0 ? r.bids[0].price : -1, note = wanted > 0 ? "somebody pays" : "",
        };
    }

    private static Row Of(PlayerMarketMineRow r) => new Row
    {
        key = r.id.ToString(), kind = r.kind, look = r.look, name = r.name, count = r.count, what = r, price = r.price, note = r.order ? "you pay" : "you ask", sign = SignOf(r.kind),
        under = (r.order ? "Ordered" : "For sale") + (r.first > r.count ? $": {Many(r.first - r.count)} of {Many(r.first)} {(r.order ? "brought" : "sold")}" : "") + (r.words.Length > 0 ? $"  ·  {r.words}" : ""),
    };

    private static Row Of(PlayerMarketBoxRow r, int i) => new Row { key = i.ToString(), kind = r.kind, look = r.look, name = r.name, count = r.count, under = r.words, what = r, sign = SignOf(r.kind) };

    private void WhyEmpty(PlayerMarketAnswer a)
    {
        bool some = search.Length > 0 || sort.Length > 0;
        switch (tab)
        {
            case Tab.Sell: ShowNothing("Your bag is empty.", ""); break;
            case Tab.Mine: ShowNothing(a.orders ? "You sell nothing here and have ordered nothing." : "You sell nothing here.", "Under Sell you put up what is in your bag." + (a.orders ? " Under Buy you can order what nobody sells." : "")); break;
            case Tab.Waiting: ShowNothing("No goods wait for you.", a.orders ? "What you ordered is laid here when somebody brings it, and what nobody bought." : "What nobody bought in time is laid here."); break;
            default:
                if (goods == Goods.Wanted)
                    ShowNothing(some ? "Nobody looks for that just now." : "Nobody looks for anything just now.", a.orders ? "Whoever needs something orders it under Everything, and pays in advance." : "Nothing can be ordered here.");
                else if (goods == Goods.Everything)
                    ShowNothing("There is nothing of that name.", "");
                else
                    ShowNothing(some ? "Nobody sells that just now." : "Nobody sells anything yet.", a.orders ? "Under Everything you can order it: whoever has it brings it, and it waits for you here." : "");
                break;
        }
    }

    private void ShowNothing(string text, string hint)
    {
        nothing.gameObject.SetActive(text != null);
        nothingText.text = text ?? "";
        nothingHint.text = hint ?? "";
    }

    private void Put(Line l, Row r)
    {
        l.row = r;
        if (l.button.gameObject.activeSelf != (r != null))
            l.button.gameObject.SetActive(r != null);
        if (r == null)
            return;
        l.name.text = r.name;
        l.name.color = r.dim ? LedgerUI.Soft : LedgerUI.Ink;
        On(l.under, r.under.Length > 0);
        l.under.text = r.under;
        l.price.Show(r.price, money, r.note);
        l.button.Chosen = r.key == chosen;
        l.slot.Count(r.count);
        // (What was drawn before is there at once: a list that is looked at again must not flicker.)
        bool drawn = PlayerMarketPictures.Has(r.kind, r.look, out Sprite sprite);
        l.slot.Show(sprite, r.dim, drawn ? r.sign : (LedgerArt.Sign?)null);
        if (!drawn)
            pictures.Enqueue((l, r));
    }

    private static LedgerArt.Sign SignOf(string kind) => LedgerArt.For(string.IsNullOrEmpty(kind) ? "-" : PlayerMarketGoods.SortOf(kind));

    private void Click(Row r)
    {
        if (r == null || busy)
            return;
        if (r.key != chosen)
            Choose(r.key);
    }

    private void Choose(string key)
    {
        Unsure();
        chosen = key;
        chosenName = Chosen?.name ?? "";
        foreach (Line l in lines)
            l.button.Chosen = l.row != null && key.Length > 0 && l.row.key == key;
        NewDetails();
        if (tab == Tab.Buy && key.Length > 0)
            Look();
    }

    private Row Chosen => chosen.Length > 0 ? rows.Find(r => r.key == chosen) : null;

    // ------------------------------------------------------------------ two clicks

    /// <summary>Was this the second click? After the first the button turns red and asks "Sure?", and the line above it says what about.</summary>
    private bool IsSure(RuneButton button, string question)
    {
        if (sure == button)
        {
            Unsure();
            return true;
        }
        Unsure();
        sure = button;
        sureLabel = button.Text;
        sureLook = button == act ? LedgerUI.Look.Gold : LedgerUI.Look.Paper;
        sureUntil = Time.unscaledTime + SureSeconds;
        button.Text = "Sure?";
        LedgerUI.Dress(button, LedgerUI.Look.Red);
        sureQuestion = question;
        sureNumbers = Numbers;
        Remark(question, LedgerUI.Red);
        return false;
    }

    private void Unsure()
    {
        if (sure == null)
            return;
        sure.Text = sureLabel;
        LedgerUI.Dress(sure, sureLook);
        sure = null;
        sureQuestion = "";
        Remark("", LedgerUI.Soft);
    }

    // ------------------------------------------------------------------ building

    internal static PlayerMarketWindow Create(Transform parent)
    {
        LedgerUI.Window w = LedgerUI.NewWindow(parent, "PlayerMarketWindow", Size, "Player Market", "Players sell to players, also while they are away.");
        var window = w.Layer.gameObject.AddComponent<PlayerMarketWindow>();
        w.Close.onClick.AddListener(window.Leave);
        window.Build(w);
        return window;
    }

    private void Build(LedgerUI.Window w)
    {
        purseSum = w.Purse;
        message = w.Message;
        (string name, Sprite icon, float width)[] names =
        {
            ("Buy", LedgerArt.Of(LedgerArt.Sign.Basket), 170f), ("Sell", LedgerArt.Of(LedgerArt.Sign.Tag), 170f), ("My Offers", LedgerArt.Of(LedgerArt.Sign.Scroll), 270f),
            ("Waiting For You", LedgerArt.Of(LedgerArt.Sign.Parcel), 310f),
        };
        for (int i = 0; i < names.Length; i++)
        {
            var to = (Tab)i;
            tabs[i] = LedgerUI.Button(w.Tabs, names[i].name, () => Turn(to), LedgerUI.Look.Tab, names[i].width, 44f, 19f, names[i].icon, LedgerUI.Face.Head);
        }
        badge = LedgerUI.Pill(tabs[(int)Tab.Waiting].face, out badgeText);

        HorizontalLayoutGroup body = InventoryUIFactory.Horizontal(w.Page.gameObject, 20f);
        body.childForceExpandHeight = true;

        categories = UITheme.Column("Categories", w.Page, 0, 4f);
        InventoryUIFactory.Size(categories, 196f, -1f, 0f);
        foreach (ItemCategory category in ItemCategoryDatabase.Default.TopCategories().Prepend(null))
        {
            string name = category != null ? category.DisplayName : "";
            Sprite own = category != null ? category.Icon : null;
            RuneButton b = LedgerUI.Button(categories, name.Length == 0 ? "All Kinds" : name, () => SortBy(name), LedgerUI.Look.Choice, -1f, 44f, 16.5f,
                own != null ? own : LedgerArt.Of(LedgerArt.For(name)), LedgerUI.Face.Bold, TextAnchor.MiddleLeft);
            if (own != null)
            {
                // (A picture of the project's own keeps its colours: the ink of the label does not go over it.)
                b.icon.color = Color.white;
                b.icon.preserveAspect = true;
                b.icon = null;
            }
            b.Chosen = name.Length == 0;
            sorts.Add((name, b));
        }

        RectTransform middle = UITheme.Column("Goods", w.Page, 0, 8f);
        InventoryUIFactory.Size(middle, 300f, -1f, 1f);
        over = LedgerUI.Row("Lists", middle, 42f, 6f);
        (string name, float width)[] which = { ("For Sale", 124f), ("Wanted", 134f), ("Everything", 144f) };
        for (int i = 0; i < which.Length; i++)
        {
            var to = (Goods)i;
            lists[i] = LedgerUI.Button(over, which[i].name, () => Turn(to), LedgerUI.Look.Choice, which[i].width, 42f, 16.5f);
        }
        UITheme.Spacer(over);
        searchField = LedgerUI.Field(over, "Search...", 40, 270f, 42f, 18f, LedgerArt.Sign.Glass);
        // (It asks when the typing rests, and at once with Enter.)
        searchField.onValueChanged.AddListener(t => SearchFor(t, TypingRests));
        searchField.onSubmit.AddListener(t => SearchFor(t, 0f));
        heading = LedgerUI.Label(middle, "", 23f, LedgerUI.Ink, LedgerUI.Face.Head, -1f, 42f);
        LedgerUI.Rule(middle);
        list = LedgerUI.Scroll(middle, "List", out scroll);
        nothing = LedgerUI.Empty(list, LedgerArt.Sign.All, out nothingText, out nothingHint);
        foot = LedgerUI.Row("Pages", middle, 38f, 8f);
        orderButton = LedgerUI.Button(foot, "By Name", TurnOrder, LedgerUI.Look.Paper, 170f, 36f, 15.5f);
        UITheme.Spacer(foot);
        back = LedgerUI.IconButton(foot, RuneIcon.ChevronLeft, () => TurnPage(-1), LedgerUI.Look.Paper, 36f);
        pageText = LedgerUI.Label(foot, "", 16f, LedgerUI.Soft, LedgerUI.Face.Body, 190f, 36f, TextAlignmentOptions.Center);
        on = LedgerUI.IconButton(foot, RuneIcon.ChevronRight, () => TurnPage(1), LedgerUI.Look.Paper, 36f);

        BuildDetails(w.Page);
    }

    private Line NewLine()
    {
        var l = new Line();
        l.button = LedgerUI.ListRow(list, 66f, () => Click(l.row));   // (the row it shows when it is clicked, not when it was made)
        l.slot = LedgerUI.NewSlot(l.button.face, 54f);
        LedgerUI.Words(l.button.face, 18.5f, 15f, out l.name, out l.under);
        l.price = LedgerUI.NewSum(l.button.face, 22f, LedgerUI.Ink, 0f, 40f);
        return l;
    }
}
