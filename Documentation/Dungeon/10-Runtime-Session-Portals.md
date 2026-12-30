# Dungeon 10 — Runtime: Session, Portals and Gameplay API

**Scripts:** `World/Dungeon/Portals/Portal.cs` (world portal), `Runtime/DungeonSession.cs` (`DungeonSession`,
`DungeonWorldPause`, `DungeonAtmosphere`), `Runtime/DungeonManager.cs` (+ `DungeonWorkers`), `Runtime/DungeonPortal.cs`,
`Runtime/DungeonInstance.cs`, `Runtime/DungeonFloorStreamer.cs`, `Runtime/Encounters/DungeonRespawnDirector.cs`,
`Runtime/Traps/DungeonHazard.cs`, `Runtime/Doors/DungeonSecretDoor.cs`, `Runtime/Objects/DungeonFlicker.cs`, `Runtime/Encounters/DungeonSpawned.cs`.
Terrain side: `PortalSpawner`, `WorldSpawnRegistry` ([Terrain 15](../Terrain/15-Portals-and-Mobs.md)).

---

## 1. Concept

| Component | Lives on | Job |
|---|---|---|
| **Portal** (world) | a portal prefab in the open world | detects the player, builds a `DungeonRequest`, calls `DungeonSession.Enter` |
| **DungeonSession** (static) | — | moves the player between world and dungeon; pauses/resumes the world; never leaves controls disabled |
| **DungeonManager** | a prefab instantiated at the dungeon origin (or a scene object) | generation on a worker, building on the main thread, events |
| **DungeonInstance** | the built dungeon's root | the gameplay API: spawn, floors, areas, roles, walkability, depth, spawned objects |
| **DungeonPortal** | the entrance/exit portals inside | hands the player back to the session (leave, complete, go deeper) |
| **DungeonFloorStreamer** | dungeon root | keeps only the floors near the player active |
| **DungeonRespawnDirector** | optional, on the manager | brings mobs back over time |
| **DungeonHazard / DungeonSecretDoor / DungeonFlicker / DungeonSpawned** | spawned objects | traps, hidden passages, flame lights, placement info |

## 2. Portal → dungeon → world (full sequence)

```mermaid
sequenceDiagram
    participant Pl as Player
    participant WP as World Portal
    participant S as DungeonSession
    participant WPa as DungeonWorldPause
    participant M as DungeonManager
    participant Wk as Worker thread
    participant B as DungeonBuilder
    participant I as DungeonInstance
    Pl->>WP: OnTriggerEnter (a player's Combat Entity)
    WP->>WP: guards (not inside, not entering, cooldown over, profile set)
    WP->>S: Enter(player, BuildRequest(), manager, profile, origin, ReturnPose)
    S->>S: remember return pose, controls off
    S->>M: ResolveManager (scene manager, or prefab instantiated at the origin, or new)
    S->>WPa: Pause (EndlessTerrain, WeatherSystem, SpawnerManager off, world spawners paused)
    S->>M: Generate(request)
    M->>M: CompiledProfile.Compile
    M->>Wk: Pipeline.Generate + DungeonMeshing.BuildAll
    Wk-->>M: layout + mesh data (or error)
    M->>B: Build (time-sliced)
    B-->>M: Playable (first floors ready)
    M-->>S: Ready(instance)
    S->>Pl: teleport to spawn + 1 m, facing into the room
    S->>S: DungeonAtmosphere.Apply(theme), controls on, InDungeon
    WP->>WP: OnEntered: close the site if CloseAfterEntering
    Pl->>I: plays, the floor streamer follows the player
    Pl->>S: steps into a DungeonPortal, UsePortal
    S->>M: Cancel + Clear (teardown, pooled objects returned)
    S->>S: restore atmosphere
    S->>WPa: Resume (exactly what was paused)
    S->>Pl: teleport back in front of the world portal, controls on
    S-->>WP: Exited(completed), site closes if CloseAfterCompleting and completed
```

### The world portal (`Portal`)

