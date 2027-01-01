# Terrain 12 — Texturing, Tri-Planar Mapping and Terrain Shaders

**Scripts:** `Texturing/SplatMapGenerator.cs` (+`.Blended.cs`), `Texturing/SplatBlendData.cs`,
`Texturing/TextureGenerator.cs`, `Texturing/GroundTable.cs`, `Biome/GroundLayer.cs`, `Texturing/Resources/SimpleMovementsTerrain.shader` + `SimpleMovementsTerrain.hlsl`,
`TerrainGenerator.GenerateBiomeMap`, `MeshGenerator` (UVs), `EndlessTerrain.TerrainChunk.ApplyWetnessMap`,
`Weather/WeatherSystem.Effects.cs` (shader globals).

---

## Part A — Texture selection and blending

### A1. What decides a pixel's texture

Texture selection is **biome-based**: a pixel shows a weighted mix of the grounds of the biomes present there. The ground of a biome is itself a mix: a first
texture and up to five layers over it (§A7).

| Criterion | Status | How |
|---|---|---|
| Biome | **Implemented** | splat weights from the biome blend (up to 4 biomes per pixel) |
| Slope | **Implemented** | a layer *On Slopes* shows rock where the ground is steep; steep ground is projected from the sides (tri-planar) so that nothing stretches |
| Height | **Implemented** per biome | layers *High Up* and *Low Down* (snow on peaks, mud in hollows). The old way is not functional: *Texture Based On Voronoi Points = OFF* is meant to pick textures by height band, but chunks then get **no splat maps and no material** (the old `GenerateSplatMapBasedOnHeight` is not called). Keep it ON. |
| Moisture / wetness | **Implemented** | a layer *Near Water* (mud, wet sand); besides, ground near water and after rain is darker and glossier |
| Snow | **Implemented in the shader** | white overlay on flat ground: while it snows (weather) and permanently above the snow line |
| Patches | **Implemented** | layers *In Patches*: soil in the grass, moss in a forest, each with its share, size and softness |

### A2. The texture pipeline

```mermaid
flowchart TD
    subgraph WK["Worker thread (per chunk)"]
        B1["GenerateBiomeMap: for each cell (241 × 241)<br/>blend = sampler.GetTextureBlend(x, z)<br/>(land + ocean + volcanic)"]
        B1 --> B2["biomeMap[x, z] = top entry"]
        B1 --> B3["FillBlendSlots: keep the strongest<br/>Splat Textures Per Pixel (2–4) biomes,<br/>renormalize weights to sum 1"]
        B3 --> B4["GenerateSplatPixels:<br/>splat map i = biomes 4i … 4i+3 in RGBA<br/>value = weight × 255"]
    end
    subgraph MT["Main thread (chunk apply)"]
        C1["TextureGenerator.CreateChunkMaterial"]
        C1 --> C2["shared Texture2DArray of biome textures<br/>(built once for all chunks)"]
        C1 --> C3["per-chunk Texture2DArray of splat maps<br/>(linear for the package shader)"]
        C1 --> C4["material properties: tiling, tri-planar,<br/>smoothness, wetness, variation"]
        C5["ApplyWetnessMap: R8 texture from the water map"]
    end
    subgraph GP["GPU (per pixel)"]
        D1["tri-planar projection weights from the normal"]
        D2["sample splat maps with UV1"]
        D3["for each biome with weight > 0.004:<br/>its first texture, and over it its layers where they show (§A7),<br/>each along 1–3 projections"]
        D4["weighted average → albedo"]
        D5["wetness, weather wetness, snow"]
        D6["PBR lighting (URP)"]
    end
    B4 --> C1
    C2 --> D3
    C3 --> D2
    C5 --> D5
    D1 --> D3
    D2 --> D3
    D3 --> D4 --> D5 --> D6
```

### A3. Splat maps, masks and weights

A **splat map** is a texture whose channels are *weights* instead of colours: channel R of splat map 0 = weight of
biome 0, G = biome 1, B = biome 2, A = biome 3; splat map 1 holds biomes 4–7, and so on. The biome index is its
position in `TerrainGenerator > Biomes` (resolved by name on the main thread; a later duplicate name wins).

