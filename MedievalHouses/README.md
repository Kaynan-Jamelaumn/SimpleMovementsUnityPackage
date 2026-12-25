# Medieval Houses

126 different buildings for the game: smooth shapes, rounded edges, plain colours and small, soft textures. You can walk
into every one of them. They are made for characters about 1.8 m tall (1 unit = 1 m).

| Houses | What they are |
| --- | --- |
| `MH01` – `MH32` | Cottages, farms, inns, manors, towers, mills, public buildings and fantasy houses |
| `MH33` – `MH80` | Town houses, shops, rows and public buildings of a town |
| `MH81` – `MH90` | Slim town houses |
| `MH91` – `MH99` | Houses with odd shapes |
| `MH100` – `MH104` | More town houses |
| `MH105` – `MH111` | Old, worn and half ruined houses |
| `MH112` – `MH116` | Homes of poor people |
| `MH117` – `MH123` | Slum houses |
| `MH124` – `MH126` | Theatres |

The table at the end lists every house. `Previews~/Catalogue.jpg` shows the first 80 of them.

## Put them in your project

1. Copy the whole `MedievalHouses` folder into your project's `Assets` folder. Keep the `.meta` files.
2. Wait until Unity has imported it.
3. Choose **Tools ▸ Medieval Houses ▸ Place One Of Each In The Scene** to look at all of them, or drag a house from
   `Prefabs` into the scene.

Do you already have an earlier version of the pack? Copy the new folder over the old one and let it replace the files.
Houses you have placed stay where they are, with the roofs, walls, doors and windows you chose for them, and can be rented
out too. Only files you changed inside the `MedievalHouses` folder itself go back to how they were made: move your own
copies out first.

This version also corrects the colliders of the doorsteps and outside stairs: in the earlier ones a player could sink into
them. Placed houses get that by themselves too.

The barrels, plants and signs of the houses you have placed become single objects by themselves. The one exception is a
house you have **unpacked** (*Prefab ▸ Unpack*): it loses its barrels and signs, so place that house again.

The houses use the game's own door, interaction and housing scripts, so the SimpleMovements scripts must be in the same
project.

Every house comes in two versions:

| Prefab | For |
| --- | --- |
| `MH05_Townhouse` | A house players can enter: rooms, stairs, doors and windows that open. |
| `MH05_Townhouse_Closed` | The same house for the background: nothing inside, doors and windows fixed shut, cheaper to run. |

## Change the roof

Select the house. In the Inspector, under **House Model ▸ Roof**, do one of these:

- Click one of the 37 ready-made roofs (clay tiles, slate, thatch, wooden shingles, scales, turf, copper, boards ...).
- Drag your own material into **Roof Material**, or drop it onto the roof in the Scene view.
- Drag a picture into **Roof Texture**. **Metres Per Repeat** sets how large it is.
- Tick **Tint Roof** and choose a colour.

**Roof As It Was Made** brings the first roof back. All of this works for several selected houses at once, and the roof
changes from near and from far away.

To make a tile texture line up with the modelled rows of tiles, draw 6 rows in it and leave Metres Per Repeat at 2.

If many houses share your own roof, duplicate one of the `Roof_` materials in `Materials`, change its Base Map, and use
that as the Roof Material. That is faster to draw than a Roof Texture on each house.

## Change the walls

This works like the roof. Select the house and look under **House Model ▸ Walls**:

- The buttons at the top say which walls you are changing: **Walls** (outside), **Ground Floor** (when it is made of
  something else than the storeys above it), **Inside** (the rooms). A few houses have more, such as `Tower` or
  `First House`.
- Click one of the 66 ready-made walls (plaster in many colours, bricks, stone blocks, rubble, boards, shingles ...).
- Or drag your own material into **Wall Material**, or drop it onto a wall in the Scene view.
- Or drag a picture into **Wall Texture**. **Metres Per Repeat** sets how large it is.
- Tick **Tint Walls** and choose a colour.

**Walls As They Were Made** brings the first walls back. (A house with several kinds of walls has two buttons: one for the
walls you are looking at, and **All Walls As Made**.) This also works for several selected houses at once, and from near
and far away. Timbers, corner stones, window frames and doors keep their own colours.

## Remove, move or add the things around a house

Barrels, benches, lanterns, signs, flower boxes, washing lines and so on are objects of their own, under `Decor` in the
house. Some ways to take one away:

- Click it in the Scene view and press **Delete**.
- Or open the house in the Hierarchy, open `Decor`, select the object there and delete it.
- Or select the house and look under **House Model ▸ Decorations ▸ One by one**. Every object has a tick to show or hide
  it, a **Select** button and a **Delete** button.

