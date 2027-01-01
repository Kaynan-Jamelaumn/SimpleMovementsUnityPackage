# Terrain 08 — Biomes

**Scripts:** `Biome/Biome.cs` (ScriptableObject), `Biome/BiomeInstance.cs`, `Biome/BiomeObject.cs`, `Biome/GroundCover.cs`,
`Biome/BiomeWater.cs`, `Biome/BiomeBeach.cs`, `Biome/GroundLayer.cs`, the layout in `Biome/Layout/*` ([06](06-Voronoi.md)), `TerrainHeightSampler.GetTextureBlend /
SampleBiome`, `TerrainGenerator.GenerateBiomeMap`; ready-made biomes in `EditorTools/World/Terrain/BiomeLibrary/`.

---

## 1. Concept: procedural biomes

A **biome** is a kind of environment — desert, forest, tundra, swamp. Procedural biome generation decides **which
biome is where**, so that:

- regions are large and contiguous (territories, not noise speckles);
- placement is plausible (deserts where it is hot and dry);
- borders are gradual (height, textures and objects transition);
- the same seed always gives the same layout.

In this project a biome is an **asset** (`Assets > Create > SimpleMovements > World > Biome`) listed in
`TerrainGenerator > Biomes` together with what grows and stands in it (`BiomeInstance { BiomePrefab, runtimeObjects,
groundCover, pattern }`). A biome **does not** by itself decide water type or ocean: oceans come from the continent field,
and rivers flow through any biome. Its lakes and ponds can be its own, though ([09](09-Water.md) §4.3).

**Ready-made ones:** Terrain Generator → Biomes → **Biome Library...**: pick from the pictures and add them, complete with everything in them (§6).

**One of your own, step by step:** *Add Empty Biome* → **Ready-Made Biome ▾** → the one that comes nearest (or *Empty*). Its asset is made in
`Assets/Resources/SimpleMovements/World/Biomes/`. Then change what you like: its ground (*Ground*), its climate, and what grows in it - drop trees, plants, grass and
rocks on it ([14](14-Object-Placement.md) §1.1). An entry without a Biome asset is left out of the world until it has one; the inspector says so.

## 2. Biome definition — every field

| Group | Field | Purpose | Used by |
|---|---|---|---|
| Identity | `name` | display name; **seeds per-biome noise phases** — keep it unique | Classic noise, landform wobble, splat index |
| Ground | `texture` | the first texture of its ground: it lies everywhere | shader |
| | `groundLayers[]` (`GroundLayer`) | up to five more textures and where each shows: in patches, on slopes, high up, low down, near water ([12](12-Texturing-and-Shaders.md) §A7) | shader |
| | `textureVariations[]` | more textures of the same kind: patches with equal shares | shader |
| Height band | `minHeight`, `maxHeight` | a height band *associated* with the biome — does **not** shape terrain | object/mob default height band (`useBiomeHeightBand`, relative altitude); legacy height-based texturing |
| Shape | `amplitude` | relief height of the first octave / landform scale | height, border bands |
| | `frequency` | features per chunk width | height |
| | `persistence` | roughness (0–1) — **default 1 is very rough** | height |
| | `baseElevation` | vertical offset: makes a biome sit higher/lower | height, border bands |
| | `landform` | the ground's shape ([04](04-Height-and-Landforms.md)) | height |
| | `placement` | Land / Ocean / Volcanic / Beach | layout, texturing |
| | `beach` (`BiomeBeach`) | for Placement = Beach: how wide it is, how far it goes on under water, how rocky a shore may be, islands ([09](09-Water.md) §3.2) | layout, height |
| Selection | `weight` | relative likelihood (with *Use Weighted Biome*) | Voronoi |
| Climate | `idealTemperature`, `idealMoisture` (0–1) | the biome's climate niche | Voronoi, weather |
| | `temperatureTolerance`, `moistureTolerance` | niche width | Voronoi |
| Erosion | `erosionResistance` (0–1) | hard rock erodes less and keeps steeper slopes | erosion |
| | `rainfallErosionMultiplier` (0–3) | water erosion strength | erosion |
| Water | `allowsWaterBodies` | lakes, ponds and springs may originate here | water |
| | `lakeLikelihood`, `pondLikelihood`, `riverSpringLikelihood` (0–3) | per-biome feature frequency | water |
| | `lakeWater`, `pondWater` (`BiomeWater`: look, size, depth, waves) | how its lakes and ponds differ from the world's | water |
| Weather | `weather` (`BiomeWeather`: 12 multipliers 0–3 + presets) | how often each weather happens here | weather |
| Objects | (in `BiomeInstance.runtimeObjects`) | trees, rocks, landmarks… | placement ([14](14-Object-Placement.md)) |
| Grass | (in `BiomeInstance.groundCover`) | mixes of grass, flowers, reeds… | placement, Grass Painter |
| Clearings & patches | (in `BiomeInstance.pattern`) | how much of it is open, and where it is thick and thin | placement |

