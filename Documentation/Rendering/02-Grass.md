# 02 — Grass

Dense grass made of modelled blades that bend in the wind, for as little work of the graphics card as its size on the
screen allows. You paint it, fill a Terrain with it, or convert the grass a scene already has. The window is
**Tools ▸ SimpleMovements ▸ Scene ▸ Grass Painter…**

**In the generated world** grass grows by itself, by rules you set per biome in the Terrain Generator
([Terrain 14 §3.2](../Terrain/14-Object-Placement.md)). It is planted and drawn by this same system, with the same Grass Types: what §1 and
§5 to §7 say about look, wind, feet and speed holds for it, too.

The code is in `Grass/` (`Core/` the rules, `Runtime/` the drawing, `Urp/` the link to URP, `Resources/` the shaders) and
`CustomEditor/Grass/` (the window). It needs the Universal Render Pipeline and Unity 6 or later.

## 1. Where the work goes, and what is done about it

Grass is slow for three reasons: every tuft is drawn with all of its triangles however small it is on the screen, tufts
nobody can see are drawn too, and the wind is worked out again for every vertex of every one of them.

| Technique | What it does |
|---|---|
| **Painted data instead of objects** | A tuft is 16 bytes on the graphics card: no GameObject, no Terrain detail patch, nothing to rebuild while you walk. A field of a million tufts takes 16 MB there, and as much in the main memory. |
| **Culling in two steps** | The CPU only looks at cells of 8 × 8 m. The graphics card then looks at every tuft in the cells that are left. |
| **Camera culling** | Tufts outside the picture are not drawn: each one is tested, with its size and how far the wind can push it. |
| **Occlusion culling** | Tufts behind houses, hills, trees and other grass are not drawn. Nothing is baked (§7.3). |
| **Levels of detail per blade** | Every tuft gets simpler shapes that keep the outline of its blades: `Gras_03` goes 300 → 75 → 10 triangles. A shape turns into the next one while you walk, so nothing pops. |
| **Thinning** | Where a blade gets thinner than a pixel, fewer and wider tufts take over that cover the same ground. Blades thinner than a pixel only flicker, so this also looks calmer. |
| **Cheaper wind** | There are about 18 times fewer vertices to bend, and all vertices of a tuft read the wind's noise at its root, from a small version of the texture that stays in the graphics card's cache. |
| **Shadows only near the camera** | Tufts cast shadows up to 15 m, with simpler shapes, and receive them everywhere. |
| **One map for all feet** | Blades bend under whoever walks on them (§6.1). Every blade reads one small map of the ground, so ten thousand tufts cost the CPU no more than ten, and nothing is sent while nobody is on the grass. |
| **Few draw calls** | All tufts of one kind and level are one draw call: 3 for each of these kinds, and up to 2 more for its shadows. |

**Measured** with the project's own three tufts (`Gras_01` to `Gras_03`), 8 per m² on 256 × 256 m, at 1920 × 1080.
*Before* is the original mesh of every tuft up to 80 m, with the wind on every vertex. *After* reaches 110 m.

| View | Tufts drawn | Triangles before | Triangles after | Vertex shader runs | Pixel shader runs |
|---|---|---|---|---|---|
| Standing, eye height | 63,454 → 17,347 | 10,427,928 | 284,288 (**36.7 × fewer**) | 17.8 × fewer | 12 % fewer |
| From 6 m above the ground | 67,561 → 21,925 | 11,092,596 | 253,485 (**43.8 × fewer**) | 17.7 × fewer | 16 % fewer |
| Standing, another direction | 65,545 → 18,576 | 10,745,892 | 278,262 (**38.6 × fewer**) | 18.1 × fewer | 17 % fewer |

The average colour of the pictures stays the same within 1 %. These are counts of work, taken outside Unity (§10), not
milliseconds: those depend on your graphics card. The **Numbers** tab counts your own scene (§6).

## 2. Convert the grass you have

For a scene that already has grass as Terrain details, as Terrain trees, or as prefabs placed by hand:

1. Open the scene, for example `City`, and save it.
2. **Tools ▸ SimpleMovements ▸ Scene ▸ Grass Painter…**, tab **Convert**.
3. **Look for Grass in the Open Scenes**. The list shows every kind it found, how many there are and where.
4. Untick what should stay as it is, and press **Convert**.

What happens:

- Every tuft stands in the same place, turned and sized as before (within a few millimetres: §10).
- Each prefab becomes a **Grass Type** with its levels of detail, and its material a **SimpleMovements/Grass** material
  with the same colours, colour patches, textures and wind (§5).
- **Terrain grass** goes into a Grass Field under that Terrain. If grass is all the Terrain shows, its own is only hidden
  (Detail Density 0), and the **Show** button brings it back. If the Terrain keeps other details, or the tufts were
  painted as trees, the converted kinds are taken off it; the window asks first.
- **Placed objects** go into a field of their own. **Placed Objects Then** decides whether the originals are switched off
  or deleted. An object with anything else on it (a collider, a script, a plant to harvest) is left alone.
- One **Ctrl+Z** undoes the whole conversion. The prefabs and their materials are never changed.

Compare both looks before you delete anything: §5 says what to turn when a colour is off.

## 3. Paint

1. Drop the prefabs of your tufts on **Drop the prefabs of your tufts here**. Each becomes a kind of grass in the list,
   with a tick (is it used?) and a slider (how much of it in the mix). A long list scrolls by itself: it takes at most
   a third of the window, so the tabs and brushes below it stay in view.
2. Tab **Paint**, press **Start Painting**, and hold the left mouse button in the Scene view.

There is no need to make a field first: the window makes one, on the scene's Terrain when it has one. The ground needs a
collider.

| Brush | What it does |
|---|---|
| Paint | Plants tufts up to the chosen **Density**. Painting over the same ground again adds none, so strokes may overlap. Another kind can be added in between later: switch the first ones off. |
| Erase | Takes tufts away. **Strength** below 1 only thins them out. |
| Size | Makes tufts taller, shorter, wider or thinner, step by step |
| Colour | Tints tufts and makes them brighter or darker |
| Ground | Puts tufts back on the ground after you changed the Terrain. A button does it for the whole field. |

| Setting | Range (default) | What it does |
|---|---|---|
| Brush Radius | 0.2–60 m (3) | Keys `[` and `]` |
| Soft Edge | 0–1 (0.3) | 0 = as strong at the edge as in the middle |
| Density | 0.1–40 per m² (8) | All chosen kinds together |
| Patches, Patch Size | 0–1 (0), 1–40 m (6) | Leaves softer, barer patches in between |
| Steepest Slope | 5–89° (45) | No grass where the ground is steeper |
| Free Height | 0–20 m (2) | The space above the ground that must be free of colliders: no grass in houses, on roads or under rocks. 0 = do not look. |
| Only One Surface | On | A stroke stays on the Terrain or collider it begins on: no grass on the roofs beside it |
| Strength | 0.02–1 (0.5) | How far one pass of Erase, Size and Colour goes |
| Only Chosen Kinds | Off | Erase, Size and Colour leave the kinds that are switched off |

**Shift** erases every kind and **Ctrl** (Cmd) only the chosen ones, whatever the brush does. **Esc** stops. **Ctrl+Z**
undoes a stroke.

## 4. Fill a Terrain

Tab **Fill** plants a whole Terrain at once, with the same Density, Patches, Slope and Free Height:

- **Where These Textures Are:** tick the Terrain Layers that should have grass. Where a layer fades out, so does the
  grass. None ticked = everywhere.
- **Between Heights** keeps it between two heights of the world.
- **Fill the Terrain** never plants the same kinds twice: run it again after a change and it fills the gaps. Another
  kind (the first ones switched off) is added in between.
- **Take the Chosen Kinds out of the Field** empties the field of them. Both can be undone.

## 5. How it looks: Grass Type and material

Click a kind in the window to see its **Grass Type** (`Assets/Resources/SimpleMovements/World/Grass/`):

