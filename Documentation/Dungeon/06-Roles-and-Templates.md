# Dungeon 06 — Roles, Main Path and Room Templates

**Scripts:** `Stages/Roles/RolesStage.cs`, `Config/DungeonSettings.cs` (`RoleRule`), `Config/DungeonProfile.cs`
(`DefaultRoles`), `Config/RoomTemplate.cs`, `Stages/Layout/GridMazeLayout.cs` (`TemplateStamper` / `TemplateStamp`),
`Stages/Layout/SetPieces.cs`, `Stages/Roles/TemplateSpace.cs`, `Stages/Carve/CarveStage.cs` (`FitTemplates`),
`Stages/Roles/RoomPurposes.cs`.

**Editors:** the rooms list of a profile (`EditorTools/World/Dungeon/Studio/DungeonRoomList.cs`) and the room painter
(`RoomTemplateEditor.cs`), see [11](11-Editor-Tools-and-Testing.md).

---

## 1. Concept

After stage 3 the dungeon is a graph of anonymous areas. Stage 4 gives it **meaning**:

- **Main path:** the cheapest walk from the entrance (floor 0) to the exit (last floor), through stairs and drops.
- **Progress** (0 → 1): how far along that walk an area is. Areas on side branches inherit the progress of the
  main-path area they hang from.
- **Difficulty:** grows along the path.
- **Roles:** Boss, Treasure, Rest, Arena, Shrine, Secret or Custom, placed by designer rules such as "the boss at the
  end of the main path on the last floor" or "treasure in dead ends after 15 % progress".
- **Templates:** hand-made rooms (painted plans or prefabs) for a role. The rooms chosen for it grow until the template
  has its place.

Later stages read these values. Population scales mobs and loot by difficulty and progress, and props target roles
and tags. Gameplay code can query them through `DungeonInstance`.

## 2. Macro flowchart

```mermaid
flowchart TD
    A["RolesStage (whole dungeon, not per floor)"] --> B["BuildGraph: one node per area on every floor"]
    B --> B1["edges: connection (both ways) cost 1 + 0.05 × estimated length<br/>stairs (both ways) cost 1<br/>drop (down only) cost 4"]
    B1 --> C["Entrance = floor 0 arrival area<br/>Exit = last floor departure area"]
    C --> D["Depth = BFS hops from the entrance<br/>(drops only downwards)"]
    D --> E["Main path = Dijkstra entrance → exit"]
    E -- "no path" --> F["ctx.Fail → retry"]
    E --> G["main-path areas: OnMainPath,<br/>Progress = k / (n − 1)<br/>connections and links on the path flagged"]
    G --> H["branches: BFS from all main-path areas,<br/>BranchDepth, Progress = origin's progress"]
    H --> I["IsLeaf = degree ≤ 1, IsHub = degree ≥ 3<br/>Difficulty = floor difficulty × (0.75 + 0.5 × progress)"]
    I --> J["AssignRoles"]
```

Drops are allowed on the main path but discouraged (cost 4 vs 1). The main path is usually the stairs, but a drop is
used when it saves a long walk.

## 3. Assigning roles (micro)

```mermaid
flowchart TD
    A["rules: Required first, the others<br/>in the order of the list<br/>(switched off = left out)"] --> B["for each rule, for each floor f"]
    B --> C{"floor allowed?<br/>Last Floor Only, Min/Max Floor,<br/>Max Total not reached"}
    C -- no --> B
    C -- yes --> D["count = Per Floor roll<br/>Required: at least 1<br/>optional: 0 unless rand < Chance<br/>capped by Max Total"]
    D --> E["Choose(floor, rule, relax 0)"]
    E --> G{"found?"}
    G -- "no and Required" --> R["relax 1: ignore progress<br/>relax 2: + ignore placement<br/>relax 3: + ignore style<br/>relax 4: + ignore min cells"]
    R --> G2{"found?"}
    G2 -- no --> FAIL["ctx.Fail → retry the dungeon"]
    G2 -- yes --> GV
    G -- "no, optional" --> B
    G -- yes --> GT["TakeTemplate: one of the rule's templates<br/>with a place in or around the area (weighted),<br/>else a Large room grows"]
    GT --> GV["Give(area): Role, Tag<br/>Secret Entrance → its built corridors/doors become Secret"]
    GV --> D
```

