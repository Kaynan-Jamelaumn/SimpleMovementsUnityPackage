using System;
using System.Collections.Generic;
using System.Linq;
using GameNet;
using UnityEngine;

/// <summary>
/// The market between players, as in Albion Online: who has something to sell puts it up at a price, who needs it buys it, and who wants to be sure of
/// it orders it and pays in advance. It goes on while they are away: money and goods wait for them.
/// <para>Optional: it does something only while the project has <see cref="PlayerMarketSettings"/> that are on. It keeps its book
/// (<see cref="PlayerMarketBook"/>) with the world (<see cref="WorldStore"/>), and works where the game rules run: offline, on the host, on the server.
/// Players reach it at an NPC (<see cref="PlayerMarketClerk"/>); what they do there is done by <see cref="PlayerMarketService"/>.</para>
/// </summary>
public static class PlayerMarket
{
    public const string Section = "playerMarket";
    private const int MostNews = 40;
    /// <summary>What spoils is made older so often (hours of play).</summary>
    private const double FreshenEvery = 0.1;

    private static readonly WorldSection section = new WorldSection(Section, "The player market", "Items ▸ Player Market... ▸ Start Over puts it aside.", Read, Write, Forget);
    private static readonly List<News> news = new List<News>();
    private static PlayerMarketBook book;
    private static int savedRevision;
    private static double freshened;
    // (Tests: a book without a world behind it.)
    private static Func<bool> testDurable;

    /// <summary>Something happened: an offer, a sale (windows that show the market draw it again).</summary>
    public static event Action Changed;