`ClimateFitness(T, M) = exp(−((T − idealT)/tolT)² − ((M − idealM)/tolM)²)` — 1 at the ideal climate, 0.37 one
tolerance away, 0.02 two tolerances away.

## 3. How a biome is selected at a position — decision flowchart

```mermaid
flowchart TD
    P["World position (x, z)"] --> R{"Placement roles in the biome list?"}
    R --> L["LAND layout: Voronoi sites of Land biomes<br/>(labels from climate fitness × weight × belts × clustering)"]
    L --> BL["Land blend: weights by per-biome distance<br/>(warped, slope-safe bands)"]
    BL --> OC{"Oceans on and an Ocean biome exists?"}
    OC -- yes --> LS["landFactor = smoothstep((LandSide/g + 10) / 20)<br/>(hands over within ~10 units of the waterline)"]
    LS --> OB["Ocean layout at (x/2.5 + 262144, z/2.5)<br/>weights × (1 − landFactor)"]
    OC -- no --> BE
    OB --> BE{"Oceans on and a Beach biome exists?"}
    BE -- yes --> BM["cover = near the waterline, on a sandy shore or round an island<br/>others × (1 − cover), Beach += cover"]
    BE -- no --> V
    BM --> V{"Volcanoes on and a Volcanic biome exists?"}
    V -- yes --> VM["mask = volcano surface mask<br/>others × (1 − mask), Volcanic += mask"]
    V -- no --> S
    VM --> S["Sort by weight"]
    S --> USE{"Consumer"}
    USE -- "height" --> H["Land blend only (GetBlend)<br/>→ landforms, base elevation"]
    USE -- "texture (splat)" --> T["strongest 2–4 entries, renormalized"]
    USE -- "biome map / objects / weather" --> B["top entry (SampleBiome)"]
```

Important consequences:

- **Height uses only the land blend.** Ocean biomes shape the seafloor through their own landform in the ocean branch
  of `ShapeCoast`; volcanic biomes don't shape anything (the volcano does); a beach holds the land behind it back until the sand ends, and puts
  low dunes of its own landform on it.
- **The biome map** (one biome per cell, used by object placement and gameplay queries) is the **top entry of the
  texture blend**, so objects follow the painted ground.
- If no biome has a special role, oceans, volcanoes and coasts keep the land biome that is there.

## 4. Thresholds, ranges and masks — what exists and what doesn't

| Mechanism | Implemented? | Details |
|---|---|---|
| Temperature / moisture niches | **Yes** (soft Gaussian, not hard thresholds) | `ClimateFitness` |
| Altitude-based biome selection | **No** — biomes decide height, not the reverse | climate is cooled by *belts* and continents, which correlates cold biomes with mountains |
| Slope-based biome selection | **No** | slope is used by the ground's layers (rock on slopes), tri-planar projection and objects |
| Voronoi regions | Yes | [06](06-Voronoi.md) |
| Noise-based variation | Yes | climate noise, warp, clustering randomness |
| Biome masks | Yes: blend weights, volcanic surface mask, land/ocean factor, beach cover | |
| Transition zones | Yes: blend bands (base 0.25 × Voronoi Scale, slope-safe widening) | |
| Blending | Yes: heights (weighted), textures (up to 4 per pixel), erosion maps, object border fades, weather (5-sample average) | |

## 5. How the layout avoids artificial blobs

1. **Climate at a scale of several cells** — neighbouring sites get related climates, so the same biome recurs in a
   coherent region.
