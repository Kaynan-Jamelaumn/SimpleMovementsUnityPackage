# Terrain 09 — Water: Oceans, Lakes, Ponds, Rivers, Waterfalls

**Scripts:** `Water/WaterGenerator.cs`, `WaterSettings.cs`, `ChunkWaterContext.cs`, `WaterMapData.cs`,
`WaterVolume.cs`, `Oceans/OceanGenerator(.Cliffs).cs`, `Oceans/SeaStacks.cs`, `Lakes/LakeGenerator.cs`,
`Lakes/LakeFeature.cs`, `Rivers/RiverGenerator(.Tracing, .Spill, .Path, .Junctions, .Levels, .Raster).cs`, `Rivers/RiverCourse.cs`,
`Rivers/RiverPath.cs`, `Rivers/RiverRaster.cs`, `Rivers/Waterfalls.cs`, `Rivers/Resources/SimpleMovementsWater.shader`.
**How it is drawn:** `Water/WaterLooks.cs` (the materials and waves in use), `Mesh/MeshGenerator.Water.cs`,
`Mesh/WaterMeshBuilder.cs` with `Water/WaterLattice.cs` (the finer surface with waves), `Mesh/WaterMeshData.cs`,
`Water/GeneratedWater.cs` (the moving surface, for floating and the view below), and the custom water system in
[`Scenery/PaintedTerrain/Water`](../../Scenery/PaintedTerrain/README.md) — its shaders, materials, wave table and underwater view.
**Per biome:** `Biome/BiomeWater.cs`. **Queries:** `Queries/WaterQuery.cs`.
**Inspector:** `EditorTools/World/Terrain/` — `TerrainGeneratorEditor.Water.cs`, `.WaterLooks.cs`, `WaterLookTools.cs`,
`WaterShaderInBuilds.cs`.

---

## 1. Philosophy: water bodies are geographic features, not height ranges

A naive terrain generator fills everything below a "water level" with water. That produces flooded valleys, lakes
that leak over their rims, and rivers that are just wet stripes. Here each water type is a **feature with its own
placement rule, its own water level and its own way of shaping the terrain**:

| Type | Decided by | Water level | Shapes the terrain by |
|---|---|---|---|
| **Ocean** | a low-frequency *continent field* | `Water Level` (sea level) | beaches, cliffs, shelf, seafloor, islands, sea stacks |
| **Lake** | one candidate per lake-grid cell, in the best hollow of the cell | just below the lowest point of its natural rim | gentle bowl + guaranteed rim; the shore follows the land |
| **Pond** | same system, finer grid, smaller, shallower | same | same |
| **River** | springs (and lake outlets) traced downhill; rivers that meet go on as one | below both banks, evened out — only goes down | valley, channel, banks, gorges, waterfalls |
| **Waterfall** | steep stretches of a river | falls and calmer pools | steep channel, plunge pool |

Every feature is a pure function of `(world position, seed, settings)`, computed **once** and cached globally, so every
chunk sees exactly the same oceans, lakes and river paths — that is what keeps water seamless across chunks.

`WaterGenerator.ClearCaches()` must be called whenever the seed or settings change (the TerrainGenerator does it in
`Awake`). It first waits until no thread of a stopped world works any more (`TerrainWorkerPool.AwaitEnded`): what such a thread
still works out belongs to the world before, and would be taken for a part of the new one — a river on a dam, a pond on a pillar.

## 2. Water in the chunk pipeline

```mermaid
flowchart TD
    A["HeightGenerator starts a chunk"] --> B["WaterSettings.From(TerrainGenerator)<br/>(immutable snapshot, thread-safe)"]
    B --> C["WaterGenerator.CreateChunkContext(padded area)"]
    C --> C1["LakeGenerator.GatherForRect:<br/>lakes + ponds overlapping the area"]
    C --> C2["RiverGenerator.Gather:<br/>every river whose source is near enough to get here:<br/>River Max Length, or 8 × River Spacing if that is less<br/>(+ junctions resolved)"]
    C2 --> C3["+ terminal lakes of those rivers"]
    C1 --> C4["resolve each lake's final water level"]
    C3 --> C4
    C4 --> C5["ChunkWaterContext: rasterize rivers<br/>(carve, channel, bank, surface, flow, hints)"]
    C5 --> D["1. RecordLandSide per cell (coastline)"]
    D --> E["2. ApplyPreErosion per cell:<br/>lake bowl + rim, min(height, river carve)"]
    E --> F["Erosion"]
    F --> G["3. ApplyPostErosion:<br/>coast ≥ sea + 0.25,<br/>lake rims ≥ crest,<br/>river banks ≥ crest, channel ≤ profile"]
    G --> H["4. BuildWaterMap:<br/>type, surface, shore level, flow, wetness per cell"]
    LK["WaterLooks: which material and waves<br/>each kind of water has, and each biome's lakes"] --> I
    H --> I["Water mesh (worker) → Water GameObject (main)"]
    I --> M["Moving surface: things that float,<br/>the view below the water"]
    H --> J["Wetness → vertex colour R + _WetnessMap texture"]
    H --> K["Object placement water rules"]
```

**Why carve before erosion *and* enforce after:** carving first lets erosion weather lake shores and river valleys into
natural shapes; the post-erosion pass then re-applies hard guarantees so erosion can never breach a rim, raise a
channel bed above its water, or lower a coast below the sea.

---

## 3. Oceans

### 3.1 The continent field (`OceanGenerator.LandSide`)

```mermaid
flowchart LR
    P["(x, z)"] --> W["domain warp:<br/>scale 0.3·S, strength 0.1·S"]
    W --> C["continent = fbm(p'/S, 2 octaves)"]
    W --> D["detail = fbm(p'/(0.35·S), 3 octaves)"]
    C --> SP["+ 0.8·exp(−r²/R²)<br/>(keep spawn on land, R = Spawn Land Radius)"]
    SP --> SUM["side = continent + 0.3·detail − Ocean Threshold"]
    D --> SUM
    SUM --> LS["outside ±0.1 of the threshold:<br/>large-scale term alone decides<br/>(no inland 'seas' from detail)"]
    LS --> OUT["side > 0: land · side < 0: ocean · 0: coastline"]
```

`S = Continent Scale = Voronoi Scale × Continent Scale Multiplier` (350 × 18 = 6300). `side / ContinentGradient`
(with `ContinentGradient = 1.5 / S`) is an approximate distance to the coast in world units.

