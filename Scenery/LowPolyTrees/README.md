# Low Poly Trees with exact colliders

**Scripts:** `Runtime/` (the builder, palette, mesh/prefab factory, the `LowPolyTree` component and the showcase camera: plain C#, works in builds), `Editor/` (generator, window, showcase scene, the Low Poly Tree inspector, `LowPolyTreeEditorSetup` with the menu and default folder), `Editor/Tests/` (Edit Mode tests).

These tools build low poly trees and plants in code (105 species: broadleaf trees, two willows, conifers, palms,
bamboo, a dead tree, cacti, bushes, stumps and fallen logs; giant redwoods and a fantasy world tree; stylized trees whose
leaves are cubes, pyramids, columns, cloud pads or crystals; mushroom clusters and seven kinds of giant fungus; in green,
autumn, snowy, blossom and glowing colours; **fruit trees and berry bushes** - apple, pear, cherry, plum, peach, orange,
lemon, coconut palm, blueberry, raspberry, blackberry, redcurrant, and the fantasy moonfruit, emberfruit, starfruit and
gemfruit trees and frostberry and glowberry bushes - holding every season they go through and their fruit, from flower to
windfall, §2; and a **nature pack** of small plants - twelve herbs (five of them magical), nine flowers,
ferns, grass, reeds and water lilies, eight herb-sized mushrooms (in groups, and each kind alone too) and thirteen
vegetables, most with something to pick
shown the same way, §2) and save them as ready-to-use **prefabs**.
Each tree's collider is exact: the tree's own drawn wood (trunk, every branch and root), triangle for triangle, and
never a hull round the whole tree, so characters walk right up to the bark and under the branches. Leaves collide where
they are solid (mushroom caps, coral, crystals), on an exact collider of their own; foliage can collide too if you
choose. The small plants are walked through: each has a trigger box round it instead, which the player can still aim at
to pick it (§3).

They come at three levels of detail, all with the faceted low poly look: **High** (the default) has more, smaller
facets, so trunks are rounder, branches bend smoothly and leaf clusters are made of many lumps; **Low** is the classic
look with few, large facets, for very large forests or slower devices; **Ultra** has smaller facets still, for trees
seen up close. The same seed gives the same trees at every detail.

And they come in three looks: **classic**, lit like the rest of your scene; **comic**, the same faceted trees in a few
flat tones with hard shadows and black ink lines; and **anime**, in bright colours that run from teal shadows to a warm
light, with fine lines (§10). The fruit on trees and bushes are drawn like a comic in every look.

---

## 1. Make the trees (one click)

**World ▸ Low Poly Trees ▸ Generate Default Trees**

This writes 314 prefabs to `Assets/LowPolyTrees/Generated/` (the `Generated` folder next to the tools' `Runtime` and
`Editor` folders, wherever you put them; the small plants in subfolders of their own: `Herbs`, `Flowers`, `Wild Plants`, `Mushrooms`, `Vegetables`):

| Species | What it is | Default prefabs |
|---|---|---|
| Oak | round, lumpy crown on a stout trunk | 3 green, 2 autumn, 2 snowy, 2 blossom |
| Ancient Oak | a huge, gnarled old oak with buttress roots (a landmark) | 1 green, 1 autumn |
| Maple | tall, egg-shaped crown; red in autumn | 3 green, 2 autumn |
| Birch | slender, curving white trunk with black marks, narrow airy crown | 3 green, 2 autumn |
| Willow | weeping: long strands of leaves hanging to the ground | 3 green |
| Golden Willow | a second willow, shaped like a fountain: a tall straight trunk, long arching limbs and tiers of narrow golden-green curtains | 3 green, 1 autumn |
| Acacia | savanna tree: flat, wide umbrella pads on a forked trunk | 3 green |
| Jungle Tree | very tall, buttress fins at the foot, broad high canopy | 3 green |
| Pine | tiered needle cones with drooping tips, a few dead stubs low on the trunk | 3 green, 2 snowy |
| Fir | tall, narrow, many tight tiers | 3 green, 2 snowy |
| Cypress | a dense, faceted flame-shaped column | 3 green |
| Palm | segmented, curving trunk, folded fronds, coconuts | 3 green |
| Dead Tree | bare, twisted trunk and branches | 3 green, 2 snowy |
| Cactus | ribbed column with elbow arms; flowers in blossom | 3 green, 2 blossom |
| Bush | a low mound of leaf clusters | 3 green, 2 autumn, 2 blossom |
| Stump | a sawn stump with tree rings, roots, splinters and moss | 2 green, 1 snowy |
| Fallen Log | a sawn log lying on the ground, rings at both ends, moss on top | 2 green, 1 snowy |
| Bamboo | a clump of tall, jointed culms arching outwards, sprays of narrow leaves | 3 green, 1 snowy |
| Redwood | a giant: a massive fluted red trunk, bare below a narrow crown of drooping sprays | 2 green, 1 snowy |
| World Tree | a fantasy landmark: twisted trunks on arching roots, huge limbs, a layered canopy, vines and golden fruit | 1 green, 1 blossom, 1 glowing |
| Cube Tree | stylized: a forked trunk holding bevelled cubes of leaves | 3 green, 1 autumn, 1 snowy, 1 blossom |
| Pyramid Tree | stylized conifer: stacked square pyramids, each tier turned against the one below | 3 green, 1 snowy |
| Column Tree | stylized poplar: a bundle of upright hexagonal columns of leaves on a slim trunk | 2 green, 1 autumn |
| Cloud Tree | stylized: a twisting trunk and branches holding flat, bevelled octagonal pads of leaves in layers | 2 green, 1 autumn, 1 blossom |
| Crystal Tree | fantasy: a twisted dark trunk whose branches end in clusters of pointed crystals, amethyst or aquamarine | 2 green, 2 glowing |
| Mushroom Cluster | a cluster of small mushrooms of mixed kinds standing on the ground: spotted toadstools, boletes, bells, parasols | 3 green, 2 glowing |
| Giant Mushroom | a fantasy mushroom as tall as a tree: a spotted toadstool, a fat bolete or a tall parasol, standing alone on its flared foot | 3 green, 3 glowing, 1 snowy |
| Mushroom Tree | a twisted trunk branching into stems that end in caps, shelf fungi on the trunk, standing alone | 2 green, 2 glowing |
| Giant Morel | a tall honey-brown cone of honeycomb ridges and deep pits on a thick pale stem, sometimes with a smaller one beside it | 2 green, 1 glowing |
| Ink Cap | a clump of tall white shaggy bells with inky black rims (the older ones open and dripping) | 2 green, 1 glowing |
| Funnel Mushroom | golden-orange trumpets with wavy rims and ridged undersides, from one foot | 2 green, 1 glowing |
| Coral Fungus | a branching coral of pink fingers with rounded tips | 2 green, 1 glowing |
| Tiered Mushroom | a curving stalk with flat blue-violet caps stacked up it like a pagoda | 2 green, 2 glowing |
| Apple Tree | a short grey trunk, scaffold limbs and a broad, rounded crown whose outer branches bow under red, green or golden apples | 3 (every season inside) |
| Pear Tree | a straight trunk running up through a tall, narrow crown of branches swept upwards; pears | 3 |
| Cherry Tree | glossy reddish bark banded with lenticels, long spreading limbs, pink in bloom; cherries in pairs | 3 |
| Plum Tree | a dark, crooked trunk, a rounded, slightly ragged crown, white in bloom; plums | 3 |
| Peach Tree | a low, open, vase-shaped crown of long narrow leaves, pink in bloom; peaches | 3 |
| Orange Tree | evergreen: a short trunk, a dense dome of dark glossy leaves; oranges | 3 |
| Lemon Tree | evergreen: a smaller, looser dome of lighter leaves; lemons | 3 |
| Coconut Palm | a tall curving palm whose coconuts hang in clusters under the fronds | 3 |
| Blueberry Bush | a rounded bush of thin stems, blue-green leaves, red in autumn; clusters of berries | 3 |
| Raspberry Bush | upright canes arching at the top; raspberries | 3 |
| Blackberry Bush | a sprawling bramble of arching canes; blackberries | 3 |
| Redcurrant Bush | a compact bush; strings of redcurrants | 3 |
| Moonfruit Tree | fantasy: a slender silver trunk under weeping silvery-blue leaves; pale fruit that glows | 2 |
| Emberfruit Tree | fantasy: a charred trunk with glowing cracks under flame-red leaves; glowing ember-shaped fruit | 2 |
| Starfruit Tree | fantasy: a smooth trunk under layered teal clusters, lilac in bloom; golden star-shaped fruit | 2 |
| Gemfruit Tree | fantasy: a twisted dark trunk under deep green clusters; faceted gem fruit that glows - amethyst, ruby or emerald | 3 |
| Frostberry Bush | fantasy: a round bush of icy pale-blue leaves; frosted, glowing blue berries that ripen in winter | 2 |
| Glowberry Bush | fantasy: dark purple-green leaves; clusters of glowing cyan berries | 2 |

**The nature pack** - small plants, in their group's folder (those with something to pick hold every season, like a
fruit tree):

