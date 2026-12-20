# Rendering — LOD and Occlusion Culling

Draw less without seeing less:

- **Levels of detail (LOD):** distant objects use simpler meshes. One editor tool builds them for you.
- **Occlusion culling:** objects hidden behind other objects are not drawn.
- **Generated dungeons:** dungeons hide what their walls block on their own, with no baking.

Everything is in one window: **Tools ▸ SimpleMovements ▸ Scene ▸ LOD and Occlusion Culling…**

| Chapter | Covers |
|---|---|
| [01 — LOD and Occlusion Culling](01-LOD-and-Occlusion-Culling.md) | which method to use, building LOD Groups (settings, what is created, prefabs, rebuilding, removing), Unity's Mesh LOD, GPU and baked occlusion culling, the dungeon culler, the players' options, verification and limits |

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

Related: [UI — Responsive UI and Settings](../UI/01-Responsive-UI-and-Settings.md#53-graphics), the players'
**Level of Detail** and **Occlusion Culling** options. [Player 18 — Character Vision](../Player/18-Character-Vision.md):
characters your character cannot see are not drawn.
