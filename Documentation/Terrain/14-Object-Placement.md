# Terrain 14 — Object Placement (Trees, Grass, Rocks, Plants, Landmarks)

**Scripts — rules:** `Biome/BiomeObject.cs`, `Biome/GroundCover.cs`, `Placement/PlacementRules.cs` (rule groups and
enums), `Placement/VegetationPattern.cs` (clearings and patches), `Placement/PlacementRule.cs` and
`Placement/PlacementCurveRule.cs` (rules of your own).
**Deciding:** `Placement/PlacementPlan.cs` and `Placement/SiteRules.cs` (compiled rules),
`Placement/ObjectPlacementEngine.cs` (+ `.Site.cs`, `.Landmarks.cs`, `.Bodies.cs`, `.Cover.cs`), `Placement/CoverLayer.cs`,
`Placement/PlacementEnvironment.cs`, `Placement/PlacementFields.cs`, `Placement/PlacementFeatures.cs`,
`Placement/PlacementRandom.cs`, `Placement/PrefabShape.cs`, `Placement/PrefabShapeCache.cs`.
**Getting it on the screen:** `Placement/PlacementInstantiator.cs`, `Placement/FarObjectSwitcher.cs`,
`Placement/TerrainObjectKeepFull.cs` (objects); `Placement/ChunkTrees.cs`, `Placement/GeneratedTrees.cs`,
`Placement/TreeTrunks.cs` (painted trees, with `Scenery/Trees/`); `Placement/GroundCoverPlanter.cs`,
`Placement/GroundCoverStreamer.cs` (grass, with `Scenery/Grass/`).
**Queries:** `Queries/LoadedTerrain.cs`, `Queries/FlatSpots.cs`, `Queries/WorldAreas.cs`.
**Inspector:** `EditorTools/World/Terrain/` — `TerrainGeneratorEditor.ObjectRules.cs`, `.GroundCover.cs`,
`.Vegetation.cs`, `.Drops.cs`, `ObjectPresets.cs`, `CoverPresets.cs`, `ObjectChooser.cs`, `BiomeFiller.cs`.

---

## 1. Responsibility

Decide **where everything that grows or stands in a chunk goes** — deterministically from the seed, on a worker thread,
obeying each object's rules — then get it on the screen in the way that suits it:

| What | Listed in the biome as | Drawn by | Costs |
|---|---|---|---|
| Things players use, rocks, props, buildings | an object, **Drawn As: Prefab** | GameObjects: a few created per frame, pooled, far ones switched to a cheap state (§7) | one GameObject each |
| Trees and bushes, whole forests | an object, **Drawn As: Painted Tree** | the [Tree Painter](../Rendering/03-Trees.md)'s system: wind, levels of detail, falling leaves, leaf colours (§8) | no GameObject; colliders only near players |
| Grass, flowers, ferns, reeds | **Grass & Ground Cover** | the [Grass Painter](../Rendering/02-Grass.md)'s system: hundreds of thousands of tufts on the GPU (§9) | no GameObject |

All three obey **the same rules** (biome, clearings, slope, height, water, climate, distances, rules of your own) and one
seed, and they know about each other: a rock keeps out of a tree, grass out of the trunk and out from under the rock.
**Buildings/structures** are supported as **landmarks** (rare, regional placement), not as a village/road generator.

### 1.1 Filling a biome in a few minutes

1. Terrain Generator → **Biomes** → open a biome (or *Add Biome* → *New Biome Asset ▾*).
2. **Drag prefabs onto it**, as many at once as you like. Each becomes what suits it: a tree or bush is made a painted
   tree, a tuft, flower or fern joins the ground cover of its sort, rocks, logs, mushrooms and buildings stay prefabs.
   Each starts with the rules of a fitting preset, and several of one sort share its density (three oaks make a wood as
   thick as one oak would). A box below tells what each was taken for, and why something could not be added.
3. **Clearings & Patches** → *Start With ▾*: from *Dense Forest* over *Natural Woodland* and *Savanna* to *Barren*. The
   little map shows the result at once.
4. **Test Placement** (or right-click the World Preview → *Test Object Placement Here*): how many of each the rules give
   in a chunk, and which rule turned the other spots down. No Play mode needed.
5. Change what you like: *Presets ▾*, *Drawn As*, or any single rule.

## 2. Two phases

