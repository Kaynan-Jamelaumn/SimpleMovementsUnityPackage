# Inventory, Items, Equipment & Combat: Technical Documentation

**New here? Start with the [Setup Guide](08-Setup-Guide.md).** The player itself is in the [Player guide](../Player/README.md).

Documentation for the inventory and everything that is carried in it: items, armor and armor sets, weapons and
their attacks, and the equipment layer that turns worn/held items into stats, traits, passives and abilities.

| Chapter | What it covers |
|---|---|
| [01 — Architecture](01-Architecture.md) | The layers, who owns what, the equip flow, events |
| [02 — Items & Inventory](02-Items-and-Inventory.md) | `ItemSO` family, slots and slot rules, `InventoryManager` API, drag/drop, hotbar, pickup, storage |
| [03 — Equipment & Stats](03-Equipment-and-Stats.md) | `EquipmentManager`, `EquipmentEffect` catalogue, `CombatStats`, damage reduction and resistances |
| [04 — Armor & Armor Sets](04-Armor-and-Sets.md) | `ArmorSO`, `ArmorSet` tiers (2/4, 3/4, 4/4), upgrade groups, `ArmorSetManager` |
| [05 — Weapons & Attacks](05-Weapons-and-Attacks.md) | `WeaponSO`, attacks, chains, charge/hold, alternate attacks, behaviours, combos, the runtime |
| [06 — Editor Tools](06-Editor-Tools.md) | Inspectors, validation, UI Builder, Armor Set Wizard, weapon templates, tests |
| [08 — Setup Guide](08-Setup-Guide.md) | **Step by step**: the inventory on the player, any item, consumables, armor, armor sets, weapons (templates, hit detection, a hammer with a ground slam) |
| [09 — Teams, Factions & Targeting](09-Teams-Factions-and-Targeting.md) | Layers vs relations vs filters, teams, factions, parties, friendly fire, recipes, multiplayer |
| [10 — Hands, Shields, Ranged & Body Parts](10-Hands-Shields-Ranged-and-Body-Parts.md) | One/two-handed and dual-wielded weapons, body-part damage, shield blocking and parries, bows / crossbows / firearms / throwing and ammo, equipment visuals, consumable quickslots, controls |
| [11 — Grid Inventory](11-Grid-Inventory.md) | The optional grid mode: settings, item sizes, rotation, drag and drop, switching modes, limitations |
| [12 — Item Drops](12-Item-Drops.md) | **What drops from chests, urns, barrels, mobs and bosses**: Item Drop Tables (items, chances, quantities, tiers) and the Item Drop Manager (every table, defaults, multipliers, blocked items) |
| [13 — Bags & Containers](13-Bags-and-Containers.md) | **Pouches, quivers, backpacks and sacks**: the Container asset, packing and taking out (partial stacks, kinds, size, weight, count, bags in bags), worn on the back, multiplayer, saving, spoiling inside a bag |
| [14 — Everyday Things](14-Everyday-Things.md) | **Bread, bottles, candlesticks, herbs**: what lies about in the world and can be taken along one by one, what a jar turns out to be, things on models of your own |
| [15 — Black Market](15-Black-Market.md) | **Loot that players made, as in Albion Online** (optional): a dealer buys what players forge, pays by supply and demand, and chests and mobs give it to others |
| [16 — Player Market](16-Player-Market.md) | **Players sell to each other** at a market clerk, as at Albion Online's marketplace (optional): offers and orders, fee and tax, what waits for whom, trying it alone |

## Five-minute setup

1. Select the GameObject with the `InventoryManager` (or add one to the player).
2. Select the player, or open its prefab: the editor builds the whole UI by itself - canvas (inside the player),
   hotbar, inventory grid, equipment slots, storage panel, item info, drop zone, status bars and interaction
   prompt - with the slot and item prefabs, and wires every reference ([06 §3a](06-Editor-Tools.md)). The inventory
   inspector's **Build / Repair UI Now** does the same on demand; **UI Builder…** lets you choose sizes and slots.
3. The `InventoryManager` inspector now shows no problems; any that remain have a **Fix** button.
4. Create items with **Assets ▸ Create ▸ SimpleMovements ▸ Items ▸ …**. For a weapon, start from
   **Assets ▸ Create ▸ SimpleMovements ▸ Items ▸ Weapon From Template ▸ Sword** (or any other template) and adjust it.
5. Create an armor set with **Items ▸ Armor Set Wizard**, then fill in its bonus tiers.
6. Press Play. In the `InventoryManager` inspector's **Live (Play Mode)** section, give yourself items and watch the equipment,
   stats and set bonuses update.

## Design rules

* **Data-driven.** Everything an item does is data on its asset: effects are picked from dropdowns
  (`[SerializeReference]` + SubclassSelector), the same way abilities and traits are built.
* **Assets are never modified at runtime.** Trait enhancements, weapon traits and set bonuses are applied to the
  character, not written into the ScriptableObjects (previously they were, and the changes stuck after play mode).
* **Everything applied can be removed exactly.** Every effect returns a handle that reverts precisely what it
  applied. Equipment is *reconciled* (the desired state is compared to the current one), so the same item is never
  applied twice, and unequipping always cleans up.
* **One source of truth.** Items in equipment slots (and the weapon in hand) are what is equipped. The
  `EquipmentManager` follows the slots; nothing else applies stats.