```mermaid
flowchart TD
    A["OnTriggerEnter"] --> B["FindPlayer: tagged ancestor<br/>(prefers the CharacterController object)"]
    B -- none --> X["ignore"]
    B --> C{"Should Instantiate Dungeon?"}
    C -- no --> SC["scene mode: DontDestroyOnLoad(player), load Scene To Load<br/>(its DungeonManager with Generate On Start places the player)"]
    C -- yes --> D{"InDungeon or IsEntering<br/>or re-entry cooldown?"}
    D -- yes --> X
    D -- no --> E{"a profile available?<br/>(Portal profile or manager's profile)"}
    E -- no --> ERR["LogError, ignore"]
    E -- yes --> F["BuildRequest:<br/>seed = Dungeon Seed or FromWorldPosition(world seed, position)<br/>size = Dungeon Size, difficulty = Dungeon Difficulty<br/>(spawner difficulty when placed by a PortalSpawner)"]
    F --> G["ReturnPose: Return Distance (2.5 m) away from the portal<br/>on the player's side, snapped above the terrain"]
    G --> H["DungeonSession.Enter"]
    H --> I["OnEntered: site rules<br/>CloseAfterEntering → close now<br/>CloseAfterCompleting → close on Exited(true)"]
```

| Portal field | Default | Meaning |
|---|---|---|
| Should Instantiate Dungeon | on | dungeon mode (off = load a scene) |
| Dungeon Manager | — | **recommended**: the manager prefab from *Create Default Setup* (instantiated per visit and destroyed after) |
| Dungeon Profile | — | the kind of dungeon; overrides the manager's profile. One of the two is required |
| Dungeon Origin | (0, −10000, 0) | where the dungeon is built — far below the world |
| Dungeon Seed | 0 | 0 = derived from the world seed + portal position (stable per portal) |
| Dungeon Size | Medium | size class |
| Dungeon Difficulty / Use Spawner Difficulty | 1 / on | difficulty; spawned portals use the spawner's distance-based difficulty |
| Player Tag | Player | **fallback only**: players are recognised by their Combat Entity (any character with a `PlayerStatusController`), so every player of a multiplayer game can enter and the one who entered is sent |
| Bring Party Within | 0 m | party members of the entering player within this distance travel with them (0 = only the player who entered) |
| Return Distance | 2.5 m | where the player comes back (outside the trigger) |
| Despawn Time / random range | 0 | 0 = the portal stays |
| Scene To Load / Position | — | scene mode only |

The portal adds a trigger box around its renderers if it has no trigger collider. The player needs a
CharacterController or a Rigidbody, otherwise trigger events don't fire.

**Several players.** `DungeonSession` keeps the list of players inside (`DungeonSession.Participants`,
`IsParticipant`, `NearestParticipant`): the player who entered and the party members who came with them. They are
placed around the spawn, only participants can use the dungeon's portals, the whole group leaves (or goes deeper)
together and everyone returns around the world portal. Floors with any participant stay active; secret doors open
for any player; respawns keep away from every player; traps hurt every player (see
[Inventory 09 §6](../Inventory/09-Teams-Factions-and-Targeting.md)).

## 3. Entering and leaving (state machine)

```mermaid
stateDiagram-v2
    [*] --> World
    World --> Entering: Enter() (portal)
    Entering --> InDungeon: Ready (first floors playable)
    Entering --> World: Failed (all attempts failed / build exception)
    InDungeon --> World: Exit(false) entrance portal
    InDungeon --> World: Exit(true) exit portal, Complete Dungeon
    InDungeon --> Entering: Next Dungeon exit portal (same manager, request.Next())
    World --> World: re-entry blocked for 3 s after leaving
```

What each transition does:

| Transition | Actions |
|---|---|
| **Enter** | remember the return pose (not when switching to the next dungeon), controls off, resolve the manager, pause the world (first entry only), subscribe to Ready/Failed, `Generate` |
| **Ready** | teleport to `PlayerSpawn` + *Spawn Lift* (1 m, the player drops onto the floor), apply the theme atmosphere, controls on, `Entered` event |
| **Failed** | clear (destroy an owned manager), restore atmosphere, resume the world, teleport back, controls on, `Failed` event |
| **Exit** | same as Failed, then the `Exited(completed)` event |

