# 10 — The Kitchen

**Scripts:** `Professions/Crafting/Core/CraftKitchen.cs` (the heat in a piece, the food profiles, the rates; pure C#),
`Professions/Crafting/Core/CraftHearth.cs` (the fire and the vessel over it), `Professions/Crafting/Core/CraftDish.cs` (what a dish is, serving),
`Professions/Crafting/Core/CraftFlavour.cs` (the seasonings, taste and the taster), `Professions/Crafting/Core/CraftSenses.cs` (what the cook hears,
smells and sees), `Professions/Crafting/Core/CraftEggsAndMilk.cs` (eggs, milk and fresh cheese), `Professions/Crafting/Core/CraftMeal.cs` (courses, and
what a dish does to whoever eats it), `Professions/Crafting/Core/CraftCookbook.cs` (the cookbook, feats and lessons),
`Professions/Crafting/Core/CraftSausage.cs` (the butcher's bench), `Professions/Crafting/Core/CraftKitchenView.cs` (the cook's screen and the steps),
`Professions/Crafting/Runtime/CraftStation.Kitchen.cs` (the station's kitchen), `Professions/Crafting/Runtime/CraftMealEffects.cs` (a meal's effects on
the eater), `Professions/Crafting/Runtime/CraftDishItems.cs` and `Professions/Crafting/Items/CookedFoodSO.cs` (dishes as items),
`Professions/Crafting/UI/CraftKitchenMode.cs` and `CraftSausageMode.cs` (the two work areas); the tests in `Tests/Professions/Crafting/`
(`CraftKitchenTests`, `CraftFlavourTests`, `CraftSensesTests`, `CraftEggsAndMilkTests`, `CraftMealTests`, `CraftCookbookTests`,
`CraftDishItemsTests`).

What a hunt or a harvest brings home - meat, fat, organs, blood, bones - and what a farm grows are cooked by hand over a wood
fire, and sausages are made at a butcher's bench. There is no recipe and no "cook" button: the cook hangs a pan, a grill or a
pot over the fire, feeds the fire, raises and lowers the vessel, turns the meat, lids and stirs the pot, and serves when they
judge it ready. The heat is worked out as it really goes through the food, layer by layer, and the dish is named and valued by
what the heat did: how far it got into the middle, the colour of the faces, what melted out, what dissolved into the water,
and whether the germs and parasites lived through it.

Food is seasoned and tasted as well. Salt, herbs, spices, honey, vinegar, kelp, mushrooms, fat and milk come from the bag (or
the kitchen's own salt and dripping) and go onto a piece or into the pot; the cook tastes as they go, and a dish is named and
judged by how it tastes as well as by how it is cooked. The cook notices what a cook notices - the sizzle dying to a crackle, the
smell of browning, a pot about to catch - as finely as their practice allows. Eggs are boiled, fried, poached, scrambled or made
into an omelette; milk skins, boils over and curdles, on purpose into fresh cheese. Every dish is a course that does something
for whoever eats it, and every dish goes into the cook's cookbook, with feats to earn and lessons to learn.

## Setting one up

* **Professions ▸ Crafting ▸ Create Station ▸ Kitchen (hearth, butcher's bench, cold box)** puts a kitchen in the scene: a
  hearth with a crane and trammel, a butcher's bench with its grinder and stuffer, and a cold box (primitives - replace them
  with your own art). A **complete workshop** and the **test station** have a kitchen too.
* Or tick **Kitchen** on any Craft Station (its *Kitchen* header):

| Setting | What it does |
|---|---|
| Kitchen | The station has a hearth (the *Hearth* work area). |
| Butcher's Bench | Sausages can be made here (the *Butcher's bench* work area). On by default. |
| Cold Box | The bench can chill the mix. On by default. |
| Larder | The hearth keeps its own salt and dripping (rendered fat), free to use. On by default. Off: every seasoning comes from the cook's bag. |
| Kitchen Pace (1-60, default 10) | Kitchen time runs this many times faster than real time. **A pace for play, not a measurement**: at 10 a steak takes about a minute of real time or less, a stock of bones half an hour or more. |

* **Instruments:** a station with a **Thermometer** shows degrees on both screens (the vessel, the water, the middle of a
  piece, the mix on the bench). Without one - the kitchen preset has none - the cook goes by what can be seen and felt: the
  colour of the embers and of the faces, a drop of water flicked on the pan, the give of a piece when pressed, cutting it open.
* **Wood:** the fire burns wood from the cook's bag (the first fuel of the Crafting Database that burns any wood - the stock
  *firewood*), unless the station's fuel is free (a test station).
* **Water:** pouring water into the pot needs the station's **Water Source**.

## What can be cooked

The kitchen takes from the bag what the game's own data calls food; nothing is listed by hand.

