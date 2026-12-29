# Dungeon 13 — Debugging Guide

## 1. Tools to reach for first

| Tool | Where | Shows |
|---|---|---|
| **Dungeon Studio › Overview** | Window › SimpleMovements › Dungeon Studio | what is wrong with a dungeon or missing, each with a button that puts it right |
| **Dungeon Studio › Test** (or the **Dungeon Preview** window) | Window › SimpleMovements | the map of every floor (rooms, distance, ceilings, ground, width, walls, zones), the way, what is placed, any room from inside, report — no Play mode |
| **Many Dungeons** | on the same page | success rate, retries, timings, areas, loops, dead ends over many seeds; the first failures with reasons |
| **Build In Scene** | Dungeon Studio, Dungeon Preview | the real geometry in the editor |
| **Dungeon Portals** | Tools › SimpleMovements › Validate | the terrain → portal → dungeon chain |
| **Portal / DungeonManager inspectors** | Inspector | what is missing; status, progress and test buttons in Play mode |
| **Generation report** | Profile › Validation › Log Report, or `DungeonManager.LastReport` | per-stage ms, warnings, failed attempts |
| **Generation Stats** | Window › SimpleMovements › Generation Stats | "Dungeon: <stage>" timings, "Dungeons generated" |
| **Unity Profiler** | Window › Analysis | "Dungeon Worker" threads, the builder's main-thread frames |
| **Edit Mode tests** | Test Runner | traversability, bosses, determinism, meshes |

## 2. How to isolate a problem

```mermaid
flowchart TD
    A["Something is wrong"] --> B{"Does the portal react at all?"}
    B -- no --> P["Validate ▸ Dungeon Portals:<br/>trigger, PlayerStatusController (or Player tag), CharacterController/Rigidbody,<br/>profile or manager, cooldown"]
    B -- yes --> C{"Does generation succeed?<br/>(Failed event, console error)"}
    C -- no --> D["read the failed attempts in the report<br/>→ reproduce the seed in the Preview"]
    C -- yes --> E{"Visible in the Preview (layout)?"}
    E -- yes --> F["layout/roles/population settings:<br/>change one group, count many dungeons again"]
    E -- no --> G{"Only after building (geometry, NavMesh, mobs)?"}
    G -- yes --> H["theme, tile kit, Build settings,<br/>NavMesh agent type, prefabs"]
    G -- no --> I["runtime: session, streamer, respawns,<br/>your gameplay code"]
```

**Reproducing a dungeon:** every dungeon is fully determined by (request seed, size, difficulty, depth, floor count,
style override) and the profile. Read the seed from `DungeonInstance.Seed`, or tick *Log Report*: the first line reads
"Dungeon seed N (attempt k, seed M) …". The root object is named "Dungeon N" only when the request has no label
(portals label it "Dungeon (portal name)"). Enter the seed in the Preview with the same size and difficulty.

## 3. Problem catalogue

