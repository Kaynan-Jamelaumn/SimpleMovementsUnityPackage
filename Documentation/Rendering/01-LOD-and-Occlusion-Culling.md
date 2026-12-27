# 01 — LOD and Occlusion Culling

The window is **Tools ▸ SimpleMovements ▸ Scene ▸ LOD and Occlusion Culling…** (title *LOD & Culling*). It has
two tabs, **LOD** and **Occlusion Culling**, and a **Last result** box at the bottom that lists what the last action
did. The code is in `CustomEditor/Rendering/` (the window), `Essentials/Rendering/` (mesh simplification) and
`Procedural/Dungeon/Runtime/DungeonOcclusionCuller.cs` (dungeons).

## 1. Which method to use

| Goal | Use | Works on |
|---|---|---|
| Simpler meshes far away, any Unity version, any mesh (also meshes made in code, skinned meshes) | **LOD Group** built by the tool (§2) | Scene objects, prefabs |
| Simpler meshes far away with no extra objects (Unity 6.2 and newer) | **Unity Mesh LOD** (§3) | Model files (FBX, OBJ…) and mesh assets |
| Do not draw what is behind other objects, in your own scenes | **GPU occlusion culling** (§4.1, URP, Unity 6+) | Still and moving objects, no baking |
| The same where GPU occlusion cannot run (no compute shaders) | **Baked occlusion culling** (§4.2, deprecated from Unity 6000.7) | Objects that never move |
| The same inside generated dungeons | Nothing to do (§5) | Every dungeon |
| Dense grass that bends in the wind (URP) | The package's **Grass** ([02](02-Grass.md)): levels of detail and occlusion culling of its own | Painted tufts |
| Woods with colliders, wind and falling leaves (URP) | The package's **Trees** ([03](03-Trees.md)): the same | Painted trees |
| Hide the enemies your character cannot see (behind walls, round corners), whatever the camera sees | **Character Vision** ([Player 18](../Player/18-Character-Vision.md)), nothing to do | Characters, every scene |

LOD and occlusion culling add up: use both.

## 2. LOD Groups built for you

### 2.1 Steps

1. Tab **LOD**, section **LOD Group (any Unity version)**.
2. Select one or more objects: in a scene, in Prefab Mode, or prefab assets in the Project window. Each selected
   object (and the renderers under it) gets one LOD Group. Select the object that should own the group, for example a
   whole tree or a whole house, not each of its parts.
3. Check the settings (§2.2). The line under them shows the plan, for example
   *Triangles kept: 100%, 50%, 25%* and the screen heights where each level takes over.
4. Press **Build LOD Group on Selection**. A progress bar shows each object; **Cancel** stops before the next one.
   **Ctrl+Z** undoes the whole build on scene objects.

The result box lists, for every mesh, the triangles of each level, for example
`Rock_A: 4,000 → 2,000 → 1,000 triangles (36 identical vertices merged)` (the numbers here are only an illustration).

### 2.2 Settings

The window remembers these settings between sessions (per computer).

| Setting | Range (default) | What it does |
|---|---|---|
| Levels | 2–6 (3) | LOD0 (the original) plus the simplified levels |
| Keep per level | 0.2–0.8 (0.5) | Fraction of the triangles each level keeps of the level before it. 0.5 gives 100%, 50%, 25%… No level goes below 2%. |
| Max shape error (%) | 0–10 (2) | A level stops simplifying before its shape moves more than this share of the object's size. 0 = no limit. |
| LOD0 down to screen height (%) | 5–90 (50) | Below this share of the screen height, the first simplified level takes over |
| Next level at (x previous) | 0.2–0.8 (0.5) | Each next level takes over at this fraction of the previous level's height |
| Hide below screen height (%) | 0–10 (1) | The object disappears below this share of the screen height. 0 = never. |
| Keep open borders | Off | Vertices on open edges never move. Use it for meshes that must meet other meshes without gaps (terrain pieces, modular walls). |
| Merge identical vertices | On | Merges vertices whose every attribute is identical before simplifying. Exporters often split vertices that did not need splitting, which would lock them in place. Meshes with blend shapes are never merged. |
| Cross-fade levels | Off | Blends levels instead of popping (LOD Group *Fade Mode: Cross Fade*). In URP, also turn on **LOD Cross Fade** in the URP asset. |