```mermaid
flowchart LR
    subgraph W["Worker thread: decide"]
        A["PlacementPlan (compiled once on the main thread)"] --> B["ObjectPlacementEngine.Place(plan, chunk input)"]
        B --> C["PlacementResult<br/>Objects: type, position, rotation, scale, radius, expected bottom<br/>Trees: the painted ones, ready to be drawn<br/>Cover: how thick each ground cover is, per square metre"]
    end
    subgraph M["Main thread: show"]
        D["PlacementInstantiator:<br/>nearest chunk first,<br/>≤ Spawn Budget ms and ≤ Max Objects per frame"]
        D --> E["take from pool or Instantiate,<br/>set pose, verify ground contact"]
        E --> F["FarObjectSwitcher.Track<br/>(beyond Full Object Distance → far parts off)"]
        G["GeneratedTrees: the chunk's trees<br/>join the world's Tree Field"]
        H["GroundCoverStreamer: tiles of grass<br/>around the player (planted on workers)"]
    end
    C -- "Objects" --> D
    C -- "Trees" --> G
    C -- "Cover" --> H
```

The result is cached with the chunk's data; a chunk coming back from the cache shows the same objects, trees and grass
without running placement again.

## 3. Rule groups (`BiomeObject`)

Every rule defaults to "no constraint" — an object only gets pickier for the rules you set. The one exception is the
biome's own pattern of clearings and patches (§3.1), which everything follows unless told otherwise.

| Group | Main fields | What it controls |
|---|---|---|
| Identity | `terrainObject` (prefab), `groupTag`, `placementPriority` | what; how other objects refer to it; who claims space first |
| Drawing | `drawnAs` (Prefab / Painted Tree), `treeKind`, `leafPaint` (amount, from, to, group size) | GameObjects or painted trees (§8), and the colours of their leaves |
| Density | `probabilityToSpawn` (% per m²), `densityNoise` (scale, octaves, strength, coverage), `hasMaxNumberOfObjects`/`maxNumberOfThisObject` (per chunk) | how many |
| Clearings & patches | `pattern.clearings` (StaysOut / Ignores / Prefers / OnlyThere), `pattern.patches` (1 = thick where the biome is thick … −1 = the other way round) | how it follows the pattern of its biome (§3.1) |
| Biomes | own biome + `alsoAllowedIn`, `forbiddenIn`, `borderMode` (Anywhere / AwayFromBorders / OnlyNearBorders), `borderDistance`, `incompatibleNeighbours`, `footprintInBiome`, `biomeCenterPreference` | where by biome |
| Height | `useCustomHeightPreference` (min/optimal/max, strength), `altitude` (absolute limits, biome height band, relative altitude, height above water, terrain position Valleys/LowerSlopes/Slopes/UpperSlopes/Ridges/Flats, relief, roughness, curvature) | where by height and land shape |
| Slope | `slopeThreshold` × `slopeAvoidance`, `slope.minSlope`, preferred range, `surfaces` (Flat < 10°, Inclined < 35°, Steep < 60°, Vertical) | where by steepness |
| Water | `placement` (DryLand, Anywhere, NearWater, AwayFromWater, Shoreline, InWater), `bodies` mask, distances, depth, height in water (OnBottom/OnSurface/Submerged), depth weights, avoid fast flow | relation to water |
| Climate | moisture / temperature / ground-wetness ranges with softness | climate niche |
| Feature distances | AnyWater, Ocean, Lake, Pond, River, Cliff (> Object Cliff Angle), Custom tag; min/max; hard or soft | distance to features |
| Clustering | `isClusterable`, `clusterCount` (per chunk area), `clusterRadius`, inside/outside density, desired/max cluster size, growth radius / per neighbour | forests, rock fields, patches |
| Spacing | `minSpacing` (0 = 1.8 × size radius × max scale), soft spacing | distance between copies of the same object |
| Room to others | `spacing.clearance` (*Room To Other Objects (x)*, 1), `spacing.extraRoom` | distance to every other kind of object, from their real shapes (§5.4) |
| Relationships | by `groupTag`: CannotSpawnNear, PreventsNearby, Avoids, AttractedTo, RequiresNearby (radius, strength) | interactions between object types |
| Orientation | RandomYaw, Upright, FullyRandom, AlongWaterFlow, FaceDownhill, AcrossSlope; terrain alignment, max tilt, yaw jitter, random tilt, max normal deviation | rotation |
| Scale | `scaleRange` (min, max) | size variety |
| Ground contact | anchor (BoundsBottom / Pivot / CustomHeight), footprint (Automatic / Renderers / Colliders / CustomRadius), footprint scale, sink depth, max penetration, max floating, min valid footprint, vertical offset, verify after spawn | sitting on uneven ground |
| Limits | mode Scatter / Landmark, region size, max per region, min distance between, guaranteed, unique (+ search centre/radius), candidates per region | rarity, landmarks |
| Own rules | a list of `PlacementRule` assets | anything else (§5.5) |
| Seed | use world seed or a fixed seed, seed offset | reshuffle one object alone |