A large, low inland area therefore **stays land** (or becomes a lake) instead of silently turning into sea.

The seed moves the noise by `seed × 0.0001`, folded into 256 … 512 where that is more than 256 (`NoiseOffset`; the noise repeats every
256): with the seeds of the hub world, up to two billion, a float had no digits left for the place itself, and coasts, climate and the
borders of biomes ran in steps of up to 100 units.

### 3.2 Ocean terrain (`ShapeHeight`)

```mermaid
flowchart TD
    T["Terrain (land height, relief)"] --> SL{"side ≥ 0 (land)?"}
    SL -- yes --> IN["inland = land + Inland Rise × smoothstep(dist / Inland Rise Distance)"]
    IN --> CO["coastal = sea + Beach Height × smoothstep(dist / Beach Width)"]
    CO --> CC{"coast character > 0?<br/>(0 beach … 1 cliff)"}
    CC -- yes --> CL["coastal = lerp(coastal, CliffProfile, character)<br/>(1–3 tiers, ledges, notches, scree)"]
    CC -- no --> BL
    CL --> BL["height = lerp(coastal, inland, smoothstep(dist / Coast Blend Width))"]
    SL -- no --> SH["shelf = smoothstep(offshore / (Shelf Width × (1 − 0.75·character)))"]
    SH --> FL["floor = sea − (Ocean Depth − undulation) × shelf<br/>or the ocean biome's seafloor landform"]
    FL --> RK["rocky shallows at the foot of cliffs"]
    RK --> IS["islands where fbm(p / Island Scale) > threshold<br/>(fading in away from the mainland)"]
    IS --> ST["sea stacks off cliff coasts"]
    ST --> OUT["seafloor height"]
    BL --> OUT2["land height"]
```

- **Sea level:** `Water Level` — only oceans use it.
- **Ocean mask:** a cell is ocean water when `side < 0` **and** its terrain is below sea level.
- **Depth:** `Ocean Depth` (35) at the end of the shelf; varied by land relief (±30 %) or an ocean biome's landform.
- **Shoreline:** where terrain crosses sea level; land within the beach band (+ 2 mesh vertices) is clamped to at least
  `sea + 0.25` after erosion so the water never z-fights with the beach (rising to that within a square or so of the waterline).
- **An even waterline (`KeepWaterline`):** within two mesh squares of the coastline the finished ground is at most a 35 % slope, above the
  water as below it, and gets steeper quickly behind that — so a cliff stands behind a narrow foot of rock, and the edge of the sea is a clean
  line and not a row of teeth (see 7.2). Further out the seabed goes down bit by bit (`SeabedNear`) and does not drop away in one square. Both go by
  the true distance (`CoastDistance`): the coast field is often several times steeper than its usual gradient, above all around the spawn
  land, and everything measured in it is narrower there. Erosion can't undo it.
- **The land behind the beach lies above the sea:** hollows of a gentle plain can be deeper than the plain is high. Up to 500
  units inland (fading out until 1000) they get shallower instead of going below sea level (`AboveTheSea`) — dry land that lies lower than the
  sea beside it looks wrong, and rivers could only cross it on a dam. The beach goes on below the water (6 % slope).
- **Coasts vary along their length:** a slow *coast character* field (`CoastCharacter`, 520-unit noise) alternates
  beaches, rocky shores and cliffs; `Coast Cliff Frequency` sets how much is cliff. Cliff tops vary in height (up to
  `Coast Cliff Height`), swing in and out (headlands, coves), have notches that drop toward the sea (natural ways up),
  and are terraced into 1–3 faces (`Coast Cliff Terraces`).
- **Sea stacks:** at most one small group per `Sea Stack Spacing` cell, only off cliff coasts a short way offshore —
  isolated towers with fluted outlines, stepped tops and rocky aprons. Each stands clear of the shore by the true distance, outside the strip along the
  waterline where the ground is kept low (two squares of the mesh; it moves further out until it does): in there only a low, jagged spit would be left of it.
- **Islands:** `Island Frequency` sets the threshold (`lerp(0.55, 0.05, f)`); islands rise to `sea + Island Peak Height
  + relief × 0.35`. They keep away from the mainland by the true distance, so that no ditch of sea is left between the two.
- **Volcanoes** stand on land or out at sea, never across a coast ([Volcanoes](05-Volcanoes.md) §2).

#### Beaches: a biome along the sea

A biome with **Placement = Beach** (`Beaches.cs`; the Biome Library has *Beach* and *Rocky Shore*) lies along the coast wherever the coast character is sandy enough, from the
shallow water over the sand to where the land begins, and round the islands. It is painted over whatever land biome is behind it and takes no part in the land layout. Several of them share
the coast by their climate: palms in the south, pebbles in the north.

| Setting (Biome asset ▸ Beach) | Default | |
|---|---|---|
| Width / Width Variation | 40 / 0.5 | how far inland, and how much that changes along the coast |
| Under Water | 30 | how far its ground goes on below the waterline, before the Ocean biomes take over |
| Rocky Shores | 0.35 | 0 = only where there is no rock at all, 1 = below cliffs, too |
| Edge | 14 | how gradually it goes over into the land |
| Islands | on | also round islands in the open sea |

- The land behind it holds back until the sand ends (`HeldBack`), so a hill does not start in the surf, and its own landform makes low dunes on it (`WithDunes`).
- It needs *Oceans* on, and coasts that are no cliffs: lower *Coast Cliff Frequency* for more of it. The nearest coast is *Spawn Land Radius* (700) away from the start or more.
- **Show Nearest** in the Water section makes the world in the Scene view at the nearest one.
- Without a Beach biome nothing changes: such worlds are the same as before, to the last digit.
- **Continental drainage:** the inland rise makes land generally climb away from coasts, and river tracing adds a gentle
  pull toward the nearest coast, so rivers tend to reach the sea.

---

## 4. Lakes and ponds

### 4.1 Placement flowchart