The **Decorations** tick above that list switches all of them at once.

You can also move, turn and copy them (Ctrl+D) like any other object. Whatever you put under `Decor` yourself is listed
as well.

This changes only the house you have placed. Ctrl+Z brings a deleted object back; later you can select the house and
choose **Overrides**, click the removed object and choose **Revert**. To change every house of that kind, open its prefab
first (double-click it in `Prefabs`) and delete the object there.

What belongs to the walls and the roof is part of the house and cannot be removed: chimneys, stairs, balconies, shop
fronts, patches on a roof.

## Doors and windows

The same Inspector lists every door and window with two ticks:

- **Works**: players can open and close it. Without the tick it stays the way it stands, and no prompt is shown.
- **Open**: whether it stands open at the start.

The ✓ and – buttons above the ticks set all of them at once.

Doors are the game's normal `DoorController`. Windows work the same way; those upstairs can only be reached from inside.
The stable's stall doors are in two halves: the lower one is a door, the upper one is listed with the windows. So are the
big shutters before the stage of the puppet theatre `MH125`: they are closed at first, and players can open them.

## Colliders

Every house already has them: walls, floors, roof, stairs, fireplaces and the larger things standing around. Stairs are
smooth ramps for the player to walk on. Each door and window has its own collider that moves with it, so a closed one
blocks the way and an open one does not.

For a NavMesh, let the surface use **Physics Colliders**. A closed door blocks the path, so put a **NavMesh Modifier** on
the house's `Doors` object and set it to remove the object from the build.

## Rent out a house, a room or an inn

This uses the game's own Housing system. Put the house where it belongs in the scene, select it, and press
**House Model ▸ Renting ▸ Rent Out**. That one click makes everything a tenant needs:

- the property (or the inn) with its name, its land and the exact shape of the house;
- a lock on every door that needs one. The windows obey the same tenant;
- the beds and chests of the house, ready to use, and a new bed and chest where a home had none;
- a garden the tenant can sow, water and harvest.

You can choose first:

| Setting | What it does |
| --- | --- |
| **What To Let** | **The whole house**: one tenant has all of it. |
| | **Each of its homes by itself**: for the rows of houses. Every home gets its own tenant, door, land and garden. |
| | **Rooms by the night (an inn)**: tick the rooms to let. Each has its own lock, bed and chest. An innkeeper is made too, and the rest of the house stays open to everyone. 49 houses have such rooms. |
| **Garden** | Behind the house, left of it, right of it, or none. |
| **Garden Size** | In metres. The garden gets smaller where there is less room. |
| **Bed And Chest** | Puts a bed and a chest into homes that have none. |
| **District** | Only shown when your Housing Settings have more than one. |

If you choose nothing, every house is let the way that suits it: inns by the night, rows home by home, all others as a
whole. Houses people live in get a garden at the back. The table at the end shows it for each house.

`MH120` and `MH121` have homes above one another. The game's Housing system cannot let those as separate houses, so they
are let like the rooms of an inn.

**Players rent a house from a Realtor and a room from the Innkeeper.** One Realtor is enough for all houses. While there is
none, the same place in the Inspector shows a **Create Realtor** button. Realtor and Innkeeper are plain capsules at first:
replace the `Body` object inside them with your own character.

Afterwards you find this in the same place:

- **Select** opens the property or the inn itself, to change its name, rent, quality or land.
- **Fit Land Again**: press it after you moved the house or built something beside it. The land ends half way to the
  neighbours, and the garden is laid out again.
- **Give It Ids Of Its Own** appears when you duplicate a rented house (Ctrl+D). Press it, or one tenant would get both.
- **Stop Renting Out** takes everything away again. The house stays.

It works for many houses at once: select them all, or choose **Tools ▸ Medieval Houses ▸ Rent Out Selected Houses**.
Everything can be undone with Ctrl+Z.

Good to know:

- Put the houses you rent out in the city scene. The other scenes of the hub world are made again every cycle.
- A house nobody has rented is open, so that players can look at it first (**Vacant Doors Open** in the Housing Settings).
  Free inn rooms stay locked.
- `_Closed` houses cannot be rented out, because nobody can get in.
- Rents, districts and letting friends in are explained in the game's own guide, `Documentation/Housing`.

## Multiplayer

- **Rented houses:** the doors work for everybody by themselves, as long as the "Network World" object has **NetHousing**
  on it. For a garden, also press **Make Garden Networked** under **House Model ▸ Renting**; without it only the host can
  work the soil.
