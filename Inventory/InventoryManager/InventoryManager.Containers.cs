using System.Collections.Generic;
using GameNet;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Bags and other containers in the inventory (see <see cref="ContainerSO"/>): packing a stack into a container and taking a stack
/// out, as one step each on the machine that decides (offline, or the server: a client asks with an inventory request and the
/// next snapshot shows the result), and the pointer: right-click a container to open its window, drop an item on a container or
/// on its window to pack it, click a stack in the window to take it out.
/// <list type="bullet">
/// <item>Both the container and the stack must be in the player's own slots (hotbar, bag, equipment): a container in an open chest
/// is looked into, never packed from there.</item>
/// <item>Nothing is lost or made twice: units leave the inventory only when the container took them. A stack packed into a bag
/// with room or weight left for part of it packs that part (the rest stays where it was); a stack taken out that finds no room
/// for all of it leaves the rest in the container. Each unit keeps its own value (a piece's freshness, a tool's uses).</item>
/// </list>
/// </summary>
public partial class InventoryManager
{
    [Header("Containers")]
    [SerializeField, Tooltip("The window of an open bag (created automatically when empty).")]
    private ContainerWindow containerWindow;

    /// <summary>The window of the open container (null until one is opened).</summary>
    public ContainerWindow ContainerWindow => containerWindow;

    // ------------------------------------------------------------------ asking (the pointer, scripts)
    /// <summary>
    /// Packs <paramref name="amount"/> units (0 = the whole stack) of <paramref name="stack"/> into the container <paramref name="box"/>.
    /// Offline and on the server it is done now; on a client the server is asked (its answer shows in the next snapshot, a refusal
    /// as a message). False when it was refused here.
    /// </summary>
    public bool RequestPutInContainer(InventoryItem stack, InventoryItem box, int amount = 0)
    {
        InventorySlot from = FindSlotHolding(stack != null ? stack.gameObject : null);
        InventorySlot to = FindSlotHolding(box != null ? box.gameObject : null);
        if (from == null || to == null)
            return false;
        int count = amount <= 0 ? stack.stackCurrent : Mathf.Min(amount, stack.stackCurrent);
        if (IsAuthoritative)
        {
            bool done = DoPut(from, stack, count, to, box, out string reason);
            if (!string.IsNullOrEmpty(reason)) ShowMessage(reason, done ? InventoryFeedback.Kind.Info : InventoryFeedback.Kind.Error);
            return done;
        }
        if (NetRole != InventoryNetRole.OwnerClient)
            return false;
        // the same rules here first: a refusal is shown at once, without asking
        string why = WhyNotPut(from, stack, count, to, box);
        if (why != null)
        {
            if (why.Length > 0) ShowMessage(why);
            return false;
        }
        return SendRequest(new InventoryRequest
        {
            kind = (byte)InventoryRequestKind.PutInContainer,
            from = SlotRefOf(from),
            to = SlotRefOf(to),
            itemId = ItemDatabase.Id(stack.itemScriptableObject),
            amount = count,
            quickIndex = -1,
        });
    }

    /// <summary>
    /// Takes the stack at <paramref name="index"/> out of the container <paramref name="box"/> into the inventory (what finds no room
    /// stays in it). Offline and on the server it is done now; on a client the server is asked. False when it was refused here.
    /// </summary>
    public bool RequestTakeFromContainer(InventoryItem box, int index)
    {
        InventorySlot at = FindSlotHolding(box != null ? box.gameObject : null);
        if (at == null || !(box.itemScriptableObject is ContainerSO bag) || !bag.IsPacked || index < 0 || index >= bag.Contents.Entries.Count)
            return false;
        string expected = bag.Contents.Entries[index].ItemId;
        if (IsAuthoritative)
        {
            if (DoTake(at, box, index, expected, out string reason))
            {
                if (!string.IsNullOrEmpty(reason)) ShowMessage(reason, InventoryFeedback.Kind.Info);
                return true;
            }
            if (!string.IsNullOrEmpty(reason)) ShowMessage(reason);
            return false;
        }
        if (NetRole != InventoryNetRole.OwnerClient)
            return false;
        if (SlotRefOf(at).Area == InventoryArea.Storage)
        {
            ShowMessage("Take it out of the chest first.");
            return false;
        }
        return SendRequest(new InventoryRequest
        {
            kind = (byte)InventoryRequestKind.TakeFromContainer,
            from = SlotRefOf(at),
            to = InventorySlotRef.None,
            itemId = expected,
            amount = index,
            quickIndex = -1,
        });
    }

