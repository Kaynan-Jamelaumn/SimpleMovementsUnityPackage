#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Items ▸ Player Market...: the switch, what is still missing (each point with the button that puts it right) and the settings on one page; on the
/// other, while the game runs, what lies in the market and what happened there - and, for somebody who is alone, pretended strangers who sell, buy and order.
/// </summary>
internal sealed class PlayerMarketEditorWindow : EditorWindow
{
    private static readonly string[] pages = { "Settings", "What Happens Now" };
    /// <summary>Seconds until the market is looked at again when nothing was heard of it.</summary>
    private const double LookEvery = 0.5;
    /// <summary>What stands beside a button.</summary>
    private static GUIStyle beside;

    [SerializeField] private int page;
    private Vector2 scroll;
    private string said = "";
    private MessageType saidHow;
    private Action later;
    private Glance glance;
    private double lookAt;

    [MenuItem(SMMenu.Items + "Player Market...", false, SMMenu.Order.Items + 45)]
    public static void Open()
    {
        var w = GetWindow<PlayerMarketEditorWindow>("Player Market");
        w.minSize = new Vector2(360f, 320f);
        if (Application.isPlaying && PlayerMarket.IsOn)
            w.page = 1;
    }

    private void OnEnable()
    {
        PlayerMarket.Changed += LookAgain;
        EditorApplication.playModeStateChanged += OnPlayMode;
    }

    private void OnDisable()
    {
        PlayerMarket.Changed -= LookAgain;
        EditorApplication.playModeStateChanged -= OnPlayMode;
    }

    private void OnPlayMode(PlayModeStateChange to)
    {
        said = "";
        // (Entering Play Mode forgets who listens.)
        PlayerMarket.Changed -= LookAgain;
        PlayerMarket.Changed += LookAgain;
        page = to == PlayModeStateChange.EnteredPlayMode && PlayerMarket.IsOn ? 1 : to == PlayModeStateChange.EnteredEditMode ? 0 : page;
        LookAgain();
    }

    private void LookAgain()
    {
        lookAt = 0;
        Repaint();
    }

    private void OnInspectorUpdate() => Repaint();

    private void OnGUI()
    {
        using (new SMEditorGUI.Column(position.width - 20f))
        {
            GUILayout.Space(4f);
            page = GUILayout.Toolbar(page, pages);
            GUILayout.Space(2f);
        }
        scroll = EditorGUILayout.BeginScrollView(scroll);
        using (new SMEditorGUI.Column(position.width - 36f))
        {
            if (page == 0)
                PlayerMarketPage.Draw();
            else
                Now();
        }
        EditorGUILayout.EndScrollView();
        if (later == null || Event.current.type == EventType.Layout)
            return;
        Action now = later;
        later = null;
        now();
        LookAgain();
        GUIUtility.ExitGUI();
    }

    // ------------------------------------------------------------------ what happens now

    private void Now()
    {
        // (Only in a layout pass: the market goes on by itself, and an offer that ended between two passes would be a row that IMGUI misses.)
        if (glance == null || Event.current.type == EventType.Layout && (EditorApplication.timeSinceStartup >= lookAt || glance.playing != Application.isPlaying))
        {
            lookAt = EditorApplication.timeSinceStartup + LookEvery;
            glance = Glance.Take();
        }
        Glance g = glance;
        if (!g.on)
        {
            if (SMEditorGUI.Note("The player market is off." + (g.lies.Length > 0 ? $" In it lie {g.lies}. They are kept until it is turned on again." : ""), g.lies.Length > 0 ? MessageType.Warning : MessageType.Info, "Turn On"))
                later = () => PlayerMarketPage.TurnOn(true);
            return;
        }
        if (!g.playing)
        {
            HowTo();
            return;
        }
        if (!NetAuthority.IsServer)
        {
            SMEditorGUI.Explain("You play as a client here. The player market is kept where the game rules run: look at it in the editor that is the host or the server. (The clerk's window in the game works as always.)");
            return;
        }
        if (g.status == null)
            Closed(g);
        else
            Opened(g);
    }

