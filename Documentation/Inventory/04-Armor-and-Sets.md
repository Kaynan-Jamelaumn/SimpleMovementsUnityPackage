# 04 — Armor & Armor Sets

Armor pieces (`ArmorSO`), the sets they belong to (`ArmorSet`) with their bonus tiers, and the component that turns the
bonuses on and off (`ArmorSetManager`). Step by step: [Setup Guide §3–4](08-Setup-Guide.md).

---

## 1. An armor piece

*Assets ▸ Create ▸ SimpleMovements ▸ Items ▸ Armor*. While it is in its slot it gives:

| Field | What it does |
|---|---|
| **Armor Slot Type** | where it is worn: Helmet, Chestplate, Leggings, Boots, Gloves, Shield, Ring, Trinket, Cloak, Belt, Shoulders, Bracers, Amulet |
| **Defense Value** | less Physical damage (100 Defense = half, with the default curve: [03](03-Equipment-and-Stats.md)) |
| **Magic Defense Value** | less Magical damage, on the same curve |
| **Durability Modifier** | multiplies both (0.8 for a worn-out piece, 1.2 for a reinforced one) |
| **Elemental Resistances** | +20% Fire = a fifth less fire damage; a negative value is a weakness |
| **Inherent Traits** | traits the wearer has while it is on; free, and the player cannot remove them. *Apply Traits When Equipped* switches them |
| **Effects**, **Equip Effects** | the classic stats, and any [equipment effect](03-Equipment-and-Stats.md#2-equipment-effects): combat stats, a passive behaviour, an ability on a key, on-hit effects… |
| **Belongs To Armor Set** | the set it counts for (§2) |
| **Shield Defense** | only in the Shield slot: how it blocks ([10](10-Hands-Shields-Ranged-and-Body-Parts.md)) |
| **Armor Model**, **Armor Visuals** | the model on the body: skinned to the skeleton, attached to a bone or fitted to the body, and which parts of the character it hides |
| **Equip / Unequip Armor Sound** | played when it is put on or taken off |

The inspector lists what is wrong with an asset, and the material presets (cloth, leather, chainmail, iron, steel, mythril)
fill in the numbers per slot.

## 2. A set

*Items ▸ Armor Set Wizard* makes the set and its pieces in one go, linked to each other: a name, a colour and a folder; which
pieces; a **material** that gives each its numbers (a chestplate protects more than boots); and which tiers to prepare. Or make
the asset with *Assets ▸ Create ▸ SimpleMovements ▸ Items ▸ Armor Set*. *Items ▸ Generate Starter Item Library* makes complete ones
to look at and change (Ranger's Leathers, Soldier's Chainmail, Knight's Plate…).

| Field | What it is |
|---|---|
| **Set Pieces** | the pieces. Each one must also name this set in *Belongs To Armor Set*: **Link all pieces** in the inspector does that, **Add pieces that reference this set** the other way round |
| **Set Effects** | the bonus tiers (§3) |
| **Minimum Pieces For Set** | from how many pieces the set counts as worn in the UI. The bonuses go by their own *Pieces Required* |
| **Requires All Pieces To Complete** | on: complete only with every piece; off: complete at the highest tier |
| **Set Complete Sound**, **Set Complete Effect** | played, and shown on the wearer, when it is complete |

## 3. Bonus tiers

Each tier turns on at its **Pieces Required** and gives anything an item can give.

| Field | What it does |
|---|---|
| **Pieces Required** | how many *different* pieces: two copies of the same ring count once |
| **Upgrade Group** | tiers with the same group name **replace** each other: only the highest one reached is on. Empty: it adds to the others |
| **Traits To Apply**, **Trait Enhancements**, **Stat Bonuses**, **Special Mechanics** | the classic lists |
| **Effects** | any equipment effect |
| **Persist Duration** | seconds the bonus stays after a piece came off (0 = gone at once) |
| **Can Stack**, **Priority** | when several bonuses strengthen or replace the same trait: multiply with others, or only the strongest; the highest priority wins |
| **Set Effect Prefab**, **Activation Sound**, **Activation Particles** | shown on the wearer while it is on; played when it turns on |

An example, a set of four:

| Pieces | Tier | Upgrade Group | Bonus |
|---|---|---|---|
| 2 | Vigour | | +20 Defense |
| 2 | Fury | `damage` | +10% weapon damage |
| 3 | Warding | | +15% Fire Resistance |
| 4 | Greater Fury | `damage` | +25% weapon damage |

With four pieces on, the character has +20 Defense, +15% Fire Resistance and **+25%** weapon damage: *Greater Fury* replaced
*Fury*. Without the group it would be 35%.

## 4. While playing

```mermaid
flowchart LR
    A["something was put on<br/>or taken off"] --> B["EquipmentManager.Changed"]
    B --> C["ArmorSetManager.Refresh"]
    C --> D["for every set worn now or before:<br/>count the different pieces"]
    D --> E["ArmorSet.GetActiveEffects(count)<br/>tiers reached, upgrade groups applied"]
    E --> F{"compare with<br/>what is on"}
    F -- "new" --> G["apply, keep the handles"]
    F -- "gone" --> H["revert<br/>(after Persist Duration)"]
```

The bonuses go through the same effects and handles as items, so pieces can be swapped in any order without a bonus counting
twice or staying behind. The `ArmorSetManager` is added to the player by itself, and works without any UI.

**The Armor Sets window** (`ArmorSetUIManager`) shows the sets the player wears pieces of, their pieces and progress, and the
bonuses that are on and next: [Player 01 §6](../Player/01-Player-Setup.md#6-armor-sets-window-armorsetuimanager).

## 5. In code

```csharp
var sets = player.GetComponentInChildren<ArmorSetManager>();
foreach (ArmorSet set in sets.GetActiveSets())                        // at least one piece worn
    foreach (ArmorSetEffect tier in sets.GetActiveSetEffects(set))    // what is on right now
        Debug.Log($"{set.SetName}: {tier.effectName}");

sets.SetBonusChanged += (set, tier, on) => { /* one tier turned on or off */ };
sets.SetsChanged     += RefreshMyWindow;                              // once after any change

int worn = set.CountPieces(EquipmentManager.For(player).GetEquippedItems());
```

`ArmorSetUtils` answers the questions a UI has (progress, missing pieces, total defense). `ArmorEquipmentHandler` moves
pieces: quick-equip, *unequip all*, *wear the most complete set*.

## 6. When a bonus does not turn on

| What you see | Why | Do |
|---|---|---|
| The set never counts a piece | the piece does not name the set, or the set does not list the piece: **both** are needed | *Link all pieces* in the set's inspector |
| Two rings count as one | the same asset twice is one piece | make two different pieces |
| A lower tier went away at a higher one | they share an *Upgrade Group* | clear the group on one of them |
| A tier is on but does nothing | the character lacks what it changes (a mob without traits) | the Console says so once |
| A bonus stays for a moment after a piece came off | *Persist Duration* | set it to 0 |

The set's inspector lists these and more (a tier that needs more pieces than there are, two sets of the same name), and the
**Project Validator** (*Setup ▸ Project Validator*) finds broken references in every set.
