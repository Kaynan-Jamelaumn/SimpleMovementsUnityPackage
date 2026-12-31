# Dungeon 08 — Population: Portals, Spawn, Mobs, Loot and Props

**Scripts:** `Stages/Population/PopulationStage.cs` (`PopulationStage`, `FloorPopulator`),
`PopulationFurnishing.cs` + `RoomFrame.cs` (built rooms), `PopulationCaves.cs` (natural rock), `PopulationFeatures.cs`,
`PopulationRooms.cs`, `PopulationDressing.cs` (theme props, things on tables and round others), `FreeWays.cs` + `WideWays.cs` (the ways that stay free),
`Stages/Roles/RoomPurposes.cs`, `Core/PropBox.cs`, `Config/DungeonEncounterTable.cs`, `Config/DungeonLootTable.cs`, `Config/DungeonPropTable.cs`,
`Config/DungeonDefaults.cs`, `Config/DungeonThemeProps.cs`, `Config/SpawnableMobImport.cs`, `Common/SpatialHash2D.cs`; the models: `Props/`.

All tables are filled in the **Dungeon Studio** ([11](11-Editor-Tools-and-Testing.md)), with pictures of everything.

---

## 1. Concept

Stage 8 decides **what goes where, as data only**. Each decision is a `Placement`: kind, table entry, floor, area,
position (in cells), height, yaw, pack group, scale and tier. The builder creates the objects later, on the main
thread ([09](09-Meshing-and-Build.md)).

Everything is placed from three tables plus built-in placements:

| Source | Placement kinds |
|---|---|
| built-in | `PlayerSpawn`, `EntrancePortal`, `ExitPortal` |
| **Encounter table** | `Mob`, `Boss` |
| **Loot table** | `Loot` |
| **Prop table** | `Interactable`, `PointOfInterest`, `Hazard`, `Decoration`, `Light` |
| **Theme props** (`DungeonThemeProps`) | the same kinds: what belongs to this kind of dungeon |

An empty or missing table falls back to `DungeonDefaults`, and everything without a prefab has a **built-in model** (chests, torches, shelves,
organs, mine carts: about 300 kinds in over 1000 versions, in the colours of the dungeon), so a fresh profile shows a fully furnished dungeon
without any art of your own. Only mobs are plain stand-ins until you have some.

## 2. Macro flowchart (per floor, in parallel)

```mermaid
flowchart TD
    A["FloorPopulator, stream 'Population' + floor"] --> B{"floor 0?"}
    B -- yes --> C["PlaceEntrance: entrance portal on the<br/>arrival room's back wall + player spawn in front"]
    B -- no --> D
    C --> D{"last floor?"}
    D -- yes --> E["PlaceExit: exit portal on the<br/>departure room's back wall"]
    D -- no --> R
    E --> R["ReserveLocks: pick the vault doors and the shortcut<br/>(only where nothing gets cut off)"]
    R --> RC["ReserveCrossings: teleport pads, magic paintings,<br/>moving platforms on their connections"]
    RC --> F["PlaceBosses: a boss encounter in each Boss area"]
    F --> EL["PlaceElites: the toughest allowed mob in<br/>Guardian and Throne rooms (scaled, tier +1)"]
    EL --> C1["Furnish, round 1: what each built room is about<br/>(throne, altar, tables, the rug under them)"]
    C1 --> H["PlaceLoot: treasure, boss, secret, special rooms,<br/>dead ends, rooms"]
    H --> RF["PlaceRoomFixtures: nests, the wine cellar's lever and barrel stash,<br/>the gas chamber's cloud and valve"]
    RF --> C2["Furnish, rounds 2 and 3: chairs, lights, shelves, banners;<br/>then crates and barrels that may stand anywhere"]
    C2 --> G["PlaceEncounters: mob packs from per-area budgets<br/>+ corridor wanderers (never on bridges); ambush rooms and pit fights<br/>split into waves; barracks soldiers put to sleep"]
    G --> C3["Furnish, round 4: what lies about (bones, herbs, floor traps);<br/>LightStairs: torches along the stairs"]
    C3 --> I["PlaceProps: caves, corridors, doorways - every prop entry by its rule<br/>(roles, area tags, floor modifier filter, fewer lights on dark floors)"]
    I --> MC["PlaceMechanics: keys and locked doors, puzzle plates,<br/>room controllers and gates, the shortcut door,<br/>altar rewards, shifting walls, a roaming mini-boss"]
    MC --> TR["PlaceTraps: tripwires and arrow launchers in long corridors"]
    TR --> DR["Dress: theme props and entries with Place Last, in the room that is left;<br/>then what stands round other things and on tables and shelves"]
    DR --> J["stop anywhere once Max Placements Per Floor (700),<br/>for the last step: More For Theme Props (1400)"]
    J --> K["after all floors: no PlayerSpawn → ctx.Fail"]
```

**Order matters.** Portals and the spawn claim their cells first, the lock cells and crossings are reserved, then
bosses and elites. Rooms are furnished *before* the packs arrive, so a mob never stands in a table, and each round goes
through all rooms before the next begins, so no room stays empty because another used up the floor's limit. With
*Arrange Furniture* off, the older order is used: packs, loot, room fixtures, then all props scattered by their rules. The newer rooms and mechanics are described in
[15](15-Types-Special-Rooms-Mechanics.md) and [16](16-Towers-Cities-Hives-Chasms.md). Spacing checks
use three `SpatialHash2D` indexes (occupied, mobs, loot), so later items keep clear of earlier ones.

## 3. Portals and the player spawn

```mermaid
flowchart TD
    A["arrival (or departure) area"] --> R{"built room with a wall<br/>long enough for the portal?"}
    R -- yes --> F["the wall you face when you come in (the focal wall):<br/>its middle, back against it, facing the room"]
    R -- "no (caves, round rooms)" --> C["the clear place farthest from the ways in,<br/>near the rock but free of it, facing the middle"]
    F --> G{"entrance?"}
    C --> G
    G -- yes --> H["spawn: free cell nearest to 2.6 cells in front,<br/>wall distance ≥ 1.4"]
    G -- no --> I["exit portal only"]
```

The player therefore arrives **in front of the entrance portal, facing into the room**, as far as possible from the
room's exits. The step before a portal (1.8 × 1.5 m) stays free of furniture. The entrance portal leads back to the world, and the exit portal completes the dungeon or goes deeper.

## 4. Encounters — mobs and bosses

### Budget per area (micro)

```mermaid
flowchart TD
    A["area"] --> B["role multiplier:<br/>Entrance, Exit, Rest, StairsUp, DropLanding, Boss → 0<br/>StairsDown, DropSource → 0.4 · Secret → 0.6<br/>Treasure → 1.3 · Arena → 2.2 · Ambush → 2<br/>Trap Room, Puzzle → 0 · Guardian, Throne → 0.6<br/>Vault 0.4 · Garden 0.6 · Library 0.7 · Laboratory 0.8<br/>Armory 1.1 · Prison 1.2 · Hall → 1.2 · other → 1"]
    B --> C{"multiplier > 0 and the template<br/>allows population?"}
    C -- no --> X["no mobs"]
    C -- yes --> D["budget = Encounter Density × cells / 100<br/>× area difficulty × multiplier<br/>× (1 on the main path, 0.85 off it)<br/>× (1 + Dark Encounter Bonus on dark floors)"]
    D --> E["whole = floor(budget), +1 with chance = fraction"]
    E --> F["loop (≤ 32 tries, while budget left)"]
    F --> G["PickEncounter: entries allowed here<br/>(not boss, floors, progress, styles, roles)<br/>with Cost ≤ remaining budget, weighted"]
    G --> H["pack size = min(Pack Size roll, remaining / Cost)"]
    H --> I["PlacePack"]
    I --> J["budget −= Cost × placed"]
    J --> F
```