    private void HowTo()
    {
        float lasts = PlayerMarketSettings.Instance.lastsHours;
        SMEditorGUI.Explain("Press Play to see what happens at the player market. To see all of it alone, in three minutes:\n\n" +
                            "1.  Give Me Things And Money - bars, fresh meat and a used tool lie in your bag.\n" +
                            "2.  Talk to the clerk in the game, and put the bars up for sale.\n" +
                            "3.  A Stranger Buys What I Offer - a message and the money come to you.\n" +
                            "4.  A Stranger Sells Something - buy it at the clerk.\n" +
                            "5.  A Stranger Orders What I Carry - at the clerk you can sell it to them at once.\n" +
                            $"6.  Let A Day Pass - fresh meat goes bad{(lasts > 0f ? $", and after {lasts:0.#} hours offers end" : "")}.\n" +
                            "7.  Send The Strangers Away - what they sell and order is saved with this world, and stays until you do.\n\n" +
                            "With friends you need no strangers: all who play in the same world trade with each other.");
        GUILayout.Space(4f);
        if (GUILayout.Button("Play", GUILayout.Width(120f)))
            later = () => EditorApplication.isPlaying = true;
    }

    private void Closed(Glance g)
    {
        if (g.other == null)
        {
            SMEditorGUI.Note("Closed: " + g.closed + (g.lies.Length > 0 ? $" In it lie {g.lies}." : ""), MessageType.Warning);
            if (PlayerMarket.CanStartOver && GUILayout.Button(SMEditorGUI.Text("Start Over...", "A new, empty player market. What was saved is put aside in the world's file.")))
                later = StartOver;
            return;
        }
        CurrencyDefinition theirs = g.currency;
        string money = PlayerMarketSettings.Instance.Money.DisplayName, was = theirs != null ? theirs.DisplayName : g.other;
        SMEditorGUI.Note($"Closed: the money in the player market is {was}, but the settings say {money}. In it lie {g.lies}.", MessageType.Warning);
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(theirs == null))
                if (GUILayout.Button(SMEditorGUI.Text($"Back To {was}", theirs != null ? $"The settings say {was} again, and the player market opens with everything that lies in it." : "The project has no such currency any more.")))
                    later = () => PlayerMarketPage.Pay(theirs);
            using (new EditorGUI.DisabledScope(!PlayerMarket.CanStartOver))
                if (GUILayout.Button(SMEditorGUI.Text("Start Over...", $"A new, empty player market that deals in {money}. What lies in this one is put aside in the world's file.")))
                    later = StartOver;
        }
    }

    private void StartOver()
    {
        Glance g = Glance.Take();
        string what = g.lies.Length > 0 ? $"This takes away {g.lies}." : g.status == null ? "What is saved cannot be read, so nobody can say what this takes away." : "This forgets what things usually cost.";
        if (!EditorUtility.DisplayDialog("Start Over", what + "\n\nWhat there was is put aside in the world's file, not thrown away. What players carry stays theirs.", "Start Over", "Cancel"))
            return;
        PlayerMarket.StartOver();
        (said, saidHow) = ("A new, empty player market.", MessageType.Info);
    }

    // ------------------------------------------------------------------ while it is open

    private void Opened(Glance g)
    {
        SMEditorGUI.Explain(g.status);
        if (g.me != null && g.key == null)
            SMEditorGUI.Note("You cannot trade: you play without a character of your own. It is in the game in another window already.", MessageType.Warning);
        if (!g.clerk && SMEditorGUI.Note("There is no market clerk in the open scenes: nobody can trade.", MessageType.Warning, "Settings", "Under Is Everything There? is a button that makes one."))
            later = () => page = 0;
        if (g.gone.Length > 0)
            SMEditorGUI.Note($"The project has lost items that lie in the player market: {g.gone}. Nobody sees or gets them until they are in the Item Database again.", MessageType.Warning);

        if (SMEditorGUI.Section("PlayerMarket.Trying", "Trying It Alone"))
            Trying(g);
        if (SMEditorGUI.Section("PlayerMarket.News", "What Happened", null, true, "Since the game started, the newest first."))
            Happened(g);
        if (SMEditorGUI.Section("PlayerMarket.ForSale", "For Sale", $"{g.offers:#,0}"))
            Rows(g.forSale, g.offers, "Nothing. What players put up at a clerk stands here until somebody buys it.");
        if (SMEditorGUI.Section("PlayerMarket.Ordered", "Ordered", $"{g.orders:#,0}"))
            Rows(g.ordered, g.orders, "Nothing. What players look for stands here, with the money for it, until somebody brings it.");
        if (SMEditorGUI.Section("PlayerMarket.Boxes", "What Waits For Players", $"{g.boxes:#,0}"))
            Rows(g.waiting, g.boxes, "Nothing. What they bought or earned while they were away waits here, and what came back to them.");
        if (SMEditorGUI.Section("PlayerMarket.Prices", "What Things Usually Cost", $"{g.prices:#,0}", false))
        {
            SMEditorGUI.Explain($"The middle one of the last {PlayerMarketRules.MostSales} sales; between the same two players only the newest counts. Players are shown it from {PlayerMarketRules.EnoughSales} sales on.");
            Rows(g.usual, g.prices, "Nothing was sold yet.");
        }
        int cannot = g.here.Count(p => p.why != null);
        if (SMEditorGUI.Section("PlayerMarket.Here", "Who Is Here", cannot > 0 ? $"{cannot:#,0} of {g.here.Count:#,0} cannot trade" : $"{g.here.Count:#,0}"))
            Here(g);
    }

    private void Trying(Glance g)
    {
        SMEditorGUI.Explain("Pretended strangers, so that you see both sides without a second player. What they bring comes from nowhere.");
        beside ??= new GUIStyle(SMEditorGUI.Muted) { alignment = TextAnchor.MiddleLeft };
        float wide = g.tries.Max(t => GUI.skin.button.CalcSize(new GUIContent(t.name)).x) + 6f;
        foreach (PlayerMarketTry t in g.tries)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, Mathf.Max(21f, beside.CalcHeight(new GUIContent(t.says), SMEditorGUI.Width - wide - 8f))));
            using (new EditorGUI.DisabledScope(!t.can))
                if (GUI.Button(SMEditorGUI.Middle(row.Left(wide, 8f), 20f), SMEditorGUI.Text(t.name, t.can ? t.tooltip : t.says)))
                    later = t.act != null ? () => (said, saidHow) = t.act() : (Action)StartOver;
            GUI.Label(row.rest, t.says, beside);
        }
        if (!string.IsNullOrEmpty(said))
            SMEditorGUI.Note(said, saidHow);
    }

    private static void Happened(Glance g)
    {
        if (g.news.Count == 0)
            SMEditorGUI.Explain("Nothing yet.");
        foreach ((string when, string what) in g.news)
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(when, SMEditorGUI.MutedLine, GUILayout.Width(62f));
                GUILayout.Label(what, SMEditorGUI.Wrapped, GUILayout.ExpandWidth(true));
            }
    }

    private static void Here(Glance g)
    {
        if (g.here.Count == 0)
            SMEditorGUI.Explain("Nobody.");
        foreach ((string name, string why, string places) in g.here.Take(Glance.MostRows))
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(name, SMEditorGUI.Wrapped, GUILayout.Width(110f));
                GUILayout.Label(why ?? places, SMEditorGUI.Wrapped, GUILayout.ExpandWidth(true));
            }
        More(g.here.Count);
    }

    /// <summary>A list in three columns, each as wide as it needs. What finds no room is told by the tooltip.</summary>
    private static void Rows(List<Glance.Row> rows, int all, string none)
    {
        if (rows.Count == 0)
        {
            SMEditorGUI.Explain(none);
            return;
        }
        float left = Mathf.Min(rows.Max(r => SMEditorGUI.RowName.CalcSize(new GUIContent(r.what)).x) + 6f, SMEditorGUI.Width * 0.55f), right = rows.Max(r => SMEditorGUI.MutedRight.CalcSize(new GUIContent(r.right)).x) + 2f;
        foreach (Glance.Row r in rows)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 18f));
            GUI.Label(row.Right(right, 8f), r.right, SMEditorGUI.MutedRight);
            GUI.Label(row.Left(left, 6f), SMEditorGUI.Text(r.what, r.tooltip), SMEditorGUI.RowName);
            GUI.Label(row.rest, SMEditorGUI.Text(r.more, r.tooltip), SMEditorGUI.MutedLine);
        }
        More(all);
    }

    private static void More(int all)
    {
        if (all > Glance.MostRows)
            SMEditorGUI.Explain($"And {all - Glance.MostRows:#,0} more.");
    }

    // ------------------------------------------------------------------ what is looked at

    /// <summary>The market at one moment, in words: everything the page shows.</summary>
    private sealed class Glance
    {
        public const int MostRows = 40;
        private const int MostNews = 14;

        /// <summary>What a row is about, more about it, and what stands at its right.</summary>
        public struct Row
        {
            public string what, more, right, tooltip;
        }

        public bool on, playing;
        /// <summary>Why it is closed, and what its money is when the settings say another one (null = they say the same).</summary>
        public string closed, other;
        /// <summary>What lies in it, "12 offers, 3 orders, 1,240 g and 17 things of 4 players" ("" = nothing), and in which money (null = nobody knows it any more).</summary>
        public string lies = "";
        public CurrencyDefinition currency;
        /// <summary>Who plays at this machine, and their key.</summary>
        public CombatEntity me;
        public string key;

        /// <summary>How it stands (null = it is closed). The rest only while it is open.</summary>
        public string status;
        public string gone;
        public bool clerk;
        public int offers, orders, boxes, prices;
        public readonly List<Row> forSale = new List<Row>(), ordered = new List<Row>(), waiting = new List<Row>(), usual = new List<Row>();
        public readonly List<(string when, string what)> news = new List<(string, string)>();
        public readonly List<(string name, string why, string places)> here = new List<(string, string, string)>();
        public List<PlayerMarketTry> tries;

        /// <summary>The names of the players, by their keys.</summary>
        private readonly Dictionary<string, string> names = new Dictionary<string, string>();

        public static Glance Take()
        {
            var g = new Glance { on = PlayerMarket.IsOn, playing = Application.isPlaying };
            if (!g.playing || !NetAuthority.IsServer)
                return g;
            g.me = AnimalDirector.LocalPlayer();
            g.key = PlayerKeys.Of(g.me);
            PlayerMarketBook b = PlayerMarket.Book;
            g.closed = b == null ? PlayerMarket.Closed : null;
            g.other = PlayerMarket.OtherMoney;
            PlayerMarketSave save = PlayerMarket.BookOf(PlayerMarket.World)?.Save ?? Saved();
            if (save == null)
                return g;
            foreach ((CombatEntity player, string key) in PlayerMarketPlayers.Everybody())
                if (key != null)
                    g.names[key] = PartySystem.NameOf(player);
            foreach ((string owner, string by) in save.offers.Select(o => (o.owner, o.by)).Concat(save.orders.Select(o => (o.owner, o.by))))
                if (!g.names.ContainsKey(owner) && by.Length > 0)
                    g.names[owner] = by;
            g.currency = CurrencyOf(save.currency);
            g.lies = g.Contents(save);
            if (b != null)
                g.Read(b);
            return g;
        }

        /// <summary>The market in the world's file, when nobody opened it: it is off, or cannot be read.</summary>
        private static PlayerMarketSave Saved()
        {
            string json = WorldStore.IsOpen ? WorldStore.Get(PlayerMarket.Section) : null;
            try
            {
                PlayerMarketSave save = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<PlayerMarketSave>(json);
                // (A book puts right what a file can have wrong.)
                return save != null && save.version <= PlayerMarketSave.CurrentVersion ? new PlayerMarketBook(null, save).Save : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The currency with this key, also when nothing in the scene uses it.</summary>
        private static CurrencyDefinition CurrencyOf(string key)
        {
            CurrencyDefinition c = CurrencyDefinition.FindByKey(key);
            return c != null ? c : SMEditorGUI.All<CurrencyDefinition>().Find(a => a.NetworkKey == key);
        }

        private string Contents(PlayerMarketSave s)
        {
            List<string> owners = s.offers.Select(o => o.owner).Concat(s.orders.Select(o => o.owner)).Concat(s.boxes.Where(HasSomething).Select(b => b.owner)).Distinct().ToList();
            long money = s.boxes.Sum(b => b.money) + s.orders.Sum(o => (long)o.count * o.price), things = s.boxes.Sum(b => b.lots.Sum(l => (long)l.count)) + s.offers.Sum(o => (long)o.lot.count);
            var parts = new List<string>();
            if (s.offers.Count > 0)
                parts.Add(PlayerMarketPage.Some(s.offers.Count, "offer"));
            if (s.orders.Count > 0)
                parts.Add(PlayerMarketPage.Some(s.orders.Count, "order"));
            if (money > 0)
                parts.Add(currency != null ? currency.Format((int)Math.Min(int.MaxValue, money)) : $"{money:#,0} {s.currency}");
            if (things > 0)
                parts.Add(PlayerMarketPage.Some(things, "thing"));
            if (parts.Count == 0)
                return "";
            // (Whose it is, as far as somebody knows: a box has no name on it.)
            List<string> known = owners.Where(o => o == key || names.ContainsKey(o)).OrderByDescending(o => o == key).Select(Who).Take(3).ToList();
            string who = known.Count == 0 ? "" : owners.Count > known.Count ? $" ({string.Join(", ", known)} and {owners.Count - known.Count:#,0} more)" : $" ({PlayerMarketPage.Names(known)})";
            return $"{PlayerMarketPage.Names(parts)} of {PlayerMarketPage.Some(owners.Count, "player")}{who}";
        }

        private static bool HasSomething(PlayerMarketBox b) => b.money > 0 || b.lots.Count > 0;

        private string Who(string owner) => owner == key ? "you" : names.TryGetValue(owner, out string name) ? name : PlayerMarketTrying.IsStranger(owner) ? owner.Substring(PlayerMarketTrying.Stranger.Length) : "somebody who is away";

        private static string Each(int price, int count) => PlayerMarketService.Amount(price) + (count == 1 ? "" : " each");

        private static string Left(double hours) => hours < 0d ? "stays" : hours < 1.5d ? $"{hours * 60d:0} min left" : $"{hours:0} h left";

        private static string Ago(double hours)
        {
            double minutes = hours * 60d;
            return minutes < 1d ? "just now" : minutes < 90d ? $"{minutes:0} min ago" : $"{hours:0.#} h ago";
        }

        private void Read(PlayerMarketBook b)
        {
            clerk = UnityVersionCompat.FindObjectsByType<PlayerMarketClerk>(FindObjectsInactive.Exclude).Length > 0;
            CurrencyDefinition money = PlayerMarketSettings.Instance.Money;
            List<PlayerMarketBox> full = b.Boxes.Where(HasSomething).OrderByDescending(x => x.owner == key).ThenByDescending(x => x.money).ToList();
            List<PlayerMarketPrice> sold = b.Save.prices.Where(p => p.sales.Count > 0).OrderByDescending(p => p.sales[p.sales.Count - 1].at).ToList();
            (offers, orders, boxes, prices) = (b.Offers.Count, b.Orders.Count, full.Count, sold.Count);

            var kinds = new Dictionary<string, string>();
            foreach (PlayerMarketLot l in b.Offers.Select(o => o.lot).Concat(b.Boxes.SelectMany(x => x.lots)))
                kinds[l.kind] = l.name;
            List<string> lost = b.Offers.Select(o => o.lot).Concat(b.Boxes.SelectMany(x => x.lots)).Where(l => b.Known != null && !b.Known(l)).Select(l => l.name).Distinct().ToList();
            gone = PlayerMarketPage.Names(lost);

            foreach (PlayerMarketOffer o in b.Offers.OrderByDescending(o => o.id).Take(MostRows))
            {
                string what = PlayerMarketService.Pieces(o.lot.count, o.lot.name), more = $"{Each(o.price, o.lot.count)}, by {Who(o.owner)}{(!b.CanBeHad(o) ? " - gone from the project" : o.lot.words.Length > 0 ? $" - {o.lot.words}" : "")}";
                forSale.Add(new Row { what = what, more = more, right = Left(b.Left(o.at)), tooltip = $"{what}: {more}\n{o.first:#,0} put up, {Ago(b.Now - o.at)}{(o.brought > 0 ? $", and {PlayerMarketService.Amount(o.brought)} paid for them so far" : "")}." });
            }
            foreach (PlayerMarketOrder o in b.Orders.OrderByDescending(o => o.id).Take(MostRows))
            {
                string least = o.least > 0f ? PlayerMarketGoods.Grades(o.kind).Where(w => w.from <= o.least + 1e-3f).Select(w => w.word).LastOrDefault() ?? $"{o.least * 100:0}%" : "";
                string what = PlayerMarketService.Pieces(o.count, o.name), more = $"{Each(o.price, o.count)}, by {Who(o.owner)}{(least.Length > 0 ? $" - at least {least}" : "")}";
                ordered.Add(new Row { what = what, more = more, right = Left(b.Left(o.at)), tooltip = $"{what}: {more}\n{o.first:#,0} ordered, {Ago(b.Now - o.at)}." });
            }
            foreach (PlayerMarketBox x in full.Take(MostRows))
            {
                List<string> lots = x.lots.Select(l => PlayerMarketService.Pieces(l.count, l.name)).ToList();
                waiting.Add(new Row { what = Who(x.owner), more = PlayerMarketPage.Names(lots), right = x.money > 0 ? PlayerMarketService.Amount(x.money) : "", tooltip = $"{Who(x.owner)}: {string.Join(", ", x.money > 0 ? lots.Prepend(PlayerMarketService.Amount(x.money)) : lots)}\n(The player with the key {x.owner})" });
            }
            foreach (PlayerMarketPrice p in sold.Take(MostRows))
            {
                PlayerMarketUsual u = b.Usual(p.kind, p.place);
                if (!kinds.TryGetValue(p.kind, out string name))
                    name = PlayerMarketCatalogue.All.Where(e => e.kind == p.kind).Select(e => e.name).FirstOrDefault() ?? p.kind.Substring(p.kind.IndexOf(':') + 1);
                name = PlayerMarketGoods.NameOf(p.kind, name);
                string more = $"{PlayerMarketService.Amount(u.price)}, by {PlayerMarketPage.Some(u.sales, "sale")}";
                usual.Add(new Row { what = name, more = more, right = $"last {PlayerMarketService.Amount(u.last)}", tooltip = $"{name}: {more}\n(Of things that are not alike each is reckoned by its worth.)" });
            }
            foreach (PlayerMarket.News n in PlayerMarket.Lately.Take(MostNews))
                news.Add((Ago(b.Now - n.hours), n.text));
            foreach ((CombatEntity player, string k) in PlayerMarketPlayers.Everybody())
            {
                string told = k != null ? PlayerMarketFlows.WhyNot(player, k, money, out _, out _) : null;
                here.Add((PartySystem.NameOf(player) + (player == me ? " (you)" : ""), k == null ? "plays without a character of their own: it is in the game in another window already" : told != null ? $"cannot trade now, and is told: {told}" : null,
                    k == null ? "" : $"can trade, {b.CountOf(k):#,0} of {b.Rules.mostOfOne:#,0} places in use"));
            }

            long things = full.Sum(x => x.lots.Sum(l => (long)l.count)), sums = full.Sum(x => x.money);
            string waits = things + sums == 0 ? "Nothing waits for anybody." : $"{(things > 0 ? PlayerMarketPage.Some(things, "thing") : "")}{(things > 0 && sums > 0 ? " and " : "")}{(sums > 0 ? PlayerMarketService.Amount(sums) : "")} {(things == 1 && sums == 0 ? "waits" : "wait")} for {PlayerMarketPage.Some(full.Select(x => x.owner).Distinct().Count(), "player")}.";
            status = $"<b>Open</b>, in the world '{PlayerMarket.World}'.  {PlayerMarketPage.Some(offers, "offer")}, {PlayerMarketPage.Some(orders, "order")}.  {waits}  The city took {PlayerMarketService.Amount(b.Save.taken)} so far." +
                     (me == null ? "  No player of this machine is here." : key != null ? $"  You trade as {PartySystem.NameOf(me)}." : "");

            tries = PlayerMarketTrying.Look(b);
            tries.Add(new PlayerMarketTry
            {
                name = "Start Over...", tooltip = "A new, empty player market. What lies in this one is put aside in the world's file.", can = lies.Length + prices > 0,
                says = lies.Length + prices > 0 ? "Takes away all that lies here, yours too. It asks first." : "Nothing lies here.",
            });
        }
    }
}

/// <summary>The settings asset shows the same page as the window.</summary>
[CustomEditor(typeof(PlayerMarketSettings))]
internal sealed class PlayerMarketSettingsEditor : Editor
{
    /// <summary>It may have been made since the game looked for one: it is looked for again.</summary>
    private void OnEnable()
    {
        if (PlayerMarketSettings.Instance != null)
            return;
        SMAssets.ClearCache();
        PlayerMarketSettings.Override(null);
    }

    public override void OnInspectorGUI()
    {
        if (Event.current.type == EventType.Layout && PlayerMarketSettings.Instance == null)
            PlayerMarketSettings.Override(null);
        if (target != PlayerMarketSettings.Instance)
        {
            if (SMEditorGUI.Note(PlayerMarketSettings.Instance != null ? "The project uses another one." : "The game does not find it here: it belongs into Resources/SimpleMovements/Settings.", MessageType.Warning, PlayerMarketSettings.Instance != null ? "Show" : null))
                SMEditorGUI.Show(PlayerMarketSettings.Instance);
            DrawDefaultInspector();
            return;
        }
        PlayerMarketPage.Draw();
    }

    public override bool RequiresConstantRepaint() => false;
}
#endif