| Setting | Range (default) | What it does |
|---|---|---|
| Material | | A material with the `SimpleMovements/Grass` shader |
| Blade Width | 0.5–3 (1) | Wider blades cover the ground with fewer tufts |
| Max Distance | 10–500 m (110) | Where the grass ends. It thins out over the last quarter of the way. |
| Shadow Distance | 0–100 m (15) | Tufts cast shadows up to here. 0 = none. |
| Detail | 0.25–4 (1) | 1 = simpler shapes take over where the difference is less than a pixel. 2 = twice as far away. |
| Thinnest Blade | 0.5–4 pixels (1) | Below this width, fewer and wider tufts are drawn. Larger = less work. |
| Min Density | 0.02–1 (0.1) | The smallest share of the tufts that is kept far away |
| Height Range, Width Range | 0.85–1.2, 0.9–1.15 | Random size of newly painted tufts (1 = as modelled) |

The inspector lists the triangles of every level and where it ends. **Build Again** reads the prefab again after you
changed the model. A mesh that is no tuft of blades (flowers, plants on cards) works too: it is drawn as modelled and
shrinks away at the end of its distance.

The **material** takes over the colours, the two noise textures and the wind of the usual stylised grass graphs: a
`Top Color` and `Bottom Color`, a `Color Variation`, a noise that travels as wind. Of a Lit material it takes the colour
and texture. Afterwards:

| If you want… | Set |
|---|---|
| The highlights of a Lit graph | **Reflections** on, and **Smoothness** as in your graph |
| More depth between the blades | **Darker At The Roots** 0.3–0.5 |
| Blades that glow against the sun | **Sun Shines Through** 0.2–0.5 |
| Blades that bend instead of being pulled longer | **Stretch** 0 (the shader's own look; a converted graph starts with 1, as it was) |
| Less uniform movement | **Uneven Between Blades** 0.3, **Flutter** 0.004 |
| Stronger or weaker wind | **Strength**, **Calm Below**, **How Much Of It Reaches The Tips** |
| Grass that gives way less, or not at all | **Bends Under Feet And Wheels** below 1; 0 = stiff |

The same material also works on ordinary Mesh Renderers with the original tufts. Grass takes the sun and its cookie
(cloud shadows), other lights, shadows, screen space ambient occlusion and fog.

**Rain and snow.** With a [Weather System](../Terrain/13-Weather.md) in the scene the grass gets darker when it rains and
its tips turn white while snow settles, like the ground under it. Under roofs near the camera it stays dry. Nothing to set
up; *Ground Effects* on the Weather System switches it off.

## 6. Grass Field, the players' options and the numbers

A **Grass Field** draws one painted asset. It can be moved, turned and scaled evenly; its tufts always stand upright. A
scene can have several.

| Setting | Range (default) | What it does |
|---|---|---|
| Distance | 0.1–3 (1) | Factor on the Max Distance of every kind |
| Detail | 0.25–3 (1) | How far away detail is kept. Lower it for weak graphics cards. |
| Shadows | On | Tufts near the camera cast shadows |
| Occlusion | On | Leaves out hidden grass (§7.3) |
| Follow Weather | Off | The Weather System's wind blows over the grass: its direction, and stronger or weaker than the material's own |

The players' options (*Settings ▸ Graphics*) act on it in Play Mode:

- **Level of Detail:** Low, Medium, High and Ultra multiply the distances and the detail by 0.5, 0.75, 1 and 1.5.
- **Shadows:** Off also saves the grass's own; its shadows never reach farther than URP's Shadow Distance.
- **Occlusion Culling:** Off draws hidden grass too.
- **Grass:** Medium: plain light instead of a Lit material's, detail × 0.8, shadows half as far, the grass ends 10 % nearer. Low:
  the sun is worked out per vertex, no colour patches, no shadows of its own, no bending under feet, detail × 0.55, it ends
  22 % nearer.
- **Wind Animation:** Simple: blades lean in plain, regular gusts and do not flutter. Off: they stand still, and the wind costs nothing.
- **Render Scale:** a smaller picture shows less detail, so less is drawn.

The **Numbers** tab counts what the Scene view or the main camera really draws: tufts painted, in view, drawn, triangles,
shadows, and how many triangles it would be without all this. Use it while you change the settings above.

**When it is still too slow**, in this order: Shadow Distance down (every shadow cascade draws those tufts again), Thinnest
Blade up to 1.5, Max Distance down, Density down with Blade Width up. If the frame time does not change when you switch
the Grass Field off, the time goes somewhere else: look at the Unity Profiler.

### 6.1 Grass that is walked on

In Play Mode and in builds, grass bends away from whoever walks on it, leans the way they went, and springs back in a
second or two, a little too far at first. Lying blades are a little darker.

**Nothing has to be set up** for players, creatures, NPCs and the animals of the pens. Everything else that moves (a cart, a
car, a rolling stone, a door) needs a component: **Add Component ▸ SimpleMovements ▸ Grass Bender**.

| Grass Bender | Range (default) | What it does |
|---|---|---|
| Radius | 0.05–8 m (0.5) | Half the width of what touches the grass. Blades up to 35 cm beside it give way too. |
| Length | 0 m or more (0) | From front to back, along the object's forward. 0 = round. |
| Bottom | m (0) | Its lowest point, seen from the object's own position. A ball of 1 m with its position in the middle: -0.5. |
| Strength | 0–1 (1) | How far it pushes blades over |

- Select the object to see the size as green circles in the Scene view.
- For a car, one bender for the whole body is enough. For two separate tracks, put one on each wheel.
- On a player, creature or NPC the component takes the place of the automatic size. Switched off, that character bends
  nothing.
- **It needs a collider under it.** Whatever is more than 35 cm above the ground (a jump, a bird) does not touch the grass,
  and who walks on a bridge does not bend the grass below it.
- It works up to 27 m around the main camera, for all cameras. With a split screen, only around one of them.

## 7. How it works

### 7.1 Distances are sizes on the screen

What decides about detail is how large a blade is in the picture, not how many metres away it stands. The distances the
inspector shows hold for 1080 lines and a camera of 60°. A 4K screen or a zoomed-in camera keeps detail farther away by
itself. Max Distance and Shadow Distance are real metres.

### 7.2 One picture

1. The CPU finds the cells a camera may see, and how many of their tufts are left at that distance.
2. A compute shader looks at each of those tufts: in the picture? hidden? which level? how wide? It writes lists.
3. The lists are drawn, before the ground: blades in front of the ground save its more expensive shading.

The CPU sends about 9 KB per picture and needs about 0.1 ms for it (measured outside Unity, without Unity's own part).
A brush stroke sends only the tiles it changed.

### 7.3 Occlusion

After the solid objects of a picture are drawn, their depth is kept in a small texture. Before the next picture, it is
moved to where the camera looks now. A tuft is only left out when everything in front of it was nearer to the camera.
Whatever comes into view round a corner is unknown, and unknown means it is drawn. The grass hides itself the same way:
in a meadow most of the far tufts stand behind near ones.

It runs for cameras of the game that draw to the screen, in Play Mode and in builds. It does not run in the Scene view,
for Overlay cameras, in URP's Compatibility Mode, or with MSAA on OpenGL ES.

GPU occlusion culling of the URP asset ([01 §4.1](01-LOD-and-Occlusion-Culling.md#41-gpu-occlusion-culling-urp-recommended))
is for other objects. Both can be on.

### 7.4 Without compute shaders

On devices without them (WebGL 2, old phones), whole cells of 8 × 8 m are drawn as instances, with the same levels of
detail and thinning, but without the test of single tufts and without occlusion. It looks almost the same and costs more.

### 7.5 Feet

A map of 256 × 256 points, one every 25 cm, lies around the camera (`GrassTread`). Bodies press it, and every point swings
back like a spring, the same at any frame rate. The vertex shader reads the map where a blade stands and bends the blade
into an arc of the same length. The culling makes room for that, so bent blades do not vanish at the edge of the picture.

While somebody is on the grass, 512 KB travel to the graphics card per picture, and each body costs one ray to the ground.
Forty bodies took about 0.3 ms of the CPU (measured outside Unity, without Unity's own part; expect more in the editor).

## 8. Files and version control

- **Grass Types**, their materials and the painted fields are in `Assets/Resources/SimpleMovements/World/Grass/`. You can
  move them in the Project window: a field knows its assets, not their folder.
- A painted field is one asset. It holds the grass in tiles of 64 × 64 m, and an undo only keeps the tiles you touched.
- The shaders are in `Grass/Resources/`, so they are always in builds.
- Generated grass is in no file: its tiles are planted around the player while the game runs, always the same for the same
  world seed and rules.
- `Grass/Urp/` has an assembly definition of its own, because it names URP's. It needs no setting up.

## 9. From code

```csharp
GrassField field = GetComponent<GrassField>();
field.Distance = 0.7f;          // 0.1 to 3
field.Shadows = false;
field.Occlusion = true;

GrassRenderer.Measure(Camera.main, n =>      // answers a few pictures later
    Debug.Log($"{n.Drawn:N0} tufts, {n.Triangles:N0} triangles instead of {n.OriginalTriangles:N0}"));
```

## 10. Verification and limits

- **Tested outside Unity (pure C#, passing):** the rules of culling, thinning and levels of detail, how tufts are packed,
  the scattering, the brushes and the depth pyramid's maths. The tests are in `CustomEditor/Grass/Tests/` and also run in
  Unity's Test Runner (Edit Mode).
- **Run outside Unity on a software graphics card (Vulkan), with the package's real shaders and runtime code and
  stand-ins for Unity's own calls:**
  - the graphics card's lists against the C# rules, tuft by tuft, from 24 cameras;
  - occlusion: of 3.8 million grass pixels in 20 pictures among hills and houses, also after the camera moved on, none was
    missing; 57 % of the tufts in view were left to draw;
  - things that move by themselves (hands and a sword in front of the camera, a runner, a car at 20 m/s): the grass they
    uncover came one picture late in at most 5 of 330,000 grass pixels at 60 pictures a second, and in at most 35 of
    234,000 at 30;
  - feet: grass bends only around the body, stands up again exactly as it was, and stays as it is under jumps and
    bridges; with 40 bodies on it, no bent blade was missing at the edge of the picture or through occlusion;
  - the window, brushes, Fill and Convert, on stand-ins for the editor: converted tufts were at most 5.3 mm from the
    original at their farthest point, 2.2 mm on average.
- **Compiled, not run in Unity:** everything compiles without errors or warnings against the C# sources of Unity 6000.0,
  6000.3, 6000.5, 6000.7 and 7000.0 (editor, player and server; 7000.0 with C# 9 and with C# 14 on .NET 10), and samples
  of the shader's variants against the URP of each, for Vulkan and Direct3D 11. The author did not run it inside Unity:
  try it on a copy of your scene first. The part that takes the depth from URP (`GrassUrp.cs`) was only compiled.
- **Only URP.** In other pipelines nothing is drawn, and the window says so.
- **The look is matched by the names of the material's settings.** A graph that does something of its own (another light
  model, another gradient) needs the settings of §5, or your eye.
- **No VR:** with single-pass stereo rendering only one eye would see the grass.
- **Lamps:** with the Forward rendering path, Unity gives a whole field at most 8 lamps besides the sun. Use Forward+ for
  streets full of them.
- **Ambient light** comes from the scene's ambient probe and reflections from its sky (`SkyLight` hands the light to the
  shaders, Unity does not do that for what is drawn from lists): no light or reflection probes, lightmaps or Adaptive Probe Volumes, and no
  rendering layers.
- **The painter sees colliders.** Roads or floors without a collider get grass. Trees painted on a Terrain count as its
  ground, so a tuft can stand inside a trunk, where nobody sees it.
- **Grass has no colliders,** and it does not bend round things that stand in it unless they have a Grass Bender.
- Up to 65,535 tufts of a kind fit in a cell of 8 × 8 m (about 1,000 per m²).
