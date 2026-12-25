# Dungeon 09 — Meshing and Build

**Scripts:** `Presentation/DungeonMeshing.cs`, `Presentation/DungeonMesher.cs`, `Presentation/LinkMesher.cs`,
`Presentation/MeshBuffers.cs`, `Presentation/RockFace.cs`, `Presentation/GridSurface.cs`, `Presentation/WallPlan.cs`,
`Presentation/WallKit.cs`, `Presentation/WallDetails.cs`, `Presentation/TileKitPlanner.cs`, `Build/DungeonBuilder.cs`,
`Build/DungeonMaterials.cs`, `Build/DungeonObjectPool.cs`, `Build/DungeonPrimitives.cs`, `Config/DungeonTheme.cs`,
(shared) `Procedural/World/.../MeshColliderBaker.cs`.

---

## 1. Concept

Turning the finished `DungeonLayout` into a playable scene has two parts:

| Part | Thread | Output |
|---|---|---|
| **Meshing** (`DungeonMeshing.BuildAll`) | the same worker that generated the layout, floors in parallel | `FloorMeshData`: vertex/normal/UV/triangle lists per mesh chunk, plus stair and drop geometry |
| **Building** (`DungeonBuilder.Build`) | main thread, a coroutine limited to *Frame Budget Ms* (6 ms) per frame | GameObjects: meshes, colliders, tile kit, prefab rooms, doors, portals, props, loot, NavMesh, mobs |

The dungeon becomes **playable after the first *Playable Floors* (2)**, while deeper floors keep building behind the
player.

## 2. Macro flowchart

```mermaid
flowchart TD
    subgraph W["Worker thread"]
        A["DungeonMeshing.BuildAll"] --> B["per floor (parallel): DungeonMesher.Build<br/>squares → floors, walls, ceilings, door frames<br/>(built parts skipped when the tile kit has them)"]
        B --> WD["WallDetails.Build: the theme's architecture on built walls<br/>(plinths, pilasters, arches, frames, windows), one mesh per chunk"]
        WD --> W2["flooded floor: BuildWater<br/>(a flat Liquid surface over cells below Water Level)<br/>chasm floors: the Void surface at the chasm's bottom"]
        W2 --> C["stairs, drops, climbs and spiral flights built into this floor:<br/>LinkMesher.Build (visual + collider + NavMeshLink ends)"]
    end
    C --> D["Main thread: DungeonBuilder.Build"]
    subgraph M["Main thread, Frame Budget Ms per frame"]
        D --> E["root object + 'Floor f (style)' roots at each floor's BaseY<br/>DungeonInstance.Initialize"]
        E --> F["for each floor: BuildFloor(f)"]
        F --> G["start the floor's NavMesh bake (async)"]
        G --> H{"f = Playable Floors − 1?"}
        H -- yes --> I["FinishFloors(0..f): wait for bakes,<br/>spawn mobs → add floor streamer → Playable"]
        H -- no --> F
        I --> F
        F --> J["FinishFloors(all) → MarkFullyBuilt"]
    end
```

### BuildFloor (micro)

```mermaid
flowchart TD
    A["BuildFloor(f)"] --> B["Geometry: one GameObject per mesh chunk<br/>MeshFilter + MeshRenderer (one submesh per surface)<br/>+ MeshCollider queued for job-thread cooking<br/>+ 'Water' surface on flooded floors (visual only)<br/>+ 'Void' at a chasm's bottom (collider, kept out of the NavMesh)"]
    B --> C["Links built into this floor<br/>(own visual + collider mesh)<br/>+ NavMeshLink (two-way for stairs, spirals and climbs, one-way for drops;<br/>none on a spiral's top landing)<br/>+ climbs: DungeonClimbable trigger + a giant root with vines"]
    C --> D{"theme has a tile kit and Use Tile Kit?"}
    D -- yes --> E["BuildTileKit: floor, wall, ceiling, door-frame,<br/>pillar prefabs from TileKitPlanner (pooled)"]
    D -- no --> F
    E --> F["BuildPrefabRooms: prefab templates at their footprint,<br/>socket children toggled (used / unused)"]
    F --> G["BuildDoors: ordinary doors (theme's Door / Double Door + DungeonDoor,<br/>Door Chance of the doorways, the rest are open archways) and<br/>secret doors (theme prefab or a stone block + DungeonSecretDoor;<br/>a lever's door can't be searched; registered by cell)"]
    G --> G2["AddFloorMechanics: DungeonChasm (chasm floors),<br/>DungeonGravityShift (astral), DungeonShiftingFloor (shifting walls)"]
    G2 --> H["SpawnPlacement for everything except mobs:<br/>player spawn marker, portals (+ DungeonPortal),<br/>loot, props, keys, gates, locked and shortcut doors,<br/>pressure plates, room events (pooled prefabs or primitives)<br/>dormant placements built inactive"]
    H --> I["wait for this floor's collider cooking,<br/>assign colliders (MeshColliderBaker.Batch.Finish)"]
```