- **Windows, and the doors of houses that are not rented out:** select the house's prefab in the Project window and choose
  **Tools ▸ SimpleMovements ▸ Network ▸ Make Selected Prefab Networked ▸ Interactable**. Then everybody sees the same
  doors and windows open.

## Other changes

- **Streets:** `MH34` has no windows in its side walls, so several can stand wall to wall. `MH85`, `MH86` and `MH110` are
  rows of slim houses already. `MH36`, `MH43`, `MH77`, `MH90` and `MH104` are made for street corners. A lane fits
  through the archway of `MH40` and under the bridge of `MH48`. People can walk through the market hall `MH65`.
- **Sails and water wheel:** they turn while the game runs. The **Moving Parts** tick stops them. How fast they turn is
  set on the `Sails` or `Water Wheel` object itself, under **Turning Part**.
- **Other colours:** every colour is a material in `Materials`. Changing one changes all houses that use it. Some spare
  ones are included, such as `Plaster_Lilac`, `Plaster_Brown`, `Paint_Black` and `Paint_Yellow`.
- **From a script:**

```csharp
HouseModel house = GetComponent<HouseModel>();
house.RoofMaterial = myMaterial;   // null = the roof it was made with
house.RoofTexture = myTexture;     // null = the material's own
house.RoofTint = Color.red;        // null = the material's own
house.WallMaterial = myMaterial;   // the walls outside; null = the ones it was made with
house.WallTexture = myTexture;     // null = the material's own
house.WallTint = Color.yellow;     // null = the material's own
house.Wall("Ground Floor").Material = myMaterial;  // any of house.Walls by its name
house.ResetWalls();                // all walls as they were made (ResetRoof() for the roof)
house.SetDoorsWork(false);
house.SetWindowsWork(true);
house.SetMoving(false);            // a mill's sails or water wheel stand still

// In an editor script: rent out many houses at once, and take it back.
HouseRentingSetup.RentOut(houses, new HouseRentingSetup.Options { garden = HouseRenting.GardenSide.Behind });
HouseRentingSetup.TakeAway(houses.Select(HouseRentingSetup.RentingOf));
```

## If something looks wrong

- **The houses are pink:** choose **Tools ▸ Medieval Houses ▸ Match Materials To The Render Pipeline**. (The materials are
  made for URP; the Built-in pipeline works too.)
- **A part of a house is missing:** choose **Tools ▸ Medieval Houses ▸ Repair Missing Meshes**.

## The houses

Size is width × depth × height in metres, without the decorations. Triangles are for the version you can enter, seen from
near / a middle distance / far away; the model switches by itself. **Rent as** is what **Rent Out** does if you choose
nothing, then what else is possible.

