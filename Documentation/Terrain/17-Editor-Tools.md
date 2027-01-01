# Terrain 17 — World Preview and Editor Tools

**Scripts:** `EditorTools/World/Terrain/TerrainGeneratorEditor*.cs` (≈25 partial files),
`TerrainGeneratorEditor.Preview.cs` (World Preview), `GenerationStatsWindow.cs`, `WeatherSystemEditor.cs`,
`WorldInScene.cs` (the world in the Scene view), `BiomeLibrary/` (the ready-made biomes and their window), `BiomeFinder.cs`, `BiomeBalance.cs`, `GroundStyles.cs`, `GroundLayerDrawer.cs`, `GroundPreview.cs`, `ObjectPresets.cs`, `CoverPresets.cs`, `ObjectChooser.cs`, `BiomeFiller.cs`, `WaterLookTools.cs`,
`EditorTools/World/Terrain/EndlessTerrainEditor.cs`, runtime helper `TerrainMonitor.cs`.

---

## 1. The TerrainGenerator inspector

The default inspector would list ~150 fields; the custom editor groups them into foldout **sections**, each with
tooltips, **Reset To Recommended** / **Reset To Default** buttons, and greyed-out fields that currently have no effect:

See The World In The Scene · World Preview · Terrain Configuration · Noise Configuration · Terrain Shape (Landforms) · Volcanoes & Calderas ·
Height Range & Texture · Texture Variations · Terrain Material (Tri-Planar Shader) · Voronoi / Biome Grid · Natural
Biome Placement (with **Border Check**) · Climate · Erosion – Thermal · Erosion – Hydraulic · Water · Weather ·
Performance Stats · Erosion Debug Visualization · Other Configuration · Biomes (everything that grows in them, §1.1) ·
Objects · Grass, Trees & Wind · Performance & Threading (recommended values for *this* PC).

**Validation warnings** appear at the top when settings are individually valid but known to produce artefacts:

| Warning | Why |
|---|---|
| No biomes assigned | nothing to generate |
| A biome entry without its Biome asset | it is left out of the world until it has one |
| Erosion Padding ≤ Droplet Lifetime | droplets leave the padded area → seams |
| Climate Scale < 3 × Voronoi Scale | climate varies cell to cell → salt-and-pepper biomes |
| Blend band < 10 u, or Relief Transition Width < 0.15 with relief landforms | walls between biomes |
| Blend band > 0.6 × biome region width | every point mixes several biomes → biomes look alike |
| Border Warp Scale < Voronoi Scale | jagged, self-crossing borders |

**Border Check** samples the base terrain around a point every few units and measures how steep the ground is along
biome borders (share steeper than 40°, the worst biome pair), with a **Soften Borders** suggestion.

### 1.1 The Biomes section

Everything about a biome in one place. **Biome Library...** opens the window with the ready-made ones, **Ground Style ▾** shows the ground of all biomes painted or faceted ([08](08-Biomes.md) §6). A biome's header takes drops, too, and has *Show* (the
nearest place of it, in the Scene view) and ▲ ▼ ✕; open it for:

| Part | What you do there |
|---|---|
| **Biome Asset** | the asset, or *Ready-Made Biome ▾*: one of the 37 of the Biome Library, complete ([08](08-Biomes.md) §6) |
| **Drop bar** | drop prefabs of trees, bushes, rocks, plants, grass, buildings — also the kinds of trees and grass the painters made. Each becomes what suits it and starts with fitting rules; a box says what was chosen, and why something could not be added |
| **Ground** | its textures and where each shows - patches, slopes, high, low, near water -, with a picture of how they mix; *Ready-Made Ground ▾* takes those of a library biome, *Style ▾* shows them painted or faceted ([12](12-Texturing-and-Shaders.md) §A7) |
| **Objects** | *Paint All Trees* (every tree at once becomes a painted tree), *Add Object ▾* with 28 presets, *Paste As New*. Each object: *Presets ▾*, *⋯* (copy, paste rules, duplicate, move, copy or move to another biome, remove), *Auto-Configure*, and its rules in foldouts with a one-line summary each |
| **Grass & Ground Cover** | *Add Cover ▾* with 10 presets; each cover is a mix of kinds of grass with its shares, density, look and rules |
| **Clearings & Patches** | *Start With ▾* (7 patterns), five settings, and a small live map of the result; *Show In The World* opens the preview's Vegetation view |
| **Water Here** | likelihood, look, size, depth and waves of this biome's lakes and ponds ([09](09-Water.md) §4.3) |

**Test Placement** at the top generates one chunk where the Scene view looks, without Play mode: every object's box then says
how many were placed and what turned the others down, every cover's on how much of the ground it grows.

The rules themselves are explained in [Object Placement](14-Object-Placement.md); every field has a tooltip.

### 1.2 The Water section's looks

*Start With* Natural, Anime or Plain; or per kind of water a material, chosen from the ready-made looks beside the field,
its *Wave Size*, and *Edit This Look* with the material's own settings, right there. *Make My Own Copy* keeps the
ready-made look as it is. See [Water](09-Water.md) §7.3.

