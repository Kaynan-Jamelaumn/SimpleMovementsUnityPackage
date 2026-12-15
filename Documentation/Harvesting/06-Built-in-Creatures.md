# 06 — The Built-in Creatures

Twenty-two creatures come with the package (`HarvestDefaults`; the farm animals in `HarvestDefaultsFarm.cs`), covering
every body plan. *Create Creature Anatomy Assets* makes editable copies of them. Values are for a typical adult;
*spoils* is minutes at 20 °C.

| Creature | Plan | Mob types | Weak points | Notable |
|---|---|---|---|---|
| **Bear** | Four legs | Bear, Grizzly | Head ×1.5, neck ×1.6, ribs ×1.3 | A great pelt (tannery: bear hide), fat, a prized gall bladder, a rare bezoar |
| **Wolf** | Four legs | Wolf, Warg, Fox, Hound, Dog, Coyote, Jackal | Head, neck, ribs | A thick pelt (wolf pelt), fangs, a rare scent gland |
| **Deer** | Four legs | Deer, Stag, Doe, Elk, Moose, Reindeer | Head, neck, ribs | Supple hide, venison, a stag's antlers, a rare musk pod |
| **Boar** | Four legs | Boar, Pig, Hog, Swine, Sow | Head, neck, ribs | Tough hide (×1.15 toughness), pork, lard, tusks |
| **Rabbit** | Four legs | Rabbit, Hare, Bunny | Head, neck, ribs | A small pelt, a saddle and legs of meat, a lucky foot |
| **Sheep** | Four legs | Sheep, Ram, Lamb, Ewe, Goat | Head, neck, ribs | Sheepskin (tannery: deer hide), mutton, a ram's horns |
| **Drake** | Four legs and wings | Drake, Wyvern, Dragon, Wyrmling | Head, neck, ribs, **soft belly ×1.4** | Scaled (armour 0.5), resists fire 0.9; drake hide (Skinning 15), wing membranes, a fire gland (Organ Harvesting 20), a rare heartstone |
| **Troll** | Two legs | Troll, Ogre | Head ×1.6, neck ×1.8 | Toughness 1.4, regenerates 0.5/min unless burned; troll hide (Skinning 10), a regenerating heart |
| **Eagle** | Wings | Eagle, Hawk, Falcon, Bird, Vulture, Owl, Raven, Griffon | Head ×1.6, neck ×1.4 | Plucked flight feathers, talons, a beak, a wishbone, eagle eyes |
| **Salmon** | Fish | Fish, Salmon, Trout, Carp, Pike, Bass, Cod | Head ×1.5 | Scales scraped off, a fillet, roe (half of them), fish bones |
| **Giant spider** | Shell and legs | Spider, Arachnid, Broodmother, Crawler | Head ×1.4, abdomen ×1.3 | A shell (armour 0.15-0.5) of chitin plates, venom and silk glands, a rare egg sac |
| **Giant serpent** | Serpent | Snake, Serpent, Viper, Python, Cobra, Asp, Basilisk | Head ×1.8, neck ×1.4 | Snakeskin (tannery: snakeskin), a venom gland, fangs, vertebrae |
| **Cow** | Four legs | — (farm) | Head, neck, ribs | A great hide (tannery: cow hide), a lot of beef, tallow, horns (70%: polled breeds have none), hooves |
| **Horse** | Four legs | — (farm) | Head, neck, ribs | A big hide (tannery: cow hide), lean meat, long sinews, hooves |
| **Goat** | Four legs | — (farm) | Head, neck, ribs | A goatskin (tannery: deer hide), goat meat, horns (both sexes), hooves |
| **Pig** | Four legs | — (farm) | Head, neck, ribs | A pigskin (tannery: boar hide), pork, plenty of lard, hooves; no tusks |
| **Chicken** | Wings | — (farm) | Head ×1.6, neck ×1.4 | Feathers (its hide), breast and legs, a wishbone, the giblets |
| **Duck** | Wings | — (farm) | Head ×1.6, neck ×1.4 | Feathers and down (its hide), breast and legs, duck fat, a wishbone, the giblets |

