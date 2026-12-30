# 03 — Trees

Painted trees with the colliders of their prefabs, branches and leaves that move in the wind, and leaves that fall. They
are drawn the way the package's [grass](02-Grass.md) is: only what the camera sees, and only as detailed as its size on the
screen allows. You paint them, fill a Terrain with them, or convert the trees a scene already has. The window is
**Tools ▸ SimpleMovements ▸ Scene ▸ Tree Painter…**

**In the generated world** a biome's trees can be drawn this way, too: *Drawn As ▸ Painted Tree* on an object of the biome, or
*Paint All Trees* ([Terrain 14 §8](../Terrain/14-Object-Placement.md)). They use the same Tree Kinds; what §1 and §5 to §9 say holds for them.

The code is in `Trees/` (`Core/` the rules, `Runtime/` the drawing, `Resources/` the shaders) and `CustomEditor/Trees/` (the
window). It needs the Universal Render Pipeline, Unity 6 or later, and the grass: both share the occlusion culling.

## 1. What is better than with the Terrain's tree painter

| | Terrain trees | Tree Painter |
|---|---|---|
| **Colliders** | Made for one Capsule Collider on the prefab's own object. Exact meshes and colliders on child objects do not come along. | Every collider the prefab has, turned and sized like the tree: capsules, boxes, spheres, exact meshes, on children too, with their layers, triggers and physics materials |
| **Ground** | Only that Terrain | Terrains and anything with a collider |
| **Levels of detail** | Only if the prefab has them | Made for you, up to five |
| **Wind** | Only if the tree's own shader has it | Every tree: it leans, its branches sway, its leaves flutter |
| **Trees behind houses and hills** | Need Unity's own occlusion culling | Left out with nothing to set up or bake |
| **Falling leaves, shaking, felling** | – | §6, §7 |

**Measured** with 1,975 of the project's own trees (Acacia, Ancient Oak, Birch, Fir and Maple; 18,130 triangles each on
average, no LOD Groups) on 440 × 440 m, at 1920 × 1080:

| View | Trees in view → drawn | Triangles as modelled | Triangles now | Draw calls |
|---|---|---|---|---|
| Standing among them | 545 → 453 | 9,694,698 | 628,444 (**15.4 × fewer**) | 46 with shadows |
| Standing, another direction | 551 → 567 | 10,179,594 | 629,358 (**16.2 × fewer**) | 39 with shadows |
| From 25 m above the ground | 1,467 → 1,371 | 26,783,546 | 845,013 (**31.7 × fewer**) | 38 with shadows |

A tree that turns from one level into the next is drawn twice for that moment: that is why a number can go up. These are
counts of work, taken outside Unity (§10), not milliseconds: those depend on your graphics card. The **Numbers** tab
counts your own scene.

## 2. Convert the trees you have

1. Open the scene, for example `City`, and save it.
2. **Tools ▸ SimpleMovements ▸ Scene ▸ Tree Painter…**, tab **Convert**.
3. **Look for Trees in the Open Scenes**. The list shows every kind it found, how many there are and where.
4. Untick what should stay as it is, and press **Convert**.

What happens:

- Every tree stands in the same place, turned, leaning and sized as before, with the same colliders.
- Each prefab becomes a **Tree Kind** (§5) with its levels of detail, and its materials become **SimpleMovements/Tree**
  materials with the same textures, holes, normal map, shine and glow. The colours are **measured**: the window draws the
  old and the new tree and changes the new one until they look alike (§5). The prefab and its materials stay as they are.
- **Trees with colliders added by hand** in the scene become a kind of their own and keep them (marked in the list).
- **Terrain trees** go into a Tree Field under that Terrain and are taken off it; the window asks first.
- **Placed objects** go into a field of their own. **Placed Objects Then** decides whether the originals are switched off
  or deleted.
- One **Ctrl+Z** undoes the whole conversion.

What stays as it is: trees with a script or another part the painted one could not have (the window says which), mirrored
trees, and trees stretched askew.

