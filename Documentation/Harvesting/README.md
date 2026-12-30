# Mob Looting, Butchering and Harvesting

**Scripts:** `Professions/Harvesting/Core/*` (the rules: no MonoBehaviour — anatomies, how hits mark a body, the carcass and its
spoiling, the planner and the seven minigame models, the resolver, skills, tools, how pieces spoil and are kept, the
built-in creatures), `Professions/Harvesting/Items/*` (harvested materials, food and harvesting tools), `Professions/Harvesting/Runtime/*` (the
Harvestable Creature component, the Harvest Database, Creature Anatomy assets, the player's skills, items made at runtime,
hides for the tannery, body parts from anatomies, generated icons, the freshness service and the Preserving Storage),
`Professions/Harvesting/UI/*` (the carcass window and its work surface), `Networking/Runtime/Mobs/NetCarcass.cs` (multiplayer),
`EditorTools/Professions/Harvesting/*` (menus, inspectors), `Tests/Professions/Harvesting/*` (Edit Mode tests).

A creature killed in a fight does not drop a bag of loot: its **body stays**, exactly as the fight left it, and what it
gives is **harvested** — piece by piece, by hand, by players who choose what to take.

* **The fight marks the body.** Every hit is located on a region of the body (a weak point takes more damage) and marks
  it by what dealt it: a sword opens the hide and cuts the tendons, an arrow through the ribs ruins the heart, a mace
  cracks the skull and the teeth but leaves the pelt whole, fire burns the fur, poison spoils the meat, an explosion
  tears up everything. A careful hunter who kills cleanly gets better materials than one who hacks a bear to pieces.
* **Each material has its own work.** Skinning (open the hide along its lines, then peel it off), butchering (follow
  the seams between the muscles, trim the fat), drawing out tendons, sawing bones free and scraping them clean, lifting
  organs out without nicking the gut, drawing the blood into vials, working claws and teeth loose, sawing horns off —
  seven small hands-on games combined differently for every material, all played on one work surface, each with a gauge
  and a line of advice. Poor work tears the hide, leaves meat on the bone, snaps the sinew, splinters the bone, bursts the
  gall bladder, spills the blood.