**Area difficulty** (from [06](06-Roles-and-Templates.md)) = floor difficulty × (0.75 + 0.5 × progress), and floor
difficulty = request difficulty × (1 + 0.2 × floor + 0.25 × depth). Deeper floors, later rooms and harder portals all
get more mobs. The *Cost* of an entry spends more budget on tougher mobs, so fewer of them fit.

### Placing a pack (micro)

```mermaid
flowchart TD
    A["area cells, shuffled"] --> B{"centre cell: free, not a chokepoint,<br/>not near a door, outside the safe zone,<br/>wall distance ≥ Clearance,<br/>no mob within Pack Spacing (5),<br/>nothing within 1.5"}
    B -- "none" --> Z["0 placed"]
    B -- found --> C["leader: Mob placement, random facing,<br/>new pack Group id"]
    C --> D["cells within Pack Radius, reachable, shuffled"]
    D --> E{"member cell: free, not near a door,<br/>wall distance ≥ 0.9 × Clearance,<br/>outside the safe zone, nothing within 1.1"}
    E -- yes --> F["member: ±0.2 jitter,<br/>facing leader ± 40°"]
    E -- no --> D
    F --> D
```

**Safe zone:** a cell whose walking distance from the floor's arrival is below *Safe Radius* (16 cells on floor 0, 8
on deeper floors) never gets a mob. Nothing waits at the spawn or at the bottom of the stairs.

**Corridor wanderers:** each routed connection at least 8 cells long has a *Corridor Encounter Chance* (0.12) to get
one mob (cost ≤ 2) somewhere in its middle (not the first or last 2 cells).

**Elites:** each Guardian (Mini Boss) and Throne area gets the highest-cost encounter allowed there, on its most
central cell, scaled by *Elite Scale* (1.3) with *Elite Tier Bonus* (+1); the room's ordinary packs (×0.6) are its
guards.

**Ambush waves:** an Ambush area's packs are split into *Ambush Waves* (2–3) groups. The first wave is dormant until
players enter; each next wave appears when the previous one is dead. A crypt that rolls *Crypt Ambush Chance* is treated the
same way ("the dead rise").

**Bosses:** each Boss area gets one boss encounter (entries marked *Boss*), placed on the cell **farthest from the
walls** (the middle of the arena) and facing the floor's arrival.

## 5. Loot

```mermaid
flowchart TD
    A["area (template allows population)"] --> B{"role"}
    B -- Treasure --> T["Treasure Room Loot 2-4, tier bonus +1"]
    B -- Boss --> BO["Boss Loot 1-2, tier bonus +2"]
    B -- Secret --> S["1-2, tier bonus +1"]
    B -- Vault --> V["Vault Loot 3-5, tier bonus +2"]
    B -- "Trap Room" --> TR["Challenge Loot 1-2, +1,<br/>at the far end from the entry"]
    B -- "Puzzle, Ambush,<br/>Guardian, Throne" --> CH["Challenge Loot 1-2, +1,<br/>dormant until solved / cleared"]
    B -- "Crypt" --> CR["1, +1 (dormant when it locks)"]
    B -- "Armory / Laboratory /<br/>Library, Prison" --> AR["1-2 / 1 / 1 at 50 %"]
    B -- None --> N{"dead end?"}
    N -- yes --> N1["1 with Dead End Loot Chance (0.55)"]
    N -- no --> N2["1 with Room Loot Chance (0.15)"]
    B -- "other roles" --> X["none"]
    T --> P["PickLoot"]
    BO --> P
    S --> P
    N1 --> P
    N2 --> P
    V --> P
    TR --> P
    CH --> P
    CR --> P
    AR --> P
    P --> Q["maxTier = floor(progress × 2 + bonus + (floor difficulty − 1))<br/>entries: floors, progress, styles, tier ≤ maxTier<br/>weight × (1 + tier × bonus × 0.5)"]
    Q --> R["FindSpot(entry placement rule, loot spacing 2)"]
```

