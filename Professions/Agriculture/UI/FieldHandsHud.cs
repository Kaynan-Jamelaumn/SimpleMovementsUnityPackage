using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// What a field worked in the world shows on the screen (<see cref="FieldHands"/>): beside the spot aimed at, what the
/// item in hand does there (its key, filling while it is held, and why not when it cannot), the next way to work it and,
/// with Both, holding Interact for the field window; at the right, a card of what is seen at the spot (looked at by
/// itself) and the last reading; the answer to the work; and the box a plant's label is written in.
/// </summary>
[AddComponentMenu("")]
public class FieldHandsHud : MonoBehaviour, IGameplayPanel
{
    /// <summary>One hint: a key and what it does; <see cref="reason"/> not empty: it cannot be done, and why.</summary>
    public struct Row
    {
        public bool on;
        public string key;
        public string text;
        public string reason;
        /// <summary>How far a hold has come (0-1): fills the key.</summary>
        public float fill;
    }

    private sealed class RowView
    {
        public GameObject root;
        public Image badge, fill;
        public LayoutElement badgeSize;
        public TextMeshProUGUI key, text, reason;
        public string shownKey, shownText, shownReason;
    }

    private static readonly Color Back = new Color(0f, 0f, 0f, 0.55f);
    private static readonly Color Gold = new Color(1f, 0.86f, 0.5f);
    private static readonly Color Refusal = new Color(1f, 0.64f, 0.54f);
    private static readonly Color Greyed = new Color(0.72f, 0.72f, 0.72f, 0.9f);
    private const float ToastSeconds = 4f, ToastFade = 0.6f;

    private PlayerInteractor owner;
    private Canvas canvas;
    private RectTransform hints;
    private RowView useRow, nextRow, windowRow;
    private RectTransform card;
    private TextMeshProUGUI cardTitle, cardBody, cardReadingHeader, cardReading, cardHint;
    private string shownTitle, shownReading, shownHint;
    private readonly List<string> shownLines = new List<string>();
    private RectTransform toast;
    private CanvasGroup toastGroup;
    private TextMeshProUGUI toastText;
    private LayoutElement toastSize;
    private float toastAt = -100f;
    private RectTransform labelBox;
    private TMP_InputField labelInput;
    private Action<string> labelDone;
    private InventoryManager labelInventory;
    private bool labelOpen, labelCursor;
    private CursorLockMode labelLock;
    private bool labelVisible;

    /// <summary>The player whose screen it is on.</summary>
    public PlayerInteractor Owner => owner;
    /// <summary>The label box is open (the field is not worked meanwhile).</summary>
    public bool LabelOpen => labelOpen;
    public string PanelName => "Plant label";
    public void ClosePanel() => FinishLabel(false);

    /// <summary>Builds the hints on the gameplay canvas of <paramref name="player"/> (behind its windows), hidden.</summary>
    public static FieldHandsHud Create(PlayerInteractor player)
    {
        if (player == null) return null;
        Canvas c = GameplayUIRoot.CanvasFor(player);
        if (c == null) return null;
        RectTransform root = InventoryUIFactory.Rect("Field Hands HUD", c.transform);
        InventoryUIFactory.Stretch(root);
        root.SetAsFirstSibling();
        var hud = root.gameObject.AddComponent<FieldHandsHud>();
        hud.owner = player;
        hud.canvas = c;
        hud.Build(root);
        return hud;
    }

