# 04 — Shop Window & Custom UI

**Scripts:** `Characters/NPC/Merchant/UI/MerchantWindow.cs`, `MerchantUISkin.cs`, `MerchantUIBuilder.cs`,
`MerchantItemEntryUI.cs`, `MerchantTabButton.cs`, `MerchantDetailsPanel.cs`, `MerchantConfirmDialog.cs`,
`MerchantDisplayEntry.cs`.

---

## 1. The window

```
╭───────────────────────────────────────────────────────────────────────────────╮
│ ╭─────╮ Bram's Forge                          ╭──────────────────────╮    ×   │
│ │crest│ Finest steel in the valley!           │ (o)  YOUR PURSE      │        │
│ ╰─────╯                                       │      1,250 g         │        │
│                                               ╰──────────────────────╯        │
│ ───────────────────────────────── ◆ ───────────────────────────────────────── │
│ (Buy)(Sell)                 (Search…       ) [Sort: Default ▾] (Affordable) … │
│ (All 12) (Weapons 7) (Armor 4) (Consumables 1)                    (scrolls ⇆) │
│ (All Weapons) (Swords 3) (Axes 2) (Bows 2)                                    │
│ ╭────────────────────────────────────────────╮ ╭────────────────────────────╮ │
│ │ ┌────┐┌────┐┌────┐┌────┐┌────┐┌────┐       │ │ ┌────┐ Iron Sword          │ │
│ │ │icon││icon││icon││    ││    ││    │       │ │ │icon│ WEAPONS ▸ SWORDS    │ │
│ │ │ 150││  90││  40││    ││    ││    │       │ │ └────┘                     │ │
│ │ └────┘└────┘└────┘└────┘└────┘└────┘       │ │ ────────────────────────── │ │
│ │  goods in dark wells: slots, or a grid     │ │ description, stats…        │ │
│ │  like the inventory                        │ │ Value       120            │ │
│ │                                            │ │ Price       150 g          │ │
│ │                                            │ │ Stock       3              │ │
│ │                                            │ │ AMOUNT [−] [ 1 ] [+] [Max] │ │
│ │                                            │ │ Total  150 g               │ │
│ │                                            │ │ [        (o) Buy         ] │ │
│ ╰────────────────────────────────────────────╯ ╰────────────────────────────╯ │
│ ◆ Bought Iron Sword for 150 g.    Double-click or right-click an item to buy… │
╰───────────────────────────────────────────────────────────────────────────────╯
```

The generated window has the warm, cozy look of the Runebound windows and the craft station
([Rune Magic 12](../RuneMagic/12-The-Look.md)): a dark wood-brown window with a fine gold frame that settles into place
with a short fade; the shop's crest (the merchant's portrait in a gold frame when it has one, else a pair of scales) and
its name in honey gold; **Your purse** with the currency's icon (a drawn coin when it has none); tabs as rounded pills,
the open one honey on warm brown; the goods in dark wells on a card; the details on a card with the item in a well, its
category in small capitals and the facts lined up as a table; **Buy** honey gold and **Sell** amber, their labels dark
or cream, whichever reads better on the colour; the confirmation as a card over the dimmed window; a small mark before
the status message, in its colour, and a hint at the bottom. Everything is drawn by code: nothing to import or set up.

* **Buy / Sell** tabs (Sell hidden when the merchant buys nothing).
* **Category tabs** are made from the categories the items are in (with counts), in the order of the category
  database or of the merchant's *Shown Categories*. **Subcategory tabs** appear under a tab that has some. Nothing is
  hard-coded: new categories become new tabs.
* **Search** (name or category), **Sort** (Default, Name, Price ▲, Price ▼, Category), filters **Affordable** and
  **In stock** (buying).
