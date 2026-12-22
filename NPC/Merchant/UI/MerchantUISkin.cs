using System.Collections.Generic;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Tokens = RuneMagic.RuneArtPixels.Tokens;

/// <summary>
/// The look of a shop window, as one asset shared by any number of merchants: your own prefabs (the whole window, or
/// just its item slots, grid items, tabs and buttons), sprites, font, colours, sizes and sounds. Every field is optional:
/// what is empty is generated with the default look, so a skin can change only the font, or only the slot prefab.
/// The default colours are the warm hearth of the Runebound and workshop windows; a skin made before them keeps every
/// colour and size somebody changed, and moves the ones still at the old defaults to the new ones (<see cref="UpgradeLook"/>).
/// </summary>
[CreateAssetMenu(fileName = "Merchant UI Skin", menuName = "SimpleMovements/NPC/Merchant UI Skin", order = 2)]
public class MerchantUISkin : ScriptableObject
{
    [Header("Prefabs (optional)")]
    [Tooltip("Your complete shop window (a prefab with a MerchantWindow whose fields you wired). Empty = the window is built from the parts below.")]
    public MerchantWindow windowPrefab;
    [Tooltip("An item in the slot layout (needs a MerchantItemEntryUI). Empty = generated.")]
    public MerchantItemEntryUI slotEntryPrefab;
    [Tooltip("An item in the grid layout, stretched over the cells it takes (needs a MerchantItemEntryUI). Empty = generated.")]
    public MerchantItemEntryUI gridEntryPrefab;
    [Tooltip("Category, subcategory, Buy / Sell and filter tabs (needs a MerchantTabButton). Empty = generated.")]
    public MerchantTabButton tabPrefab;
    [Tooltip("Buttons of the generated window (Buy, Sell, −, +, Max, Close...). Needs a Button with a TextMeshPro label child. Empty = generated.")]
    public Button buttonPrefab;

    [Header("Sprites (optional)")]
    [Tooltip("Background of the window.")]
    public Sprite windowBackground;
    [Tooltip("Background of the inner panels (item area, details).")]
    public Sprite panelBackground;
    [Tooltip("Background of an item slot / grid cell.")]
    public Sprite slotBackground;
    [Tooltip("Frame drawn over the selected item.")]
    public Sprite selectedFrame;
    [Tooltip("Background of buttons.")]
    public Sprite buttonBackground;
    [Tooltip("Background of tabs.")]
    public Sprite tabBackground;
    [Tooltip("Icon next to amounts (empty = the currency's icon).")]
    public Sprite currencyIcon;
    [Tooltip("How the background sprites are drawn (Sliced for 9-sliced frames).")]
    public Image.Type backgroundImageType = Image.Type.Sliced;

    [Header("Font")]
    [Tooltip("Font of every text of the generated window (empty = TextMeshPro's default).")]
    public TMP_FontAsset font;
    [Tooltip("Scales every font size of the generated window.")]
    [Min(0.5f)] public float fontScale = 1f;

    [Header("Colours")]
    [Tooltip("The window's body.")]
    public Color windowColor = WarmWindow;
    [Tooltip("The cards inside the window: the item area and the details.")]
    public Color panelColor = WarmPanel;
    [Tooltip("An item slot, an empty grid cell and the wells behind icons.")]
    public Color slotColor = WarmSlot;
    [Tooltip("Behind items in the grid layout (shows the cells they take).")]
    public Color gridItemColor = WarmGridItem;
    [Tooltip("Section headings, the category of an item, outlines and the shop's crest.")]
    public Color accentColor = WarmAccent;
    public Color textColor = WarmText;
    public Color mutedTextColor = WarmMuted;
    [Tooltip("Prices the player can pay.")]
    public Color priceColor = WarmPrice;
    [Tooltip("Prices the player cannot pay.")]
    public Color unaffordableColor = WarmUnaffordable;
    [Tooltip("The outline of the selected item.")]
    public Color selectedColor = WarmSelected;
    [Tooltip("Plain buttons: sort, −, +, Max, Cancel.")]
    public Color buttonColor = WarmButton;
    [Tooltip("The Buy button and the confirm button of a purchase.")]
    public Color buyButtonColor = WarmBuy;
    [Tooltip("The Sell button.")]
    public Color sellButtonColor = WarmSell;
    [Tooltip("A tab that is not open (Buy / Sell, categories, filters).")]
    public Color tabColor = WarmTab;
    [Tooltip("The open tab and a filter that is on.")]
    public Color tabSelectedColor = WarmTabSelected;
    public Color successColor = WarmSuccess;
    [Tooltip("Messages of a trade that failed, and why an item cannot be traded.")]
    public Color errorColor = WarmError;
    [Tooltip("Items that cannot be bought / sold now, and items filtered out of a mirrored inventory.")]
    [Range(0f, 1f)] public float dimmedAlpha = 0.35f;