```
biome index:     0    1    2    3  |  4    5    6    7  | ...
splat map:       0    0    0    0  |  1    1    1    1
channel:         R    G    B    A  |  R    G    B    A
```

- Resolution: one splat texel per height-map cell (`ChunkSize²`, 241 × 241), bilinear-filtered, sampled with UV1
  (0–1 across the chunk).
- **More than two textures per pixel:** up to **4** (`Splat Textures Per Pixel`). Where 3–4 biomes meet, all of them
  appear with smooth weights; with 2, a visible seam appears where a third biome enters.
- The package shader reads **at most 8 splat maps = 32 biomes**; biomes beyond the 32nd are not textured by it. A chunk is only given the maps up to the last
  biome in it, so a world with few biomes pays for few.
- Weights come from the **same** smooth, warped biome blend as the terrain height — textures follow the ground.

### A4. Texture arrays

All ground textures live in **one `Texture2DArray`** shared by every chunk (built the first time a chunk needs it). Each texture is in it once, however many biomes
use it:

| Biome Texture Quality | Behaviour | Memory (1024²) |
|---|---|---|
| Automatic (default) | if all textures share size and format, copied on the GPU as imported (same compression, mips); otherwise resized uncompressed | as imported |
| Uncompressed | resized to Texture Resolution, RGBA32 | ~5.6 MB per biome (with mips) |
| Compressed | resized, DXT5 (desktop) | ~1.4 MB per biome |

`Biome Texture Resolution` 0 = automatic: `1024 × √(ChunkSize / 241)` clamped 512–2048.

Each chunk owns only its material, its splat-map array (e.g. 1–4 layers × 241² × 4 B ≈ 0.2–0.9 MB) and its wetness map
(241² × 1 B ≈ 58 KB); `TextureGenerator.ReleaseChunkMaterial` frees them on unload.

### A5. Material properties (package shader)

| Property | Source | Meaning |
|---|---|---|
| `_TextureArray`, `_SplatMaps`, `_WetnessMap` | TextureGenerator / chunk | textures |
| `_TextureArrayLength`, `_SplatMapCount`, `_BiomeCount` | counts | loop limits |
| `_GroundTable` | `GroundTable` | what the ground of every biome is made of (§A7) |
| `_HideTiling`, `_NaturalBorders`, `_LightAndDark` | Texture Variations | §A6 |
| `_TextureTiling` | `1 / Terrain Texture Size` (0 = mesh UV size ≈ 100 u at 241) | world units per texture repeat |
| `_TriplanarStrength`, `_TriplanarSlopeStart/End`, `_TriplanarSharpness` | Terrain Material | projection (Part B) |
| `_Smoothness`, `_WetnessDarkening`, `_WetnessSmoothness` | Terrain Material | gloss and wet look |
| `_TextureBlendSharpness` | Shader Enhancements (else 1) | contrast of biome transitions |
| `_UVRotationStrength`, `_UVScaleVariation` | Shader Enhancements (else 0 / 1) | per-biome-layer rotation and scale |
| `_UVNoiseStrength`, `_UVNoiseScale` | UV Noise | smooth world-space UV offset |
| `_NoiseSeedOffset` | `seed × 0.618` | different variation per world |

Not supported: **normal maps** (the shader passes a flat tangent normal), **metallic** (0), **roughness/height maps**
per biome, **occlusion maps**. Smoothness is a single scalar raised by wetness.

### A6. Texture variation and natural transitions