Mobs come **after** the NavMesh bake, because they need a NavMesh to stand on.

## 3. Meshing a floor — the square grid

The mesher walks **squares** whose four corners are four neighbouring cell centres (`sx, sy` from −1 so the outer
walls close). Each corner is classified:

| Corner sample | Cells | Geometry |
|---|---|---|
| **Solid** | rock, out of bounds | wall boundary |
| **Open** | Floor, Door (not prefab) | floor and ceiling |
| **Hole** | stair well, prefab room | nothing — built by `LinkMesher` or the prefab |
| **Pit** | drop opening on the upper floor | no floor, no wall, but a ceiling |

```mermaid
flowchart TD
    A["square (sx, sy): corners 0..3"] --> B{"any corner Open or Pit?"}
    B -- no --> X["nothing (solid rock)"]
    B -- yes --> C["mesh chunk = (sx+1, sy+1) / Mesh Chunk Cells (24)"]
    C --> D{"organic? every open corner is a cave cell,<br/>no hole or roofless cell"}
    D -- yes --> E["MarchingSquare"]
    D -- no --> F["BlockySquare"]
    E --> E1["walls cut corners diagonally<br/>contour points jittered by Wall Roughness (RockFace)<br/>shared edge points move only if both squares are organic"]
    E1 --> E2["CaveWall: two bands, the row at 45 % of the height<br/>bulges by Wall Bulge (RockFace)"]
    F --> F1["four quadrants (one per cell): crisp walls on cell edges,<br/>flat floors, door frames"]
    E2 --> G["vertex heights shared across squares:<br/>edge midpoints average the open cells on both sides<br/>→ continuous floors, ramps and cave slopes"]
    F1 --> G
```

**Why this works:**

- Walls always sit exactly between an open and a solid cell. The mesh is therefore **exactly as walkable as the grid**,
  and diagonal-only contacts never become passages.
- Heights are shared, so a cave floor sloping into a corridor needs no extra geometry, and meshes of neighbouring chunks
  meet seamlessly.
- Organic surfaces **weld** shared vertices (smooth shading). Built surfaces don't (crisp edges).
- UVs are world-aligned (*Texture Scale* metres per repeat), so textures line up across chunks. Every triangle is
  projected along the axis its *own* surface faces most, so leaning cave walls are not squeezed; welded vertices are
  split only where that axis changes.
- Smooth normals are joined across chunks (`MeshBuffers.JoinNormals`), so there is no seam in the light either.
- **One rule for natural rock:** `RockFace` works out where cave walls stand and how far they lean, from the grid and the
  floor's number alone. The mesher draws them with it, and the population stage hangs torches on them and stands chests
  against them with it, on the server and on every client. A passage one cell wide keeps at least 0.4 cells (0.6 m) free
  on each side of its middle, however rough the rock.
- A built ceiling between four cells is folded along its higher diagonal (`GridSurface.FoldsAcross`): the ridge of a vault
  is a straight line whichever way it runs.
- `GridSurface.Floor / Ceiling(grid, cell, point)` gives the exact height of the generated surfaces at any point, on the
  same triangles the mesher draws: what hangs from a ceiling and stands on a floor asks it.

**Surfaces / submeshes:** `BuiltFloor`, `BuiltWall`, `BuiltCeiling`, `CaveFloor`, `CaveWall`, `CaveCeiling`, `Trim`
(door frames), `Stairs`, `Liquid` (water). Each gets the theme's material or a flat-colour default (`DungeonMaterials` copies the render
pipeline's default material from a primitive, so it works in Built-in, URP and HDRP).

## 4. Stairs and drops (`LinkMesher`)