**Presets** (an object's *Presets ▾*, or *Add Object ▾*) set a whole object's rules at once:

| Menu | Presets |
|---|---|
| Trees | Forest Tree, Lone Tree (open land), Palm (near the sea), Riverside Tree, Dead Tree (rare), Fallen Log, Stump |
| Plants | Bush, Berry Bush (in clearings), Herb or Vegetable (to gather), Cactus, Grass or Flowers (as objects), Mushroom (under trees), Cliff Plant |
| Water | Reeds (shoreline), Water Lily (floating), Seaweed (on the bottom), Log Along a River |
| Rocks | Small Rock, Boulder, Scree (steep slopes) |
| Landmarks | On Hilltops (ruins, towers), In Valleys (camps, shrines), Ancient Tree (one per region), Unique (one in the world) |

*Auto-Configure* measures the prefab instead and sets only how it sits on the ground (tall things stay upright, rocks
follow the slope, wide things need ground that fits them). The *⋯* menu of an object copies its rules — to another
object (*Paste Rules* keeps prefab and tag), or the whole object to another biome.

### 3.1 Clearings and patches (`VegetationPattern`, per biome)

Real vegetation is not evenly spread, and what is open for the trees is open for the bushes too. So each biome has **one
pattern**, and everything it lists follows it — in its own way:

| Setting | Default | Meaning |
|---|---|---|
| Clearings (share) | 0.15 | how much of the biome is open: 0 = nothing … 0.5 = as much open as grown over |
| Clearing Size | 35 | about how far across one is |
| Edge (sharp – loose) | 0.35 | how gradually growth thins out toward it |
| Thick And Thin | 0.5 | how much density varies elsewhere: 0 = the same everywhere, 0.5 = from half to one and a half times, 1 = from none to double. The average stays the same |
| Patch Size | 45 | about how far it is from a thick patch to a thin one |

Trees and bushes *stay out* of clearings, rocks *ignore* them, flowers, berry bushes and lone trees *prefer* them (twice as
common inside, half as common elsewhere), and something can grow *only there*. Every object's own density noise, clusters
and growth work on top. *Start With ▾* has Dense Forest, Natural Woodland (the default), Open Woodland, Meadow With Groves,
Savanna, Barren and Even (no pattern at all). The World Preview's **Vegetation** view shows the pattern of the whole world.

### 3.2 Grass & ground cover (`GroundCover`, per biome)

A cover is a **mix of the Grass Painter's kinds of grass** (`GrassType`), each with its share and size, with the painter's
own settings (tufts per m², bare patches, patch size, tint) — and with the same rule groups as objects have: clearings and
patches, biomes, height, slope, water, climate, distances, own rules, seed. A biome can have several: woodland grass that
is thick in the clearings, flowers in them, ferns under the trees, reeds in shallow water.

Presets: Grass/Meadow, Woodland, Dry Tufts, Alpine, Lush Banks; Plants/Flowers, Forest Floor; Water/Reeds, Shore Plants,
Seagrass. *Gap To Objects* is the room grass leaves around trunks and rocks.

## 4. Compiling the rules (`PlacementPlan.Build`, main thread)

- Measures each prefab once (`PrefabShapeCache`: renderer and collider bounds → footprint box, size radius, and an
  **outline**: how wide it is at each of 16 heights, from its meshes when they are readable).
- Compiles where each may stand into `SiteRules` — shared by objects and ground covers — and calls `Prepare()` on the rules
  of your own.
- Resolves biome sets, footprint radius, `HardSpacing`, `CandidateCell = max(0.5, 0.7 × HardSpacing)`,
  `ChancePerSquareUnit = probabilityToSpawn / 100`, `MaxSlope = slopeThreshold × slopeAvoidance`, cluster cells.
- **Orders the types** so each is placed after the types its relationships check against (then by priority, then larger
  footprints first). Rules that only keep two types apart (CannotSpawnNear, PreventsNearby, Avoids) work in either order;
  if *Attracted To* or *Requires Nearby* go round in a circle, one of them can't be applied, and a warning names it.
- Gives each type a stable **salt**: `StableHash(biomeName + "/" + prefabName + "#" + copy) ^ seedOffset` — reordering
  lists doesn't move objects; renaming a biome or prefab does.
- Biome entries without a Biome asset are left out.
- Warnings are logged once, and shown in the inspector.

## 5. The placement pipeline (per type, per chunk)

```mermaid
flowchart TD
    A["Candidate cells on a WORLD grid (cell = CandidateCell)<br/>covering the chunk"] --> B{"hash roll ≥ chance bound?<br/>(one hash decides most cells)"}
    B -- yes --> X1["skip"]
    B -- no --> C["candidate = jittered point in the cell,<br/>priority from hash"]
    C --> D{"owned by this chunk?"}
    D -- no --> X2["skip (the neighbour owns it)"]
    D -- yes --> E["WORLD TEST (same answer in every chunk):<br/>areas kept clear, density noise, clusters,<br/>allowed / forbidden biome,<br/>the biome's clearings and thick patches"]
    E -- fail --> X3["reject: Chance / Biome / Ground"]
    E -- pass --> F{"hard relationships vs earlier types<br/>(CannotSpawnNear, RequiresNearby…)"}
    F -- fail --> X4["reject: Relations"]
    F -- pass --> R{"room beside the objects<br/>of earlier types? (§5.4)"}
    R -- no --> X10["reject: Clearance"]
    R -- yes --> G["SITE (exact chunk data):<br/>slope & surface → water → altitude & land shape<br/>→ biome border rules → climate & wetness<br/>→ feature distances → own rules<br/>→ orientation → fit to ground"]
    G -- fail --> X5["reject at that stage"]
    G -- pass --> R2{"still room, the way<br/>it leans now?"}
    R2 -- no --> X10
    R2 -- yes --> H["soft score = product of soft preferences<br/>× Avoids / Attracted To factor"]
    H --> I{"second roll < rawChance × soft / gate?"}
    I -- no --> X6["reject: Chance"]
    I -- yes --> J["valid list"]
    J --> K["collect this type's POSSIBLE spots just across<br/>the chunk borders (world-consistent stages)"]
    K --> L["sort valid spots by priority"]
    L --> M{"max per chunk?"}
    M -- reached --> X7["reject: Limits"]
    M -- ok --> N{"a higher-priority valid or possible spot<br/>of the same type within Hard Spacing?"}
    N -- yes --> X8["reject: Spacing"]
    N -- no --> O{"soft spacing roll, max cluster size,<br/>max per region?"}
    O -- fail --> X9["reject: Spacing / Limits"]
    O -- pass --> P["ACCEPT"]
    P --> Q["Growth: failed spots near accepted copies<br/>get another roll (+ Growth Per Neighbour)"]
```

### 5.1 Why this is deterministic and seam-free

- Every random choice is `PlacementRandom.Value(seed, typeSalt, cellX, cellY, stream)` — a hash with a separate
  **stream** per decision (jitter X/Y, priority, chance, soft roll, yaw, tilt, scale, cluster centre…). No shared RNG,
  so thread timing and load order don't matter.
- A candidate belongs to exactly one chunk (by its world position).
- Across chunk borders a chunk cannot see its neighbour's exact terrain, but it knows exactly which of the neighbour's
  candidates pass the **world-consistent** stages (position, priority, density roll, biome). It treats those as
  "possibly occupied": a spot is kept only if no neighbouring spot could conflict with it. So two chunks can never both
  keep conflicting objects, and each chunk decides the same way whenever it is generated.
- **Requires Nearby** is satisfied only by objects certainly present (same chunk), so it is never broken.
- For the **room between different kinds** (§5.4), respecting every spot that is merely *possible* next door would leave a
  thin strip along every border of a dense forest. There a chunk works out which of the neighbour's spots within 16 units
  pass all their other rules too — it knows that much ground beyond its edge — and gives way to those.
- **Grass** is worked out per tile of 64 × 64 m, not per chunk: a tile waits until the chunks it touches are there.

### 5.2 Density, noise, clearings, clustering, Poisson-like spacing

- **Density:** `probabilityToSpawn` % per m²: 1 → ~1 object per 100 m² → ~576 per 240² chunk, before other rules.
- **Clearings and patches of the biome** (§3.1): two smooth noises per biome, the same for everything in it. *Clearings*
  is a share of the *area*, whatever the noise looks like.
- **Density noise:** smooth value noise (`scale` 40, `octaves`, `strength`, `coverage`) → denser and sparser patches of
  this object alone.
- **Clusters:** about `clusterCount` cluster centres per chunk area (one per cluster cell, hashed position), radius
  `clusterRadius`; density × `insideDensity` inside, × `outsideDensity` outside.
- **Spacing:** the candidate grid (0.7 × spacing) plus hard spacing with priority gives a **Poisson-disc-like**
  distribution (random but never closer than the spacing) without iterative sampling. Soft spacing adds a random
  preference beyond the minimum.
- **Growth:** forests fill in and rock fields spread around accepted copies.

### 5.3 Site evaluation details

| Stage | Hard rule (reject) | Soft preference (multiplier) |
|---|---|---|
| Slope | slope > MaxSlope, < MinSlope, surface kind not allowed | preferred slope range with falloff |
| Water | placement mode (dry, near, away, shoreline, in water + depth + shore distance), distance limits | depth weights (shallow/medium/deep), avoid fast flow |
| Altitude | absolute limits, relative altitude in the biome band, height above water, relief/roughness/curvature limits, required terrain position | biome height band (Gaussian), custom height preference (Gaussian), terrain position fit |
| Biome borders | not allowed near incompatible neighbours / borders | fade toward borders (Border Distance, Biome Centre Preference) |
| Climate | — | moisture / temperature / ground wetness ranges (softness) |
| Features | min/max distance (hard rules) | soft distance rules |
| Own rules | 0 = never here | anything up to 1 |
| Orientation | tilt beyond Max Normal Deviation | — |
| Ground fit | no height satisfies max penetration and floating; too little valid footprint | — |

**Ground contact (`FitToGround`):** the footprint's centre, corners and edge midpoints are rotated and scaled like the
object; the terrain (or the water surface, for floating objects) is sampled under each; the object's **anchor** (by
default the bottom of its bounds, not its pivot) is placed so the centre touches the ground minus *Sink Depth* within
the allowed penetration/floating — otherwise the spot is too uneven and rejected. Something turned any way at all
(*Fully Random*: scree, tumbled rocks) rests on whatever side is down. After spawning, **Verify After Spawn**
measures the real renderer bounds and corrects the height (catches prefabs whose shape changes on creation).

