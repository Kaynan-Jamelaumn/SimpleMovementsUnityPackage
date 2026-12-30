using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The storage window (a chest's slots next to the inventory). Opening a <see cref="Storage"/> fills the window's slots
/// from the storage's items; closing saves the slots back into that storage. A network client opens a VIEW instead
/// (<see cref="OpenView"/>): the window with the server's slot count, filled by the server's snapshot, and closing it
/// saves nothing (the server's copy of the storage is the one that changes).
/// </summary>
public class StorageManager
{
    private GameObject storageParent;
    private GameObject itemPrefab;
    private Storage lastStorage;
    private bool isStorageOpened;
    private GameObject[] slotObjects;

    public bool IsStorageOpened => isStorageOpened;

    /// <summary>The storage shown in the window (null: none, or a view of a storage open on the server).</summary>
    public Storage Current => lastStorage;

    /// <summary>Slots shown in the window while it is open.</summary>
    public int ViewSize { get; private set; }

    public StorageManager(GameObject storageParent, GameObject itemPrefab)
    {
        this.storageParent = storageParent;
        this.itemPrefab = itemPrefab;
    }

    /// <summary>Every slot object of the window (shown or not), in order; empty when the window has no slots.</summary>
    public GameObject[] SlotObjects
    {
        get
        {
            Transform parent = SlotsParent;
            int n = parent != null ? parent.childCount : 0;
            if (slotObjects == null || slotObjects.Length != n)
                slotObjects = new GameObject[n];
            for (int i = 0; i < n; i++)
                slotObjects[i] = parent.GetChild(i).gameObject;
            return slotObjects;
        }
    }

    private Transform SlotsParent => storageParent != null && storageParent.transform.childCount > 1 ? storageParent.transform.GetChild(1) : null;

    public void OpenStorage(Storage storage)
    {
        if (storage == null)
            return;
        if (isStorageOpened)
            CloseCurrentStorage(); // the storage shown before is saved first (it used to be overwritten by the next one)
        lastStorage = storage;
        isStorageOpened = true;
        ConfigureStorageUI(storage.size);
        PopulateStorageItems(storage);
    }

    /// <summary>
    /// Opens the window with <paramref name="size"/> slots and no storage behind it: a network client showing a storage
    /// open on the server (the items arrive with the server's snapshot).
    /// </summary>
    public void OpenView(int size)
    {
        if (isStorageOpened && lastStorage != null)
            CloseCurrentStorage();
        lastStorage = null;
        isStorageOpened = true;
        ConfigureStorageUI(size);
    }

    /// <summary>Closes a view opened with <see cref="OpenView"/>: its items are only removed from the window.</summary>
    public void CloseView()
    {
        if (lastStorage != null)
        {
            CloseCurrentStorage();
            return;
        }
        ClearExistingStorageItems();
        isStorageOpened = false;
        ViewSize = 0;
    }

    /// <summary>
    /// Closes the window, saving its slots into the storage that is shown (whatever <paramref name="storage"/> is: saving
    /// one storage's window into another one duplicated items).
    /// </summary>
    public void CloseStorage(Storage storage)
    {
        if (lastStorage != null)
            SaveStorageItems(lastStorage);
        else if (isStorageOpened)
            ClearExistingStorageItems(); // a view: nothing to save
        lastStorage = null;
        isStorageOpened = false;
        ViewSize = 0;
    }

    public void CloseCurrentStorage()
    {
        if (lastStorage != null) CloseStorage(lastStorage);
        else if (isStorageOpened) CloseView();
        isStorageOpened = false;
    }

    /// <summary>Most slots the window grows to (a storage bigger than that shows its first slots only).</summary>
    public const int MaxSlots = 256;

    // The window's layout as it was made, kept the first time it is set up: every opening sizes the slot grid and its
    // background from it, for the slots that storage has.
    private bool layoutKept;
    private Vector2 slotsPos0, slotsSize0, bgPos0, bgSize0;
    private Vector3 bgScale0 = Vector3.one;
    private int columns0;

    private void ConfigureStorageUI(int size)
    {
        ViewSize = Mathf.Max(0, size);
        EnsureSlots(ViewSize);
        SetupStorageSlots(ViewSize);
        LayoutStorageWindow(ViewSize);
    }

    // A storage with more slots than the window was made with gets more slots (copies of an empty one). Before, the
    // slots past the window's last one were never shown, and closing the window dropped what was in them.
    private void EnsureSlots(int size)
    {
        Transform slotsParent = SlotsParent;
        if (slotsParent == null || slotsParent.childCount == 0)
            return;
        int want = Mathf.Min(size, MaxSlots);
        if (slotsParent.childCount >= want)
            return;
        Transform template = slotsParent.GetChild(0);
        for (int i = 0; i < slotsParent.childCount; i++)
        {
            var s = slotsParent.GetChild(i).GetComponent<InventorySlot>();
            if (s != null && s.heldItem == null)
            {
                template = s.transform;
                break;
            }
        }
        // copied while the template is inactive, so nothing in the copy wakes up before what it held is taken out
        bool wasActive = template.gameObject.activeSelf;
        template.gameObject.SetActive(false);
        try
        {
            for (int i = slotsParent.childCount; i < want; i++)
            {
                GameObject copy = Object.Instantiate(template.gameObject, slotsParent, false);
                copy.name = "StorageSlot_" + i;
                var slot = copy.GetComponent<InventorySlot>();
                if (slot != null)
                    slot.heldItem = null;
                foreach (InventoryItem held in copy.GetComponentsInChildren<InventoryItem>(true))
                {
                    if (held == null || held.gameObject == copy)
                        continue;
                    held.transform.SetParent(null, false);
                    Object.Destroy(held.gameObject);
                }
            }
        }
        finally
        {
            template.gameObject.SetActive(wasActive);
        }
    }

    private void SetupStorageSlots(int size)
    {
        Transform slotsParent = SlotsParent;
        if (slotsParent == null)
            return;

        // Deactivate all slots
        for (int i = 0; i < slotsParent.childCount; i++)
            slotsParent.GetChild(i).gameObject.SetActive(false);

        // Activate required slots
        for (int i = 0; i < size && i < slotsParent.childCount; i++)
            slotsParent.GetChild(i).gameObject.SetActive(true);
    }

    // Sizes the slot grid to the rows the storage fills and the background (child 0) with it, both keeping the top-left
    // corner where the window was made. Before, the background was scaled and moved by fixed numbers (4 columns, a
    // window at -615, 130) while the grid kept its size and centred its slots, so for any storage that was not 16 slots
    // the slots sat outside the background.
    private void LayoutStorageWindow(int size)
    {
        if (storageParent == null || storageParent.transform.childCount == 0)
            return;
        var bg = storageParent.transform.GetChild(0) as RectTransform;
        var slots = SlotsParent as RectTransform;
        GridLayoutGroup grid = slots != null ? slots.GetComponent<GridLayoutGroup>() : null;
        if (!layoutKept)
        {
            layoutKept = true;
            if (bg != null)
            {
                bgPos0 = bg.anchoredPosition;
                bgSize0 = bg.rect.size;
                bgScale0 = bg.localScale;
            }
            if (slots != null)
            {
                slotsPos0 = slots.anchoredPosition;
                slotsSize0 = slots.rect.size;
            }
            columns0 = grid != null ? grid.constraintCount : 0;
        }

        // back to the window as it was made
        if (bg != null)
        {
            bg.localScale = bgScale0;
            Place(bg, bgPos0, bgSize0, Vector2.zero);
        }
        if (slots == null || grid == null || grid.constraint == GridLayoutGroup.Constraint.FixedRowCount)
            return; // a layout of the user's own: kept as it was made
        Place(slots, slotsPos0, slotsSize0, Vector2.zero);
        bool fixedColumns = grid.constraint == GridLayoutGroup.Constraint.FixedColumnCount;
        if (fixedColumns)
            grid.constraintCount = Mathf.Max(1, columns0);

        Vector2 cell = grid.cellSize, gap = grid.spacing;
        int shown = Mathf.Min(size, slots.childCount);
        int columns = fixedColumns
            ? Mathf.Max(1, columns0)
            : Mathf.Max(1, Mathf.FloorToInt((slotsSize0.x - grid.padding.horizontal + gap.x) / Mathf.Max(1f, cell.x + gap.x)));
        int rows = Mathf.Max(1, Mathf.CeilToInt(shown / (float)columns));

        // more rows than fit between the window's top and the bottom of the screen: more columns instead
        float room = RoomBelowTop(slots);
        if (fixedColumns && room > 0f)
        {
            int fit = Mathf.Max(1, Mathf.FloorToInt((room - grid.padding.vertical + gap.y) / Mathf.Max(1f, cell.y + gap.y)));
            if (rows > fit)
            {
                columns = Mathf.Max(columns, Mathf.CeilToInt(shown / (float)fit));
                rows = Mathf.Max(1, Mathf.CeilToInt(shown / (float)columns));
                grid.constraintCount = columns;
            }
        }

        float width = Mathf.Max(slotsSize0.x, grid.padding.horizontal + columns * cell.x + (columns - 1) * gap.x);
        float height = grid.padding.vertical + rows * cell.y + (rows - 1) * gap.y;
        Vector2 grow = new Vector2(width - slotsSize0.x, height - slotsSize0.y);
        Place(slots, slotsPos0, slotsSize0, grow);
        if (bg != null)
            Place(bg, bgPos0, bgSize0, grow, bgScale0);
    }

    // Sets a rect to its made size plus grow (in its parent's units), keeping its top-left corner where it was made.
    private static void Place(RectTransform rt, Vector2 pos0, Vector2 size0, Vector2 grow, Vector3 scale = default)
    {
        float sx = scale == default || Mathf.Approximately(scale.x, 0f) ? 1f : Mathf.Abs(scale.x);
        float sy = scale == default || Mathf.Approximately(scale.y, 0f) ? 1f : Mathf.Abs(scale.y);
        rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(0f, size0.x + grow.x / sx));
        rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(0f, size0.y + grow.y / sy));
        rt.anchoredPosition = pos0 + new Vector2(grow.x * rt.pivot.x, -grow.y * (1f - rt.pivot.y));
    }

    // Room from the slots' top edge down to the bottom of the screen, in the slots' parent's units (0: not known).
    private static float RoomBelowTop(RectTransform slots)
    {
        Canvas canvas = slots.GetComponentInParent<Canvas>(true);
        var area = canvas != null ? canvas.rootCanvas.transform as RectTransform : null;
        Transform parent = slots.parent;
        if (area == null || parent == null || area.rect.height < 1f)
            return 0f;
        var corners = new Vector3[4];
        area.GetWorldCorners(corners);
        float bottom = parent.InverseTransformPoint(corners[0]).y;
        slots.GetWorldCorners(corners);
        float top = parent.InverseTransformPoint(corners[1]).y;
        return top - bottom - 12f;
    }

    private void PopulateStorageItems(Storage storage)
    {
        ClearExistingStorageItems();

        for (int i = 0; i < storage.items.Count; i++)
        {
            var storageItem = storage.items[i];
            if (storageItem?.itemScriptableObject != null)
                CreateStorageItem(storageItem, i);
        }
    }

    private void ClearExistingStorageItems()
    {
        // Items live inside the storage slots (child 1 of the storage panel).
        Transform slotsParent = SlotsParent;
        if (slotsParent == null)
            return;
        for (int i = 0; i < slotsParent.childCount; i++)
        {
            var slot = slotsParent.GetChild(i).GetComponent<InventorySlot>();
            if (slot != null && slot.heldItem != null)
            {
                Object.Destroy(slot.heldItem);
                slot.heldItem = null;
            }
        }
    }

    private void CreateStorageItem(StorageItem storageItem, int index)
    {
        Transform slotsParent = SlotsParent;
        if (slotsParent == null || index >= slotsParent.childCount || itemPrefab == null)
            return;
        var slot = slotsParent.GetChild(index).GetComponent<InventorySlot>();
        if (slot == null)
            return;
        var newItem = Object.Instantiate(itemPrefab);
        var itemComponent = newItem.GetComponent<InventoryItem>();
        itemComponent.Initialize(storageItem.itemScriptableObject, storageItem.currentStack, storageItem.durabilities);
        // What the item had when it was stored (uses left, rounds loaded) comes back with it.
        if (storageItem.durability > 0f)
            itemComponent.durability = storageItem.durability;
        itemComponent.loadedRounds = storageItem.loadedRounds;
        slot.SetHeldItem(newItem);
    }

    private void SaveStorageItems(Storage storage)
    {
        Transform slotsParent = SlotsParent;
        if (slotsParent == null || storage == null)
            return;
        storage.items.Clear();

        for (int i = 0; i < slotsParent.childCount; i++)
        {
            var slot = slotsParent.GetChild(i);
            var slotComponent = slot.GetComponent<InventorySlot>();

            // The slots the window shows (not "active in the hierarchy": on a server the panel of another player's
            // inventory may be hidden, and every item would have been saved as empty).
            if (i < ViewSize && slotComponent.Live()?.heldItem != null)
            {
                var inventoryItem = slotComponent.heldItem.GetComponent<InventoryItem>();
                storage.items.Add(new StorageItem(inventoryItem.stackCurrent, inventoryItem.itemScriptableObject)
                {
                    durabilities = new List<int>(inventoryItem.DurabilityList),
                    durability = inventoryItem.durability,
                    loadedRounds = inventoryItem.loadedRounds,
                });
            }
            else
            {
                storage.items.Add(new StorageItem(0, null));
            }
        }
    }
}