Higher tiers appear **later along the path, in rewarding rooms, and in harder dungeons**. The bonus also tilts the
weights towards high tiers in treasure and boss rooms. **Dormant** loot (the boss's, a puzzle's, a cleared room's)
is built hidden and appears when the room's event completes.

### What a chest or urn drops (items)

A loot entry is the **container** (chest, ornate chest, urn); what it **drops** is an **Item Drop Table**
([Inventory 12](../Inventory/12-Item-Drops.md)): items with weights, chances, quantities and tiers. With the optional
[Black Market](../Inventory/15-Black-Market.md) its weapons and armour can be pieces that players made and sold.

| Where | Field |
|---|---|
| DungeonLoot ▸ entry ▸ **Drop Table** | the items this kind of container drops (rolled at the placement's tier) |
| DungeonLoot ▸ entry ▸ **Roles** | only in rooms of these roles (an urn only in crypts; empty = any) |
| DungeonLoot ▸ entry ▸ **Add Mechanics** | a prefab of yours gets the placeholder's behaviour (Chest → `DungeonChest`, Barrel / Urn → `DungeonBreakable`) when it has none |
| Item Drop Manager ▸ **Chest Table / Breakable Table** | used by every chest / breakable without a table of its own |

Chests drop when opened, breakables (urns, barrels, crates) when broken (a hit or *Use*). The tier is the placement's
(deeper, treasure and boss rooms higher) plus the component's *Tier Bonus*. Drops are rolled on the server and become
networked items.

## 6. Props

### Built rooms are furnished, caves are scattered

With **Arrange Furniture** on (Population), a built room is furnished the way people would have done it.
`RoomFrame` works out its straight walls, its ways in and its **focal wall** (the one you look at when you come in);
each prop entry then gets its place by its *Placement* and *Pattern*:

| What | Where it goes |
|---|---|
| Center | the middle of the room, facing the way in; several (dining tables) in a line along the room |
| Back Wall | the middle of the focal wall (thrones, a hearth, a chapel's statue) |
| Flanking | in pairs left and right of the centrepiece, or of the middle of the focal wall |
| Beside Tables | chairs and benches along the tables' sides, facing them |
| Rows | on both sides of an aisle from the door to the focal wall (pews, sarcophagi, a carpet along it) |
| Wall Adjacent | by *Pattern*: **Row** (shelves, racks, beds: side by side, backs to the wall), **Spread** (torches, banners, paintings: evenly round the room, the left side mirroring the right), **Scattered** (vines) |
| Corner | **Heap** (crates, barrels, sacks: one in the corner, the rest beside it, a little askew) or in pairs, the corners beside the focal wall first (statues, braziers, pillars) |
| Anywhere | here and there, mostly beside a wall or a piece of furniture; square things lie square with the room |
| **On Furniture** | on the free top of a table, a sideboard, a plinth (*Around* names which; empty = any): candles, plates, books. *Free Top* on an entry says how high the top of your own table is |
| **Around** | in a circle round something another entry placed (*Around*: its name, or a built-in kind like *Campfire*), facing it: bedrolls round a fire, coal by a furnace |

*Pattern* = **Auto** picks what suits the entry's *Placeholder*, so an entry with a prefab of yours needs no setting as
long as its placeholder says what it is.

**Nothing overlaps and nothing is in the way.** Every prop has a `PropBox`: the room it takes, measured from its
prefab's meshes when the profile is compiled (built-in stand-ins have fixed ones). Its body says how it counts: *Solid*
(stands in the way), *Flat* (plates, bones), *Wall* (hangs on a wall), *Hanging* (chandeliers), *Cover* (rugs: others may
stand on it). A solid thing never touches another, never stands in a doorway or a wall, and is only placed where every
way into the room stays joined to every other **by a way at least *Clear Way* wide** (1.8 m: broad mobs and players side by side). Where there isn't
that much room to begin with - a lane beside a stair shaft, a nook - 1.2 m stay free, what one player needs (the package's: 1 m wide, and the skin of
its Character Controller). Whatever players use only goes where they can walk up to it and stays within reach: chests, keys, levers, altars, shelves
with books, portals, the places where moving platforms stop, the ore in caves. (`FreeWays` keeps a map of where each of the two can walk, and of these
places; the same holds for chests, caves and corridors.) What hangs on
walls needs a straight piece of wall as wide as it is (a round room may have none: then it is left out). Mobs keep
*Mob Furniture Clearance* from the furniture.

*Clear Way* smaller = fuller rooms; 0 = just enough for one person (1.2 m).

**In caves** (`PopulationCaves`) things stand on the ground as it really is there, and lean on or hang from the rock as
it is really drawn: `RockFace` is the one rule for both ([09](09-Meshing-and-Build.md)). Crystals, mushrooms, roots and
boulders grow a little out of it. Nothing solid - a prop, a chest, a nest - goes where it would close a way: all cells
round it must stay joined by ways as wide as *Clear Way* where there is that much room at all, and even the smallest nook keeps a place to stand in.
Stalactites and the like keep away from the shafts people fall through.

### What ordinary rooms are (`RoomPurposes`)

Rooms without a role get a **purpose** at the end of the Roles stage: an *Area Tag* that the furniture of that kind of
room asks for. **Purposes** on the profile holds the share of rooms that get one (*Chance*, 0.8) and the weight of each;
most dungeon types set their own weights.

| Purpose (area tag) | Mostly | Furniture |
|---|---|---|
| Storeroom | small rooms, dead ends, off the main path | shelves, stacked crates and barrels, sacks |
| Guardroom | on the main path | a table with stools, weapon racks, a banner |
| Quarters | medium rooms | beds in a row, a rug, a small table with a chair, a shelf |
| Dining | 28 cells and more | long tables with benches, a hearth, a chandelier, barrels |
| Study | off the main path | bookshelves, a desk with a chair on a rug, candles |
| Chapel | 25 cells and more, vaulted rooms | pews in rows before a statue, a carpet, candles, banners |
| Burial | later in the dungeon, catacombs | sarcophagi in rows, urns, candles, cobwebs |
| Workshop | medium and big rooms | workbenches, a table, shelves, crates |
| Collapsed | ruins | fallen stones, rubble, bones, cobwebs |

The style of the floor changes the weights too (catacombs: burial rooms; citadels: guardrooms and quarters), and the
same purpose becomes less likely each time it is used on a floor. An **ambush** room gets an ordinary purpose as well, so
it looks like any other room, and the rooms above and below a hole in the floor are always *Collapsed*.

### Corridors, niches and stairs

Built corridors have torches on their walls (*Corridor Wall*: one every *Spacing* cells, on alternating sides, clear of
doors), and some have **niches** (Connections ▸ *Niche Chance*, *Niche Spacing*) with a statue, an urn or candles in them
(*Niche*). Stairs get the same torches, each at its height above the step it hangs over. What only lies about (bones)
lies beside the wall, not in the way.

*Corridor Wall* works in the tunnels of caves too: lanterns, ore and mushrooms along the rock. *Corridor* with the pattern **Row** lays things end to end along the
middle of the way (rails, a carpet: in a wide passage rails lie to one side), with **Spread** one every *Spacing* cells (the timbers of a mine, which reach from wall to wall).

### The props of each kind of dungeon

With **Theme Props** on (Population), every kind of dungeon also has what belongs to it, besides your prop table or the built-in one:

| Kind | Its own | For example |
|---|---|---|
| all of them | 132 | what people leave in the rooms they use: wardrobes, trunks, washtubs, kitchen counters, writing desks, globes, tools, plates, candles, books on tables |
| most of them | 70 | cobwebs, broken pots, puddles, moss, mine carts and rails, camps, dead adventurers, glow worms, dripstone columns, bats |
| Classic | 12 | shields and tapestries, mirrors, columns, a mosaic |
| Crypt | 17 | coffins, gravestones, skulls, mourners, skeletons in chains |
| Deep Caves | – | the caves' part of the row above |
| Fortress | 23 | standards, ballistas, stone shot, training dummies, war drums, barricades |
| Labyrinth | 19 | minotaurs, beasts of stone, a sundial, mirrors, a thread through the maze |
| Sunken Temple | 24 | fish statues, serpent idols, coral, seaweed, giant clams, an anchor, a boat |
| Volcanic Forge | 22 | furnaces, bellows, anvils, ingots, gearwheels, obsidian |
| Cathedral | 27 | stained glass, a pipe organ, choir stalls, confessionals, reliquaries, candelabra, gargoyles |
| Prison | 16 | cages, shackles, a pillory, straw, buckets, notices |
| Frozen Depths | 16 | icicles, people in the ice, snow, sleds, drying racks |
| Overgrown Ruins | 24 | overgrown statues, ivy, ferns, young trees, tree stumps |
| Tower | 21 | a wizard's desk, telescope, orrery, crystal ball, owl, potions, charts |
| Undercity | 30 | washing lines, signposts, notice boards, troughs, goods for sale, shop counters |
| Fungal Hive | 19 | spore pods, cocoons, honeycombs, slime, tendrils |
| Chasm Islands | 18 | posts and ropes, wind chimes, flags, cairns, standing stones, rocks in the air |
| Dragon's Den | 18 | hills of gold, dragon eggs, skulls, melted armour, claw marks |
| Astral Void | 28 | star crystals, rifts, constellations, an hourglass, steps to nowhere |

- They are placed **last**, in the room that is left, with random numbers and a limit of their own (*More For Theme Props*, 1400): everything else stands where it would
  stand without them.
- **A floor laid out like another kind gets that kind's props too**: a city below a prison has washing lines, a hive in a classic dungeon has cocoons. In a classic dungeon
  each layout brings its own look.
- **To change or replace one:** an entry in your prop table with the **same name** takes its place. *Chance 0* switches it off. In the props browser
  that is *Change It* and *Switch It Off*.
- An entry of your own can do the same: tick **Place Last** and it only takes room that nothing else needs.

### Shelves hold real books

Bookcases, scroll racks, lecterns, desks, small shelves on walls and piles of books on tables hold **books that can be read and taken** (`BookShelf`, see
[ReadableBooks](../../Items/Books/README.md#shelves)). What they are about goes with the room: hymns in a chapel, ledgers in a storeroom, muster rolls in a guardroom,
and in a library what fits the kind of dungeon. The profile's **Books** say which collection they come from, what they are about, how full the shelves are, and
whether players may take them. Every player sees the same books; the server tells the others when one is taken.

A shelf of your own (*Prefab* + *Placeholder* Bookshelf + *Add Mechanics*) gets them too, when its boards are known: press *Find Its Boards* in the
props browser, or put a `BookShelf` on the prefab. A shelf that has one keeps what is set on it.

### What lies about can be taken

Mugs, bottles, bread, candlesticks and coins on tables and shelves, tools on racks, herbs, mushrooms and berries on the ground: players look at one, press Interact, and it
is in their bag as a real item ([Inventory 14](../Inventory/14-Everyday-Things.md)). About 160 different things on the built-in models can be taken. What is in jars and
bottles comes from the seed: every player finds the same.

- **The profile's *Things*** switch it on and off, say how much of it is there, how many coins there are, and after how many minutes plants have grown again. The
  Studio's page *Things* lists what there is in the dungeon on the map, and what all of it is worth and weighs.
- **One prop:** *What Players Can Take* in the props browser: what lies on it, nothing, or the prop itself as an item of your choice.
- **A prefab of yours** needs a *Loose Things* component; *Find It* makes a copy that has one.
- What is too large to carry, what hangs too high and arms on racks stay where they are. Which weapon a sword on a rack is, you say once for the whole project
  (*Everyday Things*).

### How entries are used

```mermaid
flowchart TD
    A["each prop entry<br/>(its Types allow this kind of dungeon)"] --> B{"floor range ok, Modifiers allow the floor's modifier,<br/>Layouts its layout?"}
    B -- no --> X["skip"]
    B -- yes --> C{"placement: Corridor, Corridor Wall,<br/>Transition or Chokepoint?"}
    C -- yes --> D["for each routed connection:<br/>style from kind (Tunnel = Cavern, Breach = Ruins, else Built)<br/>Transition only on Breaches<br/>progress = average of both ends, main-path filter"]
    C -- no --> E["for each area: template allows it,<br/>roles, area tag, styles, progress, main-path filter<br/>Dead End needs a leaf; storage (crates, barrels) without a role<br/>or tag keeps out of rooms of state and quiet"]
    D --> U["PlaceUnit(cells)"]
    E --> U
    U --> F{"rand < Chance?"}
    F -- no --> X
    F -- yes --> G["count = Per Area roll + Per Hundred Cells × cells / 100<br/>(fraction → +1 by chance)<br/>Lights on dark floors × Dark Light Share,<br/>except boss, rest and shrine rooms<br/>× the floor's share when it would pass its limit"]
    G --> K{"built room and<br/>Arrange Furniture?"}
    K -- yes --> L["by Placement and Pattern (table above)"]
    K -- no --> H["FindSpot × count (stops when none fits)"]
```

**Which rooms:** *Roles* and *Area Tag* must both fit; with **Role Or Tag** one of the two is enough (a library *or* a study). *Area Tag* takes several tags with
commas between them (`Study, Quarters`), and `-` stands for rooms without any. An area keeps its tag when it gets a role as well: the boss of a den lies on its hoard.

### FindSpot rules (micro) — caves, corridors, and all rooms with *Arrange Furniture* off

| Placement | Cell must be | Position / facing |
|---|---|---|
| **Anywhere**, **Dead End** | wall distance ≥ 1.4, not near a door | near its middle, on the ground there, random yaw |
| **Wall Adjacent** | wall distance < 1.6, a solid 4-neighbour, not near a door | its back at the wall (in caves: at the rock as it is drawn), facing straight out of it |
| **Corner** | two perpendicular solid neighbours, not near a door | pushed into the corner, facing out of it |
| **Center** | wall distance ≥ 2 (sorted: most central first) | on the ground there, random yaw |
| **Corridor** | `Corridor` flag, not a niche, not near a door | along the corridor; what only lies about: beside its wall, random yaw |
| **Doorway** | next to a door | facing the door |
| **Chokepoint** | `Chokepoint` flag | along the passage |
| **Transition** | `Rubble` flag (where caves meet built structure) | on the ground there, random yaw |
| **Back Wall** | wall distance < 1.6, a solid 4-neighbour, not near a door (farthest from the ways in first) | its back at the wall, facing out of it |
| **Off Path** | not main path, not a chokepoint, wall distance ≥ 1.4, not near a door | random yaw (hazards that must never block the way) |
| **Corridor Wall** | along built corridors, on the wall | every *Spacing* cells, alternating sides, facing across |
| **Niche** | a corridor's niche | in its middle, facing the corridor; at most one thing per niche |
| **Rows**, **Beside Tables**, **Flanking** | only in arranged rooms | see the table above |
| **Around**, **On Furniture** | wherever what they go with was placed, in caves too | see the table above |

Every spot must also be ≥ *Spacing* from others of the same entry, ≥ *Away From Mobs* from mobs, clear of any other
placement, and not a door, landing or occupied cell. Spikes, lava and other traps that never rest are not placed where
the way squeezes through one cell (*Time Unavoidable Traps*).

### Built-in defaults (`DungeonDefaults`)

Anywhere:

| Entry | Kind | Placement | Styles | Per area | Per 100 cells | Spacing | Chance |
|---|---|---|---|---|---|---|---|
| Wall Torch | Light | Wall Adjacent (1.9 m up) | Built, Ruins | 1 | 1.8 | 6 | 1 |
| Glow Crystal | Light | Wall Adjacent | Cavern | 0–1 | 1.4 | 7 | 0.9 |
| Barrel | Decoration | Corner | Built | 0–2 | 0 | 1.5 | 0.55 |
| Crate | Decoration | Wall Adjacent | Built, Ruins | 0–2 | 0.3 | 2 | 0.5 |
| Bones | Decoration | Anywhere | Cavern, Ruins | 0–1 | 0.7 | 4 | 0.6 |
| Mushrooms | Decoration | Wall Adjacent | Cavern | 0–2 | 1.2 | 3 | 0.7 |
| Rubble | Decoration | Transition | all | 1–3 | 0 | 1.2 | 1 |
| Spike Trap | Hazard | Corridor (progress 0.15–1) | Built, Ruins | 1 | 0 | 6 | 0.2 |
| Corridor Darts | Hazard | Corridor (progress 0.3–1) | Built, Ruins | 1 | 0 | 8 | 0.12 |
| Old Runestones | Light | Wall Adjacent | Cavern, Ruins | 0 | 0.5 | 8 | 0.35 |
| Hall Chandelier | Light | Center | Built | 0 | 1.1 | 5 | 0.75 |
| Wall Banners | Decoration | Wall Adjacent | Built | 0–2 | 1 | 3 | 0.35 |
| Corridor Bones | Decoration | Corridor | Built, Ruins | 1 | 0 | 8 | 0.2 |
| Swinging Log | Hazard | Corridor (progress 0.25–1) | all | 1 | 0 | 10 | 0.1 |
| Stalactites | Decoration | Anywhere | Cavern | 0–3 | 1 | 3 | 0.5 |
| Stalagmites | Decoration | Off Path | Cavern | 0–2 | 1.2 | 2.5 | 0.75 |
| Boulders | Decoration | Wall Adjacent | Cavern | 0–2 | 1.4 | 2.5 | 0.85 |
| Corridor Torches | Light | Corridor Wall (1.9 m up) | Built, Ruins | 1 | 0 | 8 | 0.85 |
| Niche Statues | Decoration | Niche | all | 1 | 0 | 0 | 0.7 |
| Niche Urns | Decoration | Niche | all | 1 | 0 | 0 | 0.6 |
| Niche Candles | Light | Niche | all | 1 | 0 | 0 | 0.5 |

Special rooms (by role):

| Entry | Kind | Placement | Styles | Per area | Per 100 cells | Spacing | Chance | Roles |
|---|---|---|---|---|---|---|---|---|
| Brazier | Light | Corner | all | 2–4 | 0 | 4 | 1 | Arena, Boss, Entrance, Mini Boss, Throne |
| Altar | Point Of Interest | Center | all | 1 | 0 | 2 | 1 | Shrine |
| Fountain | Point Of Interest | Center | all | 1 | 0 | 2 | 1 | Rest |
| Bookshelf | Interactable | Wall Adjacent | Built | 1–3 | 0 | 2 | 0.8 | Secret, Treasure, Shrine |
| Pillar | Decoration | Corner | Built | 4 | 0 | 2 | 0.6 | Arena, Boss |
| Library Shelves | Decoration | Wall Adjacent | Built, Ruins | 3–5 | 3 | 1.6 | 1 | Library |
| Reading Table | Decoration | Center | all | 1–2 | 0 | 3 | 1 | Library, Laboratory, Prison |
| Candles | Light | Anywhere | all | 2–3 | 0.5 | 2.5 | 1 | Library, Crypt, Shrine |
| Weapon Rack | Decoration | Wall Adjacent | all | 2–4 | 1 | 2 | 1 | Armory |
| Armor Stand | Decoration | Wall Adjacent | all | 1–3 | 0 | 2.2 | 1 | Armory, Throne |
| Supply Crates | Decoration | Corner | all | 1–3 | 0 | 1.5 | 1 | Armory |
| Cell Cage | Decoration | Wall Adjacent | all | 2–4 | 1 | 2.6 | 1 | Prison |
| Remains | Decoration | Anywhere | all | 1–3 | 0 | 2 | 1 | Prison, Crypt, Trap Room |
| Sarcophagus | Decoration | Anywhere | all | 2–4 | 2.5 | 2.6 | 1 | Crypt |
| Cobwebs | Decoration | Corner (2.2 m up) | all | 1–3 | 0 | 2 | 0.8 | Crypt, Prison, Library |
| Alchemy Table | Decoration | Wall Adjacent | all | 1–3 | 0.5 | 2.2 | 1 | Laboratory |
| Cauldron | Light | Center | all | 1 | 0 | 3 | 1 | Laboratory |
| Overgrowth | Decoration | Wall Adjacent | all | 2–5 | 2 | 1.5 | 1 | Garden |
| Garden Mushrooms | Decoration | Anywhere | all | 2–4 | 1 | 2 | 1 | Garden |
| Healing Herbs | Interactable | Anywhere | all | 1–2 | 0 | 3 | 1 | Garden |
| Throne | Point Of Interest | Back Wall | all | 1 | 0 | 4 | 1 | Throne |
| Banners | Decoration | Wall Adjacent | Built, Ruins | 2–4 | 0 | 2.5 | 1 | Throne, Boss, Mini Boss, Armory |
| Statue | Decoration | Corner | all | 2–4 | 0 | 3 | 1 | Throne, Shrine, Puzzle, Vault |
| Treasure Pedestal | Decoration | Center | all | 1–2 | 0 | 2.5 | 1 | Vault |
| Spike Floor | Hazard | Anywhere | all | 2 | 7 | 1.6 | 1 | Trap Room |
| Fire Jet | Hazard | Anywhere | all | 1 | 5 | 2.2 | 1 | Trap Room |
| Blade Pendulum | Hazard | Center | all | 1–2 | 0 | 4 | 1 | Trap Room |
| Dart Wall | Hazard | Wall Adjacent | all | 1–3 | 0 | 3 | 1 | Trap Room |
| Egg Sacs | Decoration | Anywhere | all | 2–4 | 1 | 2 | 1 | Nest |
| Gnawed Bones | Decoration | Anywhere | all | 1–3 | 0 | 2 | 1 | Nest, Gas Chamber |
| Blood Altar | Interactable | Back Wall | all | 1 | 0 | 4 | 1 | Gambling |
| Cursed Altar | Interactable | Wall Adjacent | all | 1 | 0 | 4 | 0.7 | Gambling |
| Ritual Candles | Light | Anywhere | all | 2–4 | 0 | 2 | 1 | Gambling |
| Long Table | Decoration | Center | all | 1–2 | 0 | 3.5 | 1 | Kitchen |
| Benches | Decoration | Anywhere | all | 2–3 | 0 | 2.2 | 1 | Kitchen |
| Stove | Light | Wall Adjacent | all | 1 | 0 | 3 | 1 | Kitchen |
| Pots of Stew | Interactable | Wall Adjacent | all | 1–2 | 0 | 2 | 1 | Kitchen |
| Kitchen Barrels | Decoration | Corner | all | 1–3 | 0 | 1.2 | 1 | Kitchen |
| Paintings | Decoration | Wall Adjacent | all | 4–8 | 3 | 2.2 | 1 | Gallery |
| Gallery Statues | Decoration | Corner | all | 1–3 | 0 | 3 | 1 | Gallery |
| Viewing Bench | Decoration | Center | all | 1 | 0 | 3 | 0.8 | Gallery |
| Bunks | Decoration | Wall Adjacent | all | 3–6 | 4 | 1.4 | 1 | Barracks |
| Barracks Rack | Decoration | Wall Adjacent | all | 1–2 | 0 | 2 | 1 | Barracks |
| Spectators | Decoration | Wall Adjacent | all | 3–6 | 2 | 3.4 | 1 | Colosseum |
| Arena Braziers | Light | Corner | all | 2–4 | 0 | 3 | 1 | Colosseum |
| Arena Banners | Decoration | Wall Adjacent | all | 2–4 | 0 | 3 | 1 | Colosseum, Arena |
| Planters | Decoration | Wall Adjacent | all | 2–4 | 2 | 2.2 | 1 | Greenhouse |
| Rare Herbs | Interactable | Anywhere | all | 1–2 | 0 | 3 | 1 | Greenhouse |
| Poisonous Plants | Hazard | Anywhere | all | 2–4 | 2 | 2 | 1 | Greenhouse |
| Greenhouse Vines | Decoration | Wall Adjacent | all | 1–3 | 0 | 1.5 | 1 | Greenhouse |
| Wine Racks | Decoration | Wall Adjacent | all | 2–4 | 2 | 1.8 | 1 | Wine Cellar |
| Wine Barrels | Decoration | Wall Adjacent | all | 3–6 | 3 | 1.4 | 1 | Wine Cellar |
| Cellar Cobwebs | Decoration | Corner (2.2 m up) | all | 1–2 | 0 | 2 | 0.8 | Wine Cellar |
| Map Table | Interactable | Center | all | 1 | 0 | 4 | 1 | Map Room |
| Chart Shelves | Decoration | Wall Adjacent | all | 1–2 | 0 | 2 | 1 | Map Room |
| Map Room Candles | Light | Corner | all | 1–2 | 0 | 2 | 1 | Map Room |
| Gas Vents | Decoration | Anywhere | all | 2–4 | 2 | 2.5 | 1 | Gas Chamber |
| Reading Chairs | Decoration | Beside Tables | all | 2–4 | 0 | 0 | 1 | Library, Prison |
| Library Rug | Decoration | Center | Built | 1 | 0 | 3 | 0.9 | Library, Map Room, Gallery |
| Throne Carpet | Decoration | Rows | Built, Ruins | 6–8 | 0 | 0 | 1 | Throne |
| Crypt Urns | Decoration | Corner | all | 2–4 | 0 | 0.6 | 0.9 | Crypt |
| Treasure Gold | Decoration | Corner | all | 1–3 | 0 | 1.5 | 0.9 | Treasure, Vault |
| Kitchen Shelves | Decoration | Wall Adjacent | all | 1–2 | 0 | 1.7 | 1 | Kitchen |
| Flour Sacks | Decoration | Corner | all | 1–3 | 0 | 0.8 | 0.8 | Kitchen |
| Barracks Table | Decoration | Center | all | 1 | 0.8 | 3 | 0.9 | Barracks |
| Barracks Stools | Decoration | Beside Tables | all | 2–4 | 1.5 | 0 | 1 | Barracks |
| Resting Benches | Decoration | Wall Adjacent | all | 2 | 1.5 | 3 | 1 | Rest |
| Resting Plants | Decoration | Corner | Built | 2–4 | 0 | 3 | 0.8 | Rest |
| Portal Braziers | Light | Flanking | all | 2 | 0 | 0 | 0.95 | Exit |
| Boss Statues | Decoration | Wall Adjacent | Built, Ruins | 2–4 | 1 | 4 | 0.85 | Boss |
| Boss Rubble | Decoration | Wall Adjacent | all | 0–2 | 1 | 4 | 0.6 | Boss |
| Summoning Circle | Light | Center | all | 1 | 0 | 4 | 0.7 | Boss, Mini Boss |
| Battle Remains | Decoration | Anywhere | all | 1–3 | 1.2 | 3 | 0.9 | Boss, Mini Boss, Arena, Colosseum |
| Guardian Statues | Decoration | Wall Adjacent | Built, Ruins | 2–3 | 1 | 3 | 0.9 | Mini Boss |
| Arena Weapons | Decoration | Wall Adjacent | all | 1–3 | 1 | 3 | 0.9 | Arena, Colosseum |
| Arena Crates | Decoration | Corner | all | 1–3 | 1 | 0.9 | 0.7 | Arena |
| Landing Statues | Decoration | Corner | Built, Ruins | 0–2 | 1.5 | 3 | 0.75 | Entrance, Exit, Stairs Up, Stairs Down |
| Landing Benches | Decoration | Wall Adjacent | Built, Ruins | 0–1 | 1.5 | 3 | 0.7 | Entrance, Exit, Stairs Up, Stairs Down |
| Landing Urns | Decoration | Corner | Built, Ruins | 1–3 | 0 | 0.6 | 0.7 | Entrance, Exit, Stairs Up, Stairs Down |
| Landing Banners | Decoration | Wall Adjacent | Built | 1–2 | 1.5 | 2.5 | 0.75 | Entrance, Exit, Stairs Up, Stairs Down |
| Portal Runestones | Light | Wall Adjacent | all | 2–3 | 1 | 3 | 0.9 | Entrance, Exit |
| Obelisks | Light | Corner | all | 2–4 | 0 | 3 | 0.6 | Mini Boss, Exit |
| Runestones | Light | Corner | all | 1–2 | 0.5 | 3 | 0.7 | Shrine, Puzzle |
| Floating Books | Light | Wall Adjacent | all | 1 | 0.8 | 3 | 0.7 | Library, Laboratory, Secret |
| Arcane Orbs | Light | Corner | all | 1–2 | 0 | 3 | 0.8 | Laboratory, Map Room |
| Ritual Circle | Light | Center | all | 1 | 0 | 4 | 0.9 | Gambling |

Ordinary rooms (by purpose, see above):

| Entry | Kind | Placement | Per area | Per 100 cells | Spacing | Chance | Area tag |
|---|---|---|---|---|---|---|---|
| Storage Shelves | Decoration | Wall Adjacent | 1–3 | 3 | 1.7 | 1 | Storeroom |
| Stacked Crates | Decoration | Corner | 2–4 | 3 | 0.9 | 0.9 | Storeroom |
| Stored Barrels | Decoration | Corner | 1–4 | 2 | 0.8 | 0.85 | Storeroom |
| Grain Sacks | Decoration | Corner | 1–3 | 0 | 0.8 | 0.7 | Storeroom |
| Guard Table | Decoration | Center | 1 | 1.2 | 3 | 1 | Guardroom |
| Guard Stools | Decoration | Beside Tables | 2–4 | 3 | 0 | 1 | Guardroom |
| Guard Weapons | Decoration | Wall Adjacent | 1–2 | 1.5 | 2 | 1 | Guardroom |
| Guard Banner | Decoration | Back Wall | 1 | 0 | 2 | 0.7 | Guardroom |
| Guard Supplies | Decoration | Corner | 1–2 | 2 | 0.9 | 0.6 | Guardroom |
| Beds | Decoration | Wall Adjacent | 1–3 | 3 | 1.4 | 1 | Quarters |
| Bedroom Rug | Decoration | Center | 1 | 0 | 3 | 0.8 | Quarters |
| Bedroom Table | Decoration | Wall Adjacent | 1 | 0 | 3 | 0.6 | Quarters |
| Bedroom Chair | Decoration | Beside Tables | 1 | 0 | 0 | 1 | Quarters |
| Bedroom Shelf | Decoration | Wall Adjacent | 1 | 0 | 2 | 0.6 | Quarters |
| Dining Tables | Decoration | Center | 1 | 1.5 | 3.5 | 1 | Dining |
| Dining Benches | Decoration | Beside Tables | 2 | 3 | 0 | 1 | Dining |
| Hearth | Light | Back Wall | 1 | 0 | 4 | 0.85 | Dining |
| Dining Chandelier | Light | Center | 1 | 0 | 4 | 0.8 | Dining |
| Dining Barrels | Decoration | Corner | 1–3 | 0 | 0.8 | 0.8 | Dining |
| Study Shelves | Decoration | Wall Adjacent | 2–3 | 2 | 1.6 | 1 | Study |
| Study Rug | Decoration | Center | 1 | 0 | 3 | 0.9 | Study |
| Desk | Decoration | Center | 1 | 0 | 3 | 1 | Study |
| Desk Chair | Decoration | Beside Tables | 1 | 0 | 0 | 1 | Study |
| Study Candles | Light | Anywhere | 1–2 | 0 | 2.5 | 1 | Study |
| Chapel Statue | Decoration | Back Wall | 1 | 0 | 3 | 1 | Chapel |
| Chapel Carpet | Decoration | Rows | 4–7 | 0 | 0 | 0.8 | Chapel |
| Pews | Decoration | Rows | 4 | 6 | 0 | 1 | Chapel |
| Chapel Candles | Light | Flanking | 2 | 0 | 0 | 1 | Chapel |
| Chapel Banners | Decoration | Wall Adjacent | 2 | 2 | 2.5 | 0.75 | Chapel |
| Tombs | Decoration | Rows | 2 | 4 | 0 | 1 | Burial |
| Burial Urns | Decoration | Corner | 2–3 | 0 | 0.6 | 0.9 | Burial |
| Burial Candles | Light | Anywhere | 1–2 | 1 | 2.5 | 1 | Burial |
| Burial Cobwebs | Decoration | Corner (2.2 m up) | 1–2 | 0 | 2 | 0.8 | Burial |
| Workbenches | Decoration | Wall Adjacent | 1–2 | 1.5 | 2.2 | 1 | Workshop |
| Workshop Table | Decoration | Center | 1 | 0 | 3 | 0.7 | Workshop |
| Workshop Shelves | Decoration | Wall Adjacent | 1–2 | 1 | 1.7 | 1 | Workshop |
| Workshop Crates | Decoration | Corner | 1–3 | 0 | 0.9 | 0.9 | Workshop |
| Fallen Stones | Decoration | Anywhere | 1–3 | 3 | 2.2 | 1 | Collapsed |
| Collapsed Rubble | Decoration | Wall Adjacent | 1–3 | 2 | 1.8 | 1 | Collapsed |
| Old Bones | Decoration | Anywhere | 0–2 | 0 | 2 | 0.8 | Collapsed |
| Old Cobwebs | Decoration | Corner (2.2 m up) | 1–3 | 0 | 2 | 0.9 | Collapsed |

Floor style props (*Area Tag* set, so only in areas those layouts tag; *Gallery* and *Niche* are the galleries and burial
niches of catacombs):

| Entry | Kind | Placement | Per area | Per 100 cells | Spacing | Chance | Area tag |
|---|---|---|---|---|---|---|---|
| Street Lamps | Light | Wall Adjacent | 1–2 | 3 | 6 | 1 | Street |
| Carts | Decoration | Wall Adjacent | 0–1 | 0.5 | 8 | 0.5 | Street |
| Plaza Well | Point Of Interest | Center | 1 | 0 | 5 | 0.6 | Plaza |
| Market Stalls | Decoration | Anywhere | 2–4 | 2 | 3.5 | 0.9 | Plaza |
| Plaza Lamps | Light | Corner | 2–4 | 0 | 5 | 1 | Plaza |
| Ruined Walls | Decoration | Anywhere | 2–4 | 2 | 2.5 | 1 | Ruin |
| Hoard Gold | Decoration | Anywhere | 6–12 | 1 | 2.2 | 1 | Den |
| Dragon Bones | Decoration | Off Path | 1–2 | 0 | 6 | 1 | Den |
| Den Stalactites | Decoration | Anywhere | 3–6 | 1 | 4 | 1 | Den |
| Hive Egg Sacs | Decoration | Wall Adjacent | 0–2 | 1 | 2.5 | 0.7 | Hive |
| Hive Fungus | Light | Wall Adjacent | 0–2 | 1 | 3 | 0.8 | Hive |
| Brood Eggs | Decoration | Anywhere | 3–6 | 2 | 2 | 1 | Brood |
| Brood Fungus | Light | Wall Adjacent | 1–3 | 1 | 3 | 1 | Brood |
| Star Motes | Light | Anywhere | 1–3 | 1 | 4 | 1 | Platform |
| Island Crystals | Light | Wall Adjacent | 0–2 | 1 | 4 | 0.6 | Island |
| Gallery Burial Shelves | Decoration | Wall Adjacent | 1–2 | 7 | 2.6 | 1 | Gallery |
| Gallery Urns | Decoration | Wall Adjacent | 0–1 | 1.5 | 3 | 0.6 | Gallery |
| Gallery Bones | Decoration | Anywhere | 0–1 | 2 | 4 | 0.7 | Gallery |
| Gallery Cobwebs | Decoration | Corner (2.2 m up) | 1–3 | 0 | 2 | 0.7 | Gallery |
| Niche Burial Shelves | Decoration | Wall Adjacent | 1–2 | 4 | 2.6 | 0.9 | Niche |
| Niche Burial Urns | Decoration | Corner | 1–3 | 0 | 0.6 | 0.7 | Niche |
| Niche Burial Candles | Light | Anywhere | 1 | 0 | 2.5 | 0.7 | Niche |
| Niche Cobwebs | Decoration | Corner (2.2 m up) | 1–2 | 0 | 2 | 0.7 | Niche |

Floor modifier props (*Modifiers* set, so only on those floors):

| Entry | Kind | Placement | Styles | Per area | Per 100 cells | Spacing | Chance | Modifier |
|---|---|---|---|---|---|---|---|---|
| Lava Pool | Hazard | Off Path | Cavern, Ruins | 0–1 | 1.6 | 5 | 0.9 | Molten |
| Spore Vent | Hazard | Off Path | all | 0–1 | 0.8 | 6 | 0.8 | Overgrown |
| Roots | Decoration | Wall Adjacent | all | 0–2 | 2.5 | 1.5 | 0.9 | Overgrown |
| Glowcaps | Light | Anywhere | all | 0–2 | 1.5 | 3 | 0.9 | Overgrown |
| Ice Crystals | Light | Wall Adjacent | all | 0–2 | 1.8 | 3 | 0.9 | Frozen |
| Dark Cobwebs | Decoration | Corner (2.2 m up) | all | 0–2 | 0 | 2 | 0.6 | Darkness |
| Giant Roots | Decoration | Off Path | all | 0–1 | 0.8 | 6 | 0.7 | Overgrown |

**Fill Missing Role Props** (on by default): when a profile has its own prop table, whatever that table has no entry for
gets the built-in entries above, so rooms are never empty with an older table: every special room (Library, Armory,
Prison, Crypt, Laboratory, Garden, Throne, Trap Room, Vault, Shrine, Rest, Nest, Gambling, Kitchen, Gallery, Barracks,
Colosseum, Greenhouse, Wine Cellar, Map Room, Gas Chamber), the boss, mini-boss and arena rooms, the entrance, exit and
stairs, every purpose of ordinary rooms, every floor style tag (Street, Plaza, Ruin, Den, Hive, Brood, Platform, Island,
Gallery, Niche), corridor lights (with the table's own torch prefab), things for niches, the swinging logs and every floor
modifier. What it adds has no prefab, so it shows the built-in models. (The props browser lists them behind your own entries: *Change It* takes a copy of one into the
table; *Tools* writes all of them into it.)

Default loot: Chest (weight 1, tier 0, wall), Ornate Chest (0.5, tier 1, progress ≥ 0.4), Urn (0.7, tier 0, corner,
built/ruins). They drop from the Item Drop Manager's Chest / Breakable tables until you give them tables of their own.

### Traps with your own prefabs

The built-in traps are working objects (`DungeonHazard` floors: spikes, fire jets, lava, vents; `DungeonBladeTrap`
pendulums and logs; `DungeonDartTrap` dart walls; pressure plates). For your own art:

1. Make a prefab with the trap's **mesh only** (no script needed). Pivot at the base; a pendulum's first child is the
   pivot and its lowest mesh the blade.
2. In DungeonProps, add (or edit) an entry with **Kind = Hazard**, the **Prefab**, and the **Placeholder** whose
   behaviour it should get (Spike Trap, Fire Jet, Blade Trap, Dart Trap, Lava Pool...). Keep **Add Mechanics** on.
3. At build time the prefab gets the placeholder's components (with their values) and a trigger fitted to its mesh.
   Components already on the prefab are kept: put your own `DungeonHazard` on it to set everything by hand.
4. **Trap** (on the entry) ▸ *Override Trap*: damage, damage type, element, who it hurts, always on / cycle, active
   and safe seconds, hit interval, swing period / volley interval and knockback — for prefabs and placeholders alike.
5. Where it can appear: the entry's **Roles** (Trap Room...), **Placement** (Corridor, Anywhere, Off Path...),
   **Styles**, **Modifiers**, floors and progress, **Chance** and counts — as for any prop.
 Default encounters: Placeholder Mob (cost 1, packs of 1–3), Placeholder Brute (cost 3, progress ≥ 0.3,
tier 1), Placeholder Boss (boss, cost 10, tier 2).

## 7. Tables

| Table | Entry fields |
|---|---|
| **Encounter** (`DungeonEncounterTable`) | **Enabled** (off = kept, but not used), Name, Prefab (NavMeshAgent of the profile's agent type), Placeholder, Boss, Weight, Cost, Pack Size, Pack Radius, Min/Max Floor, Progress, Styles, Roles (empty = any area except Entrance, Rest and landings), Clearance, Tier. The inspector's **Import** copies the world's `SpawnableMob` list (prefab, weight, rarity, pack behaviour; biome and height preferences don't apply underground). |
| **Loot** (`DungeonLootTable`) | **Enabled**, Name, Prefab, Placeholder, Add Mechanics, **Drop Table**, **Roles**, Weight, Tier, Progress, Styles, Placement, Min/Max Floor |
| **Prop** (`DungeonPropTable`) | Name, Kind, Prefab, **Variants** (more versions of it; each placed one gets one of them, the same on the server and all clients), Placeholder, **Pattern** (how several are arranged), Add Mechanics, **Trap** (overrides), **Drop Table** (breakables), Placement, **Around**, **Free Top**, Roles, Area Tag, **Role Or Tag**, **Types** (kinds of dungeon), **Layouts** (kinds of floors), **Place Last**, Styles, Modifiers, Main Path (Any / Only / Off), Chance, Per Area, Per Hundred Cells, Spacing, Away From Mobs, Progress, Min/Max Floor, Height Offset, Scale, Light Colour/Range (primitives) |

Profile › Population also has *Default Loot*, *Default Props* and *Placeholder Mobs* (use the built-ins when a table
is missing or a mob has no prefab).

## 8. Example

A Medium room (70 cells) on floor 1 of a difficulty-1 dungeon at progress 0.5, on the main path, role None:

- area difficulty = 1.2 × (0.75 + 0.25) = 1.2;
- budget = 2.2 × 70 / 100 × 1.2 × 1 × 1 = **1.85** → 1, plus 1 more with 85 % chance;
- with the defaults: probably 1 pack of 1–2 Placeholder Mobs (cost 1 each). The Brute (cost 3) doesn't fit a budget
  of 2.

The same room as an **Arena** (×2.2): budget 4.07 → 4 (5 with 7 % chance), e.g. a Brute plus a mob, or 1–3 packs of
small mobs.

## 9. Performance

Linear in cells × entries per floor, with spatial hashes for the spacing tests. Floors run in parallel.
*Max Placements Per Floor* (700) caps the worst case, which matters for the build step as each placement becomes a
GameObject. A floor whose rooms would hold more gets a little less of everything (first fewer crates and bones, then
fewer shelves) instead of empty rooms at the end of the list; mobs, chests, keys and traps keep a quarter of the limit
for themselves.

## 10. Debugging

Dungeon Studio › *Test* (or the Dungeon Preview window): the buttons **Mobs**, **Chests**, **Traps...** and **Props** show where everything stands. A click on a room shows it from
inside, what it is, and what is in it; from there one button leads to its settings.

| Symptom | Cause | Fix |
|---|---|---|
| Report: "No player spawn could be placed" (retry) | the entrance room is too cramped (all cells near walls/doors) | raise Entrance Size |
| No mobs at all | encounter table empty and *Placeholder Mobs* off; entries' Roles/Styles/Progress exclude everything; Encounter Density 0 | check the table filters |
| Mobs right at the spawn | not possible within Safe Radius; if Safe Radius is small, raise it | Safe Radius |
| Too many mobs deep down | Difficulty Per Floor, depth chain, Arena multiplier | lower Encounter Density or Difficulty Per Floor |
| Loot always tier 0 | progress/difficulty low, higher tiers' Progress ranges exclude early rooms | check tiers and progress ranges |
| Props missing in template rooms | template *Allow Population* off | enable it |
| A special room is empty | own prop table without entries for it and *Fill Missing Role Props* off | turn it on, or *Tools ▸ Take All Built-In Props Into The Table* in the props browser |
| Boss/puzzle loot not visible | it is dormant until the room's event completes | kill the boss / solve the puzzle |
| Torches too dense | Per Hundred Cells high, Spacing low | lower density / raise spacing |
| My prefab stands half in the wall or away from it | its pivot is not at the middle of its base, or its front is not +Z | fix the pivot (the prefab is measured with its own size, so it then fits by itself) |
| My shelves stand alone instead of in a row | *Pattern* is Auto and the *Placeholder* is something else | set the Placeholder to what it is (Bookshelf), or Pattern to Row |
| Fewer props than the entries ask for | no free place that keeps the ways through the room open, or the floor is near its limit | bigger rooms; a smaller *Clear Way*; raise Max Placements Per Floor |
| Rooms too full, too much to draw | — | lower *More For Theme Props*, or Theme Props off; single ones: *Switch It Off* in the props browser |
| Something of the theme I don't want | it comes by itself | an entry of the same name with Chance 0 (*Switch It Off*) |
| Books on my shelf can't be read | the prefab has no `BookShelf`, or no boards | *Find Its Boards* in the props browser |
| Things on my table can't be taken | the prefab has no `LooseThings` | *What Players Can Take › Find It* in the props browser |
| Players carry off too much | — | *Things ▸ How Much Is There*, or *What Players Can Take › Nothing* on single props |
| A new built-in prop no longer appears | an entry of your table is meant for the same rooms, so *Fill Missing Role Props* adds nothing there | *Keep Them* in the props browser |
| Ordinary rooms look plain | Purposes ▸ Chance low, or a prop table without entries for them and *Fill Missing Role Props* off | raise it / turn it on |
| I want the old random scatter back | — | Population ▸ Arrange Furniture off, Purposes ▸ Chance 0 |