| From the bag | At the hearth |
|---|---|
| Harvested **meat, fat, organs and blood** that the Harvest Database calls food (edible, or used as food: blood is never eaten raw but makes black pudding) | in the pan, on the grill or in the pot |
| Harvested **bones** | in the pot only: their collagen makes broth |
| Farm **produce** (roots, leaves and flowers, fruit) and **grain** | produce anywhere it fits; grain in a pot of water |
| A **raw sausage** from the butcher's bench | in links |
| **Eggs** of the farm's birds (as real eggs weigh: a hen's about 50 g out of its shell, a duck's 70 g, a goose's 145 g - USDA FoodData Central's portions) | whole in a pot of water; cracked into the pan or into water; beaten in the pan or into water |
| **Seasonings** (see *Seasoning and tasting*): salt, herbs, spices, honey, vinegar, kelp, mushrooms, cooking fats | onto a piece or into the pot; one that is food in its own right can also be laid on as a piece |
| **Milk** | poured into a pot as its liquid, not laid on |
| Cleaned **intestines** | not food: they are casings, laid out at the butcher's bench |

Refused, with the reason: hides, scales, horns, claws and teeth; organs the Harvest Database does not call food (a stomach,
the lungs, a spleen, a bladder, a brain, eyes, the gall bladder, the adrenal glands); tendons not marked as food; anything already
cooked; poisonous plants as seasonings (nightshade, mandrake, bitterroot, dreamshade, poppy, wormwood, comfrey - they are not
offered in the seasoning list either).

Each copy keeps its own value. A harvested piece's quality, marks and freshness go into the dish. A farm crop's own value is
read the same way: its quality, a rotten crop as spoiled, an overripe one as turning. A copy that was gut-shot, contaminated or
spoiled brings germs with it (two more tenfold of them, `CraftKitchenServe.SoiledGerms`) that only the heat can kill; a salted,
smoked or dried piece brings fewer (`KeptGerms`). Poison and taint stay whatever the heat does.

## At the hearth (Cookery → Hearth)

1. Choose **Pan**, **Grill** or **Pot** and **Hang it over the fire**. The hearth is yours until you stop.
2. **Add wood** (an armful, 1.5 kg). The fire flares up within a minute or so and dies down over a few; it holds at most 8 kg
   and burns up to 2.2 kg an hour; its embers glow up to about 850 °C.
3. **Raise** and **Lower** the vessel (5 cm a step, from 5 to 45 cm over the embers), or scroll over the vessel or the notch bar
   of the trammel. Low is hot, high is gentle.
4. Choose the food, how many copies (1-20, cooked as one piece) and the cut - **whole**, **thick**, **slices**, **thin**,
   **diced**, and for eggs **cracked** or **beaten** (a sausage goes on as links; an egg left whole stays in its shell) - and
   **Lay it on**. The pan holds what lies flat in it.
5. Work it:
   * **Turn** a piece (or drag it upwards); **Rest / back on** lifts it onto the board or puts it back (or drag it there);
   * **Flick water**: on a cool pan the drop sits, then sizzles, then skitters on a hot one;
   * **Press**: how the piece gives tells how done it is, as finely as your Cookery practice feels it - a novice feels only
     soft, springy or firm; from a quarter of the way to mastery rare, medium and well done apart; from 0.6 every step;
   * **Cut open**: look inside (and let some of the juice out);
   * the pot: **Lid on / off**, **Pour water** (0.5-4 litres; it holds 6), **Stir** - a thick pot catches on the bottom if left
     unstirred longer than 90 seconds of kitchen time; **Skim** the scum (and the skin on milk); **Drain** pours the water off and
     holds back what is in it (and takes with it what the water had taken: salt, savour, gelatine, the fat on top, scum);
   * the pan has a cover too (**Lid on / off**): its steam sets the top of what lies in it - how a fried egg's top sets;
   * **Season**: choose a seasoning and an amount (half a gram to a litre) and **Season it** - onto the picked piece, or with no
     piece picked (click beside the pieces), into the pot's liquid (on a pan or a grill, over everything on the heat). Most of
     what is sprinkled on a piece stays on it (85 %, a tuning value); honey on a piece glazes it; a cooking fat greases the pan
     or the pot instead; milk is poured into the pot;
   * **Taste** the picked piece, or the whole pot; **Salt to taste** (an expert's way) tastes and salts in one go;
   * **Cookbook** shows your cookbook in the panel (press it again to go back).
6. Serve it:
   * **Serve it**: the picked piece, as one dish;
   * **Serve the pot**: everything in it, in bowls of 0.4 kg - a **stew**, a **soup** (more than twice as much water as
     solids), a **broth** (bones only) or a **porridge** (grain that has soaked);
   * **Pour off the fat**: what ran out of the meat, in jars of 0.2 kg.

**Take all off** ends it: the food on the fire was never taken from the bag, so it is still there, raw, as it was.

The screen shows the fire by the colour of its embers, the wood left, the hook's height, the water and fat in the vessel (the
milk in it, and whether it has split), each piece browning face by face, what you saw when you cut it open, what you notice (up
to three cues, the most pressing first and in bold when they ask for action now), what is open in your spice box, and the
kitchen clock (with its pace). Degrees only with a thermometer.

## Seasoning and tasting