### 1.3 Grass, Trees & Wind

How the grass and painted trees of the whole world are drawn: density, distance, detail, shadows, falling leaves, wind by
the weather — with buttons that open the Grass Painter and Tree Painter, and in Play mode how much has grown. What grows
where is set in the biomes.

### 1.4 See The World In The Scene

The first section generates the **real world in the Scene view, without Play mode and without a player**: *Show World In Scene*.
It is made by the game's own code — the same chunks with the same ground, erosion, textures, water, painted trees, objects
and grass — around the Scene view's camera. Fly on (right mouse button + W A S D, Shift = faster) and it is generated ahead
of you, while what is left behind goes again.

| Setting | What it does |
|---|---|
| **View Distance** | how far around the camera there is a world. More shows more of the land at once, and takes longer |
| **Objects Within** | only chunks this near get trees, objects and grass; beyond, there is bare ground and water. For a wide view keep it small: a dense forest has thousands of objects in every chunk |
| **Follow The Camera** | off: the world stays where it was made |
| **Water And Wind Move** | lets the Scene view draw all the time (its *Always Refresh*) |
| **Rebuild After Changes** | generates it again a second after a setting of the Terrain Generator or of a biome changed; otherwise press *Rebuild World* (changes inside a prefab or a material need no rebuild for what is drawn with it) |

*From Above* looks down on it, *Remove* takes it away; a small box in the Scene view has the same buttons and says how far it
has come. A right-click on the World Preview's map → *See The Real World Here* shows the place under the mouse.

- **Nothing of it is saved** with the scene, and nothing in the scene is changed. It goes away by itself when you press Play, when
  scripts are compiled again and when the scene is closed.
- **It holds still after a change**: once a setting differs — changed here, in a biome's own inspector, or by Undo — no more of it is generated until *Rebuild World*. New chunks would
  not fit to those that are there: rivers and coasts would break off at their borders.
- It is only there to be looked at: no portals, mobs, caves, NavMesh, terrain colliders, weather or falling leaves, and areas
  that your game keeps clear while it runs (`WorldAreas`) are overgrown.
- For scripts: `WorldInScene.Show(generator, position)`, `Rebuild()`, `Remove()`.

## 2. World Preview

### 2.1 What it represents

A top-down map of the world from the **current settings**, without entering Play mode: heights, biomes, oceans, lakes,
ponds, rivers, volcanoes, climate, slopes and landmarks. North (+Z) is up, east (+X) right.

It samples the **base terrain before erosion** (erosion only changes small-scale detail) and **before lake/river
carving** in the height channel (lakes and rivers are *stamped* on the map from their features), one sample per pixel —
so features smaller than a pixel can fall between samples.

### 2.2 How it is generated without building the world

```mermaid
flowchart TD
    A["Generate Preview"] --> B["outside Play mode: clear Voronoi + water caches<br/>(fresh settings; the world in the Scene view keeps them<br/>while it has the same ones, and holds still otherwise)"]
    B --> C["resolution² pixels over Area Size, centred on Center"]
    C --> D["Parallel.For, 8 rows at a time (cancellable progress bar):<br/>height = sampler.SampleBaseHeight<br/>biome = sampler.SampleBiome<br/>climate = ClimateGenerator + TerrainClimate<br/>ocean = side < 0 and below sea level"]
    D --> E["LakeGenerator.GatherForRect → stamp lakes / ponds"]
    E --> F["RiverGenerator.Prefetch (all cores) + Gather → stamp rivers"]
    F --> G["optional: PlacementPlan + FindLandmarkSpots → landmark markers"]
    G --> H["stats: min/max height, biome coverage, lake/pond/river counts, time"]
    H --> I["Colorize (per view mode + overlays) → texture in the inspector"]
```

It uses the **same** `TerrainHeightSampler`, `LakeGenerator` and `RiverGenerator` as the game, so the map shows the
features the game will build — no meshes, textures, objects or chunks are created. Changing the view mode or overlays
only re-colours the kept samples.

### 2.3 Views and colour mapping

| View | Colours |
|---|---|
| Combined | biome colours with hill shading and water |
| Height | dark = low, light = high |
| Biomes | one colour per biome |
| Water | each water body type |
| Climate | temperature (red hot / blue cold) and moisture (brighter green = wetter) |
| Temperature / Moisture | each alone |
| Slope | green flat → yellow → orange → red steep |
| Tri-Planar | orange where the shader projects from the sides (from the Terrain Material slope settings) |
| Landforms | which landform shapes the ground |
| Vegetation | the biomes' clearings (sand), thin (light green) and thick places (dark green); grey where a biome lists nothing; water by type |

### 2.4 Settings

| Setting | Default | Meaning / effect |
|---|---|---|
| Center (world X, Z) | 0, 0 | map centre; *Use Scene View Position*, *Reset To Origin* |
| Area Size | 4000 (250–60 000) | world units shown; larger = less detail per pixel |
| Resolution | 256 (128–768) | pixels per side; time ∝ resolution² |
| Show | Combined | view mode |
| Shading, Light Angle | 1, 315° | hill shading |
| Contours, Interval | off, 25 | height contour lines |
| Chunk Grid, Biome Borders, Origin, Scene View, Landmarks | — | overlays |
| Auto Regenerate | off | regenerate after setting changes |
| Image Size | 512 | on-screen size |

