# Agriculture 09: Working fields in the world

[← Agriculture](README.md)

**Scripts:** `Professions/Agriculture/Runtime/FieldWork.cs` (what the thing in hand and the hands do to the spot aimed at, and why
something cannot be done: pure C#), `FieldHands.cs` (aiming, input, requests, what is shown: one per game),
`SoilFieldHands.cs` (the field's target for the Player Interactor), `FieldMarkers.cs` (the rings on the ground),
`FieldEffects.cs` (soil, seeds, water, dust, leaves), `FieldSwing.cs` (the held item's swing), `FarmToolArt.cs` (the
models of the tools, instruments, cans, seed pouches, sacks and produce), `Professions/Agriculture/UI/FieldHandsHud.cs` (the hints,
the look card, the messages, the label box), `SoilFieldView.cs` (the field up close); tests
`Tests/Professions/Agriculture/FieldWorkTests.cs`.

A field can be worked in three ways, chosen for the whole game and, if you like, field by field:

| Controls | How a player works the soil |
|---|---|
| **Window** | Interact opens the field window and everything is done there ([chapter 01](01-Overview-and-Setup.md)) - as before. |
| **World** | In the world itself, like a farming game: aim at the soil or a plant, **Use** works it with the item in hand (a hoe tills, seeds are sown, a can pours), **Interact** works it with the hands (pick, cover, clear away, look). No window. |
| **Both** *(default)* | The world way, and **holding Interact** opens the field window: each player works the way they like. |

The rules are the same whichever way: the world way sends the very same requests the window does, the rules decide what
comes of them (on the server in a network session), and the player is still only told what is seen - never a cause, a
number or a remedy ([chapter 05](05-Knowledge-Instruments-and-Skills.md)).

## Setting it up

* **For the whole game:** the Agriculture Database ▸ *Settings* ▸ *Work* ▸ **Controls** (Window, World, Both) and
  **Window Hold Seconds** (Both: how long Interact is held to open the window; a shorter press uses the hands).
* **For one field:** the Soil Field ▸ *Weather, look, interaction, saving* ▸ **Controls**: *From Settings* (the default),
  *Window*, *World* or *Both*. The line under it says how the field is worked.
* Players need nothing new: the items they already carry (tools, seeds, materials, cans, instruments) are what they
  work with, held in the selected hotbar slot like any item. The Soil Field's **Starter kit** button (Play mode) gives the
  local player a set.

Changing the controls in Play mode takes effect within a second.

## How a player works

1. **Aim.** With a free mouse cursor the aim is under the cursor; with the cursor locked or a gamepad, it is the middle
   of the screen; with the camera looking past the soil (over the shoulder, on a gamepad), it is the spot just in front of
   the player. A **ring on the ground** shows where the work would go and how wide - **gold** when it can be done, **red**
   when it cannot (the hint says why: *Too far*, *Aim at a plant*, *No seeds left*, *It is empty*...). A **green** ring
   shows what the hands would work.
2. **Use** (the inventory's *Use Item* input: left mouse button, right trigger) works the spot with the item in hand.
   Some work is **held**: digging (as deep as it was held), pouring (as much as it was held) and spreading a material
   (one portion more for every moment held). Tilling, clearing stones and sowing **go on while held**: sweep along a row.
3. **Interact** works with the hands: the best fitting way first (pick the fruit aimed at, cover the seed, clear away a
   dead plant, harvest a ready crop, look).
4. **Next** (**R**, gamepad **d-pad right**; *Farm: next way to work*, rebindable in Key Bindings) goes through the other ways
   the item in hand - or, with nothing to use, the hands - can work the spot. The choice is remembered for that item.
5. **Look.** Aimed at a spot for a moment, the player looks at it by themselves: a card at the right of the screen says
   what is seen there (the soil, the plant, its fruit), refreshed while they keep looking. A reading from an instrument
   stays on the card; **Interact** then writes it down in the notebook.

Hints next to the aim say what each button would do - *LMB Till*, *R next: Clear stones (1/2)*, *E hold: field window*
- with a bar filling while something is held, and the interaction prompt names what the hands would do (*Pick Tomato*,
*Cover the seed*). What the work did is said above the hotbar.

## What the thing in hand does

| In hand | Use | Next |
|---|---|---|
| **Hoe** | Till (held: a row) | Clear stones |
| **Shovel** | on a plant: Lift it (roots and all); on the soil: Dig (hold) | Till, Clear stones |
| **Trowel** | Dig (hold) | Clear stones |
| **Dibber** | Dig (hold) - a narrow hole | - |
| **Pruning shears** | the usual cut for the plant (woody: thin the crown; soft: pinch out tips) | the other five cuts |
| **Sickle** | Cut it (grain, whole crops) | the six cuts |
| **Pollination brush** | Take pollen; once it carries pollen, Pollinate | the other one |
| **Tweezers** | Pick off pests | - |
| **Garden stakes** | Stake it (one stake from the stack) | - |
| **Seeds** | Sow (held: a row; at least 12 cm apart) | - |
| **Watering can, bucket, flask** | Pour (hold; the ring shows how far the water spreads) | - |
| **Compost, lime, fertilizer, mulch...** | on bare soil: Spread it (hold for more); at a plant: Put it around | the other one, Put it on one spot |
| **Treatment** (spray, fungicide, bait) | Treat it (the plant aimed at) | spreading it, when it also works on the soil |
| **Ladybirds** and other helpers | Let them go | - |
| **Instrument** | Measure the spot (then Interact: Write it down) | - |

Seeds, hoes, trowels and dibbers aim **past plants at the soil**; everything else aims at plants first.

## What the hands do

| Interact | When |
|---|---|
| **Write it down** | an instrument reading waits (two minutes) |
| **Pick** | the fruit, flower or head aimed at is ready to pick |
| **Cover the seed** / **Fill the hole** | an uncovered seed / an open hole at the spot |
| **Clear it away** | a dead plant |
| **Pull it up** / **Harvest it** | a root crop / a whole-plant crop that is ready (grain wants a sickle) |
| **Pick everything** | anything on the plant can be picked |
| **Pick off pests** | pests can be seen on it |
| **Look** / **Look closely** | always |
| *Next:* **Save seeds**, **Remove it** (throws it away), **Dig the seed out**, **Pick out stones**, **Mark it** (a box to write its label in), **Notebook** | |

In **Both**, a short press of Interact does what the hands would do and a long one opens the field window; in **World**,
the field window is never opened, but the **Notebook** (and skills) is one of the hands' ways.

## Seeing the field

Everything the rules know about the field that anyone could see is in the world:

* **The plants' stages:** a seed on the soil (or a patch of fresh earth over a covered one), a sprout with its first two
  leaves, a young plant, a grown one; buds in the flower's colour, then fruit that swells and colours from young to ripe,
  overripe and rotten; leaves that yellow as the plant ages; a dead plant brown and slumped.
* **How they are doing:** leaves pale, purple, yellow between the veins, scorched, burnt, frost-bitten or bleached by
  the sun; wilting plants droop; mildew and spots on the leaves; pests on the plant (aphids, caterpillars, beetles,
  slugs and snails on the ground) - what the hands can pick off.
* **The soil, up close:** worked soil in low rows, holes with the dug earth beside them, stones lying about, mulch straw,
  puddles where water stands, a heap of a material not yet worked in, the soil darker when wet and crusted when packed;
  **stakes** tied to the plants they hold up and **labels** on little sticks.

The details of the soil are drawn within the field's *Detail Distance*, around the camera, and rebuilt only when the
field changes or the camera moves on.

The held item swings (a hoe chops, a shovel digs, shears snip, a can tips while pouring) and the work throws up soil,
stones, seeds, water, dust, leaves, mist and pollen; a picked fruit flies to the hand. These are on the player's own
machine only and change nothing.

## Multiplayer

Nothing changes in how fields run in a network session ([chapter 07](07-Scripting-Editor-Multiplayer.md)): the world
way sends the same requests as the window to the server, which decides; a client waits for the answer before sending the
next. Each player sees the others' work as the field changes (the swings and bits of soil are local). A player works
only with their own hands: another player's character never works a field from someone else's machine.

## The items' models

Items made at runtime (seeds, produce, materials, tools, instruments, water containers) have proper models in the hand
and on the ground: a hoe, a shovel, a trowel, shears, a sickle, a brush, tweezers, a bundle of stakes, instruments (a
probe, a meter, a kit in its box, a handbook, a lens), a watering can, a bucket, a flask, a seed pouch with a band in the
plant's colour, a sack, a jar or a bottle in the material's colour, and the produce itself. **Agriculture ▸ Create
Items** saves them as prefabs with their meshes and materials (`Items/Agriculture/Models`, the parts in `Parts`) - give
items your own models there.

## Scripting

```csharp
// How this field is worked (its own choice, or the Agriculture settings).
FarmControls how = soilField.Controls;     // Window, World or Both
bool world = soilField.WorkedInWorld;       // World or Both
bool window = soilField.HasWindow;          // Window or Both
soilField.controls = FieldControls.World;   // this field only (FromSettings follows the settings)

// The rules of thumb (pure, no scene): what a thing in hand does to a spot and why not.
var held = HeldThing.Of(inventory.SelectedHotbarItem);
var ways = new List<FieldChoice>();
FieldWork.UseChoices(held, aim, ways);
string why = FieldWork.Blocked(ways[0], aim, held);       // null: it can be done
FarmRequest request = FieldWork.Request(ways[0], aim, 0f); // what is sent to SoilField.Perform
```

`FieldHands` (made by the first field worked in the world) does the aiming, the input and the requests for the local
player; replace its hints by listening to the same requests, or call `SoilField.Perform` with your own.

## Troubleshooting

| Problem | What to check |
|---|---|
| Use does nothing on the soil | The field's **Controls** are World or Both; the item is in the **selected hotbar slot**; no inventory or panel is open; the hint does not say *Too far*. |
| Use attacks or eats instead | The item is not one that works the soil (a weapon, food): use a tool, seeds, a material, a can or an instrument. |
| Interact opens the window instead of working | The field's controls are *Window*; in *Both*, let go of Interact sooner (or raise **Window Hold Seconds**). |
| R does nothing | There is only one way to work the spot with what is in hand; R is *Farm: next way to work* - rebind it in Key Bindings. |
| The rings are not where I look | With a locked cursor or a gamepad the aim is the middle of the screen; looking over the soil, it is the spot in front of the player. |
| No stones, rows or holes are drawn | They are drawn within the field's *Detail Distance* of the camera. |
