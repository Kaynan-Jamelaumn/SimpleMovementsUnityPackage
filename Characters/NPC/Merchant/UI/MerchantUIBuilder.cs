using System.Collections.Generic;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// Builds the default shop window and its parts from code, using a <see cref="MerchantUISkin"/> for prefabs, sprites,
/// font, colours and sizes - anything the skin leaves empty gets the default look. Every generated part is wired to the
/// window, so a shop works without building or connecting any UI in the editor.
/// <para>The look is the warm hearth of the Runebound and workshop windows (<see cref="RuneUI"/>): a framed window on a
/// full-screen layer that settles in when it opens; the shop's crest (or the merchant's portrait), its name and greeting
/// and the player's purse; Buy / Sell tabs with search, sort and filters; categories as soft pills; the goods in sunken
/// wells on one card and the selected item on another; a quiet status line. Every colour comes from the skin, so a skin
/// recolours all of it, and its sprites replace the generated panels, slots, tabs and buttons.</para>
/// </summary>
public static class MerchantUIBuilder
{
    private const string TradeHint = "Double-click or right-click an item to buy or sell one.";

    // Parts made from the skin's own prefabs while something is built: their texts keep their own font and size.
    private static readonly List<Transform> fromPrefabs = new List<Transform>();
    private static readonly List<TMP_Text> textScratch = new List<TMP_Text>();

    // ------------------------------------------------------------------ the window
    /// <summary>The complete window under <paramref name="parent"/> (a canvas), hidden.</summary>
    public static MerchantWindow BuildWindow(Transform parent, MerchantUISkin skin)
    {
        skin = skin != null ? skin : MerchantUISkin.Default;
        fromPrefabs.Clear();
        RuneWindow w = RuneUI.Window(parent, "MerchantWindow", skin.windowSize, "Shop", null, skin.windowColor, RuneIcon.Scales);
        if (skin.windowBackground != null)
        {
            w.Body.sprite = skin.windowBackground;
            w.Body.type = skin.backgroundImageType;
        }
        w.Motion.playOnEnable = true; // the window settles in each time it opens
        MerchantWindow window = w.Layer.gameObject.AddComponent<MerchantWindow>();

        // Header: the shop's crest (or the merchant's portrait), its name and greeting, the player's purse, close.
        var header = (RectTransform)w.CloseButton.transform.parent;
        Transform titleIcon = header.Find("Icon");
        if (titleIcon != null) titleIcon.gameObject.SetActive(false); // the crest takes its place
        Image portrait = Crest(header, skin, out GameObject portraitFrame);
        TextMeshProUGUI shopName = w.Title;
        shopName.color = skin.accentColor;
        TextMeshProUGUI greeting = w.Subtitle;
        greeting.color = skin.mutedTextColor;
        greeting.fontStyle = FontStyles.Italic;
        TextMeshProUGUI walletText = Purse(header, skin, w.CloseButton.transform, out Image walletIcon, out GameObject drawnCoin);

        // A few gold glints drifting over the title (none with reduced motion).
        RectTransform glints = UITheme.Area("Glints", w.Sheet, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(24f, -104f), new Vector2(-24f, -10f));
        glints.SetSiblingIndex(w.Content.parent.GetSiblingIndex()); // over the window's body, under its text
        RuneMotes motes = glints.gameObject.AddComponent<RuneMotes>();
        motes.count = 6;
        motes.color = skin.accentColor;
        motes.maxAlpha = 0.12f;

        RectTransform content = w.Content;
        InventoryUIFactory.Vertical(content.gameObject, 0, 8f, false);

        // Buy / Sell, search, sort and the filters.
        RectTransform tools = UITheme.Row("Tools", content, 40f, 8f);
        HorizontalLayoutGroup th = tools.GetComponent<HorizontalLayoutGroup>();
        th.childForceExpandHeight = false;
        th.childAlignment = TextAnchor.MiddleLeft;
        MerchantTabButton buy = MainTab(tools, skin, "Buy", RuneIcon.Bag);
        MerchantTabButton sell = MainTab(tools, skin, "Sell", RuneIcon.Coin);
        UITheme.Spacer(tools);
        TMP_InputField search = SearchField(tools, skin, 240f);
        Button sort = ButtonRaw("Sort", tools, "Sort: Default", skin, 178f, null, null, 38f, RuneIcon.ChevronDown, 15f);
        if (sort is RuneButton sortButton && sortButton.icon != null)
            sortButton.icon.transform.SetAsLastSibling(); // the chevron after the words, as on a menu
        TextMeshProUGUI sortLabel = sort.GetComponentInChildren<TextMeshProUGUI>(true);
        MerchantTabButton affordable = TabRaw(tools, skin, "Affordable", false, 38f);
        MerchantTabButton inStock = TabRaw(tools, skin, "In stock", false, 38f);

        // Category and subcategory tabs (they scroll sideways when they do not fit).
        RectTransform categories = TabRow("Categories", content, 36f, out GameObject _);
        RectTransform subcategories = TabRow("Subcategories", content, 30f, out GameObject subRow);

        // The goods and the selected item, each on its card.
        RectTransform body = UITheme.Row("Body", content, 120f, 14f);
        body.GetComponent<LayoutElement>().flexibleHeight = 1f;
        ScrollRect itemsScroll = ItemsCard(body, skin, out RectTransform itemsContent, out TextMeshProUGUI empty);
        MerchantDetailsPanel details = BuildDetails(body, skin);

        // Footer: what happened (a mark in its colour and a line in italics) and how to trade quickly.
        RectTransform footer = w.Footer;
        InventoryUIFactory.Size(footer, -1f, 30f);
        Image statusMark = RuneUI.Icon(footer, RuneIcon.Diamond, skin.successColor, 12f);
        statusMark.gameObject.SetActive(false);
        TextMeshProUGUI status = RuneUI.Label(footer, "", 15f, skin.successColor, FontStyles.Italic);
        status.name = "Status";
        status.textWrappingMode = TextWrappingModes.NoWrap;
        status.overflowMode = TextOverflowModes.Ellipsis;
        InventoryUIFactory.Size(status, -1f, 26f, 1f);
        TextMeshProUGUI hint = RuneUI.Label(footer, TradeHint, 13f, RuneUI.A(skin.mutedTextColor, 0.75f), FontStyles.Normal, TextAlignmentOptions.MidlineRight);
        hint.name = "Hint";
        hint.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Size(hint, -1f, 26f, 0f);

        MerchantConfirmDialog confirm = BuildConfirm(w.Sheet, skin);

        window.Configure(portrait, portraitFrame, shopName, greeting, w.CloseButton, walletText, walletIcon, buy, sell, categories, subcategories,
            subRow, search, sort, sortLabel, affordable, inStock, itemsScroll, itemsContent, empty, details, status, confirm);
        window.ConfigureLook(w.Root, statusMark, drawnCoin);

        ApplySkinFont(w.Layer, skin);
        RuneUI.Glow(shopName, RuneUI.A(RuneUI.Amber, 0.55f)); // again: a new font brings its own material
        fromPrefabs.Clear();
        w.Layer.gameObject.SetActive(false);
        return window;
    }

