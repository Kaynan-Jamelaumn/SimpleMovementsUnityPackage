using System;
using System.Collections.Generic;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The dealer's window: on the left what the player carries that a player made, with what each piece fetches, on the right what loot asks for.
/// Built from code, in the look of a ledger (<see cref="LedgerUI"/>). It knows nothing by itself: it asks the dealer
/// (<see cref="NPCServices"/>) - when it opens, when the bag changed, now and then, and for every sale - and shows the answer.
/// <para>A sale takes two clicks (what is sold cannot be bought back), one sale at a time. An answer that does not come is asked for again:
/// the same click never sells twice.</para>
/// </summary>
[DisallowMultipleComponent]
public class BlackMarketWindow : NPCWindow
{
    private static readonly Vector2 Size = new Vector2(1480f, 860f);
    /// <summary>Seconds until the window looks again by itself, waits at least between two looks, and asks again for an answer that did not come.</summary>
    private const float LookEvery = 10f, LookAtMost = 0.8f, AskAgain = 4f;
    private const int MostTries = 4;
    /// <summary>Seconds the second click has time.</summary>
    private const float SureSeconds = 2.5f;
    private const string Greeting = "I buy what players make with their own hands. It turns up again in chests and on monsters.";

    private BlackMarketDealer dealer;
    private LedgerUI.Sum money, his;
    private TextMeshProUGUI hisWord;
    private RuneMessage message;
    private RectTransform bag, wanted;
    private BlackMarketQuestion asked;
    private float askedAt = float.NegativeInfinity, sureUntil;
    private int tries;
    private bool waiting, stale;
    private string shown;
    private RuneButton sure;
    private TextMeshProUGUI sureLine;
    private string sureLabel, sureUnder;
    private InventoryManager watched;
    private CurrencyWallet purse;
    private BlackMarketAnswer view;
    private bool silent;
    private readonly Dictionary<string, Sprite> pictures = new Dictionary<string, Sprite>();

    // ------------------------------------------------------------------ opening and closing

    public static void Open(BlackMarketDealer dealer, NPCInteractionSession session)
    {
        if (dealer == null || session == null)
            return;
        NPCWindowCache.Get<BlackMarketWindow>(session.Canvas, null, null, Create).Show(dealer, session);
    }

    public static void CloseFor(BlackMarketDealer dealer, NPCInteractionSession session)
    {
        BlackMarketWindow w = session != null ? NPCWindowCache.TryGet<BlackMarketWindow>(session.Canvas, null, null) : null;
        if (w != null && ReferenceEquals(w.Session, session))
            w.Unbind();
    }

    private void Show(BlackMarketDealer who, NPCInteractionSession session)
    {
        Bind(session);
        if (!ReferenceEquals(Session, session))
            return;
        dealer = who;
        watched = session.Inventory;
        if (watched != null)
            watched.InventoryChanged += OnBagChanged;
        purse = session.Wallet;
        if (purse != null)
            purse.BalanceChanged += OnMoneyChanged;
        shown = null;
        view = null;
        silent = false;
        money.Show(-1, null);
        his.Show(-1, null);
        hisWord.text = "";
        Clear(bag);
        Clear(wanted);
        message.Show(Greeting);
        Ask(new BlackMarketQuestion());
    }

    protected override void OnUnbound()
    {
        if (watched != null)
            watched.InventoryChanged -= OnBagChanged;
        watched = null;
        if (purse != null)
            purse.BalanceChanged -= OnMoneyChanged;
        purse = null;
        dealer = null;
        waiting = false;
        Unsure();
    }

    /// <summary>Close button, Escape: back to the NPC's other options (a merchant at the same counter), or the end.</summary>
    public override void RequestClose()
    {
        NPCInteractionSession s = Session;
        if (s != null && dealer != null)
            s.BehaviourFinished(dealer);
        if (s == null || ReferenceEquals(Session, s))
            base.RequestClose();
    }

    private void OnBagChanged() => stale = true;

    // (On a client the money arrives a moment after the answer to the sale.)
    private void OnMoneyChanged(CurrencyDefinition c, int before, int after) => Money();