| Problem | Symptoms | Likely causes | What to inspect | Fix |
|---|---|---|---|---|
| **Portal does nothing** | walking in has no effect | no trigger collider; player not tagged; no CharacterController/Rigidbody; within 3 s of leaving; no profile | the Portal's inspector, Validate › Dungeon Portals | fix the reported item |
| **"no dungeon to build"** | console error on entering | neither a manager with a profile nor a portal profile | Portal fields | assign one |
| **Generation fails** | player returned, `Failed` event, error with reasons | every attempt failed: tiny floors for the anchors, a required role with impossible limits, blocked landings | report › Failed Attempts | see §4 |
| **Long wait before entering** | seconds of loading | Huge sizes, many floors, Playable Floors high, low Frame Budget | report timings, Generation Stats | smaller sizes, Playable Floors 1–2 |
| **Frame hitches while inside** | stutter right after entering | deeper floors still building; Frame Budget high; many tile-kit pieces or props | Profiler (main thread) | lower Frame Budget, Max Placements, kit piece count |
| **Unreachable room** | a room with no way in | should not happen (validated); a custom stage changed the grid after validation, or a prefab template without matching sockets | Preview Distance view | put custom stages before *AfterValidation*, check prefab sockets |
| **Player falls through the floor** | falls on arrival | colliders not assigned yet (custom code teleporting early); spawn inside a prefab room without colliders | `DungeonSession.Entered` timing, prefab colliders | teleport only on Ready; give prefab rooms colliders |
| **Too narrow** | large mobs, or a camera behind the player, don't fit through corridors, doors or between the furniture | *Min Passage Width* 1.5, or a small *Clear Way* | Studio › Floors › Corridors And Doors: Narrowest Way, Free Way In Rooms | 3 m and 1.8 m (the defaults); the NavMesh agent's radius below 1.4 m |
| **Player stuck on stairs** | can't climb | CharacterController slope limit below the stair slope (~31°) or step offset too small | controller settings | slope limit ≥ 35° or lower *Max Stair Slope* |
| **Cave slopes too steep** | sliding | controller slope limit < 28° | controller | raise it; or lower Floor Height Amplitude |
| **Mobs don't spawn** | empty dungeon | no encounter prefabs and Placeholder Mobs off; Bake NavMesh off; agent type mismatch; table filters exclude every area | table entries, Build › NavMesh Agent Type Id | fix filters, match agent types |
| **Mobs don't move / can't take stairs** | stand still | NavMeshAgent missing or of another agent type; NavMeshLink width | agent settings | match the agent type |
| **Mobs at the spawn** | attacked immediately | Safe Radius small; a custom spawner | Population › Safe Radius | raise Safe Radius |
| **No boss** | — | Boss rule removed or not Required; no Boss encounter entry (a boss room exists but stays empty) | Roles list, encounter table *Boss* flag | add a Boss entry |
| **Too dark / too bright** | — | theme atmosphere; torch density | Theme › Ambient, Fog; prop table | adjust |
| **Pink materials** | magenta surfaces | theme materials from another render pipeline | Theme materials | pipeline-matching materials or none (flat colours) |
| **Tile kit misaligned** | gaps, doubled or rotated walls | pivots/facing wrong; Cell Size ≠ Module Size | Theme tile-kit notes | follow the pivot rules in the tooltips |
| **Terrain visible in the dungeon** | hills through the ceiling | Dungeon Origin inside the world | Portal › Dungeon Origin | keep it at y = −10000 or lower |
| **World keeps streaming / weather inside** | chunks load above | world pause missed a custom component | DungeonManager › Pause While Inside | list your component |
| **Same dungeon from different portals** | — | same 8 m cell; forced Dungeon Seed | portal positions/seed | move the portal or change the seed |
| **Different dungeon from the same portal** | — | the portal's position changed; world seed changed; request seed 0 | Portal seed and position | set Dungeon Seed or keep positions stable |
| **Next Dungeon never ends** | endless chain | Exit Portal Action = Next Dungeon | DungeonManager | expected; use Complete Dungeon to finish |
| **Ceilings still low** | old heights after updating | the profile asset keeps its saved values (Classic 4 / 6.5 / 3.2 m) | Studio › Floors › Ceilings (they say how high everything gets) | click *Standard*, *Tall* or *Cathedral* there, or raise *Height Scale* |
| **Ceilings flat at one height** | tall rooms cut off | *Auto Floor Spacing* off and Floor Spacing too small (report warning "Floor spacing … is tight") | report warnings | turn Auto Floor Spacing on or raise Floor Spacing |
| **Very long stairs** | stair wells span most of a floor | tall presets raise the effective floor spacing (Cathedral ≈ 26 m) | inspector's effective spacing | raise *Max Stair Slope*, lower *Height Scale*, or use Tall instead of Cathedral |
| **No special rooms** | only boss/treasure/arena rooms | the profile's Roles list predates them, or they are switched off | Studio › Rooms | *Add* them there, or choose the kind of dungeon again |
| **Special rooms empty** | no furniture | own prop table and *Fill Missing Role Props* off | Population › Fill Missing Role Props | turn it on, or *Tools › Take All Built-In Props Into The Table* in the props browser |
| **Rooms sparser than expected** | few things in ordinary rooms | the profile keeps its saved *Max Placements Per Floor* (500); Purposes ▸ Chance low | Preview › Placements | raise it to 700; Chance 0.8 |
| **No doors in the doorways** | open archways everywhere | the profile was saved before there were built-in doors, and its theme has no *Door*; Door Chance 0; Min Passage Width of more than two cells | Studio › Floors › Corridors And Doors | switch *Built In Doors* on, or give the theme a *Door* |
| **My wall pieces look crowded, or the walls got decorated** | plinths, half columns, windows that are not yours | the built-in architecture | Theme › On The Walls › Built-In Pieces (Build › Built In Walls) | *If The Look Has None* or *Never* |
| **A book can't be read or taken** | nothing happens at a shelf | the shelf has no collider; *Can Be Taken* off; the model shows its own books | the shelf's inspector | it says what is missing, with a button |
| **A prop I don't want** | it comes back although it is not in my table | it is a prop of the theme | Studio › Props | choose it › *Switch It Off* |
| **Things float or stick in the wall** | own prefabs only | pivot not at the middle of the base, front not +Z | Studio › Props: a note beside it | *Make A Copy That Fits* |
| **Chandelier or pendulum in the ceiling / too low** | own prefabs only | no `DungeonFit` (Hang) on it | the prefab | add it: Height = the ceiling it was made for |
| **Lamps go dark in the distance** | torches far away are unlit | the lamp limiter | Build › Max Lamps Lit | raise it, 0 = all lit |
| **Room doors won't open** | players locked in | the room's event is running: mobs still alive (some may be out of sight), or a puzzle unsolved | `DungeonRoomEvent` / `DungeonPuzzle` state in the inspector | kill the remaining mobs; the gates also reopen when no living player has been in the room for *Leave Grace* (4 s), e.g. after a wipe |
| **Vault door won't open** | "Locked. The Vault Key must be somewhere on this floor." | the floor's key not yet picked up | Preview › Placements (key dot) | find the key; it is always reachable without the vault |
| **Shortcut door won't open** | "It doesn't open from this side." | it opens only from its far side | — | expected: reach it from the other side |
| **Mobs pop in** | mobs appear suddenly | ambush waves / rising crypts are dormant until players enter | Room event mode | expected; lower *Ambush Waves* or *Crypt Ambush Chance* |
| **Floor is dark / flooded / burning** | unusual floor | a floor modifier was rolled | Preview floor label, `DungeonInstance.ModifierOf(floor)` | Floor Modifiers › Chance 0 to disable |
| **Mobs walk through closed gates** | — | the NavMesh was baked with the barrier closed, or the agent ignores obstacles | barrier's NavMeshObstacle (carving) | barriers must come from the builder (it prepares them before the bake) |
| **Fell into a chasm and died** | death on an islands / astral floor | the last floor (Floor Below Else Death), or Chasm Fall = Death | Mechanics › Chasm Fall | Floor Below (back to the ledge on the last floor) |
| **Mobs don't follow across the void** | mobs stop at the edge | the NavMesh doesn't cross platforms, portals or bridges' gaps | — | expected: mobs keep to their island |
| **Teleporter does nothing** | standing on a pad | its partner (same link, same floor) is missing, or the player was sent less than Cooldown ago | `DungeonTeleporter.Partner` | keep both pads; wait 2.5 s |
| **Can't climb the vines** | — | no `PlayerMovementModel` on the player, or the input actions lack Jump / Movement / Crouch | player setup | add them |
| **Walls move by themselves** | passages close and open | a shifting floor (`DungeonShiftingFloor`) | Mechanics › Shifting Chance | expected; nothing is ever cut off; 0 to disable |
| **Arrows fire from the walls** | a click, then darts | a tripwire in the corridor | — | crouch to step over it |
| **A nest keeps spawning** | endless mobs | nests hatch until destroyed | `DungeonNest` | destroy it (weapons, or stand at it and use it) |
| **The map won't open** | Map key does nothing | the floor's map isn't revealed; the "Map" action is bound elsewhere | Key Bindings | find the floor's map room |