```mermaid
flowchart TD
    A["Lake grid cell (spacing ≥ Lake Spacing,<br/>enlarged so the largest lake fits inside one cell)"] --> B["rng = Random(Hash(cell, seed, salt))"]
    B --> C{"roll < chance × 3?<br/>(cheap early out)"}
    C -- no --> X["no lake"]
    C -- yes --> D["radius = lerp(min, max, rng^1.6) (skewed small)<br/>irregular shape = circle × (1 + 3 cosine harmonics, Σ ≤ 0.38)"]
    D --> E["FindHollows: heights on a grid over the cell (up to 9 × 9);<br/>from the 3 deepest hollows down to their lowest spot;<br/>+ 1 random place. Best first: even ground, no hill"]
    E --> F["for each place, until one has everything:"]
    F --> H{"near the coast, or rim slope (max − min)/(2R)<br/>> Max Site Slope?"}
    H -- yes --> N1["next place"]
    H -- no --> I["Level = lowest of 12 rim samples − Shore Freeboard<br/>(pond on leaning ground: up to 1 u higher, with a low bank)<br/>and not deeper than 1.3–1.6 × the target depth;<br/>14 u outside the land is at most 1.8 u (lakes: 3) lower,<br/>and at most 8 u (lakes: 14) higher: not at the foot of a cliff"]
    I --> J{"on a hill: centre higher above the water<br/>than about half the depth?"}
    J -- yes --> N1
    J -- no --> K["FollowLand: in 20–48 directions the shore lies where the ground<br/>is about a metre (lakes: two) above the water,<br/>55–100 % of the irregular shape"]
    K --> K2{"more than that to dig even so?"}
    K2 -- yes --> N1
    K2 -- no --> L{"roll < chance × biome likelihood ×<br/>lerp(0.35, 1, depression)?"}
    L -- no --> N1
    L -- yes --> M{"pond: overlapping a lake,<br/>or in the way of a river?"}
    M -- yes --> N1
    M -- no --> N{"lake and rng < Outlet Chance?"}
    N -- yes --> O["outlet at the lowest rim point<br/>(starts a river)"]
    N -- no --> P["lake"]
    O --> P
```

- **Hollow:** the lake looks for the place where water would gather anyway, so it lies in the land instead of being dug into it.
- **Water level:** `lowest rim point − Shore Freeboard` — water sits just below where it would spill. (A higher freeboard than usual puts lakes and ponds deeper in the land;
  the limits for how deep they may be cut in grow with it, so there are not fewer of them.)
- **Boundary:** where the ground rises out of the water, at most the irregular outline; water only exists inside `ρ < 0.9`
  (ρ = distance / outline radius in that direction). Between the directions it is a round curve (a B-spline), not a polygon.
- **Rivers and lakes:** a river that comes as close as a lake's rim flows into it, if the lake lies lower. A pond near a river
  takes the next hollow, or there is none.

### 4.2 How a lake shapes the terrain (`LakeFeature`)

```
                 rim (guaranteed ≥ level + 0.15 + freeboard)
   terrain  ____/‾‾‾\__                                 __/‾‾‾\____ dam slope fades
                       \___          water          ___/            into terrain
                           \_______________________/
              bowl: starts as gently as the shore, then rounds off to its depth
          ρ:  1.0+  0.9                0                0.9  1.0+
```

- `ApplyTo` lowers ground that is higher than the basin: a bowl of the lake's depth below the water, and beyond the waterline a shore
  that starts gently and gets up to 31° steep (`0.6 · d² / (d + 5)`). Ground that is lower already stays as it is; a little of
  the land's own relief is kept.
- The rim: any gap in the natural rim is raised to the crest `WaterLevel + 0.15 + freeboard`. Three units behind the outline it begins to fall
  away, gently at first and then at up to 22°; beyond `Rim Width` as a **dam slope** of 0.58 (~30°) over `Dam Fade Length`
  (`max(16, 2 × Rim Width)`) — a bank, not a plate with an edge around it. Terrain already higher is never touched. `KeepRim` does the same again
  after erosion, but does not fill the valley of a river there.
- `Rim Width = max(Shore Rim Width, 1.5 × mesh vertex spacing)`, so the water mesh edge always lands on a rim vertex
  and the shoreline is always **a closed loop** — no leaks.
- The ground goes evenly through the waterline: the bed falls as steeply and as far on the one side as the rim rises on the other, before the
  bowl begins. Nothing of the land's own relief is left right at the line, and a rim that was raised goes on below the water (see 7.2).

**Ponds** are the same system at `Pond Spacing` with pond radius/depth/slope settings. **Terminal (endorheic) lakes** form where a
river gets trapped in a basin it can't spill out of; they belong to that river. The water gathers in the basin as it would (`FillBasin`: as high as the
land closes around it, at most 9 u above its bottom, the shore where the land rises out of it). Where there is no such basin, a lake is dug: radius
`clamp(max(18 + length × 0.012, 1.7 × River Mouth Width), 18, 70)`, smaller where the land, the sea or another lake leaves no room. Such a lake stands
as little as possible above the land around it: where its shore would need a bank more than 4 u high (`HighestBank`), it would lie behind a dam, and there is no river.
The river is never wider than half of its lake, so its end is seen as a lake and not as a dead end.

### 4.3 Every biome its own lakes and ponds (`BiomeWater`)

Biomes → a biome → **Water Here**, stored in the Biome asset, for lakes and for ponds:

| Setting | Range | Meaning |
|---|---|---|
| Water Bodies | on/off | off: no lakes, ponds or springs in this biome |
| Lakes / Ponds, River Springs | 0–3 | how likely they are here, compared with the world's chance |
| Look | material | a green, murky one for a swamp, a clear one for the mountains. Empty: as everywhere |
| Size (x), Depth (x) | 0.25–2, 0.25–3 | compared with the generator's sizes. A lake never leaves its cell of the lake grid, so near the cell's edge it is made as big as fits |
| Waves (x) | 0–2 | compared with the generator's Wave Size; 0 = still water |

The biome at the **centre** of a lake decides, for the whole lake: it looks the same from every shore. A river's terminal
lake takes the look and depth; its size comes from the river. **Oceans and rivers run through many biomes, so they look the
same everywhere** (Water → Looks).

---

## 5. Rivers

### 5.1 Source: springs and outlets