**Trees are found by their names** (tree, oak, pine, bush, árvore, pinheiro…). For others, select them in the scene and
press **Take the Selected Objects**.

## 3. Paint

1. Drop the prefabs or models of your trees on **Drop the prefabs or models of your trees here**. Each becomes a kind in
   the list, with a tick (is it used?) and a slider (how much of it in the mix). A long list scrolls by itself: it takes
   at most a third of the window, so the tabs and brushes below it stay in view. **All** and **None** switch every kind on
   or off at once.
2. Tab **Paint**, press **Start Painting**, and hold the left mouse button in the Scene view.

There is no need to make a field first: the window makes one, on the scene's Terrain when it has one.

| Brush | What it does |
|---|---|
| Paint | Plants trees at the chosen **Spacing**. Painting over the same ground again adds none. |
| Single | One tree per click, exactly there, also on a roof or in a pot |
| Erase | Takes trees away. **Strength** below 1 only thins them out. |
| Size | Makes trees larger or smaller, step by step. With **Random Height and Width**: gives every tree under the brush sizes of its own, also those painted long ago. |
| Colour | Paints the leaves; light and dark places stay, and wood keeps its colour. **How Much** 0 takes the paint off. |
| Ground | Puts trees back on the ground after you changed the Terrain. A button does it for the whole field. |

| Setting | Range (default) | What it does |
|---|---|---|
| Brush Radius | 0.5–150 m (15) | Keys `[` and `]` |
| Soft Edge | 0–1 (0.2) | 0 = as strong at the edge as in the middle |
| Spacing | 0.5–40 m (6) | Between trees, all chosen kinds together |
| Clearings, Grove Size | 0–1 (0), 5–200 m (30) | Groves with clearings between them |
| Random Height and Width | Off | Every new tree gets a height and a width by chance, each between its own min and max: 0.1–3, 1 = as modelled (height 0.8–1.3, width 0.8–1.2). Also in **Fill** and **Single**. Off = the Size Range of each kind (§5), height and width together. |
| Crooked | 0–20° (3) | How far a tree may stand off from upright |
| Follow The Slope | 0–1 (0) | 0 = straight up, 1 = at right angles to the ground |
| Into The Ground | 0–2 m (0.05) | How deep the foot goes into the ground, for a tree of size 1: no gap on a slope |
| Steepest Slope | 5–89° (40) | No trees where the ground is steeper |
| Free Height | 0–30 m (4) | The space above the ground that must be free of colliders: no trees in houses, on roads or under rocks. 0 = do not look. |
| Only One Surface | On | A stroke stays on the Terrain or collider it begins on |
| Strength | 0.02–1 (0.5) | How far one pass of Erase, Size and Colour goes |
| Only Chosen Kinds | Off | Erase, Size and Colour leave the kinds that are switched off |

**Shift** erases every kind and **Ctrl** (Cmd) only the chosen ones, whatever the brush does. **Esc** stops. **Ctrl+Z**
undoes a stroke. The brush does not climb trees that are there already.

## 4. Fill a Terrain

Tab **Fill** plants a whole Terrain at once, with the settings of §3: where the ticked Terrain Layers are (none ticked =
everywhere), and if you like between two heights of the world. **Fill the Terrain** a second time only fills the gaps.
**Take the Chosen Kinds out of the Field** empties the field of them. Both can be undone.

## 5. Tree Kind: a tree's new model

Click a kind in the window to see its **Tree Kind** (`Assets/Resources/SimpleMovements/World/Trees/`):

| Setting | Range | What it does |
|---|---|---|
| Materials | | With the `SimpleMovements/Tree` shader |
| Max Distance | 20–5000 m | Where these trees end. The start value is where one is about six pixels high. |
| Shadow Distance | 0–1000 m | They cast shadows up to here, and never farther than URP's own Shadow Distance |
| Detail | 0.25–4 (1) | 2 = the full shape stays twice as far |
| Movement, Wind Factor | Flutter, 0–3 (1) | How it moves in the wind, or None (§6) |
| Bend, Sway, Flutter, Flutter Speed | | The wind: the whole tree leans, its branches move up and down, its leaves shake |
| Leaves Per Minute, Leaf Size, Leaf Long | | Falling leaves (§6) |
| Colliders | | §7 |
| Shakes | On | §7 |
| Size Range | 0.85–1.2 | Random size of new trees |

