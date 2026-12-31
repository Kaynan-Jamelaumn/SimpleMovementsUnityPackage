using System;
using System.Collections.Generic;
using System.Linq;
using GameNet;
using UnityEngine;

/// <summary>
/// Who is here, for the player market: a sale is told and paid to the seller wherever in the game they are, and who comes back hears what waits for them.
/// Players are known by their lasting keys (<see cref="PlayerKeys"/>), which never leave this machine.
/// </summary>
internal static class PlayerMarketPlayers
{
    /// <summary>The first sale is told at once; what follows within so many seconds is told together.</summary>
    private const double Together = 20d;

    /// <summary>What a player has not been told yet.</summary>
    private sealed class Untold
    {
        public double toldAt = double.NegativeInfinity;
        public readonly List<PlayerMarketNews> news = new List<PlayerMarketNews>();
    }

    private static readonly Dictionary<string, CombatEntity> online = new Dictionary<string, CombatEntity>();
    private static readonly HashSet<string> settled = new HashSet<string>(), greeted = new HashSet<string>();
    private static readonly Dictionary<string, Untold> untold = new Dictionary<string, Untold>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    internal static void Forget()
    {
        online.Clear();
        settled.Clear();
        greeted.Clear();
        untold.Clear();
    }

    /// <summary>The player with this key, if they are here.</summary>
    internal static CombatEntity Online(string key) => key != null && online.TryGetValue(key, out CombatEntity p) && p != null ? p : null;

    /// <summary>Everybody who is here, with their key (null = they have none: they play without a character of their own).</summary>
    internal static IEnumerable<(CombatEntity player, string key)> Everybody()
    {
        foreach (CombatEntity p in CombatEntity.Players)
            if (p != null && p.Kind == CombatEntity.EntityKind.Player)
                yield return (p, PlayerKeys.Of(p));
    }

    /// <summary>Every two seconds: who is here, whom to greet, and which sales are to be told and paid now.</summary>
    internal static void Look()
    {
        online.Clear();
        foreach ((CombatEntity player, string key) in Everybody())
            if (key != null)
                online[key] = player;
        settled.RemoveWhere(k => !online.ContainsKey(k));
        greeted.RemoveWhere(k => !online.ContainsKey(k));
        // (Nobody plays yet, in the start menu: no world is opened for that. It could be the one another window of the game plays in.)
        if (online.Count == 0 && PlayerMarket.World == null || PlayerMarket.Book == null)
            return;
        // (With a database everything paid out is a write of the whole world: one in a look, and who has waited longest comes first.)
        bool paid = false;
        foreach (KeyValuePair<string, CombatEntity> o in online.OrderBy(o => untold.TryGetValue(o.Key, out Untold u) ? u.toldAt : double.NegativeInfinity).ToList())
        {
            if (paid && PersistenceHooks.ServerManaged)
                break;
            if (!IsSettled(o.Value))
                continue;
            // (Greeted at the second look: by then the other lines of an arrival have been read.)
            if (!greeted.Contains(o.Key))
            {
                if (!settled.Add(o.Key) && greeted.Add(o.Key))
                    paid |= Greet(o.Value, o.Key);
            }
            else if (untold.TryGetValue(o.Key, out Untold u) && u.news.Count > 0 && Time.unscaledTimeAsDouble - u.toldAt >= Together)
                paid |= Tell(o.Value, o.Key, u);
        }
        foreach (string gone in untold.Keys.Where(k => !online.ContainsKey(k)).ToList())
            untold.Remove(gone);   // (they read it in their box, and are greeted with what waits)
    }

    /// <summary>Have the bag and the purse of somebody who has just arrived come back, and do they see the world?</summary>
    private static bool IsSettled(CombatEntity p)
    {
        CurrencyWallet w = CurrencyWallet.For(p);
        HubWorld.PlayerRealmState s = HubWorld.PlayerRealmState.Of(p);
        return w != null && !w.IsReplica && !w.AwaitingRestore && !WalletSaves.IsRestoring(w) && PersistenceHooks.CheckValueMove(p) == null && (s == null || !s.InTransit && !s.AwaitingArrival);
    }