## Four-legged game: bear, wolf, deer, boar, rabbit, sheep

All share the four-legged body: **head** (stagger; thick skull on a bear), **neck**, **shoulder**, **back**, **ribs**
(the vitals: heart and lungs), **belly** (liver, gall, kidneys, stomach, guts; soft), **haunch**, four **legs** (slow
it; fiddly to skin) and a **tail**.

| Material | Method | Notes |
|---|---|---|
| Pelt / hide | Skinning | One whole hide; becomes the tannery's hide of the same animal (sheep: deer hide). Spoils 120 (rabbit 100). |
| Haunch, backstrap, shoulder, ribs, neck meat, shanks | Butchering | Bulk portions, from their regions (shanks: all four legs). Wait for the hide. Spoil 45. Food. |
| Tenderloin, brisket, cheeks, tail, trimmings | Butchering | The finer cuts, from the same portions: the **tenderloin** lies inside under the spine (worth the most per portion: the body must be open, so take an organ first), the **brisket** comes off the ribs, the **cheeks** from the head, the **tail**, and the **trimmings** — the mince and sausage meat left on the bones — wait for the haunch, backstrap and shoulder to be taken. A body too small to give a cut leaves it out: a wolf and a goat have none of these five, a sheep only the cheeks and the trimmings; bear, deer, boar, cow, horse, pig, cerberus and hydra have all five. Spoil 45. Food. |
| Fat (bear), lard (boar) | Butchering | Trimmed from the belly and back. Spoils 80. Food; alchemy: oil. |
| Suet | Butchering | The hard white fat round the kidneys (the body must be open): puddings, pastry, candles. Keeps far longer than other fat (spoils 160). Food; alchemy: oil. |
| Leg sinew ×4, back sinew, Achilles tendon ×2, neck ligament | Tendons | The back sinew makes the finest bowstrings (worth twice as much); the Achilles tendon, off the back of the hock, is the toughest cordage (×1.6); the neck ligament is springy stuff for bows and slings (×1.4). Spoil 60. |
| Skull, femurs, humeri, rib bones, vertebrae, pelvis | Bones | Never spoil. Saw them free after the meat around them is taken. |
| Marrow ×4 | Bones (a fat) | The long bones of the four legs sawn open: roasted in the bone, a delicacy; rendered, a salve's base (alchemy: oil). Spoils 90. Take the meat first, or half of it round the bone is lost. |
| Heart, lungs, liver, kidneys ×2, gall bladder, stomach, intestines | Organs | Spoil 10-20. Heart and liver: food and *sanguine sap*; the gall bladder: fragile, *bitter resin*, soils the liver when torn; stomach and guts soil the cavity when torn, and taking them guts the carcass. |
| Claws (bear 5+5, wolf 5+4), fangs ×4 | Trophies | Pried loose. |
| Antlers (deer, 60% — stags), hooves (deer, boar), tusks (boar), horns (sheep, 50% — rams), foot (rabbit) | Trophies | Antlers and horns are sawn off. |
| Bezoar (bear, 12%), scent gland (wolf, 35%), musk pod (deer, 15%) | Organs | Rare finds: Anatomy 15 / 10 / 15 to notice. |
| Spleen | Organs | Worth nothing; no use at all. Not every part is worth taking. |
| Bladder | Organs | Crafting: a waterproof pouch, a float. Soils what is around it when torn. |
| Brain | Organs | Crafting (enough to tan its own hide) and alchemy (*serene essence*). Spoils in 45 minutes. |
| Eyes ×2 | Organs | Alchemy (*serene essence*). Must be taken within 20 minutes of death: they cloud. |
| Tongue, sweetbread | Organs | Food, and they sell well (delicacies). |
| Blood (by mass) | Blood | Alchemy (*sanguine sap*) and food (black pudding). Drawn at the throat — not from the cavity — into an **Empty vial** each, within 10 minutes of death (it clots). About a third of the square root of the body's mass in kilograms, at most 12: wolf 2, goat 2, deer 3, boar 3, sheep 3, pig 3, cerberus 4, bear 5, horse 7, cow 8, hydra 10; none for a rabbit. Draw half or more and the carcass is **bled**: its meat, fat and hide keep a little longer ([03](03-The-Work.md#blood-and-the-bled-carcass)). Spoils 20. |
| Adrenal glands ×2 | Organs | Hidden (Anatomy 12 to notice), fragile, valuable: alchemy (*berserker essence*), and they sell. |