| Prefab | What it is | Floors | Size (m) | Doors | Windows | Rent as | Triangles |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `MH01_ThatchedCottage` | Thatched cottage | 1 | 8.5 × 7.0 × 7.7 | 1 | 5 | whole | 18k / 5.1k / 0.6k |
| `MH02_StoneCottage` | Stone cottage with a loft | 2 | 10.5 × 7.8 × 9.6 | 1 | 10 | whole | 24k / 7.5k / 1.1k |
| `MH03_Farmhouse` | L-shaped farmhouse with a porch | 2 | 11.2 × 11.3 × 10.6 | 3 | 18 | whole / 1 room | 39k / 12k / 1.3k |
| `MH04_Barn` | Barn with a hayloft | 2 | 9.9 × 15.3 × 9.2 | 2 | 12 | whole | 26k / 9.2k / 0.4k |
| `MH05_Townhouse` | Narrow townhouse, half-timbered | 3 | 6.1 × 11.1 × 13.8 | 2 | 13 | whole | 26k / 8.4k / 1.1k |
| `MH06_MerchantHouse` | Merchant's house over an arcade | 2 | 10.2 × 9.9 × 12.1 | 3 | 20 | whole / 1 room | 37k / 10k / 1.4k |
| `MH07_TurretHouse` | House with a corner turret | 2 | 10.5 × 10.4 × 13.2 | 3 | 13 | whole / 1 room | 42k / 14k / 1.4k |
| `MH08_Tavern` | Tavern and inn with guest rooms | 2 | 16.4 × 11.8 × 12.4 | 10 | 21 | 4 rooms / whole | 57k / 17k / 1.5k |
| `MH09_Blacksmith` | Blacksmith with an open forge | 2 | 12.0 × 7.5 × 8.8 | 2 | 11 | whole | 25k / 8.5k / 0.8k |
| `MH10_Manor` | Stone manor | 2 | 16.2 × 14.8 × 14.2 | 9 | 25 | whole / 4 rooms | 62k / 21k / 2.0k |
| `MH11_TowerHouse` | Fortified tower house, roof terrace | 3 | 9.2 × 9.2 × 15.9 | 2 | 19 | whole | 47k / 18k / 1.6k |
| `MH12_Longhouse` | Nordic longhouse | 1 | 9.8 × 18.6 × 10.7 | 2 | 10 | whole | 34k / 13k / 1.0k |
| `MH13_ElvenHouse` | Elven house with a stair tower | 2 | 12.5 × 14.0 × 15.9 | 3 | 18 | whole | 45k / 19k / 1.7k |
| `MH14_WizardTower` | Wizard's tower | 3 | 10.4 × 10.4 × 19.0 | 2 | 18 | whole | 55k / 20k / 1.5k |
| `MH15_Burrow` | Halfling burrow under a turf roof | 1 | 17.2 × 12.1 × 5.1 | 2 | 4 | whole / 1 room | 21k / 7.0k / 0.8k |
| `MH16_Villa` | Southern villa with a lookout | 2 | 13.5 × 11.2 × 11.3 | 5 | 21 | whole / 1 room | 62k / 17k / 1.9k |
| `MH17_Windmill` | Windmill, its sails turn | 3 | 9.6 × 9.6 × 14.8 | 2 | 10 | whole | 43k / 12k / 1.4k |
| `MH18_Watermill` | Watermill, its wheel turns | 2 | 10.9 × 13.9 × 10.4 | 3 | 13 | whole / 1 room | 40k / 13k / 1.8k |
| `MH19_Chapel` | Chapel with a bell tower | 1 | 8.4 × 16.8 × 20.1 | 1 | 13 | whole | 57k / 18k / 2.2k |
| `MH20_TownHall` | Town hall with a clock tower | 2 | 15.1 × 11.0 × 18.0 | 3 | 24 | whole | 68k / 22k / 2.0k |
| `MH21_Stable` | Stable with stalls and a hayloft | 2 | 15.6 × 9.2 × 7.7 | 6 | 15 | whole | 31k / 10k / 0.7k |
| `MH22_LogCabin` | Log cabin | 2 | 9.1 × 9.9 × 7.2 | 1 | 9 | whole | 24k / 7.7k / 1.1k |
| `MH23_TreeHouse` | Tree house with a winding stair | 1 | 11.1 × 11.6 × 15.2 | 1 | 7 | whole | 36k / 12k / 2.1k |
| `MH24_MushroomHouse` | Mushroom house | 2 | 13.1 × 8.8 × 7.9 | 2 | 7 | whole | 37k / 12k / 1.9k |
| `MH25_DwarfHall` | Dwarf hall of cut stone | 1 | 12.7 × 10.9 × 9.0 | 2 | 9 | whole | 24k / 8.8k / 1.5k |
| `MH26_FisherHut` | Fisher's hut on stilts, with a jetty | 1 | 8.5 × 13.3 × 7.3 | 1 | 5 | whole | 24k / 8.1k / 0.8k |
| `MH27_Lighthouse` | Lighthouse with the keeper's house | 4 | 12.9 × 8.7 × 18.2 | 2 | 16 | whole | 45k / 15k / 3.1k |
| `MH28_Gatehouse` | Castle gatehouse with two towers | 3 | 16.5 × 6.7 × 16.2 | 5 | 21 | whole | 51k / 19k / 2.5k |
| `MH29_RowHouses` | Three town houses in a row | 2 | 13.4 × 9.7 × 10.5 | 6 | 24 | 3 homes / whole | 63k / 20k / 1.8k |
| `MH30_EasternHouse` | Eastern house with a walk round it | 2 | 10.9 × 9.7 × 9.6 | 2 | 15 | whole | 43k / 12k / 1.5k |
| `MH31_DesertHouse` | Desert house, dome and roof terrace | 2 | 10.5 × 8.3 × 9.6 | 3 | 12 | whole / 1 room | 35k / 15k / 1.7k |
| `MH32_WitchHut` | Witch's hut with a crooked roof | 2 | 7.6 × 6.5 × 11.4 | 1 | 7 | whole | 28k / 10k / 1.2k |
| `MH33_JettiedHouse` | Tall town house, every floor juts out further | 4 | 7.5 × 11.5 × 17.5 | 4 | 30 | whole / 2 rooms | 52k / 13k / 1.1k |
| `MH34_CanalHouse` | Canal house with a hoist | 3 | 5.6 × 14.0 × 15.8 | 3 | 14 | whole / 1 room | 40k / 13k / 1.5k |
| `MH35_Bakery` | Bakery with a big oven | 2 | 10.9 × 8.9 × 11.3 | 3 | 18 | whole / 1 room | 39k / 12k / 1.3k |
| `MH36_CornerHouse` | Corner house with a round bay and spire | 3 | 10.6 × 10.2 × 15.9 | 3 | 34 | whole / 1 room | 65k / 20k / 1.5k |
| `MH37_HanseHouse` | Brick merchant house with a stepped gable | 3 | 8.6 × 12.9 × 16.9 | 3 | 26 | whole / 1 room | 58k / 21k / 1.4k |
| `MH38_OrielHouse` | Stone house with pointed windows and an oriel | 3 | 8.5 × 11.2 × 17.2 | 3 | 29 | whole / 1 room | 63k / 21k / 1.4k |
| `MH39_Apothecary` | Apothecary with a roof garden | 3 | 9.7 × 10.5 × 13.4 | 4 | 30 | whole / 1 room | 59k / 16k / 1.4k |
| `MH40_ArchwayHouse` | House over an archway you can walk through | 3 | 11.8 × 9.1 × 15.3 | 4 | 27 | whole / 2 rooms | 59k / 16k / 1.4k |
| `MH41_TwinGables` | Double house, two front gables | 2 | 10.9 × 10.8 × 10.8 | 4 | 20 | 2 homes / whole | 48k / 15k / 1.1k |
| `MH42_MansardHouse` | Town house with a mansard roof and balcony | 2 | 11.6 × 11.4 × 13.2 | 7 | 23 | whole / 2 rooms | 68k / 26k / 1.7k |
| `MH43_WedgeHouse` | Wedge-shaped house for a fork in the road | 3 | 10.9 × 12.7 × 13.7 | 4 | 29 | whole / 1 room | 67k / 25k / 1.2k |
| `MH44_GalleryHouse` | Two shops with two homes over them, outside stairs | 2 | 12.8 × 8.4 × 9.8 | 6 | 14 | 2 homes / whole / 2 rooms | 41k / 12k / 1.4k |
| `MH45_GuildHouse` | Guild house with a golden gable | 3 | 8.2 × 12.1 × 17.8 | 3 | 22 | whole / 1 room | 54k / 20k / 2.0k |
| `MH46_CourtyardHouse` | House with a walled courtyard and gate | 2 | 11.4 × 10.9 × 9.3 | 2 | 22 | whole | 47k / 14k / 1.4k |
| `MH47_LoggiaHouse` | Town palace with an open loggia | 3 | 11.0 × 10.5 × 13.4 | 6 | 24 | whole | 70k / 22k / 1.7k |
| `MH48_BridgeHouses` | Two houses joined by a covered bridge | 3 | 16.0 × 9.7 × 13.1 | 4 | 40 | whole | 75k / 21k / 1.4k |
| `MH49_ButcherShop` | Butcher's shop | 2 | 7.5 × 10.2 × 11.3 | 3 | 15 | whole / 1 room | 36k / 8.9k / 1.2k |
| `MH50_TailorShop` | Tailor's house with two bays | 2 | 9.6 × 9.4 × 11.5 | 3 | 24 | whole / 1 room | 48k / 13k / 1.4k |
| `MH51_Bookshop` | Bookshop with a gambrel gable | 3 | 6.5 × 10.5 × 13.6 | 4 | 20 | whole / 1 room | 55k / 14k / 1.2k |
| `MH52_Clockmaker` | Clockmaker's house with a big clock | 2 | 7.6 × 9.3 × 14.7 | 3 | 14 | whole / 1 room | 35k / 9.1k / 0.9k |
| `MH53_FlowerShop` | Flower shop with a gallery | 2 | 8.4 × 10.4 × 10.9 | 4 | 15 | whole / 1 room | 61k / 14k / 1.2k |
| `MH54_Fishmonger` | Fishmonger's with an open counter | 2 | 9.2 × 10.5 × 9.8 | 5 | 14 | whole / 1 room | 38k / 10k / 0.9k |
| `MH55_Bank` | Bank with a columned porch and a strongroom | 2 | 11.2 × 13.7 × 10.7 | 4 | 14 | whole / 1 room | 54k / 17k / 1.0k |
| `MH56_Physician` | Physician's house | 2 | 8.0 × 10.2 × 10.4 | 4 | 15 | whole / 1 room | 53k / 13k / 0.9k |
| `MH57_School` | School with a bell, two classrooms | 2 | 13.4 × 9.5 × 13.5 | 6 | 27 | whole / 1 room | 71k / 23k / 1.3k |
| `MH58_Theatre` | Theatre with a stage and a gallery | 2 | 11.8 × 18.2 × 14.3 | 4 | 11 | whole | 52k / 20k / 1.7k |
| `MH59_Bathhouse` | Bathhouse with a dome | 1 | 13.2 × 11.4 × 9.4 | 2 | 9 | whole | 64k / 28k / 2.2k |
| `MH60_Brewery` | Brewery with a kiln | 2 | 15.4 × 12.8 × 11.7 | 3 | 21 | whole | 64k / 22k / 1.6k |
| `MH61_WeaverHouse` | Weaver's house with a covered outside stair | 2 | 11.1 × 9.1 × 10.2 | 4 | 19 | whole / 1 room | 40k / 11k / 1.2k |
| `MH62_NarrowHouse` | Narrow house | 4 | 5.0 × 9.2 × 15.5 | 2 | 22 | whole | 37k / 10k / 1.1k |
| `MH63_PaintedRow` | Four painted houses in a row | 2 | 17.4 × 9.5 × 10.7 | 8 | 30 | 4 homes / whole | 92k / 30k / 2.4k |
| `MH64_Almshouses` | Almshouses: five small homes under one roof | 1 | 19.6 × 7.3 × 9.3 | 10 | 12 | 5 homes / whole | 64k / 22k / 1.3k |
| `MH65_MarketHall` | Market hall on posts, a hall above the stalls | 2 | 12.2 × 9.0 × 14.8 | 1 | 13 | whole | 49k / 11k / 1.5k |
| `MH66_TownMansion` | Town mansion with a court and fountain | 2 | 16.2 × 11.7 × 10.1 | 6 | 36 | whole / 2 rooms | 76k / 20k / 2.2k |
| `MH67_GambrelHouse` | Boarded house with a gambrel roof | 2 | 10.6 × 10.1 × 9.5 | 4 | 14 | whole / 1 room | 36k / 11k / 1.1k |
| `MH68_TerraceHouse` | Southern house with a roof terrace | 3 | 8.8 × 9.9 × 9.4 | 5 | 15 | whole / 1 room | 50k / 16k / 1.2k |
| `MH69_SaltboxHouse` | Shingled house with a long back roof | 2 | 10.3 × 9.8 × 9.5 | 3 | 19 | whole | 35k / 11k / 0.7k |
| `MH70_BelvedereHouse` | House with a columned porch and a belvedere | 2 | 10.6 × 12.1 × 13.2 | 4 | 21 | whole / 1 room | 52k / 21k / 1.5k |
| `MH71_CrossGableHouse` | Half-timbered house with a cross gable | 2 | 12.2 × 10.3 × 12.0 | 5 | 17 | whole / 1 room | 55k / 15k / 1.2k |
| `MH72_StairTowerHouse` | White house with an eight-sided stair tower | 2 | 10.2 × 12.0 × 14.5 | 3 | 23 | whole / 1 room | 56k / 18k / 1.8k |
| `MH73_PatricianHouse` | Patrician house with battlements and corner turrets | 3 | 9.7 × 10.7 × 15.9 | 3 | 22 | whole / 1 room | 69k / 26k / 2.4k |
| `MH74_TowerShop` | Tall town tower with a shop at its foot | 5 | 9.9 × 8.5 × 17.2 | 4 | 29 | whole | 74k / 22k / 0.4k |
| `MH75_GardenHouse` | Thatched house in its garden | 2 | 11.3 × 9.1 × 9.8 | 3 | 13 | whole / 1 room | 43k / 13k / 1.2k |
| `MH76_Warehouse` | Timber-framed brick warehouse with a hoist | 4 | 9.5 × 14.8 × 15.8 | 2 | 35 | whole | 67k / 19k / 1.3k |
| `MH77_RoundCornerHouse` | Corner house with a round corner and balcony | 3 | 10.5 × 10.9 × 15.0 | 4 | 32 | whole | 62k / 24k / 1.3k |
| `MH78_TownInn` | Inn with two gables and a gallery | 2 | 16.0 × 11.7 × 10.7 | 7 | 32 | 2 rooms / whole | 91k / 24k / 1.6k |
| `MH79_OverhangHouse` | House that grows wider with every storey | 3 | 9.7 × 9.7 × 15.7 | 2 | 28 | whole | 59k / 16k / 1.3k |
| `MH80_PainterHouse` | Painter's house with a tall studio window | 2 | 10.7 × 8.7 × 9.5 | 3 | 17 | whole | 32k / 11k / 0.9k |
| `MH81_SlimStepHouse` | Slim brick house with stepped gables | 4 | 4.1 × 9.9 × 16.0 | 2 | 17 | whole | 43k / 15k / 0.9k |
| `MH82_SlimTimberHouse` | Slim timber-framed house that leans over the street | 4 | 4.6 × 10.1 × 15.8 | 2 | 20 | whole | 40k / 10k / 1.1k |
| `MH83_SlimTowerHouse` | Slim tower house with four corner turrets | 5 | 6.0 × 8.5 × 19.5 | 2 | 24 | whole | 61k / 21k / 2.1k |
| `MH84_SlimGothicHouse` | Slim stone house with pointed windows | 3 | 5.5 × 9.9 × 15.5 | 2 | 13 | whole | 45k / 14k / 0.4k |
| `MH85_SlimPair` | Two slim houses side by side | 4 | 7.7 × 9.5 × 15.2 | 4 | 29 | 2 homes / whole | 51k / 14k / 1.1k |
| `MH86_SlimTrio` | Three slim houses in a row, each with another gable | 4 | 11.3 × 9.8 × 15.2 | 6 | 36 | 3 homes / whole | 82k / 23k / 2.0k |
| `MH87_SlimBayHouse` | Slim boarded house with stacked bay windows | 3 | 5.0 × 9.5 × 13.2 | 2 | 20 | whole | 30k / 8.6k / 0.9k |
| `MH88_SlimShop` | Slim shop with a curved gable | 3 | 4.3 × 9.9 × 12.9 | 2 | 14 | whole | 46k / 14k / 1.5k |
| `MH89_SlimmestHouse` | The slimmest house in town, under a single slope | 3 | 3.8 × 11.1 × 11.7 | 2 | 13 | whole | 25k / 6.8k / 0.8k |
| `MH90_SlimCornerHouse` | Slim corner house with a hanging turret | 3 | 5.6 × 9.6 × 13.1 | 2 | 15 | whole | 36k / 11k / 1.5k |
| `MH91_TwistedHouse` | Twisted house, every storey turned a little further | 4 | 10.0 × 10.0 × 18.5 | 2 | 34 | whole | 54k / 15k / 1.2k |
| `MH92_LeaningHouse` | Tall house that leans to one side | 4 | 7.4 × 7.8 × 16.3 | 2 | 30 | whole | 49k / 13k / 1.2k |
| `MH93_Crescent` | Four houses in a curved row | 2 | 25.2 × 10.6 × 10.7 | 8 | 36 | 4 homes / whole | 89k / 26k / 0.9k |
| `MH94_OneLegHouse` | House on one stone leg | 2 | 8.4 × 8.4 × 11.8 | 1 | 11 | whole | 27k / 7.3k / 1.0k |
| `MH95_TentHouse` | House that is nearly all roof | 2 | 9.1 × 11.2 × 9.1 | 3 | 6 | whole | 30k / 9.0k / 0.9k |
| `MH96_CloverHouse` | Three round rooms about a hall, like a clover leaf | 1 | 11.5 × 9.5 × 9.4 | 1 | 11 | whole | 34k / 10k / 1.8k |
| `MH97_RockHouse` | Small house on a rock, with stairs winding up | 1 | 12.5 × 11.7 × 10.5 | 1 | 6 | whole | 25k / 6.8k / 1.2k |
| `MH98_ConeHouse` | White house under four stone cones | 1 | 9.8 × 8.3 × 8.2 | 3 | 8 | whole / 1 room | 34k / 10k / 1.3k |
| `MH99_StaveHouse` | Dark boarded hall, roof above roof, dragon heads | 2 | 9.2 × 11.8 × 16.1 | 2 | 20 | whole | 35k / 13k / 1.2k |
| `MH100_ThreeGables` | Broad town house with three gables | 2 | 12.3 × 8.8 × 11.1 | 4 | 24 | whole / 1 room | 57k / 18k / 1.3k |
| `MH101_WatchHouse` | House of the town watch with a cell | 2 | 9.3 × 8.5 × 12.6 | 3 | 12 | whole | 38k / 12k / 0.9k |
| `MH102_ShopWithFlat` | Shop with a flat above, stairs outside | 2 | 8.6 × 9.1 × 10.8 | 4 | 13 | whole / 1 room | 33k / 9.2k / 1.1k |
| `MH103_PotterHouse` | Potter's house with a bottle kiln | 1 | 12.4 × 8.1 × 7.3 | 3 | 6 | whole | 26k / 7.9k / 1.1k |
| `MH104_CornerPorchHouse` | Town house round a corner, with a covered walk | 2 | 11.3 × 11.3 × 10.0 | 3 | 21 | whole / 1 room | 51k / 14k / 1.4k |
| `MH105_SaggingHouse` | Old half-timbered house with a sagging roof, propped up | 2 | 9.2 × 8.5 × 11.5 | 3 | 15 | whole / 1 room | 39k / 12k / 1.2k |
| `MH106_SlimWornHouse` | Slim worn house of old boards | 3 | 4.7 × 9.4 × 12.7 | 2 | 13 | whole | 26k / 7.0k / 0.8k |
| `MH107_BoardedShop` | Closed corner shop with boarded windows | 2 | 8.8 × 8.6 × 10.4 | 2 | 11 | whole | 29k / 8.1k / 1.1k |
| `MH108_RuinedManor` | Old manor, one half of it in ruins | 2 | 13.6 × 8.9 × 11.1 | 4 | 12 | whole | 43k / 15k / 2.4k |
| `MH109_RundownInn` | Run-down inn with rooms to let | 2 | 12.2 × 9.2 × 11.6 | 5 | 16 | 3 rooms / whole | 43k / 11k / 1.3k |
| `MH110_WornRow` | Three worn houses in a row | 2 | 13.1 × 8.9 × 11.5 | 6 | 15 | 3 homes / whole | 44k / 12k / 1.1k |
| `MH111_RuinHome` | Ruin with a hut built into it | 1 | 8.1 × 6.9 × 3.9 | 1 | 2 | whole | 12k / 7.4k / 1.8k |
| `MH112_MudHut` | Hut of wattle and mud | 1 | 7.2 × 5.9 × 5.5 | 1 | 3 | whole | 12k / 3.3k / 0.3k |
| `MH113_PoorCottage` | Small stone cottage with a sagging thatched roof | 1 | 10.5 × 6.3 × 7.3 | 3 | 4 | whole / 1 room | 15k / 4.7k / 0.5k |
| `MH114_PoorRow` | Four one-room homes in a row | 1 | 16.6 × 6.3 × 4.6 | 4 | 8 | 4 homes / whole | 29k / 7.8k / 0.5k |
| `MH115_BoatHouse` | House under an upturned boat | 1 | 10.2 × 5.3 × 4.6 | 1 | 6 | whole | 14k / 3.9k / 0.9k |
| `MH116_WagonHome` | Old wagon made into a home | 1 | 3.6 × 10.0 × 4.1 | 1 | 5 | whole | 16k / 4.9k / 0.9k |
| `MH117_BoardShack` | Shack of old boards | 1 | 5.6 × 5.9 × 3.7 | 1 | 3 | whole | 11k / 3.7k / 0.5k |
| `MH118_TwoShacks` | Two shacks leaning on each other | 1 | 9.6 × 5.5 × 4.0 | 2 | 6 | 2 homes / whole | 16k / 5.4k / 0.6k |
| `MH119_StiltShack` | Shack on stilts | 1 | 6.3 × 8.9 × 6.0 | 1 | 4 | whole | 14k / 4.5k / 0.6k |
| `MH120_StackedShacks` | Three shacks stacked on one another, outside stairs | 3 | 7.9 × 7.6 × 8.8 | 3 | 11 | 3 rooms / whole | 24k / 7.3k / 1.1k |
| `MH121_Tenement` | Tenement with eight small homes on galleries | 4 | 12.5 × 7.5 × 14.7 | 8 | 18 | 8 rooms / whole | 56k / 17k / 1.6k |
| `MH122_SlumYard` | Three shacks round a yard | 1 | 14.1 × 8.9 × 3.6 | 3 | 8 | 3 homes / whole | 26k / 9.2k / 0.7k |
| `MH123_WallShacks` | Three shacks leaning on an old town wall | 1 | 14.0 × 5.8 × 5.5 | 3 | 5 | 3 homes / whole | 21k / 8.5k / 1.2k |
| `MH124_Playhouse` | Round open-air playhouse with a gallery and a stage | 2 | 17.4 × 18.7 × 7.6 | 4 | 18 | whole | 50k / 18k / 1.7k |
| `MH125_PuppetTheatre` | Puppet theatre with a stage to the street | 2 | 7.1 × 8.6 × 10.5 | 2 | 9 | whole | 24k / 7.2k / 0.8k |
| `MH126_MusicHall` | Music hall with a barrel roof and a stage | 1 | 10.9 × 17.8 × 9.5 | 3 | 12 | whole | 44k / 16k / 1.3k |

Everything here was made from scratch for this pack: it contains no models or textures from anyone else.
