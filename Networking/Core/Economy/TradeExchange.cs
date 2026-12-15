using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameNet
{
    /// <summary>One side of an exchange: the player's inventory and wallet, and what they give.</summary>
    public sealed class TradeParty
    {
        public InventoryManager Inventory;
        public CurrencyWallet Wallet;
        public IReadOnlyList<TradeItemOffer> Items;
        /// <summary>Money given (in the exchange's currency).</summary>
        public int Currency;
        /// <summary>Name used in messages ("Bram has no room...").</summary>
        public string Name;
    }

    /// <summary>
    /// Performs a player-to-player trade on the server's inventories and wallets, all or nothing. Everything is checked
    /// first (each offered stack still in its slot with that item and enough units, not being dragged, money enough);
    /// then the offered items leave both players, the money is paid, each player receives the other's items and money.
    /// If any step fails, every step done so far is undone in reverse order and the items go back to their owners (into
    /// the inventory, else dropped at their feet), so items and money are never duplicated or lost.
    /// </summary>
    public static class TradeExchange
    {
        private sealed class Taken
        {
            public ItemSO Item;
            public int Count;
            public List<int> Durabilities;
        }

        /// <summary>
        /// Checks that <paramref name="party"/> can give what it offers (nothing changes). <paramref name="reason"/>
        /// explains a refusal.
        /// </summary>
        public static bool Validate(TradeParty party, CurrencyDefinition currency, out string reason)
        {
            return Resolve(party, currency, null, out reason);
        }

        /// <summary>
        /// Exchanges the offers of <paramref name="a"/> and <paramref name="b"/> (all or nothing). False with a reason
        /// (and nothing changed) when it cannot be done.
        /// </summary>
        public static bool Execute(TradeParty a, TradeParty b, CurrencyDefinition currency, out string reason) => Execute(a, b, currency, out reason, out _);

        /// <summary>
        /// <see cref="Execute(TradeParty, TradeParty, CurrencyDefinition, out string)"/> that also hands back <paramref name="undo"/> when it succeeded: undoes EXACTLY this exchange (the received items and money go
        /// back, the given ones return) and nothing else. A trade whose commit to the database is refused (or found not stored later) undoes itself this way, never by putting the characters back to "what is stored",
        /// which would also undo every other flow since the last save. Safe to call once; null when the exchange failed.
        /// </summary>
        public static bool Execute(TradeParty a, TradeParty b, CurrencyDefinition currency, out string reason, out Action undo)
        {
            undo = null;
            reason = "";
            if (a == null || b == null || a.Inventory == null || b.Inventory == null || a.Inventory == b.Inventory)
            {
                reason = "The trade is not possible.";
                return false;
            }
            var stacksA = new List<(InventoryItem stack, int count)>();
            var stacksB = new List<(InventoryItem stack, int count)>();
            if (!Resolve(a, currency, stacksA, out reason) || !Resolve(b, currency, stacksB, out reason))
                return false;

            var takenA = new List<Taken>();
            var takenB = new List<Taken>();
            var addedToA = new List<Taken>();
            var addedToB = new List<Taken>();
            bool paidA = false, paidB = false, gotA = false, gotB = false;
            bool rolledBack = false;

            void Rollback()
            {
                if (rolledBack)
                    return;
                rolledBack = true;
                // CONSERVATIVE: this can run LATER (a commit whose answer was lost and then found not stored), when a receiver may already have used or spent what it got. A giver is given back only what was really taken
                // back from the receiver, and a payer is refunded only when the money really left the payee: what cannot be taken back is lost to the giver (never doubled).
                bool takenBackFromA = !gotA || a.Wallet.TrySpend(currency, b.Currency);   // B's money, as received by A
                bool takenBackFromB = !gotB || b.Wallet.TrySpend(currency, a.Currency);   // A's money, as received by B
                if (!takenBackFromA || !takenBackFromB)
                    Debug.LogWarning("[Trade] Undo: money that was received was already spent; the payer of it is NOT refunded (never doubled).");
                int[] removedFromB = RemoveAll(b.Inventory, addedToB);
                int[] removedFromA = RemoveAll(a.Inventory, addedToA);
                if (paidB && takenBackFromA) Refund(b, currency);
                if (paidA && takenBackFromB) Refund(a, currency);
                GiveBack(b.Inventory, Returnable(takenB, addedToA, removedFromA));
                GiveBack(a.Inventory, Returnable(takenA, addedToB, removedFromB));
            }

            // 1. The offered items leave both players.
            if (!TakeAll(a.Inventory, stacksA, takenA) || !TakeAll(b.Inventory, stacksB, takenB))
            {
                reason = "An offered item could not be taken.";
                goto Undo;
            }
            // 2. Both pay.
            if (a.Currency > 0 && !(paidA = a.Wallet.TrySpend(currency, a.Currency)))
            {
                reason = $"{a.Name} does not have the {currency.DisplayName} offered.";
                goto Undo;
            }
            if (b.Currency > 0 && !(paidB = b.Wallet.TrySpend(currency, b.Currency)))
            {
                reason = $"{b.Name} does not have the {currency.DisplayName} offered.";
                goto Undo;
            }
            // 3. Each receives the other's items (room is checked first so a full bag refuses cleanly).
            if (!HasRoom(a.Inventory, takenB))
            {
                reason = $"{a.Name} has no room for the items.";
                goto Undo;
            }
            if (!HasRoom(b.Inventory, takenA))
            {
                reason = $"{b.Name} has no room for the items.";
                goto Undo;
            }
            if (!GiveAll(a.Inventory, takenB, addedToA))
            {
                reason = $"{a.Name} has no room for the items.";
                goto Undo;
            }
            if (!GiveAll(b.Inventory, takenA, addedToB))
            {
                reason = $"{b.Name} has no room for the items.";
                goto Undo;
            }
            // 4. Each receives the other's money.
            if (b.Currency > 0 && !(gotA = a.Wallet.TryAdd(currency, b.Currency)))
            {
                reason = $"{a.Name} cannot carry more {currency.DisplayName}.";
                goto Undo;
            }
            if (a.Currency > 0 && !(gotB = b.Wallet.TryAdd(currency, a.Currency)))
            {
                reason = $"{b.Name} cannot carry more {currency.DisplayName}.";
                goto Undo;
            }
            undo = Rollback;
            return true;

        Undo:
            Rollback();
            return false;
        }

        // ------------------------------------------------------------------ steps
        /// <summary>Finds the offered stacks and checks them and the money; fills <paramref name="stacks"/> when given.</summary>
        private static bool Resolve(TradeParty p, CurrencyDefinition currency, List<(InventoryItem stack, int count)> stacks, out string reason)
        {
            reason = "";
            string who = string.IsNullOrEmpty(p?.Name) ? "A player" : p.Name;
            if (p == null || p.Inventory == null || !p.Inventory.IsAuthoritative)
            {
                reason = $"{who} has no inventory.";
                return false;
            }
            var seen = new HashSet<InventoryItem>(ReferenceComparer<InventoryItem>.Instance);
            int backingOffered = 0;
            int n = p.Items != null ? p.Items.Count : 0;
            for (int i = 0; i < n; i++)
            {
                TradeItemOffer o = p.Items[i];
                if (!o.IsWellFormed)
                {
                    reason = "Invalid offer.";
                    return false;
                }
                InventorySlot slot = p.Inventory.SlotAt(o.Slot);
                InventoryItem stack = slot != null && slot.heldItem != null ? slot.heldItem.GetComponent<InventoryItem>() : null;
                if (stack == null || stack.itemScriptableObject == null || ItemDatabase.Id(stack.itemScriptableObject) != o.itemId)
                {
                    reason = $"{who}'s offer changed (an item was moved).";
                    return false;
                }
                if (!seen.Add(stack))
                {
                    reason = "The same stack is offered twice.";
                    return false;
                }
                if (stack.stackCurrent < o.quantity)
                {
                    reason = $"{who} no longer has {o.quantity} {stack.itemScriptableObject.Name}.";
                    return false;
                }
                if (p.Inventory.IsBeingDragged(stack))
                {
                    reason = $"{who} is moving an offered item.";
                    return false;
                }
                if (currency != null && currency.IsItemBacked && stack.itemScriptableObject == currency.BackingItem)
                    backingOffered += o.quantity;
                stacks?.Add((stack, o.quantity));
            }
            if (p.Currency < 0)
            {
                reason = "Invalid amount.";
                return false;
            }
            if (p.Currency > 0)
            {
                if (p.Wallet == null || currency == null)
                {
                    reason = $"{who} has no wallet.";
                    return false;
                }
                // Coin items offered as items are not also available as money.
                if ((long)p.Wallet.GetBalance(currency) - backingOffered < p.Currency)
                {
                    reason = $"{who} does not have {currency.Format(p.Currency)}.";
                    return false;
                }
            }
            return true;
        }

        private static bool TakeAll(InventoryManager inventory, List<(InventoryItem stack, int count)> stacks, List<Taken> taken)
        {
            foreach ((InventoryItem stack, int count) in stacks)
            {
                if (stack == null || stack.itemScriptableObject == null)
                    return false;
                ItemSO item = stack.itemScriptableObject;
                List<int> durabilities = UnitDurabilities(stack, count);
                int removed = inventory.ConsumeItem(stack, count);
                if (removed > 0)
                    taken.Add(new Taken { Item = item, Count = removed, Durabilities = Last(durabilities, removed) });
                if (removed != count)
                    return false;
            }
            return true;
        }

        /// <summary>Is there room for every item of <paramref name="incoming"/> (counted per kind of item)?</summary>
        private static bool HasRoom(InventoryManager inventory, List<Taken> incoming)
        {
            var totals = new Dictionary<ItemSO, int>(ReferenceComparer<ItemSO>.Instance);
            foreach (Taken t in incoming)
                totals[t.Item] = (totals.TryGetValue(t.Item, out int n) ? n : 0) + t.Count;
            foreach (KeyValuePair<ItemSO, int> kv in totals)
                if (!inventory.HasEnoughSpace(kv.Key, kv.Value))
                    return false;
            return true;
        }

        private static bool GiveAll(InventoryManager inventory, List<Taken> items, List<Taken> added)
        {
            foreach (Taken t in items)
            {
                int left = inventory.AddItem(t.Item, t.Count, t.Durabilities);
                int got = t.Count - left;
                if (got > 0)
                    added.Add(new Taken { Item = t.Item, Count = got });
                if (left > 0)
                    return false;
            }
            return true;
        }

        /// <summary>Takes back what <paramref name="added"/> gave; returns, per entry, how many units really came back (a receiver may have used some since).</summary>
        private static int[] RemoveAll(InventoryManager inventory, List<Taken> added)
        {
            var removedCounts = new int[added.Count];
            for (int i = added.Count - 1; i >= 0; i--)
            {
                Taken t = added[i];
                int removed = inventory.RemoveItems(t.Item, t.Count);
                removedCounts[i] = removed;
                if (removed != t.Count)
                    Debug.LogError($"[Trade] Undo: only {removed} of {t.Count} {t.Item.Name} could be taken back from '{inventory.name}': the giver gets back only those (the rest was used; never doubled).", inventory);
            }
            return removedCounts;
        }

        /// <summary>
        /// What the giver of <paramref name="taken"/> gets back: the units that never reached the receiver (the entry after the last one added, or the part of the last one that did not fit) plus the units that really came
        /// back from it (<paramref name="removed"/>, parallel to <paramref name="added"/>). Never more than was taken.
        /// </summary>
        private static List<Taken> Returnable(List<Taken> taken, List<Taken> added, int[] removed)
        {
            var back = new List<Taken>(taken.Count);
            for (int i = 0; i < taken.Count; i++)
            {
                Taken t = taken[i];
                int count = t.Count;
                if (i < added.Count)
                {
                    int gone = Math.Min(t.Count, added[i].Count);               // units that reached the receiver
                    int returned = removed != null && i < removed.Length ? Math.Max(0, Math.Min(gone, removed[i])) : 0;
                    count = (t.Count - gone) + returned;
                }
                if (count > 0)
                    back.Add(new Taken { Item = t.Item, Count = count, Durabilities = Last(t.Durabilities, count) });
            }
            return back;
        }

        private static void Refund(TradeParty p, CurrencyDefinition currency)
        {
            if (!p.Wallet.TryAdd(currency, p.Currency))
                Debug.LogError($"[Trade] Undo: {currency.Format(p.Currency)} could not be given back to {p.Name} (wallet full).", p.Wallet);
        }

        /// <summary>Returns taken items to their owner: into the inventory, else dropped next to the player.</summary>
        private static void GiveBack(InventoryManager inventory, List<Taken> taken)
        {
            foreach (Taken t in taken)
            {
                int left = inventory.AddItem(t.Item, t.Count, t.Durabilities);
                if (left <= 0)
                    continue;
                GameObject player = inventory.Player != null ? inventory.Player : inventory.gameObject;
                Vector3 at = player.transform.position + player.transform.forward * 1.2f + Vector3.up * 0.5f;
                List<int> rest = Unused(t.Durabilities, t.Count - left);
                if (ItemHandler.SpawnWorldItem(t.Item, left, rest, at, player) != null)
                    inventory.ShowMessage($"No room: {t.Item.Name} ×{left} was dropped.");
                else
                    Debug.LogError($"[Trade] {left} {t.Item.Name} could not be given back (no room and no prefab to drop).", inventory);
            }
        }

        // ------------------------------------------------------------------ durabilities
        /// <summary>The state (uses left, or the code of a harvested piece's quality or a potion's strength) of the <paramref name="count"/> units <c>ConsumeItem</c> takes from <paramref name="stack"/>, ordered for AddItem. Call it BEFORE consuming.</summary>
        public static List<int> UnitDurabilities(InventoryItem stack, int count)
        {
            var list = new List<int>(count);
            if (stack == null || stack.itemScriptableObject == null)
                return list;
            if (stack.itemScriptableObject.MaxDurability <= 1)
            {
                // Copies that each keep a value (a brewed potion's strength, a harvested piece's quality): the values of
                // the copies taken - the last ones of the list.
                List<int> values = stack.DurabilityList;
                if (values != null)
                    for (int i = System.Math.Max(0, values.Count - count); i < values.Count; i++)
                        list.Add(values[i]);
                return list;
            }
            list.Add(Mathf.RoundToInt(stack.durability));
            List<int> rest = stack.DurabilityList;
            for (int i = rest.Count - 1; i >= 0 && list.Count < count; i--)
                list.Add(rest[i]);
            list.Reverse(); // AddItem uses the last one first: the unit that was in use stays in use
            return list;
        }

        /// <summary>
        /// The entries of a list given to AddItem that it did not hand out after placing <paramref name="placed"/> units: it takes them from the
        /// END, one per unit placed while any are left, so the units that found no room keep the ones at the start.
        /// </summary>
        public static List<int> Unused(List<int> list, int placed)
        {
            if (list == null)
                return null;
            int used = System.Math.Min(System.Math.Max(0, placed), list.Count);
            return list.GetRange(0, list.Count - used);
        }

        /// <summary>The last <paramref name="count"/> entries (AddItem uses a durability list from its end).</summary>
        public static List<int> Last(List<int> list, int count)
        {
            if (list == null || list.Count <= count)
                return list;
            return list.GetRange(list.Count - count, count);
        }
    }
}