**The spice box.** A seasoning chosen from the bag is opened into the cook's spice box a copy at a time - a copy gives its own
weight (a 50 g pouch of salt, 50 g; a 1 kg jug of milk, a litre) - and only what is used comes out of the box. The box holds up
to 12 kinds and 2 kg of each. It stays at that hearth for the cook while they are in the game - when they change the vessel,
close the window or walk away - and goes when they leave the game: what was opened has left the bag for good. What is open shows
in the seasoning list as *open* and on the screen. With a **Larder** the kitchen's own salt and dripping are free and always at
hand.

**Measuring by hand.** The hand gives as true a measure as the cook's Cookery practice: a novice's is up to about a third off
either way, a journeyman's a sixth, a master's true (`0.35 × (1 - practice)^1.5`, a tuning spread) - and never more than the
jar holds.

**The seasonings** (`CraftSeasonings`) are matched by the item's name - exactly, or with a plain word in front such as *dried*
or *fresh* - or by its crop's or animal product's id, so *Saltpetre* or *Void Salt* is never salt:

| Seasoning | What it brings |
|---|---|
| Salt (rock, sea, table, coarse) | salt |
| Sea water | 3.5 % salt |
| Honey (wild honey, honeycomb) | about 82 % sugar (USDA FoodData Central); glazes a piece |
| Vinegar | 5 % acetic acid (table vinegar runs 4-8 %); it goes with the steam, if more slowly than the water |
| Sourfruit | fruit acid |
| Fire pepper (chilli), ginger, dragontongue, emberroot | heat and scent; *warming* |
| Sage, clover, nettle | a herb's scent |
| Silverleaf, moonbloom | scent; *mana* |
| Chamomile, lavender | a flower's scent; *calming* (too much lavender or rose tastes soapy) |
| Rose, marigold | a flower's scent |
| Frostmint | a cool scent; *cooling* |
| Mushrooms | savour: glutamate with the nucleotides that make it taste far stronger |
| Kelp | savour (kombu's free glutamate is 1.6-3.2 % dried, the Umami Information Center's tables; this fresh kelp is taken at a quarter of that) and a little salt |
| Tallow, butter, suet, dripping | fat for the pan or the pot |
| Milk | the pot's liquid (see *Milk and fresh cheese*) |

**What food brings, and what cooking does to it.** Food tastes of something before it is seasoned (rounded table values: lean
meat's own sodium, about 60 mg in 100 g; the sugars of carrot, cabbage, tomato, apple and grapes from USDA FoodData Central; free
glutamate from the Umami Information Center's tables; a whole egg's sodium about 140 mg in 100 g). Salted, smoked, dried and
pickled food brings the salt it was kept in (pickles their vinegar too). In a pot, salt, sugar, acid and savour pass between the
liquid and what is in it until they are even - half the way in a quarter of an hour for 2 cm dice at the boil, four times as long
for a piece twice as thick, half as fast for every 25 °C cooler (tuning values in the shape of diffusion) - so a potato boiled in
salted water comes out seasoned, salt meat boiled gives its salt up, and nothing is made or lost. Water that boils off leaves its
salt behind: a pot boiled down grows saltier. Scents fade in the heat, each at its own half-life at the boil and three times
slower under a lid (a herb added late keeps its scent); a herb scorched above 160 °C turns bitter. Browning gives roast, browned
sugar caramel, char bitterness. Glutamate with nucleotides tastes several times stronger than either alone (Yamaguchi 1967): why
meat with mushrooms, or kelp in a broth, tastes so savoury.

**The taster** (`CraftFlavour.Judge`) judges a mouthful per kilogram of the dish as it is eaten:

| | The bands |
|---|---|
| Salt, savoury food (g/kg) | full marks from 6 to 12 (the usual 0.6-1.2 % of soups and cooked meats); flat below about 3, salty past 12.5, far too salty past 18, inedible at 30 |
| Sugar, a sweet dish (g/kg) | full marks from 90 to 180; sickly past 250; a pinch of salt (about 1.5 g a kilo) wakes the sweetness |
| Acid (g/kg) | a little lifts rich or sweet food; past about 6 (10 in a sweet) it is sour |
| Heat (units per kg) | warm from 0.3, hot from 1, fiery from 2.5 |
| Scent (units per kg) | comes through from 0.25; drowns everything from 3 |

The bands are tuning values set to those culinary ranges. The worst fault names the dish (*over-salted*, *sour*, *bitter*,
*fiery*, *sickly-sweet*, *perfumed*, *soapy*), the seasonings that come through name it too (*venison stew with sage*), its
description says how it tastes, and the taste weighs on its score.

**Tasting.** **Taste** tells what it is like, as finely as the cook's practice tells it: a novice only the worst of it ("Bland.",
"Salty!"); from a quarter of the way to mastery what it wants ("It wants a little more salt; the sage comes through"); from 0.6
by how much ("It wants about 4 g more salt"; "About 5 g a kilo too salty: about 0.6 kg more water or food would bring it back").
Raw flesh is not tasted: a piece only once its germs are dead (a bird, a carrier of trichinae or blood once cooked through), a pot
with raw meat in it only once it is near a simmer (70 °C), bone and hard grain not at all. **Salt to taste** (from 0.6 practice)
tastes and salts in one go, up to the middle of the well-seasoned band (9 g a kilo; a pinch in a sweet dish), and leaves food that
is salty already alone - salt cannot be taken out of a dish, only spread thinner, with water or more food.