### Choosing the area (micro)

An area the layout **hinted** for the rule's role (`Area.Hint`, e.g. the den's great cavern for the Boss) is taken
first when it passes the style and size filters. Rules with **Hidden Room** (the wine cellar) score ×8 on areas
that have a dead end beside them to hide: that dead end becomes a Secret room behind a lever-operated secret door.
In the roles graph drops cost 4 (one way) and climbs 6 (both ways); teleporters and moving platforms count as joins.

```mermaid
flowchart TD
    A["candidate = free area<br/>(no role, not an anchor room)"] --> B{"Placement = End Of Main Path?"}
    B -- yes --> C["the free main-path area with the<br/>highest progress (style and size permitting)"]
    B -- no --> D{"passes filters?<br/>progress in range · placement (Leaf / On / Off main path / Hub)<br/>· style · Min Cells"}
    D -- no --> X["skip"]
    D -- yes --> E["sizeScore from the area/average size ratio r:<br/>Large r² · Small 1/r² · Medium 1/(1 + |ln r|) · Any 1"]
    E --> F["score = weight × sizeScore × (0.6 + 0.8 × rand)<br/>× 6 if one of the rule's templates has a place there<br/>× 8 for a Hidden Room rule with a dead end beside the area"]
    F --> G["keep the highest score"]
```

## 4. Default role rules

| Rule | Required | Per floor | Max total | Floors | Progress | Placement | Size | Min cells | Styles | Chance | Notes |
|---|---|---|---|---|---|---|---|---|---|---|---|
| **Boss** | yes | 1 | 1 | last only | — | End Of Main Path | Large | 30 | any | — | the dungeon's climax; 10 m vaulted ceiling; locks until the boss dies |
| **Treasure** | — | 0–2 | — | any | 0.15–1 | Leaf (dead end) | — | — | any | 0.85 | rewards exploration |
| **Rest** | — | 0–1 | — | any | 0.3–0.85 | On Main Path | Small | — | any | 0.5 | no mobs (role multiplier 0) |
| **Arena** | — | 0–1 | — | any | 0.2–0.9 | On Main Path | Large | 50 | any | 0.45 | mob budget × 2.2; 8 m ceiling; locks until cleared |
| **Shrine** | — | 0–1 | — | any | — | Off Main Path | — | — | Built, Ruins | 0.4 | altar (blessing); 7 m vaulted |
| **Secret** | — | 0–1 | — | any | — | Leaf | Small | — | Built, Ruins | 0.3 | *Secret Entrance*: reached through a hidden door |

Then the **special rooms** (`DungeonProfile.SpecialRoomRules`, also appended to an older profile with
Studio › *Rooms* › *Add*): Guardian, Vault, Trap Gauntlet, Puzzle, Ambush, Library, Armory, Prison, Crypt, Laboratory,
Garden and Throne — each optional, 20–40% per floor. Their rules, contents and mechanics are in
[15 Types, Special Rooms and Mechanics](15-Types-Special-Rooms-Mechanics.md#3-special-rooms).

**Where the mini boss comes from.** There is no separate "mini boss room" switch; three things put a mini boss in:

| Source | Where to change it |
|---|---|
| The **Guardian** role rule (role *MiniBoss*; called "Guardian (Mini Boss)" in new profiles): a room with one elite that locks until it dies | DungeonProfile ▸ Roles ▸ the rule named *Guardian* — lower its Chance / Per Floor, or delete it |
| **Throne** rooms also place an elite (on the throne) | DungeonProfile ▸ Roles ▸ *Throne* |
| The **roaming mini boss**: an elite that wanders the floor, independent of roles | DungeonProfile ▸ Mechanics ▸ *Roaming, shifting floors, traps* ▸ **Roamer Chance** (0.35 per floor by default; 0 = never) |

**A boss gets a hall.** *End Of Main Path* looks at the last six free rooms of the main path (not too far from the end)
and takes the grandest of them, the later the better. A built room picked by a rule with *Size* = **Large** then grows
into the rock around it, before any corridor is carved: a boss's room to 72 cells, the others (guardian, arena, throne, pit
fight) to 56, as far as there is space (three cells of rock are left to its neighbours, or one where that is not to be had). Shrines,
fountains and other rooms without a size of their own avoid closets under 16 cells when there is something better.