    // ------------------------------------------------------------------ asking

    protected override void Update()
    {
        base.Update();
        if (Session == null)
            return;
        if (dealer == null || !dealer.isActiveAndEnabled)
        {
            RequestClose();
            return;
        }
        float since = Time.unscaledTime - askedAt;
        if (sure != null && Time.unscaledTime > sureUntil)
            Unsure();
        if (waiting && since > AskAgain)
        {
            if (tries < MostTries)
                Ask(asked, tries + 1);
            else
                Answered(null);
        }
        else if (!waiting && sure == null && (since > LookEvery || stale && since > LookAtMost))
            Ask(new BlackMarketQuestion());
    }

    private void Ask(BlackMarketQuestion q, int time = 1)
    {
        asked = q;
        tries = time;
        waiting = true;
        stale = false;
        askedAt = Time.unscaledTime;
        // (Offline the answer is there before this returns.)
        NPCServices.Ask(dealer, CombatEntity.Resolve(Session.Player), JsonUtility.ToJson(q), text =>
        {
            if (this != null && Session != null && waiting && ReferenceEquals(asked, q))
                Answered(text);
        });
    }

    private void Answered(string text)
    {
        waiting = false;
        bool sale = !string.IsNullOrEmpty(asked.sell);
        BlackMarketAnswer a = null;
        try
        {
            a = string.IsNullOrEmpty(text) ? null : JsonUtility.FromJson<BlackMarketAnswer>(text);
        }
        catch (Exception e)
        {
            Debug.LogException(e, this);
        }
        if (a == null)
        {
            message.Show(sale ? "No answer. Look into your bag and your purse before you try again." : "The dealer does not answer.", RuneMessage.Tone.Bad);
            silent = !sale;
            if (sale)
                Unlock();
            return;
        }
        if (sale)
        {
            Unsure();
            message.Show(a.message, a.sold ? RuneMessage.Tone.Good : RuneMessage.Tone.Warn);
        }
        else if (silent && sure == null)
            message.Show(Greeting);
        silent = false;
        // (While a button asks "Sure?" nothing moves under the pointer: what changed is looked at again afterwards.)
        if (!sale && sure != null)
        {
            stale = true;
            return;
        }
        view = a;
        Money();
        // (What did not change is not drawn again. The dealer's purse changes all the time, and is no reason to.)
        a.message = a.click = "";
        a.sold = false;
        int purseThen = a.purse;
        a.purse = -1;
        string now = JsonUtility.ToJson(a);
        a.purse = purseThen;
        if (now == shown && !sale)
            return;
        shown = now;
        Render(a);
    }

    // ------------------------------------------------------------------ selling

    private void Sell(BlackMarketBagRow row, RuneButton button, TextMeshProUGUI line, string price)
    {
        // (A look under way does not stop a sale: its late answer is dropped.)
        if (button == null || waiting && !string.IsNullOrEmpty(asked.sell))
            return;
        if (sure != button)
        {
            Unsure();
            sure = button;
            sureLabel = button.Text;
            sureUntil = Time.unscaledTime + SureSeconds;
            button.Text = "Sure?";
            LedgerUI.Dress(button, LedgerUI.Look.Red);
            sureLine = line;
            sureUnder = line.text;
            line.text = "It cannot be bought back.";
            line.color = LedgerUI.Red;
            message.Show($"{row.name} for {price}? It cannot be bought back.", RuneMessage.Tone.Warn);
            return;
        }
        sure = null;
        button.Text = "...";
        foreach (RuneButton b in bag.GetComponentsInChildren<RuneButton>())
            b.interactable = false;
        Ask(new BlackMarketQuestion { sell = row.item, area = row.area, index = row.index, price = row.price, click = Guid.NewGuid().ToString("N") });
    }

    private void Unsure()
    {
        if (sure != null)
        {
            sure.Text = sureLabel;
            LedgerUI.Dress(sure, LedgerUI.Look.Gold);
            sureLine.text = sureUnder;
            sureLine.color = LedgerUI.Soft;
        }
        sure = null;
    }

    /// <summary>The sale's answer never came: what is shown is looked at again.</summary>
    private void Unlock()
    {
        shown = null;
        stale = true;
    }

