# Painted Terrain

Hand-painted ground and anime water for your terrain (1 unit = 1 m):

- **Ground**: grass, dirt floor, road, pebbles and brick-style stone, to paint a terrain with or to put on your own floors
  and meshes.
- **Water** that moves: real 3D waves, ripples, a net of light, foam that rolls to the shore and around everything that stands in
  it, moving light on the ground, and its own view from below. Eight looks, from cartoon to natural. Water you make by hand and
  the oceans, lakes, ponds and rivers of the generated world use the same ones.
- **A tool** that turns a hole you dug in the terrain into water with one click. Players and mobs swim in it.

## Put it in your project

1. Copy the whole `PaintedTerrain` folder into your project, next to `MedievalHouses`. Keep the `.meta` files.
2. Copy `World/Terrain/Water/SwimmableWater.cs` over the one you have. It is the only script of the game that changed.
3. Wait until Unity has imported everything. There is a new menu now: **World ▸ Painted Terrain**.

The water is made for URP, which this game uses.

## Paint the ground

1. Select your terrain and choose **World ▸ Painted Terrain ▸ Add The Painted Ground To The Terrain**.
2. In the terrain's Inspector click the brush (**Paint Terrain**) and choose **Paint Texture** in the list under it.
3. Click one of the grounds under **Terrain Layers** and paint in the Scene view.

| Ground | One picture covers | For |
| --- | --- | --- |
| `Grass` | 4.5 m | Meadows, gardens |
| `Dirt` | 4 m | Dirt floors, bare earth, banks of a pond |
| `Road` | 4 m | Roads and paths: flat stones set in packed sand |
| `Pebbles` | 2.8 m | Shores, river beds, courtyards |
| `StoneBricks` | 3 m | Brick-style stone with a little moss: streets and squares, ruins, dungeon and castle floors |

- What you have painted before stays. On a new terrain the first ground, grass, covers everything.
- With up to **4** grounds on one terrain, the stones and grass tips of one come through the other where they meet. With 5 or
  more the borders are soft. The menu asks which you want.
- For larger or smaller stones, select the ground in `Ground/Layers` and change **Tiling Settings ▸ Size**.

The other pictures in `Ground/Textures` (some sixty: grasses, forest floors, leaves, moss, sands, snow, ice, cliffs, corals, magic grounds) are for the
**generated world**: the biomes of World ▸ Biome Library mix their ground from them, and you can choose them in Terrain Generator ▸ Biomes ▸ Ground. One picture covers 10 m there.
`Ground/Styles/Faceted` has all of the same grounds once more, made of flat, angular pieces: `SandDunes` there is `SandDunes_Faceted`. Terrain Generator ▸ Biomes ▸ **Ground Style** changes a world from one style to the other and back.
On a Unity terrain you can use them, too: make a Terrain Layer with one of them and a size of 10.

For floors, streets and your own meshes there are normal materials in `Ground/Materials`: drag one onto the object. They fit a
Unity Plane (10 m). For another size, duplicate the material (Ctrl+D) and change its **Tiling**: the size of the object divided
by the metres in the table.

## Turn a hole into water

1. **Dig the hole**, if you have not done it yet: select the terrain, click the brush, choose **Raise or Lower Terrain** and paint
   with **Shift** held down. Make it 2 m deep or more: a player needs 1.4 m of water to swim.
