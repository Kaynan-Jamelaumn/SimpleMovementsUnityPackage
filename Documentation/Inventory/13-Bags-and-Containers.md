# 13 — Bags and Containers

Pouches, quivers, backpacks and sacks: items that hold other items. A bag is carried in the inventory or the hotbar (a
backpack or a quiver can also be worn in the **Back** equipment slot), opened with a right-click, filled by dropping items on
it, and emptied by clicking a stack in its window. What it holds travels with it everywhere an item goes: other bags, chests,
trades, the ground, the character's save.

## 1. Quick start

1. **Tools ▸ SimpleMovements ▸ Inventory ▸ Generate Starter Item Library** now also makes five bags in
   `Assets/Resources/SimpleMovements/Items/Containers/Starter` (see §3), or create one with
   **Assets ▸ Create ▸ SimpleMovements ▸ Items ▸ Container (Bag, Pouch, Quiver)**.
2. Run **Tools ▸ SimpleMovements ▸ Project Setup ▸ Build Item Database** so the bag has an item id. A bag without one cannot
   be packed: the message says so.
3. Press Play, give yourself the bag, open the inventory and:
   * **right-click** the bag: its window opens next to the pointer;
   * **drop** a stack on the bag (in any of your slots) or on its open window: the stack is packed;
   * **click** a stack in the window: it comes back into the inventory.
4. For backpacks and quivers worn on the back, the equipment panel needs a **Back** slot. Inventories built by the UI Builder
   from now on have one; an inventory built before needs it added (UI Builder ▸ equipment slots ▸ Back, then rebuild).

## 2. The Container asset (`ContainerSO`)

Everything an item has (name, icon, weight of the empty bag, price, grid size) plus:

| Field | Meaning |
|---|---|
| **Slots** | How many stacks it holds (1 – 64); each stack up to the packed item's own *Stack Max*. |
| **Max Load** | Most weight it carries, in the unit of the items' *Weight* (0 = no limit beyond its room). No figure is built in: take it from the real thing you model. |
| **Max Items** | Most items in all, every unit counted (0 = only the room limits it): a quiver that takes a sheaf of 24 arrows. |
| **Largest Item** | Largest item it takes, in grid cells (an item that fits when turned fits). 0 × 0 = any size. |
| **Holds** | The kinds it takes: Weapons, Armour, Ammunition, Food, Potions, Materials, Tools, Other (a quiver: Ammunition). |
| **Takes Containers** | Other containers may go in it (a pouch in a backpack). Never more than three levels deep. |
| **Worn** | *Carried* (bag or hotbar) or *Back* (also worn in the Back equipment slot). A worn bag gives no stats. |

A bag's item type is always **Container** and it never stacks (two bags in one stack would share one content). The validator
reports a bag that holds nothing (*Holds* = None) and a *Largest Item* with one side 0.

How an item's kind is decided: ammo → Ammunition; weapons → Weapons (tools such as axes and pickaxes are also Tools);
armour and accessories → Armour; materials → Materials; harvesting, farming and animal tools, soil instruments and water
containers → Tools; potions and food by their item type; bags and everything else → Other.

## 3. The starter bags

| Bag | Slots | Max items | Largest item | Holds | Containers inside | Worn |
|---|---|---|---|---|---|---|
| Belt Pouch | 4 | – | 1 × 1 | everything | no | carried |
| Herb Pouch | 6 | – | 1 × 1 | food, materials, potions | no | carried |
| Quiver | 2 | **24** | 1 × 3 | ammunition | no | back |
| Backpack | 12 | – | 2 × 3 | everything | yes | back |
| Sack | 8 | – | 2 × 2 | everything | no | carried |

These are **starting values for play, to tune**: how many stacks a bag holds and what it weighs are the game's choice, not
measurements. The one real figure is the quiver's 24: English archers were issued arrows by the *sheaf*, and a sheaf was 24
arrows. No starter bag has a *Max Load*; set one from the real bag you model if weight should limit it.

## 4. The rules of packing

* Both the stack and the bag must be in the player's own slots (hotbar, bag, equipment). A bag inside an open chest can be
  **looked into** (its window says *in a chest*), not packed or emptied: take it out of the chest first.
* A stack of bags must be split first (*Take one container off the stack first*); a loaded weapon must be unloaded.
* **Partial packing.** When the bag has room, weight or count left for only part of a stack, that part goes in and the rest
  stays where it was (*Only 7 of 20 fitted in the Sack*). When not even one unit fits, nothing moves and the reason is shown.
* Stacks of the same item merge inside the bag up to their *Stack Max*. Units that each keep a value of their own (a
  harvested piece's freshness, a brewed potion's strength) merge only side by side, every unit keeping its value; a tool keeps
  its uses.