    /// <summary>Opens the window of the container <paramref name="box"/> (a container in an open chest is only looked into).</summary>
    public bool OpenContainer(InventoryItem box)
    {
        if (box == null || !(box.itemScriptableObject is ContainerSO))
            return false;
        InventorySlot at = FindSlotHolding(box.gameObject);
        InventorySlot inStorage = at == null ? FindStorageSlotHolding(box.gameObject) : null;
        if (at == null && inStorage == null)
            return false;
        EnsureItemPanels();
        if (containerWindow == null)
        {
            Transform parent = inventoryParent != null && inventoryParent.transform.parent != null ? inventoryParent.transform.parent : (inventoryParent != null ? inventoryParent.transform : null);
            if (parent == null)
                return false;
            containerWindow = ContainerWindow.Create(parent);
        }
        containerWindow.Open(this, box, inStorage != null, PointerScreenPosition());
        return true;
    }

    // Where the pointer is on the screen (the window opens next to it); the screen's corner when there is no mouse.
    private static Vector2 PointerScreenPosition()
    {
        UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
        return mouse != null ? mouse.position.ReadValue() : Vector2.zero;
    }

    private InventorySlot FindStorageSlotHolding(GameObject itemObject)
    {
        if (itemObject == null || storageManager == null || !storageManager.IsStorageOpened || storageManager.SlotObjects == null)
            return null;
        foreach (GameObject go in storageManager.SlotObjects)
            if (go != null && go.TryGetComponent(out InventorySlot s) && s.heldItem == itemObject)
                return s;
        return null;
    }

    // ------------------------------------------------------------------ the pointer
    /// <summary>
    /// The dragged item was released on a container in the player's slots, or on an open container's window: it goes back to its
    /// slot and is packed from there. False when the drop is not onto a container (the usual drop handles it).
    /// </summary>
    private bool TryDropIntoContainer(PointerEventData eventData)
    {
        if (eventData == null || dragHandler == null)
            return false;
        GameObject dragged = dragHandler.DraggedObject;
        InventoryItem draggedItem = dragged != null ? dragged.GetComponent<InventoryItem>() : null;
        if (draggedItem == null || draggedItem.itemScriptableObject == null)
            return false;
        InventoryItem box = null;
        if (containerWindow != null && containerWindow.IsOpen && !containerWindow.ReadOnly && containerWindow.ContainsScreenPoint(eventData.position))
        {
            box = containerWindow.Container;
        }
        else
        {
            InventorySlot slot = FindSlotUnderPointer(eventData);
            InventoryItem under = slot != null && slot.heldItem != null ? slot.heldItem.GetComponent<InventoryItem>() : null;
            if (under != null && under != draggedItem && under.itemScriptableObject is ContainerSO && slot.gameObject != dragHandler.LastItemSlotObject
                && FindSlotHolding(under.gameObject) != null)
                box = under;
        }
        if (box == null || box == draggedItem)
            return false;
        // a stack from an open chest is moved by the usual drop (into the player's slots first)
        GameObject lastSlot = dragHandler.LastItemSlotObject;
        InventorySlot from = lastSlot != null ? lastSlot.GetComponent<InventorySlot>() : null;
        if (from == null || IsStorageSlot(from))
            return false;
        ReturnDragged(dragged, lastSlot);
        RefreshHand(true);
        RequestPutInContainer(draggedItem, box, 0);
        return true;
    }