    // ------------------------------------------------------------------ showing

    private void Render(BlackMarketAnswer a)
    {
        Clear(bag);
        Clear(wanted);
        sure = null;
        CurrencyDefinition c = MoneyOf(a);
        if (!string.IsNullOrEmpty(a.closed))
        {
            Nothing(bag, LedgerArt.Sign.All, "The Black Market is closed.", a.closed);
            return;
        }
        if (a.bag.Count == 0)
            Nothing(bag, LedgerArt.Sign.Weapon, "You carry nothing made by a player.", "Make a weapon, armour or jewellery at a workshop and come back. Bought and found things are nothing for me.");
        foreach (BlackMarketBagRow r in a.bag)
            BagRow(r, c);
        if (!string.IsNullOrEmpty(a.notMade))
            LedgerUI.Paragraph(bag, $"\nNo player made these: {a.notMade.TrimEnd('.')}{(a.notMade.EndsWith("...", StringComparison.Ordinal) ? "..." : ".")}", 15.5f, LedgerUI.Soft);

        if (a.wanted.Count == 0)
            Nothing(wanted, LedgerArt.Sign.Glass, "Nothing in particular.", "Chests and monsters tell me what is missing. Come back when somebody has opened some.");
        foreach (BlackMarketWantedRow w in a.wanted)
            WantedRow(w, c);
    }

    private static void Nothing(Transform list, LedgerArt.Sign sign, string text, string hint)
    {
        LedgerUI.Empty(list, sign, out TextMeshProUGUI what, out TextMeshProUGUI why);
        what.text = text;
        why.text = hint;
    }

    private static CurrencyDefinition MoneyOf(BlackMarketAnswer a) => CurrencyDefinition.FindByKey(a.currency) ?? CurrencyDefinition.Default;

    /// <summary>What the player has (and the dealer, when he can run out of it).</summary>
    private void Money()
    {
        if (view == null)
            return;
        CurrencyDefinition c = MoneyOf(view);
        money.Show(purse != null ? purse.GetBalance(c) : -1, c);
        his.Show(view.purse, c);
        hisWord.text = view.purse >= 0 ? "His purse" : "";
    }

    private void BagRow(BlackMarketBagRow r, CurrencyDefinition c)
    {
        bool takes = string.IsNullOrEmpty(r.reason);
        RectTransform row = LedgerUI.PlainRow(bag, 72f);
        ItemSO item = ItemDatabase.Item(r.item);
        LedgerUI.NewSlot(row, 58f).Show(item != null ? item.Icon : null, !takes, SignOf(BlackMarketGoods.KindOf(item)));
        LedgerUI.Words(row, 18.5f, 15f, out TextMeshProUGUI name, out TextMeshProUGUI under);
        name.text = r.name;
        name.color = takes ? LedgerUI.Ink : LedgerUI.Soft;
        under.text = takes ? r.work : r.reason;
        if (!takes)
            return;
        LedgerUI.NewSum(row, 23f, LedgerUI.Ink, 0f, 44f).Show(r.price, c);
        RuneButton sell = null;
        sell = LedgerUI.Button(row, "Sell", () => Sell(r, sell, under, c.Format(r.price)), LedgerUI.Look.Gold, 108f, 46f, 18f, null, LedgerUI.Face.Head);
    }

    private void WantedRow(BlackMarketWantedRow w, CurrencyDefinition c)
    {
        RectTransform row = LedgerUI.PlainRow(wanted, 72f, 12f);
        LedgerUI.NewSlot(row, 52f).Show(PictureOf(w.kind), false, SignOf(w.kind));
        LedgerUI.Words(row, 17f, 14.5f, out TextMeshProUGUI name, out TextMeshProUGUI under);
        name.text = BlackMarketGoods.NameOf(w.kind);
        under.text = $"worth {BlackMarket.Range(w.grade)} {c.Symbol}{(w.wanted > 0 ? $"  ·  {w.wanted} wanted" : "")}";
        RectTransform pays = UITheme.Column("Pays", row, 0, 0f);
        InventoryUIFactory.Size(pays, 150f, -1f, 0f);
        pays.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
        LedgerUI.NewSum(pays, 19f, LedgerUI.Ink, -1f, 28f).Show(w.upTo, c, "up to");
        int change = w.level - 100;
        LedgerUI.Label(pays, change >= 5 ? $"+{change} %" : change <= -5 ? $"−{-change} %" : "as usual", 15f, change >= 5 ? LedgerUI.Green : change <= -5 ? LedgerUI.Red : LedgerUI.Soft,
            change >= 5 || change <= -5 ? LedgerUI.Face.Bold : LedgerUI.Face.Body, -1f, 22f, TextAlignmentOptions.Right);
    }

