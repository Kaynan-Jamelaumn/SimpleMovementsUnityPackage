# Agriculture 08: Fruit trees and berry bushes in the world

[← Agriculture](README.md)

**Scripts:** `Professions/Agriculture/FruitTrees/Core/` (the rules, no MonoBehaviour: `FruitCrop` how a fruit grows, `FruitGrowth` how
it is at any time, `FruitBook` what players did and its save, `FruitMessage` the network's words, `FruitTreeSettings`),
`FruitTrees/Items/` (`FruitItems` the 22 fruit, `FruitItemSO` their item, `FruitIcon` their pictures), `FruitTrees/Runtime/`
(`FruitTree` the component, `FruitTreeDirector` which trees are looked after, `FruitTreeHands` aiming and picking),
`Networking/Runtime/Economy/NetInteractorFruit.cs` (multiplayer), `Professions/Agriculture/FruitTrees/Editor/FruitTreeEditors.cs` (menu and
inspectors), `Scenery/LowPolyTrees/` (the trees themselves, [their guide](../../Scenery/LowPolyTrees/README.md)); tests
`Tests/Professions/Agriculture/FruitTreeTests.cs`.

The 18 kinds of fruit trees and berry bushes of the Low Poly Trees bear fruit that **grow, ripen, are picked and grow
again**. Every spot on a tree has a life of its own: it flowers, sets a small green fruit that swells and takes on its colour,
hangs ripe for some days, and - if nobody comes - falls and rots in the grass (berries wither on the bush). What is picked
is a **real item**: it lies in the bag, is eaten, sold, cooked, dropped and picked up again.

## 1. Plant them

Nothing has to be set up. The prefabs in `Scenery/LowPolyTrees/Generated/` have everything on them:

| Set | Where | Looks like |
|---|---|---|
| Classic | `Generated/AppleTree_01.prefab` … | faceted trees lit like the rest of the scene, with comic fruit |
| Comic | `Generated/Comic/AppleTree_01 Comic.prefab` … | the same trees in a few flat tones with black ink lines |
| Anime | `Generated/Anime/AppleTree_01 Anime.prefab` … | the same trees in bright colours, teal shadows and fine lines |

* **By hand:** drag a prefab into the scene.
* **With the terrain:** drop prefabs on a biome in the Terrain Generator. Fruit trees and trees in the comic or anime look are
  planted as **prefabs** (*Drawn As*: painted trees have no fruit to pick and one look only), which cost more than painted
  trees: give them a modest chance, an orchard here and there, not a whole forest.
* **Your own trees:** make them with the Low Poly Tree Generator; its fruit trees grow at once. Trees that were in the
  project before get their growth from **Professions ▸ Agriculture ▸ Fruit Trees ▸ Let Selected Trees Bear Fruit** (select the
  prefabs or their folder).

A tree knows its fruit from its place in the world, so trees in one wood are not all ripe at once, and the same tree has the same
fruit for every player and after loading a save.

## 2. How a player picks

1. Walk up to a tree and look at a ripe fruit: a line is drawn round it and the prompt says **[E] Pick Red Apple**.
2. **Interact** picks it. Holding the key goes on, one spot after the other.
3. Ripe fruit that hang too high: the prompt says **Shake Apple Tree**. Hold Interact: some of them fall, and are picked up from the
   ground.
4. A tree without ripe fruit says when there will be some.

What goes into the bag has the fruit's **quality**: best when it is just ripe, a little less every hour once it is overripe or
lies on the ground. A full bag leaves the fruit where it is.

## 3. The fruit

| Item | From | Ripe again after | Hangs ripe for | Does |
|---|---|---|---|---|
| Red, Green, Golden Apple | Apple Tree (each tree one colour) | 3.4 days | 3.8 days | food, a little drink |
| Pear | Pear Tree | 3.4 | 3.6 | food, drink |
| Cherries | Cherry Tree | 2.7 | 3 | food, drink; 1 or 2 at a time |
| Plum | Plum Tree | 3 | 3.2 | food, drink |
| Peach | Peach Tree | 3.3 | 3 | food, drink |
| Orange | Orange Tree | 3.7 | 4.2 | drink, food |
| Lemon | Lemon Tree | 3.5 | 4 | drink, stamina |
| Coconut | Coconut Palm | 4.8 | 5 | food, much drink; heavy |
| Blueberries, Raspberries, Blackberries, Redcurrants | their bushes | 2–2.1 | 2.2–2.6 | food, drink; 1 or 2 handfuls |
| Moonfruit | Moonfruit Tree | 4.5 | 4 | mana, a calm mind |
| Emberfruit | Emberfruit Tree | 4.5 | 4 | stamina, warmth |
| Starfruit | Starfruit Tree | 3.9 | 3.6 | stamina |
| Amethyst, Ruby, Emerald Gemfruit | Gemfruit Tree (each tree one stone) | 5.7 | 5 | mana, health or stamina |
| Frostberries | Frostberry Bush | 2.6 | 2.8 | drink, cools |
| Glowberries | Glowberry Bush | 2.6 | 2.8 | food, a calm mind |

(Game days of the farm clock, at growth speed 1.) The items are in `Professions/Agriculture/FruitTrees/Fruit/`, each with its picture
(`Icons/`) and its model (`Models/`), which can be picked up from the ground like any item: drag a model into the scene and it
lies there to be found. Change names, prices, weights and effects on the items themselves. They are `ProduceFoodSO` food like a farm's
produce, so markets, merchants, kitchens and quests take them.

## 4. Settings

**Professions ▸ Agriculture ▸ Fruit Trees ▸ Settings** (`FruitTrees/Resources/SimpleMovements/Settings/FruitTreeSettings.asset`):

| Setting | Default | What it does |
|---|---|---|
| Growth Speed | 1 | how fast all fruit grow (the Agriculture Database's own Growth Speed counts, too) |
| Follow Seasons | off | **Off:** trees are green and bear all year, some fruit ripe at any time. **On:** they blossom in spring, bear in their season, turn in autumn and stand bare in winter, by the farm's calendar |
| Snow In Winter | on | with the seasons: snow on the trees in the middle of winter |
| Reach, Reach Height | 2.4 m, 2.6 m | how far away and how high a hand picks |
| Pick Every | 0.3 s | holding Interact goes on picking at this pace (0 = one press, one spot) |
| Experience | 0.3 | Botany for each piece |
| Can Be Shaken, Shake Hold, Shake Fruit, Shake Again | on, 0.6 s, 5, 1.5 s | shaking down what hangs too high |
| Full Detail Distance, Draw Distance | 22 m, 80 m | up to where the fruit are drawn finely, and at all |
| Save Trees | on | what was picked is saved with the world |
| Fruits | all 18 | for each fruit: how long each part of its life lasts, how many pieces a spot gives, its season, and its items |

One tree can differ: its **Fruit Tree** component has a growth speed of its own, *A Life Of Its Own* (its own times and season),
a number that shifts which fruit are ripe first, *Can Be Picked*, and an *On Picked* event. In Play mode its inspector shows how its
fruit are and has buttons for *6 Hours Later*, *A Day Later* and *Untouched Again*.

## 5. Seasons

With **Follow Seasons** a tree changes its leaves by itself: blossom, green, autumn, bare, snow (each is in the prefab). Cherries and
raspberries come in early summer, peaches, plums and blueberries in summer, apples and pears in autumn, oranges in winter; lemons and
coconuts bear all year. Berry bushes bear again after picking as long as the new berries would still ripen in time; a tree's spot
waits for the next year. How long a season lasts is the Agriculture Database's *Days Per Season*.

## 6. Saving and multiplayer

Nothing about growth is saved or sent: how a fruit is follows from the tree's place, the spot and the farm clock. Only **what
somebody did** is written down - this spot was picked then, that fruit fell - and forgotten once it no longer matters. It goes into the
world's save by itself.

In a network session the server decides. A client asks to pick or shake; the server checks that the player stands near enough, that the
fruit is ripe and that the bag has room, gives the item, and tells everybody near the tree. A player who comes near is told what is
missing there.

## 7. From code

```csharp
FruitTree tree = hit.collider.GetComponentInParent<FruitTree>();
SpotState state = tree.StateOf(3);              // its stage, how grown, how ripe
double hours = tree.RipeIn();                   // until the next ripe fruit
tree.Pick(player, 3);                           // as the player's hands would
tree.Shake(player);

FruitTree.AnyPicked += (t, spot, item, count, who) => quests.Picked(item, count);
FruitTree.AnyShaken += (t, fell, who) => { };

ItemSO apple = FruitItems.Item(TreeFruit.Apple, variety: 0);     // the item of a fruit
ItemSO again = ItemDatabase.Item("fruit:apple_red");             // by its lasting id
```

`FarmClock.Skip(24)` moves the clock on a day, for every field and tree.

## 8. What it costs

A tree far away costs nothing but its mesh. The director looks after the trees near a player: those within the draw distance have
their fruit drawn as **one mesh**, made a few fruit at a time so no frame waits for it, and looked at again only when something on
them changes. 300 trees with fruit in sight take about a third of a millisecond a frame (measured outside Unity). In the comic and the
anime look a tree is drawn twice, the second time for its lines, which are left out beyond 60 m.

## 9. When something is not right

| Symptom | Cause | Fix |
|---|---|---|
| A tree has fruit, but no prompt | no **Fruit Tree** component (an older prefab), or *Can Be Picked* is off | *Let Selected Trees Bear Fruit*, or tick it |
| "Bears nothing that grows" in the inspector | the plant is a herb or a vegetable | those are picked in fields ([chapter 04](04-Plants.md)) |
| No tree is ever ripe | *Follow Seasons* is on and it is not their season | wait, *A Day Later*, or turn the seasons off |
| All fruit are gone after a while | everything was picked | they grow again; raise *Growth Speed* |
| Fruit trees of a biome have no fruit | they are drawn as painted trees | set the object's *Drawn As* to the prefab |
| Fruit are drawn plainly, without lines | the project does not use the Universal Render Pipeline | the comic look needs URP; the fruit work the same without it |

## 10. Tests

`FruitTreeTests` (Window ▸ General ▸ Test Runner ▸ EditMode): a spot's life from flower to flower, picking and regrowing, the seasons
of every fruit, windfalls, what a save holds and forgets, the network's words, picking into a bag and into a full one, reach, shaking,
and that every fruit of every tree has its item, model and picture.