    // ------------------------------------------------------------------ parts (the window makes more at runtime)
    /// <summary>An item entry (slot, or a block in the grid layout).</summary>
    public static MerchantItemEntryUI CreateEntry(Transform parent, MerchantUISkin skin, bool grid)
    {
        skin = skin != null ? skin : MerchantUISkin.Default;
        const int radius = 8;
        Image bg = RuneUI.Rounded(grid ? "GridItem" : "Slot", parent, grid ? skin.gridItemColor : skin.slotColor, radius);
        bg.raycastTarget = true; // clicks and the pointer
        if (!grid && skin.slotBackground != null)
        {
            bg.sprite = skin.slotBackground;
            bg.type = skin.backgroundImageType;
        }
        var entry = bg.gameObject.AddComponent<MerchantItemEntryUI>();
        var group = bg.gameObject.AddComponent<CanvasGroup>();
        if (grid || skin.slotBackground == null)
            RuneUI.OutlineOver(bg.transform, RuneUI.A(RuneUI.Line, 0.08f), radius, 1f).name = "Rim";

        // Under the icon: the selected item's wash and ring, and the ring under the pointer.
        RectTransform selected = InventoryUIFactory.Rect("Selected", bg.transform);
        InventoryUIFactory.Stretch(selected);
        if (skin.selectedFrame != null)
        {
            Image frame = RuneUI.Img("Frame", selected, skin.selectedFrame, skin.selectedColor, Image.Type.Sliced);
            InventoryUIFactory.Stretch(frame.rectTransform);
        }
        else
        {
            Image wash = RuneUI.Rounded("Wash", selected, RuneUI.A(skin.selectedColor, 0.12f), radius);
            InventoryUIFactory.Stretch(wash.rectTransform);
            RuneUI.OutlineOver(selected, skin.selectedColor, radius, 2.5f).name = "Ring";
        }
        selected.gameObject.SetActive(false);
        Image hover = RuneUI.OutlineOver(bg.transform, RuneUI.A(RuneUI.Line, 0.55f), radius, 1.5f);
        hover.name = "Hover";
        hover.gameObject.SetActive(false);

        Image icon = RuneUI.Img("Icon", bg.transform, null, Color.white);
        icon.preserveAspect = true;
        InventoryUIFactory.Stretch(icon.rectTransform, 7f, 7f);

        TextMeshProUGUI quantity = RuneUI.Label(bg.transform, "", 12f, skin.textColor, FontStyles.Bold, TextAlignmentOptions.TopRight);
        quantity.name = "Quantity";
        InventoryUIFactory.Stretch(quantity.rectTransform, 5f, 3f);
        quantity.textWrappingMode = TextWrappingModes.NoWrap;

        // The price on a small dark plate along the bottom.
        Image priceBack = RuneUI.Rounded("PriceBack", bg.transform, RuneUI.A(RuneUI.Sunken, 0.82f), 6);
        RectTransform pb = priceBack.rectTransform;
        pb.anchorMin = new Vector2(0f, 0f);
        pb.anchorMax = new Vector2(1f, 0f);
        pb.pivot = new Vector2(0.5f, 0f);
        pb.sizeDelta = new Vector2(-6f, 17f);
        pb.anchoredPosition = new Vector2(0f, 3f);
        TextMeshProUGUI price = RuneUI.Label(bg.transform, "", 12f, skin.priceColor, FontStyles.Bold, TextAlignmentOptions.Center);
        price.name = "Price";
        RectTransform pr = price.rectTransform;
        pr.anchorMin = new Vector2(0f, 0f);
        pr.anchorMax = new Vector2(1f, 0f);
        pr.pivot = new Vector2(0.5f, 0f);
        pr.sizeDelta = new Vector2(-12f, 17f);
        pr.anchoredPosition = new Vector2(0f, 3f);
        price.textWrappingMode = TextWrappingModes.NoWrap;
        price.overflowMode = TextOverflowModes.Ellipsis;

        TextMeshProUGUI badge = RuneUI.Label(bg.transform, "", 11f, skin.unaffordableColor, FontStyles.Bold, TextAlignmentOptions.Center);
        badge.name = "Badge";
        InventoryUIFactory.Stretch(badge.rectTransform, 2f, 0f);
        badge.gameObject.SetActive(false);

        ApplySkinFont(bg.transform, skin);
        // A dark halo keeps the small texts readable over any icon.
        Color halo = new Color(0.05f, 0.03f, 0.02f, 0.85f);
        RuneUI.Glow(quantity, halo);
        RuneUI.Glow(badge, halo);

        entry.Configure(bg, icon, price, priceBack.gameObject, quantity, badge, selected.gameObject, hover.gameObject, group);
        return entry;
    }

