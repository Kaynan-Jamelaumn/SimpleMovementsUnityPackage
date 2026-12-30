using System;
using System.Collections.Generic;
using GameNet;
using GameNet.Persistence;
using UnityEngine;

/// <summary>
/// Items that leave a character's inventory for the ground (a drop, a death, a lost limb) when the character is kept in the database: EFFECT AFTER ACK (DESIGN2 3.5). The items are removed from the inventory in
/// memory first (they are in ESCROW), the character is stored in ONE commit, and only when that is acknowledged are the world items created; a commit that certainly is not stored puts the inventory back,
/// one whose answer is missing waits (the session layer decides it later, exactly once), and one that can never be known creates nothing (a loss, never a duplicate). Without persistence, or for a character that
/// is not played from the database, <see cref="Begin"/> returns null and the caller does what it always did.
/// <para>A <b>forced</b> batch (death) is never refused: when the character is not settled (or the commit is not stored) the loss STANDS and nothing is created on the ground - the penalty cannot be dodged
/// by a busy database, and nothing can be duplicated. Every such loss is logged with the item and the place so an operator can compensate.</para>
/// </summary>
public sealed class GroundDropBatch
{
    private struct Entry
    {
        public ItemSO Item;
        public int Quantity;
        public List<int> Durabilities;
        /// <summary>Uses left of the unit in use and the rounds loaded: kept so that a drop that is not stored gives the item back as it was (not as a new one).</summary>
        public float Durability;
        public int LoadedRounds;
        public Vector3 At;
        public Action<GameObject> Spawned;
    }

    private readonly GameObject player;
    private readonly ValueMoves.Move move; // null: a forced batch that could not be committed
    private readonly bool forced;
    private readonly string why;
    private readonly List<Entry> entries = new List<Entry>();
    private long total;
    private bool committed;

    private GroundDropBatch(GameObject player, ValueMoves.Move move, bool forced, string why)
    {
        this.player = player;
        this.move = move;
        this.forced = forced;
        this.why = why;
    }

    /// <summary>How many items (stacks) were staged.</summary>
    public int Count => entries.Count;

    /// <summary>
    /// Starts a batch for <paramref name="player"/>. Null with <paramref name="refusal"/> null: nothing to commit (persistence off or not a database character): drop as before. Null with a refusal: not now, tell
    /// the player (never for a <paramref name="forced"/> batch). <paramref name="key"/> names the move so the same one cannot start twice while it is pending.
    /// </summary>
    public static GroundDropBatch Begin(GameObject player, string key, bool forced, out string refusal)
    {
        refusal = null;
        if (!ValueMoves.Active)
            return null;
        ValueMoves.Move move = ValueMoves.Begin(player, key, false, out string why, budgeted: !forced); // a forced batch (death) is never held back by the budget
        if (move != null)
            return new GroundDropBatch(player, move, forced, null);
        if (why == null)
            return null;
        if (!forced)
        {
            refusal = why;
            return null;
        }
        return new GroundDropBatch(player, null, true, why);
    }

    /// <summary>
    /// Takes <paramref name="item"/> out of the inventory in memory (its weight, its slot, the item object) and stages its world item at <paramref name="at"/>. False when it cannot be dropped (no model / no item).
    /// <paramref name="spawned"/> is called with the world item once it exists (after the acknowledgement).
    /// </summary>
    public bool Add(InventoryItem item, InventorySlot slot, Vector3 at, Action<GameObject> spawned = null)
    {
        if (committed || item == null || item.itemScriptableObject == null || item.itemScriptableObject.Prefab == null || !GameNet.NetSpawn.ShouldSpawnHere)
            return false;
        ItemSO so = item.itemScriptableObject;
        var e = new Entry
        {
            Item = so,
            Quantity = item.stackCurrent,
            Durabilities = item.DurabilityList != null ? new List<int>(item.DurabilityList) : new List<int>(),
            Durability = item.durability,
            LoadedRounds = item.loadedRounds,
            At = at,
            Spawned = spawned,
        };
        InventoryUtils.UpdatePlayerWeight(player, -so.Weight * item.stackCurrent);
        if (slot != null && slot.heldItem == item.gameObject)
            slot.heldItem = null;
        UnityEngine.Object.Destroy(item.gameObject);
        entries.Add(e);
        total += e.Quantity;
        return true;
    }