| Species | What it is | Default prefabs |
|---|---|---|
| Chamomile | a soft mound of feathery leaves under a dome of slender stems; small white daisy heads to pick | 3 |
| Lavender | a dome of silver-green needle leaves on a woody base, fanning out violet spikes to pick | 3 |
| Mint | a lush, spreading clump of stems with pairs of broad bright leaves; leafy tips to pick | 3 |
| Sage | a low, soft mound of silver-green leaves in pairs and a few violet spikes; leafy shoots to pick | 3 |
| Rosemary | upright stems, woody below, thick with narrow leaves, pale blue flowers; sprigs to pick | 3 |
| Basil | a compact, bushy herb of big glossy cupped leaves in pairs; leafy tops to pick | 3 |
| Mandrake | fantasy: two or three rosettes of broad crinkled leaves flat on the ground, each round purple bells over a man-shaped root to pull | 2 |
| Nightshade | a bushy herb of purple-tinged stems and big dark leaves, purple star flowers and glossy black berries (poisonous) | 2 |
| Moonpetal | fantasy: a fountain of silvery-blue leaves, arching stalks of pale glowing flowers, drops of light | 2 |
| Emberroot | fantasy: rings of flame-red leaves curling round glowing coal hearts, over glowing roots to pull | 2 |
| Frostbloom | fantasy: a fountain of icy pointed leaves round shards of ice, arching stalks of crystalline flowers that glow faintly, through the winter | 2 |
| Twilight Bloom | fantasy: arching stems over dark purple-green leaves, glowing indigo trumpets | 2 |
| Daisy | a dome of white, yellow-hearted daisies on short stalks over rosettes of spoon-shaped leaves | 3 |
| Poppy | a clump of toothed leaves and arching stalks, red cups round a black heart, then seed pods | 3 |
| Sunflower | one to three tall stalks, big heart-shaped leaves, huge yellow heads facing the same way that ripen to seed | 2 |
| Tulip | a clump of tulips on leaning stalks, broad leaves, cup-shaped flowers - red, yellow or pink | 3 |
| Bluebell | a rosette of strap leaves, arching stalks hung with blue bells | 3 |
| Rose | a dome-shaped bush of arching thorny canes, leaves in threes, roses - red, pink or white - that turn to hips | 3 |
| Lily | tall stems clothed in narrow leaves, large trumpet flowers facing out - white or orange | 2 |
| Foxglove | a rosette of large soft leaves, tall spikes of purple-pink bells (poisonous) | 2 |
| Dandelion | a rosette of toothed leaves, yellow heads on arching stalks that turn to seed clocks | 3 |
| Fern | a rosette of arching fronds lined with leaflets; bronze in autumn (nothing to pick) | 3 green, 1 autumn, 1 snowy |
| Grass Tuft | a dense clump of thin arching blades with a few seed heads; straw in autumn | 3 green, 2 autumn, 1 snowy |
| Reeds | tall strap leaves and stalks with brown cattail heads | 2 green, 1 autumn |
| Water Lily | round notched pads and white-pink flowers floating on the water (its pivot on the surface) | 2 green |
| Fly Agaric | a group of red, white-spotted toadstools that come up after rain (poisonous) | 2 |
| Porcini | a group of fat brown-capped boletes | 2 |
| Chanterelle | two or three tight clusters of golden funnels | 2 |
| Morel | a group of honeycombed cones that come up in spring | 2 |
| Puffball | a group of round white puffballs that brown and split when old | 2 |
| Shaggy Ink Cap | a close group of tall white shaggy bells that melt into black ink as they age | 2 |
| Parasol | a few slender stems opening into wide scaly caps | 2 |
| Glowcap | fantasy: tufts of tiny glowing blue bells, each tuft from one spot | 2 |
| Fly Agaric (Single), Porcini (Single), Chanterelle (Single), Morel (Single), Puffball (Single), Shaggy Ink Cap (Single), Parasol (Single), Glowcap (Single) | one fine mushroom of the kind on its own, leaning a little (a single glowcap is two or three from one foot) | 2 each |
| Carrot | a row of feathery tops over orange roots to pull | 2 |
| Potato | a low, bushy mound of leafy stems, white or purple flowers, potatoes peeking out of the ground round its foot | 2 |
| Tomato | a leafy stem tied to a cane, big jagged leaves, yellow flowers, trusses of tomatoes | 2 |
| Cabbage | two or three tight heads in a row, wrapped in big blue-green outer leaves, to cut | 2 |
| Lettuce | three or four loose, frilly light-green heads in a row, to cut | 2 |
| Pumpkin | vines snaking over the ground with big round leaves on stalks, curly tendrils, yellow flowers and ribbed pumpkins beside them | 2 |
| Corn | tall stalks with long arching leaves, tassels and cobs in green husks | 2 |
| Wheat | a patch of stalks with ears that turn golden | 2 |
| Bean | two vines twining up a pole, leafy with leaves in threes, white flowers and hanging pods | 2 |
| Onion | a row of bulbs half out of the ground under tubular leaves | 2 |
| Beetroot | a row of red-veined leaves over round red roots | 2 |
| Pepper | a bushy plant of glossy leaves on a short stem, white flowers and bell peppers - red or yellow | 2 |
| Strawberry | low clumps of toothed leaves in threes, white flowers, runners and berries near the ground | 3 |

Names follow `<Species>_<NN>` for green and `<Species>_<Foliage>_<NN>` otherwise (`Oak_01`, `Oak_Autumn_02`,
`Pine_Snowy_01`, `AncientOak_01`, `GiantMushroom_Glowing_02`…). Drag a prefab into the scene and it is done: it stands
on the ground at its pivot, is lit by your render pipeline and has its colliders.

**Look them over:** **World ▸ Low Poly Trees ▸ Create Showcase Scene** opens a new scene with every tree of
the folder laid out in rows (§7); **Showcase Scene ▸ Comic Trees** and **Anime Trees** do the same for those looks.

To pick other species, foliages or more variants, open **World ▸ Low Poly Trees ▸ Low Poly Tree
Generator…**:

| Setting | What it does |
|---|---|
| Variants grid | How many variants (different shapes) of each species in each foliage, 0–20. A dash: that species does not come in that foliage (conifers have no autumn, a dead tree no blossom, only the fantasy species glow…). The species are listed in their groups - Trees, Fantasy, Stylized, Fruit Trees, Herbs, Flowers, Wild Plants, Mushrooms, Vegetables - each folding away, with its own **Defaults**, **1 Of Each** and **None**. Under the grid, **Defaults** sets the tables above, **3 Of Each** three of every combination (885 prefabs), **None** clears it. Fruit trees, berry bushes and the small plants with something to pick are generated in their Green column: each prefab holds every season it goes through |
| Folder | Where the prefabs go (must be inside `Assets/`). The **…** button picks a folder |
| Seed | Changes every tree's shape. The same seed always gives the same trees, on every machine |
| Detail | **High** (default): more, smaller facets, about 550–20,000 triangles a tree. **Low**: the classic look with few, large facets, about 180–4,500. **Ultra**: smaller facets still, for close-ups, about 1,200–40,000. Same trees, same names and sizes at every detail, so generating again with another detail switches them in place (§5) |
| Leaves Collision | **Solid Only** (default): leaves get an exact collider only where they are solid (mushroom caps, coral and crystals), so characters walk through foliage right up to the trunks and branches. **All**: every tree's leaves collide too. **None**: only the wood collides. Small plants always get their trigger box instead, whatever this says (§3) |
| Lightmap UVs | Adds a second UV set for baked lighting. Only needed if you bake lightmaps with the trees as static |
| Reset Palette Colours | Writes the palette textures (the trees', the emission map and the fruit's) again, undoing any colours you painted into them (§5) |
| Comic Copies, Anime Copies | Also makes every tree in that look (§10). Copies that are there already are brought up to date in any case |

