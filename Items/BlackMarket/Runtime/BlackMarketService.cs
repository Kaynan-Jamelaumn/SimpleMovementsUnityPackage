using System;
using System.Collections.Generic;
using System.Linq;
using GameNet;
using GameNet.Persistence;
using UnityEngine;

/// <summary>What a player's window asks the dealer (as text: see <see cref="INPCService"/>).</summary>
[Serializable]
public class BlackMarketQuestion
{
    /// <summary>Sell this piece (empty = only tell what you buy and pay).</summary>
    public string sell = "";
    /// <summary>The slot it lies in.</summary>
    public int area = -1, index = -1;
    /// <summary>The price the player was shown: a lower one is not paid without asking again.</summary>
    public int price;
    /// <summary>The number of this click: asking a second time because the answer was lost sells nothing twice.</summary>
    public string click = "";
}

/// <summary>A piece in the player's bag, as the dealer sees it.</summary>
[Serializable]
public class BlackMarketBagRow
{
    public string item = "", name = "";
    public int area, index;
    /// <summary>"Good work", "not tried yet".</summary>
    public string work = "";
    public int price;
    /// <summary>Why he does not take it (empty when he does).</summary>
    public string reason = "";
}

/// <summary>Something the dealer looks for.</summary>
[Serializable]
public class BlackMarketWantedRow
{
    public string kind = "";
    public int grade;
    /// <summary>So many until the price is as usual again.</summary>
    public int wanted;
    /// <summary>What a piece of that class fetches at the most.</summary>
    public int upTo;
    /// <summary>How the price stands, in percent of the usual one.</summary>
    public int level = 100;
}

/// <summary>What the dealer answers.</summary>
[Serializable]
public class BlackMarketAnswer
{
    /// <summary>Why the market is closed (empty = it is open).</summary>
    public string closed = "";
    /// <summary>What came of a sale, in words; <see cref="sold"/>: it went through.</summary>
    public string message = "";
    public bool sold;
    public string click = "";
    public List<BlackMarketBagRow> bag = new List<BlackMarketBagRow>();
    /// <summary>Gear in the bag that no player made ("Iron Sword, Iron Helmet").</summary>
    public string notMade = "";
    public List<BlackMarketWantedRow> wanted = new List<BlackMarketWantedRow>();
    /// <summary>Only with a limited purse: what the dealer has left (-1 = he does not say).</summary>
    public int purse = -1;
    public string currency = "";
}

/// <summary>
/// Buys from players, where the game rules run: tells what each piece in a bag fetches and why one is refused, and does the sale. The client
/// only says which slot and what price it saw; everything else is looked up here. The order of a sale: the piece leaves the bag, the money
/// comes, the character is stored where that is needed, and only then the market has it - a crash may lose a piece, never double one.
/// </summary>
public static class BlackMarketService
{
    /// <summary>The most rows of what is wanted that a window is told.</summary>
    private const int MostWanted = 12;

    private static readonly Dictionary<string, BlackMarketAnswer> last = new Dictionary<string, BlackMarketAnswer>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => last.Clear();

    /// <summary>Answers a window's question.</summary>
    public static string Answer(CombatEntity player, string question)
    {
        BlackMarketQuestion q = null;
        try
        {
            q = string.IsNullOrEmpty(question) ? null : JsonUtility.FromJson<BlackMarketQuestion>(question);
        }
        catch (Exception)
        {
            // (Whoever wrote that: it is no question. The bag is looked at all the same.)
        }
        return JsonUtility.ToJson(Answer(player, q ?? new BlackMarketQuestion()));
    }

    public static BlackMarketAnswer Answer(CombatEntity player, BlackMarketQuestion q)
    {
        if (player == null)
            return new BlackMarketAnswer { closed = "Nobody is there." };
        string key = PlayerKeys.Of(player);
        BlackMarketAnswer done = null;
        if (!string.IsNullOrEmpty(q.sell))
        {
            string click = string.IsNullOrEmpty(q.click) || q.click.Length > 64 || key == null ? null : q.click;
            if (click != null && last.TryGetValue(key, out BlackMarketAnswer before) && before.click == click)
                done = before;
            else
            {
                done = new BlackMarketAnswer { click = q.click ?? "" };
                done.message = Sell(player, key, q, out done.sold);
                if (click != null)
                {
                    if (last.Count > 4096)
                        last.Clear();
                    last[key] = done;
                }
            }
        }
        BlackMarketAnswer view = View(player);
        if (done != null)
        {
            view.message = done.message;
            view.sold = done.sold;
            view.click = done.click;
        }
        return view;
    }

