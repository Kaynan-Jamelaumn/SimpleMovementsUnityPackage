using System;
using System.Collections.Generic;
using GameNet;
using GameNet.Persistence;
using UnityEngine;

/// <summary>Picks world items (<see cref="ItemPickable"/>) up into the inventory.</summary>
public static class ItemPickUpHandler
{
    /// <summary>
    /// Adds a picked world item: existing stacks first, then empty slots, splitting it into as many stacks as needed
    /// (a pickup bigger than Stack Max used to become one oversized stack). Whatever does not fit stays in the world.
    /// Returns true if at least part of it was picked up.
    /// </summary>
    public static bool AddItemToInventory(InventoryManager inventoryManager, GameObject pickedItem, GameObject[] slots, GameObject itemPrefab, GameObject player)
    {
        if (!InventoryUtils.ValidateInventoryParameters(inventoryManager, pickedItem, slots, player))
            return false;

        try
        {
            var pickable = pickedItem.GetComponent<ItemPickable>();
            if (pickable == null || pickable.itemScriptableObject == null)
            {
                Debug.LogError("[Inventory] The picked object has no ItemPickable with an item assigned.", pickedItem);
                return false;
            }
            if (pickable.Taken)
                return false; // already picked up whole this frame (it is being removed)

            // A character kept in the database: reserve the world item, add it, commit the record, and only then destroy it (see PickUpWithCommit).
            if (ValueMoves.Active && PickUpWithCommit(inventoryManager, pickable, pickedItem, player, out bool pickedUp))
                return pickedUp;

            int quantity = Mathf.Max(1, pickable.quantity);
            var durabilities = pickable.DurabilityList != null ? new List<int>(pickable.DurabilityList) : new List<int>();
            int remaining = inventoryManager.AddItem(pickable.itemScriptableObject, quantity, durabilities);

            if (remaining <= 0)
            {
                pickable.Taken = true;
                WorldItems.Remove(pickedItem, player); // network-despawned for everyone in a session
                return true;
            }

            // Partly picked: the rest stays on the ground with its durabilities.
            int taken = quantity - remaining;
            pickable.quantity = remaining;
            // The inventory took durabilities from the end of the list: the first ones stay with the rest.
            if (pickable.DurabilityList != null && pickable.DurabilityList.Count > remaining)
                pickable.DurabilityList.RemoveRange(remaining, pickable.DurabilityList.Count - remaining);
            if (taken > 0)
                WorldItems.QuantityChanged(pickable, player);
            if (taken == 0)
                Debug.Log("[Inventory] No room for this item.");
            return taken > 0;
        }
        catch (Exception e)
        {
            Debug.LogError($"[Inventory] Error adding item to inventory: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// EFFECT AFTER ACK for a pickup (DESIGN2 3.5): (1) the units are RESERVED (nobody else can take them: two players in one frame, a double click, a pickup while the previous move is unsettled), (2) they are added to the
    /// inventory in memory, (3) the character is stored, (4) only when that is acknowledged does the world item go away; a commit that certainly is not stored un-reserves the item and puts the inventory back, one whose answer
    /// is missing keeps the item reserved until the session layer decides, one that can never be known consumes it (a loss, never a duplicate). False = not a database character: the caller picks up as before.
    /// </summary>
    private static bool PickUpWithCommit(InventoryManager inventoryManager, ItemPickable pickable, GameObject pickedItem, GameObject player, out bool pickedUp)
    {
        pickedUp = false;
        ValueMoves.Move move = ValueMoves.Begin(player, "pickup:" + UnityVersionCompat.IdKey(pickable), false, out string refusal);
        if (refusal != null)
        {
            inventoryManager.ShowMessage(refusal, InventoryFeedback.Kind.Info);
            return true;
        }
        if (move == null)
            return false;

        var state = new PickupState();
        try
        {
            return PickUpReserved(inventoryManager, pickable, pickedItem, player, move, state, out pickedUp);
        }
        catch (Exception e)
        {
            // No exception may leave a pickup with its reservation and its pending key held for ten minutes. Before the commit began nothing was stored: the reservation is dropped, the item lies there again
            // and the units that were added go back out of the bag (exactly when nothing else changed, else only these units by type). After it began the session layer owns the outcome.
            Debug.LogException(e, player);
            if (!state.CommitBegun)
            {
                try
                {
                    if (state.Ticket != null && state.Ticket.IsHeld)
                    {
                        int released = state.Added;
                        if (state.Added > 0 && !move.Restore())
                        {
                            InventoryManager current = player != null ? InventoryManager.For(player.transform) : null;
                            released = current != null ? current.RemoveItems(pickable.itemScriptableObject, state.Added) : state.Added;
                        }
                        ValueMoves.Resolve(state.Ticket, ReservationEnd.NotStored, released); // units that cannot come back from the bag do not come back to the ground
                        if (pickable != null)
                            pickable.Taken = false;
                    }
                    move.End();
                }
                catch (Exception inner)
                {
                    Debug.LogException(inner, player);
                }
            }
            pickedUp = false;
            return true;
        }
    }

    /// <summary>What a pickup has done so far (for the cleanup of an exception).</summary>
    private sealed class PickupState
    {
        public PickupTicket Ticket;
        public int Added;
        public bool CommitBegun;
    }

    private static bool PickUpReserved(InventoryManager inventoryManager, ItemPickable pickable, GameObject pickedItem, GameObject player, ValueMoves.Move move, PickupState state, out bool pickedUp)
    {
        pickedUp = false;
        ItemSO item = pickable.itemScriptableObject;
        int onGround = Mathf.Max(1, pickable.quantity);
        var durabilities = pickable.DurabilityList != null ? new List<int>(pickable.DurabilityList) : new List<int>();
        PickupTicket ticket = ValueMoves.Reserve("world:" + UnityVersionCompat.IdKey(pickable), onGround, player, onGround, units => ApplyTaken(pickable, pickedItem, player, onGround, units));
        state.Ticket = ticket;
        if (ticket != null && ticket.Amount < onGround)
        {
            ValueMoves.Resolve(ticket, ReservationEnd.NotStored); // part of it is held by another pickup: not now
            ticket = null;
        }
        if (ticket == null)
        {
            move.End();
            return true;
        }

        int remaining = inventoryManager.AddItem(item, onGround, durabilities);
        int taken = onGround - remaining;
        if (taken <= 0)
        {
            ValueMoves.Resolve(ticket, ReservationEnd.NotStored);
            move.End();
            Debug.Log("[Inventory] No room for this item.");
            return true;
        }
        state.Added = taken;
        if (taken < onGround)
            ValueMoves.Shrink(ticket, taken);
        else
            pickable.Taken = true; // it is going: nobody else can pick it up meanwhile

        state.CommitBegun = true;
        ValueMoveStatus status = ValueMoves.Commit(move, taken,
            release: () => ApplyTaken(pickable, pickedItem, player, onGround, ValueMoves.Resolve(ticket, ReservationEnd.Stored).RemoveFromWorld),
            revert: () =>
            {
                if (!ticket.IsHeld)
                    return; // the sweep decided this pickup already (the world side is consumed): the units stay in the bag and the next save stores them
                // The units leave the inventory again. Exactly: when nothing else changed since the commit, the picture taken before the pickup is put back (the very units that were added go, whatever their durability, and
                // nothing equipped is touched). Otherwise only these units are taken out by type (nothing else that changed meanwhile is rolled back).
                int released = taken;
                if (!move.Restore())
                {
                    InventoryManager current = player != null ? InventoryManager.For(player.transform) : null;
                    released = current != null ? current.RemoveItems(item, taken) : taken;
                    if (released < taken)
                        Debug.LogWarning($"[Inventory] {taken} x {item.Name} were taken back after a pickup that was not stored, but {taken - released} had been used already: they do not come back to the ground either.", player);
                }
                // units that were used cannot come back from the bag, so they must not come back to the world (else they would exist twice)
                PickupResolution undo = ValueMoves.Resolve(ticket, ReservationEnd.NotStored, released);
                if (pickable != null)
                    pickable.Taken = false; // it lies there again
                if (undo.RemoveFromWorld > 0)
                    ApplyTaken(pickable, pickedItem, player, onGround, undo.RemoveFromWorld);
            },
            unknowable: () => ApplyTaken(pickable, pickedItem, player, onGround, ValueMoves.Resolve(ticket, ReservationEnd.Unknowable).RemoveFromWorld));
        pickedUp = status != ValueMoveStatus.NotCommitted;
        if (!pickedUp)
            inventoryManager.ShowMessage("That could not be saved just now: it stays where it is.", InventoryFeedback.Kind.Info);
        return true;
    }

    /// <summary>The units that were taken leave the world: all of them (the item goes away) or part of them (what is left stays on the ground with its durabilities).</summary>
    private static void ApplyTaken(ItemPickable pickable, GameObject pickedItem, GameObject player, int onGround, int taken)
    {
        if (pickable == null || taken <= 0)
            return; // gone already (or nothing was taken)
        if (taken >= onGround)
        {
            pickable.Taken = true;
            WorldItems.Remove(pickedItem, player); // network-despawned for everyone in a session
            return;
        }
        int rest = onGround - taken;
        pickable.quantity = rest;
        // The inventory took durabilities from the end of the list: the first ones stay with the rest.
        if (pickable.DurabilityList != null && pickable.DurabilityList.Count > rest)
            pickable.DurabilityList.RemoveRange(rest, pickable.DurabilityList.Count - rest);
        WorldItems.QuantityChanged(pickable, player);
    }
}