2. Choose **World ▸ Painted Terrain ▸ Fill A Hole With Water** and click in the hole in the Scene view.
3. The first time, it offers to switch on two settings of URP. Choose **Switch On** ([why](#the-urp-settings)).
4. The new object `Water` is selected now. Move **Water Level** in its Inspector until you like it.
5. Press Play and jump in.

That is all: the water has the exact shape of the hole, and characters swim where you see water and nowhere else. Do the same for
every hole. Save the scene, as always.

### Digging: two things to know

- **Do not dig with Paint Holes.** That cuts a real opening into the ground, and characters fall through it.
- **A terrain cannot go lower than its own height 0.** If a hole stays flat at the bottom although you keep digging, the ground has
  to start higher. On a new terrain: choose **Set Height**, type 20 in **Height** and press **Flatten All**, then sculpt. (This
  makes the whole terrain flat.) On a terrain you have shaped already, raise the land around the hole instead.

### Swimming in it

The player needs no setup:

- Where the water is deeper than 1.4 m they swim: forward goes where the camera looks, Jump goes up, Crouch goes down, Sprint
  is faster. Where it is shallower they walk through it.
- With the head under water, oxygen is used up.
- Leave one side of the hole less steep, so that players can walk out. Pressing Jump at the surface while moving also takes them
  onto a bank.
- The water works for the characters in its own scene, so make it in the scene the terrain is in. The tool does that.

The depth and all other swimming settings are in the **Player Movement Model ▸ Swimming**
(`Documentation/Player/07-Swimming-Water-and-Streamed-Ground.md`).

### Changing it later

| You want to | Do this |
| --- | --- |
| Change the shape of the hole | Sculpt the terrain. The water follows by itself a moment after you let go of the mouse button. |
| Raise or lower the water | **Water Level**, or move the object up and down. **Fit To The Hole** goes back to a little under the rim. |
| Have higher or calmer waves in this water | **Waves** |
| Have another look | **Look** (see [below](#the-looks-of-the-water)) |
| Move it to another hole | Move the object into that hole. |
| Remove it | Delete the object. |

### If something is not right

| You see | Reason and remedy |
| --- | --- |
| Water covers the land around the hole, or runs to the end of the terrain | The level is higher than the lowest place of the rim. Lower it, press **Fit To The Hole**, or raise the rim there. For a sea it is right. |
| "Nothing here is lower than the water" | The object is not over the hole, or lies under its bottom. Raise the level or move it. |
| Players walk on the bottom and do not swim | The water is less than 1.4 m deep there. The Inspector says how much of it is deep enough. Dig deeper or raise the level. |
| Characters fall through the bottom | The terrain has openings made with **Paint Holes**. Paint over them with Shift held down. |
| No foam around rocks, nothing looks bent under water | The two URP settings are off: **World ▸ Painted Terrain ▸ Check The URP Settings For The Water**. |
| The water stands still in the Scene view | Switch on **Always Refresh** in the Scene view's effects menu. In Play Mode it always moves. |
| The Scene view is hazy while its camera is under water | Switch off **Fog** in the same menu while you work there. |

## The looks of the water

| Look | |
| --- | --- |
| `Water_NaturalLake` | Calm colours, soft light, only a hint of the painted net. The tool starts with it. |
| `Water_NaturalOcean` | Deep blue, high and long waves with foam on their crests, for seas and very big lakes. |
| `Water_NaturalRiver` | Greener and shallower, its patterns run with the current. |
| `Water_Anime` | Clear turquoise to blue with a net of light on the surface. |
| `Water_AnimeSoft` | The same colours with the crispest cartoon shapes, and more change from place to place. |
| `Water_Realistic` | Softer and more like real water, with only a little of the painted net. |
| `Water_Ocean` | The anime sea: high, long waves with foam on their crests. |
| `Water_River` | The anime river: its patterns run with the current. |

For your own look, duplicate one of them in `Water/Materials` (Ctrl+D), change it, and drag it onto **Look**. The settings that
change most:

| Setting | What it does |
| --- | --- |
| Realistic (0) to Anime (1) | From soft shading to flat cartoon shapes with sharp edges |
| Shallow Color, Deep Color, Deep Color From Depth | The colours, and how quickly they change with the depth |
| See Through To | How clear the water is |
| Wave Height, Wave Length, Wave Speed, Wave Sharpness, Direction | The 3D waves. Small ponds get smaller ones by themselves. |
| Ripple Size, Ripple Strength | The fine ripples on top of the waves |
| Net Strength, Net Size | The net of light on the surface. Strength 0 = none |
| Shore Foam Width, Rolling Lines, Foam Around Objects | The foam |
| Caustics Strength | The moving light on the ground under water |
| Underwater Color, Underwater View Range, Light Beams Under Water | The view from below |

### The URP settings

The water uses two pictures that URP makes only when it is told to: **Depth Texture** (foam around rocks and players, moving light
on the ground, haze under water) and **Opaque Texture** (what is under water looks bent). Without them it still works, drawn more simply.
**World ▸ Painted Terrain ▸ Check The URP Settings For The Water** switches them on in the URP asset of every quality level, and sets
**Depth Texture Mode** of the renderer to After Opaques. They cost a little graphics power in every scene, so on a weak phone you may
want to leave them off.

## More you can do with it

**Weather.** With a Weather System in the scene rain makes the painted ground and its stones dark and shiny, snow covers them, and the
water shows rings where the drops hit and mirrors the grey sky.

**The generated world.** Its oceans, lakes, ponds, rivers and waterfalls are drawn with these looks: waves, foam at the real shore,
the view from below, everything. Choose them in the **Terrain Generator ▸ Water ▸ Looks**: *Start With* sets all of them at once
(Natural or Anime), or pick a look and a wave size for each kind of water. A biome can have lakes and ponds of its own
(**Biomes ▸ a biome ▸ Water Here**), such as a green, still pond in a swamp. New generators start with the natural looks. All about
it: `Documentation/Terrain/09-Water.md`, §7.3 and §4.3.

**A hole that is not in a terrain**, such as a basin in a cave mesh: the ground needs a collider. Use the same menu and click in the
hole: the collider you click becomes the **Ground** of the water. Add more colliders there if the hole is made of several meshes.

**A square pool.** Put a Box Collider over the water of the pool and add a **Swimmable Water** component: the top of the box is the
surface, its bottom the floor. For the picture, put a Plane with `Water_Anime` at the top and remove its Mesh Collider.

**Something that floats:**

```csharp
public WaterBasin water;

private void Update()
{
    Vector3 p = transform.position;
    p.y = water.SurfaceAt(p); // waves included
    transform.position = p;
}
```

For something that floats on **any** water, the generated world's included, ask `WaterQuery` instead of one basin:

```csharp
if (WaterQuery.TryGetMovingSurface(transform.position, gameObject, out float surface)) // false = no water here
    transform.position = new Vector3(transform.position.x, surface, transform.position.z);
```

**Water that rises or sinks while the game runs:** move the object and call `Refill()` on its `WaterBasin`, but not in every frame: it
works out the shape again. In multiplayer do it on the server and on every client.

## What is in the folder

| Folder | |
| --- | --- |
| `Ground/Textures` | Every ground has a colour picture (2048), a normal map and a mask (1024: ambient occlusion, height, smoothness). All of them tile without seams. |
| `Ground/Styles` | The grounds of the generated world in other styles, one folder for each |
| `Ground/Layers` | The five grounds as terrain layers |
| `Ground/Materials` | The five grounds as materials for meshes, and the terrain's own material |
| `Water/Materials` | The eight looks |
| `Water/Textures` | Ripples, light net, foam and caustics |
| `Water/Shaders` | `SimpleMovements/Anime Water`, and the view below the surface |
| `Water/Scripts` | `WaterBasin` (the component on the water) and what it uses. The generated world uses the same waves and the same view from below. |
| `Editor` | The menu, the tool and the Inspector. `Tests` has Edit Mode tests: **Window ▸ General ▸ Test Runner**, `WaterTests`. |