    // ------------------------------------------------------------------ looking

    private static BlackMarketAnswer View(CombatEntity player)
    {
        BlackMarketBook book = BlackMarket.Book;
        if (book == null)
            return new BlackMarketAnswer { closed = BlackMarket.Closed };
        BlackMarketSettings s = BlackMarketSettings.Instance;
        CurrencyWallet wallet = CurrencyWallet.For(player);
        CurrencyDefinition money = MoneyOf(s, wallet);
        var a = new BlackMarketAnswer { currency = money.NetworkKey, purse = s.limitedPurse ? (int)Math.Min(int.MaxValue, book.Purse) : -1 };

        InventoryManager inventory = InventoryManager.For(player);
        var others = new List<string>();
        if (inventory != null)
            foreach (InventoryItem stack in inventory.GetBagItems())
            {
                ItemSO item = stack.itemScriptableObject;
                CraftedItemRecord made = BlackMarketGoods.MadeBy(item);
                if (made == null)
                {
                    if (BlackMarketGoods.KindOf(item) != null && !others.Contains(item.Name))
                        others.Add(item.Name);
                    continue;
                }
                InventorySlotRef slot = inventory.SlotRefOf(inventory.FindSlotHolding(stack.gameObject));
                BlackMarketOffer offer = Look(book, s, stack, out _);
                a.bag.Add(new BlackMarketBagRow
                {
                    item = ItemDatabase.Id(item) ?? "", name = item.Name, area = (int)slot.Area, index = slot.index, price = offer.price, reason = offer.reason ?? "",
                    work = made.inspected ? BlackMarketGoods.InWords(made.tier) : "not tried yet",
                });
            }
        a.bag = a.bag.OrderByDescending(r => r.price).ToList();
        a.notMade = string.Join(", ", others.Take(6)) + (others.Count > 6 ? "..." : "");

        foreach (KeyValuePair<string, int> l in book.Sought())
        {
            double level = book.Level(l.Key, l.Value);
            // (The most work a piece of that class can have in it; the rest is what it is made of.)
            double worth = BlackMarketRules.To(l.Value), work = Math.Min(worth, BlackMarketGoods.MostWork(l.Key));
            a.wanted.Add(new BlackMarketWantedRow
            {
                kind = l.Key, grade = l.Value, wanted = book.Wanted(l.Key, l.Value), level = (int)Math.Round(level * 100),
                upTo = book.Rules.Pay(new BlackMarketPiece { worth = worth, work = work, condition = 1f }, l.Value, level),
            });
        }
        a.wanted = a.wanted.OrderByDescending(w => w.wanted > 0).ThenByDescending(w => w.level).ThenByDescending(w => w.upTo).Take(MostWanted).ToList();
        return a;
    }