    /// <summary>A tab (category, subcategory, Buy / Sell, filter toggle). <paramref name="big"/> = a fixed-width main tab.</summary>
    public static MerchantTabButton CreateTab(Transform parent, MerchantUISkin skin, string label, bool big)
    {
        skin = skin != null ? skin : MerchantUISkin.Default;
        MerchantTabButton tab = TabRaw(parent, skin, label, big, big ? 40f : -1f);
        if (skin.tabPrefab == null)
            ApplySkinFont(tab.transform, skin);
        fromPrefabs.Clear();
        return tab;
    }

    /// <summary>
    /// A button: the skin's button prefab, else a generated one painted from the skin's button colour, or
    /// <paramref name="color"/> (with a label that stays readable on it). <paramref name="width"/> above 0 fixes its
    /// width; else it shares the free width.
    /// </summary>
    public static Button Button(string name, Transform parent, string label, MerchantUISkin skin, float width, Color? color, UnityAction onClick = null,
        float height = 36f)
    {
        skin = skin != null ? skin : MerchantUISkin.Default;
        Button b = ButtonRaw(name, parent, label, skin, width, color, onClick, height, null, 16f);
        if (skin.buttonPrefab == null)
            ApplySkinFont(b.transform, skin);
        fromPrefabs.Clear();
        return b;
    }

    /// <summary>A text with the skin's font and scale.</summary>
    public static TextMeshProUGUI Text(string name, Transform parent, string text, float size, Color color, MerchantUISkin skin,
        TextAlignmentOptions align = TextAlignmentOptions.Left, FontStyles style = FontStyles.Normal)
    {
        TextMeshProUGUI t = InventoryUIFactory.Text(name, parent, text, size, color, align, style);
        if (skin != null)
        {
            if (skin.font != null) t.font = skin.font;
            t.fontSize = skin.FontSize(size);
        }
        return t;
    }

    /// <summary>A cell of the grid layout: a sunken well under the items (it never catches the pointer).</summary>
    public static Image CreateCell(Transform parent, MerchantUISkin skin)
    {
        skin = skin != null ? skin : MerchantUISkin.Default;
        Image cell = RuneUI.Rounded("Cell", parent, skin.slotColor, 6);
        if (skin.slotBackground != null)
        {
            cell.sprite = skin.slotBackground;
            cell.type = skin.backgroundImageType;
        }
        return cell;
    }

    /// <summary>The heading of a part of the items ("Bag", "Hotbar"): small capitals over a hairline that fades out.</summary>
    public static TextMeshProUGUI CreateSectionLabel(Transform parent, MerchantUISkin skin)
    {
        skin = skin != null ? skin : MerchantUISkin.Default;
        TextMeshProUGUI t = RuneUI.Label(parent, "", 14f, skin.accentColor, FontStyles.SmallCaps | FontStyles.Bold, TextAlignmentOptions.BottomLeft);
        t.name = "Section";
        t.characterSpacing = 3f;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.margin = new Vector4(2f, 0f, 0f, 5f);
        Image line = RuneUI.Img("Line", t.transform, RuneUIArt.FadeLine, RuneUI.A(RuneUI.Line, 0.28f));
        UITheme.Place(line.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(0f, 2f));
        line.rectTransform.localScale = new Vector3(-1f, 1f, 1f); // bright under the word, fading away from it
        ApplySkinFont(t.transform, skin);
        return t;
    }

    // ------------------------------------------------------------------ header
    /// <summary>The shop's crest (the scales on a sunken plate) under the merchant's portrait frame, shown when there is one.</summary>
    private static Image Crest(RectTransform header, MerchantUISkin skin, out GameObject portraitFrame)
    {
        const int radius = 10;
        Image crest = RuneUI.Rounded("Crest", header, RuneUI.A(RuneUI.Sunken, 0.9f), radius);
        crest.transform.SetSiblingIndex(0);
        InventoryUIFactory.Size(crest, 52f, 52f, 0f);
        Image mark = RuneUI.Img("Mark", crest.transform, RuneUIArt.Icon(RuneIcon.Scales), skin.accentColor);
        InventoryUIFactory.Stretch(mark.rectTransform, 11f, 11f);
        RuneUI.OutlineOver(crest.transform, RuneUI.A(skin.accentColor, 0.4f), radius);

        Image frame = RuneUI.Rounded("PortraitFrame", crest.transform, RuneUI.PanelHi, radius);
        InventoryUIFactory.Stretch(frame.rectTransform);
        Image portrait = RuneUI.Img("Portrait", frame.transform, null, Color.white);
        portrait.preserveAspect = true;
        InventoryUIFactory.Stretch(portrait.rectTransform, 4f, 4f);
        RuneUI.OutlineOver(frame.transform, RuneUI.A(skin.accentColor, 0.75f), radius);
        frame.gameObject.SetActive(false);
        portraitFrame = frame.gameObject;
        return portrait;
    }