    private bool IsStorageSlot(InventorySlot slot)
    {
        if (slot == null || storageManager == null || storageManager.SlotObjects == null)
            return false;
        foreach (GameObject go in storageManager.SlotObjects)
            if (go != null && go == slot.gameObject)
                return true;
        return false;
    }

    // ------------------------------------------------------------------ the server repeating a client's request
    private bool ApplyPutRequest(in InventoryRequest r, out string reason)
    {
        reason = "";
        if (r.from.Area == InventoryArea.Storage || r.to.Area == InventoryArea.Storage)
        {
            reason = "Take it out of the chest first.";
            return false;
        }
        InventorySlot from = SlotAt(r.from);
        InventoryItem stack = ItemIn(from);
        if (!HasId(stack, r.itemId))
            return false; // stale: the next snapshot shows the truth
        InventorySlot to = SlotAt(r.to);
        InventoryItem box = ItemIn(to);
        if (box == null || box == stack)
            return false;
        int count = r.amount <= 0 ? stack.stackCurrent : r.amount;
        if (count > stack.stackCurrent)
            return false;
        if (!DoPut(from, stack, count, to, box, out reason))
            return false;
        if (!string.IsNullOrEmpty(reason))
        {
            ShowMessage(reason, InventoryFeedback.Kind.Info); // only part of it fitted: the owner sees it through the network layer's message
            reason = "";
        }
        return true;
    }

    private bool ApplyTakeRequest(in InventoryRequest r, out string reason)
    {
        reason = "";
        if (r.from.Area == InventoryArea.Storage)
        {
            reason = "Take it out of the chest first.";
            return false;
        }
        InventorySlot at = SlotAt(r.from);
        InventoryItem box = ItemIn(at);
        if (box == null)
            return false;
        if (!DoTake(at, box, r.amount, r.itemId, out reason))
            return false;
        if (!string.IsNullOrEmpty(reason))
        {
            ShowMessage(reason, InventoryFeedback.Kind.Info); // the owner sees it through the network layer's message
        }
        return true;
    }

    // ------------------------------------------------------------------ the steps themselves (offline, the server)
    /// <summary>Why the stack cannot be packed (null when it can; "" for a refusal that needs no message).</summary>
    private string WhyNotPut(InventorySlot from, InventoryItem stack, int count, InventorySlot to, InventoryItem box)
    {
        if (stack == null || box == null || stack == box || from == null || to == null || stack.itemScriptableObject == null)
            return "";
        if (!(box.itemScriptableObject is ContainerSO bag))
            return "";
        if (IsStorageSlot(from) || IsStorageSlot(to))
            return "Take it out of the chest first.";
        if (box.stackCurrent != 1)
            return "Take one container off the stack first.";
        if (count < 1 || count > stack.stackCurrent)
            return "";
        if (stack.loadedRounds > 0)
            return "Unload it first.";
        string id = ItemDatabase.Id(stack.itemScriptableObject);
        if (string.IsNullOrEmpty(id) || id.Length > ContainerLimits.MaxIdLength)
            return $"{stack.itemScriptableObject.Name} cannot be packed (it has no item id: build the Item Database).";
        return ContainerPacking.WhyNotAccepted(bag.Rules, ContainerItems.Facts(stack.itemScriptableObject, count), "the " + bag.Name);
    }