**Orientation:** a uniformly random rotation uses Shoemake's method; *terrain alignment* tilts the up axis toward the
ground normal (limited by Max Tilt); AlongWaterFlow uses the nearest river direction; FaceDownhill/AcrossSlope use the
slope direction.

### 5.4 Room between different objects (`ObjectPlacementEngine.Bodies.cs`)

*Min Spacing* is about copies of one object. Between **different** kinds, every object keeps the room its **real shape**
needs, so nothing grows into anything else:

- Each prefab's outline says how far it reaches sideways at each height. Two objects collide only where they are both wide
  **at the same height**, at the scale, height and lean they really have: a bush fits under a crown but not
  into the trunk, a mushroom right beside it, a tree on a slope does not reach into the one below.
- Types placed first (priority, then size) keep their place; later ones look for another.
- What must stand near something (*Requires Nearby*) may stand as near as that asks for.
- *Room To Other Objects (x)* per object: 1 = its whole shape, 0.5 = may overlap by half, 0 = takes no part (ivy, a nest).
  *Extra Room* is ground around it that stays free as well, on slopes too (a campfire, a statue).
- **Keep Objects Apart** (Objects section) is a factor on all of it: 1 = as measured, 0 = off.

### 5.5 Rules of your own

*Own Rules → Add Rule ▾* on an object or a ground cover. A **Placement Curve** needs no code: how likely something is over
height, height above water, slope, distance to water, water depth, distance to a cliff, temperature, moisture, ground
wetness or clearing — a tree line that thins out, ferns that fade away from a stream. For anything else derive a class:

```csharp
[CreateAssetMenu(menuName = "My Game/Placement/Near The Equator")]
public class NearTheEquator : PlacementRule
{
    public float width = 2000f;

    // 0 = never here, 1 = as likely as the other rules make it.
    public override float Evaluate(in PlacementSpot spot) => 1f - Mathf.Clamp01(Mathf.Abs(spot.Z) / width);
}
```

It appears in *Add Rule ▾* by itself (*New Near The Equator*), and its fields are drawn below the object. `Evaluate` runs on
worker threads, for several chunks at once: read plain fields and the spot only (`Height`, `Slope`, `WaterDistance()`,
`Clearing`, `Climate()`, `Noise(size)`…), take what you need from textures or curves in `Prepare()`, and always give the
same answer for the same spot. Rule assets made in the inspector go to `Assets/Resources/SimpleMovements/World/Placement
Rules/`; several objects can share one.

### 5.6 The environment an object sees (`PlacementEnvironment`, `PlacementFields`)

- **Heights of the actual mesh triangles** at the chunk's base LOD (same diagonal) — objects sit on what is rendered and
  collided with.
- The chunk plus a **16-cell margin** (from the padded height generation), so objects near an edge fit ground just
  across it.
- Water type, surface **as it is drawn** (its edge included), nearest water level, **exact distances** (Euclidean distance
  transforms) to ocean, lake, pond, river, shore; river direction; ground wetness; climate; relief/roughness/curvature
  over a radius; biome gaps.
