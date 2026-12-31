# 01 — Architecture

How the inventory, the equipment, the weapons and the item assets fit together: which part owns what, what happens when
something is put on, and which events to listen to.

---

## 1. The layers

```mermaid
flowchart TB
    subgraph Assets["Item assets (never changed while playing)"]
        SO["ItemSO<br/>ConsumableSO · EquippableSO · ArmorSO · WeaponSO · AmmoSO<br/>MaterialSO · MiscItemSO · ContainerSO"]
        SET["ArmorSet<br/>pieces + bonus tiers"]
        FX["EquipmentEffect lists<br/>(on items and set tiers)"]
        SO --> FX
        SET --> FX
    end
    subgraph Inv["Inventory: moves items, applies nothing"]
        IM["InventoryManager"] --> SM["SlotManager<br/>hotbar · inventory · equipment slots"]
        IM --> IH["ItemHandler · DragHandler<br/>SplitItemHandler · StackOperations"]
        IM --> ST["StorageManager<br/>the chest window"]
        IM --> QB["QuickSlotBar"]
    end
    subgraph Hands["Hands"]
        WC["WeaponController<br/>main hand · off hand · attacks"]
    end
    subgraph Eq["Equipment: applies, moves nothing"]
        EM["EquipmentManager<br/>one entry per equipped item"]
        AS["ArmorSetManager<br/>set bonuses"]
        EV["EquipmentVisuals<br/>models on the body"]
    end
    subgraph Char["The character"]
        CS["CombatStats"]
        TM["TraitManager"]
        PSC["PlayerStatusController"]
        CE["CombatEntity"]
    end
    IM -- "after every change:<br/>SyncFromSlots" --> EM
    IM -- "the selected hotbar item,<br/>the Off Hand slot" --> WC
    WC -- "Equip / Unequip<br/>the weapon in hand" --> EM
    EM -- "Changed" --> AS
    EM --> CS
    EM --> TM
    EM --> PSC
    AS --> CS
    AS --> TM
    WC -- "hits" --> CE
```

| Part | Folder | Owns |
|---|---|---|
| Item assets | `Items/Definitions`, `Items/Armor`, `Items/Weapons`, `Items/Containers` | what an item **is** and what it **does**. Shared by every copy, never written to while playing |
| Inventory | `Items/Inventory/Manager`, `Slots`, `UI`, `Grid`, `QuickSlots` | **where** items are: slots, stacks, the item in hand, dragging, the windows |
| Equipment | `Items/Equipment` | what is **applied** to the character because of what is worn or held |
| Armor sets | `Items/Armor` | which set bonuses are on ([04](04-Armor-and-Sets.md)) |
| Weapons | `Items/Weapons/Controller` | the weapon of each hand, attacks, chains, combos, reloading ([05](05-Weapons-and-Attacks.md)) |
| Things in the world | `Items/Pickups`, `Items/Storage`, `Items/Loot`, `Items/BlackMarket`, `Items/Goods` | items lying about, chests, drop tables ([12](12-Item-Drops.md)), players' work in them ([15](15-Black-Market.md)), everyday things ([14](14-Everyday-Things.md)) |

**The rule that keeps it simple:** the inventory only *moves* items, and the `EquipmentManager` only *applies* them. No code
in between adds or removes a stat by hand.

## 2. One copy of an item