    /// <summary>
    /// The player's purse, just before <paramref name="before"/>: a coin (the currency's icon, or a drawn one when it has
    /// none) beside "Your purse" and the amount.
    /// </summary>
    private static TextMeshProUGUI Purse(RectTransform header, MerchantUISkin skin, Transform before, out Image walletIcon, out GameObject drawnCoin)
    {
        Image purse = RuneUI.Rounded("Purse", header, RuneUI.A(RuneUI.Sunken, 0.55f), RuneUI.RadiusChip);
        purse.transform.SetSiblingIndex(before.GetSiblingIndex());
        RuneUI.OutlineOver(purse.transform, RuneUI.A(RuneUI.Line, 0.14f), RuneUI.RadiusChip, 1.2f);
        HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(purse.gameObject, 10f);
        h.padding = new RectOffset(12, 16, 4, 4);
        h.childAlignment = TextAnchor.MiddleLeft;
        h.childForceExpandHeight = false;
        InventoryUIFactory.Size(purse, -1f, 48f, 0f);

        RectTransform coinSlot = InventoryUIFactory.Rect("Coin", purse.transform);
        InventoryUIFactory.Size(coinSlot, 26f, 26f, 0f);
        walletIcon = RuneUI.Img("Icon", coinSlot, null, Color.white);
        walletIcon.preserveAspect = true;
        InventoryUIFactory.Stretch(walletIcon.rectTransform);
        Image coin = RuneUI.Img("Drawn Coin", coinSlot, RuneUIArt.Icon(RuneIcon.Coin), skin.priceColor);
        InventoryUIFactory.Stretch(coin.rectTransform);
        drawnCoin = coin.gameObject;

        RectTransform words = UITheme.Column("Words", purse.transform, 0, 0f);
        words.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
        TextMeshProUGUI caption = RuneUI.Label(words, "Your purse", 11f, RuneUI.A(skin.mutedTextColor, 0.85f), FontStyles.SmallCaps | FontStyles.Bold);
        caption.name = "Caption";
        caption.characterSpacing = 2f;
        caption.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Size(caption, -1f, 14f);
        TextMeshProUGUI amount = RuneUI.Label(words, "0", 19f, skin.priceColor, FontStyles.Bold);
        amount.name = "Amount";
        amount.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Size(amount, -1f, 24f);
        return amount;
    }

    // ------------------------------------------------------------------ tabs and buttons
    /// <summary>Buy or Sell: a big tab with a small picture of what it does.</summary>
    private static MerchantTabButton MainTab(Transform parent, MerchantUISkin skin, string label, RuneIcon icon)
    {
        MerchantTabButton tab = TabRaw(parent, skin, label, true, 40f);
        if (skin.tabPrefab == null && tab.Button is RuneButton b && b.label != null)
        {
            b.icon = RuneUI.Img("Mark", b.transform, RuneUIArt.Icon(icon), Color.white);
            InventoryUIFactory.Size(b.icon, 17f, 17f, 0f);
            b.icon.transform.SetSiblingIndex(b.label.transform.GetSiblingIndex());
            b.Refresh();
        }
        return tab;
    }

    /// <summary>
    /// A tab: the skin's tab prefab, else a soft pill painted from the skin's tab colours that grows with its text (a
    /// main tab has a fixed width). <paramref name="height"/> above 0 fixes its height; else the row decides.
    /// </summary>
    private static MerchantTabButton TabRaw(Transform parent, MerchantUISkin skin, string label, bool big, float height)
    {
        if (skin.tabPrefab != null)
        {
            MerchantTabButton p = Object.Instantiate(skin.tabPrefab, parent, false);
            p.SetText(label);
            fromPrefabs.Add(p.transform);
            return p;
        }
        int radius = big ? RuneUI.RadiusButton : 9;
        Image fill = RuneUI.Rounded("Tab", parent, Color.white, radius);
        fill.raycastTarget = true;
        bool sprite = skin.tabBackground != null;
        if (sprite)
        {
            fill.sprite = skin.tabBackground;
            fill.type = skin.backgroundImageType;
        }
        var b = fill.gameObject.AddComponent<RuneButton>();
        b.transition = Selectable.Transition.None;
        b.kind = RuneButtonKind.Tab;
        b.fill = fill;
        b.targetGraphic = fill;
        if (!sprite)
            b.outline = RuneUI.OutlineOver(fill.transform, Color.clear, radius, 1.2f);
        Navigation nav = b.navigation;
        nav.mode = Navigation.Mode.None; // the window is used with the pointer; arrow keys stay with the game
        b.navigation = nav;

        HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(fill.gameObject, 6f);
        h.padding = big ? new RectOffset(16, 18, 0, 0) : new RectOffset(13, 14, 0, 0);
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childForceExpandHeight = false;
        // The category's own icon (in its own colours, so the label's colour never tints it).
        Image icon = RuneUI.Img("Icon", fill.transform, null, Color.white);
        icon.preserveAspect = true;
        InventoryUIFactory.Size(icon, 18f, 18f, 0f);
        icon.gameObject.SetActive(false);
        TextMeshProUGUI text = RuneUI.Label(fill.transform, label, big ? 17f : 14.5f, skin.mutedTextColor, big ? FontStyles.Bold : FontStyles.Normal,
            TextAlignmentOptions.Center);
        text.name = "Label";
        text.textWrappingMode = TextWrappingModes.NoWrap;
        b.label = text;
        if (big)
            InventoryUIFactory.Size(fill, 128f, height, 0f);
        else if (height > 0f)
            InventoryUIFactory.Size(fill, -1f, height, 0f);
        b.Paint = TabPaint(skin);

        var tab = fill.gameObject.AddComponent<MerchantTabButton>();
        tab.Configure(b, text, icon, null);
        tab.SetSelected(false, skin);
        return tab;
    }