    /// <summary>What the dealer says to a stack in a bag.</summary>
    internal static BlackMarketOffer Look(BlackMarketBook book, BlackMarketSettings s, InventoryItem stack, out string mark)
    {
        BlackMarketOffer No(string why) => new BlackMarketOffer { reason = why };
        mark = null;
        ItemSO item = stack != null ? stack.itemScriptableObject : null;
        CraftedItemRecord made = BlackMarketGoods.MadeBy(item);
        if (made == null)
            return No("No player made that.");
        mark = BlackMarketGoods.MarkOf(item);
        string kind = BlackMarketGoods.KindOf(item);
        if (kind == null || (BlackMarketGoods.GroupOf(kind) & s.buys) == 0)
            return No("I do not deal in such things.");
        if (mark == null || !item.CanBeSold || item.Prefab == null || string.IsNullOrEmpty(ItemDatabase.Id(item)) || ItemDropManager.Instance.IsBlocked(item))
            return No("That cannot be sold.");
        if (book.Holds(mark))
            return No("I have this very piece already.");
        if (made.sold)
            return No("I had that one before. I do not buy it twice.");
        if (made.quality < s.leastQuality - 1e-4f)
            return No($"Too badly made: nothing below {WordFor(s.leastQuality)}.");
        if (item is WeaponSO weapon && !WeaponSO.IsUsable(weapon.NormalAction))
            return No("Nobody could fight with that.");
        if (stack.loadedRounds > 0)
            return No("Unload it first.");
        float condition = Condition(stack);
        if (condition < 0.5f)
            return No("Too worn: at least half of its uses must be left.");
        return book.Offer(new BlackMarketPiece { kind = kind, worth = item.Price, work = BlackMarketGoods.WorkIn(item, made), condition = condition });
    }

    /// <summary>The word for the least quality he takes.</summary>
    private static string WordFor(float quality)
    {
        string word = BlackMarketGoods.Qualities[0].word;
        foreach ((string name, float from) in BlackMarketGoods.Qualities)
            if (quality >= from - 1e-4f)
                word = name;
        return word;
    }

    /// <summary>The part of its uses that is left (1 = as new, or it does not wear).</summary>
    private static float Condition(InventoryItem stack)
    {
        int most = stack.itemScriptableObject.MaxDurability;
        return most > 1 ? Mathf.Clamp01(stack.durability / most) : 1f;
    }

    private static CurrencyDefinition MoneyOf(BlackMarketSettings s, CurrencyWallet wallet) => s.currency != null ? s.currency : wallet != null ? wallet.DefaultCurrency : CurrencyDefinition.Default;

    // ------------------------------------------------------------------ the sale