## 4. Reading generation failures

| Report message | Stage | Meaning | Fix |
|---|---|---|---|
| "No room for the entrance." / "No room for the exit." | MacroPlan | footprint too small for Entrance/Exit Size + margins | smaller rooms, larger size class |
| "No room for stairs between floors a and b." | MacroPlan | overlapping footprint too small for the well + landings | lower Footprint Variation / Edge Margin / Landing Size |
| "Floor N: the arrival cell lost its area." / "… lost its landing areas." | Layout | a (custom) strategy overwrote anchor cells | don't touch Fixed areas or Reserved cells |
| "Required role 'X' has no suitable area on floor N." | Roles | nothing fits even after relaxing | lower Min Cells, check floors |
| "The exit can't be reached from the entrance." | Roles | the cross-floor graph is broken (e.g. a custom stage removed connections) | — |
| "Floor N: <area> can't be reached …" | Validate | repairs disabled or exhausted | enable repairs / raise the limit |
| "<link> has a blocked landing." | Validate | a landing cell is not walkable | check custom stages / templates near landings |
| "The entrance room is too small." / "The exit room is too small." | Validate | < 9 cells | raise Entrance/Exit Size |
| "No player spawn could be placed." | Population | entrance room too cramped | raise Entrance Size |

Warnings (not failures): "could not route …" (a connection; reachability is still validated), "repaired access to …",
"template '…' doesn't fit …", "Floor spacing … is tight …", template parse errors.

## 5. Resetting state

| Situation | Do |
|---|---|
| Changed the profile in Play mode | the next `Generate` compiles it again (no cache to clear) |
| Stuck inside after an error | `DungeonSession.Exit(false)` restores everything |
| Clear a built dungeon | `DungeonManager.Clear()` (pooled objects are returned) |
| Preview shows old results | it follows changes by itself; after a change to a prefab press *Another* and go back with ‹ |
