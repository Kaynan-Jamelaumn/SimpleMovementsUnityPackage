# Rendering — LOD, Occlusion Culling, Grass and Trees

Draw less without seeing less:

- **Levels of detail (LOD):** distant objects use simpler meshes. One editor tool builds them for you.
- **Occlusion culling:** objects hidden behind other objects are not drawn.
- **Generated dungeons:** dungeons hide what their walls block on their own, with no baking.
- **Grass:** dense grass that bends in the wind and under feet, painted in the Scene view, culled and simplified on the graphics card.
- **Trees:** painted the same way, with the colliders of their prefabs, wind and falling leaves.
- **Generated worlds** plant and draw their grass and trees with the same two systems, by rules set per biome.

The first three are in one window: **Tools ▸ SimpleMovements ▸ Scene ▸ LOD and Occlusion Culling…** Grass and trees have
their own: **Tools ▸ SimpleMovements ▸ Scene ▸ Grass Painter…** and **Tree Painter…**

| Chapter | Covers |
|---|---|
| [01 — LOD and Occlusion Culling](01-LOD-and-Occlusion-Culling.md) | which method to use, building LOD Groups (settings, what is created, prefabs, rebuilding, removing), Unity's Mesh LOD, GPU and baked occlusion culling, the dungeon culler, the players' options, verification and limits |
| [02 — Grass](02-Grass.md) | what makes grass slow and what is done about it (measured), converting the grass a scene has, painting, filling a Terrain, the look (types, materials, wind), the players' options, how the culling works, verification and limits |
| [03 — Trees](03-Trees.md) | what is better than with the Terrain's trees (measured), converting the trees a scene has, painting, filling a Terrain, a tree's new model, wind and falling leaves, colliders, shaking and felling trees from code, verification and limits |

## Quick start

**Levels of detail for a model in your scene or a prefab:**

1. Open **Tools ▸ SimpleMovements ▸ Scene ▸ LOD and Occlusion Culling…**, tab **LOD**.
2. Select the object (in the scene, in Prefab Mode, or prefabs in the Project window).
3. Press **Build LOD Group on Selection**. The result box lists the triangles of every level.

**Occlusion culling for your scenes (URP, Unity 6 or newer):**

1. Same window, tab **Occlusion Culling**.
2. In *GPU occlusion culling*, press **Turn On for All**.
3. Fix what the section reports: the rendering path must be Forward+ or Deferred+, and
   **Project Settings ▸ Graphics ▸ BatchRendererGroup Variants** must be *Keep All*.

**Generated dungeons:** nothing to do. The builder adds the culler to every dungeon.

**Grass that a scene has already (Terrain details, trees or placed prefabs):**

1. Open **Tools ▸ SimpleMovements ▸ Scene ▸ Grass Painter…**, tab **Convert**.
2. Press **Look for Grass in the Open Scenes**, then **Convert**. **Ctrl+Z** brings the old grass back.

**New grass:** drop the prefabs of your tufts on the same window, tab **Paint**, press **Start Painting** and hold the
left mouse button in the Scene view.

**Trees:** the same in **Tools ▸ SimpleMovements ▸ Scene ▸ Tree Painter…**: tab **Convert** for the trees a scene has, tab
**Paint** for new ones.

**Grass and trees in the generated world:** drop the prefabs on a biome in the **Terrain Generator ▸ Biomes**
([Terrain 14 §1.1](../Terrain/14-Object-Placement.md)).

## Find the answer to…

| Question | Read |
|---|---|
| LOD Group or Unity Mesh LOD? | 01 §1 |
| What does each LOD setting do? | 01 §2.2 |
| Where are the simplified meshes saved? | 01 §2.3 |
| Why did a level keep more triangles than asked? | 01 §2.4 |
| Why is GPU occlusion culling not hiding anything? | 01 §4.1 |
| What does the dungeon culler never hide? | 01 §5 |
| Can enemies my character cannot see be hidden (fog of war)? | [Player 18 — Character Vision](../Player/18-Character-Vision.md) |
| Objects vanish in the Scene view during Play Mode | 01 §5 |
| Why is my grass slow, and what does the package's grass save? | 02 §1 |
| How do I turn the grass I have into the package's? | 02 §2 |
| The converted grass has another colour or shine | 02 §5 |
| Grass is still too slow | 02 §6 |
| How does grass bend under a player, a cart, a car? | 02 §6.1 |
| Why does no grass grow on a road, or why does it grow on one? | 02 §3 (*Free Height*), 02 §10 |
| How do I paint trees that have their colliders? | 03 §3, 03 §7 |
| How do I turn the trees I have into the package's? | 03 §2 |
| Leaves do not fall, or a trunk flutters | 03 §5, 03 §6 |
| My NPCs walk through the trees (NavMesh) | 03 §7 (*In The Scene*) |
| How do I fell or shake a tree from code? | 03 §9 |
| How do grass and trees get into the generated world? | [Terrain 14 §1.1](../Terrain/14-Object-Placement.md) |

Related: [UI — Responsive UI and Settings](../UI/01-Responsive-UI-and-Settings.md#53-graphics), the players'
**Level of Detail** and **Occlusion Culling** options. [Player 18 — Character Vision](../Player/18-Character-Vision.md):
characters your character cannot see are not drawn.
