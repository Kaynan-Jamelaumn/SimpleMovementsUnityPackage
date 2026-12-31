#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Items ▸ Black Market...: the switch, what is still missing (each point with the button that puts it right) and the settings on one page; on the
/// other, while the game runs, what the market does: what is wanted and what it pays, what waits to be found, what happened - and buttons to
/// try it in a minute: a piece to sell, everything into the loot, a chest.
/// </summary>
internal sealed class BlackMarketEditorWindow : EditorWindow
{
    private static readonly string[] pages = { "Settings", "What Happens Now" };

    [SerializeField] private int page;
    private Vector2 scroll;
    private string said = "";
    private MessageType saidHow;
    private Action later;

    [MenuItem(SMMenu.Items + "Black Market...", false, SMMenu.Order.Items + 44)]
    public static void Open()
    {
        var w = GetWindow<BlackMarketEditorWindow>("Black Market");
        w.minSize = new Vector2(360f, 320f);
        if (Application.isPlaying && BlackMarket.IsOn)
            w.page = 1;
    }

    private void OnEnable()
    {
        BlackMarket.Changed += Repaint;
        EditorApplication.playModeStateChanged += OnPlayMode;
    }

    private void OnDisable()
    {
        BlackMarket.Changed -= Repaint;
        EditorApplication.playModeStateChanged -= OnPlayMode;
    }

