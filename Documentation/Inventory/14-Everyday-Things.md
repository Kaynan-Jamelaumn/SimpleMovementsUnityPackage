# 14 — Everyday Things

Bread, bottles, candlesticks, coins, herbs: what lies about in the world can be taken along, one by one, as real items. Look at the mug on a table, press
Interact, and it is in the bag and gone from the table.

**Scripts:** `Inventory/Goods/` (the things, their items, their pictures), `CustomEditor/InventoryManager/EverydayThingsWindow.cs`,
`CustomEditor/DungeonEditor/LooseThingsEditor.cs`.

- [1. In the game](#1-in-the-game)
- [2. What things are: the window](#2-what-things-are-the-window)
- [3. Things on models of your own](#3-things-on-models-of-your-own)
- [4. The ids](#4-the-ids)
- [5. In code](#5-in-code)
- [6. Multiplayer and saves](#6-multiplayer-and-saves)
- [7. Troubleshooting](#7-troubleshooting)

---

## 1. In the game

| What | What happens |
|---|---|
| Looking at a thing | a line is drawn round it, and the prompt says what it is: *Take Bottle of Wine*, *Gather Nightcap* |
| Interact | it goes into the bag. With a free mouse pointer a click does it too; with a crosshair a click stays a blow |
| Things on top of each other | the upper one is taken first: the apple before the basket |
| Food and drink | eaten and drunk from the bag. Whoever empties a tankard keeps the tankard |
| Coins | go into the wallet at once |
| Herbs, mushrooms, berries, moss | ingredients for [Alchemy](../Alchemy/README.md), or something to eat. They can grow back |
| Sheets of paper, maps, notices | written sheets that can be read ([ReadableBooks](../../ReadableBooks/README.md)) |
| Bars, ore, cloth, hides, coal | materials for [Crafting](../Crafting/README.md) |
| No room in the bag | it stays where it is, and a message says so |

A closed jar or a corked bottle holds this or that: which one it is comes from the dungeon's seed, so all players of a session find the same, and the
prompt says it before one takes it.

What a dungeon has of it, and whether it can be taken there: [Dungeon 08](../Dungeon/08-Population.md#what-lies-about-can-be-taken). What grows in
caves and nowhere else: [Caves 03](../Caves/03-Resources-Mining-Crafting.md#7-plants-that-grow-in-caves-only).

## 2. What things are: the window

**Tools › SimpleMovements › Inventory › Everyday Things.** Everything is built in; you only change what you want otherwise. The first change makes the
project's own table (`Assets/Resources/SimpleMovements/Settings/GoodsTable.asset`) with just that in it. *As Built In* takes a change back.

| Page | What it is for |
|---|---|
| **Lying About** | everything that stands on the models of the game: a jar, a flask, a sword on a rack, a herb. *Players May Take It* switches it on and off; the list below says what it turns out to be, and how often |
| **The Items** | the everyday things as items: name, weight, worth, how many fit in a slot, what they still or heal, what they leave behind, your own model and picture |

- **Add An Item…** offers your project's items and everything the game makes: food, herbs, brews, fruit, raw materials, written sheets, coins. Items can
  also be dropped on the list.
- **Swords, axes, maces, spears, shields and helmets on racks and walls stay decoration** until you say which weapon or armor they are: free weapons change
  a game. Choose *Sword* and press *Use The … Of This Project*: your swords go into the list, the dearer the rarer.
- **New Thing…** and **New Item…** make things of your own: a snuffbox, rye bread. A new item needs a model and a picture.
- A sign beside a name means that something in it does not work: an item that is no more.

The built-in items: 93 of them, from a loaf of bread to a golden idol. Herbs, brews, seeds and materials come from their own systems.

## 3. Things on models of your own

Dungeons know what lies on the built-in models. For a model of yours there are two ways.

**Several things on one model** — a table with mugs and bread as objects of their own:

1. Add Component › SimpleMovements › **Loose Things** on the model.
2. Press **Find Them**: parts whose names say what they are (*SM_Bottle_01*, *Mug*, *Apple*) are listed. Drop others on the list and choose what they are.
3. For each: what it is, how many are taken at once, which part of the model disappears, and whether it *Grows* (then the prompt says *Gather*).
4. The model needs a collider to be aimed at.

In a dungeon's props browser *What Players Can Take › Find It* does all of this with a copy of your prefab.

**The model itself is the thing** — a lute, an apple: in the props browser, *What Players Can Take › The Prop Itself*, and which item it is. A small
prefab whose name says what it is (*Apple_02*) gets this by itself when you drop it on the list.

Outside of dungeons the component works by itself, in any scene and on any prefab.

### In the open world

Herbs, mushrooms, flowers and berry bushes for your biomes:

1. **Tools › SimpleMovements › Dungeon › Built-In Models…**, group *Plants* (or *Cave Plants*): choose what you like and press *Save As Prefab*. The prefabs have *Loose Things* on them.
2. On the prefab, set *Grows Back After* (900 seconds = a quarter of an hour).
3. In the inspector of the **TerrainGenerator**, add the prefab to the *Objects* of a biome ([Terrain 14](../Terrain/14-Object-Placement.md)): a small *Probability To Spawn* (0.1–0.5), and
   *Density Noise* if it is to grow in patches. The presets *Grass or Flowers* and *Mushroom (under trees)* set all of this.

What was gathered stays gone when its part of the world is unloaded and built again, until it has grown back; it is forgotten when the game is closed. Camps, carts and
market stalls with things on them work the same way; what does not grow stays gone.

| Setting | Meaning |
|---|---|
| Can Be Taken | off = only to be looked at |
| How Near | how close a player has to be to a thing (m) |
| It Says | the word in the prompt |
| Grows Back After | seconds until what grows is there again (0 = never). A dungeon says it for everything in it |
| Outline | a line round the thing that is looked at |
| Chosen | *By its place*: a jar somewhere else holds something else. *Others* chooses once and for all |
| When Something Is Taken | what moves then: a hidden door, a trap |

## 4. The ids

| Id | What |
|---|---|
| `bread`, `goods:bread` | an everyday item |
| `ingredient:nightcap` | an alchemy ingredient |
| `potion:healing_draught#0` | a brew and its tier (0 = the weakest) |
| `agri:produce/apple`, `agri:seed/…`, `agri:tool/…` | farming |
| `craftstock:Metal:Iron`, `craftstock:Fuel:coal` | materials |
| `tome:Dispatch` | a written sheet of this kind |
| `money:gold`, `money:silver`, `money:copper` | coins |

A thing (*Lying About*) has an id too: `jar`, `bottle`. Where something can be either, as `jar` can, the thing comes first; `goods:jar` is the clay jar itself.

## 5. In code

```csharp
ItemSO bread = Goods.Item("bread");            // any id of §4; null = there is no such item
Goods.Give(player, bread, 2);                  // into the bag; what does not fit lies at their feet (server or offline)
string name = Goods.NameOf("ingredient:nightcap");

LooseThings.AnyTaken += (things, i, taker) =>  // a player took something (offline and on the server)
{
    ItemSO item = things.ItemAt(i);            // null = coins
};

things.Setup(7, there: 0.5f, growsBack: 600f);    // what is in the jars, how much is there, seconds until it has grown again
things.Take(interactor, i);                    // a client asks the server
things.Restock();                              // everything is there again
```

A model in code says what can be taken from it while it is drawn (`PropDesign`): `d.Thing("bread", () => …)`, and `d.Thing(id, () => …, grows: true)` for what grows.

## 6. Multiplayer and saves

- The things have no assets. Their items are made from their ids on every machine (`IRuntimeItem`), so they need no entry in the item database and travel in
  saves, trades and chests like any other item.
- Every machine works out what is in the jars from the same number; nothing is sent for that. A client asks to take something; the server checks distance,
  health and whether it is still there, gives the item and tells everybody what is gone: a bit for each thing.
- In dungeons this goes through the run ([Networking 10](../Networking/10-Dungeons.md)), elsewhere through the player's `NetInteractor`.
- Caves remember between visits what was gathered ([Caves 05](../Caves/05-Entrances-Transitions-Persistence.md)); a dungeon is new each time.

## 7. Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| Nothing can be taken in a dungeon | *Things To Take* is off | Dungeon Studio › *Things* |
| A sword on a rack can't be taken | nobody has said which weapon it is | the window › *Sword* › *Use The … Of This Project* |
| "There is no item '…' for '…'" in the Console | an id in the table is unknown | the window: the thing with the sign |
| Things on my prefab can't be taken | no `LooseThings`, or no collider | [§3](#3-things-on-models-of-your-own) |
| It is taken, but still seen | its line does not say which part of the model disappears, or the mesh is one piece | make it an object of its own and drop it on the line |
| Too much to carry away, too much money | — | Dungeon Studio › *Things*: *How Much Is There*, *Coins*; its list says what everything is worth |
