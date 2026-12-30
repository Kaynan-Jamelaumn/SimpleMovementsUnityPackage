using System.Collections.Generic;
using GameNet;
using UnityEngine;

// The server's side of keeping a character's inventory between sessions: taking everything out, and putting a saved inventory back
// into the exact slots it was saved from (hotbar, bag - or the grid's cells -, equipment), with every stack's uses and rounds.
// Used by the persistence layer when a character is loaded; the rules (slot types, grid fit, weight, equipment effects) are the
// inventory's own.
public partial class InventoryManager
{
    /// <summary>The slots are built and the item prefab is known: a saved inventory can be put back (server side).</summary>
    public bool IsReadyForRestore => IsAuthoritative && SlotsReady && itemPrefab != null;

    /// <summary>
    /// Server: removes every item of the hotbar, the bag and the equipment slots (they are destroyed, not dropped) and takes their weight
    /// off the player. Call it, wait a frame, then <see cref="RestoreFromSnapshot"/>.
    /// </summary>
    public void ClearAllForRestore()
    {
        if (!IsAuthoritative)
            return;
        float weight = 0f;
        GameObject[] storage = StorageSlots;
        if (storage != null)
            foreach (GameObject go in storage)
                weight += ClearSlotForRestore(go != null ? go.GetComponent<InventorySlot>() : null);
        IReadOnlyList<InventorySlot> equipment = EquipmentSlots;
        for (int i = 0; i < equipment.Count; i++)
            weight += ClearSlotForRestore(equipment[i]);
        if (weight > 0f)
            InventoryUtils.UpdatePlayerWeight(player, -weight);
        NotifyInventoryChanged();
    }

    private static float ClearSlotForRestore(InventorySlot slot)
    {
        if (slot == null || slot.heldItem == null)
            return 0f;
        InventoryItem it = slot.heldItem.GetComponent<InventoryItem>();
        float weight = it != null && it.itemScriptableObject != null ? it.itemScriptableObject.Weight * it.stackCurrent : 0f;
        Destroy(slot.heldItem);
        slot.heldItem = null;
        return weight;
    }

    /// <summary>
    /// Server: puts the stacks of <paramref name="saved"/> into the slots they were saved from. A stack whose slot is taken or no longer
    /// fits it (another layout) goes into any free place; a stack whose item is unknown, or that has no room at all, is added to
    /// <paramref name="notPlaced"/> (kept, never dropped). Returns how many items were put back.
    /// </summary>
    public int RestoreFromSnapshot(InventorySnapshot saved, List<InventoryStackData> notPlaced)
    {
        if (!IsAuthoritative || saved == null || itemPrefab == null)
            return 0;
        int restored = 0;
        float weight = 0f;
        InventoryStackData[] stacks = saved.stacks ?? new InventoryStackData[0];
        var elsewhere = new List<InventoryStackData>();

        // 1) every stack in its own slot
        foreach (InventoryStackData s in stacks)
        {
            ItemSO item = ItemDatabase.Item(s.itemId);
            if (item == null)
            {
                if (notPlaced != null)
                    notPlaced.Add(s);
                continue;
            }
            int count = Mathf.Max(1, s.count);
            InventorySlot slot = SlotAt(s.Slot);
            InventoryItem created = null;
            if (slot != null && slot.heldItem == null && SlotTypeHelper.CanPlace(item, slot.SlotType))
            {
                // CreateStack takes its units from the end of the list it is given: handed over reversed, they keep their order
                var pool = s.durabilities != null ? new List<int>(s.durabilities) : new List<int>();
                pool.Reverse();
                created = CreateStack(slot, item, count, pool, s.rotated);
            }
            if (created == null)
            {
                elsewhere.Add(s);
                continue;
            }
            if (s.durability > 0f)
                created.durability = s.durability;
            created.loadedRounds = s.loadedRounds;
            created.RefreshUI();
            weight += item.Weight * count;
            restored += count;
        }
        if (weight > 0f)
            InventoryUtils.UpdatePlayerWeight(player, weight);

        // 2) the rest wherever there is room (the grid where it fits, else a free slot)
        foreach (InventoryStackData s in elsewhere)
        {
            ItemSO item = ItemDatabase.Item(s.itemId);
            int count = Mathf.Max(1, s.count);
            int left = AddKeptStack(item, count, s.durabilities, s.durability, s.loadedRounds, out List<int> leftUses, out bool _);
            restored += count - left;
            if (left > 0 && notPlaced != null)
            {
                InventoryStackData rest = s;
                rest.count = left;
                rest.durabilities = leftUses != null && leftUses.Count > 0 ? leftUses.ToArray() : null;
                notPlaced.Add(rest);
            }
        }

        // 3) the quick slots and the hand
        if (quickSlotBar != null && saved.quickSlots != null)
        {
            int n = Mathf.Min(quickSlotBar.SlotCount, saved.quickSlots.Length);
            for (int i = 0; i < n; i++)
            {
                string id = saved.quickSlots[i];
                if (string.IsNullOrEmpty(id))
                {
                    quickSlotBar.Clear(i);
                    continue;
                }
                ItemSO q = ItemDatabase.Item(id);
                if (q != null)
                    quickSlotBar.Assign(i, q);
            }
        }
        GameObject[] hotbarSlots = HotbarSlots;
        if (hotbarSlots != null && saved.selectedHotbar < hotbarSlots.Length)
            SelectHotbarSlot(saved.selectedHotbar);
        NotifyInventoryChanged();
        return restored;
    }
}