| Technique | Where | Effect |
|---|---|---|
| Smooth biome weights (falloff of distance gaps) | CPU | gradual transitions instead of hard lines |
| Warped biome borders | CPU | organic transition lines |
| Up to 4 biomes per pixel | CPU | clean three- and four-way junctions |
| Blend Sharpness (`w^k`, renormalized) | GPU | k > 1: the strongest biome takes more of each transition (crisper); k < 1: softer |
| World-space projection | GPU | textures continue seamlessly across chunk borders; no per-chunk tiling grid |
| Per-layer rotation and scale | GPU | each biome uses its own rotated/scaled tiling grid, so overlapping biomes don't share a repeat pattern |
| UV noise offset | GPU | slow wobble of the UVs breaks straight tiling lines |
| Tri-planar on slopes | GPU | no stretching on cliffs |
| Wetness gradient near water | CPU + GPU | darker, glossier banks fade out with distance/height |
| Snow edge noise | GPU | irregular snow lines |
| UV0 per-chunk rotation/scale (Texture Variations) | CPU (mesh) | only used by project/custom shaders (the package shader ignores UV0) |
| **Ground layers** (§A7) | GPU | several textures in one biome: patches, slopes, heights, near water |
| **Hide Repetition** | GPU | the ground is cut into areas some 25 u across that each show another part of the picture; they go over into one another where the two look most alike, so no seam is seen |
| **Natural Biome Borders** (0–1) | GPU | tongues and spots of one ground reach into the other where two biomes meet, instead of an even fade |
| **Light And Dark Areas** | GPU | areas of 30 and 90 u with a little more and a little less light: far ground is not all of one colour |

### A7. The ground of a biome: layers

*Biomes → a biome → Ground* in the inspector, or the Biome asset: **First Texture** lies everywhere; each **layer** (`GroundLayer`) covers a part of what is below it, and a later one
lies on top of the ones before. The first five are drawn. The picture above the list shows them mixed, by the same sums as the shader: a plain with a pond on the left, a hill on
the right.

| Shows | Where | Settings |
|---|---|---|
| In Patches | here and there: soil in the grass, moss in a forest, flowers | Share of the ground, Patch Size, Soft Edges |
| On Slopes | from one steepness on, all of it from another: rock | Steepness (°), At Most, size of the tongues at its edge |
| High Up | above a height (world Y): snow on peaks | Begins / Full At, At Most, size and height of the tongues |
| Low Down | below a height: mud in hollows, deep sand | Full / Ends At, ... |
| Near Water | where the ground is wet: mud, wet sand | Wetness 0–1, ... |

*Picture Size (x)* makes one layer's picture larger than the others: 2 for the rock of a mountain, so that one does not see it repeat.

- **Where two meet**, what is lighter comes through first, as sand lies between stones (`BiomeGround` in `SimpleMovementsTerrain.hlsl`).
- **Everything goes by the place in the world**, not by the picture: patches never repeat, and chunks agree at their borders. The height counts in the noise, too, or a cliff would
  get stripes from top to bottom.
- Rock is never turned by *Shader UV Rotation*: its layers stay level.
- **More Of The Same Kind** (`textureVariations`) is the short way: textures without any settings, in patches with equal shares.
- Give all ground textures the same size and import settings: then they are copied to the graphics card as they are (§A4). The painted and the faceted ones have the same ([08](08-Biomes.md) §6, *Ground style*).
- `GroundTable` writes the table for the shader (one column per biome) and has the same sums in C#, for the picture and the tests. Change both together.
- Cost: one to two texture reads per projection for each layer that shows at a pixel; what does not show there costs only its noise.
- Needs the package's shader and *Enable Texture Variations*. The project's own splat-map shader draws the first texture only.

---

## Part B — Tri-planar mapping

### B1. Concept

A normal mesh texture uses **UVs** stored on the vertices. On a height field the natural UV is simply the X/Z position
— a projection **from above**. That works on flat ground, but on a cliff many texels of height are squeezed onto a few
UV units: the texture **stretches** into streaks.

**Tri-planar mapping** projects the texture from three directions — along X, along Y (from above) and along Z — using
world position instead of UVs, and blends the three by how much the surface faces each axis. A vertical cliff facing
+X is textured by the X projection, which is undistorted on it.