**Ordinary rooms** (no role) get an everyday purpose at the end of this stage — storeroom, guardroom, quarters, dining
room, study, chapel, burial room, workshop, collapsed room — as their *Tag*; see
[08 §6](08-Population.md#what-ordinary-rooms-are-roompurposes).

Anchor areas already carry roles from stage 2: Entrance, Exit, StairsUp, StairsDown, DropSource, DropLanding.
Catacomb galleries (area kind Corridor) never take a role.

### Role rule fields

| Field | Meaning |
|---|---|
| Name, Role, Tag | what to assign; `Custom` roles use the name (or Tag) so props and code can target them |
| Enabled | off = the rule is left out (it keeps its settings) |
| Required | must be placed (relaxes filters, otherwise fails the attempt) |
| Per Floor, Max Total | how many per floor / in the whole dungeon (−1 = no limit) |
| Min Floor, Max Floor, Last Floor Only | where it may appear |
| Progress | range along the main path (0 = entrance, 1 = exit) |
| Placement | Any, Leaf, On Main Path, Off Main Path, Hub, End Of Main Path |
| Size, Min Cells | Any/Small/Medium/Large preference and hard minimum |
| Styles | Built / Cavern / Ruins |
| Chance, Weight | chance per floor for optional rules; relative score |
| Templates | room templates: the room gets the shape of one of them ([§5](#5-room-templates)) |
| Secret Entrance | built corridors into it become secret passages (only off the main path) |
| Ceiling Height, Vaulted | the room's own ceiling (meters, × Height Scale; 0 = the normal room / hall height) and an arched ceiling ([07 §3](07-Carve-Validate-Analysis.md#3-heights--how-floor-and-ceiling-heights-are-calculated)) |
| **Pieces** | the rooms' own building pieces: floor tile, wall segment, ceiling tile, door frame, pillar (see *Room pieces* below) |

## 5. Room templates

A `RoomTemplate` asset is an authored room, in one of two modes:

| Mode | How it's defined | Geometry |
|---|---|---|
| **Shape Mask** | a painted plan (the inspector paints it; it is saved as text: `.` floor, `P` pillar, `D` door socket, `#`/space outside; north row first) | generated like any room |
| **Prefab** | your prefab covering *Footprint* cells, with door *Sockets* (side + cell; optional child objects shown when a socket is used/unused), *Pivot* (Center / South-West / North-West corner), *Offset* | the prefab brings its own floor, walls and colliders |

Other fields: *Role* and *Tag* given to the area, *Weight*, *Styles*, *Ceiling Height* (0 = default), *Allow
Population* (mobs/loot/props inside), *Legacy Room Behaviour* (old 7 × 7 RoomBehaviour rooms with a door in the middle
of each side, opened with `RoomBehaviour.UpdateRoom`).

```mermaid
flowchart TD
    A["Templates come from:<br/>role rules (Templates) and Maze settings"] --> B["CompiledProfile: TryGetPlan → TemplateInfo<br/>(width, height, floor, pillars, sockets)<br/>invalid / prefab missing → warning, skipped"]
    B --> C{"used by"}
    C -- "Grid Maze" --> D["stage 2: TemplateStamper stamps the template<br/>as a whole block (area.TemplateApplied)"]
    C -- "a required rule at the<br/>End Of Main Path (the boss)" --> S["stage 2: SetPieces stamps it in front of the exit,<br/>before the other rooms are placed; the exit is sealed:<br/>the only way out leads through it"]
    C -- "any other role" --> E["stage 4: TemplateSpace looks for a place<br/>on the area's own cells, else in the rock around it"]
    E -- "no place" --> G["the room keeps its own shape"]
    E -- found --> F["the area gains the cells it needs<br/>(TemplateIndex, TemplateOrigin)"]
    F --> H["stage 5: FitTemplates: area cells → rock, TemplateStamp.Apply<br/>(template floor, pillars, sockets)"]
    D --> I["corridors enter through the sockets,<br/>straight on (router step cost)"]
    S --> I
    H --> I
    I --> J["build: Shape Mask → generated meshes<br/>Prefab → prefab placed at the footprint,<br/>socket children toggled, Prefab cells left empty by the mesher"]
```

**When a painted room is used.** A template doesn't have to fit into a room the layout happened to make:

* **The boss's hall** (any rule that is *Required* and at the *End Of Main Path*) gets its place before the floor is
  filled, 2–9 cells in front of the exit, and the exit can only be reached through it. This works for the layouts Rooms,
  BSP, Caverns, Hybrid, Grid Maze, Citadel and Catacombs. Towers, undercities, hives, islands, dens and the void have a
  place of their own for the boss: there the template is only used when it fits.
* **Every other role** prefers rooms with a place for one of its templates (score × 6). The room grows into the rock around
  it as far as the template needs, keeps three cells of rock to its neighbours where it can (at least one), and never
  closes a way a passage could have taken. Caves, pillared halls and anchor rooms don't grow: a template has to fit inside
  them.
* **Doors** are made at the sockets, two cells wide when the template has floor beside them. When a socket can only be
  reached through a gap narrower than *Min Passage Width*, a painted room gets a door in a better wall instead. (A room
  prefab is always entered at its sockets.)

### Room pieces (walls, floors, ceilings, doors, pillars)

Instead of a whole room prefab, give a role or a template the **pieces** it is built from; the generator lays them on
the room's cells, so any size and shape of room gets them:

| Where | Field | Applies to |
|---|---|---|
| DungeonProfile ▸ Roles ▸ a rule ▸ **Pieces** | Floor Tile, Wall Segment, Ceiling Tile, Door Frame, Pillar, Module Size, Wall Prefab Height | every room of that role (a Kitchen with tiled walls, a Crypt with carved stone) |
| Room Template (Shape Mask mode) ▸ **Pieces** | the same | rooms using that template (wins over the role's pieces) |
| DungeonTheme ▸ Tile Kit | the same pieces | every other room (optional) |

* Each empty piece falls back to the theme's tile kit, else to the generated geometry: a role can bring only its own
  walls and keep the generated floor.
* Pieces follow the tile kit rules: one module square (Module Size, 0 = the theme's), pivot at the base centre, walls
  facing +z into the room, with colliders. Wall segments are stretched to the room's wall height (Wall Prefab Height
  says how tall the prefab is).
* Profile ▸ Build ▸ **Use Tile Kit** must be on. The generated floor / walls / ceiling / door frames are left out only
  on the cells that get a piece. Doorways between two rooms take the pieces of the room they open into.
* Prefab mode templates bring their own geometry and ignore pieces.

## 6. Example

A 3-floor dungeon whose main path passes 14 areas: floor 0 has 5, floor 1 has 5 and floor 2 has 4.

- Area *k* on the path has progress k / 13. The 7th (k = 6) has 0.46.
- A dead-end room hanging off the 7th inherits progress 0.46. On floor 1 (difficulty 1.2) its difficulty is
  1.2 × (0.75 + 0.5 × 0.46) = 1.18.
- Boss: the last free main-path area on floor 2 with ≥ 30 cells, before the exit room.
- Treasure: up to 2 per floor, 85 % chance, in leaves with progress ≥ 0.15. Larger leaves score no better
  (size preference Any).

## 7. Performance

A graph of at most a few hundred nodes. Dijkstra and BFS are negligible.

## 8. Debugging

| Symptom | Cause | Fix |
|---|---|---|
| Report: "Required role 'Boss' has no suitable area…" (then retries) | no free area ≥ Min Cells even after relaxing; only anchor rooms on the last floor | lower Min Cells; larger size class; more room coverage |
| Report: "Required role … was not placed (check its floor limits)" | Min/Max Floor exclude every floor | fix the floor limits |
| No treasure rooms | few dead ends (open floors add loops) or Chance low | raise Dead End Share / Chance |
| Template never appears | wrong styles; invalid plan (no door, two parts); a dungeon full of caves; no rock around the rooms | the template's inspector says what is wrong with the plan; tick *Caverns* in its styles; fewer rooms per floor |
| Secret room reachable without a secret door | it was on the main path (secret entrance is skipped there) or connected by a tunnel/breach | expected; Secret rule Styles default to Built/Ruins |