With the defaults, LOD0 draws until the object fills 50% of the screen height, LOD1 until 25% and LOD2 until 1%.
Below that, the object is hidden. The players' **Level of Detail** option moves all these heights (see
[UI §5.3](../UI/01-Responsive-UI-and-Settings.md#53-graphics)).

### 2.3 What is created

- For every Mesh Renderer and Skinned Mesh Renderer under the selected object, one child object per simplified level,
  named `<renderer>_LOD1`, `<renderer>_LOD2`… It sits exactly on its original (same place, rotation and scale) and
  copies its layer, static flags, materials and renderer settings: shadows, probes, motion vectors, rendering layers,
  priority and sorting. A skinned copy uses the same bones, root bone, quality and blend shape weights.
- The simplified meshes are saved as assets in **`Assets/Generated/LODs/`**, named
  `<mesh>_<id>_LOD<n>.asset`. `<id>` comes from the original mesh asset, so building again updates the same files.
  A mesh that only exists in the scene (made by code) gets a new file the first time; later builds reuse it.
- A **LOD Group** on the selected object: level 0 holds the originals, each next level holds the copies. Its bounds are
  recalculated.
- Objects in a scene mark the scene as changed. Prefab assets are opened, changed and saved. A model file (FBX) cannot
  hold a LOD Group: make a prefab of it first, or use Unity Mesh LOD (§3).

How the meshes are simplified:

- Edges are collapsed by moving a vertex onto a neighbouring vertex, cheapest first (by quadric error). A simplified
  mesh only uses vertices of the original, so UVs, normals, tangents, colours, all eight UV channels, bone weights and
  blend shapes are copied exactly, never blended.
- UV seams, normal seams, open borders and material borders keep their shape, and seams do not tear.
- Submeshes stay in the same order, so the materials still match. Every level keeps the original's bounds.

### 2.4 Rebuilding, skipping and removing

- **Build again** with other settings at any time: the old generated children are replaced and the saved meshes are
  updated in place.
- **A level that cannot be simplified further** within *Max shape error* reuses the level before it. The result box
  shows `same`, or `(error limit)` when a level kept clearly more triangles than asked. If no level of any renderer can
  be simplified, no LOD Group is made.
- **Skipped**:
  - an object that already has a LOD Group made by hand;
  - renderers that belong to another LOD Group below the selection;
  - renderers other than Mesh and Skinned Mesh Renderers;
  - meshes that are not made of triangles (lines, points);
  - meshes that cannot be read. Every mesh can be read in the Editor outside Play Mode; building is not possible
    during Play Mode.
- **Remove Generated LODs from Selection** deletes the generated children and the generated LOD Group. Hand-made
  groups are left alone. The mesh assets stay in `Assets/Generated/LODs/`, because other objects may use them; delete
  that folder's files yourself once nothing uses them.
- Inside a prefab instance, generated objects that come from the prefab can only be rebuilt or removed in the prefab
  itself. The result box says so.
- The tool recognises its own objects by their name (`…_LOD<n>`) and by their mesh being in `Assets/Generated/LODs/`.
  Keep the generated meshes in that folder.

### 2.5 From code

`MeshLodBuilder` (no editor code) makes one simplified copy of a mesh, also in a player, where the mesh needs
Read/Write turned on:

```csharp
MeshLodBuilder.Outcome outcome = MeshLodBuilder.Simplify(sourceMesh,
    new MeshLodBuilder.Settings { KeepRatio = 0.3f, MaxError = 0.02f });
if (outcome.Succeeded)
    lodFilter.sharedMesh = outcome.Mesh;   // outcome.Triangles, outcome.Error, outcome.Details
else
    Debug.LogWarning(outcome.Problem);
```

`MeshLodBuilder.WhyNot(mesh)` tells why a mesh cannot be simplified (or null). For several levels of one mesh,
`MeshLodBuilder.Prepare(mesh, weld: true)` reads it once and `prepared.Simplify(settings)` makes each level.

## 3. Unity Mesh LOD (Unity 6.2 and newer)

Unity can store the levels inside the mesh itself and pick one per renderer, with no extra objects. The section
**Unity Mesh LOD (built in)** shows a note instead of buttons on Unity versions without it.

- **Turn On / Turn Off for N Models**: select model files or folders in the Project window (folders include every model
  inside). This sets *Generate Mesh LODs* in each model's import settings and reimports it. Over 20 models, it asks
  first. Models that use *Keep Quads* are skipped, because Mesh LOD does not support them.
- **Build Mesh LODs into N Mesh Assets**: for mesh assets (`.asset` files, not meshes inside model files) selected in
  the Project window. The levels are generated into the mesh. **Ctrl+Z** undoes it.

The players' **Level of Detail** option does not change Unity's *Mesh LOD Threshold* (Quality settings).

## 4. Occlusion culling in your scenes

### 4.1 GPU occlusion culling (URP, recommended)

Unity 6 and newer can hide objects behind other objects on the GPU, with no baking, for still and moving objects
alike. Section **GPU occlusion culling** in the **Occlusion Culling** tab lists every URP asset the project uses: the
default one and each quality level's. For each one it shows:

- the GPU Resident Drawer mode;
- whether GPU occlusion culling is on;
- the rendering path of each of its renderers.

**Turn On for All** sets *GPU Resident Drawer: Instanced Drawing* and turns on GPU occlusion culling in every listed
asset. **Turn Off for All** turns the occlusion culling off and leaves the drawer as it is. **Ctrl+Z** undoes either.

It only runs when:

- the renderer's **Rendering Path** is **Forward+** or **Deferred+** (on the Universal Renderer asset). The section
  says when it is not;
- **Project Settings ▸ Graphics ▸ BatchRendererGroup Variants** is **Keep All**. Otherwise builds strip the shaders
  the drawer needs. The section warns when it is not (the setting cannot be changed from code; use
  **Open Graphics Settings**);
- the platform has compute shaders (not WebGL or OpenGL ES).

It only culls objects that the GPU Resident Drawer draws, which are mostly Mesh Renderers with shaders that support it.
Unity's manual page *Make a GameObject compatible with the GPU Resident Drawer* lists the conditions. Skinned meshes,
for example, are drawn the normal way.

### 4.2 Baked occlusion culling (older method)

Unity marks baked occlusion culling as deprecated from 6000.7 on in favour of GPU occlusion culling. It still works.
Use it only where GPU occlusion cannot run. It bakes, for objects that never move, what can be seen from where.

1. Select scene objects. **Occluder + Occludee** for big solid objects that hide others (walls, floors, rocks,
   buildings); **Occludee Only** for objects that can be hidden but hide nothing (small props, glass); **Clear Flags**
   removes both. Each button applies to the selected objects and every child with a renderer, and can be undone.
2. Set **Smallest occluder (m)**, **Smallest hole (m)** and **Backface threshold (%)** (Unity's own bake settings).
3. **Bake** bakes the open scenes in the background (**Cancel** stops it, **Clear** removes the data). *Baked data*
   shows the size of the result.

Each camera also needs *Occlusion Culling* on. The players' **Occlusion Culling** option keeps the main camera's own
choice when on, and turns it off when off.

## 5. Generated dungeons

Unity's baked occlusion cannot know a dungeon that is generated while the game runs. Instead, every dungeon gets a
**Dungeon Occlusion Culler** on its root, added by the dungeon builder. It needs no baking and works together with GPU
occlusion culling.

**How it works.** The floor the main camera stands on is a grid of cells. Rock cells block sight. The culler works out
which cells straight lines from the camera can reach, out to the camera's far plane. Every still mesh on that floor
covers some cells: its bounds, widened by *Object Margin*. A mesh none of whose cells can be seen stops drawing
(`Renderer.forceRenderingOff`). Its colliders, scripts and animation carry on. Visibility is worked out again when the
camera has moved a quarter of a cell, at most 20 times a second. New or moved objects are found every 2 seconds. Other
floors are left to the dungeon's floor streamer.

**It errs on the side of showing.** Never hidden, or not culled:

- renderers other than Mesh Renderers: skinned meshes, particles, trails, lines, sprites;
- objects with a Rigidbody, Animator or Animation, or on a moving platform, on themselves or a parent;
- characters: anything with a Combat Entity, a Nav Mesh Agent or a Character Controller on itself or a parent. A mob
  with a plain mesh would walk off its cells between two looks. Hiding the characters your character cannot see is the
  job of [Character Vision](../Player/18-Character-Vision.md);
- pillars, prefab rooms and secret doors, which never block sight;
- cave walls, which are rough and bulging and are thinned by *Cave Wall Margin* before they block;
- floors under an open cavern sky (undercity floors with roofed buildings), which are not culled at all;
- when the camera is inside rock, outside the dungeon, or above or below the floor, nothing is hidden;
- a renderer that other code had already switched off is left as it is. The culler only ever turns back on what it
  turned off itself, and turns everything back on when it is disabled.

**Settings** (on the component, in Play Mode on the dungeon root):

| Setting | Range (default) | What it does |
|---|---|---|
| Object Margin | 0–3 cells (1) | Cells around each object that count as its own: it stays drawn while any of them can be seen |
| Built Wall Margin | 0–0.45 cell (0.2) | How much of a built wall's open sides counts as see-through |
| Cave Wall Margin | 0–0.45 cell (0.45) | The same on floors with caves |
| Move Threshold | 0.05–1 cell (0.25) | How far the camera moves before visibility is worked out again |
| Rescan Interval | 0.5–10 s (2) | Time between looks for new or moved objects |

`HiddenCount` and `TrackedCount` tell how many renderers are hidden and watched, for a debug display.

**Good to know:**

- **The Scene view.** During Play Mode, hidden meshes are also missing in the Scene view: `forceRenderingOff` applies
  to every camera. Turn the culler off (disable the component, or the players' option) to look around.
- **Shadows.** A hidden mesh casts no shadow. *Object Margin* keeps meshes next to doorways drawn, so their shadows
  stay. A tall object far behind a wall can still lose a shadow that would have fallen into view. Raise *Object
  Margin* if you notice it.
- **Lights** are not culled by it; Unity and URP already skip lights outside the view.
- **Crafting stations** hide parts of themselves the same way. Each system turns back on only what it turned off
  itself. In the rare case of a station inside a dungeon, a part hidden by both can show again early.
- **Turning it off:** the players' **Settings ▸ Graphics ▸ Occlusion Culling** option, or disable the component. It
  does nothing on a dedicated server without graphics.
- **Cost.** Measured outside Unity (.NET 8, the build machine, a 200×200-cell floor, view radius 200 cells, the
  average of 200 passes): a floor with no rock at all, the worst case, took 3.24 ms per pass; a floor of rooms and
  corridors 0.138 ms; a floor with 30% scattered rock 0.111 ms. A pass only runs when the camera moves, at most 20
  times a second. These numbers were measured outside Unity, so check them in the Unity Profiler on your target
  machine.

## 6. Verification and limits

- **Tested outside Unity (pure C#, passing):** the mesh simplifier (`MeshSimplifierTests`), the grid visibility of the
  dungeon culler (`GridVisibilityTests`), the LOD plan (`LodPlanTests`) and the settings maths (`SettingsMathTests`).
  All are in `CustomEditor/Rendering/Tests/` and also run in Unity's Test Runner (Edit Mode).
- **Compiled, not run in Unity:** the window, `MeshLodBuilder`, the dungeon culler and the settings code compile
  cleanly against the Unity 7000 API (editor, player and cluster define sets). The author did not run them inside
  Unity. Try the tool on a copy of a prefab first.
- URP features and Unity's Mesh LOD are looked up by name, so the window still opens on versions without them and
  shows what is missing.
- Simplified meshes are a subset of the original vertices. Very low triangle counts on detailed organic meshes can
  look blocky; raise *Keep per level* or lower *Levels* for those.