    /// <summary>The skin's tab colours: a soft fill and a faint edge, warm and lit when chosen, the label lighting up under the pointer.</summary>
    private static RuneButtonPaint TabPaint(MerchantUISkin skin) => new RuneButtonPaint
    {
        fill = skin.tabColor,
        outline = RuneUI.A(skin.accentColor, 0.16f),
        label = skin.mutedTextColor,
        hoverLabel = skin.textColor,
        chosenFill = skin.tabSelectedColor,
        chosenOutline = RuneUI.A(skin.accentColor, 0.9f),
        chosenLabel = skin.accentColor,
    };

    /// <summary>
    /// A button: the skin's button prefab, else a generated one painted from the skin's button colour (or tinted
    /// <paramref name="color"/>). <paramref name="width"/> above 0 fixes its width; else it shares the free width.
    /// </summary>
    private static Button ButtonRaw(string name, Transform parent, string label, MerchantUISkin skin, float width, Color? color, UnityAction onClick,
        float height, RuneIcon? icon, float fontMax)
    {
        if (skin.buttonPrefab != null)
        {
            Button p = Object.Instantiate(skin.buttonPrefab, parent, false);
            p.name = name;
            TextMeshProUGUI t = p.GetComponentInChildren<TextMeshProUGUI>(true);
            if (t != null) t.text = label;
            if (onClick != null) p.onClick.AddListener(onClick);
            InventoryUIFactory.Size(p, width > 0f ? width : -1f, height, width > 0f ? 0f : 1f);
            fromPrefabs.Add(p.transform);
            return p;
        }
        RuneButton b = RuneUI.CompactButton(parent, label, onClick, RuneButtonKind.Secondary, Mathf.Max(0f, width), height, fontMax, false, icon);
        b.name = name;
        if (skin.buttonBackground != null)
        {
            b.fill.sprite = skin.buttonBackground;
            b.fill.type = skin.backgroundImageType;
            if (b.outline != null) b.outline.gameObject.SetActive(false);
        }
        if (color.HasValue)
            b.Tint(color.Value);
        else
            b.Paint = RuneButtonPaint.Plain(skin.buttonColor, skin.textColor, RuneUI.A(skin.accentColor, 0.4f));
        return b;
    }

    // ------------------------------------------------------------------ building blocks
    /// <summary>A card of the window: rounded, in the skin's panel colour (or its panel sprite), with a faint gold edge.</summary>
    private static Image Card(string name, Transform parent, MerchantUISkin skin)
    {
        Image card = RuneUI.Rounded(name, parent, skin.panelColor, RuneUI.RadiusCard);
        card.raycastTarget = true; // the wheel scrolls over the gaps, and clicks stay in the window
        if (skin.panelBackground != null)
        {
            card.sprite = skin.panelBackground;
            card.type = skin.backgroundImageType;
        }
        else
            RuneUI.OutlineOver(card.transform, RuneUI.A(skin.accentColor, 0.12f));
        return card;
    }

    /// <summary>An invisible image that catches the pointer and the wheel (it stays on screen, so the pointer finds it).</summary>
    private static void Catcher(GameObject go)
    {
        Image catcher = go.AddComponent<Image>();
        catcher.color = new Color(0f, 0f, 0f, 0f);
        catcher.canvasRenderer.cullTransparentMesh = false;
    }