```mermaid
flowchart TD
    A["River grid cell (River Spacing 1000)"] --> B["rng = Random(Hash(cell, seed, SpringSalt))"]
    B --> C{"roll < chance × 3 × (1 + snowmelt)?"}
    C -- no --> X["no spring"]
    C -- yes --> D["spring point: 15–85 % inside the cell;<br/>on a crest or saddle: down the slope until<br/>the land rises behind it, at most 40 u"]
    D --> E{"near the ocean coast?"}
    E -- yes --> X
    E -- no --> F["elevation = base height − sea<br/>factor = smoothstep((elev − MinSpring) / MinSpring)"]
    F --> G{"factor > 0 and<br/>not inside a lake?"}
    G -- no --> X
    G -- yes --> H["likelihood = biome River Spring Likelihood<br/>(0 if !allowsWaterBodies)<br/>snow = above Snow Line Height"]
    H --> I{"roll < chance × likelihood × factor ×<br/>(1 + Snowmelt Springs × snow)?"}
    I -- no --> X
    I -- yes --> T["Trace(spring)"]
    L["Lake with an outlet"] --> T2["Trace(outlet point, outward direction,<br/>surface capped at the lake level)"]
```

### 5.2 Tracing a river downhill (`RiverGenerator.Trace`)

This is the core "Heightmap → flow direction → accumulation → path" step. Instead of computing flow accumulation over a
whole grid (which would need the whole world), each river is **traced as a walker** over the deterministic base terrain,
once, and cached.

```mermaid
flowchart TD
    S["start point"] --> L0["loop: step = 10 units, until River Max Length away from the start,<br/>or 8 × River Spacing if that is less<br/>(at most twice as long: it is not cut off in the open)"]
    L0 --> H["height of the base terrain here; record point"]
    H --> OC{"continent side < 0?"}
    OC -- yes --> MO["mouth = Ocean → stop<br/>(trapped, if the sea lies higher than the ground it came over)"]
    OC -- no --> LK{"as near as the rim of another lake?"}
    LK -- yes --> ML["mouth = Lake → stop<br/>(trapped, if the lake lies higher)"]
    LK -- no --> SP{"following a spill route?"}
    SP -- yes --> NXT["take the next spill waypoint"]
    SP -- no --> PIT{"8 steps without a new lowest point (trapped in a pit),<br/>or an outlet that turns back to its own lake?"}
    PIT -- yes --> TR["truncate back to the pit bottom"]
    TR --> FS{"TryFindSpillPath:<br/>priority flood from the pit"}
    FS -- found --> NXT
    FS -- "none (enclosed basin,<br/>> 20 deep, or 40 spills)" --> END["stop → terminal lake"]
    PIT -- no --> G["downhill = −gradient (central differences ±8 u)"]
    G --> CB["+ 0.5 × pull toward the nearest coast<br/>(continent field gradient)"]
    CB --> MEA["meander: rotate by Meander ×<br/>(Perlin(arc/λ + phase) + 0.5·Perlin(arc/0.37λ))<br/>(coast pull and meander fade out on ground steeper than 6–24 %:<br/>there water runs straight down)"]
    MEA --> IN["direction = 0.45 × desired + 0.55 × previous (inertia)"]
    IN --> ADV["advance 10 units"]
    ADV --> L0
    NXT --> L0
    MO --> POST["post-process"]
    ML --> POST
    END --> POST
    POST --> CUT["meander cut-offs (loops too close to themselves)"]
    CUT --> MIN{"spring river shorter than River Min Length?"}
    MIN -- yes --> DROP["discarded"]
    MIN -- no --> EXT["extend 3 points into the ocean / lake"]
    EXT --> BP["BuildCourse: round bends, widths, depths,<br/>how high the water may stand"]
```

**The ground it walks on** is a grid of heights 10 units apart that all rivers share (`RoughHeight`): where there are many, they come by the same places again
and again. The finished course looks at the ground itself again. A river is followed no further than 8 × *River Spacing*: where there are that many it has met another one
long before, and all of them have to be followed before the first chunk can be made (thousands of springs with a small spacing and a long *River Max Length*).

**Spill paths (pits):** when the walker is trapped, `TryFindSpillPath` runs a **priority flood** (like filling a basin
with water) on a world-aligned grid around the pit (61 × 61 nodes at 20-unit spacing, then 60-unit spacing): it always
expands the node reachable with the least water, until it reaches ground lower than the pit, or the ocean or a lake that lie
lower. (Water that lies higher is in the way, and so is the lake the river comes from: what flows out of a lake never comes back to it.) The route crosses the rim at its
**lowest saddle**; the river follows it with its water held at the pit level, which becomes a **gorge** cut through the saddle. The grid's long straight lines are led
to and fro first, by as much as rivers wind elsewhere (`Wind`: by noise, and in a regular swing besides): otherwise the river would look like a canal.

### 5.3 The course of a river (`RiverGenerator.Path`, `RiverCourse`)

| Quantity | Formula |
|---|---|
| Bends | the traced walk is smoothed 3 times, and then wherever a bend is tighter than `1.5 × halfWidth + bank/2 + 2` (`SmoothCourse`) — the water before and after a bend never overlaps |
| Extra points at drops | segments whose natural height changes > 3 u are halved down to ~1.2 u (`RefineDrops`) |
| Progress | `distance / max(length, River Max Length / 2)`: a short river stays a brook |
| Width | `lerp(Source Width, Mouth Width, progress^0.6)`, up to `1 + Width Variation` times as wide or as many times as narrow (perlin): it never shrinks to a thread; a spring begins in a point (`BeginInAPoint`: half an ellipse) and its first 40 u are narrower; the last 80 u before the sea widen by up to 70 % (estuary). On steep ground only half as wide (from 12 % to 57 %: `Narrow`), and wider with the water of others (5.5). Never below 1.6 mesh squares, so that the river has no gaps |
| Depth | `River Depth × lerp(0.4, 1, progress)`; brooks that are only a few squares wide are shallower, and so is the mouth at the sea (1.2). A spring on level ground wells up as a film of water that gets deeper over 14 u |
| **How high the water may stand** | running minimum of the ground in the middle, right beside the water and where the bank ends, on both sides, minus the freeboard — **never rises downstream** — capped by the source lake level, not below the receiving sea/lake level |

This **course** (`RiverCourse`) is a river on its own. What is drawn is its **path** (`RiverPath`), after it is settled which rivers meet.

### 5.4 River width and depth — example

Defaults: source 5, mouth 26, variation 0.35, depth 3, valley slope 28°. Halfway along a river of 1300 u or more (progress 0.5):
`width = lerp(5, 26, 0.5^0.6 = 0.66) = 18.9`, varied between 18.9 / 1.35 = 14 and 18.9 × 1.35 = 25.5; depth = 3 × 0.7 = 2.1. If the river runs 12 u below the
surrounding land there, the valley half-width is `2.2 × 9.5 + 6 + 5 + 12 / 0.53 = 54.5` units.