```mermaid
flowchart LR
    P["world position (x, y, z)"] --> PX["X projection<br/>uv = (z, y) × tiling"]
    P --> PY["Y projection (top)<br/>uv = (x, z) × tiling"]
    P --> PZ["Z projection<br/>uv = (x, y) × tiling"]
    N["surface normal n"] --> W["weights = |n|^sharpness, normalized<br/>faded in by slope"]
    PX --> S["sample X"]
    PY --> S2["sample Y"]
    PZ --> S3["sample Z"]
    W --> B["colour = wX·X + wY·Y + wZ·Z"]
    S --> B
    S2 --> B
    S3 --> B
```

Terms:

- **World-space projection / UV-less texturing:** texture coordinates come from the pixel's world position, not the mesh.
- **Blend weights:** from the absolute normal components; raising them to a power (**sharpness**) narrows the zones
  where two projections mix.
- **Seams:** where projections meet, the textures don't line up perfectly; a higher sharpness makes the mix zone narrow
  (less ghosting), a lower one hides the seam with a softer blend.

### B2. This project's implementation (`TerrainProjectionWeights`)

```
n = normalize(normalWS)
w = |n| ^ _TriplanarSharpness ; w /= (w.x + w.y + w.z)
slope  = degrees(acos(|n.y|))
amount = _TriplanarStrength × smoothstep(_TriplanarSlopeStart, _TriplanarSlopeEnd, slope)
w = lerp((0, 1, 0), w, amount)       // gentle ground: top projection only
w *= step(0.03, w) ; renormalize     // drop negligible projections (saves texture reads)
```

- Below **Slope Start** (25°) only the top projection is used (1 texture read per biome).
- Between Start and End the side projections fade in; above **Slope End** (45°) the full tri-planar blend applies.
- Projections with weight 0 are skipped with dynamic branches; mip levels stay correct because gradients (`ddx/ddy`)
  are taken from the unrotated projections and passed to `SampleGrad`.

| Parameter | Default | Increase | Decrease |
|---|---|---|---|
| Tri-Planar Strength | 1 | full tri-planar on steep ground | 0 = never (textures stretch on cliffs) |
| Slope Start | 25° | tri-planar only on steeper ground (cheaper) | also on gentle slopes |
| Slope End | 45° | softer fade-in | abrupt switch |
| Sharpness | 6 | crisper, narrower projection blends | blurrier, wider blends |
| Terrain Texture Size | 0 (≈100 u) | larger texture features | smaller, more repetition |

The World Preview's **Tri-Planar** mode shows in orange where the shader projects from the sides.

---

## Part C — The terrain shader (`SimpleMovements/Terrain`)

### C1. Structure

| Sub-shader | Pipeline | Passes |
|---|---|---|
| URP | `RenderPipeline = UniversalPipeline` | UniversalForward (PBR, shadows, additional lights, Forward+, fog, SSAO, instancing), ShadowCaster, DepthOnly, DepthNormals |
| HDRP | **not supported** — the project's HDRP shader (`Custom/TerrainSplatMapShaderHDRP`) is used if present | — |

Every pass includes `SimpleMovementsTerrain.hlsl`, whose `TerrainSurface()` computes albedo and smoothness.

There is no Built-in render pipeline sub-shader: newer Unity versions have no Built-in pipeline and no longer
compile surface shaders (Unity 6.7 is the last version that does). Forward+ lights use the keyword
`_CLUSTER_LIGHT_LOOP` from Unity 6.1 (URP 17.1) and `_FORWARD_PLUS` before it; the shader declares only the one
that matches the Unity version, because URP prints a deprecation warning for any shader that declares
`_FORWARD_PLUS` on 6.1 or later.

### C2. Shader data flow

