using System;
using System.Collections.Generic;
using System.Linq;
using GameNet;
using GameNet.Persistence;
using UnityEngine;

/// <summary>How a way between a player and the market's book ended (see <see cref="PlayerMarketFlows"/>).</summary>
internal struct PlayerMarketFlow
{
    /// <summary>It is done.</summary>
    public bool done;
    /// <summary>Nobody knows yet: the player gets a message when it is known.</summary>
    public bool waiting;
    /// <summary>What to tell the player.</summary>
    public string text;
    /// <summary>Out of the box: what the player has now, and what found no room (it is in the box still).</summary>
    public PlayerMarketBox given, rest;

    internal static PlayerMarketFlow Yes(string text) => new PlayerMarketFlow { done = true, text = text };
    internal static PlayerMarketFlow No(string text) => new PlayerMarketFlow { text = text };
}

/// <summary>
/// The only two ways things go between a player and the market's book, where the game rules run (offline, the host, the server).
/// <para><b>In</b> (<see cref="In"/>): out of the bag and the purse in memory; the character is stored without them; then the book has them.</para>
/// <para><b>Out</b> (<see cref="Out"/>): out of the book and into the bag and the purse in memory; the book is written without them; then the character is
/// stored.</para>
/// <para>So a crash may lose what is on its way, it never doubles it. Without a character database there is one file (purses and the book are parts of the
/// world's file, bags are kept nowhere): both ways end in memory, at once, and that file is written as always.</para>
/// </summary>
internal static class PlayerMarketFlows
{
    /// <summary>One move of a player at a time (see <see cref="ValueMoves.Begin"/>): a second click while the first is being stored is refused.</summary>
    private const string Move = "playerMarket";

    // ------------------------------------------------------------------ in

    /// <summary>
    /// Goods, or money, or both leave a player for the book: an offer with its fee, an order with its money, a purchase.
    /// </summary>
    /// <param name="key">The player's lasting key.</param>
    /// <param name="stack">The stack in the bag the goods come off (null = only money).</param>
    /// <param name="lot">These copies as the market keeps them: the ones the stack gives next (<see cref="PlayerMarketGoods.LotOf"/>).</param>
    /// <param name="pay">The money that goes with them (0 = none).</param>
    /// <param name="book">
    /// Does it in the book, whole or not at all, and marks the world as changed: null = done, else why not. It can run LATER (up to minutes), when the
    /// player, the NPC and the offer may be gone and another world may be open: it looks up everything anew and touches none of them.
    /// </param>
    /// <param name="box">Puts goods and money into this player's box in the same world's book. It never refuses; false only when that book is not open any more.</param>
    /// <param name="done">What the player is told when it was done later.</param>
    internal static PlayerMarketFlow In(CombatEntity player, string key, CurrencyDefinition money, InventoryItem stack, PlayerMarketLot lot, int pay, Func<PlayerMarketLot, string> book,
        Func<PlayerMarketBox, bool> box, Func<string> done)
    {
        // Nothing changes before all of this is right.
        int count = stack != null ? lot.count : 0;
        string no = WhyNot(player, key, money, out InventoryManager bag, out CurrencyWallet purse);
        if (no == null && stack != null)
            no = WhyNotLeave(bag, stack, count);
        if (no == null && (pay < 0 || pay == 0 && stack == null))
            no = "There is nothing to hand over.";
        if (no == null && !purse.CanAfford(money, pay))
            no = $"You need {money.Format(pay)}.";
        if (no != null)
            return PlayerMarketFlow.No(no);
        // (Also: is the character settled, may it be stored, is this player too fast. Null without a refusal = there is no character in a database: nothing to store.)
        ValueMoves.Move move = ValueMoves.Begin(player.gameObject, Move, true, out no);
        if (no != null)
            return PlayerMarketFlow.No(no);

        // 1. Out of the bag and the purse, in memory. CRASH: what is stored of the character and the book on disk are as they were - nothing happened.
        PlayerMarketLot goods = stack != null ? lot.Split(TakeOut(bag, stack, count)) : null;
        bool all = goods == null || goods.count == count;
        int paid = all && Spend(purse, money, pay) ? pay : 0;

        // Nothing was stored: everything goes back as it was.
        void Undo()
        {
            // (Who left: the last state of a character with an open answer is never written. What is stored holds everything still.)
            if (player == null || move != null && move.Restore())
                return;
            // No database, or something else changed the bag or the purse since: exactly these copies and this money go back. With a database never into the
            // box: the stored character may hold them still, and a crash could leave them in both.
            GiveBack(move == null ? Home.PlayerThenBox : Home.Player, player, key, bag, purse, money, goods, paid, box);
        }

        if (!all || paid != pay)
        {
            Undo();
            move?.End();
            return PlayerMarketFlow.No("That is not there any more.");
        }

        // 2. The character is stored without them; 3. then the book has them.
        // CRASH before it is stored: nothing happened. CRASH after it, until the world's file is written (in a moment): they are lost, never doubled.
        bool returned = false;
        PlayerMarketFlow? end = null;
        void End(PlayerMarketFlow r)
        {
            end = r;
            if (returned)
                PlayerMarketPlayers.Say(player != null ? player : PlayerMarketPlayers.Online(key), r.text);
        }
        ValueMoves.Commit(move, Math.Max(1L, pay + (long)count),
            release: () =>
            {
                string why;
                try
                {
                    why = book(goods);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    why = "Something went wrong.";
                }
                if (why == null)
                {
                    End(PlayerMarketFlow.Yes(returned ? done() : ""));
                    return;
                }
                // Somebody was faster. The character is stored without them and the book does not have them: the box is the safest place. (In the bag they would be
                // lost when the player leaves before the next save while another answer is open.) Without a database: as if nothing had been.
                bool boxed = GiveBack(move == null ? Home.PlayerThenBox : Home.BoxThenPlayer, player, key, bag, purse, money, goods, paid, box);
                End(PlayerMarketFlow.No(boxed ? why + " What you gave waits for you at the market." : why));
            },
            revert: () =>
            {
                Undo();
                End(PlayerMarketFlow.No("That could not be saved: nothing changed hands. Try again in a moment."));
            },
            // The character is played elsewhere by now: whether it still has them can never be known. Nobody gets them (nothing is doubled).
            unknowable: () =>
            {
                Lost("handed in, but whether that was stored can never be known", key, goods, paid);
                End(PlayerMarketFlow.No("Whether that was saved cannot be known. Tell who runs the server."));
            });
        returned = true;
        return end ?? new PlayerMarketFlow { waiting = true, text = "That is being confirmed: you are told in a moment." };
    }