    private void Build(RectTransform root)
    {
        var group = root.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        // Beside the aim point: the hints.
        hints = InventoryUIFactory.Rect("Hints", root);
        hints.anchorMin = hints.anchorMax = new Vector2(0.5f, 0.5f);
        hints.pivot = new Vector2(0f, 0.5f);
        var fit = hints.gameObject.AddComponent<ContentSizeFitter>();
        fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        VerticalLayoutGroup column = InventoryUIFactory.Vertical(hints.gameObject, 0, 4f, false);
        column.childAlignment = TextAnchor.MiddleLeft;
        column.childForceExpandWidth = false;
        useRow = MakeRow(hints, "Use", 19f, true);
        nextRow = MakeRow(hints, "Next", 15f, false);
        windowRow = MakeRow(hints, "Window", 15f, false);
        hints.gameObject.SetActive(false);

        // At the right: what is seen.
        Image bg = UITheme.Panel("Look Card", root, new Color(0.02f, 0.025f, 0.035f, 0.8f), UITheme.Radius);
        bg.raycastTarget = false;
        card = bg.rectTransform;
        card.anchorMin = card.anchorMax = new Vector2(1f, 0.5f);
        card.pivot = new Vector2(1f, 0.5f);
        card.anchoredPosition = new Vector2(-28f, 90f);
        card.sizeDelta = new Vector2(400f, 120f);
        InventoryUIFactory.Vertical(bg.gameObject, 16, 6f, true);
        cardTitle = InventoryUIFactory.Text("Title", card, "", 21f, Gold, TextAlignmentOptions.Left, FontStyles.Bold);
        cardBody = InventoryUIFactory.Text("Seen", card, "", 15f, UITheme.Text);
        cardReadingHeader = UITheme.Header(card, "Reading", 22f);
        cardReading = InventoryUIFactory.Text("Reading", card, "", 15f, UITheme.Text);
        cardHint = InventoryUIFactory.Text("Hint", card, "", 14f, UITheme.Muted, TextAlignmentOptions.Left, FontStyles.Italic);
        card.gameObject.SetActive(false);

        // Above the hotbar: the answer.
        Image tb = UITheme.Panel("Answer", root, new Color(0f, 0f, 0f, 0.6f), UITheme.RadiusSmall);
        tb.raycastTarget = false;
        toast = tb.rectTransform;
        toast.anchorMin = toast.anchorMax = new Vector2(0.5f, 0f);
        toast.pivot = new Vector2(0.5f, 0f);
        toast.anchoredPosition = new Vector2(0f, 210f);
        HorizontalLayoutGroup row = InventoryUIFactory.Horizontal(tb.gameObject, 0f);
        row.padding = new RectOffset(16, 16, 8, 8);
        row.childAlignment = TextAnchor.MiddleCenter;
        var toastFit = tb.gameObject.AddComponent<ContentSizeFitter>();
        toastFit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        toastFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        toastGroup = tb.gameObject.AddComponent<CanvasGroup>();
        toastText = InventoryUIFactory.Text("Text", toast, "", 18f, Color.white, TextAlignmentOptions.Center);
        toastSize = InventoryUIFactory.Size(toastText, 100f, -1f, 0f);
        toast.gameObject.SetActive(false);
    }

    private static RowView MakeRow(Transform parent, string name, float size, bool withReason)
    {
        var v = new RowView();
        RectTransform holder = InventoryUIFactory.Rect(name, parent);
        VerticalLayoutGroup col = InventoryUIFactory.Vertical(holder.gameObject, 0, 2f, false);
        col.childForceExpandWidth = false;
        col.childAlignment = TextAnchor.UpperLeft;
        v.root = holder.gameObject;

        Image bg = UITheme.Panel("Row", holder, Back, UITheme.RadiusSmall);
        bg.raycastTarget = false;
        HorizontalLayoutGroup row = InventoryUIFactory.Horizontal(bg.gameObject, 8f);
        row.padding = new RectOffset(6, 12, 4, 4);
        row.childAlignment = TextAnchor.MiddleLeft;
        row.childForceExpandHeight = false;

        v.badge = UITheme.Panel("Key", bg.transform, new Color(1f, 1f, 1f, 0.9f), 4);
        v.badge.raycastTarget = false;
        v.badgeSize = InventoryUIFactory.Size(v.badge, 28f, 28f, 0f);
        v.fill = InventoryUIFactory.Panel("Hold", v.badge.transform, new Color(0.35f, 0.6f, 1f, 0.85f));
        v.fill.raycastTarget = false;
        v.fill.type = Image.Type.Filled;
        v.fill.fillMethod = Image.FillMethod.Vertical;
        v.fill.fillAmount = 0f;
        InventoryUIFactory.Stretch(v.fill.rectTransform);
        v.key = InventoryUIFactory.Text("Label", v.badge.transform, "", 14f, Color.black, TextAlignmentOptions.Center, FontStyles.Bold);
        v.key.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Stretch(v.key.rectTransform, 2f, 0f);

        v.text = InventoryUIFactory.Text("Text", bg.transform, "", size, Color.white, TextAlignmentOptions.Left, FontStyles.Bold);
        v.text.textWrappingMode = TextWrappingModes.NoWrap;
        if (withReason)
        {
            v.reason = InventoryUIFactory.Text("Reason", holder, "", 15f, Refusal, TextAlignmentOptions.Left, FontStyles.Italic);
            v.reason.textWrappingMode = TextWrappingModes.NoWrap;
            v.reason.gameObject.SetActive(false);
        }
        v.root.SetActive(false);
        return v;
    }