    /// <summary>What happened lately, in words (the editor's window shows it).</summary>
    public readonly struct News
    {
        public readonly double hours;
        public readonly string text;

        public News(double hours, string text)
        {
            this.hours = hours;
            this.text = text;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        section.Reset();
        news.Clear();
        Changed = null;
        testDurable = null;
    }

    // ------------------------------------------------------------------ open and closed

    /// <summary>Is it switched on in this project?</summary>
    public static bool IsOn => PlayerMarketSettings.Instance != null && PlayerMarketSettings.Instance.enabled;

    /// <summary>Why it is closed (empty while it is open). Asking opens it when it can be opened.</summary>
    public static string Closed
    {
        get
        {
            if (!IsOn)
                return "There is no player market in this game.";
            string why = testDurable != null ? "" : section.Closed;
            return why.Length > 0 || book.Save.currency == Money ? why
                : $"The money in this market is {NameOf(book.Save.currency)}, but the settings say {PlayerMarketSettings.Instance.Money.DisplayName}. (Items ▸ Player Market...)";
        }
    }

    private static string Money => PlayerMarketSettings.Instance.Money.NetworkKey;

    private static string NameOf(string currency) => CurrencyDefinition.FindByKey(currency) is CurrencyDefinition c ? c.DisplayName : $"'{currency}'";

    /// <summary>What the money in the book is, when the settings say something else (null = it is the same): 500 silver must not come back as 500 gold.</summary>
    public static string OtherMoney => IsOn && book != null && book.Save.currency != Money ? NameOf(book.Save.currency) : null;

    public static bool IsOpen => Closed.Length == 0;

    /// <summary>The book, up to date (null while the market is closed).</summary>
    public static PlayerMarketBook Book
    {
        get
        {
            if (!IsOpen)
                return null;
            if (testDurable == null)
                Pass(section.Played());
            return book;
        }
    }

    /// <summary>The world the open book belongs to (null = there is none).</summary>
    internal static string World => testDurable != null ? "test" : section.World;

    /// <summary>
    /// The book of a world, also while the market is closed for customers: what has left a player's bag must find its place there. Null = that world is not
    /// open any more.
    /// </summary>
    internal static PlayerMarketBook BookOf(string world) => world != null && World == world && (testDurable != null || WorldStore.IsOpen) ? book : null;

    /// <summary>So many hours were played: what stood too long ends, what spoils gets older.</summary>
    internal static void Pass(double hours)
    {
        int revision = book.Revision;
        book.Advance(hours);
        if (book.Now - freshened >= FreshenEvery)
        {
            freshened = book.Now;
            try
            {
                double now = book.Now;
                book.Freshen(l => PlayerMarketGoods.Age(l, now));
            }
            catch (Exception e)
            {
                // (Rotten apples must not close the market.)
                Debug.LogException(e);
            }
        }
        if (book.Revision != revision)
            Touch();
    }

    /// <summary>Follows the settings (at the start of the game, and when they, or items, are changed while it runs).</summary>
    public static void Apply()
    {
        if (book != null && IsOn)
        {
            book.Rules = PlayerMarketSettings.Instance.Rules;
            Follow();
        }
        if (IsOn && Application.isPlaying)
            PlayerMarketRunner.Ensure();
        Raise();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Begin() => Apply();

    // ------------------------------------------------------------------ kept with the world

    private static string Read(string json)
    {
        PlayerMarketSave save = null;
        if (json != null)
        {
            save = JsonUtility.FromJson<PlayerMarketSave>(json);
            if (save == null)
                return "cannot be read";
            if (save.version > PlayerMarketSave.CurrentVersion)
                return "is from a newer version of the game";
        }
        var read = new PlayerMarketBook(PlayerMarketSettings.Instance.Rules, save);
        savedRevision = json != null ? read.Revision : 0;
        Use(read);
        int offers = book.Offers.Count, orders = book.Orders.Count;
        Note($"Open. {(offers + orders == 0 ? "Nothing is on offer yet." : $"{offers} offer{(offers == 1 ? "" : "s")} and {orders} order{(orders == 1 ? "" : "s")} from earlier.")}");
        return null;
    }

    private static void Use(PlayerMarketBook b)
    {
        book = b;
        book.Known = IsKnown;
        freshened = book.Now;
        Follow();
    }

    /// <summary>What was changed in the project: new names are shown, what is not to be traded any more goes back, and an empty market takes the money of the settings.</summary>
    private static void Follow()
    {
        string money = book.Save.currency;
        if (money.Length == 0 || IsSame(money, Money) || book.Offers.Count == 0 && book.Orders.Count == 0 && !book.Boxes.Any(b => b.money > 0))
            book.Save.currency = Money;
        try
        {
            // (Of what players made nothing is asked: a sword would have to be made for it. It keeps the name its maker gave it.)
            book.Sweep(l => Asset(l.item)?.Name, l => PlayerMarketGoods.WhyNot(Asset(l.item)) == null || Asset(l.item) == null, k => Asset(k) == null || PlayerMarketGoods.WhyNot(Asset(k)) == null);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    /// <summary>
    /// Are these two the project's own money, before and after somebody made its Default Currency? (Until then the game makes a Gold itself: a market that was paid in it must not stay closed for good.)
    /// </summary>
    private static bool IsSame(string was, string now)
    {
        if ((was != CurrencyDefinition.BuiltInName || now != CurrencyDefinition.ResourcesName) && (was != CurrencyDefinition.ResourcesName || now != CurrencyDefinition.BuiltInName))
            return false;
        // (A money of the project's that happens to have that name is another one.)
        CurrencyDefinition other = CurrencyDefinition.FindByKey(was);
        return other == null || other.hideFlags == HideFlags.DontSave;
    }

    /// <summary>The project's own item with this id (null = it is none, or is gone).</summary>
    private static ItemSO Asset(string id) => id.IndexOf(':') < 0 && ItemDatabase.Instance != null ? ItemDatabase.Instance.Find(id) : null;

    /// <summary>
    /// Does this game still know what lies in an offer? For what players made only the id is looked at: making a sword again to see whether it can be made
    /// costs a file and stays in memory. (Whoever buys it finds out before anybody pays.)
    /// </summary>
    private static bool IsKnown(PlayerMarketLot lot) => lot.item.IndexOf(':') >= 0 || Asset(lot.item) != null;

    private static string Write(bool closing)
    {
        // (The hours of play since the last deal: when the world closes they are written too.)
        book.Advance(section.Played());
        if (book.Revision == savedRevision && !closing)
            return null;
        string json = JsonUtility.ToJson(book.Save);
        savedRevision = book.Revision;
        return json;
    }

    private static void Forget()
    {
        book = null;
        savedRevision = 0;
    }

    /// <summary>The book changed: it is written with the world in a moment.</summary>
    internal static void Touch()
    {
        if (testDurable == null)
            WorldStore.MarkDirty();
        Raise();
    }

    /// <summary>Is the book as it is now on disk when this returns?</summary>
    internal static bool WriteNow() => testDurable != null ? testDurable() : section.WriteNow() && savedRevision == book.Revision;

    /// <summary>Is there something to forget: an open market, one that holds another money, or a saved one that cannot be read?</summary>
    public static bool CanStartOver => IsOn && (IsOpen || section.IsUnreadable || OtherMoney != null);

    /// <summary>Forgets everything: offers, orders, and what waits for anybody - other people's goods too. What there was is put aside in the world's file.</summary>
    public static void StartOver()
    {
        if (!CanStartOver)
            return;
        news.Clear();
        if (testDurable == null)
            section.StartOver();   // (the book is written once more, and put aside)
        else
            Use(new PlayerMarketBook(PlayerMarketSettings.Instance.Rules));
        Raise();
    }

    // ------------------------------------------------------------------ news

    /// <summary>What happened lately, the newest first.</summary>
    public static IReadOnlyList<News> Lately => news;

    /// <summary>Something happened. On a dedicated server, or when the settings say so, it stands in the log too: who asks where their sword is can be answered.</summary>
    internal static void Note(string text)
    {
        news.Insert(0, new News(book != null ? book.Now : 0d, text));
        if (news.Count > MostNews)
            news.RemoveAt(news.Count - 1);
        if (IsOn && Application.isPlaying && (PlayerMarketSettings.Instance.logDeals || !NetAuthority.HasLocalPlayer))
            Debug.Log("[Player Market] " + text);
    }

    /// <summary>Tells who listens. Whoever fails at it must not undo a sale.</summary>
    private static void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    /// <summary>Tests: a market with this book and no world behind it (null = none again). <paramref name="durable"/>: can it be written.</summary>
    internal static void UseForTests(PlayerMarketBook b, Func<bool> durable = null)
    {
        Forget();
        news.Clear();
        testDurable = b != null ? durable ?? (() => true) : null;
        if (b != null)
            Use(b);
        PlayerMarketPlayers.Forget();
        PlayerMarketService.Forget();
    }
}

/// <summary>Looks around for the market every two seconds, where the rules run (see <see cref="PlayerMarketPlayers"/>).</summary>
[AddComponentMenu("")]
internal sealed class PlayerMarketRunner : MonoBehaviour
{
    private const float Every = 2f;
    private static PlayerMarketRunner one;
    private float next;

    internal static void Ensure()
    {
        if (one != null)
            return;
        var go = new GameObject("[Player Market]");
        DontDestroyOnLoad(go);
        one = go.AddComponent<PlayerMarketRunner>();
    }

    private void Update()
    {
        if (Time.unscaledTime < next)
            return;
        next = Time.unscaledTime + Every;
        if (NetAuthority.IsServer && PlayerMarket.IsOn)
            PlayerMarketPlayers.Look();
    }
}