* **Taking out** moves the whole stack into the inventory. What finds no room stays in the bag, with its own values
  (*Not everything fitted: 3 Arrows stay in the Quiver*).
* **Nothing is lost or made twice.** Units leave the inventory only once the bag holding them exists, and a bag is changed only
  after what was taken out has been placed.
* **Levels.** An empty bag is one level; a bag holding a bag is two. A bag that takes containers holds at most three levels; a
  bag that does not takes none, not even empty ones.

## 5. How it works

**A packed bag is its own item.** Its id is `box:` and 32 hex digits of the SHA-256 of its contents' definition (the empty
bag's id, each stack's item id, count, weight, value and unit values, the spoiling clock). The same contents are the same item
on every machine, and nothing can change what a bag holds without changing its id. So a packed bag moves exactly like any other
item: through the inventory, the network, trades, chests, the ground and saves, with no extra state anywhere.

* It weighs the empty bag plus everything in it (the player's carry weight follows).
* **Merchants buy empty bags only:** a packed one is never sold with its contents by accident.
* **Other players see the empty bag** on your back, never its contents' id.
* Every change makes a new packed bag. Packed bags are never saved into assets or scenes, and the ones nothing holds any more
  are unloaded: the server and offline games keep the latest 1024 in memory and sweep the rest with
  `Resources.UnloadUnusedAssets` after `ContainerItems.SweepAfter` (4096) new bags, at most every
  `ContainerItems.SweepMinSeconds` (600 s). Set `SweepAfter` to 0 to never sweep.

**Multiplayer.** The server decides. Packing and taking out are inventory requests (*PutInContainer* and
*TakeFromContainer*): the client checks the same rules first (a refusal shows at once), the server applies them and the next
inventory snapshot shows the result; refusals and partial results come back as messages. A client that meets a bag it does not
know asks the server for its definition through the same path as crafted items, checks that the definition hashes to the id,
and shows the bag once it arrives.

**Saving.** A character's save holds the definitions of every packed bag it carries, bags inside bags first. The world file
(chests, housing storage) gets a `containers` part, written at each world save with the definitions of the bags the other
parts name. A definition that does not match its id is refused when read.

**Spoiling.** Packed meat, organs, blood and the rest keep spoiling: a bag ages what it holds whenever something is put in or
taken out, by the whole time since it was last aged, at the world's default temperature (a bag keeps the weather off; it is
not a cold store).
After time away (logged out), a carried bag catches up once when the character comes back, by the same rules as the
inventory: bags inside bags first, nothing aged twice.

## 6. Limits

| Limit | Value |
|---|---|
| Stacks in one bag | 64 |
| Levels (a bag in a bag in a bag) | 3 |
| Units in one stack | 1 000 000 |
| Unit values in one stack / in one bag | 4 096 / 8 192 |
| Item id length | 64 characters |
| Definition length | 64 KiB |

## 7. Scripting

```csharp
InventoryManager inv = ...;
inv.RequestPutInContainer(stack, bag);        // the whole stack (or as much as fits); amount: how many
inv.RequestTakeFromContainer(bag, 0);         // the first stack in the bag
inv.OpenContainer(bag);                       // its window (as a right-click does)

ContainerSO packed = (ContainerSO)bag.itemScriptableObject;
ContainerContents c = packed.Contents;        // null when empty; shared: copy before changing
ContainerSO empty = packed.EmptyItem;         // the asset it is a copy of
ContainerChange put = ContainerPacking.Put(c ?? new ContainerContents(), packed.Rules, ContainerItems.Facts(item, 3), null);
ContainerSO other = put.Ok ? ContainerItems.Make(empty, put.Contents) : null;   // a bag holding three more
```

`ContainerPacking` (Put, PutMost, Take, PutBack, AgeTo) is plain C# with no Unity in it; `ContainerItems` turns contents into
items and back.

## 8. Tests

* **Container core** (`CustomEditor/Containers/ContainerCoreTests.cs`, 24 tests): the definition's one spelling and strict
  reading, the id as its hash, kinds, size, weight, room, count and levels, partial packing, merging without mixing values,
  taking out and putting back, the spoiling clock. Plain C#: they also run outside Unity.
* **Containers as items** (`CustomEditor/Containers/ContainerItemsTests.cs`, Edit Mode): an empty bag is its asset, a packed one
  a runtime item weighing what it holds, the same contents the same object, forged definitions refused, a bag in a bag named
  first, the rules from the empty bag, the world file's id scan.

## 9. Known limits

* A packed bag ages its contents at the world's default temperature, whatever the weather or a cold store around it.
* A bag left in a chest ages through the time the server is down (it is aged by the clock when next opened).
* The empty bag must be in the Item Database. On a client, a bag made from a crafted (runtime) item that the client has not
  met yet shows as unknown until that item's definition arrives.