    // ------------------------------------------------------------------ hints
    /// <summary>Shows the hints beside <paramref name="screen"/> (the spot aimed at; null: low in the middle of the screen).</summary>
    public void SetRows(Vector2? screen, Row use, Row next, Row window)
    {
        bool any = use.on || next.on || window.on;
        if (hints.gameObject.activeSelf != any) hints.gameObject.SetActive(any);
        if (!any) return;
        SetRow(useRow, use);
        SetRow(nextRow, next);
        SetRow(windowRow, window);
        Place(screen);
    }

    public void HideRows()
    {
        if (hints != null && hints.gameObject.activeSelf) hints.gameObject.SetActive(false);
    }

    private static void SetRow(RowView v, Row r)
    {
        if (v.root.activeSelf != r.on) v.root.SetActive(r.on);
        if (!r.on) return;
        bool can = string.IsNullOrEmpty(r.reason);
        string key = r.key ?? "";
        if (v.shownKey != key)
        {
            v.shownKey = key;
            v.key.text = key;
            float w = Mathf.Max(28f, 12f + 9f * key.Length);
            v.badgeSize.minWidth = v.badgeSize.preferredWidth = w;
            v.badge.gameObject.SetActive(key.Length > 0);
        }
        string text = r.text ?? "";
        if (v.shownText != text)
        {
            v.shownText = text;
            v.text.text = text;
        }
        v.text.color = can ? Color.white : Greyed;
        v.fill.fillAmount = Mathf.Clamp01(r.fill);
        if (v.reason == null) return;
        if (v.reason.gameObject.activeSelf == can) v.reason.gameObject.SetActive(!can);
        string reason = r.reason ?? "";
        if (v.shownReason != reason)
        {
            v.shownReason = reason;
            v.reason.text = reason;
        }
    }