**What the new model is.** Building a kind takes out the triangles inside the crown that nobody can see, then makes up to
five levels of detail, each with a third to a half of the triangles of the one before. `AncientOak_Autumn_01` goes 27,588 →
9,552 → 4,572 → 2,230 → 909 → 360. A level fades into the next where the difference is about a pixel. The trunk and the
boughs stay in every level, also the last; only twigs and small clumps of leaves go.

**Colours.** Every shader calls its colours something else, so the window does not go by their names: it draws the old
material and the new one, compares them, and sets texture, holes and tint to match: first without light, then in the light
of the sun and of the sky. That goes for every shader, also for URP's own.
Tints that change over the tree (a gradient, painted vertices) are kept in the new model's vertices. What it cannot match is
in the report at the bottom of the window: compare those trees with the original.

Where a shader puts its leaves together from several textures (colour and alpha apart, layers), the window saves the result
as one new texture next to the material (`… Colours.png`).

**Trees converted by an earlier version** keep its mistakes until they are built again. Unity asks you once after an update;
converting or dropping such a tree does it too. Or press **Build All of These Again** below the list of kinds, also when a
tree does not look like its prefab. Painted trees and your settings stay; changes you made to the converted materials are
lost. **Build Again** in the inspector of a Tree Kind does the same for one kind. **Copy Result** copies the report, which
says for every material how it was matched and how many times brighter or darker the original was before and after.

**Wood or leaves?** The painter tells them apart by the materials' names, by the holes that really show, and by what the project's own tree
generator wrote down. Where one material covers the whole tree, it goes by shape: long thin parts and what stands on the
ground are wood. If it guessed wrong (a trunk that flutters, leaves that do not fall), set each material under **What Is
What** in the inspector and press **Build Again**. A tree with a single material has no such setting.

**Build Again** also takes over changes to the prefab. Your settings stay.

**Make a Prefab** saves the new model as an ordinary prefab with a LOD Group, its colliders and the wind. Use it for
single trees you place by hand, that carry scripts or are made while the game runs. A wood is much cheaper as a Tree Field.

The **material** has two settings the old one did not: **Lighter And Darker Trees** (no two trees quite the same) and
**Sun Shines Through Leaves**. **Colour** makes a tree lighter or darker by hand. **Metallic** starts at 0 whatever the old
material says: metal takes nearly all light from leaves, and the number is often one the old shader never used.

## 6. Tree Field: wind and falling leaves

A **Tree Field** draws one painted asset. It can be moved, turned and scaled evenly.

| Setting | Range (default) | What it does |
|---|---|---|
| Distance | 0.1–3 (1) | Factor on the Max Distance of every kind |
| Detail | 0.25–3 (1) | How far away detail is kept. Lower it for weak graphics cards. |
| Shadows, Occlusion | On | Trees cast shadows; hidden trees are left out |
| Wind Direction | x, z | Which way it blows |
| Wind Strength | 0–3 (1) | 0 = still, 1 = a breeze, 3 = a storm |
| Gustiness | 0–1 (0.5) | 0 = as strong everywhere, 1 = nothing between the gusts |
| Gust Size, Gust Speed | 5–200 m (45), 0–30 m/s (6) | How gusts travel over the wood |
| Follow Weather | Off | The Weather System's wind blows over the trees |
| Falling Leaves | On | See below |
| Colliders | While Playing | §7 |

The wind of a scene is that of its **first** Tree Field. One you made yourself comes before the generated world's.

**How a tree moves** is a setting of its kind. The tab **Wind** of the painter sets it for all kinds that are switched on in
the list, the trees already painted too. The Scene view shows it at once.