After **Generate**, the window lists every tree (height, width, triangles) and offers **Select Folder** and **Create
Showcase Scene**. Generating the 314 defaults takes two to three minutes at High detail, well under a minute at Low and
about twice as long as High at Ultra (a fruit tree is built once for each of its seasons; the small plants are quick).
**Help ▸ SimpleMovements ▸ Low Poly Trees** sums this up and opens this page.

## 2. What is in a prefab

| Component | Settings | Why |
|---|---|---|
| **Mesh Filter** | the tree's mesh (`Meshes/<Name>.asset`) | flat-shaded low poly geometry, wood and leaves in one mesh |
| **Mesh Renderer** | the shared `LowPolyTrees` material | one material for every tree (glowing ones too), so trees batch and instance together |
| **Mesh Collider** | the tree's **wood**: trunk, branches and roots, triangle for triangle (`<Name> Wood Collider`, kept inside the mesh asset), *Convex* off | an exact collider on the wood only, with no hull round the tree (§3) |
| **Box Collider** (small plants, instead of the Mesh Colliders) | a trigger (*Is Trigger* on) round the whole plant, at least 0.3 m each way, standing on the ground | characters walk through herbs, flowers, mushrooms and vegetables; the player's aim still finds them, to pick (§3) |
| **Leaves Collider** (child object, only when the leaves collide) | a Mesh Collider with the tree's leaves, triangle for triangle (`<Name> Leaves Collider`), *Convex* off | mushroom caps, coral and crystals by default; every tree's leaves with Leaves Collision *All* (§3) |
| **Low Poly Tree** | species, foliage, seed, detail, wood/leaf triangle counts, its colliders (a small plant's box) | tells what a hit struck: wood or leaves (§4); while the tree is selected, its inspector draws the colliders in the Scene view (*Show Colliders*, §3) |
| **Low Poly Tree Fruit** (fruit trees and berry bushes) | the fruit, its variety (apples: red, green or golden), the spots the fruit hang from, the fruit material and the ink of its lines, the tree's mesh in each season (`<Name> Blossom`, `<Name> Autumn`, `<Name> Bare`, `<Name> Winter`… inside the mesh asset) | draws each spot's flower or fruit as big and as ripe as it is told, drops fruit to the ground, switches the season's leaves |
| **Fruit Tree** (fruit trees and berry bushes) | how its fruit grow, and whether they can be picked | the game's rules: flowers, green and ripe fruit, windfalls, picking them as items ([the Agriculture guide, chapter 08](../../Documentation/Agriculture/08-Fruit-Trees-and-Berry-Bushes.md)) |
| **Fruit** (child of a fruit tree) | a Mesh Filter and Mesh Renderer with the `LowPolyFruit Comic` and `LowPolyFruit Ink` materials (small plants: `LowPolyFruit`); in the editor a mesh of every fruit ripe (`<Name> Fruit`) | every fruit of the tree in one mesh, one draw; built again only when what it shows changes |

One drawn mesh and one material. The collision meshes are made from the very same triangles and kept inside the same
mesh asset, so they cannot drift from what is drawn; no LODs to keep in sync.

| Species | Height | Width | Triangles, High | Triangles, Low | Triangles, Ultra |
|---|---|---|---|---|---|
| Oak | 5.8–6.7 m | 5–6 m | 5,700–6,900 | 1,110–1,340 | 12,000–14,600 |
| Ancient Oak | 10.4–11.6 m | 10–11.2 m | 12,600–14,900 | 1,740–2,000 | 24,300–28,600 |
| Maple | 7.9–8.9 m | 5.7–6 m | 7,900–9,000 | 1,390–1,570 | 16,600–18,800 |
| Birch | 8.6–9.1 m | 4–4.3 m | 7,300–8,300 | 1,500–1,690 | 16,000–18,400 |
| Willow | 5.2–5.5 m | 5.7–6.7 m | 7,300–7,900 | 1,480–1,620 | 13,000–14,300 |
| Golden Willow | 7.3–7.7 m | 5.4–5.9 m | 14,500–15,900 | 3,380–3,700 | 26,800–29,500 |
| Acacia | 6.3–6.5 m | 9–10 m | 8,000–11,300 | 1,340–1,930 | 16,300–23,300 |
| Jungle Tree | 12–13.5 m | 10–11 m | 10,500–11,800 | 1,580–1,820 | 20,500–23,100 |
| Pine | 9–10 m | 4.2–5.3 m | 2,480–2,680 | 740–810 | 5,100–5,500 |
| Fir | 11–12.4 m | 3.1–3.6 m | 2,710–3,190 | 810–950 | 5,600–6,600 |
| Cypress | 9.6–10.6 m | 2.1–2.4 m | 5,950–6,540 | 1,010–1,080 | 12,300–13,500 |
| Palm | 8.3–8.6 m | 7.5–8 m | ~4,200 | ~1,770 | 7,600–7,800 |
| Dead Tree | 5.6–7.6 m | 2.9–3.7 m | 3,080–4,010 | 750–920 | 6,600–8,200 |
| Cactus | 3.8–5.4 m | 1.3–2.2 m | 2,660–5,010 | 710–1,360 | 6,800–12,900 |
| Bush | 1–1.2 m | 2.3–2.5 m | 2,440–2,840 | 500–580 | 5,300–6,200 |
| Stump | 0.5–0.7 m | 1.2–1.4 m | 1,730–2,050 | 470–550 | 2,300–2,600 |
| Fallen Log | 0.7–0.9 m | 3.1–3.7 m long (along z) | 2,370–3,010 | 660–820 | 3,200–3,900 |
| Bamboo | 6.1–6.8 m | 4.4–4.5 m | 9,600–13,300 | 3,140–4,360 | 17,500–24,200 |
| Redwood | 30.7–33.4 m | 13–14 m | 15,000–17,700 | 2,360–2,700 | 31,000–35,900 |
| World Tree | 22–23 m | 26–29 m | 17,300–18,800 | 3,400–3,740 | 34,800–38,200 |
| Cube Tree | 6.5–6.8 m | 5.3–5.6 m | 1,220–1,230 | ~270 | 2,840–2,890 |
| Pyramid Tree | 6.3–7.7 m | 3.6–4.2 m | 560–610 | 180–190 | 1,220–1,350 |
| Column Tree | 8.3–9 m | ~2.8 m | 610–760 | 240–310 | 1,520–1,930 |
| Cloud Tree | 5–5.3 m | 5.2–5.6 m | 1,740–1,930 | 730–810 | 4,420–4,870 |
| Crystal Tree | 5.4–5.7 m | 3.4–4 m | 5,770–8,400 | 2,130–3,100 | 11,000–16,000 |
| Mushroom Cluster | 0.54–0.69 m | 1.1–1.4 m | 2,410–3,970 | 1,030–1,860 | 4,330–6,820 |
| Giant Mushroom | 6.3–8.2 m | 5.2–7.3 m | 1,330–2,100 | 380–810 | 2,730–3,770 |
| Mushroom Tree | 8.1–9.2 m | 7.6–8 m | 4,390–5,370 | 1,720–2,100 | 9,170–11,000 |
| Giant Morel | 4.7–4.8 m | 2.8–4 m | 1,820–3,510 | 370–680 | 3,710–7,180 |
| Ink Cap | 5–5.2 m | 2.6–3.7 m | 2,570–3,690 | 1,060–1,490 | 4,740–6,900 |
| Funnel Mushroom | 4.4–4.6 m | 4.7–6.1 m | 2,020–3,260 | 680–1,090 | 4,040–6,520 |
| Coral Fungus | 3–3.2 m | 2.9–3.3 m | 4,620–5,220 | 1,530–1,730 | 9,140–10,300 |
| Tiered Mushroom | 6.4–7.5 m | 4.4–5.2 m | 2,610–3,180 | 750–900 | 5,320–6,770 |
| Apple Tree | 3.8–4.3 m | 5.2–5.3 m | 7,700–10,820 | 2,140–2,950 | 16,530–23,020 |
| Pear Tree | 5.6–6.2 m | 4.7–5.2 m | 10,420–12,650 | 2,860–3,430 | 21,640–26,490 |
| Cherry Tree | 4.6–4.8 m | 6–6.9 m | 10,010–12,540 | 2,720–3,140 | 21,190–25,330 |
| Plum Tree | 3.7–3.9 m | 4.7–5.1 m | 9,650–13,090 | 2,630–3,470 | 19,960–27,650 |
| Peach Tree | 3.1–3.4 m | 4.9–5.4 m | 8,580–10,600 | 2,320–2,820 | 17,840–22,110 |
| Orange Tree | 4–4.1 m | 4.8–5 m | 10,280–12,030 | 2,470–2,900 | 20,650–24,540 |
| Lemon Tree | 3.2–3.5 m | 4–4.2 m | 8,620–10,180 | 2,240–2,630 | 18,200–21,750 |
| Coconut Palm | 8.3–10.1 m | 7.5–7.6 m | 3,900–4,250 | 1,690–1,830 | 6,300–6,850 |
| Blueberry Bush | 1–1.2 m | 1.5–1.7 m | 4,940–6,310 | 1,240–1,560 | 10,440–13,360 |
| Raspberry Bush | ~1.5 m | ~1.3 m | 6,710–8,560 | 1,620–2,040 | 14,300–18,260 |
| Blackberry Bush | ~1.5 m | 2.4–2.7 m | 6,900–7,860 | 1,680–1,910 | 14,680–16,720 |
| Redcurrant Bush | ~1.3 m | ~1.5 m | 5,410–7,270 | 1,330–1,760 | 11,520–15,520 |
| Chamomile | 0.24–0.27 m | 0.19–0.22 m | 1,470–1,860 | 850–1,050 | 2,690–3,320 |
| Lavender | 0.28–0.29 m | 0.41–0.45 m | 2,260–2,270 | 1,500–1,510 | 4,250–4,280 |
| Mint | 0.22–0.24 m | 0.26–0.27 m | 1,510–2,040 | 1,030–1,390 | 2,820–3,790 |
| Sage | 0.33–0.35 m | 0.38–0.42 m | 2,400–2,650 | 1,650–1,800 | 4,060–4,500 |
| Rosemary | 0.41–0.43 m | 0.28–0.31 m | 3,110–3,950 | 2,010–2,530 | 5,330–6,810 |
| Basil | 0.24–0.29 m | 0.28–0.3 m | 860–1,130 | 590–770 | 1,560–2,040 |
| Mandrake | 0.05–0.06 m | 0.49–0.69 m | 320–470 | 220–310 | 540–780 |
| Nightshade | 0.53–0.6 m | 0.52–0.57 m | 1,080–1,350 | 820–1,020 | 1,800–2,250 |
| Moonpetal | 0.35–0.36 m | 0.28–0.3 m | 1,050–1,350 | 490–560 | 1,600–1,910 |
| Emberroot | 0.1–0.12 m | 0.31–0.38 m | 430–670 | 220–350 | 610–960 |
| Frostbloom | 0.29–0.34 m | 0.23–0.26 m | 400–480 | 280–340 | 800–970 |
| Twilight Bloom | ~0.55 m | 0.36–0.38 m | 580–750 | 400–520 | 1,090–1,430 |
| Daisy | 0.15–0.16 m | 0.24–0.32 m | 770–1,120 | 540–790 | 1,610–2,360 |
| Poppy | 0.33–0.36 m | 0.3–0.32 m | 1,010–1,220 | 560–660 | 1,760–2,080 |
| Sunflower | 1.4–1.6 m | 0.6–1.1 m | 240–620 | 160–430 | 440–1,150 |
| Tulip | 0.3–0.35 m | 0.33–0.37 m | 280–380 | 190–260 | 540–750 |
| Bluebell | 0.28–0.3 m | 0.33–0.38 m | 390–410 | 280–290 | 810–860 |
| Rose | 0.58–0.61 m | 0.69–0.78 m | 4,320–5,300 | 2,550–3,110 | 7,230–8,880 |
| Lily | 0.66–0.73 m | 0.33–0.41 m | 810–1,260 | 560–870 | 1,380–2,160 |
| Foxglove | 0.84–0.96 m | 0.43–0.53 m | 310–500 | 210–340 | 540–900 |
| Dandelion | ~0.18 m | 0.24–0.26 m | 850–1,040 | 460–560 | 1,420–1,740 |
| Fern | 0.38–0.39 m | 1.5–1.6 m | 950–1,390 | 480–700 | 1,420–2,080 |
| Grass Tuft | 0.46–0.61 m | 0.44–0.48 m | 680–830 | 510–670 | 1,050–1,250 |
| Reeds | 1.8–2 m | 0.79–0.88 m | 1,020–1,240 | 510–620 | 1,920–2,330 |
| Water Lily | ~0.06 m | ~1.3 m | 430–540 | 330–400 | 550–710 |
| Fly Agaric | 0.13–0.14 m | 0.24–0.29 m | 0 | 0 | 0 |
| Porcini | 0.1–0.11 m | 0.2–0.23 m | 0 | 0 | 0 |
| Chanterelle | ~0.06 m | 0.19–0.26 m | 0 | 0 | 0 |
| Morel | ~0.1 m | 0.15–0.21 m | 0 | 0 | 0 |
| Puffball | ~0.06 m | 0.19–0.22 m | 0 | 0 | 0 |
| Shaggy Ink Cap | 0.15–0.17 m | 0.16–0.2 m | 0 | 0 | 0 |
| Parasol | 0.18–0.19 m | 0.27–0.32 m | 0 | 0 | 0 |
| Glowcap | ~0.05 m | 0.12–0.16 m | 0 | 0 | 0 |
| Fly Agaric (Single) | ~0.14 m | 0.11–0.12 m | 0 | 0 | 0 |
| Porcini (Single) | 0.1–0.11 m | 0.11–0.12 m | 0 | 0 | 0 |
| Chanterelle (Single) | 0.06–0.07 m | ~0.07 m | 0 | 0 | 0 |
| Morel (Single) | 0.1–0.11 m | 0.05–0.06 m | 0 | 0 | 0 |
| Puffball (Single) | ~0.06 m | 0.07–0.08 m | 0 | 0 | 0 |
| Shaggy Ink Cap (Single) | ~0.17 m | ~0.06 m | 0 | 0 | 0 |
| Parasol (Single) | 0.19–0.21 m | 0.16–0.17 m | 0 | 0 | 0 |
| Glowcap (Single) | ~0.06 m | ~0.05 m | 0 | 0 | 0 |
| Carrot | 0.2–0.21 m | 0.98–1 m | 0 | 0 | 0 |
| Potato | 0.37–0.4 m | 0.41–0.47 m | 1,820–2,180 | 1,480–1,840 | 2,830–3,190 |
| Tomato | 1.3–1.4 m | 0.65–0.68 m | 1,340–1,460 | 740–800 | 2,130–2,320 |
| Cabbage | 0.09–0.1 m | 0.63–1.1 m | 270–430 | 180–290 | 450–720 |
| Lettuce | ~0.04 m | 0.64–0.76 m | 320–430 | 220–290 | 540–720 |
| Pumpkin | 0.34–0.37 m | 1.9–2.3 m | ~860 | ~540 | ~1,780 |
| Corn | ~2.3 m | 1.7–1.8 m | 910–1,210 | 630–840 | 1,530–2,040 |
| Wheat | 0.94–0.95 m | 0.52–0.6 m | 1,320–1,560 | 920–1,090 | 2,640–3,120 |
| Bean | 1.9–2 m | 0.69–0.73 m | 3,420–3,970 | 2,380–2,760 | 6,820–7,890 |
| Onion | 0.25–0.26 m | 0.84–0.95 m | 0 | 0 | 0 |
| Beetroot | 0.15–0.16 m | ~0.91 m | 0 | 0 | 0 |
| Pepper | 0.65–0.67 m | 0.52–0.57 m | 770–920 | 530–630 | 1,410–1,680 |
| Strawberry | 0.15–0.16 m | 0.46–0.69 m | 1,620–1,930 | 1,130–1,350 | 3,240–3,840 |
| Moonfruit Tree | 4.6–4.8 m | 3.8–4 m | 7,310–7,500 | 2,010–2,070 | 14,780–15,230 |
| Emberfruit Tree | 3.8–4.1 m | 4.4–4.8 m | 9,420–11,080 | 2,510–2,930 | 18,900–22,380 |
| Starfruit Tree | 5.1–5.4 m | 4.2–4.6 m | 10,190–11,340 | 2,750–3,050 | 21,130–23,550 |
| Gemfruit Tree | 3.9–4.1 m | 4.9–5.2 m | 8,910–10,530 | 2,420–2,830 | 18,800–22,280 |
| Frostberry Bush | 1.2–1.3 m | 1.6–1.8 m | 4,980–6,330 | 1,270–1,580 | 10,470–13,390 |
| Glowberry Bush | 1.1–1.2 m | 1.5–1.7 m | 5,840–6,300 | 1,440–1,550 | 12,360–13,360 |

(Seed 1, the default, first three variants, green; heights and widths agree between the details to within a few
percent. A fruit tree's fruit come on top, every one ripe: about 3,000–4,000 triangles at High, 1,300–3,500 at Low and
2,400–7,800 at Ultra - 16 to 40 fruit, a coconut palm's 8 to 12 - and only the fruit there are at the time are drawn.
A small plant's mesh is its leaves and stalks: what is picked from it - flower heads, leafy tips, mushrooms, roots with
their tops, cobs, pods, berries - comes on top as its produce. The mushrooms and the rows of carrots, onions and beetroot
are all produce, with no mesh of their own (0 triangles): their sizes are their produce's, ripe. Other seeds stay in the same ranges; the tests check them over many seeds. At Low and High detail every mesh stays
under 65,536 vertices, so it uses 16-bit indices; the biggest Ultra trees have more and get 32-bit indices, which every
platform Unity 6 builds for supports.)

**How they look.** The leaves are closed, faceted clusters (lumpy blobs for broadleaf trees, drooping tiers for pines
and firs, a faceted flame for the cypress, hanging strands for the willow, long narrow curtains falling from arching
limbs for the golden willow, flat pads for the acacia, folded serrated fronds for the palm, fans of narrow blades on
bamboo, flat drooping sprays on the redwood, a canopy in layers on the world tree). The stylized trees have leaves of
one simple shape instead of round clusters: bevelled cubes, square pyramids, hexagonal columns, flat octagonal cloud
pads, or pointed crystals that catch the light facet by facet. Mushrooms have round caps of four kinds (spotted
toadstools with a skirt round the stem, fat boletes, bells and flat parasols with brown scales) with gills underneath;
the other giant fungi have shapes of their own: a morel's honeycomb of ridges and pits, an ink cap's shaggy bell
blackening from the rim, a chanterelle's trumpet with ridges down its underside, a coral's forking fingers, a pagoda
of flat caps. The giant mushrooms and mushroom trees stand alone, with no small mushrooms round their feet (for those,
place a Mushroom Cluster). Every face's shade is **baked when the tree is
generated**: faces open to the sky are lighter, faces in the hollows of a crown, under branches and close to the
ground darker (ambient occlusion from rays cast through the tree itself), with a little random variation so no two
faces quite match. Snowy trees have snow only where snow could fall: on upward faces that see the sky, never under the
canopy. Autumn trees mix orange, red and yellow clusters (maples go red), blossom trees two pinks (the acacia yellow,
the cactus pink flowers). Sawn wood shows tree rings; stumps and logs carry moss. **Glowing** trees (the mushrooms and
other fungi, the crystal trees and the world tree) have caps, gills, spots, crystals, leaves, vines and fruit in cyan,
violet, green and amber that give off light (§5).

Each foliage only changes colours: a green and an autumn oak with the same seed have exactly the same shape and
collider.

**The nature pack.** The small plants are made the same way, at the same three details: herbs are full, leafy mounds
and clumps with leaves of their own shape (feathery chamomile under a dome of daisies, silver-green lavender fanning out
its spikes, broad-leaved mint and basil, soft sage, narrow-leaved rosemary); flowers rise on arching stalks out of
rosettes and clumps of leaves, their heads turned out to be seen; ferns, grass tufts and reeds arch out, and water lilies
float; the mushrooms stand straight on the ground, in groups or alone; the vegetables grow in rows, up canes and poles
or in sprawling patches. None of them brings earth of its own (no mound, bed or patch under it): they stand on whatever
ground they are put on - a field's tilled soil, a garden bed, the forest floor. What a player picks is drawn as the plant's
produce, by the same **Low Poly Tree Fruit** as a fruit tree's fruit: each flower, sprig, leafy tip, mushroom, root,
head, cob, pod or berry is shown at any stage on its own spot, or not at all (nothing is left where a
carrot was pulled). Plants that die back in winter stand as yellowing, then dead, stalks (with snow on them, or not);
the evergreen herbs stay green, white-topped in snow. Ferns, grass, reeds and
water lilies have nothing to pick: they come as one prefab per foliage, like the trees. The magical plants glow of
themselves in every foliage - a moonpetal's flowers, an emberroot's coals, the moonfruit and emberfruit trees' glowing
parts - and glowcaps, glowberries, frostberries, moonfruit, emberfruit and gemfruit glow in their produce.

**Fruit trees and berry bushes.** Each prefab is one tree through the whole year: its mesh asset keeps the tree in
every season its species goes through - in blossom, green, autumn, bare and bare with snow for the apple, pear, cherry,
plum and peach; green, autumn, bare and winter for the berry bushes; green and snowy for the evergreen citrus; green and
dry for the coconut palm. The wood is the same in every season, triangle for triangle, so one exact wood collider serves
the whole year; a bare tree's leaves collider (with Leaves Collision *All*) is switched off. The fruit hang from spots on
the outside of the leaf clusters, mostly low and to the side, on short twigs that show when the tree is bare - the same
spots in every season; at another detail the same fruit, each settled on the leaves as they are there - and are drawn on their own, so each can be a closed bud, a flower opening
and wilting, a fruitlet, a fruit swelling and colouring, ripe, overripe and rotten, or a windfall lying on the ground
under the tree. They have smooth, round skins and are drawn like in a comic: two flat tones with a hard edge, a white spot
where the sun is mirrored, and an ink line round them. Apples are red, green or golden (from the tree's seed), cherries hang in pairs, blueberries in clusters
and redcurrants in strings. A fruit ripens by its colour alone: it moves along its ramp of the fruit palette (§5), so the
mesh only changes size as it grows. What each spot shows, the **Fruit Tree** component on it decides (they grow and are
picked, see [the Agriculture guide, chapter 08](../../Documentation/Agriculture/08-Fruit-Trees-and-Berry-Bushes.md)). Without
it that is up to your code: `LowPolyTreeFruit.Show` takes a look for each spot and `ShowFoliage` the season (§8); left alone,
the fruit hangs there ripe in Play mode (*Show Ripe At Start*).

**High, Low and Ultra detail.** The detail changes the facets, not the tree: the same seed gives the same trunk, the
same branches in the same places and the same crown, at the same size. At High detail trunks and branches have more
sides and bend smoothly instead of in straight segments, each leaf cluster is a bunch of a core and several smaller
lumps (with a little colour variation between them), pine and fir tiers have more needle points (long and short ones,
in more rings), the cypress is finer and tufted, willow strands, palm fronds and cactus ribs are rounder, vines carry
small leaves, dead trees grow a few more twigs, stumps and logs show more tree rings, bamboo culms get their swollen
joints and mushroom caps are rounder. Ultra goes a step further: about two and a half times the sides on every trunk
and branch, curves through more rings, leaf clusters of twice as many smaller lumps, half as many conifer needle points
again, rounder caps, fronds, cactus ribs and bamboo leaves. The shaped leaves of the stylized trees keep their shapes
at every detail and gain bevelled, rounded edges at High and Ultra (crystals chamfered ones); a morel's honeycomb gets
finer, with a rim round every pit. All three are low poly in style: flat faces, one colour per face, no textures beyond
the palette.

## 3. Exact colliders: the wood, and the leaves that are solid

* **The wood collider is the drawn wood.** The prefab's Mesh Collider holds exactly the trunk, branch and root
  triangles the Mesh Renderer draws (the wood of the very same mesh data), not a simplified stand-in that could drift
  from the visible tree.
* **No hull round the tree.** *Convex* is **off**. A convex collider would wrap the whole tree in a shrink-wrapped hull
  that keeps players metres away from the trunk and fills the gaps between the branches. With the exact collider a
  character stops at the bark, stands between two roots, walks under a branch, and bumps its head on a low one.
  Generating again unticks *Convex* if it was ticked by hand.
* **Seeing the colliders.** Unity draws a mesh collider's lines only when it is convex, and ticking *Convex* to see
  one turns it into that hull. Select the tree instead: its colliders are drawn in the Scene view, **green** the wood
  and **blue** the leaves that collide, bright where you can see them and faint inside the leaves (the Scene view's
  *Gizmos* button must be on). *Show Colliders* in the Low Poly Tree inspector turns this on and off for every tree.
  When *Convex* is ticked on a tree, the inspector says so and **Untick Convex** puts it right; it also tells of a tree
  made by an older version, whose one collider is the whole tree, leaves included (generate again). **Window ▸ Analysis
  ▸ Physics Debugger** shows every collider in the scene, too.
* **Small plants have a trigger box instead.** Herbs, flowers, ferns, grass, reeds, water lilies, mushrooms and
  vegetables are walked through, not into: each has one **Box Collider** round the whole plant and its produce (all
  there is of a mushroom) with *Is Trigger* on, at least 0.3 m each way so even a lone chanterelle is easy to aim at. Characters pass through it; rays that hit
  triggers - the player's aim does - still find it, so the plant can be picked. There is no mesh collider and no
  *Leaves Collider* child on a small plant, whatever Leaves Collision says; Unity draws the box itself while the plant is
  selected. (Physics rays hit triggers unless told otherwise: *Queries Hit Triggers* in the Physics settings, or
  `QueryTriggerInteraction` on the call.)
* **Leaves get their own exact collider where they should collide**: the child object *Leaves Collider* holds exactly
  the leaf triangles. The generator's *Leaves Collision* chooses which trees get it:

  | Leaves Collision | Trees with a leaves collider | Good for |
  |---|---|---|
  | **Solid Only** (default) | the fungi (mushroom caps, morels, ink caps, trumpets, coral) and the crystal trees | characters walk through foliage, but stand on a giant mushroom's cap and stop at a crystal |
  | **All** | every tree that has leaves | arrows that stick in the canopy, foliage that blocks the way, climbing into crowns |
  | **None** | none | only wood collides; rays pass through every leaf and cap |

* Every part of the tree (trunk, each branch, root and leaf cluster) is a **closed, outward-facing shell**. The tests
  check this for every species, foliage and variant, so a ray or a character can never slip in through a hole or hit
  the inside of a face.
* `LowPolyTreeAssetTests` fires 400 rays at every tree species at every detail, half of them at the middle of a random
  triangle, and checks that each collider is hit exactly where the ray meets the drawn triangles of its part (wood or
  leaves), and missed where it passes through a gap (Window ▸ General ▸ Test Runner ▸ EditMode).

**Limits of an exact collider (Unity rules, not this package's):**

* A non-convex Mesh Collider can only be on a **static** object or one with a **kinematic** Rigidbody. Trees that fall
  or are pushed by physics need a convex collider (or a few primitive colliders) instead.
* Non-convex colliders cost more to test against than boxes or capsules. Some hundreds of these trees around the
  player are fine; for dense distant forests, see §6.
* Foliage without a collider is invisible to raycasts too: under *Solid Only* a ray goes through the leaves to the
  wood or the ground behind them. For arrows that should stop in the canopy, generate those trees with Leaves Collision
  *All*; to let only some things hit the leaves, put the *Leaves Collider* children on a layer of their own and set up
  the layer collision matrix.

## 4. Wood or leaves: what did I hit?

The wood and the leaves are on separate colliders, so a raycast hit tells which part was struck:

```csharp
if (Physics.Raycast(ray, out RaycastHit hit, 100f)
    && LowPolyTree.TryGetPart(hit, out LowPolyTree tree, out TreePart part))
{
    if (part == TreePart.Wood)
        Debug.Log($"Chopped the {tree.Species} trunk");
    else
        Debug.Log($"Arrow stuck in the {tree.Foliage} leaves");
}
```

Wood is the trunk, branches, roots, sawn ends, a cactus's body, bamboo culms and mushroom stems and stalks; leaves are
the leaf clusters and shaped leaves (cubes, pyramids, columns, pads), fronds, needles, flowers, coconuts, golden fruit,
vines, moss, mushroom caps of every kind (morels, ink caps, trumpets, coral fingers, tiers) and their spots, and
crystals. A dead tree is all wood. A hit on a small plant's trigger box is its leaves (the whole plant is soft). Use it
for axes that only chop wood, arrows that stop in the canopy, footstep or
impact sounds, or birds that land on leaves. `TryGetPart` returns `false` for hits that are not on a tree's colliders.
(Trees made by an older version, with one collider on the whole drawn mesh, are told apart by the triangle the ray hit.)

## 5. Files, colours and regenerating

```
Assets/LowPolyTrees/Generated/
  LowPolyTreePalette.png      64 × 512 colour palette (point filter, no mipmaps, uncompressed)
  LowPolyTreeEmission.png     64 × 512 emission map: the light of the glowing colours, black everywhere else
  LowPolyTrees.mat            the one material every tree and plant uses
  LowPolyFruitPalette.png     64 × 1024 fruit palette: a ramp from unripe to rotten for each fruit, produce, stalk, leaf and flower
  LowPolyFruitEmission.png    the light of the glowing produce (the fruit palette's layout)
  LowPolyFruit.mat            the material of what small plants bear (the same lit shader, a little glossy)
  LowPolyFruit Comic.mat, LowPolyFruit Ink.mat, LowPolyFruitPalette Comic.png, LowPolyFruitEmission Comic.png
                              the comic fruit of trees and bushes, and the lines round them
  LowPolyTrees Comic.mat, LowPolyTrees Comic Ink.mat, LowPolyTreePalette Comic.png
                              the comic look (§10); the same three for Anime
  Meshes/Oak_01.asset …       one mesh per tree, with its collision meshes inside (Oak_01 Wood Collider, Oak_01 Leaves Collider)
  Meshes/AppleTree_01.asset   a fruit tree's mesh, with its other seasons (AppleTree_01 Blossom, … Winter) inside
  Meshes/Fruit/AppleTree_01 Fruit.asset …   its ripe fruit, shown in the editor
  Meshes/Ink/Oak_01 Ink.asset …   the lines of the comic and anime look
  Oak_01.prefab …             the prefabs
  Comic/Oak_01 Comic.prefab …, Anime/Oak_01 Anime.prefab …   the same trees in the other looks
  Herbs/Lavender_01.prefab …  the small plants, each group in a folder of its own: Herbs, Flowers, Wild Plants, Mushrooms, Vegetables
  Meshes/Herbs/Lavender_01.asset …  their meshes likewise (with their seasons and ready produce inside; no collision meshes)
```

**Changing colours.** Every face takes its colour from one 4 × 4 pixel block of `LowPolyTreePalette.png`: one row per
colour (bark, dark bark, birch bark and its marks, palm bark, the leaf greens of each species, needles, autumn orange,
red and yellow, maple red, snow, two blossom pinks, flowers, coconut, dead wood, cut wood, cactus skin, moss, bamboo,
redwood and world tree bark and leaves, golden fruit, mushroom stems, caps, gills and spots, golden willow, morel,
ink cap white and ink, chanterelle, coral pink, tiered violet, amethyst, aquamarine, lime and jade, the herbs' and
flowers' greens and petals, soil, ash, the fantasy orchard's barks and leaves, the glowing colours…),
sixteen shades from dark (left) to light (right). The baked shading (§2) picks the shade, so repainting a row
recolours that colour on every tree and keeps the shading. Paint the PNG in any image editor and every tree updates.
Keep it uncompressed with point filtering, or colours bleed into each other. The meshes also carry the same colours as
vertex colours, for shaders that prefer them.

**Fruit colours.** Every fruit takes its colour from `LowPolyFruitPalette.png`: one band of rows per ramp (red, green
and golden apples and their blush, pear, cherry, plum, peach, orange, lemon, coconut, the four berries, stalks, leaves,
the dry calyx of a berry, five petal colours and the flowers' hearts, and the produce of the nature pack - herb leaves
and flowers, garden flowers, mushroom caps and stems, roots, vegetables, the fantasy fruit), 32 steps from the first green of a fruitlet
(left) through colouring and ripe to overripe and rotten (right), in four shades from the underside to the top. The
fruit's ripeness picks the step, so repainting a ramp recolours that fruit at every stage of its life. Keep it
uncompressed with point filtering, like the tree palette. The comic fruit of trees and bushes have a palette of their own
with the same layout, `LowPolyFruitPalette Comic.png`: paint that one for them, and leave its filtering on *Bilinear* (their
skins run from colour to colour).

**Glowing trees.** The material has emission on, with `LowPolyTreeEmission.png` as its emission map: the same layout
as the palette, black except on the rows of the glowing colours, so only glowing trees light up and they still share
the one material with every other tree. The emission colour is white at an intensity of 2 (an HDR colour), so the
brightest faces are bright enough for **bloom**: add a Volume with a *Bloom* override (URP and HDRP) or the Post
Processing Stack's bloom (Built-in) to see the glow spread, most of all at night. Change the material's emission
colour to make every glowing tree brighter or dimmer; paint the emission map to change one colour's light. In HDRP the
emission is set to look the same whatever the camera's exposure. Trees marked *Static* also light their surroundings
in baked lighting.

**Upgrading.** A palette of the right size from a version with fewer colours gets the new colours the next time you
generate: they go into its rows that are still blank grey, and every other row, painted over or not, is kept (the report
says so). A palette from an older version of the trees with another size is replaced automatically, and the report says
so; colours painted into it must be painted again. The trees that were made for the old palette in that folder are
rebuilt from their Low Poly Tree settings (species, foliage, seed and detail), so they stay the same trees with the
right colours, under the same files and GUIDs.

**Render pipeline.** The material uses *Universal Render Pipeline/Lit* in URP, *HDRP/Lit* in HDRP and *Standard* in
the Built-in pipeline. If you change pipeline, run the generator again: it switches the material to the new pipeline's
lit shader and keeps your palette. A material you moved to a custom shader of your own is left alone.

**Running the generator again** updates the trees **in place**: the mesh assets and prefabs keep their files and GUIDs,
so scenes and other prefabs that use them keep working. Components and children you added to a prefab by
hand are kept; only the mesh, the colliders (the *Leaves Collider* child is added or removed to follow Leaves
Collision, and *Convex* is unticked) and the Low Poly Tree data are replaced - and on a fruit tree its seasons, fruit spots and ripe fruit mesh. Change the seed to get new shapes for the
same names. Your painted palette is kept unless you tick *Reset Palette Colours*. Switching the *Detail* and
generating again swaps every tree between High, Low and Ultra in place, the same way (names, GUIDs, sizes and
positions in your scenes stay; only the facets change).

## 6. Using the trees in your world

* **By hand:** drag prefabs into a scene. Tick *Static* on trees that never move, so lighting, batching and occlusion
  culling can use them.
* **With a placement or scatter tool:** anything that places prefabs works. The pivot is the trunk's foot and the
  mesh's lowest point is at y = 0, so put the pivot on the ground, turn each tree at random about the vertical and mix
  several variants and foliages so forests do not repeat. Fallen logs lie along their forward (z) axis: a tool that
  turns objects to follow a slope or a river lays them lengthwise.
* Place them as GameObjects (prefab instances) to keep the exact colliders on every tree and the trigger box on every
  small plant.
* A tool that measures a prefab's footprint should measure the trunk (from the mesh), not the colliders: they reach out
  along the branches, and over a mushroom's cap.

Snowy pines, firs and dead trees suit cold regions, palms coasts, acacias savannas, cacti deserts, autumn oaks, maples
and birches temperate forests, bamboo riverbanks and jungles, willows and golden willows lakes and parks, glowing
mushrooms, the other giant fungi and crystal trees swamps, caves and night-time fantasy forests, the cube, pyramid,
column and cloud trees stylized or voxel-style worlds, fruit trees orchards, farms and villages (orange and lemon
trees warm lands, coconut palms tropical coasts), berry bushes heaths, hedgerows and forest edges; bushes, stumps,
fallen logs and mushroom clusters fill the ground in between. Redwoods and world trees are giants (over 20 m): give them room, as landmarks or the old heart of a
forest. Of the nature pack, scatter grass tufts, ferns, daisies, dandelions and bluebells through meadows and woods,
poppies and sunflowers in fields, lavender, sage and rosemary on dry hills, mint by water, the mushrooms under
trees (morels at woodland edges, puffballs, ink caps and parasols in grass), reeds along shores and water lilies on the
water (their pivot is on the surface); the vegetables go in rows on farms and in gardens, and the magical herbs, glowcaps
and the fantasy fruit trees in fantasy lands and dark forests.

**Performance.** The trees share one material with GPU instancing enabled, so many copies draw cheaply. A static Mesh
Collider costs little until something comes near it. A High detail tree has about two and a half to seven times the
triangles of a Low one, and an Ultra tree about twice those of a High one; a small plant is a few hundred to a few
thousand triangles, with one trigger box. For very dense forests or mobile devices,
generate the trees at Low detail (or a Low set into a second folder for the most numerous trees), keep Ultra for trees
seen up close, and cull or swap distant trees with your own LOD or streaming system.

## 7. The showcase scene

**World ▸ Low Poly Trees ▸ Create Showcase Scene** (or the button in the generator window after
generating) opens a new, unsaved scene with an instance of every tree and plant prefab of the last folder generated
into (its subfolders too): one row per species, the small ones in front - the mushrooms, root rows, herbs and
flowers first, close together, then mushroom clusters, logs, stumps and bushes - and the tall ones behind (the redwoods
last), on a ground plane. If the folder has no trees yet, it offers to generate the defaults first. Glowing
trees show best with the light turned down (lower the Directional Light's intensity) and bloom on (§5). Press
**Play**:

| Control | Does |
|---|---|
| Right mouse button + move | look round |
| W A S D or the arrow keys | move |
| Q / E | down / up |
| Shift | faster |
| Left click | probe the colliders: a red marker lands where the ray hit, and the label tells the tree's name, wood or leaves, and the triangle. Foliage has no collider unless the trees were generated with Leaves Collision *All*, so a click on leaves goes on to the wood or the ground behind them |

**Showcase Scene ▸ Comic Trees** and **Anime Trees** show the trees in those looks.

The camera's **Low Poly Tree Showcase** component does this with either input backend (Input System or the old Input
Manager). Use it on any camera in your own scenes too. The scene is never saved for you: save it where you like or
close it.

## 8. Making trees from code

The builder is plain C#: it runs at runtime, in builds and on worker threads (only the `Mesh` and `GameObject` steps
need the main thread). A High detail tree takes about 0.1–0.5 s to build, a Low one 10–50 ms and an Ultra one about
twice as long as High; most of it is baking the shading, which spreads over the CPU's cores (except in WebGL builds,
which have no threads).

```csharp
Texture2D palette = LowPolyTreeFactory.CreatePaletteTexture();
Texture2D emission = LowPolyTreeFactory.CreateEmissionTexture();         // only needed for glowing trees
Material material = LowPolyTreeFactory.CreateMaterial(palette, emission: emission);

int seed = LowPolyTreeNames.VariantSeed(baseSeed: 42, TreeSpecies.Birch, variant: 0);
LowPolyTreeMeshData data = LowPolyTreeBuilder.Build(TreeSpecies.Birch, TreeFoliage.Autumn, seed,
                                                     TreeDetail.High);                              // any thread
Mesh mesh = LowPolyTreeFactory.CreateMesh(data, "Birch");                                          // main thread
GameObject tree = LowPolyTreeFactory.CreateTree("Birch", mesh, material, data,
                                                TreeSpecies.Birch, TreeFoliage.Autumn, seed,
                                                TreeLeavesCollision.SolidOnly);                    // the colliders
```

`CreateTree` adds the exact wood collider and, where the leaves collide, the *Leaves Collider* child.

A fruit tree made in code needs its fruit and seasons too (the generator does this for you):

```csharp
TreeSpecies species = TreeSpecies.AppleTree;
TreeFruit fruit = LowPolyTreeCatalog.Fruit(species);
LowPolyTreeMeshData data = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, seed, TreeDetail.High);
Mesh green = LowPolyTreeFactory.CreateMesh(data, "Apple");
GameObject apple = LowPolyTreeFactory.CreateTree("Apple", green, material, data, species, TreeFoliage.Green, seed);

var seasons = new List<LowPolyTreeFruit.FoliageMesh> { new LowPolyTreeFruit.FoliageMesh(TreeFoliage.Green, green) };
foreach (TreeFoliage foliage in LowPolyTreeCatalog.Foliages(species))    // the same wood and fruit spots in each
    if (foliage != TreeFoliage.Green)
        seasons.Add(new LowPolyTreeFruit.FoliageMesh(foliage, LowPolyTreeFactory.CreateMesh(
            LowPolyTreeBuilder.Build(species, foliage, seed, TreeDetail.High), "Apple " + foliage)));
Material fruitMaterial = LowPolyTreeFactory.CreateFruitMaterial(LowPolyTreeFactory.CreateFruitPaletteTexture());

var drawing = apple.AddComponent<LowPolyTreeFruit>();
drawing.Configure(fruit, LowPolyFruitBuilder.VarietyOf(fruit, seed), seed, TreeDetail.High, data.FruitPoints,
                  fruitMaterial, seasons.ToArray());
drawing.ShowFoliage(TreeFoliage.Blossom);
drawing.Show(looks);          // one FruitLook per spot: None, Flower, Fruit or Fallen, how grown, how ripe
```
`LowPolyTreeFactory.CreateColliderMesh(data, TreePart.Wood, name)` (or `TreePart.Leaves`) makes one of those collision
meshes for a setup of your own.

`LowPolyTreeCatalog` lists what there is: `Species`, `Foliages(species)` (the foliages a species comes in),
`Supports(species, foliage)`, `Pairs()` (every supported combination), `Defaults` (the default set), `DisplayName`,
`Description`, `HasSolidLeaves(species)` (mushroom caps and crystals) and `LeavesCollide(species, leavesCollision)`. `Build` accepts any combination; a foliage the species does not come in is coloured as near as it can.

The same seed gives the same tree everywhere, so in multiplayer only the seed needs to be shared.

## 9. Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| Trees are pink or magenta | the material's shader is missing (pipeline changed or package removed) | run **Generate Default Trees** again: it switches to the current pipeline's lit shader |
| Colours look blurred or mixed at face edges | the palette was re-imported with bilinear filtering or compression | select `LowPolyTreePalette.png`: Filter Mode *Point*, Compression *None*, Generate Mip Maps off (or tick *Reset Palette Colours*) |
| Colours are wrong after updating the package | an old palette with another layout | generate again: an outdated palette is replaced and the trees made for it rebuilt automatically (§5) |
| Glowing trees do not glow | no bloom, a bright scene, or a material made before glowing trees existed | generate again (it adds the emission map to the material), turn on bloom and look at night (§5) |
| Glowing trees glow too much in daylight | the emission colour's intensity | lower the intensity of the material's emission colour |
| "Non-convex MeshCollider with non-kinematic Rigidbody is no longer supported" | a Rigidbody was added to a tree | make the Rigidbody kinematic, or use a convex/primitive collider for physics-driven trees |
| Characters walk through the leaves; arrows fly through the canopy | by default only solid leaves (mushroom caps, coral, crystals) collide | generate those trees with Leaves Collision *All* (§3) |
| Characters cannot get close to a tree's trunk | *Convex* is ticked on its collider (a hull round the whole tree), or the prefab was made by an older version (its Low Poly Tree inspector says so) | generate again: the wood collider is exact and *Convex* unticked. On trees in a scene where it was ticked, click **Untick Convex** in the Low Poly Tree inspector (or right-click *Convex* ▸ *Revert*) |
| The collider is drawn only when *Convex* is ticked | Unity draws a mesh collider's lines only when it is convex, and *Convex* turns the collider into a hull | leave *Convex* off and select the tree: its exact colliders are drawn (Scene view *Gizmos* on, *Show Colliders* ticked in the Low Poly Tree inspector), or open the Physics Debugger (§3) |
| Errors in `LowPolyTreeBuilderTests.cs`: *cannot convert from 'TreeSwatch' to 'string'* | tests of an earlier version used an NUnit call that Unity's NUnit does not have. While any script has errors, Unity keeps running the scripts from before them, so the trees, generator and inspector stay the old ones | update to this version, then generate the trees again |
| Roots float on a steep slope | the pivot is at the trunk's foot, so roots on the downhill side hang over | sink the tree 0.1–0.3 m into the ground |
| `TryGetPart` gives the wrong part, or false on a tree | the prefab's Low Poly Tree data is out of date with its mesh or colliders | run the generator again for that tree |
| Generating takes long | High detail bakes the shading of up to 20,000 faces a tree, Ultra up to 40,000 | generate fewer variants at a time, or at Low detail; the result does not depend on the machine |
| Frame rate drops in a dense forest | many High or Ultra detail trees on screen | generate those trees at Low detail (same names, switched in place, §5) |
| Clicking in the showcase does nothing | the scene is not playing, or the Game view does not have focus | press Play, then click in the Game view |
| A fruit tree shows no fruit in Play mode | something called `Show` or `ShowNone` with no fruit, or *Show Ripe At Start* is off on its Low Poly Tree Fruit | call `ShowRipe()`, or tick *Show Ripe At Start* |
| Fruit look blurred or the wrong colour | `LowPolyFruitPalette.png` was re-imported with filtering or compression | Filter Mode *Point*, Compression *None*, no mip maps (or tick *Reset Palette Colours*). `LowPolyFruitPalette Comic.png`: Filter Mode *Bilinear* |
| Comic or anime trees and comic fruit are pink | the project does not use the Universal Render Pipeline | their shaders are made for URP; the classic trees work in every pipeline |
| No ink lines far away | that is meant: finer than a pixel they would only flicker | *Seen Up To* on the tree's Low Poly Tree Ink (0 = always) |
| The player cannot pick a herb, flower, mushroom or vegetable | its collider is a trigger, and the aim ray ignores triggers | let the ray hit triggers (`QueryTriggerInteraction.Collide`, or *Queries Hit Triggers* in the Physics settings) |
| Characters bump into a small plant | a collider was added to it by hand (the generator never removes one you added) | remove it: the plant's own collider is its trigger box |

## 10. The comic and the anime look

| Look | Tones | Shadows | Lines |
|---|---|---|---|
| **Comic** | a few flat ones, a little stronger than the classic colours | hard-edged and inky | black, as broad as a brush |
| **Anime** | bright and clear | teal and violet, never black; a warm light on the sunny side | fine, dark violet |

**The sets.** `Generated/Comic` and `Generated/Anime` hold a copy of every tree and bush of the default set. They are the same
trees: the same mesh in every season, the same colliders, the same fruit that grow and are picked. Only what they are drawn with
differs, so a copy is small (a prefab of a few kilobytes), and both looks share the mesh of the lines. Mix the sets, or
keep to one per world.

**Making your own.** Select tree prefabs of the generator in the Project window, or a folder of them (or trees in a scene), and use
**World ▸ Low Poly Trees ▸ Make Comic Copies of Selected Trees** or **Make Anime Copies of Selected Trees**; or tick *Comic Copies*
or *Anime Copies* in the generator window. The small plants (herbs, flowers, mushrooms, vegetables) can be copied, too. Doing it
again brings a copy up to date with its tree: its GUID, and what you added to it by hand, stay. When the generator makes a tree
again, its copies follow by themselves.

**Tuning them.** Every tree of a look shares its material:

| Material | Setting | What it does |
|---|---|---|
| `LowPolyTrees Comic`, `LowPolyTrees Anime` | Flat Tones | how many flat tones a colour has (0: as many as the palette, for soft steps) |
| | Of The Facet's Own Tone | how much of the baked shading (§2) shows |
| | Lightness In The Shade, Lightness In The Sun | how light the one and the other is |
| | Lighter Towards The Sun | how much lighter a face that looks at the sun is: this makes the facets stand out |
| | Light Along The Edges | a light rim against the sun |
| | Colour In The Sun, Colour In The Shade | a tint for each |
| `LowPolyTrees Comic Ink`, `LowPolyTrees Anime Ink` | Ink, Width In The World, At Most As Wide As | the lines' colour, how wide they are (metres), and how wide they get at most on the screen |
| `LowPolyFruit Comic` | The Lighter Patch, The White Spot, their sizes | the patch of light and the shine on a fruit |
| `LowPolyFruit Ink` | as the trees' ink | the line round a fruit |

Their colours are in `LowPolyTreePalette Comic.png` and `LowPolyTreePalette Anime.png`, laid out like the trees' own palette (§5) and
made from it: colours you painted into that one are carried over when they are first made. Paint into them to change one look alone.

**What it costs.** One more draw a tree, for its lines, up to about 60 m (larger trees further: *Seen Up To* on the tree's
**Low Poly Tree Ink**). The shaders are in `Resources/` (`LowPolyComicTree`, `LowPolyInk`, `LowPolyComicFruit`), written for the Universal
Render Pipeline: main light with its shadows, other lights, fog, glowing colours, Forward, Forward+ and Deferred(+).

From code: `LowPolyTreeLooks.TreeMaterial(look, palette, emission)`, `InkMaterial(look)`, `FillInk(mesh, corners, woodTriangles)` and the
`LowPolyTreeInk` component make a tree in a look at runtime; `LowPolyTreeLookMaker.MakeCopies(trees, look)` makes prefabs in the editor.