The rabbit gives only its pelt, a saddle, legs and a foot (no blood worth drawing, no organs); the sheep has no claws or
fat. The bear, wolf, deer, boar and sheep all have the organs above, from the worthless spleen to the prized adrenal glands,
and the tendons, marrow, suet and blood. The drake (its own meat, one cut) and the troll have their own lists below, though
the drake shares the four-legged sinews; the other unusual bodies (eagle, salmon, giant spider, giant serpent, slime, giant
turtle) have **no** blood, marrow or finer cuts.

## Farm animals: cow, horse, goat, pig, chicken, duck

The animals of Animal Husbandry's pens, butchered when one dies or its owner slaughters it (*Butcher* in the pen's
window lays the carcass out by the fence). They name **no mob types**: no mob is ever taken for one — a wild pig is still
a boar, a wild goat still the sheep's — only the species that name them by id use them. Each is built like the game
animal whose body it shares, so it works the same: the cow like the bear, the horse like the deer, the goat like the
sheep, the pig like the boar, the birds like the eagle.

| Creature | Mass, height | Pelt | What it gives |
|---|---|---|---|
| **Cow** | 600 kg, 1.4 m | 13×18 (the tannery's cow hide) | *Cow hide* (worth 18); *beef* cuts — haunch, backstrap, tenderloin, shoulder, ribs, brisket, neck meat, shanks, cheeks, tail, trimmings — about 40 portions; *beef tallow* (oil); leg and back sinew; the six bones; the organs of the four-legged game (heart to adrenal glands); *cow horn* ×2 (70%); a *hoof* from each leg. Toughness 1.1. |
| **Horse** | 500 kg, 1.6 m | 13×18 (cow hide) | *Horse hide*; *horse* cuts, about 34 portions; sinew worth more than most; the bones and organs; hooves. |
| **Goat** | 50 kg, 0.8 m | 8×10 (deer hide) | *Goatskin*; *goat* cuts, about 6 portions; sinew, bones, organs; *goat horn* ×2 (billies and nannies both); hooves. |
| **Pig** | 110 kg, 0.9 m | 9×12 (boar hide) | *Pigskin*; *pork* cuts, about 13 portions; *lard* (oil); sinew, bones, organs; hooves. No tusks. Toughness 1.1. |
| **Chicken** | 2.5 kg, 0.45 m | 8×8 (no tannery hide) | *Chicken feathers* (plucked over the whole bird: its hide, 10-20); *chicken breast* and *chicken legs* (food); a *wishbone*; the giblets — *heart*, *liver*, *gizzard* (food). |
| **Duck** | 3 kg, 0.4 m | 8×8 | *Duck feathers and down* (worth more); *duck breast* and *duck legs*; *duck fat* (oil); a *wishbone*; the giblets. |

A bird's giblets soil nothing when torn (no gut or gall to spill). What a farm animal gives is judged like any
creature's — the work, freshness, tools and skill — and then by **how it was raised** (see
[04 — Quality](04-Skills-Tools-and-Quality.md#quality)): its carcass carries the rearing factor and the cause of death,
lean meat if it went hungry, poison, the taint of an infection or worms, a soiled gut from a digestive illness, and a
hide worn by a filthy life or poor keeping and flawed by parasites.

## Drake

Four legs and two wings (`wing_l`, `wing_r`: slow it, ×0.7). Scaled (armour 0.5) on the head, neck, shoulders, back,
haunch and tail; the ribs, legs and wings are bare and the belly's scales are soft (0.1) — aim for the **soft belly
(×1.4)**; fire barely touches it (resists 0.9) and its hide is tough (1.3).

| Material | Method | Notes |
|---|---|---|
| Drake hide | Skinning | Skinning 15 to try. The tannery's drake hide: fire-proof leather. Worth 150. Spoils 240. |
| Drake scales | Trophies | Pried from the scaled regions. |
| Wing membrane ×2 | Skinning | Cut around, then drawn off (Skinning 10). |
| Drake meat | Butchering | One bulk cut. |
| Leg sinew, back sinew, skull, femurs | Tendons, Bones | |
| Heart | Organs | *Draconic ichor*. |
| Fire gland | Organs | Organ Harvesting 20; *ember spirit*. |
| Heartstone | Organs | Rare (25%), Anatomy 20: *wyrmblood essence*, worth 200. Legendary. |
| Drake eyes ×2 | Organs | Alchemy (*salamander essence*), worth 35; within 30 minutes of death. |
| Horns, claws, fangs | Trophies | Horns sawn off. |

## Troll

Upright: **head** (×1.6), **neck** (×1.8), **chest**, **belly**, **pelvis**, **arms** and **legs** (×0.8-0.85). Tough
(1.4) and regenerating (its wounds close by half every minute while it lives — but never burns: fight trolls with fire, if
you can spare the hide).

| Material | Method | Notes |
|---|---|---|
| Troll hide | Skinning | Skinning 10. The tannery's troll hide: heavy leather armour. Spoils 200. |
| Troll flesh, troll fat | Butchering | Not food. Flesh: *vital essence*; fat: *oil*. |
| Troll sinew, skull, femur | Tendons, Bones | |
| Regenerating heart | Organs | Organ Harvesting 10; *vital essence*, worth 120. |
| Troll liver | Organs | |
| Tusks, claws | Trophies | |


**Troll blood ×4** (Blood): a curiosity worth 1 a vial — it will not clot — drawn at the throat into an *Empty vial*
within 30 minutes of death, like any blood ([03](03-The-Work.md#blood-and-the-bled-carcass)); drawing half or more bleeds
the carcass. It spoils in 60 minutes at 20 °C. When a script makes the discovery `troll_regeneration`
(`HarvestDefaults.Discoveries.TrollRegeneration`), it becomes an alchemy ingredient (*restorative essence*) worth 45 a
vial, for everyone. The **troll spleen** is worth nothing.

## Eagle

Wings and two legs: **head** (×1.6), **neck** (×1.4), **breast**, **belly**, **wings** (×0.7), **tail** and **legs**.

| Material | Method | Notes |
|---|---|---|
| Flight feathers | Skinning | Plucked (a scrape over the wings and tail): frantic strokes break them. Never spoil. |
| Bird breast | Butchering | Food. |
| Talons, beak | Trophies | The beak is sawn off. |
| Wishbone | Bones | |
| Eagle eyes ×2 | Organs | Organ Harvesting 5; *zephyr essence*. |
| Bird heart | Organs | |

## Salmon

A fish: **head** (×1.5), **back**, **belly**, **tail**, **fins**.

| Material | Method | Notes |
|---|---|---|
| Fish scales | Skinning | Scraped off. |
| Fish fillet | Butchering | No hide to take off first. Spoils 30. Food. |
| Roe | Organs | Half of them carry it; food; *albumen*. |
| Fish bones | Bones | |
| Swim bladder | Organs | Crafting (the clearest glue) and trade; worth 3. |

## Giant spider

A shell and eight legs: **head** (×1.4, armour 0.4), **thorax** (armour 0.5), **abdomen** (×1.3, armour 0.15 — its
weak spot), **left and right legs** (×0.6, armour 0.3). No hide.

| Material | Method | Notes |
|---|---|---|
| Chitin plates | Trophies | Pried off the shell. |
| Spider fangs | Trophies | |
| Venom gland | Organs | Organ Harvesting 10; fragile; *venom*. |
| Silk gland | Organs | |
| Spider heart | Organs | |
| Spider leg meat | Butchering | Food (if you dare). |
| Egg sac | Organs | Rare (30%), Anatomy 10, worth 60. |
| Book lungs | Organs | Worthless: no known use. |

## Giant serpent

One long body: **head** (×1.8), **neck** (×1.4), **body**, **tail**.

| Material | Method | Notes |
|---|---|---|
| Snakeskin | Skinning | The tannery's snakeskin (a long, narrow hide). Spoils 150. |
| Snake meat | Butchering | Food. |
| Venom gland | Organs | Organ Harvesting 5; *venom*. |
| Serpent fangs | Trophies | |
| Serpent vertebrae | Bones | |
| Musk gland ×2 | Organs | Rare (40%), Anatomy 8: alchemy (*esters*) and trade — hunters cover their scent with it. |

## Slime

Amorphous: a **body** of gel round a **core** (×2.2, its weak point: strike the core).

| Material | Method | Notes |
|---|---|---|
| Slime membrane | Skinning | A plain hide (never the tannery's): crafting — waterproof patches, lantern panes. |
| Slime gel | Butchering | Scooped out once the membrane is off: alchemy (*kelp gel*) and crafting (glue). |
| Slime core | Organs | Never rots; alchemy (*mana essence*), worth 25. |
| Slime pearl | Organs | Exotic: in one slime in twenty, and only noticed with Anatomy 15 — a collector's piece worth 90, with no other use. |

## Giant turtle

Shelled: **head**, **neck** (skin), the **shell** (armour 0.9, +8 defense), the **plastron** under it (armour 0.6), four
**legs** and a **tail**. Its skin is only on the neck and legs: the tannery's snakeskin.

| Material | Method | Notes |
|---|---|---|
| Turtle skin | Skinning | From the neck and legs. |
| Turtle shell | Trophies | The whole carapace: crafting, a trophy, worth 60. |
| Turtle scute ×13 | Trophies | Horn plates: tortoiseshell combs and inlay. |
| Plastron | Trophies | Must come off **before** the meat, fat, heart, liver and eggs can be reached. |
| Turtle meat, fat | Butchering | Food; the fat gives oil. |
| Heart, liver | Organs | |
| Turtle egg ×6 | Organs | Rare: in three turtles in ten, noticed with Anatomy 6 — food, and they sell. |
| Turtle beak | Trophies | Sawn off. |

## Cerberus

A great black hound with **three heads** (`head`, `head_2`, `head_3`, drawn as copies fanned about the neck): fire-proof
(0.8), tough (1.2). Its pelt is the tannery's bear hide.

| Material | Method | Notes |
|---|---|---|
| Cerberus pelt | Skinning | Coarse black fur. |
| Meat, sinew, bones, organs | | As the four-legged game — **three skulls**, one from each head. |
| Cerberus fang ×12 | Trophies | Four from each head. |
| Hellfire gland ×3 | Organs | One in each throat: Organ Harvesting 15, fragile, bursts into flame; within 25 minutes of death; alchemy (*ember spirit*), worth 70. Exotic. |
| Claws | Trophies | |

## Hydra

A scaled swamp wyrm with **five necks and five heads** (`neck_2`…`neck_5`, `head_2`…`head_5`, fanned from the shoulders,
each head on its neck): tough (1.3), regenerating (0.4). Its hide is the tannery's drake hide.

| Material | Method | Notes |
|---|---|---|
| Hydra hide | Skinning | Skinning 15. |
| Meat, sinew, bones, organs | | As the four-legged game — **five skulls**. |
| Hydra fang ×10 | Trophies | Two from each head. |
| Hydra venom gland ×5 | Organs | One behind each set of fangs: *venom*. |
| Hydra heart | Organs | Organ Harvesting 15: it still tries to heal — alchemy (*restorative essence*), worth 150. Exotic (tier 5). |