```mermaid
flowchart TD
    A["VerticalLink (built in the lower floor's space)"] --> B{"kind"}
    B -- Stairs --> C["steps = max(4, ceil(rise / 0.2 m))<br/>rise per step = rise / steps, depth = run / steps"]
    C --> D["visual: tread + riser per step (solid staircase)"]
    D --> E["collider: one smooth ramp from 0 to the floor above<br/>(characters and agents slide up smoothly)"]
    E --> F["shaft walls on the long sides, lintel over the lower opening,<br/>cap on top"]
    F --> G["NavMeshLink across the top edge<br/>(ramp just below → upper landing), width 0.8 × well"]
    B -- "Drop / Climb" --> H["walls lining the shaft from the lower ceiling to the upper floor"]
    H --> I["NavMeshLink upper landing → lower landing<br/>(one way for drops, both ways for climbs;<br/>climbs also get their climbable volume)"]
    B -- Spiral --> S["sloped steps round the central column over Turns,<br/>the bottom landing, round wall, column, lintel over the doorway"]
    S --> S2["NavMeshLink at the top; the first flight also builds<br/>the top landing into the upper floor"]
```

Each pair of floors has its own rise (floors are spaced per style), so each flight has its own length. Spiral flights
are sized by the tower planner: enough quarter turns that the steps are never steeper than *Spiral Slope* beside the
column (see [16 §3](16-Towers-Cities-Hives-Chasms.md)).

With the defaults (10 m rise over 11 cells = 16.5 m run) that is 50 steps of 0.2 m rise and 0.33 m depth, a 31°
slope.

## 5. Tile kit (optional)

When the theme has at least a **Floor Tile** and a **Wall Segment** prefab, built areas are assembled from your
modular pieces instead of generated meshes. Caves are always generated.

```mermaid
flowchart TD
    A["TileKitPlanner.Plan (per built walkable cell)"] --> B["Floor tile at the cell centre, floor height"]
    A --> C["Ceiling tile (if any and the cell has a ceiling)"]
    A --> D["for each of 4 sides with a Solid neighbour:<br/>Wall Segment on that edge, facing into the cell<br/>height scaled to ceiling / Wall Prefab Height"]
    A --> E["Door Frame on non-secret door cells"]
    A --> F["Pillar on Pillar cells (height = average neighbour ceiling)"]
    B --> G["scale = Cell Size / Module Size"]
    D --> H["each wall edge is owned by exactly one open cell<br/>→ never doubled"]
```

The mesher skips exactly the built parts the kit provides (floor, wall, ceiling, door frame), so kit and generated
geometry never overlap. Tile-kit pieces bring their own colliders. Set *Cell Size* equal to the kit's *Module Size* to
avoid scaling.

