# Dungeon 11 — Editor Tools and Testing

**Scripts:** `CustomEditor/DungeonEditor/` (windows, inspectors, menus, `Tests/`), `CustomEditor/Common/` (what all of them
draw with), `CustomEditor/InventoryManager/ItemDropEditors.cs` (drop tables), `CustomEditor/Books/` (shelves and books),
`CustomEditor/Caves/` (caves).

- [1. I want to…](#1-i-want-to)
- [2. Dungeon Studio](#2-dungeon-studio)
- [3. Rooms](#3-rooms)
- [4. Props](#4-props)
- [5. Chests, mobs and drop tables](#5-chests-mobs-and-drop-tables)
- [6. The look](#6-the-look)
- [7. The built-in models as prefabs](#7-the-built-in-models-as-prefabs)
- [8. Things placed by hand](#8-things-placed-by-hand)
- [9. Manager, portals, caves](#9-manager-portals-caves)
- [10. Setup menus](#10-setup-menus)
- [11. Dungeon Preview window](#11-dungeon-preview-window)
- [12. Automated tests](#12-automated-tests)
- [13. What was verified, and how](#13-what-was-verified-and-how)
- [14. Tuning workflow](#14-tuning-workflow)

---

## 1. I want to…

| I want to… | Where |
|---|---|
| make a dungeon | **Tools › SimpleMovements › Dungeon › Dungeon Studio…**: choose one of the 17 kinds |
| see what my settings do | the map beside every page of the Studio; click a room to look into it |
| know what is wrong | the Studio's *Overview*, or the profile's inspector: every problem with a button that puts it right |
| have more libraries, no puzzles, two bosses | Studio › *Rooms* |
| draw a room myself | Studio › *Rooms* › *Room Plans*: paint it, cell by cell |
| have more, fewer or other props; use my own models | Studio › *Props* |
| say what chests, urns and mobs drop | Studio › *Chests*, or select a Drop Table |
| put my mobs in | Studio › *Mobs*: drop their prefabs there |
| change walls, colours, fog, doors, gates | Studio › *Look* |
| choose its theme song, the mood of floors and rooms, the sound of its doors | Studio › *Sound* ([Sound](../Audio/README.md)) |
| say which books stand on the shelves | Studio › *Books* |
| say what players can take along, and how much of it there is | Studio › *Things*; for one prop: *Props* › *What Players Can Take* |
| say what a jar holds, what bread stills, which swords hang on the racks | **Tools › SimpleMovements › Inventory › Everyday Things** ([Inventory 14](../Inventory/14-Everyday-Things.md)) |
| have other plants grow in a cave | the cave's *Cave Mining Stage* › *What Grows There* |
| have wider corridors, higher rooms, more floors | Studio › *Floors* |
| have fewer locked doors, traps, ambushes | Studio › *Rules* |
| use a built-in barrel, door or window in a scene of my own | **Tools › SimpleMovements › Dungeon › Built-In Models…** |
| make a chest, door, lever or shelf of a model I have | add its component; its inspector finds the lid, the leaf, the handle, the boards ([§8](#8-things-placed-by-hand)) |

Everything works with Undo. Nothing has to be filled in: what you leave empty is built in.

## 2. Dungeon Studio

**Window › SimpleMovements › Dungeon Studio** (or *Tools › SimpleMovements › Dungeon*, or *Open In The Dungeon Studio* on a profile, a manager or
a portal). Everything about a dungeon in one window: pages at the left, the settings in the middle, and at the right a map of a
real dungeon made from them, which follows every change. With no dungeon chosen it shows pictures of the 17 kinds to begin with.

| Page | What is on it |
|---|---|
| **Overview** | the kind of dungeon (*Change It*), what it is made of (look, props, chests, mobs, books: open, choose or make each), a summary in words, and what is wrong or missing |
| **Floors** | which layouts, how often each; how many floors; sizes; ceiling heights with a drawing; how wide corridors and doorways are; stairs, way in, way out |
| **Rooms** | the special rooms, what ordinary rooms are for and how they are furnished, sizes and shapes, painted room plans |
| **Props** | everything that stands, lies and hangs in it, in pictures |
| **Things** | whether players can take along what lies about and gather what grows, how much of it is there, and a list of all of it in the dungeon on the map, with its worth and weight |
| **Chests**, **Mobs** | which there are, how many, where |
| **Look** | the theme: materials, light, fog, doors, architecture, your own floor and wall pieces |
| **Sound** | its theme song, floors and rooms that sound different, the music of fights, doors and traps; a button to hear each |
| **Books** | which books its shelves hold, and an example shelf |
| **Rules** | locks, gates, waves, traps, chasms, floors with a twist, building and speed |
| **Test** | the map large, any room from inside or above, what is in it, the figures of this dungeon, and *Many Dungeons*: does it always work? |

- **The map:** click a room to see its name, what is in it, and the room itself as the game builds it. Drag to look around, click the picture to
  walk with the arrow keys. *Settings Of It* and *Props Of It* lead to the page where that room is made.
- **Another** shows another dungeon from the same settings. The seed can be typed on the *Test* page.
- **Build In Scene** builds the dungeon into the open scene, *Take Out* removes it again.
- A coloured dot beside a page means that something there needs a look.

The same settings, one group below the other, are in the **inspector of a DungeonProfile**. *All Fields* at its end shows every
field under its own name, for those who know them from [12](12-Configuration-Reference.md).

## 3. Rooms

**Special rooms** (*Rooms › Special Rooms*; the profile's *Roles*): a list with a picture of each, its chance and where it is. Tick
one off and it is not used; *Add* offers all kinds there are. The chosen one shows its settings in words ("one of the last rooms before the
exit"), the shapes it may have, and what stands in it.

**Ordinary rooms**: how many get a use (storeroom, guardroom, chapel…) and how common each is.

**Room plans** (a `RoomTemplate` of the kind *Shape Mask*). Its inspector is a painter:

| Do | It does |
|---|---|
| choose *Floor*, *Pillar*, *Door* or *Nothing* and drag | paints cells. Hold Shift for a whole rectangle |
| *Mirror* | paints both sides at once |
| *New Shape* | begins with a ready-made one: round, cross, octagon, horseshoe, a hall with rows of pillars, a nave with an apse… |
| *Turn*, *Mirror*, *Trim*, *+* / *-* | turns it, mirrors it, cuts empty edges off, adds or takes rows |
| *Use It For…* | says which rooms of which dungeon have this shape |

It says what would not work: no way in, a part that cannot be reached, a door that is not at the edge, a passage too narrow for mobs. For a
room that is a **prefab of your own** (*My Own Prefab*) the doors are ticked at the edge of its picture from above. A painted room gets the walls,
floor and pillars of the dungeon's theme, or its own. How rooms are fitted into a floor: [06](06-Roles-and-Templates.md).

## 4. Props

The list shows everything of the dungeon with pictures: the entries of your prop table and, behind them, what the dungeon adds by itself (built-in props for the
rooms your table has nothing for, and the props of its theme). Search by name, or by a room: *library*. Filter by room and by place.

- **Change a built-in one:** choose it and press *Change It*. A copy goes into your table and takes its place; *Switch It Off* takes it out of the
  dungeon. Without a table of its own the dungeon gets one first (*Make A Table*).
- **Your own model:** drop a prefab on the list, or on a prop to use it instead of the built-in one. Several prefabs = one of them each
  time. What it is and where it belongs is guessed from its name and its shape, and can be changed.
- **It is measured.** A model that lies on its side, floats, has its pivot in a corner or stands with its back to the room gets a note, and *Make A Copy
  That Fits* makes a prefab that is right. Your model is not touched.
- **Where It Goes** says in words what each place means (*against the walls: its back against a wall of the room, facing in*). *On Furniture* and
  *Around Another Thing* put things on tables and round campfires.
- **What It Does:** a prefab can behave like a built-in kind: a chest that opens, a barrel that breaks, a shelf with real books (*Find Its Boards*), a trap.
- **What Players Can Take:** pictures of the mugs, bottles and herbs on it and what each turns out to be (a click shows it among the *Everyday Things*). *Nothing* makes a prop
  mere decoration, *The Prop Itself* lets players take it as a whole. A small prefab whose name says what it is (*Apple_02*) can be taken at once.
- *Fill What Is Missing* (*Rooms › Ordinary Rooms*) stays as it was: built-in props only for rooms and corridors your table has nothing for. The list says when an entry of yours keeps
  built-in ones away, with a button that keeps them.

More about how props are chosen and placed: [08](08-Population.md).

## 5. Chests, mobs and drop tables

- **Chests** (`DungeonLootTable`): what players open or break, with pictures, where each stands and how often; *How Many Chests* says how many
  there are in a treasure room, from a boss, in dead ends. An entry can be switched off without losing it.
- **Mobs** (`DungeonEncounterTable`): drop your mob prefabs on it. Whether one is a boss, hunts in packs or counts for much is guessed from its name and its health.
  *Add › The Mobs Of The Open World* takes them from the terrain in the open scene. The list says when no boss is there, or no mob for a kind of floor.
- **Drop tables** (`ItemDropTable`, [Inventory 12](../Inventory/12-Item-Drops.md)): a row for every item with its icon, how often it is
  drawn in percent, how many, and at which tiers. Drop items or whole folders on it, or press *Add Items…* to choose them with a search field.
  *What Comes Out* shows what a player really finds, for any tier.
- **Item Drop Manager:** who drops what when nothing else is said (chests, urns, mobs, elites, bosses), and *Where An Item Comes From*.

## 6. The look

The inspector of a `DungeonTheme`, or *Look* in the Studio: a real room of your dungeon on top, which changes with every setting, from inside or from above, in
the light of the game or bright.

| Section | What is in it |
|---|---|
| **Look Like…** | takes the colours, light and fog of one of the 17 kinds |
| **Walls, Floors, Ceilings** | materials; without any: plain colours |
| **Light And Air** | torches, portals, ambient light, fog (*about 96 m* = how far one sees), and what floats in the air |
| **Doors, Portals, Levers…** | a prefab for each. Empty = the built-in one, shown in the picture. *Make One* makes a prefab of it that you can change. A door that is turned the wrong way, or too large, says so and *Fix* puts it right |
| **On The Walls** | your own plinths, cornices, half columns, arches, windows… Without any, every kind of dungeon has architecture of its own (*Built-In Pieces*) |
| **Your Own Floor And Wall Pieces** | the tile kit: rooms put together from modular pieces |

*Shown In* chooses the dungeon the room comes from. Details: [09](09-Meshing-and-Build.md).

## 7. The built-in models as prefabs

**Tools › SimpleMovements › Dungeon › Built-In Models…** shows everything the dungeons bring along, about 300 kinds in several versions each, in
the colours of any kind of dungeon (*Colours Of*) or of your theme.

- **Drag** a picture into a scene, a theme or a table: it becomes a prefab.
- *Save As Prefab*, *Save All Versions*, *Make Prefabs Of These …* make them without placing them.
- They work like in a dungeon: chests open, barrels break, shelves hold real books, doors swing, traps hurt.
- They are kept in `Assets/Dungeon Models/<kind of dungeon>/<group>`, meshes and materials included, and are yours to change. One that is there already is used again and never
  overwritten unless you ask for it.

You need none of them for a dungeon: it makes its models itself. They are for scenes of your own, and to begin with when you want something slightly different.

## 8. Things placed by hand

Chests, doors, gates, levers, pressure plates, keys, traps, shrines, nests, platforms, shelves: each has an inspector that begins with what it is in one line, then what is
wrong with it (*Players cannot aim at it: it has no collider* — *Add One*), its own settings in words, and at the end *Everything*: every field under its own name.

- **Any model works.** A chest finds its lid, a door its leaf (or two), a lever its handle, a swinging blade its pivot, by their names or their place; or choose the part
  yourself. The slider in the picture moves it, to see whether it goes the right way.
- **What it sets in motion** (levers, plates, traps, shelves): *+ Something* lists every gate, door and trap of the open scene with what it can do ("Iron Gate — opens"). Or
  drop it there.
- **In Generated Dungeons:** which dungeons use this prefab, and a button that puts it into one, at the right place (the door to the doors, the barrel to the props).

Shelves and their books have a guide of their own: [ReadableBooks](../../ReadableBooks/README.md#shelves). Several shelves at once:
**Tools › SimpleMovements › Books › Make Shelves Of The Selected Models**.

## 9. Manager, portals, caves

| Inspector | Shows |
|---|---|
| **DungeonManager** | which dungeon, which one of them (seed, size, difficulty…), what its exit does, what rests in the world meanwhile, whether mobs come back; what is wrong, with buttons. In Play mode: progress, another one, send me in, bring me back |
| **Portal** | what is behind it (one dungeon, one of several, or a scene), how hard, who goes in, linked portals, when it closes; lets the terrain spawn it |
| **Caves** ([Caves](../Caves/README.md)) | the resource table with a chart of what lies how deep, the cave settings, the cave entrance |

The terrain's `EndlessTerrain` inspector also has *Add Portal Prefab* and recommended portal settings (see
[Terrain 17](../Terrain/17-Editor-Tools.md)).

## 10. Setup menus

| Menu (**Tools › SimpleMovements › Dungeon**) | What it does |
|---|---|
| **Dungeon Studio…** | the window of [§2](#2-dungeon-studio) |
| **Add Dungeon Manager To Scene** | a DungeonManager object in the open scene (for testing without portals) |
| **Create Default Setup…** | asks for a folder and creates: `DungeonTheme`, `DungeonLoot` (default loot copied in), `DungeonProps` (the built-in prop set, to change), `DungeonEncounters` (empty: drop your mobs on it), `Template_PillaredHall` (Shape Mask example), `Template_LegacyRoom` (legacy RoomBehaviour example), `DungeonProfile` wired to all of them, a **Dungeon Manager prefab**, and a **World Portal prefab** pointing at that manager |
| **Create Dungeon Type › …** (17 kinds) | the same complete setup, with the profile set to that type ([15 §2](15-Types-Special-Rooms-Mechanics.md#2-dungeon-types)) and the theme's colours and atmosphere to match; asset names start with the type |
| **Built-In Models…** | the window of [§7](#7-the-built-in-models-as-prefabs) |
| **Create World Portal Prefab…** | builds a ready portal prefab (stone frame, glowing surface, light, trigger box, `Portal` wired to a Dungeon Manager prefab) with its two materials, and offers to add it to the scene's `EndlessTerrain` portal list |
| **Open Preview** | opens the Dungeon Preview window |
| **Tools › SimpleMovements › Validate › Dungeon Portals** | checks the whole terrain → portal → dungeon chain of the open scene (below) |

### Validate the dungeon portals

```mermaid
flowchart TD
    A["Validate ▸ Dungeon Portals"] --> B{"TerrainGenerator in scene?"}
    B -- no --> E1["error"]
    B -- yes --> C{"EndlessTerrain with a Viewer?"}
    C -- no --> E2["error"]
    C -- yes --> D["Bake NavMesh off → warning<br/>Portal Settings problems → errors<br/>Mob Settings problems → warnings"]
    D --> F["each portal prefab: Portal component problems,<br/>then CheckDungeon: profile present?<br/>no Theme / no Encounter table / no Roles → warnings"]
    F --> G["Spawn Chance low → warning (tip for testing)"]
    G --> H{"'Player' tag defined? a Player in the scene<br/>with a CharacterController or Rigidbody?"}
    H --> R["dialog + console report:<br/>Everything needed is in place /<br/>Usable, with warnings / N problems to fix"]
```

## 11. Dungeon Preview window

**Window › SimpleMovements › Dungeon Preview** (or *Open Preview*): the *Test* page of the Studio in a window of its own. It makes dungeons
**without entering Play mode**.

```mermaid
flowchart TD
    A["pick a Profile"] --> B["size, seed (‹ ›, Another), floors,<br/>one layout only, difficulty"]
    B --> C["CompiledProfile + DungeonPipeline<br/>(in the background)"]
    C --> D["map of every floor"]
    D --> E["coloured by: Rooms · The Way In · Ceilings ·<br/>Ground · Width · Walls · Zones"]
    D --> F["shown on it: Names · Way · Mobs · Chests · Traps · Props"]
    D --> G["click a room: what is in it, and the room<br/>itself, built as in the game"]
    C --> H["figures: rooms, way to the exit, mobs, chests,<br/>times, warnings"]
    C --> I["Build In Scene / Take Out"]
    A --> J["Many Dungeons: up to 2000 seeds"]
```

| Coloured by | Shows |
|---|---|
| Rooms | what the rooms are (entrance, exit, boss, treasure, rest…) |
| The Way In | walking distance from the floor's arrival: green is near, purple far, red can't be reached |
| Ceilings | floor-to-ceiling height: dark = low, bright = tall; vaults show as gradients |
| Ground | floor heights (cave relief, ramps): blue is low, yellow is high |
| Width | distance to the nearest wall: dark is narrow, open spaces are bright |
| Walls | masonry, ruins, natural rock |
| Zones | hybrid zones |

Floor tabs show each floor's layout and twist (e.g. "2: Caverns (Flooded)"). Keys are yellow, vault doors white, gates cyan, plates purple and
shortcut doors green.

**Many Dungeons** makes many seeds and says: how many worked and how often one had to be made anew, average and longest time (one thread), floors per dungeon, areas
per floor, loops, dead ends, length of the main path, how many things are in them, the mix of layouts, and the first failures with
their reasons. Use it after changing a profile to see whether generation stays reliable.

## 12. Automated tests

In `CustomEditor/DungeonEditor/Tests` and `CustomEditor/Books/Tests` (Edit Mode, **Window › General › Test Runner**). They compile only when the Unity Test Framework is
installed (`UNITY_INCLUDE_TESTS`).

`DungeonGenerationTests`:

| Test | Checks |
|---|---|
| `EveryStyleProducesTraversableDungeons` | every style (13) × 8 seeds × sizes: every area reachable from its floor's arrival (crossing teleporters and platforms), departure reachable, link landings walkable |
| `MixedDungeonsHaveEntranceExitBossAndSpawn` | 15 mixed dungeons: spawn and portals valid, main path from floor 0 to the last floor, exactly one boss room |
| `SameSeedSameDungeon` | two generations of the same Large request have identical fingerprints |
| `MeshesAreBuilt` | mesh data for every floor, every link meshed on its lower floor |
| `EveryDungeonTypeGenerates` | every dungeon type (17) × 4 seeds: traversable, locks safe |
| `LocksNeverCutAnythingOffAndKeysAreReachable` | 30 dungeons: with every vault door and shortcut closed, only vault cells become unreachable, and every key can be reached |
| `CeilingsAreTallAndFitBetweenFloors` | headroom ≥ Min Headroom everywhere, ceilings below MaxCeiling, the tallest rooms above 8 m, floor spacing makes room |
| `AmbushMobsWaitInWaves` | ambush rooms' mobs are hidden in waves 1+ and the room has its event controller |
| `FloorsNeverOverlap` | every type, 3 floors: wherever the floor below has open space, the floor above (its ground or its chasm's bottom) stays above that space's ceiling |
| `TowerIsOneContinuousSpiral` | tower dungeons: one spiral flight per pair of floors, each continuing the one above, one doorway per floor |
| `JumpsAndChasmsHoldTogether` | islands and astral floors: a chasm with depth, every teleporter pair has two ends, every moving platform has a track between two ledges, traversable |
| `SpecialRoomsGetTheirMechanics` | 60 large dungeons: cellar levers open secret doors, valves shut gas chambers, altar rewards have their altar, pit fights have a hidden champion, sleepers are in barracks |

`DungeonFurnishingTests` (8 dungeon types × 3 seeds):

| Test | Checks |
|---|---|
| `FurnitureIsNotInWallsDoorwaysOrOtherFurniture` | no solid prop of a built room reaches into a wall, a doorway or another solid prop |
| `FurnitureNeverClosesAWay` | with every solid prop as an obstacle, every area is still reachable, and keys, chests and levers can be walked up to |
| `IslandsAreNeverCutOffFromTheirPlatforms` | the same on islands over the void, where one steps off a platform or out of a portal |
| `ThingsOnWallsHaveAWallBehindThemAndHangingThingsACeiling` | torches, banners, paintings: rock right behind their back; chandeliers, stalactites, blades: not under a shaft |
| `RoomsAreNotBare` | things per ordinary room, share of rooms with one or none, boss / entrance / exit / stairs / drop rooms with nothing |
| `OrdinaryRoomsAreSomething` | rooms have purposes, and what makes them (beds, shelves, pews, weapons) |
| `AnOlderPropTableStillFurnishesEveryRoom` | *Fill Missing Role Props* adds what an own table lacks, after its own entries |
| `BossRoomsAreAmongTheBiggest` | most boss rooms are among their floor's three biggest |
| `DoorsStandInTheMiddleOfWallsAndWideOnesAreWhole` | most doors sit mid-wall; double doors have two level halves |
| `StairsAreLit` | a light in or near every stair landing |
| `ThingsInCavesStandOnTheGround` | cave props stand on the real ground, not in the rock |
| `NothingClosesAWayInCaves` | with every solid prop, chest and nest in the way (half a meter for whoever walks past), every cell of the caves is still reached |
| `TexturesAreNotSqueezed` | cave floors: every triangle shows its texture at 0.5–1.05 of its size |
| `NothingStandsBeforeAPortal` | the step before the entrance and exit portals is free over their whole width |
| `HeightsAreWhereTheMeshIs` | `GridSurface` (what hangs from ceilings and stands on floors asks it) agrees with every floor and ceiling triangle to a centimeter |
| `KeysPlacedByHandOpenDoorsWithTheirNumber` | keys and vault doors outside a generated dungeon belong together by their Key Id |
| `TripwiresHitWhoeverTripsThem` | every wire has launchers, one of them right over it |

`DungeonPassageTests`:

| Test | Checks |
|---|---|
| `DoorwaysAreTwoCellsWide` | passages and doorways are at least as wide as *Min Passage Width* asks for |
| `BroadMobsGetToEveryRoom` | every room can be reached by something broad, all furniture in place |
| `PlayersGetToEveryRoomAndAllTheyUse` | the package's player (1.16 m wide with its skin) gets into every room, and to within 2 m of every chest, key, lever, plate, altar, portal and shelf with books |
| `WhatClosesAPassageClosesAllOfIt` | gates, vault doors and shortcut doors fill the whole passage, however wide it is |
| `PassagesAsNarrowAsAskedForStillWork` | one cell wide, as it was before, still makes a dungeon that works |

`DungeonThemePropTests` — the props of the themes and the models themselves:

| Test | Checks |
|---|---|
| `EveryKindOfDungeonHasPropsOfItsOwn`, `EveryModelIsSomewhere` | each of the 17 kinds has its own; no model is left unused |
| `ThemePropsLeaveEverythingElseWhereItWas` | with and without them, everything else stands in the same place |
| `NoFloorHasMoreThanItsLimits` | *Max Props Per Floor* and the limit of theme props hold |
| `FloorsGetTheLookOfTheirLayout` | a cave in a cathedral has the props of a cave |
| `EntriesOfOnesOwnJoinIn`, `AnEntryWithTheSameNameTakesThePlaceOfAThemeProp`, `EveryPresetIsRecognized` | own entries add to the theme's, replace one of them, or switch it off |
| `EveryModelFitsTheRoomItTakes`, `TheSameVersionIsTheSameModel` | no model is larger than what is kept free for it; every player sees the same one |
| `WhatIsOnTheTablesStandsOnThem`, `TheDragonSleepsOnItsHoard` | things on furniture stand on it; the den has its hoard |
| `EverythingPlayersUseCanBeAimedAt` | chests, herbs, shrines, shelves…: every version of every model has something the player's aim can hit |

| File | Checks |
|---|---|
| `DungeonBookTests` | whatever shows books holds real ones that can be aimed at, read and taken; the same books for every player; taken books are gone for everybody; the books go with the dungeon; libraries have shelves |
| `DungeonDoorTests` | every kind has its own doors, they fill their doorways, both leaves swing to one side, the same for every player |
| `DungeonWallTests` | every kind has its own wall pieces, they keep to their place, leave the doorway free, change nothing about the rooms, and stay away where the theme has its own |
| `DungeonFitTests` | prefabs with a *Dungeon Fit* fill their passage or hang from any ceiling, and the planner knows how large they become |
| `DungeonHingeTests` | lids, leaves, handles and blades of any model are found, and turn the right way |
| `DungeonRoomTests` | painted rooms are used, rooms grow for them, what is switched off is left out |
| `LooseThingsTests` | whatever lies loose on a model is one whole part of it, a real item with a picture of its own, and within reach; taking one takes nothing else and leaves nothing hanging in the air; the same seed finds the same; the switches count; the herbs of the deep grow in caves only; in the open world a place remembers what was gathered there |
| `WrittenBookTests`, `BookShelfTests` | nothing is wrong in the files of the written books (yours too); the same number is the same book everywhere; shelves, boards, gaps ([ReadableBooks](../../ReadableBooks/README.md)) |

## 13. What was verified, and how

The dungeon system is developed outside Unity. Every file compiles against the Unity reference assemblies (editor and player). The generation, analysis,
population and meshing code is run headless (a UnityEngine math shim under .NET 8), the tests above too; the windows and inspectors are opened,
clicked through and looked at in a stand-in for the editor's IMGUI. The first version's figures (`Procedural/Dungeon/README.md`):

| Check | Result |
|---|---|
| 60 seeds × each style + 60 mixed (360) + 48 stress cases (9-floor huge, 12-floor deep, 1-floor, legacy-prefab mazes, role templates) | all 408 valid; the 360 regular ones on the first attempt |
| Independent invariants (every area reachable, doors framed, slopes walkable, ceilings ≥ 2.4 m, corridors open only into their two areas, shafts sealed except at landings, landings walkable, one boss, no mobs in the safe zone, main path spans all floors) | 0 violations |
| Determinism (sequential, repeated, parallel on worker threads) | identical |
| Mesh watertightness: 213,994 random rays from inside every area | 0 escaped; 5 hit a back face (hairline pinch points where two corridors touch only diagonally) |
| Tile kit | one wall per edge (1,180 of 1,180), no duplicates |
| Timing (headless, one thread) | generation typically 50–150 ms per dungeon; meshing ~12 ms |

Since the wide passages: 71,790 rooms of all 17 kinds (40 seeds each), 99.9 % reached by ways at least 3 m wide, the rest by a single place of one cell beside a stair shaft;
at least 1.2 m between the furniture everywhere.

**Not verifiable outside Unity — check in the editor:** how materials look in your render pipeline; NavMesh baking and
NavMeshLink behaviour on stairs with your agent settings; your CharacterController on the stair ramps; mob prefabs
spawning on the NavMesh; frame-time spikes on your hardware (tune *Frame Budget Ms* and *Mesh Chunk Cells*).

The package also ships two reference images in `Procedural/Dungeon/Docs~/` (`sample_floors.png`, `sample_3d.png`).
The `~` suffix makes Unity ignore the folder.

## 14. Tuning workflow

1. Open the **Dungeon Studio** and choose a kind of dungeon.
2. Look at the map beside the page while you change one group at a time (floors, rooms, props, chests, mobs, rules).
3. Click rooms: is there room to fight, does the boss's hall look like one?
4. *Test › Many Dungeons* with 100 or more. Aim for no failures and about 1.0 attempts per dungeon.
5. **Build In Scene** to walk around in the real thing, with your materials.
6. Play through a world portal. Watch *Generation Stats* ("Dungeon: …" rows) and the Profiler.