- **Custom features:** `PlacementFeatures.AddPoint / AddSegment / AddPath(tag, …)` registers roads, paths, settlements
  your game creates; rules with Feature = Custom and that tag keep objects near or away. Register them before the
  chunks around them generate.
- **Areas kept clear:** `WorldAreas.Add(…)` with `WorldAreaRules.NoObjects` (a town, a building site) keeps objects *and*
  grass out. Set it before the chunks generate; for grass that already stands, call `EndlessTerrain.ReplantGroundCover`.

## 6. Landmarks (rare placement)

```mermaid
flowchart TD
    A["Landmark type (Limits > Mode = Landmark)"] --> B["World divided into regions (Region Size, 1000)"]
    B --> C["Per region: Candidates Per Region (48) hashed spots"]
    C --> D["judge each by the COARSE world shape<br/>(biome, pre-erosion height and slope, sea/lakes,<br/>climate, land shape) → score"]
    D --> E["for each slot (Max Per Region):<br/>chance roll (skipped if Guaranteed)<br/>→ best remaining spot respecting Min Distance Between"]
    E --> F["world-wide spacing: drop a pick if a higher-priority<br/>pick of a nearby region is too close"]
    F --> G{"Unique?"}
    G -- yes --> H["only the best pick of the nearest region<br/>to the search centre (spiral search)"]
    G -- no --> I["picks cached per region"]
    H --> I
    I --> J["When the chunk generates: the spot is confirmed<br/>on the exact terrain (rarely fails → not placed)"]
```