2. **Cluster bias** — a site prefers what its neighbours are (up to 9×).
3. **Repeat penalty** — prevents several disconnected same-shaped islands.
4. **Jittered, rotated sites** — no visible grid.
5. **Warped borders** — organic outlines.
6. **Mountain belts** — mountain biomes form ranges, not polka dots.
7. **Smooth transitions** — heights, textures and objects fade across borders instead of switching.
8. **Order independence** — the layout never depends on exploration order.

## 6. Biome catalogue: the Biome Library

**World ▸ Biome Library...** (or *Biome Library...* in the Biomes section of the inspector) has **37 ready-made biomes**, each with a picture, and five
ready-made worlds of several of them. Tick what you want and press **Add**. Each biome arrives complete:

| | |
|---|---|
| Land | landform, height, width of the hills, base height, erosion |
| Climate | where it is found (or: on volcanoes, along the sea, under the sea), how often each weather happens there |
| Water | how often there are lakes, ponds and springs; a tinted look for the lakes and ponds of some (swamp, enchanted and corrupted woods) |
| Ground | a first texture and up to five layers over it ([12](12-Texturing-and-Shaders.md) §A7) |
| In it | trees and bushes (as painted trees), plants, mushrooms, fallen logs, rocks, shells, corals..., grass and ground covers, each with rules that say where; clearings and patches |

It takes the trees and plants of the project by the names of their prefabs (`Oak_01`, `Oak_02`... are "Oak"), makes what does not exist yet (grass, rocks, shells,
corals: `Assets/Resources/SimpleMovements/World/Props`, `.../Grass`) and uses again what is there. What a project does not have is left out, and the window
says so. Options in the window's foot: put them *instead of* the biomes there are, turn the sea or the volcanoes on where a biome needs them, and
make the ground textures 10 units wide. All of it is one step for Undo. **Show** makes the world in the Scene view at the nearest place of a biome
(`BiomeFinder`).

For a biome you already have: Climate section → its row → **From The Library ▾** takes over only the land and climate of a ready-made one, only its ground
textures, or everything. An entry without a Biome asset has **Ready-Made Biome ▾**.

A recipe of your own: copy one in `BiomeLibrary.Land.cs`, `.Magic.cs` or `.Sea.cs` and change it; it appears in the window and all menus by itself. A picture
with its name in `BiomeLibrary/Pictures` is shown on its card (one in `Pictures/Faceted` while that ground style is chosen).

### Ground style: Painted or Faceted

All ground textures of the library come in two styles: **Painted** (soft brush strokes) and **Faceted** (flat, angular pieces, like the trees and rocks). Choose the one for new biomes in the
window: *Ground style* at the top, or the two buttons under a biome's ground; the pictures show it. One world may have both.

What is there already goes over from one to the other at any time, and back; where each texture shows stays as it is, and undo works:

| For | Where |
|---|---|
| every biome of the world | Terrain Generator → Biomes → **Ground Style ▾**, or in the window: *Make My ... Biomes Faceted Too* |
| one biome | Biomes → the biome → Ground → **Style ▾** |
| one layer | Biomes → the biome → Ground → its texture field: the faceted ones have `_Faceted` behind their name |

`GroundStyles` finds the styles by their folders: `Scenery/PaintedTerrain/Ground/Textures` has the painted grounds, `Ground/Styles/<style>/<name>_<style>` those of another. A folder with a style of your
own there appears in all of these menus. Textures that do not exist in a style (such as your own) stay as they are.

### Balance: every biome gets its part