**Per-room pieces.** A role rule or a Shape Mask template can bring its own **Pieces** (floor tile, wall segment,
ceiling tile, door frame, pillar — [06](06-Roles-and-Templates.md#room-pieces-walls-floors-ceilings-doors-pillars)).
`RoomPiecesMap` resolves the pieces of every cell (template first, then the role rule; corridor and doorway cells take
those of the room next to them); the planner uses a cell's own piece where it has one and the theme's otherwise, and the
mesher skips only the parts that cell gets as a piece. Rooms with pieces work without a theme tile kit (Build ▸ *Use
Tile Kit* on).

## 5b. Architecture on generated walls (optional)

A theme can **dress** the generated walls instead of replacing them: no tile kit needed, rooms may have any height, and
a dressed floor costs a few objects more, not thousands (`WallDetails` copies the pieces' meshes into one mesh per
chunk, on the worker thread, without colliders).

| Theme slot | Goes | Made |
|---|---|---|
| **Wall Base** / **Wall Top** | along the foot of the walls / under the ceiling | one module wide, pivot on the wall's face, facing +z |
| **Pilaster** | between the bays of rooms and along corridors | pivot at the bottom centre on the wall's face; fitted from floor to ceiling, or to the spring of an arch |
| **Wall Corner** | on corners that stick out into a room | pivot at the bottom on the corner's edge |
| **Arches** (on / off, *Arch Width*) | from pilaster to pilaster across the room's shorter side and across corridors | generated: underside in the Trim material, the wall above in the Built Wall material |
| **Wall Features** | in the middle of each bay, high up on tall walls: blind windows, reliefs, grilles | pivot at the bottom centre on the wall's face; per entry: weight, chance, height, minimum wall height, roles, area tag, corridors |
| **Pillar**, **Door Frame**, **Double Door Frame** | pillar cells, doorways | as in the tile kit; merged into the walls' mesh too |

`WallPlan` decides where they go, from the grid alone: every wall gets an odd number of bays (about *Bay Length*), so its
middle (doors, thrones, altars) always lies between two pilasters. The furnishing step knows the pilasters and keeps
furniture out of them. The pieces' meshes need *Read/Write* on. Build ▸ *Architecture* switches all of it off.

**Pieces that fit any height:** put a **`DungeonFit`** on a prefab to say how it adapts: *Stretch* lengthens only a band of
it (the shaft of a column; its foot and head keep their shape), *Hang* hangs it from the ceiling and lengthens the
children named "Stretch…" (chains, ropes), *Scale* scales it. The builder calls it for doors, frames, pillars, gates,
chandeliers, pendulums and climbs.

## 6. Colliders, NavMesh and mobs

```mermaid
sequenceDiagram
    participant B as DungeonBuilder (main)
    participant J as Job threads
    participant N as NavMesh (Unity)
    B->>B: create mesh chunk objects
    B->>J: MeshColliderBaker.Batch.Add(collider, mesh)
    Note over J: collision data cooked with the collider's cooking options
    B->>B: links, tile kit, rooms, doors, props, loot
    B->>J: wait until the batch is complete
    B->>B: Finish(), assign sharedMesh to every MeshCollider
    B->>N: NavMeshSurface (physics colliders, children), UpdateNavMesh (async)
    N-->>B: bake done (checked each frame)
    B->>B: SpawnMobs: prefab at NavMesh.SamplePosition (2.5 m), agent.Warp
```

- **No "missing pre-baked collision" warning and no main-thread cooking.** Colliders are cooked on job threads with
  their own cooking options, then assigned. This is the same mechanism as terrain chunks (see
  [Terrain 11](../Terrain/11-Mesh-and-Collider.md)).
- **NavMesh per floor** is baked from physics colliders (ceilings included, so small unreachable patches can appear on
  ceilings. They are harmless because spawns sample the NavMesh nearest the floor). NavMeshLinks on stairs join floors.
- **Barriers** (gates, vault doors, shortcut doors) get a `NavMeshModifier` (ignored by the bake) and a carving
  `NavMeshObstacle` as soon as they are built, so the floor bakes open and a closed barrier carves its doorway. Gates
  start open with their colliders off.
- **Mobs:** encounter prefabs (with a NavMeshAgent of *NavMesh Agent Type Id*) are instantiated at the nearest NavMesh
  point. Entries without a prefab use a placeholder primitive when *Placeholder Mobs* is on.

## 7. Placements → objects

| Placement | Object |
|---|---|
| PlayerSpawn | empty "Player Spawn" marker |
| EntrancePortal / ExitPortal | theme's portal prefab (pooled) or primitive portal + `DungeonPortal` (entrance: *Return To World*; exit: the manager's *Exit Portal Action*) |
| Loot | entry prefab (pooled) or primitive (chest, barrel…) |
| (doorways without a lock or a secret) | theme's Door / Double Door + `DungeonDoor`, on *Door Chance* of them; kept out of the NavMesh, mobs open them |
| Props (Interactable, POI, Hazard, Decoration, Light) | one of the entry's prefab versions or primitive (torches and braziers get a `Light` + `DungeonFlicker`; the spike trap gets `DungeonHazard`), scaled |
| Mob / Boss | encounter prefab or placeholder (after the NavMesh); elites scaled by *Elite Scale* |
| Key | theme's Key prefab or primitive key + `DungeonKey` |
| LockedDoor | theme's Locked Door or primitive vault door + `DungeonLockedDoor` (`DungeonBarrier`) |
| Gate | theme's Gate or primitive portcullis + `DungeonGate`, starts open |
| Shortcut | theme's Shortcut Door or primitive door + `DungeonShortcutDoor` |
| Switch | theme's Pressure Plate or primitive plate + `DungeonPressurePlate` |
| RoomController | empty object + `DungeonRoomEvent` (Lock Until Cleared / Ambush / Pit Fight) or `DungeonPuzzle` |
| Teleporter | theme's Teleporter or a rune pad (Entry 0) / magic painting on the wall (Entry 1) + `DungeonTeleporter` |
| MovingPlatform | theme's Moving Platform or a stone deck + `DungeonMovingPlatform` (waypoints from the connection's track, deck level with the ledges), kinematic Rigidbody, kept out of the NavMesh |
| Tripwire | theme's Tripwire or a wire across the corridor + `DungeonTripwire` |
| ArrowLauncher | theme's Arrow Launcher or a dart plate on the wall + `DungeonDartTrap` (Triggered Only, volley 2) |
| ShiftingWall | theme's Shifting Wall or a stone slab + `DungeonShiftingWall`, starts open |
| Lever | theme's Lever (without a wall behind it: its Standing Lever) or an iron lever + `DungeonLever` (Open Secret Door / Close Gas Valve) |
| Nest | theme's Nest or an egg mound + `DungeonNest` (hatches the placement's encounter) |
| AreaEffect | "Poison Gas" object + `DungeonGasCloud` (puffs over the room) |
| Mob with an order | Sleep → `DungeonSleeper`, Roam → `DungeonRoamer` ("Roaming …"), Champion → "Champion …" |
| Water (flooded floors) | "Water" mesh object, visual only (no collider) |
| Void (chasm floors) | "Void" mesh object at the chasm's bottom (collider, NavMesh ignore) |