    /// <summary>
    /// The goods: a card with a scroll view whose content (anchored to its top, laid out by the window) fades at the
    /// edges, a thin warm scrollbar, and the empty message with a bag above it (shown and hidden together).
    /// </summary>
    private static ScrollRect ItemsCard(Transform parent, MerchantUISkin skin, out RectTransform content, out TextMeshProUGUI empty)
    {
        Image card = Card("Items", parent, skin);
        InventoryUIFactory.Size(card, -1f, -1f, 1f);
        var scroll = card.gameObject.AddComponent<ScrollRect>();
        RectTransform viewport = UITheme.Area("Viewport", card.transform, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-16f, -6f));
        RectMask2D mask = viewport.gameObject.AddComponent<RectMask2D>();
        mask.softness = new Vector2Int(0, 10);
        content = InventoryUIFactory.Rect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.sizeDelta = new Vector2(0f, 100f);

        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 36f;
        scroll.verticalScrollbar = WarmScrollbar(card.transform, skin);
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        empty = RuneUI.Label(card.transform, "", 17f, skin.mutedTextColor, FontStyles.Italic, TextAlignmentOptions.Top);
        empty.name = "Empty";
        empty.textWrappingMode = TextWrappingModes.Normal;
        RectTransform er = empty.rectTransform;
        er.anchorMin = new Vector2(0f, 1f);
        er.anchorMax = new Vector2(1f, 1f);
        er.pivot = new Vector2(0.5f, 1f);
        er.sizeDelta = new Vector2(-60f, 60f);
        er.anchoredPosition = new Vector2(0f, -96f);
        Image bag = RuneUI.Img("Icon", er, RuneUIArt.Icon(RuneIcon.Bag), RuneUI.A(skin.accentColor, 0.55f));
        UITheme.Place(bag.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-18f, 10f), new Vector2(18f, 46f));
        empty.gameObject.SetActive(false);
        return scroll;
    }

    /// <summary>A thin rounded scrollbar along the right edge of a card, warm gold under the pointer.</summary>
    private static Scrollbar WarmScrollbar(Transform card, MerchantUISkin skin)
    {
        RectTransform bar = UITheme.Area("Scrollbar", card, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-11f, 12f), new Vector2(-5f, -12f));
        RectTransform sliding = UITheme.Area("Sliding Area", bar, Vector2.zero, Vector2.one);
        Image handle = RuneUI.Rounded("Handle", sliding, Color.white, 3);
        handle.raycastTarget = true;
        InventoryUIFactory.Stretch(handle.rectTransform);
        var sb = bar.gameObject.AddComponent<Scrollbar>();
        sb.handleRect = handle.rectTransform;
        sb.targetGraphic = handle;
        sb.direction = Scrollbar.Direction.BottomToTop;
        ColorBlock c = sb.colors;
        Color idle = RuneUI.A(RuneUI.Line, 0.28f);
        c.normalColor = idle;
        c.highlightedColor = RuneUI.A(RuneUI.Line, 0.55f);
        c.pressedColor = RuneUI.A(skin.accentColor, 0.8f);
        c.selectedColor = idle;
        c.disabledColor = RuneUI.A(idle, 0f);
        sb.colors = c;
        Navigation nav = sb.navigation;
        nav.mode = Navigation.Mode.None;
        sb.navigation = nav;
        return sb;
    }

    /// <summary>A row of tabs that scrolls sideways when they do not fit. Returns the tabs' parent.</summary>
    private static RectTransform TabRow(string name, Transform parent, float height, out GameObject row)
    {
        RectTransform holder = InventoryUIFactory.Rect(name, parent);
        InventoryUIFactory.Size(holder, -1f, height);
        row = holder.gameObject;
        Catcher(holder.gameObject); // the wheel scrolls the row over its gaps too
        var scroll = holder.gameObject.AddComponent<ScrollRect>();
        RectTransform viewport = InventoryUIFactory.Rect("Viewport", holder);
        InventoryUIFactory.Stretch(viewport);
        viewport.gameObject.AddComponent<RectMask2D>();
        RectTransform content = InventoryUIFactory.Rect("Tabs", viewport);
        content.anchorMin = new Vector2(0f, 0f);
        content.anchorMax = new Vector2(0f, 1f);
        content.pivot = new Vector2(0f, 0.5f);
        content.sizeDelta = Vector2.zero;
        HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(content.gameObject, 6f);
        h.childAlignment = TextAnchor.MiddleLeft;
        h.padding = new RectOffset(1, 1, 2, 2);
        var fit = content.gameObject.AddComponent<ContentSizeFitter>();
        fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = true;
        scroll.vertical = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 25f;
        return content;
    }

    /// <summary>The search field: a sunken rounded field with a magnifier at its start.</summary>
    private static TMP_InputField SearchField(Transform parent, MerchantUISkin skin, float width)
    {
        TMP_InputField input = RuneUI.Input(parent, "Search…", 40, 38f);
        input.name = "Search";
        InventoryUIFactory.Size(input, width, 38f, 0f);
        if (skin.panelBackground != null && input.TryGetComponent(out Image bg))
        {
            bg.sprite = skin.panelBackground;
            bg.type = skin.backgroundImageType;
        }
        input.contentType = TMP_InputField.ContentType.Standard;
        input.lineType = TMP_InputField.LineType.SingleLine;
        if (input.textViewport != null)
        {
            input.textViewport.offsetMin = new Vector2(36f, 5f);
            input.textViewport.offsetMax = new Vector2(-12f, -5f);
        }
        if (input.textComponent != null)
        {
            input.textComponent.color = skin.textColor;
            input.textComponent.fontSize = 16f;
        }
        if (input.placeholder is TMP_Text placeholder)
        {
            placeholder.color = RuneUI.A(skin.mutedTextColor, 0.75f);
            placeholder.fontSize = 16f;
        }
        Image glass = RuneUI.Img("Magnifier", input.transform, RuneUIArt.Icon(RuneIcon.Search), RuneUI.A(skin.mutedTextColor, 0.8f));
        UITheme.Place(glass.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, -8f), new Vector2(28f, 8f));
        return input;
    }

    /// <summary>The amount field between − and +: a small sunken field with the number in the middle.</summary>
    private static TMP_InputField QuantityField(Transform parent, MerchantUISkin skin)
    {
        TMP_InputField field = RuneUI.Input(parent, "", 4, 36f);
        field.name = "Field";
        InventoryUIFactory.Size(field, 64f, 36f, 0f);
        field.contentType = TMP_InputField.ContentType.IntegerNumber;
        field.lineType = TMP_InputField.LineType.SingleLine;
        if (field.textViewport != null)
            InventoryUIFactory.Stretch(field.textViewport, 6f, 4f);
        if (field.textComponent != null)
        {
            field.textComponent.alignment = TextAlignmentOptions.Center;
            field.textComponent.color = skin.textColor;
            field.textComponent.fontSize = 18f;
        }
        if (field.placeholder is TMP_Text placeholder)
            placeholder.text = "";
        return field;
    }

    private static MerchantDetailsPanel BuildDetails(Transform parent, MerchantUISkin skin)
    {
        Image card = Card("Details", parent, skin);
        InventoryUIFactory.Size(card, skin.detailsWidth, -1f, 0f);
        var panel = card.gameObject.AddComponent<MerchantDetailsPanel>();

        // Nothing selected: the scales and a line in italics, in the middle of the card.
        RectTransform empty = UITheme.Area("Empty", card.transform, Vector2.zero, Vector2.one, new Vector2(24f, 24f), new Vector2(-24f, -24f));
        VerticalLayoutGroup ev = InventoryUIFactory.Vertical(empty.gameObject, 0, 10f, false);
        ev.childAlignment = TextAnchor.MiddleCenter;
        RectTransform markRow = InventoryUIFactory.Rect("Icon Row", empty);
        InventoryUIFactory.Size(markRow, -1f, 40f);
        Image mark = RuneUI.Img("Icon", markRow, RuneUIArt.Icon(RuneIcon.Scales), RuneUI.A(skin.accentColor, 0.5f));
        UITheme.Place(mark.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-20f, -20f), new Vector2(20f, 20f));
        TextMeshProUGUI emptyText = RuneUI.Paragraph(empty, "", 16f, skin.mutedTextColor, FontStyles.Italic, TextAlignmentOptions.Top);
        emptyText.name = "Text";

        // The selected item.
        RectTransform content = InventoryUIFactory.Rect("Content", card.transform);
        InventoryUIFactory.Stretch(content);
        InventoryUIFactory.Vertical(content.gameObject, 16, 8f, false);

        RectTransform head = UITheme.Row("Head", content, 64f, 12f);
        head.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
        Image well = RuneUI.Rounded("IconFrame", head, skin.slotColor, 10);
        InventoryUIFactory.Size(well, 64f, 64f, 0f);
        Image icon = RuneUI.Img("Icon", well.transform, null, Color.white);
        icon.preserveAspect = true;
        InventoryUIFactory.Stretch(icon.rectTransform, 7f, 7f);
        RuneUI.OutlineOver(well.transform, RuneUI.A(RuneUI.Line, 0.16f), 10);
        RectTransform names = UITheme.Column("Names", head, 0, 2f);
        names.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
        InventoryUIFactory.Size(names, -1f, 64f, 1f);
        TextMeshProUGUI itemName = RuneUI.Label(names, "", 18f, skin.textColor, FontStyles.Bold);
        itemName.name = "Name";
        itemName.textWrappingMode = TextWrappingModes.Normal; // a long name takes two lines
        itemName.overflowMode = TextOverflowModes.Ellipsis;
        itemName.maxVisibleLines = 2;
        TextMeshProUGUI category = RuneUI.Label(names, "", 13f, skin.accentColor, FontStyles.SmallCaps);
        category.name = "Category";
        category.characterSpacing = 1.5f;
        category.textWrappingMode = TextWrappingModes.NoWrap;
        category.overflowMode = TextOverflowModes.Ellipsis;

        RuneUI.Divider(content, false);

        // Description, what the item does and its facts (they scroll when long).
        RectTransform info = RuneUI.Scroll(content, "Info", out ScrollRect _, 8f, false, 2);
        TextMeshProUGUI description = RuneUI.Paragraph(info, "", 14.5f, skin.mutedTextColor, FontStyles.Italic);
        description.name = "Description";
        TextMeshProUGUI stats = RuneUI.Paragraph(info, "", 14.5f, Color.Lerp(skin.textColor, skin.accentColor, 0.35f));
        stats.name = "Stats";
        stats.lineSpacing = 2f;
        TextMeshProUGUI facts = RuneUI.Paragraph(info, "", 15f, skin.textColor);
        facts.name = "Info";
        facts.lineSpacing = 4f;

        RectTransform qty = UITheme.Row("Quantity", content, 36f, 6f);
        qty.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
        TextMeshProUGUI amount = RuneUI.Label(qty, "Amount", 13f, RuneUI.A(skin.mutedTextColor, 0.85f), FontStyles.SmallCaps | FontStyles.Bold);
        amount.name = "Caption";
        amount.characterSpacing = 2f;
        amount.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Size(amount, -1f, 30f, 1f);
        Button minus = ButtonRaw("Minus", qty, "−", skin, 36f, null, null, 36f, null, 20f);
        TMP_InputField field = QuantityField(qty, skin);
        Button plus = ButtonRaw("Plus", qty, "+", skin, 36f, null, null, 36f, null, 20f);
        Button max = ButtonRaw("Max", qty, "Max", skin, 60f, null, null, 36f, null, 15f);

        TextMeshProUGUI total = RuneUI.Label(content, "", 20f, skin.priceColor, FontStyles.Bold);
        total.name = "Total";
        total.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Size(total, -1f, 28f);
        TextMeshProUGUI reason = RuneUI.Paragraph(content, "", 13.5f, skin.errorColor);
        reason.name = "Reason";
        reason.lineSpacing = 0f;

        Button action;
        Image actionBackground = null;
        if (skin.buttonPrefab != null)
        {
            action = ButtonRaw("Action", content, "Buy", skin, -1f, null, null, 46f, null, 19f);
            actionBackground = action.GetComponent<Image>(); // tinted buy / sell by the panel, as before
        }
        else
        {
            RuneButton b = RuneUI.Button(content, "Buy", null, RuneButtonKind.Primary, false, 0f, 46f, RuneIcon.Coin);
            b.name = "Action";
            if (skin.buttonBackground != null)
            {
                b.fill.sprite = skin.buttonBackground;
                b.fill.type = skin.backgroundImageType;
                if (b.outline != null) b.outline.gameObject.SetActive(false);
            }
            b.Tint(skin.buyButtonColor);
            if (b.label != null)
            {
                b.label.fontSizeMax = 19f;
                b.label.fontSize = 19f;
            }
            action = b;
        }
        TextMeshProUGUI actionLabel = action.GetComponentInChildren<TextMeshProUGUI>(true);

        panel.Configure(content.gameObject, empty.gameObject, emptyText, icon, itemName, category, description, stats, facts, qty.gameObject,
            minus, plus, max, field, total, reason, action, actionLabel, actionBackground);
        panel.ConfigureLook(true);
        content.gameObject.SetActive(false);
        return panel;
    }

    /// <summary>
    /// "Buy 3 × Iron Sword for 450 g?": a soft veil over the window (it blocks the window under it) with a small framed
    /// card in the middle - a coin, the question, Cancel and Confirm.
    /// </summary>
    private static MerchantConfirmDialog BuildConfirm(Transform sheet, MerchantUISkin skin)
    {
        Image veil = RuneUI.Rounded("Confirm", sheet, RuneUI.A(skin.windowColor, 0.82f), RuneUI.RadiusWindow);
        veil.raycastTarget = true;
        InventoryUIFactory.Stretch(veil.rectTransform);
        veil.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var dialog = veil.gameObject.AddComponent<MerchantConfirmDialog>();

        const int radius = RuneUI.RadiusCard + 2;
        RectTransform box = InventoryUIFactory.Rect("Box", veil.transform);
        box.anchorMin = box.anchorMax = box.pivot = new Vector2(0.5f, 0.5f);
        box.sizeDelta = new Vector2(460f, 0f);
        float inset = RuneArtPixels.ShadowInset;
        Image shadow = RuneUI.Img("Shadow", box, RuneUIArt.Shadow, new Color(0f, 0f, 0f, 0.55f), Image.Type.Sliced);
        UITheme.Place(shadow.rectTransform, Vector2.zero, Vector2.one, new Vector2(-inset, -inset - 8f), new Vector2(inset, inset - 8f));
        shadow.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Image face = RuneUI.Rounded("Face", box, skin.panelColor, radius);
        face.raycastTarget = true;
        if (skin.panelBackground != null)
        {
            face.sprite = skin.panelBackground;
            face.type = skin.backgroundImageType;
        }
        InventoryUIFactory.Stretch(face.rectTransform);
        face.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        RuneUI.OutlineOver(box, RuneUI.A(skin.accentColor, 0.35f), radius, 1.5f);

        VerticalLayoutGroup v = InventoryUIFactory.Vertical(box.gameObject, 0, 14f, true);
        v.padding = new RectOffset(28, 28, 22, 24);
        RectTransform markRow = InventoryUIFactory.Rect("Mark", box);
        InventoryUIFactory.Size(markRow, -1f, 30f);
        Image coin = RuneUI.Img("Icon", markRow, RuneUIArt.Icon(RuneIcon.Coin), skin.priceColor);
        UITheme.Place(coin.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-14f, -14f), new Vector2(14f, 14f));
        TextMeshProUGUI message = RuneUI.Paragraph(box, "", 19f, skin.textColor, FontStyles.Normal, TextAlignmentOptions.Top);
        message.name = "Message";
        RectTransform buttons = UITheme.Row("Buttons", box, 42f, 10f);
        Button cancel = ButtonRaw("Cancel", buttons, "Cancel", skin, 0f, null, null, 42f, null, 17f);
        Button confirm = ButtonRaw("Confirm", buttons, "Confirm", skin, 0f, skin.buyButtonColor, null, 42f, RuneIcon.Check, 17f);
        dialog.Configure(message, confirm, confirm.GetComponentInChildren<TextMeshProUGUI>(true), cancel);
        veil.gameObject.SetActive(false);
        return dialog;
    }

    /// <summary>
    /// Gives every generated text under <paramref name="root"/> the skin's font and scale (once: the parts are made at the
    /// default sizes). Parts made from the skin's own prefabs keep theirs.
    /// </summary>
    private static void ApplySkinFont(Transform root, MerchantUISkin skin)
    {
        if (root == null || skin == null)
            return;
        float scale = Mathf.Max(0.5f, skin.fontScale);
        if (skin.font == null && Mathf.Approximately(scale, 1f))
            return;
        root.GetComponentsInChildren(true, textScratch);
        foreach (TMP_Text t in textScratch)
        {
            if (FromPrefab(t.transform, root))
                continue;
            if (skin.font != null) t.font = skin.font;
            t.fontSize *= scale;
            t.fontSizeMin *= scale;
            t.fontSizeMax *= scale;
        }
        textScratch.Clear();
    }

    private static bool FromPrefab(Transform t, Transform root)
    {
        if (fromPrefabs.Count == 0)
            return false;
        Transform stop = root.parent;
        for (Transform p = t; p != null && p != stop; p = p.parent)
            if (fromPrefabs.Contains(p))
                return true;
        return false;
    }
}