    private bool DoPut(InventorySlot from, InventoryItem stack, int count, InventorySlot to, InventoryItem box, out string reason)
    {
        reason = WhyNotPut(from, stack, count, to, box);
        if (reason != null)
            return false;
        reason = "";
        var bag = (ContainerSO)box.itemScriptableObject;
        ItemSO item = stack.itemScriptableObject;
        ContainerContents now = ContainerItems.AgedNow(bag) ?? new ContainerContents();
        // As many units as fit; their own values (uses left, a piece's freshness, a brew's strength) are read before they leave the stack.
        ContainerChange change = ContainerPacking.PutMost(now, bag.Rules, ContainerItems.Facts(item, count), n => TradeExchange.UnitDurabilities(stack, n),
                                                          "the " + bag.Name);
        if (!change.Ok)
        {
            reason = change.Reason;
            return false;
        }
        int placed = change.Placed;
        ContainerSO packed = ContainerItems.Make(bag.EmptyItem, change.Contents);
        if (packed == null)
        {
            reason = $"The {bag.Name} has no item id: build the Item Database.";
            return false;
        }
        List<int> values = TradeExchange.UnitDurabilities(stack, placed);
        int removed = ConsumeItem(stack, placed);
        if (removed != placed)
        {
            // never expected (checked above): what left the stack is not lost - it goes back
            Debug.LogError($"[Containers] {item.Name}: {removed} of {placed} units left the stack; they are given back.", this);
            if (removed > 0)
                AddItem(item, removed, TradeExchange.Last(values, removed));
            return false;
        }
        ReplaceContainer(box, packed);
        if (placed < count)
            reason = $"Only {placed} of {count} fitted in the {bag.Name}.";
        return true;
    }

    private bool DoTake(InventorySlot at, InventoryItem box, int index, string expectedId, out string reason)
    {
        reason = "";
        if (at == null || box == null || !(box.itemScriptableObject is ContainerSO bag))
            return false;
        if (IsStorageSlot(at))
        {
            reason = "Take it out of the chest first.";
            return false;
        }
        if (!bag.IsPacked)
            return false;
        ContainerContents now = ContainerItems.AgedNow(bag);
        if (now == null || index < 0 || index >= now.Entries.Count || !string.IsNullOrEmpty(expectedId) && now.Entries[index].ItemId != expectedId)
        {
            reason = "That is no longer in it.";
            return false;
        }
        ItemSO item = ItemDatabase.Item(now.Entries[index].ItemId);
        if (item == null)
        {
            reason = "That item is not known here (it is kept in the container).";
            return false;
        }
        if (string.IsNullOrEmpty(ItemDatabase.Id(bag.EmptyItem)))
        {
            // the container must be remade after the units leave it: checked before any of them do
            reason = $"The {bag.Name} has no item id: build the Item Database.";
            return false;
        }
        ContainerChange taken = ContainerPacking.Take(now, index);
        if (!taken.Ok)
        {
            reason = taken.Reason;
            return false;
        }
        // The container without the stack, made before any unit moves (a refusal here moves nothing).
        ContainerSO whole = ContainerItems.Make(bag.EmptyItem, taken.Contents);
        if (whole == null)
        {
            reason = $"The {bag.Name} has no item id: build the Item Database.";
            return false;
        }
        int left = AddItem(item, taken.Taken.Count, taken.Taken.Values);
        if (left >= taken.Taken.Count)
        {
            reason = "No room in the inventory.";
            return false;
        }
        ContainerSO next = left == 0 ? whole : ContainerItems.Make(bag.EmptyItem, ContainerPacking.PutBack(taken.Contents, index, taken.Taken, left));
        if (next == null)
        {
            // never expected (the same container id made 'whole'). The units placed stay placed and the container never holds them
            // too: only the ones that found no room would be lost, and it is reported.
            Debug.LogError($"[Containers] The {bag.Name} could not be remade: {left} {item.Name} that found no room were lost.", this);
            next = whole;
        }
        ReplaceContainer(box, next);
        if (left > 0)
            reason = $"Not everything fitted: {left} {item.Name} stay in the {bag.Name}.";
        return true;
    }

    /// <summary>The container in a slot becomes <paramref name="next"/> (the same container with other contents): weight and picture follow.</summary>
    private void ReplaceContainer(InventoryItem box, ContainerSO next)
    {
        ItemSO old = box.itemScriptableObject;
        if (old == next)
            return;
        float delta = (next.Weight - (old != null ? old.Weight : 0f)) * box.stackCurrent;
        box.itemScriptableObject = next;
        box.UpdateTotalWeight();
        box.RefreshUI();
        if (delta != 0f)
            InventoryUtils.UpdatePlayerWeight(player, delta);
        NotifyInventoryChanged();
    }
}