**Dormant** placements (ambush waves, a boss's or puzzle's reward) are built with `SetActive(false)` and revealed by
their room's event. Hazard primitives get their components: spike trap `DungeonHazard` (constant), fire jet
`DungeonHazard` (Cycle, fire), spore vent `DungeonHazard` (Cycle, poison), lava pool `DungeonHazard` (constant, fire),
poisonous plant `DungeonHazard` (constant, poison), blade pendulum `DungeonBladeTrap` and swinging log
`DungeonBladeTrap` (Forward Back, with a shove; both hung from the ceiling height at that cell, like giant roots and
stalactites), dart wall `DungeonDartTrap`. Interactable primitives get `DungeonShrine` (altar), `DungeonRestPoint`
(fountain), `DungeonChest` (chests), `DungeonHerb` (herb patch; rare herbs 60%; pots of stew 25%),
`DungeonGamblingAltar` (blood / cursed altar), `DungeonMapTable` (map table), `DungeonBreakable` (barrels, crates,
wine barrels) and `DungeonSpectators` (stands). The instance gets a `PlaceholderMob` factory so nests can hatch stand-ins. The dungeon root gets `DungeonFloorAtmosphere` (floor modifier
light and fog) next to the floor streamer.

Every spawned object gets a `DungeonSpawned` component (kind, floor, area, tier, group, placement index, entry name),
so gameplay code knows what it is. Pooled prefab instances return to `DungeonObjectPool` on teardown and are reused by
the next dungeon (components implementing `IPooledTerrainObject` get their reset calls).

