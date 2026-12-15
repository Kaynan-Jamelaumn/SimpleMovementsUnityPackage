using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The window of an open bag, pouch or quiver (<see cref="ContainerSO"/>): one cell per stack it can hold, with the packed item's
/// picture, name and count. Click a stack to take it out into the inventory; drop an item on the window to pack it. A container
/// in an open chest is only looked into. Built from code by the <see cref="InventoryManager"/> the first time a container is
/// opened; it follows the container (its contents change, it is moved) and closes when the container leaves the player's
/// hands, the inventory closes, or Escape is pressed.
/// </summary>
[DisallowMultipleComponent]
public class ContainerWindow : MonoBehaviour
{
    private const float CellSize = 76f;
    private const int Columns = 4;

    private TextMeshProUGUI title, status, message;
    private RectTransform cellsRoot;
    private readonly List<Cell> cells = new List<Cell>();
    private InventoryManager inventory;
    private InventoryItem box;
    private ItemSO shown;
    private int openedFrame;
    private float messageUntil;

    private sealed class Cell
    {
        public Image Background, Icon;
        public TextMeshProUGUI Name, Count;
        public Button Button;
    }

    /// <summary>Is a container's window open?</summary>
    public bool IsOpen => gameObject.activeSelf && box != null;
    /// <summary>The container shown (its slot's item).</summary>
    public InventoryItem Container => box;
    /// <summary>Only looked into (the container is in an open chest).</summary>
    public bool ReadOnly { get; private set; }