## What the cook notices

The screen tells what the cook hears, smells and sees at the hearth (`CraftSenses`). Every cue is read off what the heat model is
doing - nothing is a timer:

* **Sound**: a wet face on a hot pan sizzles as its water boils off, loud while it is wet, dying to a crackle as a crust dries it;
  water hitting hot fat spits; fat dripping onto the embers flares; a pot ticks, simmers, boils and, lidded at a hard boil, rattles.
* **Smell**: browning meat smells savoury, sugar of caramel; char smells sharp before it shows; smoking fat stings; a pot catching
  on the bottom smells burnt before it tastes so; herbs and meat scent the steam.
* **Sight**: steam; the water still, trembling, simmering or boiling; fat shimmering before it smokes; scum; the water running
  low; meat greying in a pan too cool to brown it; beads of juice on an unseared top face once the heat has come through (time to
  turn it); an egg setting from the edges; milk frothing up, skinning over, curdling.

Practice decides what is noticed: a novice notices what is loud, smoking or burning; from 0.25 the quieter cues and what they
mean; from 0.6 the heat they tell, to some ten degrees. The bands are tuning values set to kitchen experience: fat shimmers some
20-30 °C below its smoke point, poaching water trembles at about 70-85 °C, a simmer is about 85-99 °C.

## Eggs

To the heat an egg is a piece like any other: its middle is the yolk, the rest the white. What the heat does is McGee's (*On Food
and Cooking*, 2004, chapter 2): the white starts to set at about 62 °C and is firm by 80 °C; the yolk thickens from about 65 °C
and sets at 70 °C; held hotter and longer the white turns rubbery and the yolk dry and crumbly, ringed grey-green where the iron
of the yolk meets the sulphur the hot white gives off.

| The cut | Where | What comes out |
|---|---|---|
| **Whole** (in its shell) | a pot of water | *soft-boiled*, *jammy boiled*, *hard-boiled*, *overcooked hard-boiled* (the green ring). A hen's egg from a cold larder lowered into a boiling pot is runny at about six minutes, jammy at seven to eight, hard from about nine, overcooked after a quarter of an hour - calibrated to Serious Eats' timings for eggs from the fridge. Pressing a boiled egg tells nothing (a practised cook knows how long it has been in): lift one out and cut it |
| **Cracked** | the pan, or water | In the pan *sunny-side-up*: the top of the white sees no heat but what climbs up through the yolk, so a film of it stays clear unless the pan is **covered** (the steam sets it) or the egg is **turned** (*over-easy*, *over-medium*, *over-hard*). A dry pan (less than about a teaspoon of fat) sticks and tears it; hot fat gives it crisp, lacy edges. In water *poached*: at a bare simmer - half a minute of a hard, rolling boil tears the white into rags - and a splash of vinegar (about a spoonful to a litre) keeps it neat |
| **Beaten** | the pan, or water | Stirred at least twice as it sets, *scrambled eggs*: soft and creamy curds over a gentle heat, then tender, dry, and rubbery and weeping once all of it has passed about 85 °C. Left flat, an *omelette*, golden underneath. In water, *poached egg ribbons* |

An egg can be tasted only once its white has set and its germs are dead; served sooner it is *underdone*, and like any dish whose
germs lived through the heat it makes whoever eats it ill.

## Milk and fresh cheese

Milk is poured into a pot as its liquid: choose it in the seasoning list (up to a litre a go). Its make-up is the USDA's (FoodData
Central, whole milk: about 88 % water, 3.3 % fat, 3.2 % protein - four fifths of it casein - and 4.8 % lactose, about a fifth as
sweet as sugar); what heat and acid do is McGee's (*On Food and Cooking*, chapter 1). Once a quarter or more of the pot's liquid
is milk:

* left unstirred above about 70 °C a **skin** forms (in about two minutes at a simmer; a lid slows it): **Skim** lifts it off,
  **Stir** stirs it back in;
* at a rolling boil it **froths** up and, some twenty seconds later, **boils over**, spilling about 15 % of the pot (a lid
  doubles the pace): stir it, and keep it below the boil;
* it catches on the bottom like any thick pot;
* with **acid** it **curdles**: about 1.5 g a kilo of milk does it fully - two tablespoons of 5 % vinegar to a litre, the fresh
  cheese recipes' measure - and a third of that not at all; hot enough from about 75 °C, fully by 88 °C (the recipes heat to
  85-90 °C); the curds gather within about twenty seconds.