**Primitives** (`DungeonPrimitives`): chest, barrel, crate, torch, brazier, crystal, altar, pillar, rubble, spike
trap, fountain, bookshelf, bones, mushroom, placeholder mob and boss, both portals, and sarcophagus, table, candles,
weapon rack, armor stand, cage, alchemy table, cauldron, vines, herb patch, throne, banner, statue, pedestal, fire trap,
blade trap, dart trap, lava pool, spore vent, ice spikes, cobweb, key, gate, locked door, pressure plate, and
(`DungeonPrimitivesMore.cs`) lamp post, market stall, cart, well, debris, bed, long table, bench, stove, pots, painting,
planter, rare herb, poison plant, wine rack, wine barrel, map table, blood and cursed altars, nest, egg sac, fungus,
spectators, gold pile, dragon bones, giant root, stalactite, star mote, railing, tripwire, log trap, gas vent, lever,
teleporter pad, moving platform, a stone slab (shifting wall), the climbing root, and for the furnished rooms and caves
chair, rug, carpet, urn, storage shelf, sacks, chandelier, hearth, workbench, burial shelf, magic circle, runestone,
obelisk, arcane orb, floating book, boulder and stalagmite. They are built from Unity
primitives with one collider each and lights where they glow. The pivot is at the base, facing +z (a lever's at its
plate, a moving platform's at its deck top).

## 8. Configuration (Build settings and theme)

| Setting | Default | Effect | Performance |
|---|---|---|---|
| Frame Budget Ms | 6 | main-thread time per frame while building | higher = faster build, bigger frame spikes |
| Stream Floors / Floors Around | on / 1 | deactivate far floors after building | fewer active objects |
| Bake NavMesh / NavMesh Agent Type Id | on / 0 (Humanoid) | NavMesh per floor + links | bakes run async |
| Geometry Layer | 0 | layer of generated geometry | — |
| Mesh Chunk Cells | 24 (8–64) | cells per mesh chunk side | smaller = more objects, finer culling |
| Build Ceilings | on | generate ceilings | off saves triangles (open-top) |
| Cast Shadows | on | geometry shadows | off is cheaper |
| Use Tile Kit | on | use the theme's kit when present | many kit pieces = many GameObjects |
| Door Frames | on | trim around doors | — |
| Architecture | on | dress generated walls with the theme's pieces (§5b) | a few more meshes per floor |
| Door Chance | 0.65 | share of the ordinary doorways with a door (the theme's Door; the rest are open archways) | — |
| Max Lamps Lit | 28 (0 = all) | only the torches, braziers and candles nearest to the camera are lit; they fade in and out (`DungeonLampLimiter`) | the biggest saver on the GPU |
| Mark Static | on | mark geometry static (editor builds outside Play mode) | — |
| Playable Floors (DungeonManager) | 2 (1–4) | floors finished before *Ready* | lower = faster entry |
| Theme: materials, colours, Texture Scale | flat colours, 3 m | look of generated meshes | — |
| Theme: tile kit (Floor Tile, Wall Segment, Ceiling Tile, Door Frame, Pillar, Module Size 2, Wall Prefab Height 4, Scale Walls To Ceiling) | empty | modular built areas | — |
| Theme: Entrance/Exit Portal, Door, Secret Door prefabs | empty | replace primitives | — |
| Theme: Gate, Locked Door, Shortcut Door, Key, Pressure Plate prefabs | empty | replace the mechanic primitives | — |
| Theme: Teleporter, Moving Platform, Lever, Nest prefabs | empty | replace the newer mechanic primitives | — |
| Theme: Double Door, Magic Painting, Standing Lever, Tripwire, Arrow Launcher, Shifting Wall, Climb prefabs | empty | replace the rest of them | — |
| Theme: architecture (Wall Base, Wall Top, Pilaster, Wall Corner, Arches, Bay Lengths, Wall Features) | empty | dresses generated walls (§5b) | — |
| Theme: Void Material / Void Color | near-black blue | the chasm's bottom | — |
| Theme: Liquid material / colour | translucent teal | flooded floors' water | one extra transparent mesh |
| Heights › Door Height | 3 m | door openings and frame headers; barriers are door height + 0.4 m | — |
| Theme: lights and atmosphere (torch colour/intensity/range, crystal and portal glow, ambient, fog) | warm torches, dark ambient | see [10](10-Runtime-Session-Portals.md) | many long-range lights cost GPU |

## 9. Performance

- Meshing measured ~12 ms per dungeon in the headless harness (plain .NET, see [11](11-Editor-Tools-and-Testing.md)).
- Building is spread across frames by *Frame Budget Ms*. The heaviest parts are mesh uploads, tile-kit instantiation
  (one GameObject per piece) and props.
- Collider cooking is off the main thread. NavMesh baking is asynchronous.
- Only the floors around the player stay active after the build (floor streamer).
- Meshes over 65 000 vertices switch to 32-bit indices automatically. Mesh chunks keep most below that.

## 10. Debugging

| Symptom | Cause | Fix |
|---|---|---|
| Pink / missing materials | theme materials for another render pipeline | use pipeline-matching materials (or clear them for flat colours) |
| Frame hitches while entering | Frame Budget Ms too high; heavy tile kit | lower the budget; fewer, larger kit modules |
| Mobs not spawning | no NavMesh (Bake NavMesh off, agent type mismatch); no prefab and Placeholder Mobs off | match *NavMesh Agent Type Id* with the prefab's agent |
| Mobs can't use stairs | NavMeshLink width/agent mismatch; agent climb/slope settings | check the agent type settings |
| Player slides/stuck on stairs | CharacterController slope limit < stair slope (≈ 31°) | slope limit ≥ 35°, or lower *Max Stair Slope* |
| Doubled walls with a tile kit | a custom kit piece with wrong pivot/facing | wall pivot at the bottom centre of its face, facing +z into the room |
| Visible gaps between kit tiles | Cell Size ≠ Module Size with non-scalable pieces | set Cell Size = Module Size |
| Report: "… can't be read" for an architecture piece | its mesh has *Read/Write* off | turn it on in the model's import settings |
| The theme's Door Frame or Pillar changed the whole dungeon to tiles | Floor Tile and Wall Segment are set too | leave those two empty: frames and pillars also work with generated walls |