```mermaid
flowchart TD
    CPU["CPU: height map, biome blend, water map"] --> BUF["GPU resources:<br/>mesh (position, normal, UV1 splat, colour R wetness),<br/>biome Texture2DArray, splat Texture2DArray, wetness texture,<br/>material floats, weather globals"]
    BUF --> VS["Vertex stage (TerrainVert):<br/>object → world → clip position,<br/>world normal, splat UV, vertex lights, fog factor"]
    VS --> RS["Rasterizer: interpolates positionWS, normalWS, splatUV"]
    RS --> FS1["Fragment: TerrainProjectionWeights(normal)"]
    FS1 --> FS2["UV offset noise; uvX, uvY, uvZ from world position; gradients"]
    FS2 --> FS3["for each splat map (≤ 4): weights = splat^sharpness"]
    FS3 --> FS4["for each biome with w > 0.004:<br/>layer transform (rotation, scale) + tri-planar sample"]
    FS4 --> FS5["albedo = Σ w·colour / Σ w"]
    FS5 --> FS6["wetness = max(wetness map, 0.8 × weather wetness × area fade)<br/>albedo × (1 − wet × darkening), smoothness ↑"]
    FS6 --> FS7["snow: settled (weather) and caps (above snow line)<br/>on flat ground, noisy edge"]
    FS7 --> FS8["UniversalFragmentPBR lighting<br/>metallic 0, flat normal, occlusion 1"]
    FS8 --> FOG["+ fog → final pixel"]
```

### C3. CPU vs GPU

| Work | Where |
|---|---|
| Biome blend, splat weights, wetness, mesh, UVs | CPU worker threads |
| Texture creation and upload | CPU main thread |
| Weather state, wetness/snow accumulation, globals | CPU main thread (`WeatherSystem`) |
| Projection weights, texture sampling, blending, wetness/snow shading, lighting, fog | GPU fragment shader |
| Positions, normals, vertex lighting, fog factor | GPU vertex shader |

### C4. Water interaction, snow, snowmelt, wetness

- **Wetness near water:** per cell from the water map: `(1 − smoothstep(distance / Wetness Distance)) × (1 − smoothstep(height above water / Wetness Height))`,
  1 in water. Stored in vertex colour R and in `_WetnessMap` (sampled with the splat UV).
- **Rain wetness:** `WeatherSystem` accumulates `groundWetness` (rain +0.02/s, hail +0.01/s, drying with heat) and sets
  `_SMWeatherWetness`; the shader uses `0.8 × weatherWetness`, faded with distance from the viewer by `_SMWeatherArea`
  (the weather is the viewer's local weather, so far-off regions don't share it).
- **Snow:** `_SMWeatherSnow` (settled snow cover accumulating while it snows, melting when warm — **snowmelt** also wets
  the ground) and `_SMSnowCaps` + `_SMSnowLine` (= sea level + Snow Line Height) for permanent caps. Snow only settles on
  ground facing up (`flatness = saturate((n.y − 0.5) / 0.35)`), not on cliffs.
- **Flow direction:** only in the water shader (ripples scroll downstream).
- **Distance-based effects:** weather fade (`_SMWeatherArea`), fog; no distance-based texture swap.
- **LOD behaviour:** mipmaps via `SampleGrad`; distance-LOD meshes use the same splat UVs and world projection, so
  textures never jump when the mesh switches.

### C5. Performance

Per pixel (worst case at a four-way junction on a cliff): up to 4 splat reads + 4 biomes × 3 projections = 12 array
reads + 1 wetness read + noise. Typical flat ground inside one biome: 1–2 splat reads + 1 array read. Costs grow with
`Splat Textures Per Pixel`, low `Slope Start`, and low `Sharpness` (more pixels with 2–3 projections).

---

## Part D — How the terrain avoids looking procedural or repetitive

| Technique | Scale | System |
|---|---|---|
| Multi-scale noise (octaves, fBm) | macro → micro | height |
| Macro variation: continents, belts, climate zones, massif character fields (stature, difficulty, breadth) | km | height/biomes |
| Micro variation: rock detail, hummocks, boulders | 5–20 m | landforms |
| Domain warping (borders, ridges, coasts, massifs) | all | height/biomes |
| Several textures in every biome: patches, slopes, heights, near water | 5–30 m | shader |
| Colour/texture variation: hidden repetition, frayed biome borders, light and dark areas, per-layer rotation/scale, UV noise | texture | shader |
| Slope variation: tri-planar | texture | shader |
| Height variation: base elevations, uplift, stature | terrain | height |
| Biome variation: clustering + repeat penalty + climate | region | Voronoi |
| Object density variation: density noise, clusters, growth | objects | placement |
| Rotation variation: random yaw, tilt, terrain alignment | objects | placement |
| Scale variation: random scale range | objects | placement |
| Erosion: water channels and scree | 1–50 m | erosion |
| Coast character: beaches ↔ rocky shores ↔ cliffs | coast | ocean |
| Weather: wet ground, snow cover | runtime | weather + shader |