    /// <summary>
    /// Stores the character and creates the staged world items after the acknowledgement (see the class remarks). Call once, after every <see cref="Add"/>. Returns how the commit ended (Committed for a forced
    /// batch that could not be committed: its loss stands).
    /// </summary>
    public ValueMoveStatus Commit()
    {
        if (committed)
            return ValueMoveStatus.Committed;
        committed = true;
        if (entries.Count == 0)
        {
            if (move != null)
                move.End(); // nothing left the inventory: the move ends without a commit
            return ValueMoveStatus.Committed;
        }
        if (move == null)
        {
            LogLost("the character was not settled (" + why + ")");
            return ValueMoveStatus.Committed;
        }
        var staged = new List<Entry>(entries);
        GameObject owner = player;
        return ValueMoves.Commit(move, total,
            release: () => SpawnAll(staged, owner),
            revert: () =>
            {
                if (forced)
                    LogLost("the commit was not stored");
                else
                    PutBack(staged, owner);
            });
    }

    /// <summary>
    /// The commit is not stored: each staged item goes back into the inventory (only these items: nothing else that changed meanwhile is rolled back). When one no longer fits, the whole inventory goes back to the
    /// picture taken before the move.
    /// </summary>
    private void PutBack(List<Entry> staged, GameObject owner)
    {
        InventoryManager inventory = owner != null ? InventoryManager.For(owner.transform) : null;
        if (inventory == null)
            return; // the player left: the record is as last stored and still holds the items
        foreach (Entry e in staged)
        {
            int left;
            try
            {
                // as it was kept: the unit in use with its uses left, the rounds loaded, each unit's own state
                left = e.Item != null ? inventory.AddKeptStack(e.Item, e.Quantity, e.Durabilities, e.Durability, e.LoadedRounds, out List<int> _, out bool _) : 0;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                left = 1;
            }
            if (left > 0)
            {
                // the bag filled up while the answer was missing: the picture taken BEFORE the drag (it holds the dropped stack) goes back, when nothing else changed since
                if (!move.Restore())
                    Debug.LogError($"[Inventory] A drop that was not stored could not be put back ({e.Item?.Name} x{e.Quantity}): the inventory changed since and no older picture may be restored (it would duplicate items). Compensate the player.", owner);
                return;
            }
        }
    }

    private void LogLost(string reason)
    {
        foreach (Entry e in entries)
            Debug.LogWarning($"[Inventory] A forced drop was not placed on the ground: {(e.Item != null ? e.Item.Name : "?")} x{e.Quantity} at {e.At} ({reason}). The loss stands; nothing was duplicated.", player);
    }

    private static void SpawnAll(List<Entry> staged, GameObject owner)
    {
        GameObject source = owner != null ? owner : null;
        foreach (Entry e in staged)
        {
            // every entry on its own: one that fails (a prefab, a callback) must not stop the entries behind it, whose removal is stored already
            GameObject go = null;
            try
            {
                go = e.Item != null ? ItemHandler.SpawnWorldItem(e.Item, e.Quantity, e.Durabilities, e.At, source) : null;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
            if (go == null)
            {
                Debug.LogError($"[Inventory] A dropped item could not be created after its removal was stored: {(e.Item != null ? ItemDatabase.Id(e.Item) : "?")} x{e.Quantity} at {e.At}. It is lost (never duplicated): compensate the player.");
                continue;
            }
            try
            {
                e.Spawned?.Invoke(go);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }
    }
}