    private static LedgerArt.Sign SignOf(string kind) => string.IsNullOrEmpty(kind) ? LedgerArt.Sign.Pouch : kind.StartsWith("weapon:", StringComparison.Ordinal) || kind.StartsWith("tool:", StringComparison.Ordinal) ? LedgerArt.Sign.Weapon
        : kind.EndsWith("Ring", StringComparison.Ordinal) || kind.EndsWith("Amulet", StringComparison.Ordinal) || kind.EndsWith("Trinket", StringComparison.Ordinal) ? LedgerArt.Sign.Ring : LedgerArt.Sign.Armor;

    /// <summary>A picture for a kind of thing: of what crafters make it after, or of one that stands in a drop table.</summary>
    private Sprite PictureOf(string kind)
    {
        if (pictures.TryGetValue(kind, out Sprite known))
            return known;
        Sprite found = null;
        CraftRules rules = CraftDatabase.Instance.Rules;
        foreach (CraftDesign d in BlackMarketGoods.DesignsOf(kind))
            if (found == null && rules.TemplateOf(d) is ItemSO template)
                found = template.Icon;
        if (found == null)
            foreach (ItemSO i in ItemDropManager.Instance.AllDroppableItems())
                if (found == null && i.Icon != null && BlackMarketGoods.KindOf(i) == kind)
                    found = i.Icon;
        return pictures[kind] = found;
    }

    private static void Clear(RectTransform list)
    {
        for (int i = list.childCount - 1; i >= 0; i--)
        {
            GameObject old = list.GetChild(i).gameObject;
            old.SetActive(false);   // (gone from the layout at once, not at the end of the frame)
            Destroy(old);
        }
    }

    // ------------------------------------------------------------------ building

    internal static BlackMarketWindow Create(Transform parent)
    {
        LedgerUI.Window w = LedgerUI.NewWindow(parent, "BlackMarketWindow", Size, "Black Market", "What you made yourself, for good money. No questions asked.", false);
        w.Seal.sprite = LedgerArt.Seal(0x3B3344);
        var window = w.Layer.gameObject.AddComponent<BlackMarketWindow>();
        w.Close.onClick.AddListener(window.RequestClose);

        InventoryUIFactory.Horizontal(w.Page.gameObject, 20f).childForceExpandHeight = true;
        RectTransform work = UITheme.Column("Your Work", w.Page, 0, 8f);
        work.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(0, 0, 10, 0);
        InventoryUIFactory.Size(work, 200f, -1f, 1f);
        window.bag = List(work, "Your Work");
        RectTransform slip = LedgerUI.Note(w.Page, "What I Look For", 20, 8f, 10);
        InventoryUIFactory.Size(slip, 520f, -1f, 0f);
        window.wanted = List(slip, "What I Look For");

        window.message = w.Message;
        window.money = w.Purse;
        window.hisWord = LedgerUI.Label(w.Footer, "", 16.5f, LedgerUI.Cream, LedgerUI.Face.Body, 100f, 40f, TextAlignmentOptions.Right);
        window.his = LedgerUI.NewSum(w.Footer, 20f, LedgerUI.Gold, 130f, 40f);
        return window;
    }

    private static RectTransform List(Transform side, string title)
    {
        LedgerUI.Label(side, title, 23f, LedgerUI.Ink, LedgerUI.Face.Head, -1f, 36f);
        LedgerUI.Rule(side);
        return LedgerUI.Scroll(side, "List", out _);
    }
}