**Controls:** `SetControls` toggles the player's `PlayerMovementController` and `CharacterController`. **Teleport**
disables the CharacterController while moving and calls `Physics.SyncTransforms`.

### Runs: several groups, one scene per dungeon

Every group that steps into a portal gets a **`DungeonRun`** (`DungeonSession.Enter` returns it): its manager, request,
scene, participants, where each one returns to, its checkpoint, `State` (Entering / Inside / Ended) and an `Ended(run,
how)` event (`Left`, `Completed`, `Failed`). `DungeonSession.Runs` lists them; `RunOf(player)`, `RunOf(dungeon)` and
`RunAt(component)` find one. The older static members (`InDungeon`, `Current`, `Participants`, `Checkpoint`,
`Exit(bool)`) answer for the **local player's run**; `RunStarted`, `RunEntered` and `RunEnded` fire for every run.

| Mode | When | Where the dungeon is | World | Runs at once |
|---|---|---|---|---|
| **Classic** (default) | `DungeonScenes.Enabled` off | at the portal's *Dungeon Origin* (y = −10 000) in the current scene | paused while inside | one |
| **Own scenes** | `DungeonScenes.Enabled` on (the hub world turns it on) | a scene created for the run, in its own **slot**, with its **own physics** (`LocalPhysicsMode.Physics3D`, stepped by `DungeonScenes`); gameplay queries reach it through `ScenePhysics` | not paused | one per group |

In the own-scene mode the group is moved into the dungeon's scene when it is ready and out of it when the run ends,
then the scene is unloaded. `DungeonSession.ExitHandler` (an `IExitHandler`) can take over where each player goes — the
hub world sends players whose world cycle ended to the city instead of the vanished world. See
[Hub World 01 §5](../HubWorld/01-Architecture.md).

### World pause

`DungeonWorldPause.Pause` sets `WorldSpawnRegistry.Paused` (no new world portals or mobs; world mobs switched off),
disables every enabled `EndlessTerrain`, `WeatherSystem` and `SpawnerManager`, plus the manager's *Pause While Inside*
behaviours, and hides its *Hide While Inside* objects. `Resume` restores **exactly** what it changed. Without the pause,
`EndlessTerrain` would follow the player's x/z and stream terrain chunks above the dungeon.

### Atmosphere

When the theme has *Apply Atmosphere*: ambient mode Flat with the theme's ambient light, exponential-squared fog with
the theme's colour and density, and every enabled directional light (the sun) switched off. The scene's values are
restored on leaving. Only the local player's run changes the lighting; in the own-scene mode the dungeon's scene is the
active one while the local player is inside (its lighting goes away with it; only the suns are switched back on).

## 4. Floor streaming

```mermaid
flowchart TD
    A["DungeonFloorStreamer.Update"] --> B["find the player (tag) once per second if needed"]
    B --> C["floor = DungeonInstance.FloorAt(player position)<br/>(which floor's height band contains it)"]
    C --> D["SetCurrentFloor → FloorEntered event on change"]
    D --> E{"fully built and floor changed?"}
    E -- yes --> F["activate floors with |f − current| ≤ Floors Around (≥ 1),<br/>deactivate the rest (streaming off → all active)"]
    E -- no --> G["wait (floors stay active while building:<br/>NavMesh is baked from active colliders)"]
```

## 5. Respawns (optional `DungeonRespawnDirector`)

```mermaid
flowchart TD
    A["every Interval (20-45 s, random)"] --> B["count living mobs on the player's floor<br/>(DungeonSpawned kind Mob)"]
    B --> C{"alive < ceil(original count × Max Share Alive 0.75)?"}
    C -- no --> X["nothing"]
    C -- yes --> D["up to 8 random original mob placements on this floor"]
    D --> E{"≥ Min Distance (25 m) from the player<br/>and outside the camera view?"}
    E -- no --> D
    E -- yes --> F["instantiate the encounter prefab at the nearest NavMesh point<br/>(placeholders are not respawned)"]
```