| Movement | What it looks like |
|---|---|
| Flutter | Every leaf shakes by itself. The start value. |
| Shimmer | A quick, fine tremble that comes and goes, like an aspen's |
| Waves | The gusts run through the crown as waves. Gust Speed is its pace. |
| Hanging | Leaves swing slowly to and fro, like a willow's |
| Swirl | Leaves go round in small circles |
| Branches Only | Trunk and branches move, the leaves only with them |
| None | Stands still in any wind |

**How Much** (0–3, 1) is a factor on all of it, **Leaf Speed** (0–15, 5) how quickly the leaves go. All of them cost
about the same, None too.
Falling leaves are apart from this: set Leaves Per Minute to 0 for none. Prefabs made of a kind keep the movement it had
then; press **Make a Prefab** again.

**Falling leaves** work in Play Mode and in builds. Trees up to 32 m from the camera lose leaves in the colour of the place
in the crown they come from (painted trees: in the painted colour), more of them in a gust. They swing down, drift with
the wind, lie on the ground for about 8 seconds, and fly up when a player, creature or NPC runs through them. Trees with
*autumn* or *blossom* in their name lose more, conifers lose needles, and palms, bare and dead trees none. There are at
most 600 leaves at a time.

The players' options (*Settings ▸ Graphics*) act on trees as on [grass](02-Grass.md#6-grass-field-the-players-options-and-the-numbers):
Level of Detail, Shadows, Occlusion Culling, Render Scale. Two more:

- **Trees and Leaves:** Medium: plain light instead of a Lit material's, no normal maps, detail × 0.85, shadows × 0.65 as far, half
  the falling leaves. Low: the sun is worked out per vertex, detail × 0.6, shadows × 0.35 as far, no falling leaves.
- **Wind Animation:** Simple: trunks and branches sway, leaves do not flutter. Off: they stand still. A tree that somebody hits
  shakes all the same.

**When it is still too slow**, in this order: Shadow Distance of the kinds down (every shadow cascade draws those trees
again), Detail of the field to 0.7, Max Distance down.

**Rain and snow.** With a [Weather System](../Terrain/13-Weather.md) in the scene trees get darker in the rain, and snow
settles on what faces up: boughs first, then the whole crown. *Ground Effects* on the Weather System switches it off.

## 7. Colliders

| Colliders (Tree Kind) | What the trees get |
|---|---|
| As In The Prefab | Exactly the colliders the prefab had. The start value. |
| Trunk | A capsule around the trunk: the cheapest |
| Wood | A mesh that follows the trunk and every branch, but not the leaves |
| None | Nothing |

A tree whose prefab has no collider gets the Trunk one; a bush below 1.5 m gets none.

| Colliders (Tree Field) | When |
|---|---|
| While Playing | They are made when the scene loads, and nothing is saved in it. Select the field to see them in the Scene view. |
| In The Scene | They are saved in the scene as ordinary objects. **Choose this to bake a NavMesh around the trees**, or for occlusion baking. The painter keeps them up to date. |
| None | – |

**Shakes:** a body that hits a tree at more than 1.5 m/s makes it shake and lose leaves. Characters with a Character
Controller push nothing: for an axe or a spell, call `Shake` (§9).

## 8. How it works

1. The CPU looks at squares of 32 × 32 m, then at the trees of those the camera sees, and chooses each one's level by its
   size on the screen. Distances in the inspector hold for 1080 lines and a camera of 60°; larger screens and narrower
   cameras keep detail farther away. Trees outside the picture whose shadow falls into it cast it all the same.