    private void Place(Vector2? screen)
    {
        Canvas root = canvas != null ? canvas.rootCanvas : null;
        if (root == null) return;
        Camera cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
        Vector2 point = screen ?? new Vector2(Screen.width * 0.5f, Screen.height * 0.3f);
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)hints.parent, point, cam, out Vector2 local))
            hints.anchoredPosition = local + new Vector2(64f, 0f);
        InventoryUIFactory.ClampToCanvas(hints, root);
    }

    // ------------------------------------------------------------------ what is seen
    /// <summary>The card: what is seen at the spot, the last reading, and a hint (write it down).</summary>
    public void SetCard(string title, List<string> lines, string reading, string hint)
    {
        if (!card.gameObject.activeSelf) card.gameObject.SetActive(true);
        Set(cardTitle, ref shownTitle, title);
        if (!SameLines(lines))
        {
            shownLines.Clear();
            if (lines != null) shownLines.AddRange(lines);
            cardBody.text = string.Join("\n", shownLines);
        }
        Set(cardReading, ref shownReading, reading);
        Set(cardHint, ref shownHint, hint);
        Show(cardTitle.gameObject, !string.IsNullOrEmpty(title));
        Show(cardBody.gameObject, shownLines.Count > 0);
        bool r = !string.IsNullOrEmpty(reading);
        Show(cardReadingHeader.gameObject, r);
        Show(cardReading.gameObject, r);
        Show(cardHint.gameObject, !string.IsNullOrEmpty(hint));
    }

    public void HideCard()
    {
        if (card != null && card.gameObject.activeSelf) card.gameObject.SetActive(false);
    }

    private bool SameLines(List<string> lines)
    {
        int n = lines != null ? lines.Count : 0;
        if (n != shownLines.Count) return false;
        for (int i = 0; i < n; i++)
            if (!string.Equals(lines[i], shownLines[i], StringComparison.Ordinal)) return false;
        return true;
    }

    private static void Set(TextMeshProUGUI t, ref string shown, string value)
    {
        value = value ?? "";
        if (shown == value) return;
        shown = value;
        t.text = value;
    }

    private static void Show(GameObject go, bool on)
    {
        if (go.activeSelf != on) go.SetActive(on);
    }

    // ------------------------------------------------------------------ answers
    /// <summary>Says <paramref name="text"/> above the hotbar for a few seconds (<paramref name="quiet"/>: a refusal, softer).</summary>
    public void Toast(string text, bool quiet)
    {
        if (string.IsNullOrEmpty(text)) return;
        toastText.text = text;
        toastText.color = quiet ? Refusal : Color.white;
        float w = Mathf.Min(toastText.GetPreferredValues(text).x + 4f, 760f);
        toastSize.minWidth = toastSize.preferredWidth = Mathf.Max(60f, w);
        if (!toast.gameObject.activeSelf) toast.gameObject.SetActive(true);
        toastGroup.alpha = 1f;
        toastAt = Time.unscaledTime;
    }

    private void Update()
    {
        if (toast == null || !toast.gameObject.activeSelf) return;
        float age = Time.unscaledTime - toastAt;
        if (age <= ToastSeconds) return;
        float a = 1f - (age - ToastSeconds) / ToastFade;
        if (a <= 0f) toast.gameObject.SetActive(false);
        else toastGroup.alpha = a;
    }

    // ------------------------------------------------------------------ the label box
    /// <summary>
    /// Opens the box to write a plant's label in (<paramref name="current"/> to start from); <paramref name="done"/> gets
    /// the text when it is marked (not when it is cancelled). It takes the mouse like the game's other windows.
    /// </summary>
    public void OpenLabel(CombatEntity player, string current, Action<string> done)
    {
        if (labelOpen) FinishLabel(false);
        if (labelBox == null) BuildLabel();
        if (labelBox == null) return;
        labelDone = done;
        labelOpen = true;
        labelBox.gameObject.SetActive(true);
        labelBox.SetAsLastSibling();
        labelInput.text = current ?? "";
        InputBindingStore.BlockGameplayInput(this);
        labelInventory = player != null ? InventoryManager.For(player) : null;
        if (labelInventory != null) labelInventory.RegisterPanel(this);
        else
        {
            labelCursor = true;
            labelLock = Cursor.lockState;
            labelVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        InventoryEventSystems.EnsureSingle();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(labelInput.gameObject);
        labelInput.ActivateInputField();
    }

    private void BuildLabel()
    {
        if (canvas == null) return;
        Image win = UITheme.Panel("Plant Label", canvas.transform, UITheme.Surface, UITheme.RadiusLarge);
        labelBox = win.rectTransform;
        labelBox.anchorMin = labelBox.anchorMax = new Vector2(0.5f, 0.5f);
        labelBox.pivot = new Vector2(0.5f, 0.5f);
        labelBox.sizeDelta = new Vector2(560f, 206f);
        var shadow = win.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
        shadow.effectDistance = new Vector2(0f, -6f);
        RectTransform col = UITheme.Column("Column", labelBox, 20, 12f);
        InventoryUIFactory.Stretch(col);
        TextMeshProUGUI title = UITheme.Label(col, "Write on its label", 22f, UITheme.Text, TextAlignmentOptions.Left, FontStyles.Bold, "Title");
        InventoryUIFactory.Size(title, -1f, 32f);
        labelInput = UITheme.Input("Label", col, "A name, a date, a note...", 40, 46f);
        labelInput.onSubmit.AddListener(_ => FinishLabel(true));
        RectTransform buttons = UITheme.Row("Buttons", col, 44f, 10f);
        UITheme.Spacer(buttons);
        UITheme.Button("Cancel", buttons, "Cancel", () => FinishLabel(false), UITheme.ButtonStyle.Normal, 130f, 42f);
        UITheme.Button("Mark", buttons, "Mark", () => FinishLabel(true), UITheme.ButtonStyle.Primary, 130f, 42f);
        labelBox.gameObject.SetActive(false);
    }

    private void FinishLabel(bool mark)
    {
        if (!labelOpen) return;
        labelOpen = false;
        string text = labelInput != null ? labelInput.text.Trim() : "";
        if (text.Length > 40) text = text.Substring(0, 40);
        if (labelBox != null) labelBox.gameObject.SetActive(false);
        InputBindingStore.UnblockGameplayInput(this);
        if (labelInventory != null) labelInventory.UnregisterPanel(this);
        labelInventory = null;
        if (labelCursor)
        {
            labelCursor = false;
            Cursor.lockState = labelLock;
            Cursor.visible = labelVisible;
        }
        Action<string> done = labelDone;
        labelDone = null;
        if (mark) done?.Invoke(text);
    }

    private void OnDestroy()
    {
        FinishLabel(false);
        if (labelBox != null) Destroy(labelBox.gameObject);
    }
}