| Class | What it is |
|---|---|
| `ItemSO` | the asset: name, icon, stack size, weight, price, what it does |
| `InventoryItem` | a stack in a slot: the asset, how many, and what each copy has of its own (durability, freshness, a brewed potion's strength, what is in a bag) |
| `InventorySlot` | a place: its `SlotType` and the stack in it. Rules: `SlotTypeHelper` ([02 §2](02-Items-and-Inventory.md#2-slots)) |
| `StorageItem` | a stack saved in a chest |
| `ItemPickable` | a stack lying in the world |

Splitting, merging, dropping, storing and picking up carry the copies' own values along (`StackOperations`).

## 3. What happens when something is put on

```mermaid
sequenceDiagram
    participant P as Player
    participant I as InventoryManager
    participant E as EquipmentManager
    participant S as ArmorSetManager
    participant C as Character (stats, traits...)
    P->>I: drags a helmet onto the Helmet slot
    I->>I: ItemHandler moves the stack (is the slot allowed?)
    I->>E: SyncFromSlots(equipment slots)
    E->>E: compare: what should be on - what is on
    E->>C: effects of what is new: Apply, keep the handles
    E->>C: handles of what is gone: Revert
    E-->>S: Changed (once for the whole sync)
    S->>S: count the different pieces of every set
    S->>C: apply the tiers reached, revert the tiers lost
```

* **It compares, it does not count.** A sync works out which items *should* be equipped and which *are*, then does only the
  difference. Dragging, swapping, splitting, dropping, dying and loading a save all end in the same sync, so nothing can be
  applied twice or left behind.
* **Every effect returns a handle** that undoes exactly what it did (`EquipmentEffectHandle.Revert`). The order in which
  things come off does not matter.
* **The weapon in hand** is not in an equipment slot: the `WeaponController` reports it with `Equip(key, item)`.
* **Stowed items.** A shield in the Off Hand slot stays there while a two-handed weapon is held, but does nothing
  (`EquipmentManager.SetSuppressed`).
* **The first sync** runs one frame after `Start`, when every part of the player is ready.

## 4. Events

| Event | Raised |
|---|---|
| `InventoryManager.InventoryChanged` | after any change of the slots |
| `InventoryManager.HotbarSelectionChanged` | another hotbar slot is selected |
| `InventoryManager.MessageShown` | a short message for the player ("does not fit", "on cooldown") |
| `EquipmentManager.Changed` | once after the equipped items changed (a whole sync, not per item) |
| `EquipmentManager.ItemEquipped` | for each item put on (`true`) or taken off (`false`) |
| `ArmorSetManager.SetBonusChanged`, `SetsChanged`, `OnSetCompleted` | a tier turned on or off; any set changed; a set became complete |
| `WeaponController.WeaponChanged`, `OffHandChanged` | another weapon in a hand |
| `WeaponController.AttackStarted`, `AttackHit`, `AttackEnded`, `AttackFailed` | the attacks |
| `WeaponController.RangedFired`, `ReloadStateChanged`, `HeldItemBroke` | ranged weapons, a worn-out item |

Listen to the **batched** ones (`InventoryChanged`, `Changed`, `SetsChanged`) for your own UI.

## 5. Finding the parts

```csharp
InventoryManager inventory = InventoryManager.For(player);
EquipmentManager equipment = EquipmentManager.For(player);      // added when missing
WeaponController weapons   = player.GetComponentInChildren<WeaponController>();
ArmorSetManager  sets      = player.GetComponentInChildren<ArmorSetManager>();
```

`EquipmentManager`, `CombatStats`, `ArmorSetManager`, `EquipmentVisuals`, `BlockController` and `QuickSlotBar` are added to
the player by themselves; add one yourself only to change its settings
([Player Setup Validator](../Player/Player-Setup-Validator.md)). **Mobs** can wear and hold things too: every part that is
missing on a character (traits, a status controller) is simply skipped.

## 6. In a network session

The **server decides** what is in an inventory; a client asks and is sent the result (`InventoryManager.NetRole`,
[Networking 07](../Networking/07-Inventory-and-Items.md)). An effect says where it runs (`EquipmentEffect.Scope`): stats,
traits and passive behaviours on every copy of the character, so movement prediction and cooldowns agree; effects that decide
something (an on-hit poison, a pulse of healing) only where the character's rules run.

## 7. Which file for which change

| I want to… | Look at |
|---|---|
| add a kind of item effect | a class derived from `EquipmentEffect` ([03 §2](03-Equipment-and-Stats.md#2-equipment-effects)) |
| add an equipment slot | `SlotType`, `ArmorSlotType` (add at the **end**: they are saved as numbers) and `SlotTypeHelper` |
| change what the item panel shows | `ItemSO.AppendTooltip`, `ItemHoverPanel` |
| react to what the player wears | `EquipmentManager.Changed` |
| change how a stack is split or merged | `StackOperations` |
| change where dropped items go | `WorldItems`, `ItemHandler` |