    /// <summary>Sells the piece in a slot. What came of it, in words.</summary>
    private static string Sell(CombatEntity player, string key, BlackMarketQuestion q, out bool sold)
    {
        sold = false;
        BlackMarketBook book = BlackMarket.Book;
        if (book == null)
            return BlackMarket.Closed;
        BlackMarketSettings s = BlackMarketSettings.Instance;
        InventoryManager inventory = InventoryManager.For(player);
        if (inventory == null || !inventory.IsAuthoritative)
            return "You have no bag.";
        InventorySlot slot = inventory.SlotAt(new InventorySlotRef((InventoryArea)q.area, q.index));
        InventoryItem stack = slot != null && slot.heldItem != null ? slot.heldItem.GetComponent<InventoryItem>() : null;
        if (stack == null || stack.itemScriptableObject == null || ItemDatabase.Id(stack.itemScriptableObject) != q.sell || !MerchantTransactions.IsInBag(inventory, stack, out _))
            return "That is not there any more.";
        if (inventory.IsBeingDragged(stack))
            return "Put it down first.";
        BlackMarketOffer offer = Look(book, s, stack, out string mark);
        if (!offer.Taken)
            return offer.reason;
        // (A better price is simply paid; a worse one the player sees first.)
        if (offer.price < q.price)
            return $"The price fell to {offer.price}.";

        CurrencyWallet wallet = CurrencyWallet.For(player);
        if (wallet == null || wallet.IsReplica)
            return "You have no purse.";
        if (wallet.AwaitingRestore || key != null && WalletSaves.IsRestoring(wallet))
            return "One moment: your purse is being fetched.";
        CurrencyDefinition money = MoneyOf(s, wallet);
        int price = offer.price;
        // (Coins that are things need room: the piece that goes makes some.)
        if (!money.IsItemBacked && !wallet.CanReceive(money, price))
            return $"You cannot carry more {money.DisplayName}.";
        ItemSO item = stack.itemScriptableObject;
        if (!BlackMarket.Keep(item))
            return "That cannot be kept here just now. Try again later.";

        GameObject body = AbilitiesStateMachine.PlayerRoot(player).gameObject;
        ValueMoves.Move move = ValueMoves.Begin(body, "blackMarket", true, out string refusal);
        if (refusal != null)
            return refusal;
        List<int> uses = TradeExchange.UnitDurabilities(stack, 1);
        var unit = new BlackMarketUnit
        {
            item = q.sell, mark = mark, name = item.Name, maker = BlackMarketGoods.MadeBy(item).maker ?? "", seller = key ?? "",
            uses = item.MaxDurability > 1 && uses.Count > 0 ? uses[0] : -1,
        };
        string world = BlackMarket.World;
        int had = wallet.GetBalance(money);
        bool gone = false, paid = false, storing = false, told = false, undone = false;

        // Takes the money back and gives the piece back: nothing changed hands. Once, also when somebody who listens to the bag or the purse fails in the middle of it.
        bool Undo()
        {
            if (undone)
                return true;
            if (move != null && move.Restore())
                return undone = true;
            if (inventory == null || wallet == null)
                return undone = true;   // (The player left: their character is as it was stored last.)
            // (The money first: never the piece and the money. Who has spent it already has made the sale.)
            if (paid && !Spend(wallet, money, price, player))
                return false;
            undone = true;
            if (gone && inventory.AddItem(item, 1, uses) > 0)
                ItemHandler.SpawnWorldItem(item, 1, uses, player.Position + Vector3.up * 0.5f, body);
            return true;
        }

        try
        {
            gone = inventory.ConsumeItem(stack, 1) == 1;
            if (!gone)
            {
                move?.End();
                return "That is not there any more.";
            }
            paid = wallet.TryAdd(money, price);
            if (!paid)
            {
                Undo();
                move?.End();
                return money.IsItemBacked ? $"You have no room for the {money.DisplayName}." : $"You cannot carry more {money.DisplayName}.";
            }
            storing = true;
            string where = s.deliveryMinutes > 0f ? $"In about {(s.deliveryMinutes < 1.5f ? "a minute" : $"{s.deliveryMinutes:0} minutes")} it can turn up in the loot." : "It can turn up in the loot now.";
            ValueMoveStatus status = ValueMoves.Commit(move, price,
                release: () =>
                {
                    BlackMarket.Bought(offer, unit, item, world);
                    if (told)
                        Say(player, $"Your {unit.name} is sold for {money.Format(price)}.");
                },
                revert: () =>
                {
                    bool back = Undo();
                    if (told)
                        Say(player, back ? $"Your {unit.name} could not be sold: you have it back." : $"Your {unit.name} is sold.");
                },
                unknowable: () => Debug.LogWarning($"[Black Market] Whether '{unit.name}' ({unit.item}) was sold can never be known: the market does not get it (nothing is doubled)."));
            told = true;
            sold = status != ValueMoveStatus.NotCommitted;
            return status == ValueMoveStatus.Committed ? $"Sold for {money.Format(price)}. {where}"
                : status == ValueMoveStatus.Unknown ? "Your sale is being confirmed." : "That could not be saved: nothing changed hands.";
        }
        catch (Exception e)
        {
            Debug.LogException(e, player);
            if (storing)
                return "Your sale is being confirmed.";
            // (Somebody who listened to the bag or the purse failed: both may have changed all the same.)
            gone = stack == null || stack.stackCurrent < 1;
            paid = wallet.GetBalance(money) >= had + price;
            try
            {
                Undo();
            }
            catch (Exception inner)
            {
                Debug.LogException(inner, player);
            }
            move?.End();
            return "Something went wrong: nothing was sold.";
        }
    }

    /// <summary>Takes money out of a purse. What counts is the purse afterwards: somebody who listens to it may fail after it has changed.</summary>
    private static bool Spend(CurrencyWallet wallet, CurrencyDefinition money, int price, CombatEntity player)
    {
        int had = wallet.GetBalance(money);
        try
        {
            return wallet.TrySpend(money, price);
        }
        catch (Exception e)
        {
            Debug.LogException(e, player);
            return wallet.GetBalance(money) <= had - price;
        }
    }

    private static void Say(CombatEntity player, string text)
    {
        // (Nobody there any more: null would tell everybody.)
        if (player != null)
            HubWorld.HubWorldMessages.Send(player, text);
    }
}