    // ------------------------------------------------------------------ out

    /// <summary>
    /// What waits in the box goes to the player, as much as fits: one write of the world and one of the character, however much it is.
    /// </summary>
    /// <param name="take">Takes out of the player's box what is asked for, in memory, and returns it (null or empty = nothing is there).</param>
    /// <param name="box">Puts goods and money into this player's box (as in <see cref="In"/>).</param>
    /// <param name="mayWrite">Why the world cannot be written just now (null = it can). Only asked with a character database.</param>
    /// <param name="writeNow">The book as it is now is on disk when this returns true. Only asked with a character database.</param>
    /// <param name="after">It follows another move of this player, or comes by itself: it is not counted against how fast they may be.</param>
    internal static PlayerMarketFlow Out(CombatEntity player, string key, CurrencyDefinition money, Func<PlayerMarketBox> take, Func<PlayerMarketBox, bool> box, Func<string> mayWrite, Func<bool> writeNow, bool after)
    {
        string no = WhyNot(player, key, money, out InventoryManager bag, out CurrencyWallet purse);
        if (no != null)
            return PlayerMarketFlow.No(no);
        ValueMoves.Move move = ValueMoves.Begin(player.gameObject, Move, true, out no, !after);
        // (A write of the whole world stops the game for some milliseconds: there is a limit for each player and one for all together.)
        if (no == null && move != null)
            no = ValueMoves.DurableWriteBudget(player.gameObject) ?? mayWrite();
        PlayerMarketBox what = null;
        if (no == null)
        {
            try
            {
                what = take();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            if (IsEmpty(what))
                no = "Nothing waits for you here.";
        }
        if (no != null)
        {
            move?.End();
            return PlayerMarketFlow.No(no);
        }

        // 1. Out of the book, into the bag and the purse, in memory. What finds no room goes back at once. CRASH: the box on disk still has everything, the
        // stored character nothing.
        var given = new PlayerMarketBox();
        PlayerMarketBox rest = Hand(bag, purse, money, what, given);
        if (!Keep(box, rest))
            Lost("found no room, and the box is gone", key, rest);
        string left = rest.lots.Exists(l => ItemDatabase.Item(l.item) == null) ? "This game does not know it any more." : rest.lots.Count > 0 ? "You have no room for it." : rest.money > 0 ? "Your purse is full." : "";
        if (IsEmpty(given))
        {
            move?.End();
            return new PlayerMarketFlow { text = left, given = given, rest = rest };
        }
        var result = new PlayerMarketFlow { done = true, given = given, rest = rest, text = left };
        if (move == null)
            return result;   // (One file: the purse and the book are written together in a moment.)

        // It was not stored: the box has it again. Who left has nothing of it (the last state of a character with an open answer is never written). Who is here
        // gives it back: exactly, or - when something else changed the bag since - as much as is still there. What was used or put on meanwhile stays.
        void Withdraw()
        {
            // (Money alone just leaves the purse again: Restore empties and fills the whole bag while the player stands still for a frame, and a payout may reach them in a fight.)
            bool onlyMoney = given.lots.Count == 0 && !money.IsItemBacked;
            PlayerMarketBox back = player == null || !onlyMoney && move.Restore() ? given : TakeBack(bag, purse, money, given);
            if (!Keep(box, back))
                Lost("not stored, and the box is gone", key, back);
            if (player != null)
                PersistenceHooks.NotifyChanged(player);
        }

        // 2. The book is on disk without it, before the character is stored with it.
        bool written = false;
        try
        {
            written = writeNow();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
        if (!written)
        {
            // Nothing of it is on disk, nothing of it is stored: all of it back, as if nothing had been.
            Withdraw();
            move.End();
            return new PlayerMarketFlow { text = "The market cannot write its book just now.", given = new PlayerMarketBox(), rest = what };
        }

        // 3. The character is stored. CRASH between 2 and 3: it is lost, never doubled.
        bool returned = false;
        ValueMoves.Commit(move, Math.Max(1L, given.money + given.lots.Sum(l => (long)l.count)),
            release: () => { },
            revert: () =>
            {
                // Certainly not stored, but the book is written without it: it waits in the box again. (CRASH before the next write of the world: lost, never doubled.)
                Withdraw();
                result = new PlayerMarketFlow { text = "That could not be saved.", given = new PlayerMarketBox(), rest = what };
                if (returned)
                    PlayerMarketPlayers.Say(player != null ? player : PlayerMarketPlayers.Online(key), "What the market gave you could not be saved: it waits for you there again.");
            },
            unknowable: () => Lost("handed out, but whether that was stored can never be known", key, given));
        returned = true;
        return result;
    }

    private static bool IsEmpty(PlayerMarketBox b) => b == null || b.money <= 0 && b.lots.Count == 0;

    // ------------------------------------------------------------------ who, and what

    /// <summary>Why a player cannot deal here now (null = they can).</summary>
    internal static string WhyNot(CombatEntity player, string key, CurrencyDefinition money, out InventoryManager bag, out CurrencyWallet purse)
    {
        bag = null;
        purse = null;
        if (player == null || money == null || !NetAuthority.IsServer)
            return "Nobody is there.";
        if (string.IsNullOrEmpty(key))
            return "Only a character that is kept can trade here.";
        bag = InventoryManager.For(player);
        if (bag == null || !bag.IsAuthoritative)
            return "You have no bag.";
        purse = CurrencyWallet.For(player);
        if (purse == null || purse.IsReplica)
            return "You have no purse.";
        if (purse.AwaitingRestore || WalletSaves.IsRestoring(purse))
            return "One moment: your purse is being fetched.";
        // (A purse that is new in every session, a book that is not: money out of nothing.)
        if (NetAuthority.IsNetworked && !money.IsItemBacked && !money.KeepBetweenSessions)
            return $"{money.DisplayName} is not kept between sessions: the market cannot deal in it.";
        return null;
    }

    /// <summary>Why copies of a stack cannot leave the bag for the market (null = they can).</summary>
    internal static string WhyNotLeave(InventoryManager bag, InventoryItem stack, int count)
    {
        if (stack == null || stack.itemScriptableObject == null || count < 1 || count > stack.stackCurrent || !MerchantTransactions.IsInBag(bag, stack, out _))
            return "That is not there any more.";
        return bag.IsBeingDragged(stack) ? "Put it down first." : PlayerMarketGoods.WhyNot(stack);
    }

    // ------------------------------------------------------------------ hands (what counts is the bag and the purse afterwards: somebody who listens to them may fail after they have changed)

    private static int TakeOut(InventoryManager bag, InventoryItem stack, int count)
    {
        int had = stack.stackCurrent;
        try
        {
            return bag.ConsumeItem(stack, count);
        }
        catch (Exception e)
        {
            Debug.LogException(e, bag);
            return stack != null ? had - stack.stackCurrent : had;
        }
    }

    /// <summary>
    /// Takes out of the bag and the purse what is still there of something given: these very copies and no others, for the player's own are stored already
    /// (in the box too they would be there twice after a crash). Given copies lie on top of their stacks. What was used, worn or mixed in since stays.
    /// </summary>
    private static PlayerMarketBox TakeBack(InventoryManager bag, CurrencyWallet purse, CurrencyDefinition money, PlayerMarketBox given)
    {
        var back = new PlayerMarketBox();
        foreach (PlayerMarketLot g in given.lots)
        {
            ItemSO item = bag != null ? ItemDatabase.Item(g.item) : null;
            if (item == null)
                continue;
            int none = item.MaxDurability > 1 ? Mathf.RoundToInt(InventoryItem.StartingDurability(item)) : int.MinValue;
            // (Below two uses 0 and 1 say nothing: ore that lay on the ground has a 1 on every lump, other ore has nothing, and it is the same ore.)
            int Told(int v) => item.MaxDurability <= 1 && v <= 1 ? none : v;
            List<int> wanted = g.values.ConvertAll(Told);
            while (wanted.Count < g.count)
                wanted.Add(none);
            foreach (InventoryItem stack in bag.FindStacks(item))
            {
                List<int> values = TradeExchange.UnitDurabilities(stack, stack.stackCurrent);
                int n = 0;
                while (n < stack.stackCurrent && wanted.Remove(n < values.Count ? Told(values[values.Count - 1 - n]) : none))
                    n++;
                if (n == 0)
                    continue;
                PlayerMarketLot top = g.With(n, TradeExchange.UnitDurabilities(stack, n), stack.loadedRounds);
                PlayerMarketLot taken = top.Split(TakeOut(bag, stack, n));
                if (taken.count > 0)
                    back.lots.Add(taken);
            }
        }
        int pay = purse != null ? (int)Math.Min(given.money, purse.GetBalance(money)) : 0;
        if (pay > 0 && Spend(purse, money, pay))
            back.money = pay;
        return back;
    }

    /// <summary>All of it, or nothing.</summary>
    private static bool Spend(CurrencyWallet purse, CurrencyDefinition money, int amount)
    {
        int had = purse.GetBalance(money);
        try
        {
            return purse.TrySpend(money, amount);
        }
        catch (Exception e)
        {
            Debug.LogException(e, purse);
            return purse.GetBalance(money) <= had - amount;
        }
    }

    /// <summary>As much money as the purse takes. Returns what went in.</summary>
    private static long Earn(CurrencyWallet purse, CurrencyDefinition money, long owed)
    {
        if (owed <= 0 || purse == null)
            return 0;
        int had = purse.GetBalance(money);
        try
        {
            if (money.IsItemBacked)
            {
                // (Coins that are things: as many as find room.)
                int coins = (int)Math.Min(owed, int.MaxValue);
                return purse.Inventory != null ? coins - purse.Inventory.AddItem(money.BackingItem, coins) : 0;
            }
            int fits = (int)Math.Min(owed, Math.Max(0, money.MaxAmount - had));
            return fits > 0 && purse.TryAdd(money, fits) ? fits : 0;
        }
        catch (Exception e)
        {
            Debug.LogException(e, purse);
            return Math.Max(0, purse.GetBalance(money) - had);
        }
    }

    /// <summary>As much as fits goes into the bag and the purse, each copy as it was. Returns what did not; <paramref name="given"/> gets what did.</summary>
    private static PlayerMarketBox Hand(InventoryManager bag, CurrencyWallet purse, CurrencyDefinition money, PlayerMarketBox what, PlayerMarketBox given)
    {
        var rest = new PlayerMarketBox();
        foreach (PlayerMarketLot g in what.lots)
        {
            // (Null: nobody here knows this thing now. It waits.)
            ItemSO item = bag != null ? ItemDatabase.Item(g.item) : null;
            PlayerMarketLot left = item != null ? Put(bag, item, g, given.lots) : g;
            if (left != null)
                rest.lots.Add(left);
        }
        given.money = Earn(purse, money, what.money);
        rest.money = what.money - given.money;
        return rest;
    }

    private static PlayerMarketLot Put(InventoryManager bag, ItemSO item, PlayerMarketLot goods, List<PlayerMarketLot> given)
    {
        PlayerMarketLot rest = goods.With(goods.count, goods.values, goods.rounds);
        // Things whose copies each keep a code go into any stack, each with its own. Things that wear go in one stack at a time, the copy in use apart from the
        // others (AddItem would take another one's wear for it when it makes a new stack).
        bool wears = item.MaxDurability > 1 || goods.rounds >= 0;
        while (rest.count > 0)
        {
            PlayerMarketLot part = rest.Split(wears ? Math.Max(1, item.StackMax) : rest.count);
            int left = Add(bag, item, part, wears);
            if (left < part.count)
                given.Add(part.Split(part.count - left));
            if (left <= 0)
                continue;
            rest.PutBack(part);
            return rest;
        }
        return null;
    }

    /// <summary>How many did not get in.</summary>
    private static int Add(InventoryManager bag, ItemSO item, PlayerMarketLot part, bool wears)
    {
        int had = bag.GetItemCount(item);
        try
        {
            if (!wears)
                return bag.AddItem(item, part.count, part.values);
            var others = new List<int>(part.values);
            int last = others.Count - 1, uses = item.MaxDurability > 1 && last >= 0 ? others[last] : 0;
            // (A broken one stays in the list as 0: without an entry it would be a new one.)
            if (uses > 0)
                others.RemoveAt(last);
            return bag.AddKeptStack(item, part.count, others, uses, part.rounds, out _, out _);
        }
        catch (Exception e)
        {
            Debug.LogException(e, bag);
            return Mathf.Clamp(part.count - (bag.GetItemCount(item) - had), 0, part.count);
        }
    }

    // ------------------------------------------------------------------ what has no home

    /// <summary>Who may have what has no home now, in this order. The ground in front of the player is the last resort.</summary>
    private enum Home { Player, PlayerThenBox, BoxThenPlayer }

    /// <summary>True when (the last of) it lies in the box now.</summary>
    private static bool GiveBack(Home home, CombatEntity player, string key, InventoryManager bag, CurrencyWallet purse, CurrencyDefinition money, PlayerMarketLot goods, long paid, Func<PlayerMarketBox, bool> box)
    {
        var rest = new PlayerMarketBox { money = paid };
        if (goods != null && goods.count > 0)
            rest.lots.Add(goods);
        if (home == Home.BoxThenPlayer && Keep(box, rest))
            return true;
        // (A character that is leaving or lost is not written again, though it may stand here still: what goes into its bag now is gone. When its record holds these things there is
        // nothing to do, and on the ground they would be there twice. When it was stored without them they are lost, and that has to be said.)
        // (With the chest of a house open they are written a little later, but they are here. Then nothing goes on the ground: until the chest is closed their record still holds these things.)
        string why = player != null ? PersistenceHooks.CheckValueMove(player) : "";
        bool here = why is null or ValueMoveGuard.Saving, atChest = player != null && !here && PersistenceHooks.CaptureBlock(player) != null;
        if (home == Home.Player && !here && !atChest)
            return false;
        if (here || atChest || player != null && home == Home.PlayerThenBox)
            rest = Hand(bag, purse, money, rest, new PlayerMarketBox());
        if (IsEmpty(rest))
            return false;
        if (home == Home.PlayerThenBox && Keep(box, rest))
            return true;
        for (int i = rest.lots.Count - 1; here && i >= 0; i--)
        {
            PlayerMarketLot g = rest.lots[i];
            if (ItemHandler.SpawnWorldItem(ItemDatabase.Item(g.item), g.count, g.values, player.Position + Vector3.up * 0.5f, player.gameObject) != null)
                rest.lots.RemoveAt(i);
        }
        if (!IsEmpty(rest))
            Lost("could not be given back", key, rest);
        return false;
    }

    private static bool Keep(Func<PlayerMarketBox, bool> box, PlayerMarketBox what)
    {
        if (IsEmpty(what))
            return true;
        try
        {
            return box != null && box(what);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            return false;
        }
    }

    private static void Lost(string how, string key, PlayerMarketLot goods, long money)
    {
        var what = new PlayerMarketBox { money = money };
        if (goods != null)
            what.lots.Add(goods);
        Lost(how, key, what);
    }

    /// <summary>For who runs the server: what is lost, to the last copy (nothing is ever doubled, so it can be given back by hand).</summary>
    private static void Lost(string how, string key, PlayerMarketBox what)
    {
        if (!IsEmpty(what))
            Debug.LogError($"[Player Market] LOST ({how}): {what}. Player '{key}'.");
    }
}