Interaction: hover to read the spot under the mouse (height, biome, climate, water); double-click to centre; right-click
→ *Center Map Here*, *Zoom In Here*, *Move Scene View Here*, *Test Object Placement Here*, *Copy Position*; *Zoom In*
button.

### 2.5 Editor performance

Time grows with the square of the resolution (terrain samples) and with the area (more rivers to trace); river tracing
usually dominates, so it is prefetched over all cores. The map reports how long it took. Use 128 for quick iteration,
512–768 for final checks.

### 2.6 Using the preview to tune generation

1. **Biome layout:** Biomes view + coverage stats → adjust weights, climate niches, cluster strength, Voronoi scale.
2. **Mountains:** Landforms + Height views → belt strength/scale, foothill reach, territory size.
3. **Water:** Water view + counts → lake/river chances, spacing, Min Spring Elevation, ocean threshold.
4. **Climate:** Climate views → rain shadows behind ranges (wind angle), coastal moisture.
5. **Textures on slopes:** Tri-Planar view → slope start/end.
6. **Landmarks:** Landmarks overlay → region size, guaranteed/unique.
7. **Vegetation:** Vegetation view → share and size of clearings, patches; then *Test Object Placement Here*.
8. Right-click → *Move Scene View Here*, press Play to see the real chunk.

**Preview mismatch** (the map differs from the game): erosion and post-erosion guarantees are not in the map; a
feature smaller than a pixel may be missing; outside Play mode caches are cleared, inside Play mode the preview shares
the running game's caches.

## 3. Generation Stats window

**World > Generation Stats**: while the game runs, how long each stage takes (average and worst) —
Voronoi points, lakes and ponds, river tracing, lake levels, height map, erosion, water carving, placement environment,
chunk heights total, biome map, splat maps, terrain mesh, water mesh, chunk total (worker), waiting for a worker thread,
distance-LOD mesh, object placement, apply (material, mesh, water, total), collider cooked, objects creating, NavMesh
build, request → chunk visible, request → objects created — plus counters (chunks generated/shown, objects created,
rivers traced). **Copy** produces a report with PC specs, relevant project settings and terrain settings.

## 4. Other editor tools

| Tool | Where | What |
|---|---|---|
| **Biome Library** | World ▸ Biome Library...; Biomes → *Biome Library...*, *Ready-Made Biome ▾*; Climate → a biome → *From The Library ▾* | 37 complete biomes with pictures, 5 ready-made worlds ([Biomes](08-Biomes.md) §6) |
| Ground style | Biomes → *Ground Style ▾*; Ground → *Style ▾*; the library's window | the same grounds **Painted** or **Faceted**: for new biomes, all, or one ([Biomes](08-Biomes.md) §6) |
| Biome balance | Climate → *Measure Shares*, *Give Every Biome Its Part* | how much of the world each biome gets, and weights that make it even ([Biomes](08-Biomes.md) §6) |
| Biome finder | Biomes → a biome → *Show*; Water → *Show Nearest* | makes the world in the Scene view at the nearest place of a biome |
| Object presets | Biomes → object → *Presets ▾* | 28 rule sets (trees, plants, water and sea shore, rocks, landmarks) |
| Ground cover presets | Biomes → cover → *Presets ▾* | 10 (meadow, woodland, dry, alpine, banks, flowers, forest floor, reeds, shore, seagrass) |
| Clearings & patches presets | Biomes → Clearings & Patches → *Start With ▾* | 7 (dense forest … barren, even) |
| Grass Painter, Tree Painter | World > Grass Painter, World > Tree Painter | grass and trees painted by hand; the settings of a kind of grass or tree, which the generated ones use as well ([Rendering](../Rendering/README.md)) |
| Copy Settings | inspector | text dump of all generator and biome settings (for sharing/diffing) |
| Biome backups | Climate → a biome → *Save State / Load Saved State* | the values of the Biome asset (shape, climate, erosion, water with its looks, beach, ground textures; not weather) as JSON under `Assets/Resources/SimpleMovements/World/Biome Backups/` (older ones in `Assets/BiomeBackups/` still load) |
| Erosion Debug Visualization | TerrainGenerator | Scene-view cubes where erosion removed/deposited |
| Weather System inspector | WeatherSystem | live weather, force buttons, 1-hour forecast, weather map |
| EndlessTerrain inspector | EndlessTerrain | status box (viewer, portals, mobs, distances), Add Portal Prefab, recommended portal/mob settings, play-mode lists of chunks, mobs and planned portal sites |
| World > Dungeon > … | menu | dungeon setup, portal prefab, portal validation (Dungeon docs) |
| `TerrainMonitor` | runtime component | on-screen stats, object alignment checks/fixes, biome boundary gizmos, FPS alerts |
| `SpawnerManager` F3 overlay | runtime | spawner states and rejection reasons |