Reusing the generator's own placements keeps respawns under the same rules: never near the spawn, never in doorways.

## 6. Interactive pieces

| Component | Behaviour | Fields (defaults) |
|---|---|---|
| **DungeonPortal** | on trigger enter by the player (after *Arm Delay*): `DungeonSession.UsePortal` → Return To World / Complete Dungeon / Next Dungeon | action, Player Tag, Arm Delay 1.5 s |
| **DungeonSecretDoor** | a wall block that sinks into the floor when the player stays within *Search Distance* for *Hold Time* (only when *Searchable*: a wine cellar's lever door is not), or when `Open()` is called; carves the NavMesh only while closed | Searchable on, Search Distance 1.8 m, Hold Time 1.5 s, Open Speed 1.2 m/s; `Opened` event |
| **DungeonDoor** | an ordinary door: the *Interact* key opens and closes it, it swings away from whoever opens it, mobs open it too and it falls shut behind them; a player without a Player Interactor opens it by walking up to it | Open Angle 95°, Swing Time 0.65 s, Mobs Open on, Mob Distance 1.9 m, Closes Behind Mobs on, Close After 0 (stays open), sounds |
| **DungeonHazard** | while a character it affects (players by default, by Combat Entity) stays in the trigger: a hit every *Interval* through the combat system, plus `onHit` and static `AnyHit(hazard, target, damage)`. Constant, or Cycle (dangerous only while active; "Active" children shown then) | Damage 10, Interval 1 s, Spike Rise 0.25, Timing, Active / Inactive Seconds, Phase Offset, Damage Type, Element |
| **Room mechanics** | gates, vault doors and keys, shortcut doors, puzzles and plates, blade and dart traps, swinging logs, tripwires, rest fountains, shrines, chests, things to take along, herbs to gather, nests, altars, breakable barrels, levers, gas, map tables, sleepers, roamers, shifting walls, spectators, per-floor atmosphere | see [15 §5](15-Types-Special-Rooms-Mechanics.md#5-mechanics--runtime) |
| **Floor mechanics** | chasm falls, moving platforms, teleporters, climbing vines, astral gravity flips | see [16](16-Towers-Cities-Hives-Chasms.md) |
| **DungeonFlicker** | flame-like light intensity | Amount 0.25, Speed 7 |
| **DungeonLampLimiter** | on the dungeon root: keeps only the lamps nearest to the camera lit (Build ▸ *Max Lamps Lit*); lights of anything players use are never touched | Max Lit 28, Farthest 48 m, Fade Speed 2.5 |
| **DungeonMotion** | on a model's renderer: turns, floats and swells it while a camera sees it (crystals, runes, orbs) | Spin, Bob, Bob Time, Swell, Swell Time |
| **DungeonSpawned** | on every spawned object: kind, floor, area, tier, group, placement index, entry name, link, order (asleep / roaming / champion), `Dungeon`, `Area`; `Destroyed` event | set by the builder |

## 7. Gameplay API (`DungeonInstance`)

| Member | Returns |
|---|---|
| `PlayerSpawn`, `EntrancePortal`, `ExitPortal` | world `Pose`s |
| `FloorCount`, `CurrentFloor`, `FloorEntered` event, `IsFullyBuilt`, `FullyBuilt` event | floor state |
| `FloorRoot(f)` | the floor's transform |
| `CellToWorld(floor, cell[, height])`, `WorldToCell(world, out floor, out cell)`, `FloorAt(world)` | coordinate conversion (a floor's band reaches down to the top of the floor below, so chasms belong to their floor) |
| `IsWalkable(world)`, `TryGetArea(world, out area)` | grid queries |
| `AreasWithRole(role, floor = −1)`, `AreasWithTag(tag, floor = −1)` | e.g. find the boss room |
| `PathDepth(world)` | walking distance (cells) from the entrance along the main path; −1 if unreachable |
| `Spawned(kind)`, `Placements(kind, floor)` | spawned objects / planned placements |
| `SpawnedIn(floor, area)` | the objects of one area, hidden ones included (an event room's mobs, gates, reward) |
| `IsFloorPopulated(floor)`, `HasRoomEvent(floor, area)`, `ModifierOf(floor)` | a floor's mobs are placed; the area runs an event; the floor's modifier |
| `Stats` (`DungeonRunStats`), `RoomCompleted(floor, area)` event | kills, elites, bosses, chests, keys, secrets, puzzles, cleared rooms, shrines, shortcuts, time |
| `SecretDoorAt(floor, cell)` | the secret door in a cell (levers open them) |
| `IsMapped(floor)`, `RevealMap(floor)`, `FloorMapped` event | a floor's map, revealed by its map table and shown by `DungeonMapOverlay` |
| `SpawnMob(encounter, floor, area, tier, world, yaw)` | spawns and registers a mob like the dungeon's own (nests use it): the prefab, or a stand-in |
| `Layout`, `Profile`, `Seed`, `Manager` | raw data |

`DungeonManager` events: `Ready` (first floors playable), `Completed` (every floor built), `Failed(message)`,
`Cleared`. Also `Progress` (0–1), `Status`, `LastReport`, `Generate(request)`, `GenerateImmediate(request)` (editor
and tests: synchronous, no frame budget), `Cancel()` and `Clear()`. `DungeonSession` events: `Entered`, `Exited(bool
completed)` and `Failed`; `Checkpoint` (set by rest fountains, cleared on leaving) and `CheckpointSet`;
`Teleport(who, position, rotation)` moves a character at once (used by falls and teleporters).
`DungeonMessages.Shown(text, important)` carries the mechanics' messages to any UI.

```csharp
// Example: react when the boss dies. Deeper floors (and their mobs) may still be building when the player
// enters, so hook the boss once the dungeon is fully built.
DungeonSession.Entered += dungeon =>
{
    void Hook(DungeonInstance d)
    {
        foreach (DungeonSpawned s in d.Spawned(PlacementKind.Boss))
            s.Destroyed += _ => Debug.Log($"Boss of floor {s.floor} defeated");
    }
    if (dungeon.IsFullyBuilt) Hook(dungeon);
    else dungeon.FullyBuilt += Hook;
};
```

## 8. Performance

At runtime the session is event-driven and costs nothing. The floor streamer does a floor lookup per frame. The
respawn director does a tag lookup when needed and a count per interval. The main costs are generation (worker) and
building (time-sliced) — see [09](09-Meshing-and-Build.md).

## 9. Debugging

| Symptom | Cause | Fix |
|---|---|---|
| Walking into the portal does nothing | no trigger collider (auto-added only if the portal has none); player not tagged; no CharacterController/Rigidbody; inside the 3 s cooldown; no profile | **Setup › Validate › Dungeon Portals**; Portal inspector status box |
| "no dungeon to build" error | neither a Dungeon Manager with a profile nor a Dungeon Profile on the portal | assign one |
| Player stuck frozen | should not happen (every path re-enables controls); a custom controller not covered by `SetControls` | toggle your controller on `DungeonSession.Entered/Exited/Failed` |
| Terrain appears inside the dungeon | the dungeon origin is inside the world | keep Dungeon Origin far below the lowest terrain (default y = −10000) |
| World mobs attack while inside | world spawner not registered with `WorldSpawnRegistry` | use the package spawners, or list them in *Pause While Inside* |
| Sun lights the dungeon | *Apply Atmosphere* off | enable it in the theme |
| Sent straight back through the portal | arriving inside the trigger | Return Distance and Arm Delay handle this; raise them |
| Mobs never come back | no respawn director, or placeholders (never respawned) | add `DungeonRespawnDirector` to the manager and use prefabs |