Curdled on purpose, milk alone makes **fresh cheese**: **Drain** strains the curds from the whey (about 130 g of curds from a
kilogram of milk: acid-set fresh cheese yields some 120-150 g a litre), salt them if you like, and **Serve the pot** - *fresh
cheese* (*fresh goat's cheese*, *fresh sheep's cheese*) in 100 g portions, a main course. Curdled by accident, with food in it,
the milk splits: a *curdled* soup or stew of grainy curds in thin whey. A pot whose liquid is at least 30 % milk makes a *milk
porridge*, a *creamy* soup, a stew *with milk*.

## The physics

Every number below is either a measurement (it says where from) or a tuning value (it says so).

* **A piece** is a slab the heat crosses from both faces, in 11 layers solved implicitly (a backward-Euler finite-volume scheme:
  stable at any step). A wet face is held near the boil by its film of water until it dries - why a crowded, wet pan greys meat
  instead of browning it - and a dry layer becomes crust.
* **The vessel:** the embers radiate to it (a disc's view factor R² / (R² + H²), emissivity 0.7); a 26 cm cast-iron pan of
  2.4 kg; contact from pan to meat 350 W/m²K dry, 500 greased; water 300 still, 500 simmering, 800 at a rolling boil; frying
  fat 450 (all tuning values in the range reported for contact frying and boiling). Water never passes the boil while there is
  water; fat in a dry pot does (frying); a pot boiled dry scorches.
* **Browning** (the Maillard reaction): an Arrhenius rate of 100 kJ/mol (within the reported range) set to brown a dry surface
  well in two minutes at 150 °C (tuning). **Charring**: 150 kJ/mol, black in a minute at 230 °C (tuning).
* **Germs:** the USDA FSIS "Appendix A" (1999) table for cooked beef - a 7-log kill in 12 minutes at 60 °C, tenfold faster for
  every 5.56 °C; nothing below 50 °C. A bird's germs take 2.5 times as long at the same heat (a rounded tuning value from the
  USDA's 74 °C for poultry against 70 °C for beef).
* **Trichinae:** fitted to the US rule for pork (9 CFR 318.10): 21 hours at 49 °C, 30 minutes at 54.4 °C, 2 minutes at 58.9 °C,
  1 minute at 60 °C (tenfold for every 3.7 °C). Carriers: pig, boar, bear, wolf, cerberus, hydra.
* **Doneness** from the hottest the middle has been (common culinary temperatures): blue 40-49 °C, rare 49-54, medium-rare
  54-58, medium 58-63, medium-well 63-68, well done from 68.
* **Juice** squeezed out as the proteins set (Tornberg 2005, *Meat Science* 70: myosin from 40-50 °C, collagen shrinking near
  60-65, actin near 70-80), a rounded table up to about a third by 80 °C. **Connective tissue** dissolves above 60 °C: half in
  an hour and a half at 90 °C, twice as long for every 8 °C cooler (tuning, from the usual braising times).
* **Fat** melts out from about 45 °C, fastest at the boil (tuning: half of 2 cm dice in 40 minutes). **Bones** give their
  collagen to the water above 70 °C (tuning: half in three hours at 95 °C; fresh bone about a fifth collagen). **Grain** soaks up
  about 2.2 kg of water per kg.

## What comes out

A dish is named by what happened to it - *medium-rare pan-fried venison backstrap*, *charred grilled pork shoulder*, *seared
raw bear haunch*, *venison stew with potato*, *rich venison bone broth*, *barley porridge*, *pork cracklings*, *rendered lard*,
*blood pudding*, *burst poached sausage* - with a description of how it looks and what it is like inside.

* The cooking's **score** (0-1) weighs what a cook cares about: tender, juicy, tasty, not burnt, cooked enough - and how it
  tastes. Each copy's quality is its raw quality × (0.4 + 0.6 × score).
* The name and the description carry the taste: *over-salted pan-fried venison backstrap*, *venison stew with sage and fire
  pepper*, "Well seasoned. Warm with fire pepper. Deeply savoury."; the tooltip lists the dish's course and what eating it does.
* Cooked food sates a quarter more than raw (`CookedFood`, a tuning value: cooking makes food more digestible). A cooked dish
  keeps 2.5 times as long as its rawest ingredient, rendered fat 40 times (tuning values).
* **The fat is counted once.** What the heat runs out of a piece takes its share of the food with it, by the Atwater factors
  (9 kcal a gram of fat, 4 of protein): into the pan, or into a jar when it is poured off. A jar of rendered fat sates more than
  the tissue it ran out of, weight for weight (lard about 1.2 times), and the jars and the cracklings together never sate more
  than the lard would have cooked whole.
* Germs that lived through the heat mark a copy as unsafe: eating it makes you sick (you lose health over a while; with the
  injury system on it may also give food poisoning). Undercooked flesh of a carrier may give **trichinosis** (with the injury
  system on). Both say so on the item.
* Two dishes cooked alike are the same item and stack.

## Meals: what a dish does

Every dish is a **course**, by what is in it - no recipe decides it: flesh, eggs and fresh cheese are a *main course*; grain,
roots and greens a *staple*; a soup or a broth a *soup*; fruit, or anything honeyed with little flesh in it, a *sweet*. A stew is
a main course when a quarter of it is flesh. Eating a dish gives its course's effect, and its taste and its seasonings add
theirs:

| Effect | By default | Why |
|---|---|---|
| Main course | +15 % from every gain of health, and hunger 25 % slower, for 15 minutes | protein is the most satiating nutrient and fat slows the stomach's emptying (Paddon-Jones et al. 2008, *Am J Clin Nutr* 87:1558S); tissue is rebuilt from protein |
| Staple | +20 % from every gain of stamina for 10 minutes | starch refills the glycogen that muscles work on (Burke et al. 2011, *J Sports Sci* 29:S17) |
| Soup | 8 points of body heat over 5 minutes | a 0.4 kg bowl at 60 °C brings about 40 kJ into a body at 37 °C |
| Sweet | 10 sanity over 5 minutes | comfort |
| Delicious (a taste from 0.6; all of it from 0.9) | 12 sanity over 10 minutes - not again from the same dish while its delight still runs, and at most 3 delights at once | sensory-specific satiety: the second plate never tastes like the first (Rolls et al. 1981, *Physiol Behav* 27:137) |
| Salty (from 12 g a kilo; all of it at 25) | thirst 30 % faster for 10 minutes | salt raises the blood's osmolality, which is what thirst answers |
| Warming (fire pepper, ginger, dragontongue, emberroot) | 12 points of body heat over 10 minutes | capsaicin and gingerol act on the heat receptor TRPV1 |
| Cooling (frostmint) | 12 points of body heat taken away over 10 minutes | menthol acts on the cold receptor TRPM8 |
| Calming (chamomile, lavender) | 15 sanity over 10 minutes | the calming herbs of folk medicine (the trials show modest effects) |
| Mana (silverleaf, moonbloom) | +25 % from every gain of mana for 10 minutes | the world's own mana herbs |
| A full meal: a main course, a staple, a soup and a sweet, each eaten while the others still run | 15 sanity and +10 % from every gain of health for 15 minutes | |

Every size is a tuning value for the game, not a measurement: they are the **Crafting Database**'s *Meals* settings (untick
*Enabled* and dishes only feed and slake, as before). A dish records only what it is (its course, its taste, its salt, its
virtues), so the settings can be changed without changing a single dish. A smaller portion's effects last less (down to a quarter
of the time; a soup is measured by its bowl); a copy gives them at its quality's strength, a sickening one far less. Effects of
the same name refresh instead of stacking. They run where the status rules run (the server) and are saved with the character like
any other timed effect.