    private void OnPlayMode(PlayModeStateChange to)
    {
        said = "";
        // (Entering Play Mode forgets who listens.)
        BlackMarket.Changed -= Repaint;
        BlackMarket.Changed += Repaint;
        page = to == PlayModeStateChange.EnteredPlayMode && BlackMarket.IsOn ? 1 : to == PlayModeStateChange.EnteredEditMode ? 0 : page;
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
                BlackMarketPage.Draw(true);
            else
                Now();
        }
        EditorGUILayout.EndScrollView();
        if (later == null || Event.current.type == EventType.Layout)
            return;
        Action now = later;
        later = null;
        now();
        Repaint();
        GUIUtility.ExitGUI();
    }

    // ------------------------------------------------------------------ what happens now

    private void Now()
    {
        if (!BlackMarket.IsOn)
        {
            if (SMEditorGUI.Note("The Black Market is off.", MessageType.Info, "Turn On"))
                later = () => BlackMarketPage.TurnOn(true);
            return;
        }
        if (!Application.isPlaying)
        {
            SMEditorGUI.Explain("Press Play to see what the market does. To see all of it in a minute:\n\n" +
                                "1.  Give Me A Piece To Sell - a finished weapon or piece of armour lies in your bag, as if you had made it.\n" +
                                "2.  Sell it to the dealer in the game (or press Sell It For Me here).\n" +
                                "3.  Into The Loot Now - no waiting until it is delivered.\n" +
                                "4.  Open A Chest Here - your piece lies in front of you.\n\n" +
                                "Alone you find your own pieces again; with others, theirs.");
            return;
        }
        if (!GameNet.NetAuthority.IsServer)
        {
            SMEditorGUI.Explain("You play as a client here. The market is kept where the game rules run: look at it in the editor that is the host or the server. (The dealer's window in the game works as always.)");
            return;
        }
        string closed = BlackMarket.Closed;
        if (closed.Length > 0)
        {
            SMEditorGUI.Note("Closed: " + closed + " Until then every drop table gives what stands in it.", MessageType.Warning);
            if (BlackMarket.CanStartOver && GUILayout.Button(SMEditorGUI.Text("Start Over...", "A new, empty market. What was saved is put aside in the world's file.")))
                later = StartOver;
            return;
        }
        BlackMarketBook b = BlackMarket.Book;
        CurrencyDefinition money = BlackMarketSettings.Instance.Money;
        List<BlackMarketLine> lines = b.Lines.ToList();
        SMEditorGUI.Explain($"<b>Open.</b>  Loot asked {lines.Sum(l => l.allAsked):#,0} times, players sold {lines.Sum(l => l.allSold):#,0} pieces for {money.Format((int)Math.Min(int.MaxValue, lines.Sum(l => l.allPaid)))}, {lines.Sum(l => l.allFound):#,0} were found, {b.Stock.Count} wait to be found." +
                            (BlackMarketSettings.Instance.limitedPurse ? $"  In the dealer's purse: {money.Format((int)b.Purse)}." : ""));
        Buttons();
        if (!string.IsNullOrEmpty(said))
            SMEditorGUI.Note(said, saidHow);
        if (SMEditorGUI.Section("BlackMarket.News", "What Happened", null, true, "Since the game started, the newest first. With Log Drops in the Item Drop Manager it is written into the Console too."))
            Happened(b);
        if (SMEditorGUI.Section("BlackMarket.Wanted", "What Loot Asks For, And What It Pays"))
            Wanted(b, money);
        if (SMEditorGUI.Section("BlackMarket.Stock", "What Waits To Be Found", $"{b.Stock.Count}"))
            Stock(b, money);
    }

    private void Buttons()
    {
        void Button(string name, string tooltip, Func<(string, MessageType)> act)
        {
            if (GUILayout.Button(SMEditorGUI.Text(name, tooltip)))
                later = () => (said, saidHow) = act();
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            Button("Give Me A Piece To Sell", "Puts a finished weapon or piece of armour that loot asks for into your bag, as if you had made it.", BlackMarketTrying.GiveAPiece);
            Button("Sell It For Me", "Sells the dearest piece in your bag, without walking to the dealer.", BlackMarketTrying.SellOne);
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            Button("Into The Loot Now", "What was sold can be found at once, without waiting for its delivery.", BlackMarketTrying.DeliverNow);
            Button("Open A Chest Here", "Rolls the chests' drop table until it asks for something that waits (or the first other table that does), and drops that before your feet.", BlackMarketTrying.OpenAChest);
            if (GUILayout.Button(SMEditorGUI.Text("Start Over...", "Forgets what waits, what is wanted, and the purse.")))
                later = StartOver;
        }
    }

    private void StartOver()
    {
        if (!EditorUtility.DisplayDialog("Start Over", "Forget what is waiting to be found, what loot asked for, and the dealer's purse?\n\nPieces that players carry stay theirs.", "Start Over", "Cancel"))
            return;
        BlackMarket.StartOver();
        (said, saidHow) = ("A new market.", MessageType.Info);
    }

    private static void Happened(BlackMarketBook b)
    {
        IReadOnlyList<BlackMarket.News> news = BlackMarket.Lately;
        if (news.Count == 0)
            SMEditorGUI.Explain("Nothing yet. Open a chest, or let a mob fall.");
        for (int i = news.Count - 1; i >= 0 && i >= news.Count - 14; i--)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(Ago(b.Now - news[i].hours), SMEditorGUI.MutedLine, GUILayout.Width(62f));
                GUILayout.Label(news[i].text, SMEditorGUI.Wrapped, GUILayout.ExpandWidth(true));
            }
        }
    }

    private static string Ago(double hours)
    {
        double minutes = hours * 60d;
        return minutes < 1d ? "just now" : minutes < 90d ? $"{minutes:0} min ago" : $"{hours:0.#} h ago";
    }

    private static void Wanted(BlackMarketBook b, CurrencyDefinition money)
    {
        List<KeyValuePair<string, int>> all = b.Sought();
        if (all.Count == 0)
            SMEditorGUI.Explain("Nothing: no drop table holds something players could make.");
        foreach (KeyValuePair<string, int> l in all.OrderByDescending(l => b.Level(l.Key, l.Value)).Take(40))
        {
            BlackMarketLine line = b.Line(l.Key, l.Value);
            double level = b.Level(l.Key, l.Value);
            int wanted = b.Wanted(l.Key, l.Value);
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 18f));
            SMEditorGUI.Bar(SMEditorGUI.Middle(row.Right(Mathf.Min(120f, row.rest.width * 0.3f)), 14f), (float)((level - BlackMarketRules.Lowest) / (BlackMarketRules.Highest - BlackMarketRules.Lowest)), $"{level * 100:0} %",
                level > 1.05 ? SMEditorGUI.Good : level < 0.95 ? SMEditorGUI.Warn : SMEditorGUI.Accent, "How the price stands against the usual one: from 50 % when he has plenty to 165 % when much is wanted.");
            GUI.Label(row.Left(Mathf.Min(230f, row.rest.width * 0.55f)), SMEditorGUI.Text(BlackMarket.Words(l.Key, l.Value), l.Key), SMEditorGUI.RowName);
            GUI.Label(row.rest, (wanted > 0 ? $"wanted: {wanted}   " : "") + (line != null ? $"asked {line.allAsked}, sold {line.allSold}, found {line.allFound}" : "not asked for yet"), SMEditorGUI.MutedLine);
        }
        if (all.Count > 40)
            SMEditorGUI.Explain($"And {all.Count - 40} more.");
    }

    private static void Stock(BlackMarketBook b, CurrencyDefinition money)
    {
        if (b.Stock.Count == 0)
            SMEditorGUI.Explain("Nothing. What players sell to the dealer waits here until a chest or a mob asks for it.");
        foreach (BlackMarketUnit u in b.Stock.Take(40))
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 18f));
            double left = (b.Rules.delivery - (b.Now - u.at)) * 60d;
            GUI.Label(row.Right(Mathf.Min(90f, row.rest.width * 0.3f)), b.IsThere(u) ? "can be found" : $"in {Math.Max(1d, Math.Ceiling(left)):0} min", SMEditorGUI.MutedRight);
            GUI.Label(row.Left(Mathf.Min(220f, row.rest.width * 0.55f)), string.IsNullOrEmpty(u.maker) ? u.name : $"{u.name}, by {u.maker}", SMEditorGUI.RowName);
            GUI.Label(row.rest, $"{money.Format(u.paid)}, for {BlackMarket.Words(u.kind, u.grade)}", SMEditorGUI.MutedLine);
        }
        if (b.Stock.Count > 40)
            SMEditorGUI.Explain($"And {b.Stock.Count - 40} more.");
        if (b.Save.lost.Count > 0)
            SMEditorGUI.Note($"{b.Save.lost.Count} more {(b.Save.lost.Count == 1 ? "is" : "are")} kept aside: their items are unknown on this machine (a crafting design was removed, or the world was copied without the folder Crafting/Items beside it).", MessageType.Warning);
    }
}

/// <summary>The settings asset shows the same page as the window.</summary>
[CustomEditor(typeof(BlackMarketSettings))]
internal sealed class BlackMarketSettingsEditor : Editor
{
    /// <summary>It may have been made since the game looked for one: it is looked for again.</summary>
    private void OnEnable()
    {
        if (BlackMarketSettings.Instance != null)
            return;
        SMAssets.ClearCache();
        BlackMarketSettings.Override(null);
    }

    public override void OnInspectorGUI()
    {
        if (Event.current.type == EventType.Layout && BlackMarketSettings.Instance == null)
            BlackMarketSettings.Override(null);
        if (target != BlackMarketSettings.Instance)
        {
            if (SMEditorGUI.Note(BlackMarketSettings.Instance != null ? "The project uses another one." : "The game does not find it here: it belongs into Resources/SimpleMovements/Settings.", MessageType.Warning, BlackMarketSettings.Instance != null ? "Show" : null))
                SMEditorGUI.Show(BlackMarketSettings.Instance);
            DrawDefaultInspector();
            return;
        }
        BlackMarketPage.Draw(true);
    }

    public override bool RequiresConstantRepaint() => false;
}
#endif
