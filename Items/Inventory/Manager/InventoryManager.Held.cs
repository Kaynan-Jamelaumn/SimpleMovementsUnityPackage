using System.Collections.Generic;
using UnityEngine;

// What an inventory holds, for rules that change it as time passes (food spoiling in the bag and in the open chest's window):
// the stacks of the hotbar, the bag and the equipment, and of the chest window when a chest is open. Read-only lists of the
// live items - the caller may change the values they keep (the durability list), nothing else.
public partial class InventoryManager
{
    /// <summary>Where the player of this inventory stands (the weather at that spot decides how fast food spoils in the bag).</summary>
    public Vector3 HolderPosition => PlayerPosition;

    /// <summary>
    /// Adds every stack of the hotbar, the bag and the equipment to <paramref name="into"/> (the open chest's window is not
    /// among them: see <see cref="CollectOpenStorageStacks"/>). Where the rules run these are the truth; on a client's copy
    /// they only show what the server sent.
    /// </summary>
    public void CollectHeldStacks(List<InventoryItem> into)
    {
        if (into == null)
            return;
        GameObject[] hotbarSlots = HotbarSlots;
        if (hotbarSlots != null)
            for (int i = 0; i < hotbarSlots.Length; i++)
                AddHeld(into, At(hotbarSlots, i));
        GameObject[] bag = Slots;
        if (bag != null)
            for (int i = 0; i < bag.Length; i++)
                AddHeld(into, At(bag, i));
        IReadOnlyList<InventorySlot> equipment = EquipmentSlots;
        for (int k = 0; k < equipment.Count; k++)
            AddHeld(into, equipment[k]);
    }

    /// <summary>
    /// Adds the stacks of the chest window to <paramref name="into"/> while a chest is open here (its contents are these items,
    /// not the chest's list, until the window closes). False when no chest is open, or the window only shows a chest the server
    /// has open (a client).
    /// </summary>
    public bool CollectOpenStorageStacks(List<InventoryItem> into, out Storage storage)
    {
        storage = null;
        if (into == null || storageManager == null || !storageManager.IsStorageOpened || storageManager.Current == null)
            return false;
        storage = storageManager.Current;
        GameObject[] window = storageManager.SlotObjects;
        int n = Mathf.Min(storageManager.ViewSize, window.Length);
        for (int i = 0; i < n; i++)
            AddHeld(into, At(window, i));
        return true;
    }

    private static void AddHeld(List<InventoryItem> into, InventorySlot slot)
    {
        InventoryItem it = ItemIn(slot);
        if (it != null && it.itemScriptableObject != null)
            into.Add(it);
    }
}