---

## Configuration (texturing & shader)

| Variable | Default | Increase | Decrease | Perf |
|---|---|---|---|---|
| Texture Based On Voronoi Points | on | — | **off = no terrain material in the streaming pipeline** | — |
| Use Biome Blended Texturing | on | smooth texture transitions | hard biome edges | blend computed on workers |
| Splat Textures Per Pixel | 4 | smoother 3–4-way junctions | seams at junctions | more texture reads |
| Terrain Shader | Package (Tri-Planar) | — | Project Shader / Custom Material | — |
| Terrain Texture Size | 0 (auto) | larger features | more repetition | none |
| Tri-Planar Strength / Start / End / Sharpness | 1 / 25 / 45 / 6 | see Part B | | side projections cost 2 extra reads |
| Terrain Smoothness | 0.08 | glossier dry ground | matte | — |
| Wetness Darkening / Smoothness | 0.35 / 0.55 | darker/shinier wet ground | subtle | — |
| Enable Texture Variations (master) | on | enables ground layers, UV noise and variations | — | off = every biome has its first texture only |
| Hide Repetition | on | — | the same picture again and again | one more read where two areas meet |
| Natural Biome Borders | 0.6 | tongues reach further into the neighbour | an even fade | — |
| Light And Dark Areas | 0.1 | stronger | all of one colour from afar | — |
| UV Noise Strength / Scale | 0.3 / 0.1 | stronger/larger UV wobble | visible tiling | GPU noise |
| Enable Shader Enhancements | off (recommended on) | per-layer rotation/scale and Blend Sharpness | — | — |
| Shader UV Rotation Strength / Scale Variation | 0.5 / 1.2 | more decorrelated layers | — | — |
| Shader Texture Blend Sharpness | 4 (recommended 1.5) | crisper transitions | softer | — |
| Biome Texture Quality / Resolution | Automatic / 0 | — | Compressed saves 4× memory | memory |

## Debugging

| Symptom | Cause | Fix |
|---|---|---|
| Pink / untextured terrain | no material: *Texture Based On Voronoi Points* off, missing shader in the build, HDRP without the project shader, no URP asset in Graphics settings (the package shader is URP only) | turn it on; include `SimpleMovements/Terrain` (it's in a Resources folder); use URP or the project shader |
| Console: *Surface shaders are no longer supported* or *Parse error* in `SimpleMovements/Terrain` | an older copy of `SimpleMovementsTerrain.shader`, which still had a Built-in surface-shader sub-shader | replace it with the current file |
| Missing textures on some biomes | more than 32 biomes; biome texture null | ≤ 32 biomes; assign textures |
| Ground layers do not show | Texture Variations off; the project's own shader is chosen; amount 0 | turn it on; Terrain Shader = Package |
| Ground textures need much memory | they differ in size or import settings, so all are converted | give them the same settings |
| Stretched textures on cliffs | Tri-Planar Strength 0 or Slope Start too high | defaults 1 / 25° |
| Blurry/ghosted cliffs | Sharpness low | raise to 6–8 |
| Visible seam where 3 biomes meet | Splat Textures Per Pixel = 2 | 3 or 4 |
| Obvious tiling | Terrain Texture Size small, UV noise off | enable variations, larger size |
| Wet ground everywhere | weather rain wetness | expected after rain; lower Wetness Darkening |
| Snow on cliffs | never (flatness mask); snow on flat mountain tops is the cap | lower Snow Line Height / disable Snow Caps |