## The cookbook, feats and lessons

Every dish served goes into the cook's **cookbook** (in their crafting journal, so it is saved with the character), filed under
its kind - *grilled venison haunch*, *carrot soup*, *fresh cheese* - with how often it was served and the best one yet: the first
of a kind and a new best are announced. **Cookbook** on the hearth's screen shows it.

**Feats** (29) are done once and kept - real technique, and the odd honest failure: *The perfect sear* (rare or medium-rare under
a golden-brown crust, nothing burnt), *Low and slow* (a tough cut cooked until its gristle melted), *Golden cracklings*, *Blood
pudding*, *Nose to tail* (an organ cooked well and safely), *Cooked through* (a carrier of trichinae cooked until none could
live), *Tender-crisp*, *Plump and whole* (a sausage cooked through without bursting), *Clear as amber* (a rich broth skimmed and
simmered clear), *Hearty stew* (three different things or more), *Saved the pot* (tasted too salty, and put right), *Seasoned to
taste* (a dish a taster can hardly fault), *The taster's spoon* (a pot tasted three times as it cooked), *Fire in the belly*,
*Cool as frost*, *Calm in a bowl*, *A mage's supper*, *Sweet tooth*, *Burnt offering*, *The perfect egg* (a white set all through
round a runny or jammy yolk), *Soft and creamy* (scrambled eggs), *Cheesemaker*; and for the book itself *First dish*, *A cook's
tour* (10 kinds of dish), *A banquet's worth* (25), *A spice box* (5 seasonings tasted in your own dishes), *The spice road* (10),
*Four courses* and *Signature dish* (one dish served ten times, the best of them excellent).