The climate decides where a biome is, and most of a world has a medium climate: next to ten others a desert, which wants the hottest and driest of all, would have 0.3 % of
the land, and dunes none at all. So the library **balances** what it adds (*Balance* in the window's foot): it measures how much of the world each biome gets, at four thousand places within
9 km of the start, and raises or lowers the `weight` of the new ones until each has its part (`BiomeBalance`, a few seconds). Your other biomes keep their weights. *Use Weighted Biome* is
turned on for it.

For all of a world at once: *Climate → **Measure Shares*** shows a bar for every biome, **Give Every Biome Its Part** balances them all. Do it again after changing the climate settings or the
biomes.

T / M = ideal temperature and moisture, 0 to 1. The height is the landform's amplitude in world units.

**Open Land**

| Biome | What it is | T / M | Landform (height) | Ground |
|---|---|---|---|---|
| Grassland | Rolling green land with groves of oak and birch, bushes, and wild flowers in the grass. | 0.55 / 0.45 | Plains (4) | `Grass` + `GrassMeadow`, `Dirt`, `CliffMossy` (slopes) |
| Plains | Wide and nearly flat, with tall, dry grass in the wind and a lone tree now and then. | 0.62 / 0.34 | Plains (2.5) | `GrassPrairie` + `GrassDry`, `GrassMeadow`, `Dirt`, `CliffGrey` (slopes) |
| Flower Meadow | Soft hills full of poppies and tulips, with blossoming bushes and a few birches. | 0.57 / 0.55 | Plains (3.5) | `GrassMeadow` + `Grass`, `GrassFlowers`, `CliffMossy` (slopes) |
| Savanna | Golden grass under a hot sun, with umbrella-shaped acacias far apart. | 0.79 / 0.31 | Plains (4) | `GrassDry` + `GrassPrairie`, `DirtRed`, `DirtCracked`, `CliffRed` (slopes) |

**Woods**

| Biome | What it is | T / M | Landform (height) | Ground |
|---|---|---|---|---|
| Forest | Oaks, maples and birches over ferns, bushes, fallen logs and mushrooms, with clearings. | 0.5 / 0.6 | Hills (10) | `GrassForest` + `ForestFloor`, `Moss`, `CliffMossy` (slopes) |
| Autumn Forest | Red, orange and golden trees above a carpet of fallen leaves. | 0.41 / 0.53 | Hills (9) | `GrassAutumn` + `LeavesAutumn`, `LeavesThick`, `CliffMossy` (slopes) |
| Blossom Grove | Pink trees in flower, petals on the grass, and one giant tree in full bloom. | 0.6 / 0.6 | Hills (7) | `GrassBlossom` + `Grass`, `PetalsBlossom`, `CliffMossy` (slopes) |
| Bamboo Grove | Thick stands of bamboo with narrow glades, ferns and mossy stones. | 0.69 / 0.68 | Hills (8) | `BambooFloor` + `GrassForest`, `Moss`, `CliffMossy` (slopes) |
| Redwood Forest | Red giants thirty metres tall, with firs, ferns and huge fallen logs at their feet. | 0.45 / 0.82 | Hills (13) | `ForestNeedles` + `ForestFloor`, `Moss`, `CliffMossy` (slopes) |
| Highland Forest | Rugged uplands with ledges and ravines, under pines, firs and birches. | 0.4 / 0.67 | Highlands (16) | `GrassAlpine` + `GrassForest`, `ForestNeedles`, `CliffGrey` (slopes) |
| Jungle | Tall trees with hanging vines, palms and bamboo, grown over nearly everywhere. | 0.85 / 0.85 | Hills (14) | `JungleFloor` + `Moss`, `DirtMud`, `CliffMossy` (slopes), `DirtMud` (by water) |

**Dry Land**

| Biome | What it is | T / M | Landform (height) | Ground |
|---|---|---|---|---|
| Desert | Dry, stony ground with cacti, bleached bones and sandstone boulders. | 0.85 / 0.14 | Dunes (12) | `SandStony` + `SandSmooth`, `DirtCracked`, `CliffSand` (slopes) |
| Dunes | A sea of sand in great waves, empty but for a rare oasis with palms. | 0.88 / 0.1 | Dunes (11) | `SandDunes` + `SandSmooth`, `SandStony` |
| Badlands | Red tablelands and canyons with pillars of stone, dead trees and thorny scrub. | 0.72 / 0.17 | Plateau (18) | `DirtRed` + `DirtCracked`, `SandStony`, `CliffRed` (slopes) |

**Cold And High**

| Biome | What it is | T / M | Landform (height) | Ground |
|---|---|---|---|---|
| Taiga | Endless pines and firs over needles and moss, with berries and mushrooms. | 0.28 / 0.6 | Hills (9) | `ForestNeedles` + `GrassForest`, `Moss`, `SnowPatchy`, `CliffGrey` (slopes) |
| Snowy Forest | Pines, firs and oaks under fresh snow, with frosted logs and drifts. | 0.13 / 0.7 | Hills (9) | `Snow` + `SnowPacked`, `SnowPatchy`, `CliffSnowy` (slopes) |
| Snowy Plains | White and wide: drifts of snow, spikes of ice and a few bare trees. | 0.06 / 0.45 | Plains (4) | `Snow` + `SnowPacked`, `Ice`, `CliffSnowy` (slopes) |
| Tundra | Snow melting on moss and lichen, with dwarf shrubs, stones and cairns. | 0.16 / 0.32 | Plains (8) | `TundraMoss` + `SnowPatchy`, `Pebbles`, `CliffGrey` (slopes) |
| Glacier Valleys | High, icy peaks with broad valleys that glaciers have carved. | 0.08 / 0.58 | Glacial (55) | `Snow` + `SnowPacked`, `Ice`, `CliffFrost` (slopes), `CliffIce` (slopes) |
| Mountains | Bare rock, scree and boulders, with pines and alpine grass on the lower slopes. | 0.35 / 0.42 | Mountains (60) | `GrassAlpine` + `GrassMeadow`, `Pebbles`, `CliffGrey` (slopes), `Snow` (heights) |

**Wet Land**

| Biome | What it is | T / M | Landform (height) | Ground |
|---|---|---|---|---|
| Swamp | Low, misty wetland full of murky ponds, willows, dead trees, reeds and water lilies. | 0.62 / 0.9 | Wetland (2) | `SwampMoss` + `DirtMud`, `Moss`, `CliffMossy` (slopes), `DirtMud` (by water) |

**Magic**

| Biome | What it is | T / M | Landform (height) | Ground |
|---|---|---|---|---|
| Enchanted Forest | Turquoise and violet trees, glowing flowers and mushrooms, crystals, and a world tree that shines. | 0.53 / 0.76 | Hills (8) | `GrassEnchanted` + `CloverEnchanted`, `CrystalGround`, `CliffMossy` (slopes) |
| Mushroom Forest | Mushrooms as tall as trees over a floor of threads and little caps that glow in the dark. | 0.56 / 0.86 | Hills (8) | `Mycelium` + `Moss`, `ForestFloor`, `CliffMossy` (slopes) |
| Corrupted Dark Forest | A dying wood of black and violet leaves, bare trees, bones and obsidian, with glowing veins in the ground. | 0.35 / 0.84 | Highlands (10) | `CorruptedSoil` + `Corrupted`, `VolcanicAsh`, `CliffDark` (slopes) |
| Crystal Grove | Blue uplands where trees and clusters of crystal grow from the rock. | 0.3 / 0.27 | Highlands (10) | `CrystalGround` + `GrassEnchanted`, `CrystalField`, `CliffCrystal` (slopes) |
| Volcanic | Painted over volcanoes: cracked basalt with embers in it, ash, obsidian and burnt trees. | volcanoes | Plains (10) | `VolcanicAsh` + `CliffDark`, `LavaCracks`, `CliffDark` (slopes) |

**Beaches And Sea**

| Biome | What it is | T / M | Landform (height) | Ground |
|---|---|---|---|---|
| Beach | Lies along the sea: soft sand and low dunes with palms, shells, driftwood and a stranded boat, going down into shallow water. | 0.7 / 0.55, shore | Dunes (1) | `SandBeach` + `SandSmooth`, `SandShells`, `CliffSand` (slopes), `SandReef` (low), `SandWet` (by water) |
| Rocky Shore | The beach of cold coasts: pebbles, boulders and driftwood, with kelp in the water. Next to a warm Beach the climate decides which one a coast gets. | 0.22 / 0.5, shore | Plains (0.6) | `Pebbles` + `SandStony`, `CliffGrey`, `CliffGrey` (slopes), `SandWet` (by water) |
| Deep Sea | The usual bottom of the sea: rippled sand with stones, a little seaweed and sunken anchors. | 0.5, sea | SeaPlain (10) | `Seabed` + `SandDeep`, `SeaMoss`, `CliffSea` (slopes) |
| Sea Ravines | Rocky ground under the sea, cut by deep ravines. | 0.4, sea | SeaRavines (22) | `SandDeep` + `SeaMoss`, `Seabed`, `CliffSea` (slopes) |
| Coral Reef | Shallow, warm water over gardens of coral, giant clams and seagrass. | 0.85, sea | SeaReef (30) | `SandReef` + `ReefBed`, `SeagrassBed`, `ReefBed` (slopes) |
| Kelp Sea | Cold, rocky ground with forests of kelp. | 0.2, sea | SeaRocky (8) | `SeaMoss` + `SeagrassBed`, `SandDeep`, `CliffSea` (slopes) |
| Tropical Lagoon | Shallow, clear water over white sand, with small gardens of coral, starfish and giant clams: made to swim and dive in. | 0.9, sea | SeaPlain (4) | `SandReef` + `SeagrassBed`, `ReefBed`, `ReefBed` (slopes) |
| Seagrass Meadow | Meadows under the sea: wide fields of waving seagrass between banks of pale sand. | 0.6, sea | SeaPlain (6) | `SeagrassBed` + `SandReef`, `SeaMoss`, `CliffSea` (slopes) |
| Frozen Sea | Dark, ice-cold water. Icebergs drift on it, most of them larger than a house. | 0.06, sea | SeaPlain (9) | `SandDeep` + `Pebbles`, `SeaMoss`, `CliffSea` (slopes) |
| Sunken Ruins | A town the sea has taken: broken columns, statues and jars on old paving, grown over with weed. | 0.65, sea | SeaPlain (5) | `Seabed` + `StoneBricks`, `SeaMoss`, `CliffSea` (slopes) |
| Glowing Deep | The dark bottom of a deep sea where nothing but crystals, polyps and strange veins in the ground gives light. | 0.4, sea | SeaRavines (14) | `AbyssGlow` + `SandDeep`, `CliffDark` (slopes) |

Special effects per biome are limited to what the systems above support: its ground, wetness near water (all biomes),
snow cover (weather, all biomes above the snow line), and weather events via `BiomeWeather`.

## 7. Biome blending — where each consumer blends

| Consumer | How many biomes | Weights |
|---|---|---|
| Terrain height | all within the band (typically 1–3) | blend weights; relief with its own narrower weights |
| Erosion resistance / rainfall | all | blend weights |
| Splat textures | strongest 2–4 (**Splat Textures Per Pixel**, default 4) | renormalized |
| Biome map (objects, grass, gameplay) | 1 | top of texture blend |
| Object and grass border fade | own biome vs others | distance to border (`GetBiomeGaps`) |
| Look of a lake or pond | 1 | the biome at its centre |
| Weather | 5 samples within ~60 u | average of ideal climates and weather factors (centre counts 4×) |

## 8. Configuration summary

See the Voronoi, Climate and Height chapters for the layout settings. Key biome-asset guidance:

| Field | Typical | Notes |
|---|---|---|
| amplitude | plains 3–8, hills 10–20, highlands 15–25, mountains 40–80 | tallest massifs ≈ 2.6 × amplitude |
| frequency | 0.8–2 | per chunk width |
| persistence | 0.35–0.5 | default 1 is too rough |
| baseElevation | −10 … 40 | separates lowlands from uplands |
| weight | 0.5–2 | balance coverage |
| tolerances | 0.2–0.4 | narrower = more distinct niche |

## 9. Debugging biomes

| Problem | Cause | Fix |
|---|---|---|
| A biome never appears | niche outside the world's climate range, weight tiny, landform belt affinity low | World Preview → Climate; widen tolerance |
| Biomes look like blobs / patches | low climate scale, Cluster Strength 0 | climate multiplier 5–10, cluster 0.5 |
| Two biomes produce identical terrain | same name (same noise phase) and settings | rename |
| Objects of the wrong biome along coasts | ocean biome takes over within ~10 u of the waterline | expected; adjust object water rules |
| Volcano has no special texture | no Volcanic biome | add one |
| "Biome 4 of 5 is without its Biome asset" | an entry was added and has no asset yet: it is left out of the world | assign one, or *New Biome Asset ▾* |
| Textures don't match height bands | `minHeight/maxHeight` don't shape terrain; *Texture Based On Voronoi Points* is the only working texturing mode in the streaming pipeline | keep it ON (see [Texturing](12-Texturing-and-Shaders.md)) |