* **Like real harvesting, a body gives more than a pelt and a haunch.** The meat comes as a butcher would cut it
  (haunch, backstrap, tenderloin from inside, shoulder, ribs, brisket, neck, shanks, cheeks, tail, and the trimmings left
  on the bones); sinew includes the Achilles tendon and the neck ligament; bones give their marrow; the belly gives hard
  suet; and there are the organs from the heart to the adrenal glands, and **blood**, bled into vials by the size of the
  body — draw it and the carcass is *bled*: its meat keeps longer ([03](03-The-Work.md#blood-and-the-bled-carcass),
  [06](06-Built-in-Creatures.md#four-legged-game-bear-wolf-deer-boar-rabbit-sheep)).
* **What you take keeps spoiling — unless you keep it.** Harvested pieces go on spoiling in the bag, in chests and on the
  ground (faster in the heat, not at all in the frost); salt, smoke, dry, pickle, cook or embalm them in a **Preserving
  Storage** — a salting barrel, smokehouse, drying rack, brine crock, cooking pot, embalming vat — or store them in a cold
  cellar or a freezer, and they keep many times longer. A kept piece is its own item with its own price, weight and food
  value ([08](08-Spoilage-and-Preservation.md)).
* **Skills** — Skinning, Butchering, Anatomy, Bone Harvesting, Tendon Extraction, Organ Harvesting and Trophy
  Extraction — widen the margins, steady the hands, waste less, reveal rare finds and read the wounds. They never do the
  work for the player.
* **Tools** — skinning knives, butcher's knives, cleavers, lancets, bone saws, scrapers, pliers — each fit for some work,
  dulled by use; a dagger skins after a fashion, bare hands can only pull and pry.
* **Quality** follows from everything: the damage of the fight, the hands' work, how fresh the body still is (warm
  weather spoils it fast, frost stops it), the tools, the skills, the creature's age and rank (its size decides how much
  it gives). Every piece keeps its own quality and its own story ("Cracked in the fight", "Nicked while skinning") and is
  worth what it is.
* **Creatures are data.** A Creature Anatomy describes a body — its plan (four legs, two legs, wings, fins, a serpent's
  coils, a spider's shell, a shapeless slime, a turtle's shell), its regions and the materials it gives; extra heads and
  necks, and regions drawn in shapes of their own, make any body (a hydra, a cerberus). Twenty-two are built in: sixteen
  creatures of the wild (bear, wolf, deer, boar, rabbit, sheep, drake, troll, eagle, salmon, giant spider, giant serpent,
  slime, giant turtle, cerberus, hydra) and six farm animals (cow, horse, goat, pig, chicken, duck); new ones reuse every
  mechanic.
* **Farm animals are butchered here too.** Animal Husbandry lays a dead or slaughtered animal out by its pen as a
  carcass that tells how it died and how it was raised: a well-kept animal's pieces are better, a neglected, starved or
  sick one's worse — lean meat, tainted or poisoned flesh, a soiled gut, a worn and flawed hide. Only its owner may work
  it ([07 — Scripting](07-Scripting-Editor-Multiplayer.md#laying-out-a-body-from-code)).
* **It joins the rest of the game:** materials go into the inventory (or onto the ground when it is full), hides become
  hides for the crafting system's tannery with every hole where it was, organs and glands are alchemy ingredients, meat
  is food, merchants pay by quality, and the whole system runs server-authoritative in a network session.

| Chapter | What it covers |
|---|---|
| [01 — Overview and Setup](01-Overview-and-Setup.md) | Two-minute setup, the workflow from the kill to the last piece, the carcass window, the Harvestable Creature component, loot and corpse removal |
| [02 — The Fight and the Body](02-The-Fight-and-the-Body.md) | Regions and body parts, weak points and natural armour, how weapons, abilities and elements mark each tissue, severity, the wounds |
| [03 — The Work](03-The-Work.md) | The seven minigames (controls, gauges, what goes wrong), the work of every kind of material, the order of work, partial harvesting and coming back later |
| [04 — Skills, Tools and Quality](04-Skills-Tools-and-Quality.md) | The skills and their techniques, experience, species knowledge and rare finds, the tools, how quality and yields are worked out, spoiling |
| [05 — Authoring Creatures](05-Authoring-Creatures.md) | Creature Anatomy assets field by field, the bear and the wolf explained, making a new creature, the Harvest Database's rules |
| [06 — The Built-in Creatures](06-Built-in-Creatures.md) | Every built-in creature, the farm animals included: its body, weak points and materials |
| [07 — Scripting, Editor Tools, Multiplayer and Tests](07-Scripting-Editor-Multiplayer.md) | The API (laying out a body from code, the access check, how it was raised), how it ties into the inventory, loot, merchants, crafting, alchemy and Animal Husbandry, the menus and inspectors, the network component, the Edit Mode tests |
| [08 — Spoilage and Preservation](08-Spoilage-and-Preservation.md) | How harvested pieces spoil in the bag, chests and on the ground, the six treatments (salted, smoked, dried, pickled, cooked, embalmed), the Preserving Storage (barrel, smokehouse, drying rack, brine crock, cooking pot, embalming vat, cold cellar, freezer), what the player sees, time away, the settings, the API, what has and has not been verified |

```mermaid
flowchart LR
    subgraph Data["Configuration (assets, no code)"]
        DB["Harvest Database<br/>rules · creatures · item bindings · tools"]
        AN["Creature Anatomy<br/>plan · regions · materials"]
    end
    subgraph Fight["The fight"]
        HIT["DamageInfo<br/>form · element · body part · point"]
        BP["Body parts<br/>weak points · armour"]
    end
    subgraph Core["Rules (Professions/Harvesting/Core, pure C#)"]
        COND["HarvestCondition<br/>regions · pelt cells · pieces · wounds"]
        CAR["HarvestCarcass<br/>spoiling · taken · locks"]
        PLAN["HarvestPlanner<br/>stages · geometry · tools · margins"]
        MODELS["Stage models<br/>trace · peel · steady · pull<br/>saw · pry · scrape"]
        RES["HarvestResolver<br/>pieces · quality · marks"]
        SK["HarvestSkills<br/>levels · techniques · species"]
    end
    subgraph Scene["Scene side"]
        HC["HarvestableCreature"]
        WIN["HarvestWindow"]
        ITEMS["Items<br/>materials · food · tannery hides"]
        AGE["Freshness service<br/>Preserving Storage"]
        NET["NetCarcass<br/>(network sessions)"]
    end
    AN --> DB --> HC
    HIT --> BP --> HC --> COND --> CAR
    WIN --> PLAN --> MODELS --> RES
    CAR --> PLAN
    RES --> CAR
    RES --> ITEMS
    ITEMS --> AGE
    RES --> SK
    HC --> WIN
    HC --> NET
```