    [Header("Sizes")]
    [Tooltip("Size of the window (it shrinks to fit small screens).")]
    public Vector2 windowSize = WarmWindowSize;
    [Tooltip("Size of an item slot in the slot layout.")]
    [Min(32f)] public float slotSize = 72f;
    [Tooltip("Size of a grid cell (0 = the player's grid cell size, made smaller when the grid does not fit).")]
    [Min(0f)] public float gridCellSize;
    [Tooltip("Gap between slots / cells.")]
    [Min(0f)] public float spacing = WarmSpacing;
    [Tooltip("Width of the item details panel.")]
    [Min(200f)] public float detailsWidth = WarmDetailsWidth;

    [Header("Selling")]
    [Tooltip("The Sell tab shows the player's bag laid out like their inventory (the same slots, or the same grid with items where they are), " +
             "with what cannot be sold dimmed. Off = a list of the sellable items only.")]
    public bool mirrorInventoryWhenSelling = true;

    [Header("Sounds")]
    public AudioClip openSound;
    public AudioClip closeSound;
    public AudioClip buySound;
    public AudioClip sellSound;
    public AudioClip errorSound;
    public AudioClip clickSound;
    [Range(0f, 1f)] public float volume = 0.8f;

    // Today's defaults (look 2): the warm hearth of the Runebound and workshop windows.
    private static readonly Color WarmWindow = RuneUI.C(Tokens.Base);
    private static readonly Color WarmPanel = RuneUI.C(Tokens.Panel);
    private static readonly Color WarmSlot = RuneUI.C(Tokens.Sunken, 0.85f);
    private static readonly Color WarmGridItem = RuneUI.C(Tokens.Accent, 0.16f);
    private static readonly Color WarmAccent = RuneUI.C(Tokens.Accent);
    private static readonly Color WarmText = RuneUI.C(Tokens.Text);
    private static readonly Color WarmMuted = RuneUI.C(Tokens.Muted);
    private static readonly Color WarmPrice = RuneUI.C(Tokens.Energy);
    private static readonly Color WarmUnaffordable = RuneUI.C(Tokens.Bad);
    private static readonly Color WarmSelected = RuneUI.C(Tokens.Accent);
    private static readonly Color WarmButton = RuneUI.C(Tokens.Line, 0.1f);
    private static readonly Color WarmBuy = RuneUI.C(Tokens.Accent);
    private static readonly Color WarmSell = RuneUI.C(Tokens.Ember);
    private static readonly Color WarmTab = RuneUI.C(Tokens.PanelHi, 0.55f);
    private static readonly Color WarmTabSelected = RuneUI.C(Tokens.TabChosen);
    private static readonly Color WarmSuccess = RuneUI.C(Tokens.Good);
    private static readonly Color WarmError = RuneUI.C(Tokens.Warn);
    private static readonly Vector2 WarmWindowSize = new Vector2(1240f, 760f);
    private const float WarmSpacing = 6f, WarmDetailsWidth = 360f;

    // The look a skin was made with: 0 = before this field (the cool blue-grey look), 2 = today's. Hidden: it only
    // tells UpgradeLook whether to run. It starts at 0 on purpose, since an old asset without it reads the initializer.
    private const int LookVersion = 2;
    [SerializeField, HideInInspector] private int lookVersion;

    private static MerchantUISkin defaultSkin;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => defaultSkin = null;

    private void OnEnable() => UpgradeLook();