**Lessons** (20) are insights in the crafting journal, each taught once, when the cook makes the mistake, in kitchen science with
the usual published numbers: germs (70 °C at the centre for two minutes, the UK Food Standards Agency's rule), trichinae (71 °C,
the USDA's), carry-over heat, charring, why a wet surface cannot brown (the Maillard reaction is quick above about 140 °C),
collagen, overcooked lean meat, mushy vegetables (pectin), a burst sausage, too much salt, scum, a stock clouded by a hard boil, a
scorched pot, fat past its smoke point (about 190 °C for lard and tallow), the same dish twice (sensory-specific satiety), the
green ring of an egg boiled too long, rubbery eggs, the runny top of a fried egg, milk boiling over, milk curdling.

**Practice.** Cookery is a crafting discipline like smithing or alchemy (the journal shows it, and what it gives). A served dish is
finished work: `per item × (0.5 + score) × work × 1 / (1 + times served / repeats halve)` - the crafting mastery's own rule for
items - where a piece is a quarter of an ordinary item's work and a pot three to seven tenths, by how many different things went
in and how many bowls it gave (tuning values); each new feat teaches like an insight. Variety teaches; the same quick dish again
and again does not. Practice is what makes pressing tell doneness finely, tasting tell how much, the senses read the hearth and
the hand measure true.

## The butcher's bench (Cookery → Butcher's bench)

1. **Lay it out**: lean meat, fat, blood and grain, and the casings (cleaned intestines). Up to 8 parts.
2. **Make it a batch**. From now on nothing more is laid out.
3. Keep it cold: **Into the cold box** chills the mix toward 3 °C (a time constant of ten minutes of kitchen time). Every pass
   through the grinder and every round of kneading warms it; above about 7 °C the fat begins to smear instead of cutting clean,
   freely at 14 °C, and the sausage turns out greasy and crumbly (charcuterie practice keeps the mix below about 4 °C).
4. **Grind**: drag round the grinder's crank - at least two turns. Cranking fast is quick but warms the mix more (two turns a
   second is the full speed, a tuning value). The coarse plate (about 8 mm holes) once, then the fine one (4.5 mm) if you want.
5. **Weigh in the salt** (0-5 %; about 1.5-2.2 % is the usual measure): too little and the meat does not bind, too much and it
   is harsh.
6. **Knead**: strokes back and forth over the bowl (up to 60 a round). With salt the meat's proteins come out and the mix turns
   sticky and holds together; without salt it does not.
7. **Stuff**: hold the stuffer's handle - the pressure rises (0.3 a second, a tuning value) - and let go. The meter's bands are
   the bench's own: loose below 0.45 (air pockets), good to 0.8, tight to 0.9, and above that the casing **bursts**. A casing
   filled tight can also burst later, when its inside boils on the fire. One casing holds about 4 kg.
8. **Twist into links** of 60-300 g, then **Done**: raw sausages go into your bag, named by their meat. Cook them at the hearth.

A **blood sausage** is blood, fat and grain stirred together and stuffed, never ground; poach it gently. A test station shows
quick buttons that do each step as a steady hand would (no hands are checked there).

## Items, saving and the network

* **Food stays in the bag while it cooks** - it is only spoken for. Serving takes its copies and gives the dish in the same
  frame; if the food is no longer there (eaten, dropped, traded) the piece comes off the fire. Stopping, walking away or
  leaving the game leaves it raw in the bag; nothing is doubled or lost by a crash. The only exception: once fat has been poured
  off, the pieces it came from were taken with it - if the cook then leaves, those pieces are served as they are and set down at
  the station.
* **Dishes are runtime items**: `dish:` and 32 hex characters, the hash of the dish's definition (`CraftDish`), made as a
  `CookedFoodSO` that looks like its main ingredient. A client that meets an unknown dish asks the server for its definition
  and takes it only if it hashes to the id. A character's save carries the definitions of its dishes; the world's file keeps
  those of the dishes in chests, on the ground and in packed bags (the part `dishes`, written in the last phase of each world
  commit).
* The kitchen keeps nothing in a store of its own, so it works with a character database without **Allow Unordered Flows**.
  The cookbook is part of the crafting journal (`CraftJournalData.kitchen`) and is saved with it; an older journal starts with an
  empty one, and a hand-edited one is put right when it is read (unknown feats dropped, at most 80 kinds of dish and 40
  seasonings kept). The spice box is kept by the station, not saved: it lasts while the cook is in the game.
* **Multiplayer:** the server runs the fire and the food. Each step is one bounded request (the guard clamps the hook's
  height, the litres, the chill minutes, the salt, the strokes, the pressure, the cut, the piece seasoned or tasted, and the
  amount of a seasoning - half a gram to a litre), and the cook's screen is sent to them four times a second, only when it
  changed (it carries what the cook notices, the spice box and the milk). The steps *Season*, *Taste*, *Salt to taste*, *Skim*
  and *Drain* were added at the end of the list of steps, so the numbers of the older ones keep their meaning. What a hand
  measures, what a taste tells and what the senses notice are worked out on the server from the cook's own practice.

## Tuning values

Not measurements, and meant to be tuned: the kitchen's pace (10), the fire's numbers (850 °C embers, 2.2 kg an hour, 1.5 kg an
armful), the contact and convection coefficients, the browning and charring calibrations, collagen, rendering, gelatine and
soaking times, the poultry factor, the score weights, the sating (+25 %) and keeping (×2.5, ×40) factors, the bench's warming
per pass and per stroke, the crank's full speed (2 turns a second), the stuffer's pressure rise (0.3 a second) and bands, and a
casing's 4 kg.