    /// <summary>Builds the window under <paramref name="parent"/> (inactive until opened).</summary>
    public static ContainerWindow Create(Transform parent)
    {
        Image bg = InventoryUIFactory.Panel("ContainerWindow", parent, InventoryUIFactory.PanelColor);
        RectTransform rt = bg.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(Columns * (CellSize + 6f) + 18f, 0f);
        InventoryUIFactory.Vertical(bg.gameObject, 10, 6f, true);
        var w = bg.gameObject.AddComponent<ContainerWindow>();

        RectTransform header = InventoryUIFactory.Rect("Header", rt);
        InventoryUIFactory.Horizontal(header.gameObject, 6f);
        InventoryUIFactory.Size(header, -1f, 28f);
        w.title = InventoryUIFactory.Text("Title", header, "", 18f, InventoryUIFactory.TextColor, TextAlignmentOptions.Left, FontStyles.Bold);
        InventoryUIFactory.Size(w.title, -1f, 28f, 1f);
        InventoryUIFactory.Button("Close", header, "x", w.Close, 28f);

        w.status = InventoryUIFactory.Text("Status", rt, "", 13f, InventoryUIFactory.MutedColor);

        w.cellsRoot = InventoryUIFactory.Rect("Cells", rt);
        var grid = w.cellsRoot.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(CellSize, CellSize + 12f);
        grid.spacing = new Vector2(6f, 6f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = Columns;

        w.message = InventoryUIFactory.Text("Message", rt, "", 13f, new Color(1f, 0.7f, 0.5f));
        InventoryUIFactory.Text("Hint", rt, "Click a stack to take it out. Drop items here to pack them.", 12f, InventoryUIFactory.MutedColor);
        bg.gameObject.SetActive(false);
        return w;
    }

    /// <summary>Opens the window on <paramref name="container"/> near <paramref name="screenPosition"/>.</summary>
    public void Open(InventoryManager owner, InventoryItem container, bool readOnly, Vector2 screenPosition)
    {
        if (owner == null || container == null)
            return;
        inventory = owner;
        box = container;
        ReadOnly = readOnly;
        shown = null;
        openedFrame = Time.frameCount;
        message.text = "";
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        Rebuild();
        var rt = (RectTransform)transform;
        rt.position = screenPosition + new Vector2(16f, -16f);
        LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
        InventoryUIFactory.ClampToCanvas(rt, GetComponentInParent<Canvas>());
    }

    public void Close()
    {
        box = null;
        shown = null;
        if (gameObject.activeSelf)
            gameObject.SetActive(false);
    }

    /// <summary>Is <paramref name="screenPoint"/> over the window?</summary>
    public bool ContainsScreenPoint(Vector2 screenPoint)
    {
        if (!gameObject.activeInHierarchy)
            return false;
        Canvas canvas = GetComponentInParent<Canvas>();
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        return RectTransformUtility.RectangleContainsScreenPoint((RectTransform)transform, screenPoint, cam);
    }

    /// <summary>Shows a short line in the window (a refusal), for a few seconds.</summary>
    public void Say(string text)
    {
        if (message == null)
            return;
        message.text = text ?? "";
        messageUntil = Time.unscaledTime + 4f;
    }

    private void Rebuild()
    {
        if (box == null || !(box.itemScriptableObject is ContainerSO bag))
        {
            Close();
            return;
        }
        shown = bag;
        ContainerSO empty = bag.EmptyItem;
        ContainerContents c = bag.Contents;
        title.text = bag.Name + (ReadOnly ? " (in a chest)" : "");
        int used = c != null ? c.Entries.Count : 0;
        string load = c != null ? (c.ContentsMg / 1_000_000.0).ToString("0.##") : "0";
        string items = empty.MaxItems > 0 ? $" · {(c != null ? c.UnitCount : 0)} / {empty.MaxItems} items" : "";
        status.text = $"{used} / {empty.Slots} stacks{items} · {load}" + (empty.MaxLoad > 0f ? $" / {empty.MaxLoad:0.##}" : "") + " weight";

        while (cells.Count < empty.Slots)
            cells.Add(MakeCell(cells.Count));
        for (int i = 0; i < cells.Count; i++)
        {
            Cell cell = cells[i];
            bool inRoom = i < empty.Slots;
            cell.Background.gameObject.SetActive(inRoom);
            if (!inRoom)
                continue;
            ContainerEntry e = c != null && i < c.Entries.Count ? c.Entries[i] : null;
            if (e == null)
            {
                cell.Icon.enabled = false;
                cell.Name.text = "";
                cell.Count.text = "";
                cell.Button.interactable = false;
                continue;
            }
            ItemSO item = ItemDatabase.Item(e.ItemId);
            cell.Icon.sprite = item != null ? item.Icon : null;
            cell.Icon.enabled = cell.Icon.sprite != null;
            cell.Name.text = item != null ? item.Name : "(unknown item)";
            cell.Count.text = e.Count > 1 ? e.Count.ToString() : "";
            cell.Button.interactable = !ReadOnly;
        }
    }

    private Cell MakeCell(int index)
    {
        Image bg = InventoryUIFactory.Panel("Cell " + index, cellsRoot, InventoryUIFactory.FieldColor);
        var button = bg.gameObject.AddComponent<Button>();
        button.targetGraphic = bg;
        int at = index;
        button.onClick.AddListener(() => Take(at));

        Image icon = InventoryUIFactory.Panel("Icon", bg.transform, Color.white);
        icon.raycastTarget = false;
        icon.preserveAspect = true;
        RectTransform irt = icon.rectTransform;
        irt.anchorMin = new Vector2(0.15f, 0.32f);
        irt.anchorMax = new Vector2(0.85f, 0.95f);
        irt.offsetMin = irt.offsetMax = Vector2.zero;

        TextMeshProUGUI count = InventoryUIFactory.Text("Count", bg.transform, "", 14f, InventoryUIFactory.TextColor, TextAlignmentOptions.BottomRight, FontStyles.Bold);
        RectTransform crt = count.rectTransform;
        crt.anchorMin = new Vector2(0f, 0.3f);
        crt.anchorMax = new Vector2(1f, 1f);
        crt.offsetMin = new Vector2(2f, 0f);
        crt.offsetMax = new Vector2(-4f, -2f);

        TextMeshProUGUI label = InventoryUIFactory.Text("Name", bg.transform, "", 11f, InventoryUIFactory.MutedColor, TextAlignmentOptions.Center);
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Ellipsis;
        RectTransform nrt = label.rectTransform;
        nrt.anchorMin = new Vector2(0f, 0f);
        nrt.anchorMax = new Vector2(1f, 0.32f);
        nrt.offsetMin = new Vector2(2f, 1f);
        nrt.offsetMax = new Vector2(-2f, 0f);

        return new Cell { Background = bg, Icon = icon, Name = label, Count = count, Button = button };
    }

    private void Take(int index)
    {
        if (ReadOnly)
        {
            Say("Take it out of the chest first.");
            return;
        }
        if (inventory != null && box != null)
            inventory.RequestTakeFromContainer(box, index);
    }

    private void Update()
    {
        if (box == null || inventory == null || !inventory.IsInventoryOpened || !(box.itemScriptableObject is ContainerSO))
        {
            Close(); // put away, dropped, packed into another bag, or the inventory closed
            return;
        }
        if (!ReadOnly && inventory.FindSlotHolding(box.gameObject) == null)
        {
            Close();
            return;
        }
        if (box.itemScriptableObject != shown)
            Rebuild(); // packed, unpacked, or its contents' definition arrived
        if (messageUntil > 0f && Time.unscaledTime > messageUntil)
        {
            messageUntil = 0f;
            message.text = "";
        }
        Keyboard kb = Keyboard.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame && Time.frameCount != openedFrame)
            Close();
    }

    private void OnEnable()
    {
        ItemDatabase.RuntimeItemDefined += OnItemDefined;
    }

    private void OnDisable()
    {
        ItemDatabase.RuntimeItemDefined -= OnItemDefined;
    }

    // A packed item's definition arrived (a client): its name and picture can be shown now.
    private void OnItemDefined(string id)
    {
        if (box != null && box.itemScriptableObject is ContainerSO bag && bag.IsPacked)
            foreach (ContainerEntry e in bag.Contents.Entries)
                if (e.ItemId == id)
                {
                    Rebuild();
                    return;
                }
    }
}