    /// <summary>
    /// Moves a skin made with the old cool look to the warm one: every colour and size still exactly at its old default
    /// takes the new default, and everything somebody changed stays. Only in memory, so an asset changes on disk only
    /// when it is saved for another reason. A colour chosen to be exactly an old default moves too (set it again after).
    /// </summary>
    internal void UpgradeLook()
    {
        if (lookVersion >= LookVersion)
            return;
        Move(ref windowColor, new Color(0.06f, 0.07f, 0.09f, 0.97f), WarmWindow);
        Move(ref panelColor, new Color(1f, 1f, 1f, 0.04f), WarmPanel);
        Move(ref slotColor, new Color(1f, 1f, 1f, 0.07f), WarmSlot);
        Move(ref gridItemColor, new Color(0.35f, 0.55f, 0.85f, 0.22f), WarmGridItem);
        Move(ref accentColor, new Color(0.35f, 0.6f, 1f, 1f), WarmAccent);
        Move(ref textColor, new Color(0.92f, 0.92f, 0.92f, 1f), WarmText);
        Move(ref mutedTextColor, new Color(0.68f, 0.7f, 0.74f, 1f), WarmMuted);
        Move(ref priceColor, new Color(1f, 0.84f, 0.35f, 1f), WarmPrice);
        Move(ref unaffordableColor, new Color(1f, 0.42f, 0.38f, 1f), WarmUnaffordable);
        Move(ref selectedColor, new Color(1f, 0.85f, 0.35f, 1f), WarmSelected);
        Move(ref buttonColor, new Color(1f, 1f, 1f, 0.14f), WarmButton);
        Move(ref buyButtonColor, new Color(0.25f, 0.55f, 0.3f, 1f), WarmBuy);
        Move(ref sellButtonColor, new Color(0.6f, 0.42f, 0.18f, 1f), WarmSell);
        Move(ref tabColor, new Color(1f, 1f, 1f, 0.08f), WarmTab);
        Move(ref tabSelectedColor, new Color(0.35f, 0.6f, 1f, 0.55f), WarmTabSelected);
        Move(ref successColor, new Color(0.55f, 0.9f, 0.55f, 1f), WarmSuccess);
        Move(ref errorColor, new Color(1f, 0.5f, 0.45f, 1f), WarmError);
        if (Near(windowSize.x, 1180f) && Near(windowSize.y, 720f)) windowSize = WarmWindowSize;
        if (Near(spacing, 4f)) spacing = WarmSpacing;
        if (Near(detailsWidth, 340f)) detailsWidth = WarmDetailsWidth;
        lookVersion = LookVersion;
    }

    private static void Move(ref Color field, Color old, Color warm)
    {
        if (Near(field.r, old.r) && Near(field.g, old.g) && Near(field.b, old.b) && Near(field.a, old.a))
            field = warm;
    }

    private static bool Near(float a, float b) => Mathf.Abs(a - b) <= 0.002f;

    /// <summary>The default look (used by merchants without a skin).</summary>
    public static MerchantUISkin Default
    {
        get
        {
            if (defaultSkin == null)
            {
                defaultSkin = CreateInstance<MerchantUISkin>();
                defaultSkin.name = "Default Merchant Skin";
                defaultSkin.hideFlags = HideFlags.DontSave;
            }
            return defaultSkin;
        }
    }

    public float FontSize(float size) => size * Mathf.Max(0.5f, fontScale);

    public void Validate(List<string> errors, List<string> warnings)
    {
        if (windowPrefab != null && windowPrefab.GetComponentInChildren<RectTransform>(true) == null)
            errors.Add($"Skin '{name}': the Window Prefab has no RectTransform (it must be a UI object).");
        if (slotEntryPrefab != null && slotEntryPrefab.GetComponent<RectTransform>() == null)
            errors.Add($"Skin '{name}': the Slot Entry Prefab is not a UI object.");
        if (gridEntryPrefab != null && gridEntryPrefab.GetComponent<RectTransform>() == null)
            errors.Add($"Skin '{name}': the Grid Entry Prefab is not a UI object.");
        if (buttonPrefab != null && buttonPrefab.GetComponentInChildren<TextMeshProUGUI>(true) == null)
            warnings.Add($"Skin '{name}': the Button Prefab has no TextMeshPro label child: its buttons will show no text.");
        if (windowSize.x < 700f || windowSize.y < 420f)
            warnings.Add($"Skin '{name}': the window is very small ({windowSize.x:0}×{windowSize.y:0}); 1000×640 or more is recommended.");
    }
}