Landmark spots are known **before any chunk exists**: `ObjectPlacementEngine.FindLandmarkSpots(plan, min, max, list)`
(map markers, quests, the World Preview's landmark overlay).

## 7. Creating objects (`PlacementInstantiator`) and far objects

- One batch per chunk; the batch **nearest the viewer** is served first (re-evaluated every frame).
- Within `Object Spawn Budget Ms` (2) and `Max Objects Per Frame` (300), at least one object per frame.
- Only objects *Drawn As: Prefab* are copies of their prefab. For painted trees there is an object with nothing but their
  colliders, and only near a player (§8).
- **Pooling** (`Pool Objects`, `Max Pooled Objects` 4000): objects of unloaded chunks are deactivated and reused for the
  same prefab. Scripts can implement `IPooledTerrainObject` (OnReused / OnPooled) to reset their state.
- Removed objects (`EndlessTerrain.RemovePlacedObject`) are skipped when the chunk regenerates.
- **Far objects** (`FarObjectSwitcher`): beyond `Full Object Distance` (150; switching back and forth has 20 % / ≥ 20 u
  hysteresis) the chosen `Far Object Parts` are switched off — colliders (Rigidbodies made kinematic), scripts (except
  `IFarTerrainObject`, which get OnFar/OnNear instead), animators, audio, optionally lights. Renderers and LOD groups
  are untouched, so objects look the same. `TerrainObjectKeepFull` on a prefab root opts out. Switching is spread over
  frames within the spawn budget, nearest chunks first. NavMesh builds temporarily re-enable colliders.

## 8. Painted trees (Drawn As: Painted Tree)

The placement engine decides where each tree stands, how big it is and which way it leans; the Tree Painter's own renderer
draws it. A kind of tree (`TreeKind`: levels of detail, materials, wind, falling leaves, colliders) is made from the prefab
by the painter's builder the moment you drop the prefab or press *From Prefab* — it is the same asset the Tree Painter
window uses, so its settings count for hand-painted trees too.

```mermaid
flowchart LR
    A["Worker: placement result"] --> B["ChunkTrees.From:<br/>every painted tree with its size, turn, colours,<br/>random number and wind phase, sorted into cells"]
    B --> C["Main thread: chunk is shown<br/>→ GeneratedTrees.Show"]
    C --> D["ONE Tree Field for the whole world:<br/>draw calls don't grow with the view distance"]
    B --> E["TreeStandIn objects with the kind's colliders,<br/>pooled, only within Full Object Distance of a player"]
```

- **Colliders** are those of the kind of tree (*Trunk*, *Wood*, *As in the prefab* or *None* — set on the kind). They stop
  players and cars, and a tree shakes when it is hit. With *Colliders* among the *Far Object Parts*, a chunk's trees get them
  once a player is within *Full Object Distance*; far forests cost no objects at all.
- **What a painted tree does not keep:** the scripts of its prefab, and its lights or sounds. Things with scripts that
  matter stay prefabs when you drop them (the box below says so).
- **Leaf Colours** paint the leaves of this object alone: an amount, two colours every tree gets one between, and the size
  of groups with colours alike — autumn in one biome, green in the next, from one kind of tree.
- **Chopping, shaking, finding:** as for painted trees everywhere. `TreeField.TryFind(collider, out field, out tree)` tells
  which tree a collider belongs to; `field.Shake(tree)` shakes it; `field.SetStanding(tree, false)` takes it away **for
  good**, exactly like `EndlessTerrain.RemovePlacedObject` does for an object: the removal is in `RemovedObjects`, is saved
  and sent to other players, and the tree stays away when its chunk comes back. A **dedicated server** draws nothing and so has
  no field. This way works everywhere:

  ```csharp
  // hit = what the axe's ray found; terrain = the EndlessTerrain. In a network game, on the server.
  TreeStandIn tree = hit.collider.GetComponentInParent<TreeStandIn>();
  if (tree != null)
      terrain.RemovePlacedObject(tree.gameObject);
  ```
- **NavMesh:** agents walk around the trunks — baked from colliders it finds the colliders, baked from what is drawn it gets
  a mesh of the colliders' shapes for the moment of the build.
- The whole world's look: *Grass, Trees & Wind* → Painted Trees (Distance, Detail, Shadows, Falling Leaves). The field itself
  is `EndlessTerrain.PaintedTrees.Field`.

## 9. Grass and ground cover

```mermaid
flowchart LR
    A["Worker, with the chunk's objects:<br/>CoverMap — for every square metre how thick<br/>each cover grows (rules, clearings, patches, noise)"] --> B["GroundCoverStreamer, main thread:<br/>which tiles of 64 × 64 m are near the player?"]
    B --> C["Worker: GroundCoverPlanter<br/>= the Grass Painter's planter on the terrain's own triangles,<br/>leaving out trunks, rocks, steep ground, water, areas kept clear"]
    C --> D["Main thread: one tile a frame is handed over<br/>to ONE Grass Field for the whole world"]
```

- Grass is drawn on the GPU (culled there tuft by tuft, simpler and fewer tufts in the distance, wind, blades that bend
  under whoever walks on them) exactly like painted grass — see [Rendering 02](../Rendering/02-Grass.md). There is **no
  GameObject per tuft**.
- It grows around the player this machine shows, as far as each kind's *Max Distance* × *Distance (x)*, ahead of the
  player; a tile that is left behind is dropped, and planted exactly the same when the player returns.
- A **server without a picture** grows none, and works out no cover maps.
- An object that is removed leaves a bare spot (its room) until that ground is planted again: when the player comes back, or
  at once with `EndlessTerrain.ReplantGroundCover(position, radius)`.
- *Grass, Trees & Wind* → Grass & Ground Cover: on/off, Density, Distance, Detail (all factors on what the kinds say), Shadows.
  The field itself is `EndlessTerrain.GroundCover.Field`.

**Wind:** with *Follow The Weather*, grass and painted trees move harder or less with the [weather](13-Weather.md), and the way
it blows. All trees of a scene stand in one wind: if the scene has a Tree Field of its own (painted by hand), that one
says how it blows, for the generated trees too.

## 10. Queries after placement

| API | Use |
|---|---|
| `LoadedTerrain.TryGetChunk / TryGetHeight` | exact collider height of loaded chunks |
| `LoadedTerrain.Chunk.Objects / Placements` | created objects by placement index |
| `FlatSpots.Find(query, results)` | flat, dry, open spots (camps, buildings, portals) |
| `EndlessTerrain.RemovePlacedObject / TryGetPlacedObjectId / RemovedObjects / SetRemovedObjects` | harvesting, saving |
| `EndlessTerrain.PaintedTrees` (`Field`, `Count`), `TreeField.TryFind / Shake / SetStanding` | painted trees (§8) |
| `EndlessTerrain.GroundCover` (`Field`, `Tufts`, `Tiles`), `ReplantGroundCover` | grass (§9) |
| `ObjectPlacementEngine.FindLandmarkSpots` | planned landmarks |

## 11. Configuration (global)

| Variable | Default | Increase | Decrease | Perf |
|---|---|---|---|---|
| Should Spawn Objects | on | — | off: no placement | — |
| Keep Objects Apart | 1 | more room between different objects | 0.5: may overlap by half; 0: off | a third more worker time in dense forests |
| Object Cliff Angle | 45° | fewer "cliffs" for Cliff rules | more | — |
| Object Spawn Budget Ms | 2 | objects appear faster | smoother frames | main thread |
| Max Objects Per Frame | 300 | — | — | main thread |
| Full Object Distance | 150 | full objects farther out | cheaper physics/scripts | big effect |
| Far Object Parts | Colliders, Scripts, Animators, Audio | more switched off | — | — |
| Pool Objects / Max Pooled | on / 4000 | fewer hitches when walking back | memory | memory ∝ pool |
| Grow Ground Cover | on | — | off: no grass | — |
| Ground cover Density / Distance / Detail (x) | 1 / 1 / 1 | thicker, farther, finer grass | weaker graphics cards | GPU, graphics memory ∝ density × distance² |
| Painted trees Distance / Detail (x) | 1 / 1 | farther, finer trees | weaker graphics cards | GPU |
| Shadows (grass, trees), Falling Leaves | on | — | — | GPU |
| Follow The Weather | on | — | off: wind as in the materials | — |

*Performance & Threading* → *Auto-Detect For This Computer* sets the grass's density and distance by the graphics card's
memory, too.

## 12. Performance

- Deciding placement runs on workers; cost ∝ candidate cells × stages reached. A rule that rejects early (biome, chance,
  clearings) is cheap; ground fitting is the most expensive stage. A very dense forest (8 000 objects in one 240 × 240 chunk)
  takes about 0.18 s of one worker thread, a quarter of that for the room between objects.
- Creating objects is the main-thread cost; pooling makes returning to an area cheap. **Painted trees skip it** for
  everything beyond the players' reach — use them for whatever stands in the hundreds.
- **Grass belongs in a ground cover**, not in the object list: as objects, thousands of tufts are thousands of GameObjects
  per chunk. The cover map of a chunk takes about 8 ms of a worker thread for two covers, planting a tile about 30 ms.
- Below an object's chance the inspector says how many a chunk can have at most, before the rules filter spots.

## 13. Debugging

- `PlacementResult.Tried / Accepted / Rejected[type][stage]` counts rejections per stage (Chance, Biome, Slope, Water,
  Altitude, Climate, Feature, Relations, Spacing, Limits, Orientation, Ground, OwnRules, Clearance).
- **Test Placement** (Biomes section; or World Preview right-click → *Test Object Placement Here*) generates one chunk
  without Play mode and writes into every object's box how many were placed and what turned the others down, and into every
  cover's box on how much of the ground it grows.
- The World Preview's **Vegetation** view: clearings sand-coloured, thin growth light green, thick growth dark green.
- In Play mode, *Grass, Trees & Wind* shows how many tufts, tiles and painted trees there are.
- `TerrainMonitor` (optional runtime component) validates object alignment and can fix misaligned objects.

| Symptom | Cause | Fix |
|---|---|---|
| Too many objects | high probability, clusters inside density, growth | lower; set max per chunk |
| None appear | a hard rule rejects all (see rejection counts), wrong biome, slope too strict | loosen the failing stage |
| Fewer than before in a dense forest | the room between different objects (*Clearance* in the test) | lower *Room To Other Objects (x)* of the bushes, or *Keep Objects Apart* |
| Bare places where I want forest | the biome's clearings | *Clearings & Patches* → fewer clearings, or *Start With: Even* |
| An object ignores the clearings | *In Clearings: Ignores* on it | *Stays Out* |
| Objects of different kinds overlap | *Room To Other Objects* 0, or the prefab's meshes are not readable (then its boxes count) | raise it; enable Read/Write on the model |
| Floating / sunken objects | pivot not at the bottom and anchor = Pivot, footprint too small | anchor BoundsBottom, Verify After Spawn |
| Objects in water | water placement Anywhere | DryLand |
| Objects change after editing another object | salt comes from biome/prefab name — renaming moves them; a neighbour of another kind took their room | expected |
| Trees that were chopped are back, others are gone, after changing rules | removed objects are saved by their number in the chunk, and other rules give other numbers | change rules before worlds are played, or clear the saved removals |
| No grass at all | no kind of grass in the cover, *Grow Ground Cover* off, a project that does not draw with URP (the Grass Painter needs it) | see the notes in the cover's box |
| Grass in a town, or under a building placed at runtime | the area was registered after the grass had grown | `WorldAreas` first, or `EndlessTerrain.ReplantGroundCover` |
| Players walk through far trees | their colliders exist within *Full Object Distance* of a player | raise it, or give every player to `EndlessTerrain.SetViewers` |
| A painted tree has no colliders at all | its kind says *None*, or *As in the prefab* and the prefab has none | *Settings* next to Tree Kind → Colliders |
| Hitches when chunks appear | spawn budget too high, pooling off | lower budget, pool on |

**A world made before clearings, patches and the room between objects existed** looks a little different now: every biome
starts with 15 % clearings and some variation, and different objects no longer overlap. For the old look set *Clearings &
Patches* → *Start With: Even* in each biome and *Keep Objects Apart* to 0. (Scree and other *Fully Random* objects
are more frequent than before in either case: they used to be turned down where their tilted boxes did not fit the ground,
and now lie on it as dense as set.)