### 5.5 Rivers that meet (`RiverGenerator.Junctions`)

Rivers are traced independently, so two often end up in the same valley. There the smaller one flows **into** the bigger one, and from
there on they are one river with one water level. (There used to be a switch for this, *River Junctions*, and one for the cut-offs of 5.2.
Off, rivers ran through each other at different heights, with walls of water between them; both always happen now.) Every two rivers have a **fixed order** (`RiverCourse.Compare`): the one that reaches lower
water goes on, or else the longer one, or else the one with the lower number of its source.

```mermaid
flowchart TD
    A["Question 1, EndOf(A): walk A from its source"] --> B{"a river B further up in the order near by?<br/>distance ≤ both half-widths (as wide as they can still get) + bank + 8<br/>+ up to 45 when one lies lower (its valley needs room)"}
    B -- no --> A
    B -- "yes, and B really is there<br/>(EndOf(B): B may end before)" --> C["A ends here, in B<br/>(left out if only a stub < 90 u is left,<br/>or if B would have to cut in > 8 u deeper)"]
    A --> L{"near the lake B ends in?"}
    L -- yes --> C2["A ends in that lake"]
    C --> D["Question 2, WaterOf(B): from there on B has A's water, too:<br/>width = √(both widths squared, added), as deep as A at least,<br/>no higher than A's where it arrives, and level along A's<br/>whole mouth (a fall is above it, not beside it)"]
    D --> E["Question 3, PathOf(A): A turns into B in a bend, a little downstream,<br/>nowhere lower than B's water; in B's channel it has B's level,<br/>in B's valley it is low enough for the valley's side"]
    E --> F["A.JoinsRiver = B"]
```

- Question 1 only depends on rivers further **up** in the order, question 2 on those further **down**, question 3 on those further up again.
  Nothing goes round in circles, so chunks can ask from any thread in any order; each answer is worked out once and cached.
- Where A comes in at B's first few steps, those are left out: A is B's upper course (`RiverPath.GoesOn`), not a thorn beside it. A is led
  to B's first point then, however near B comes to it further down: above the place where A flows in, B would be an arm without water. B goes on there as wide as A
  is, and grows from there (by at most 0.2 per unit).
- Where a river comes out of a lake or flows into one its banks part, in a curve that is as long as the river is wide (`OpenInto`: 60 % wider at the shore, and more in the lake), and
  its bed rises to 1.4 u below the water. Not where it falls into the lake.
- A river is never wider than its bends, the lake it ends in or the river it flows into have room for, and a lake's outlet has the water of all that flow into the lake.
- If any of this fails for a river, that river is left out. It never runs through the others.
- Close to the sea every river has a mouth of its own (two may be one bay), instead of turning along the beach.

### 5.6 Water levels and waterfalls (`RiverGenerator.Levels`, `Waterfalls`)

What the ground allows is a staircase: long level stretches, and a drop wherever the land falls. `Grade` evens it out: the level is averaged
over ±34 u three times — always lower than before, by at most 2.5 u, never rising downstream. Small steps become an even slope; a cliff keeps
its fall, with a notch in its edge. Over the last 80 u it runs out level into the water it flows into, and it has that one's level a few units before it is there. Then steep
stretches become waterfalls (section 6), all points are put on round curves (`RoundBends`: a corner would be a step in the water beside it), and `Finish` gives the river its bed and valley:

| Quantity | Formula |
|---|---|
| Valley sides | `tan(Valley Slope)`; steeper beside a mountain (1.3 × the land's own slope, so the mountain stays) and below steep water (they never reach under the banks of the water further up); at most 5 : 1. They start level at the bank: `slope · d² / (d + 5)`, and go over into the untouched land in a curve as well (`IntoValley`: over up to 4 u of height, less in a shallow valley) — not in an edge |
| Valley half-width | `2.2 × halfWidth + 6 + 5 + cut / (slope − the land's slope)`, each side at most 45 u long, capped at `Max Valley Width` — a shallow cut makes a wide gentle valley, a deep cut a **gorge** |

### 5.7 Rasterizing rivers into a chunk (`RiverGenerator.Rasterize`)

The rivers are drawn from the biggest to the smallest, whatever order they come in. For each cell the **nearest place** on the river is found:
its water level, width and current count there, so the water has one level across the river everywhere.

| Array | Meaning | Combined by |
|---|---|---|
| `Carve` | pre-erosion target: the channel, and the lowest valley side that any stretch near the cell wants (never under the river's own bank), fading out past the valley edge | min |
| `Channel` | post-erosion channel: rounded (brooks: more like a V), and the shore beside it | min |
| `Bank` | post-erosion: the bed and the shape of the shore, also where the river crosses a hollow (else the ground would drop away beside the water in one square); the bank's crest for `max(4, 1.5 squares)`; then falling away at 23° for 14 u, and by then down to the untouched land in any case (`BankShare`), so that a raised bank is a slope and not a wall | max |
| `Level`, `Flow` | water level and current of the nearest place; within 6 u of a bigger river (or a quarter of its own width) they go over into that one's, and the bed goes with the level. Water that comes in fast churns on for up to 11 u in the bigger river | biggest river first |
| `Edge`, `Dir` | distance from the edge of the nearest river's water (negative in it) and its direction (shore, wetness, placement) | nearest |

Current: `clamp(0.4 + grade × 12, 0.4, 4)` along the river, slower at the banks. Below a steep stretch it takes about 9 u to slow
down. It goes on a little way into the lake or sea.

Where the water falls or runs fast, its level at a cell is that of a place up to 6 u further up or down the river (`FindLips`): further up in the middle, and a bit of
noise. So the edge of a fall is a ragged curve across the river, and not a ruler line.

### 5.8 How river leaks are prevented (bends, confluences)

"Leaks" are places where a river's water stands next to ground that lies lower — the water would
visibly float above a hole, or run on a dam. Every mechanism below exists to stop that:

| Situation | Prevention |
|---|---|
| Surface would rise downstream | running minimum — surface only goes down |
| Water above a bank | the ground is checked beside the water and where the bank ends; post-erosion banks are raised to at least the crest |
| River along a hillside | on steep ground rivers run straight down |
| Land that falls away steeply behind a raised bank | the bank comes down to it within 14 u |
| The outlet of a lake running back into it, or into a higher one | it takes the way on which the water spills, or there is no outlet |
| A sea or lake that lies higher than the ground the river came over | the river stays in its basin, in a lake of its own |
| Low land behind the beach | lies above the sea (§3.2) |
| Tight meander loop passing beside itself | **meander cut-off**: the loop is removed and the neck filled with points (like a real oxbow cut-off) |
| Channel before and after a bend overlapping | bends are never tighter than the river is wide |
| Two rivers side by side or across each other | they **meet**: one ends in the other, at its level |
| River beside a lake | flows into it; ponds keep away from rivers. An outlet that begins right along the shore stays level with its lake until it leaves it |
| River cutting through a lake's rim all the same | the lake's water level is **lowered** to that river (`ComputeLakeWaterLevel`; hardly ever happens) |
| Valley of a lower stretch cutting under the bank of a higher one | valley sides are steeper there, and the bank is kept |
| Erosion filling a channel | channel and shore re-applied last, after erosion |

---

## 6. Waterfalls (`Waterfalls.Shape`)

```mermaid
flowchart TD
    A["river points with their evened-out water level"] --> B["find steep zones: surface grade ≥ tan(Waterfall Min Slope 17°)<br/>(one short gentler segment < 12 u allowed inside)"]
    B --> C{"total drop ≥ Waterfall Min Drop (4)?"}
    C -- no --> R["stays rapids"]
    C -- yes --> D{"shorter than a drop needs?<br/>(1.7 mesh squares, or drop / 2.4)"}
    D -- "yes: a cliff" --> E1["the water starts to fall a little before the edge, in a notch"]
    D -- no --> E2["a cascade: ledges of uneven height at uneven distances<br/>(on average Tier Height; at least 3.5 river widths apart),<br/>each: a drop, then a calmer pool, cut 0.9–2.2 u into the slope.<br/>Too steep for pools: it falls as the ground does"]
    E1 --> G["plunge pool at the foot: a little wider and deeper"]
    E2 --> G
    G --> H["RiverFall { position, direction, top, bottom, length }"]
    H --> I["water mesh: the steeper, the whiter (from 28 % to 90 %)<br/>and without waves; the shader draws streaks that run down with the current"]
```

A river running off a cliff, a plateau edge or a sea cliff falls in one drop; down a mountain, a volcano or a massif's ledges it runs as a cascade, white all the way.
(Equal tiers at equal distances looked like the rungs of a ladder.) The water follows
the land, so a mountain keeps its shape; the land beside a fall is the river's narrow valley. A drop always takes up more than one
square of the mesh: with a sheer one, every vertex would be either above or below it, and the fall would come out as a row of teeth.
Pools sit no higher than the water did before, so it is never raised above its banks. Lake outlets and confluences can have falls too.

---

## 7. The water map, wetness and the water mesh

### 7.1 Classification per cell (`ChunkWaterContext.Classify`)

```mermaid
flowchart TD
    C["cell (height h)"] --> L{"inside a lake/pond water zone (ρ < 0.9)<br/>and h < lake level?"}
    L -- yes --> LW["Lake / Pond, surface = lake level"]
    L -- no --> O{"continent side < 0 and h < sea level?"}
    O -- yes --> OW["Ocean, surface = sea level"]
    O -- no --> R{"inside a river's water (edge ≤ 0)<br/>and h < its level?"}
    R -- yes --> RW["River, surface + flow"]
    R -- no --> D["Dry; shore level = the level of the nearest water<br/>(lake shore zone, river, near coast)"]
    LW --> WT["wetness = 1"]
    OW --> WT
    RW --> WT
    D --> WD["wetness = (1 − smoothstep(dist / Wetness Distance))<br/>× (1 − smoothstep(heightAbove / Wetness Height))"]
```

### 7.2 Water mesh (`MeshGenerator.GenerateWaterMesh`, `WaterMeshBuilder`)

- Same squares and LOD as the terrain mesh, triangle for triangle, so shorelines cross cleanly. Each square is cut in two along the diagonal that lies closer to the
  ground (`MeshGenerator.CutOtherWay`): with the same cut everywhere, brooks and shores along the other diagonal were rows of teeth.
- Water stays as fine as up close when the ground of a distant chunk gets coarser. So that the coarse ground does not close over a brook, its corners are lowered until
  it is below the water wherever there is some (`OpenForWater`).
- A square is drawn when **any** corner is wet. Dry corners sit at `min(shore level, terrain)`, so the flat water slides
  **under** the shore and the visible shoreline is exactly where terrain crosses the water surface — no gap, no floating
  edge.
- That makes the ground's shape decide how the shoreline looks. The mesh only knows the ground at its corners: with a step at the waterline, or a
  steep bank beside a flat bed, the line jumps from corner to corner, and a diagonal shore becomes a **row of teeth**. So oceans, lakes and
  rivers all shape the ground the same way: for about a square and a half on **both** sides of the line it is one even slope.
- The sea goes up and down with its waves. Beside a beach that is less than 0.25 u above it, its surface goes on for a square below the ground (`IsWashedOver`), so that rising
  water runs out on the sand instead of ending at the edges of the squares. Nothing else takes that square for water.
- A square touching several water types uses the lowest enum value (Ocean < Lake < Pond < River): a river mouth square is
  drawn as the body it flows into.
- Squares past the chunk's own extent are skipped (the neighbour draws them), so transparent water is never blended twice.
- One submesh/material slot per look in the chunk; with plain looks always the five types Ocean, Lake, Pond, River,
  Waterfall (squares whose wet corners differ by more than 1.2 × the vertex spacing).
- Vertex data for shaders: colour R = depth (0–1 over 10 u), G = type, UV0 = world position / 20, UV1 = flow.

**For looks of the custom water system** (`SimpleMovements/Anime Water`) the worker builds a finer surface with the same
shoreline (`WaterMeshBuilder`):

- Each square is cut into as many smaller ones as the waves and the shore foam of its look need (about eight points to a
  wave); *Surface Detail* makes that finer or coarser. The inspector tells the distance between points for each water.
- Every point carries what the shader wants to know, as the mesh of a hand-made `WaterBasin` does: depth, distance to the
  drawn shore, wave size, its place in the wave table.
- Where **different waters meet** (a river mouth, a lake's outlet), one look **goes over into the other**: the one that is drawn later
  (Ocean < Lake < Pond < River < a biome's own lakes) goes on over the other one for 14 m, a hair above it, and covers less and less of it
  (vertex colour B = 0.99 × what is missing). Each has waves of its own, so there both are calm (vertex colour A), and no gap shows.
- **Falling water** is part of the river's surface: vertex colour G goes from 1 (river) to 1.25 (falls) with the steepness, and the shader
  turns it white, in streaks that are drawn out the more the steeper it falls. Only with a material of its own in the Waterfalls slot the steepest squares are a
  separate surface, which goes over into the river like any other.
- The shader measures the depth of the water at right angles to its surface: straight down, there would be none below a waterfall that is seen
  from its foot.
- The distance to the shore counts up to where the look's foam ends at the latest, and stays the same from there on. Ponds seem twice as far
  from their shore: their foam is half as wide as a lake's.
- Everything depends on the world around a point only, so neighbouring chunks fit together without a seam. For that a chunk's heights are
  worked out a little beyond its border: 16 cells, and 22 where a river is near (only there different waters meet).

### 7.3 Looks: materials, waves and the water shaders

Terrain Generator → **Water → Looks**. Each kind of water has a **material** and a **Wave Size** (a factor on the waves the
material describes: 1 for oceans, 0.6 for lakes, 0.3 for ponds, 0.15 for rivers):

| Slot | Empty means | Ready-made for it |
|---|---|---|
| Oceans | as Default | Natural Ocean, Ocean |
| Lakes | as Default | Natural Lake, Anime, Anime Soft, Realistic |
| Ponds | as Lakes | the same |
| Rivers | as Default | Natural River, River (their patterns follow the current) |
| Waterfalls | as Rivers, with white water | the same |
| Default | a plain water the generator makes itself | — |

- **Start With** *Natural / Anime / Plain* sets all of them at once. New generators start with *Natural*; scenes you already
  have keep what is in their slots.
- The list beside each slot has the ready-made looks and **Make My Own Copy**, which copies the material to
  `Assets/Resources/SimpleMovements/World/Water/` and uses the copy. *Edit This Look* opens the material's own settings right
  there: colours, clearness, waves, foam, current, light and haze below the surface.
- *Switch On What The Water Needs* appears while URP's Depth or Opaque Texture is off (foam around rocks and players, light on
  the ground; what is under water looks bent).

**`SimpleMovements/Anime Water`** (URP) draws them: real 3D waves, ripples, a net of light, foam that rolls to the shore and
around everything that stands in the water, moving light on the ground, and its own view from below. All water with the
same look moves with the same waves — generated or made by hand — from one table on the graphics card (`WaterWaveTable`).
The generated world leaves at least two places in it for water you make by hand; a look without a place works its waves
out in the shader. Fast and falling water with *Follow The Current* on is drawn in torn white streaks that run with the current, with dark
water between them (*Foam On Fast Rivers* sets how much; falls are white in any case).

**`SimpleMovements/Water`** (URP and Built-in) is the plain water: it reads only the mesh. Shallow/deep colour by depth,
wave variations in world space (none at the shoreline), flow-mapped ripples that move downstream (two phases cross-faded so
they never stretch), Fresnel sky reflection, foam along shores, on rapids (speed > 1.2) and all over waterfalls. In HDRP a
plain transparent fallback takes its place.

**Your own material** works in every slot, too. If its shader moves the surface up and down, the points of the mesh are the
terrain's own (only looks of the custom water system get the finer surface), and nothing floats on those waves.

A slot, a wave size or *Surface Detail* changed **while the game runs** is used by chunks generated from then on (a biome's own
look after `RefreshGenerationCaches()`, the inspector's *Clear Voronoi / Biome Cache*). Changes *inside* a material show at
once.

### 7.4 Swimming

Where a character swims is asked for every position (`WaterQuery.TryGetWater`), from the water map of the loaded chunks:
exact per cell, with the still surface (waves don't throw swimmers about).

For **drowning**, *Enable Swim Detection* gives each wet chunk a trigger **BoxCollider** spanning its water cells (lowest bed
to highest surface). It is only the "near water" filter: `Submersion` then decides every frame whether a head is really
under the surface, and calls `OxygenManager.SetUnderwater(true/false)`.

### 7.5 Floating, and the view below the surface

- `WaterQuery.TryGetMovingSurface(position, who, out float surface)` gives the height of the surface **as it is drawn, waves
  included** — for boats, barrels, a floating lamp. It works on generated water and on water made by hand (`WaterBasin`).
  Water without waves of the custom system stands still here, too.
- A camera under generated water with such a look gets the custom system's **underwater view** (`UnderwaterView`): colour and
  haze by depth, beams, moving light, the surface from below, and a clean waterline. Its shader
  `Hidden/SimpleMovements/Underwater` is named by nothing else in a scene, so `WaterShaderInBuilds` notes it in every
  TerrainGenerator while Unity builds the game.

---

## 8. Interactions with other systems

| System | Interaction |
|---|---|
| Erosion | water carves before erosion; guarantees after; erosion droplets don't know about water bodies |
| Climate | coastal moisture (oceans); rain shadow is independent of water |
| Biomes | lake/pond/spring likelihoods and `allowsWaterBodies`; look, size, depth and waves of their lakes and ponds (§4.3); ocean biome seafloor; rivers flow through any biome |
| Textures / shader | wetness → darker, glossier ground (vertex colour R and `_WetnessMap`) |
| Weather | rain wets the ground (shader globals), independent of water bodies |
| Objects, grass | water placement modes (dry, near, shoreline, in water: bottom/surface/submerged), depth, flow, distances, measured to the shoreline as it is drawn |
| NavMesh | a build from what is drawn sees the water's surface with the terrain's own squares, not the finer one |
| Mobs / portals | never spawn in water (`SpawnGround`, `FlatSpots`) |
| World Preview | lakes/ponds/rivers stamped on the map (rivers traced on all cores first) |

## 9. Configuration (water)

| Variable | Default | Increase | Decrease | Performance |
|---|---|---|---|---|
| Enable Water | on | — | off = zero cost | — |
| Water Level | 0 | raises sea (oceans only) | — | — |
| Enable Oceans / Continent Scale Mult. / Ocean Threshold | on / 18 / −0.2 | bigger continents / more ocean (higher threshold) | smaller / rarer oceans | cheap noise |
| Beach Width / Height, Coast Blend Width, Shelf Width, Ocean Depth | 30 / 2.5, 140, 260, 35 | wider/higher beaches, softer coasts, gentler shelf, deeper sea | — | — |
| Inland Rise / Distance | 40 / 3000 | land climbs more from the coast; rivers drain seaward | flatter continents | — |
| Island Frequency / Scale Mult. / Peak | 0.3 / 1.4 / 14 | more/bigger/taller islands | fewer | — |
| Spawn Land Radius | 700 | bigger guaranteed land around 0,0 | — | — |
| Coast Cliff Frequency / Height / Terraces | 0.35 / 26 / 0.5 | more/taller/terraced cliffs | beaches | — |
| Sea Stack Chance / Spacing / Max Height | 0.3 / 220 / 30 | more stacks | fewer | — |
| Enable Lakes, Lake Spacing / Chance | on, 900 / 0.35 | sparser (spacing) / more (chance) | — | lake evaluation per cell (a few hundred base-height samples, once) |
| Lake Min/Max Radius, Max Depth, Max Site Slope, Outlet Chance | 45/130, 10, 0.3, 0.5 | bigger, deeper, allows slopes, more outlet rivers | — | — |
| Ponds: Spacing / Chance / Radius / Depth / Slope | 220 / 0.25 / 8–22 / 2 / 0.45 | — | — | — |
| Shore Rim Width / Freeboard | 12 / 0.6 | safer rims, higher shores | risk of visible thin rims | — |
| Enable Rivers, River Spacing / Chance | on, 1000 / 0.35 | fewer / more rivers | — | **river tracing dominates water cost** |
| River Min Spring Elevation / Min Length / Max Length | 10 / 350 / 2600 | fewer short streams / longer rivers (and a larger search radius per chunk, up to 8 × River Spacing) | Max Length ↓ = rivers get wide sooner | Max Length ↑ = more rivers gathered per chunk |
| Source / Mouth Width, Width Variation | 5 / 26, 0.35 | wider rivers. Only one of half River Max Length gets as wide as a mouth, or one that takes in others | narrower (at least 1.6 mesh squares) | — |
| Meander / Wavelength | 0.55 / 180 | twistier / longer bends | straighter | — |
| River Depth, Valley Slope, Max Valley Width, Bank Freeboard | 3, 28°, 150, 0.8 | deeper, gorge-like, wider valleys, higher banks | — | — |
| Enable Waterfalls | on | — | off: rapids instead of falls | small |
| Waterfall Min Drop / Tier Height / Min Slope | 4 / 12 / 17° | fewer falls / ledges of a cascade further apart / falls only at steep cliffs | more falls and ledges | — |
| Wetness Distance / Height | 14 / 4 | wider wet band | only banks | — |
| Snow Line Height / Snowmelt Springs | 90 / 1 | more mountain springs | — | — |
| Wave Size: Oceans / Lakes / Ponds / Rivers | 1 / 0.6 / 0.3 / 0.15 (0–2) | higher waves than the look says | calmer; 0 = still | bigger waves need fewer points |
| Surface Detail | 1 (0–2) | rounder waves, finer foam at the shore | 0 = the terrain's own points | worker time and vertices ∝ 1 / spacing² (about 1 ms per chunk at 1) |
| Enable Swim Detection | on | — | no trigger boxes: no drowning (swimming still works) | one box per wet chunk |

## 10. Debugging water

| Symptom | Likely cause | Fix / check |
|---|---|---|
| Water appears above terrain (floating) | a material of your own that lifts the surface at the shore, too; changed settings without clearing caches | use a look of the custom water system (calm at the shore); restart Play |
| The water is flat, or drawn plainly | Wave Size 0, Surface Detail 0, a plain material in the slot, or the project does not draw with URP | Water → Looks says which |
| Waves look edged | Surface Detail too low for the length of the waves | raise it, or make the waves longer in the look |
| No foam around rocks, nothing looks bent under water | URP's Depth / Opaque Texture is off | *Switch On What The Water Needs* |
| No underwater view in a **build** only | the shader is missing from the build | keep `WaterShaderInBuilds.cs`; the scene must contain the TerrainGenerator (one made by code: add the shader to *Always Included Shaders*) |
| Lakes of a biome don't get the biome's look | the lake's centre lies in another biome | expected: the centre decides |
| Other lakes and rivers after a change of Level Of Detail | the shore of a lake has to fit the squares of the terrain, so its place and its lowest point are not quite the same - and so is the river that flows out of it | expected; decide on the Level Of Detail first |
| Shorelines with corners as large as the squares of the terrain | high Level Of Detail | lower Level Of Detail |
| A river or lake breaks off at a chunk's border, or stands beside it at another height | settings changed while the game ran: the chunks beside it have the old ones | stop Play and start it again (the inspector says so). The world in the Scene view makes no more chunks after a change until *Rebuild World* |
| Rivers are narrower than River Mouth Width | they are shorter than half of River Max Length, or run down a slope | expected; lower River Max Length, or raise the widths |
| Rivers end in small lakes everywhere | terrain with many enclosed basins (Wetland, Dunes) | expected (endorheic); raise Inland Rise so land drains |
| Too few rivers | biome spring likelihood 0, `allowsWaterBodies` off, springs below Min Spring Elevation | biome water settings |
| Lake missing where expected | slope > Max Site Slope, too close to the coast, no place without digging deep; a pond in the way of a river | World Preview → Water |
| The first chunks of a world take many seconds | very many rivers (a small River Spacing with a high River Chance): each is followed once, before the chunk is made | the text at the end of the inspector's *Water* section says how many springs that are; raise River Spacing |
| A river ends in a small lake close to the sea | the ground it came over lies lower than the sea | expected; raise the biome's Base Elevation or Inland Rise |
| Rivers look coarse, brooks are very wide | high Level Of Detail: the terrain's squares are 6–12 units, and a river is at least 1.6 of them wide | lower Level Of Detail |
| Gaps between water and shore | Shore Rim Width below 1.5 vertices (auto-raised) — or custom LOD mismatch | keep base LOD for water |
| `OnTriggerEnter` of the water fires far from water | the trigger is a whole-chunk box | expected; ask `WaterQuery.TryGetWater` or `IsUnderwater` for the exact water |