* **Details** of the selected item: icon, name, category, description, what it does (the item's own tooltip lines),
  value, price, stock or how many the player has, durability, weight, grid size, quantity, total, the Buy / Sell button
  and why it is disabled ("Not enough gold", "No room in your bag for Greatsword (2×4)", "Sold out").
* Unaffordable prices are red; sold-out goods and items the merchant will not buy are faded with a badge.
* **Confirmation** before buying / selling when the merchant asks for it (*Confirm Purchases / Sales*, optionally only
  above *Confirm Above*). Enter confirms; Escape cancels.
* **Status line** with the result of the last purchase or sale.
* Close with the **×** in the corner, **Escape**, the **Interact** key, or by walking away.

It refreshes by itself when the stock, the player's inventory (from anywhere: pickups, the hotbar, another script), the
wallet, the selected tab, the filters or a transaction change. Refreshes are grouped into one per frame and every UI
object is pooled.

## 2. Slots or grid — following the inventory

*Merchant ▸ Layout*:

| Layout | Buy tab | Sell tab |
|---|---|---|
| **Follow Inventory** (default) | Slots when the player's inventory uses slots; a **grid** when it uses the grid inventory | The same as the player's inventory |
| Slots | One item per slot | The bag's slots |
| Grid | A grid where every item takes its **Grid Size** | The bag's grid |

**Grid layout:** items are drawn over the cells they take, exactly like the grid inventory (same icon fitting, Grid
Icon, Grid Icon Angle, turned items, cell size and colours from *Inventory Manager ▸ Grid Inventory*). Goods are placed
in the shop's order, each where it first fits, turned sideways when allowed and it helps — the same rules as the
inventory. *Grid Columns* (0 = as many as the player's grid). The cell size is the player's, made smaller when the
columns do not fit.

**The Sell tab mirrors the player's inventory** (*Skin ▸ Mirror Inventory When Selling*, on): in slot mode the bag's
slots in order (empty ones too) and the hotbar; in grid mode the bag's grid with every item **where it is** (turned
ones turned) and the hotbar. Filters fade what does not match instead of moving items; what the merchant will not buy
is faded with ×. Off = a list of the sellable items only.

Switching the inventory between slots and grid in Play Mode switches the open shop too.

## 3. Your own look: the skin

*Assets ▸ Create ▸ SimpleMovements ▸ NPC ▸ Merchant UI Skin*, assigned to *Merchant ▸ Skin*. One skin can be shared by
any number of merchants. **Every field is optional** — what is empty keeps the default look.

| Group | Fields |
|---|---|
| Prefabs | **Window Prefab** (your complete window, §5), **Slot Entry Prefab**, **Grid Entry Prefab** (`MerchantItemEntryUI`), **Tab Prefab** (`MerchantTabButton`), **Button Prefab** (a Button with a TextMeshPro label) |
| Sprites | Window / panel / slot backgrounds, selected frame, button and tab backgrounds, currency icon, Background Image Type (Sliced) |
| Font | TMP Font Asset, Font Scale |
| Colours | Window, panel, slot, grid item, accent, text, muted text, price, unaffordable, selected, buttons (buy / sell), tabs, success / error, dimmed alpha |
| Sizes | Window size (shrinks on small screens), slot size, grid cell size, spacing, details width |
| Selling | Mirror Inventory When Selling |
| Sounds | Open, close, buy, sell, error, click, volume |

**The default colours and sizes** (a new skin starts with them; merchants without a skin use them):

| Colour | Default | Colour | Default |
|---|---|---|---|
| Window | `1E1712` | Price | `FFD27A` |
| Panel (the cards) | `2A2019` | Unaffordable | `E8806E` |
| Slot (and the wells) | `15100C` at 85 % | Selected | `F2C46D` |
| Grid item | `F2C46D` at 16 % | Button | `E8C98F` at 10 % |
| Accent (headings, outlines, the crest) | `F2C46D` | Buy / Sell button | `F2C46D` / `E9A25A` |
| Text | `F6EBD6` | Tab / Selected tab | `3A2C21` at 55 % / `543D26` |
| Muted text | `C9B597` | Success / Error | `9CCB86` / `F0A463` |

Window 1240 × 760, slot 72, spacing 6, details 360. The Buy, Sell and confirm buttons take any colour: their labels
turn dark or cream, whichever reads better on it.

**Skins made before this look** (the old blue-grey defaults) take the warm look by themselves when they load: every
colour and size still at its old default moves to the new one, and every field somebody changed stays as it is. It
happens in memory, so the asset on disk changes only when it is saved for another reason. A colour set on purpose to
exactly an old default moves too: set it again afterwards.

## 4. The generated (fallback) UI

Without a Window Prefab, `MerchantUIBuilder` builds the whole window at runtime in the warm look (§1), from the same
building blocks as the Runebound windows (`RuneUI`): the header with the crest or portrait, name, greeting and purse;
Buy / Sell tabs; search field, sort button and filters; scrollable category and subcategory rows; the item area (a
scroll view with a scrollbar); the details card with the quantity selector and the action button; the status line and
the hint; the confirmation card. Every button, tab, field and entry is connected to the window — nothing is wired by
hand. The skin is used wherever it is set: its Tab and Button Prefabs replace the generated tabs and buttons, each
sprite replaces the drawn shape of its part (window, cards, slots and cells, tabs, buttons, the selected frame), and its
font, font scale, colours and sizes go to every generated part.

The window goes on the player's **inventory canvas** (else a generated overlay canvas). One window is made per canvas
and skin and reused by every merchant using that skin.

## 5. A window prefab of your own

Make a UI prefab (a `RectTransform` under no canvas) with a **`MerchantWindow`** and assign its fields. All are
optional; leave out what your design does not have:

| Field | What it needs |
|---|---|
| Frame | Only when the `MerchantWindow` sits on a full-screen layer around the window (as in the generated one): the window itself, sized from the skin and shrunk to fit the screen. Empty = the object with the `MerchantWindow` |
| Portrait (+ Portrait Frame), Shop Name Text, Greeting Text, Close Button | Image, TMP texts, Button |
| Wallet Text, Wallet Icon (+ Wallet Placeholder) | TMP text, Image; the placeholder is shown instead of the icon when neither the skin nor the currency has one |
| Buy Tab, Sell Tab | `MerchantTabButton`s |
| Category Tabs, Subcategory Tabs (+ Subcategory Row) | Empty `RectTransform`s with a Horizontal Layout Group (tabs are added to them) — put them in a horizontal Scroll Rect if many tabs |
| Search Field, Sort Button (+ Sort Label), Affordable Filter, In Stock Filter | TMP Input Field, Button, `MerchantTabButton`s |
| Items Scroll, Items Content | A vertical Scroll Rect and its content (the window sets the content's anchors and height and places the items itself — no layout group on it) |
| Empty Text, Status Text (+ Status Icon) | TMP texts; the icon, an Image beside the message, takes its colour and hides with it |
| Details | A `MerchantDetailsPanel` with its own fields (icon, texts, quantity row with −, +, Max and a field, total, reason, action button). *Table Info* lays the facts out as a table (names in the muted colour, values lined up) |
| Confirm Dialog | A `MerchantConfirmDialog` (message, confirm, cancel) |
| Slot / Grid Entry Template, Tab Template | Optional inactive children copied for items and tabs (the skin's prefabs win; else generated) |

**Item entry prefab** (`MerchantItemEntryUI`): Background, Icon, Name (optional), Price (+ Price Strip), Quantity,
Badge texts, Selected and Hover frames, a Canvas Group (fading). For the grid layout the icon is laid out by the window;
*Tint Background* off keeps your own art's colours.

**Tab prefab** (`MerchantTabButton`): Button, Label, Icon, Background, Selected Indicator. With a Horizontal Layout
Group (and Content Size Fitter) on it, it sizes to its label.

**Buttons that paint themselves:** a Button that shows being chosen its own way (implements `IUIChoosable`, like the
generated tabs) is told so instead of having its Background and Label tinted; a Details action button that paints
itself from one colour (implements `IUITintable`, like the generated Buy / Sell button) is given the skin's buy or sell
colour instead of having its Action Background tinted.