2. A compute shader leaves out trees that were hidden behind something in the last picture, moved to where the camera looks
   now ([02 §7.3](02-Grass.md#73-occlusion)). Unknown means drawn. Grass and trees share that one depth copy.
3. One draw call per kind, level and material is left, however many trees there are.

On devices without compute shaders, trees are drawn as instances: the same picture, without step 2.

One picture took the CPU 0.2–0.3 ms for 2,000 and for 20,000 trees and 0.5 ms for 60,000 (measured outside Unity, without
Unity's own part), and it makes no garbage.

## 9. From code

```csharp
// What did the axe hit?
if (Physics.Raycast(ray, out RaycastHit hit, 3f) && TreeField.TryFind(hit.collider, out TreeField field, out int tree))
{
    field.Shake(tree, 0.6f);                 // 0..1: it shakes and loses leaves
    Vector3 foot = field.PlaceOf(tree).GetColumn(3);

    field.SetStanding(tree, false);          // felled: gone with its colliders
    // Spawn a log at foot. field.SetStanding(tree, true) lets it grow again.
}

TreeField wood = GetComponent<TreeField>();
wood.WindStrength = 2.5f;
wood.FallingLeaves = false;
```

`SetStanding` lasts until the field is loaded again. A game that saves keeps the numbers of the felled trees, and calls it
again after loading. In a networked game, the server decides and every client calls it. Painting in the editor changes
the numbers.

## 10. Verification and limits

- **Tested outside Unity (pure C#, passing):** how a tree is split and simplified, levels and culling, the wind, falling
  leaves, brushes. The tests are in `CustomEditor/Trees/Tests/` and also run in Unity's Test Runner (Edit Mode).
- **Run outside Unity on a software graphics card (Vulkan), with the package's real shaders, runtime and editor code and
  stand-ins for Unity's own calls:**
  - occlusion on and off gave the same picture, pixel by pixel, while walking and in a storm;
  - drawn with and without compute shaders, the picture was the same, pixel by pixel;
  - the outline of a tree changed by at most 12 % of its area where one level hands over to the next (six percent and less
    for four of five trees), and no holes were seen between them;
  - colours: seven trees with made-up shaders (a tint under an unknown name, a gradient, painted vertices, a trunk with the
    shader of the leaves, a darker light, colour and alpha in textures of their own, two textures multiplied) came out about 1 of 255 steps from the original on average, with the same
    holes, also when the preview drew the tree shader darker than others. Five more with URP's Lit or graphs (a metal
    map or number that is not used, the specular way of working, shiny leaves, a tint marked HDR) came out within 2 steps, one that really was made of metal 14. **The drawing was a stand-in: how Unity's own Meta pass and preview draw your materials was not tested;**
  - conversion: trees at most 0.03 mm from the original, and 270 rays hit the same places of the same colliders;
  - the wind of the C# rules (which decides what is in the picture) and of the shader agreed within 0.6 pixels;
  - every brush, Fill, Convert, the window, undo and redo, and **Make a Prefab**.
- **Compiled, not run in Unity:** everything compiles without errors or warnings against the C# sources of Unity 6000.0,
  6000.3, 6000.5, 6000.7 and 7000.0 (editor, player and server), and samples of the shaders' variants against the URP of
  each, for Vulkan and Direct3D 11. The author did not run it inside Unity: try it on a copy of your scene first.
- **Only URP.** In other pipelines nothing is drawn, and the window says so.
- **The model needs a readable mesh.** The window says so if one is not (*Read/Write* in the model's import settings).
- **Materials:** what changes with the time, the view or the place in the world (snow, rim light, colours by position) cannot
  be matched, only its average. A tree that really is made of metal gets its brightness, not its reflections. Compare before
  you delete the originals.
- **Billboards:** SpeedTree and Tree Creator trees are converted from their meshes, without billboards and without their
  own wind.
- **Meant for tens of thousands of trees, not millions.** While playing, each tree has an object with its colliders. For very
  many of them, set the kinds to the Trunk collider.
- **Trees do not bend round a player** and do not break by themselves: that is what `Shake` and `SetStanding` are for.
- **In the procedural world you do not paint by hand:** its rules decide where trees stand
  ([Terrain 14](../Terrain/14-Object-Placement.md)), and this system draws them, with colliders near the players only. A tree felled
  there with `SetStanding` stays away, in saves and for every player.
- **Ambient light, lamps, VR:** as for [grass](02-Grass.md#10-verification-and-limits).