And for taste, eggs, milk, meals and the cookbook: the seasonings' sensory units (bitterness, heat, scent) and scent half-lives,
the taster's bands, how fast taste passes between a piece and its pot, the share of a sprinkle that stays on a piece (85 %), the
hand's spread, the senses' bands, the egg's tuning heats (a yolk whose middle is below 62 °C still runs, one whose middle reaches
90 °C is overcooked, beaten egg rubbery from 85 °C), two stirs to scramble, a teaspoon of fat against sticking, half a minute of a
hard boil to tear a poached white, the vinegar that keeps it neat, milk's skin, froth, spill and curdling times and the edges of
its acid, the cookbook's thresholds and work shares, and every effect of a meal (the Crafting Database's *Meals*). The measured
numbers each say where they come from: the egg and milk heats (McGee), the eggs' weights and milk's make-up (USDA FoodData Central),
the boiling times they are calibrated to (Serious Eats), the sugars, salts and glutamate of food (USDA, the Umami Information
Center), the acid that curdles milk (the fresh cheese recipes' measure).

## Limits

* One vessel per cook at a station, up to 12 pieces on it; 8 parts on the bench.
* No oven, baking, spit roasting or smoking at the hearth. Keeping food (salting, smoking, drying, a larder) is the Harvesting
  system's **Preserving Storage**; its *Cooking Pot* preset stays what it was - a container that treats what is put in it over
  time - and the hearth is the hands-on way to cook.
* The spice box holds 12 kinds and 2 kg of each; one seasoning step adds at most 200 g (a liquid, a litre). The cookbook keeps 80
  kinds of dish and 40 seasonings; at most 3 delights run at once.
* Only the seasonings in `CraftSeasonings` are known (matched by item name); a new herb or spice is one line there.

## Tests

The pure C# suites (125 tests) were run outside Unity, against the same files; `CraftDishItemsTests` runs in the Editor.

* `CraftKitchenTests` (38 tests, pure C#; run outside Unity): the heat that goes in is the heat the piece holds, no wet layer
  passes the boil, water holds at the boil, a pot boiled dry scorches, the USDA times, trichinae, a steak in minutes, a potato in
  half an hour, a shank in hours, stew, broth and porridge, fat counted once, the sausage bench, the screen's text, and the
  built-in creatures' parts on and off the fire.
* `CraftFlavourTests` (18): the taster's salt bands; a novice tastes the worst of it and an expert by how much; meat and kelp
  more savoury together than either alone; poison never a seasoning; a salted steak better than a plain one; a herb that comes
  through is named, and too much of a flower spoils it; a honey glaze browns faster and tastes of caramel; raw flesh is not
  tasted; a novice's pinch varies and a master's does not; a potato boiled in salted water is seasoned and no salt is made or lost;
  salt meat gives its salt to the water, and changing the water makes a less salty pot; a pot boiled down grows saltier; herbs fade
  in an open pot and a lid keeps them; an over-salted pot saved by as much water as the expert says; skimming keeps a pot clear;
  stewed fruit judged as a sweet.
* `CraftSensesTests` (15): a hot pan sizzles, louder the hotter, and a cool one is silent; an expert judges the pan's heat by its
  sound; fat shimmers before it smokes; burning is smelt before it is seen, sooner by a practised nose; juice beads on the top once
  the heat has come through; a honey glaze smells of caramel; a pot's surface tells its heat; a hard boil under a lid rattles it;
  scum, and knowing to skim it; a pot catching smelt before it burns; the most pressing cues first; the screen carries the cues and
  the spice box; the spice box's limits; a hand never takes more than the jar holds.
* `CraftEggsAndMilkTests` (24): boiling times (runny, jammy, hard, the green ring), fried with and without a cover or a turn, a dry
  pan, scrambled against an omelette, gentle heat against rubbery, poached and torn by a rolling boil, a skin, froth and a
  boil-over, skimming, fresh cheese and too little acid for it, salted curds and goat's cheese, a split soup, milk porridge, the
  cues, and the screen's codec.
* `CraftMealTests` (15): each course and its effect; a delicious dish against a plain one; the same dish twice delights once and a
  varied meal up to three times; salty and thirsty; fire pepper's warmth outlasts the boil; chamomile calms best added at the end;
  mint cools and silverleaf feeds mana; a smaller portion; the settings shape the effects and raw food has none; a full meal needs
  all four courses; a dish cooked before this version keeps its text and its id (and has no meal); a dish's text round-trips and
  only its canonical text is accepted.
* `CraftCookbookTests` (15): each kind of dish filed once with its best; variety teaches and the same dish again less; feats done
  once, and the book itself earns some; a full book forgets its least served dish; a broken book put right; the perfect sear, and
  resting that finishes it; overcooking and pale meat taught; a burnt offering; a tough cut fried against stewed for hours; carrots
  tender-crisp against mush; a broth skimmed and simmered clear; a salty pot saved, and an expert salting to taste in one go; an
  emptied pot forgets what it was; a hot pepper pot is fire in the belly; every feat and lesson written once.
* `CraftDishItemsTests` (Edit Mode): dishes as items - the same dish the same item, what it sates and how long it keeps, its
  definition accepted only when it matches its id, a raw sausage back on the fire and a cooked dish not, a crop's value as the
  kitchen reads it, and the built-in creatures' parts through the station's own rule.