    /// <summary>Somebody has come back: the money of their sales is paid, and they hear of the things that wait. True when something was paid.</summary>
    private static bool Greet(CombatEntity player, string key)
    {
        untold.Remove(key);
        long paid = PlayerMarketService.PayOut(player, key);
        PlayerMarketBox box = PlayerMarket.Book?.Box(key, PlayerMarketService.Common);
        int things = box != null ? box.lots.Sum(l => l.count) : 0;
        long left = box != null ? box.money : 0;
        string waits = $"{(left > 0 ? PlayerMarketService.Amount(left) : "")}{(left > 0 && things > 0 ? " and " : "")}{(things > 0 ? things == 1 ? "a thing" : $"{things:#,0} things" : "")}";
        string text = (paid > 0 ? $"The player market paid you {PlayerMarketService.Amount(paid)} while you were away. " : "") + (waits.Length > 0 ? $"The player market holds {waits} for you." : "");
        Say(player, text.TrimEnd());
        return paid > 0;
    }

    // ------------------------------------------------------------------ what is told

    /// <summary>Something happened to a player's offer or order, by somebody else's hand.</summary>
    internal static void Heard(string key, PlayerMarketNews news)
    {
        CombatEntity p = Online(key);
        if (p == null)
            return;
        if (!untold.TryGetValue(key, out Untold u))
            untold[key] = u = new Untold();
        PlayerMarketNews same = u.news.Find(n => n.what == news.what && n.name == news.name);
        if (same == null)
            u.news.Add(news);
        else
        {
            same.count += news.count;
            same.sum += news.sum;
            same.tax += news.tax;
        }
        // (Not at once: this is called from the middle of somebody else's purchase.)
    }

    private static bool Tell(CombatEntity player, string key, Untold u)
    {
        List<PlayerMarketNews> sold = u.news.FindAll(n => n.what == PlayerMarketEvent.Sold), brought = u.news.FindAll(n => n.what == PlayerMarketEvent.Delivered);
        long paid = sold.Count > 0 ? PlayerMarketService.PayOut(player, key) : 0;
        string text = "";
        if (sold.Count > 0)
            text = $"Sold: {Some(sold)}. {(paid > 0 ? $"{PlayerMarketService.Amount(paid)} for you." : "The money waits at the player market.")}";
        if (brought.Count > 0)
            text += $"{(text.Length > 0 ? " " : "")}At the player market for you: {Some(brought)}.";
        Say(player, text);
        u.toldAt = Time.unscaledTimeAsDouble;
        u.news.Clear();
        return paid > 0;
    }

    private static string Some(List<PlayerMarketNews> news) => string.Join(", ", news.Take(2).Select(n => PlayerMarketService.Pieces(n.count, n.name))) + (news.Count > 2 ? $" and {news.Count - 2} more" : "");

    /// <summary>One line of what happened.</summary>
    internal static string InWords(PlayerMarketNews n)
    {
        string what = PlayerMarketService.Pieces(n.count, n.name), sum = PlayerMarketService.Amount(n.sum);
        switch (n.what)
        {
            case PlayerMarketEvent.Sold: return $"Sold: {what} for {sum}{(n.tax > 0 ? $", {PlayerMarketService.Amount(n.sum - n.tax)} of it yours" : "")}.";
            case PlayerMarketEvent.Delivered: return $"Brought to you, as ordered: {what} for {sum}.";
            case PlayerMarketEvent.OfferEnded: return $"Nobody bought it in time: {what}.";
            case PlayerMarketEvent.OrderEnded: return $"Nobody brought it in time: {what}. Your {sum} came back.";
            case PlayerMarketEvent.WentBad: return $"It went bad before somebody bought it: {what}.";
            case PlayerMarketEvent.MadeRoom: return $"The player market was full, and a bigger order took the place of yours: {what}. Your {sum} came back.";
            case PlayerMarketEvent.NotTraded: return $"It is not traded here any more: {what}.";
            default: return "";
        }
    }

    internal static void Say(CombatEntity player, string text)
    {
        // (Nobody there any more: null would tell everybody.)
        if (player != null && !string.IsNullOrEmpty(text))
            HubWorld.HubWorldMessages.Send(player, text);
    }
}
