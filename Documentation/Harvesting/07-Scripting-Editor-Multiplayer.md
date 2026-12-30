# 07 — Scripting, Editor Tools, Multiplayer and Tests

## Scripting

### The creature (`HarvestableCreature`)

| Member | |
|---|---|
| `Anatomy`, `Condition`, `Carcass`, `IsCarcass`, `IsPractice` | Its body: the anatomy, the state of its tissues (alive: what the fight did so far), the carcass once dead. |
| `MinutesLeft`, `CarcassMinutes`, `CarcassCentre` | How long the carcass stays; where it lies. |
| `Version`, `Changed` | Changes with every change of the carcass (a window redraws on it). |
| `Harvested` *(event)* | A harvest's report for a player on this machine (what the window shows). |
| `AnyHarvested` *(static event)* | Where the rules run (offline, the server): a harvest gave **any** player what the report says — hook quests, achievements and logs here. |
| `WorkerFor(player)`, `PlanFor(player, material, units)` | Who works and with what (skills, tools); the plan of a material's work. |
| `Begin`, `Cancel`, `CancelAll`, `Release(key)`, `Submit`, `StripHide` | The work, as the window drives it (on a network client they become requests to the server). |
| `LayOut(anatomy, body, carcassMinutes, spoiledMinutes)` | Where the rules run: makes this object a carcass now, with no mob dying (see below). |
| `AccessCheck` *(static)*, `Denied(player)` | Who may work a carcass: a hook asked before a player opens it, starts working it or hacks its hide off — a refusal, or null when they may (null hook: anyone). `Denied` asks it for this carcass. |
| `Remove(delay)` | Removes the carcass (network-despawned in a session). |
| `RulesHere`, `Net` | Whether this machine runs the rules (offline or the server); the network side. |
| `All`, `FindFor(entity)`, `PlayerKey(player)` | Every harvestable creature; the database creature for a mob; how players are known in locks. |

```csharp
// A quest: bring back three wolf pelts of at least Good quality.
HarvestableCreature.AnyHarvested += (creature, player, report) =>
{
    if (creature.Anatomy.id != "wolf" || report.material != "pelt") return;
    foreach (HarvestReportPiece p in report.pieces)
        if (p.Grade >= HarvestGrade.Good) quests.Progress(player, "wolf_pelts", p.count);
};
```

### Laying out a body from code

A carcass does not need a mob: `LayOut` turns any object with a Harvestable Creature into the carcass of a body you
made — an animal that died in its pen, a hunter's kill brought home, a quest's body. Where the rules run only (offline,
the server); place the object first (it measures the temperature where it lies).

```csharp
HarvestAnatomyData cow = HarvestDatabase.Instance.Anatomy("cow");           // the database's own: clients find it by id
HarvestCondition body = HarvestCondition.Create(cow, seed: 1234, sizeScale: 0.9f);
body.rearing = 1.1f;                                                          // well raised: x the quality of every piece
body.cause = "Slaughtered";                                                   // the carcass window says so
foreach (HarvestRegionState r in body.regions) r.meat = Mathf.Min(r.meat, 0.6f);   // lean: fewer, poorer portions
var go = new GameObject("Carcass of Daisy");
go.transform.position = spot;
go.AddComponent<HarvestableCreature>().LayOut(cow, body, carcassMinutes: 120f, spoiledMinutes: 30f);
```

* `body` must be of that anatomy (its regions); `HarvestCondition.Create` makes a fresh one from a seed (the same seed,
  the same body: rare finds, horns). Change its regions (`meat`, `poison`, `taint`, `contamination`), its pieces and its
  pelt cells (`damage`) as you like — they can only make it worse — and its **`rearing`** (0.3-1.5, 1 = as wild; 0 counts
  as 1) and **`cause`** (how it died, in words).
* `carcassMinutes`: how long it stays unworked (0: the component's, else the database's). `spoiledMinutes`: minutes at
  20 °C it has already lain dead — its meat, organs and hide start that far spoiled (its stay is not shortened).
* False, and nothing changed, on a network client, without an anatomy or a body of it, while a living combat entity
  holds the component, or when it is a carcass already.
* In a network session the object must be a spawned network object with a **NetCarcass** (a prefab with a
  NetworkObject, a Harvestable Creature and a NetCarcass): lay it out, then `GameNet.NetSpawn.Spawn` it — the spawn sends
  every client the carcass at once. Clients find its anatomy from the carcass's anatomy id.
* **Mark such an object as a body laid out from code** with a component of yours that implements the empty marker
  interface `IHarvestLaidOutBody` (Animal Husbandry's *Animal Carcass Look* does). The Harvestable Creature's inspector
  then skips its anatomy, combat entity and body part checks: the body gets its anatomy when it is laid out and is never
  hit, so a prefab made for it is not flagged for lacking them.

**Who may work it.** `HarvestableCreature.AccessCheck` is asked before a player opens a carcass (`CanInteract`,
`Interact`), starts working it (`Begin`) or hacks its hide off (`StripHide`) — where the rules run, which is where it is
enforced; the player is told why. A network client usually cannot know (the prompt may still show): the server refuses.
Chain it, so rules from other systems keep working:

```csharp
var previous = HarvestableCreature.AccessCheck;
HarvestableCreature.AccessCheck = (creature, player) =>
{
    string why = previous?.Invoke(creature, player);
    if (!string.IsNullOrEmpty(why)) return why;   // the rules before it refuse first
    return InTheArena(creature) && !IsChampion(player) ? "Only the champion may skin it." : null;
};
```

**Animal Husbandry** uses both: *Butcher* in a pen's window lays out a dead or slaughtered animal's remains
(`AnimalCarcass.LayOut`), its body made from how it lived and died — rearing (from its lifelong welfare, nutrition,
health and hygiene), the cause of death, lean meat, poison, taint, a soiled gut, a hide worn by a filthy life or poor
keeping and flawed by parasites — at the fence corner farthest from the feeder and trough, 0.8 m outside. Offline it is
a new object; in a session it is the network prefab *Resources/SimpleMovements/Networking/AnimalCarcass* (*Network ▸
Create Animal Carcass Prefab*: NetworkObject, Harvestable Creature, NetCarcass and an *Animal Carcass Look* that draws the
animal lying on its side on every machine and marks the body as laid out from code). Its rule makes every farm animal's
carcass its **owner's only**, whatever the land. See the Animals documentation for the rest.

### The rules (`Professions/Harvesting/Core`, plain C#)

The whole simulation runs without a scene — for your own UI, an AI that butchers, a simulation or a test:

```csharp
HarvestAnatomyData bear = HarvestDatabase.Instance.Anatomy("bear");
HarvestSettings rules = HarvestDatabase.Instance.Settings;
HarvestCondition body = HarvestCondition.Create(bear, seed: 42);                      // an unhurt adult
body.ApplyHit(bear, rules, new HarvestHit { region = bear.RegionIndex("ribs"), form = DamageForm.Pierce, severity = 0.4f, u = -1, v = -1 });
HarvestCarcass carcass = HarvestCarcass.From(bear, body);
carcass.Tick(rules, 600, 25f);                                                         // ten minutes in the heat

HarvestWorker worker = new HarvestWorker { settings = rules, skills = mySkills, tools = HarvestToolkit.For(player), player = 1 };
HarvestPlan plan = HarvestPlanner.Plan(bear, carcass, bear.MaterialIndex("pelt"), null, worker);
// Play it: one HarvestStageModel per stage (HarvestStageModel.Create(spec, hands)), fed with OnPointer(...) and Tick(dt);
// or build the HarvestTaskResult yourself.
HarvestOutcome outcome = HarvestResolver.Resolve(bear, rules, carcass, result, mySkills);
```

* `HarvestCondition` — a body: its regions' tissues, the pelt's cells, every countable piece, the wounds. `ApplyHit`,
  `Regenerate`, `HideIntegrity`.
* `HarvestCarcass` — a dead body over time: `Tick` (spoiling), `Freshness(material)`, `Availability(...)` (and why),
  `CombatIntegrity` and `CombatMarks` (what the fight left of a material), `Lock`/`Unlock`, what was taken, `IsEmpty`.
* `HarvestPlanner`, `HarvestStageModel` (`HarvestTraceModel`, `HarvestPeelModel`, `HarvestSteadyModel`, `HarvestPullModel`,
  `HarvestSawModel`, `HarvestPryModel`, `HarvestScrapeModel`), `HarvestResolver`, `HarvestRequestGuard`.
* `HarvestSkills` (levels, techniques, species, rare finds), `HarvestSkillData` (one player's), `HarvestTools`,
  `HarvestToolbox`.

### Items, skills, tools

* `HarvestItems.ItemFor(anatomy, material)` — the item of a material: the database's bound asset, else the item made at
  runtime with the id `harvest:<creature>/<material>` (every machine makes the same item from the same id; saves, the
  network and the Item Database resolve it). A piece kept with a treatment has the id `harvest:<creature>/<material>~<treatment>`
  (`HarvestItems.Treated(item, "salted")`). `HarvestItems.Codes(item, count, quality, marks)` — the per-copy values; with a
  trailing `freshness` argument a piece that spoils gets an aged value that goes on spoiling in the inventory.
* `HarvestedItemInfo.QualityOf(stack)`, `HarvestItemCode.TryDecode(code, out quality, out marks)` — the quality and
  marks of the next copy of a stack (freshness already taken into the quality); `HarvestItemCode.TryDecodeAged`,
  `FreshnessOf`, `LevelOf` — a piece's freshness.
* **Spoilage and preservation**: `HarvestAging`, `HarvestFreshness`, `HarvestPreservation`, `HarvestFreshnessService`
  (`Advance(minutes)` for time skips), `PreservingStorage` (`Configure`, `Process`), `IItemTimeAging` — see
  [08 — Spoilage and Preservation](08-Spoilage-and-Preservation.md#scripting).
* `HarvestKnowledge.For(player)` — a player's skills (`Data`, `Gain`, `Export`/`Import`, the `Learnt` event).
* `HarvestToolkit.For(player)` — the tools a player has right now; `HarvestToolkit.Wear(player, toolId)`.

## How it ties into the rest

| System | How |
|---|---|
| **Combat** | The creature intercepts every hit (`IDamageInterceptor`, to count the killing blow's overkill) and reads `DamageInfo`: form, element, body part, point, critical, area, periodic, weapon or ability. |
| **Body parts** | `BodyPartController` locates hits (now also along long bodies: a part's *Length Range*); harvestable mobs without body parts get a profile made from their anatomy (`HarvestBodyParts`). |
| **Mob death** | `MobStatusController` asks `IDeathRemovalHandler`s before removing a body: the creature keeps it. |
| **Loot** | The Item Drop Manager skips its Mob tables for an `IMobLootProvider` that replaces them. |
| **Inventory** | Pieces go in with one value per copy (`InventoryManager.AddItem(item, count, codes)`); what does not fit is dropped with its values. Each copy's value carries its quality, marks **and freshness**, so pieces go on spoiling in the bag, in chests and on the ground (`HarvestFreshnessService`), and a chest can keep them (`PreservingStorage`) — [08](08-Spoilage-and-Preservation.md). |
| **Persistence** | A character's harvested stacks keep their values across saves; one coming back after time away is caught up by `IItemTimeAging.AgeAway`, from the time its Location section was saved (`CharacterSections.RestoreInventory`, `PlayerPersistence`). Carcasses are still not saved. |
| **Merchants** | Harvested items are `IItemInstanceValue`s: merchants pay for each copy by its quality (`MerchantPricing`). |
| **Crafting** | A hide with a *Craft Hide* becomes a raw hide piece of the crafting system (`HarvestHides`), every cell as it came off — holes, burns, tears, nicks, flesh left on, rot — ready for the fleshing beam. |
| **Alchemy** | Materials with alchemy releases are `IAlchemyIngredient`s: organs, glands and fat go into vessels and give their substances. |
| **Food** | Edible materials are consumables (`HarvestedFoodSO`): one copy per bite, sating by quality; spoiled or poisoned ones hardly, and they make whoever eats them sick. A kept piece is its own item that sates by its treatment's *Food* (embalmed pieces sate nothing). |
| **Weather** | The carcass spoils at the Weather System's temperature where it lies; so do the pieces in the bag, in a chest and on the ground, each at its own position. |
| **Animal Husbandry** | Farm animals are butchered here: their carcasses are laid out from code (`LayOut`) with how they were raised (`rearing`) and how they died (`cause`), and only their owner may work them (`AccessCheck`). The six farm anatomies are built in. |
| **Experience** | A share of the harvesting experience goes to the character's `ExperienceManager`. |
| **Interaction** | The carcass is an `IInteractable` (verb *Harvest*); the window is an `IExclusivePanel` of the inventory. |

## Editor tools

*Professions ▸ Harvesting*:

| Menu | |
|---|---|
| **Make Selected Mob Harvestable** | A Harvestable Creature (and a NetCarcass for network prefabs) on the selected mobs or mob prefabs; says which creature each one is. |
| **Create Practice Carcass ▸ …** | A practice body of a bear, wolf, deer, drake, troll, eagle, salmon, giant serpent, giant spider, slime, giant turtle, cerberus or hydra at the Scene view's pivot. |
| **Create Creature Anatomy Assets** | Editable copies of the built-in creatures, registered in the database. |
| **Create Tools** | The eight harvesting tools, with drawn icons and pickable model prefabs. Run again, it repairs older tool models that could not be picked up from the ground (a pickup box on the root). |
| **Create Items** | An item asset (with its icon) for every material of every creature, bound in the database; older generated models without a pickup collider are repaired. |
| *Setup ▸ Validate ▸ Harvest Database* | Logs every problem: each creature, the item bindings, the hides the tannery lacks, the substances alchemy does not know. |
| **Add Harvested Hides To The Crafting Database** | Adds the built-in hides the creatures give that the project's Crafting Database lacks. |
| **Create Preserving Storage ▸ …** | A salting barrel, smokehouse, drying rack, brine crock, cooking pot, embalming vat, cold cellar or freezer at the Scene view's pivot: a chest (a `Storage` with the preset's slots) with a Preserving Storage already set up and a placeholder model to replace. Undoable. |
| **Make Selected Chest Preserving** | Adds a Preserving Storage (a salting barrel's set-up) to the chests in the selected scene objects or prefab assets, and says what it did. |
| *Setup ▸ Create Settings and Databases ▸ Harvest Database* | The project's database. |
| *Help ▸ SimpleMovements ▸ Harvesting* | Opens this documentation. |

Inspectors: the **Harvest Database** (summary, problems, buttons for the assets above, and *Add Built-in Treatments* when
the Treatments list lacks the built-in six), a **Creature Anatomy** (*Start
From*, a drawing of the body by tissue, its weak points and materials, its problems), a **Harvestable Creature** (a
creature popup, its problems — none for a body laid out from code, `IHarvestLaidOutBody` — the network hint, and in Play
mode its live state with *Open Carcass Window* and *Kill*), a **Preserving Storage** (what it does under the project's
settings, warnings for an unknown treatment, a chest with no slots or *Spoil In Inventory* off, and an *Apply Preset* menu).
The **Project Validator** checks the database and offers to add missing hides to the Crafting Database; *Make Selected
Prefab Networked ▸ Mob* adds a NetCarcass to harvestable mobs, and the network prefab check reports one that has none.

## Multiplayer

With Fish-Net in the project, a harvestable mob needs a **NetCarcass** next to its Harvestable Creature (on its network
prefab) — *Make Selected Mob Harvestable* and *Network ▸ Make Selected Networked ▸ Mob* add it. A practice carcass in a
scene needs a NetworkObject and a NetCarcass too. Without one, in a session the mob dies and drops loot as before.

```mermaid
sequenceDiagram
    participant C as Client (player)
    participant S as Server
    participant O as Other clients
    S->>S: hits mark the body, death makes the carcass
    S->>O: the carcass (after each change, and every 10 s)
    S->>C: the carcass
    C->>S: Interact (NetInteractor)
    S->>C: the carcass, open the window, the player's skills
    C->>S: Begin(material, pieces)
    S->>S: plan it, lock it for the player
    S->>C: the plan
    C->>C: the hands play the plan's stages
    C->>S: the result (JSON, in parts)
    S->>S: hold it to the plan (HarvestRequestGuard), resolve, give the items, wear the tools, teach
    S->>C: the report, the skills
    S->>O: the carcass
```

* **The server decides everything**: where hits landed, the carcass, every plan, every result, the items (into the
  player's server-side inventory, replicated as usual), the skills, the tools' wear. A client never adds an item or
  teaches itself anything.
* **Every client keeps a copy** of the carcass (sent after each change, at most every *Send Interval* — 0.25 s — and
  every 10 s to set its clock right; a client that starts watching the mob gets it at once). The copy spoils on its own
  between updates, so the window's timers run smoothly.
* **The plan comes from the server**, so the client plays exactly the work the server will check — the same stages, the
  same pieces, the same tools.
* **Bounds** on what a client sends: the player must be alive and by the carcass (the server's positions, plus *Range
  Tolerance*); rate limits (starting work 5 a second, stripping 1, asking for the carcass 1); ids of at most 64
  characters, at most 256 pieces, results of at most 256 KB in at most 8 parts; and the guard's checks (the planned
  stages and pieces, every measure 0-1, the server's tools, the hide's size, rushed work made rough).
* **Players who walk away, die or leave** free what they were working on (checked every second); their window closes.
* **Skills** are kept and saved by the server, which sends each player their own after every harvest.
* **Who may work a carcass** (`AccessCheck`) is decided by the server: its check of a client's interaction, of every
  start of work and of hacking the hide off refuses and says why. A client may not know who owns a carcass (an animal's
  owner key never leaves the server), so its prompt may still show.
* **A body laid out from code** (`LayOut`, a farm animal's carcass) carries its anatomy only in its condition: clients
  find the anatomy there by its id, so every machine needs the same Harvest Database creatures.
* **Blood** is a harvest like any other: the server plans it (the cut across the throat, one stage per vial), holds the result
  to the plan and gives the vials; *bled* is kept with the carcass, like *gutted*.
* **Spoiling and treating pieces are server-side** (`HarvestFreshnessService` runs where the rules run; a Preserving Storage
  works only there). **No new network messages (RPCs) were added**: the per-copy values already replicate with the inventory,
  and an owner sees a piece turn through the inventory's slow refresh. See [08 — Multiplayer](08-Spoilage-and-Preservation.md#multiplayer).

## Tests

*Window ▸ General ▸ Test Runner ▸ Edit Mode*:

| Suite | What it checks |
|---|---|
| `HarvestingCoreTests` | The built-in content is valid; mob types match whole words; hits mark bodies by form and element (slashes cut hides and tendons, points reach organs, blunt blows break bones, fire burns hides and drakes shrug it off, poison spoils meat, explosions spread, gut shots soil); trolls regenerate unless burned; the hide comes first; spoiling with warmth; locks; the resolver (a perfect pelt, fight and harvest damage told apart, better hands, skill that does not do the work, stale organs and wrong tools, pieces graded one by one, bones cut out first ruin meat, fragile glands, gutting); levels; item values; rare finds; size and age. |
| `HarvestingMinigameTests` | Every built-in material can be planned, inside the work surface, the same way every time; skill and tools widen the margins; no blade, no cut; plans follow the chosen pieces; hidden finds are not drawn; each game played by scripted hands (careful hands do clean work; careless ones tear, spill, snap, splinter and crack); the server's check of a result; careful play is never taken for rushing. |
| `HarvestingNetworkTests` | The carcass reaches clients whole and keeps in step; the server's plan reaches the client and holds what it plays; both sides plan the same; results, reports and skills survive JSON. |
| `HarvestingRuntimeTests` | Every material is an item made from its id; pieces keep their quality and marks; skinned hides become tannery hides of the right size; body parts come from the anatomy and lead back to it; materials feed substances alchemy knows; each tool preset does best what it is made for. |
| `HarvestingFreshnessTests` | *(plain C#: also run outside Unity)* A piece's value with its freshness (round trips, the largest value fits an int, plain values unchanged, time marks follow from the level); what freshness does to quality and marks; shelf life = Spoil Minutes × scale × treatment; temperature (twice as fast in the warm, stopped in the frost); time away by the share and the cap; how a stack ages (the levels lost follow the time passed, many short passes cost as much as one long one, identical pieces age together, a spoiled piece stays at the bottom, quality and marks untouched); the built-in treatments, what each works on and only on pieces that can be saved, treating keeps freshness and costs quality, kept pieces spoil in proportion slower; item ids with a treatment; a station's work (about a batch each run, the same whatever the length of the passes, no time saved up, no more than one run caught up, zero minutes treats everything). |
| `HarvestingPartsTests` | *(plain C#: also run outside Unity)* Blood vials follow the body's mass; every built-in blood is drawn into vials before it clots and is not in the cavity; drawing most of it bleeds the carcass and its meat keeps longer, bled and gutted slow it together and a soiled body hastens it; the bleed plan (cut the throat, then fill each vial by hand; the first vial opens the throat for the rest; across the neck or the blood's region); bigger bodies give more cuts; the tenderloin and suet need the body open; the trimmings wait for the main cuts; the Achilles tendon and neck ligament; marrow by sawing the long bones; blood can be dried, cooked or embalmed, not salted, smoked or pickled. |
| `HarvestingAgingRuntimeTests` | *(Unity side; **not yet run in Unity**)* Only what spoils is aged and a kept piece keeps longer; a kept piece is its own item made from its id, priced and weighed by its treatment; pieces from a carcass start with its freshness; aging a stack changes its pieces and gives the missing ones a value; a character back from time away is caught up by the settings' share; a salting barrel keeps a whole stack where it lies, a batch of two moves two pieces to a free slot, pieces too far gone stay, a chest with no room keeps nothing it would have to move, other items and other treatments are left alone; every preset keeps something or slows spoiling; creating a preset makes a chest that keeps, and making a chest preserving is idempotent. |
| `HarvestRearingTests` | How an animal was raised scales the quality of every piece (a body that names no rearing, or an older save's 0, is judged as before; never below ×0.3); the farm anatomies validate with no errors or warnings, name no mob types, have pelts the size of their tannery hides and plan every material; a farm animal's remains show in its carcass (lean, tainted, a soiled gut) and a neglected cow's tannery hide is worse than a well-raised one's; the carcass lies outside the fence away from the feeder and the trough; only its owner may work it; the hours it lay dead spoil it. |

## Known limitations

* Harvested pieces **go on spoiling in the inventory** (bag, chests, ground) unless kept — and what that does not cover
  (a chest keeps only while closed and needs a free slot, there is no "salt this stack" action in the bag, chests and ground
  items are not caught up for server downtime, a piece's temperature is the outdoor weather at its position, nothing has been run in Unity yet)
  is listed in [08 — Known limitations](08-Spoilage-and-Preservation.md#known-limitations).
* Like brewed potions, a stack's per-copy values do not survive a merchant's resale: copies bought back from a merchant
  carry no value and count as unknown quality (60%, *Good*). A player-to-player trade keeps them.
* The practice carcass's body and the generated icons are placeholders built from primitives: give creatures your own
  models (any mob is harvestable) and bind item assets with your own icons (*Create Items*).
* Carcasses are not saved — a farm animal's neither: its record is removed once its carcass is laid out (so nothing can
  be butchered twice), and a restart (or leaving it past its *Carcass Minutes*) loses what was not yet harvested.
* A farm animal's poisoned or tainted pieces carry the usual marks, whose story reads "…in the fight"; the carcass window
  says how it died, and that the taint is an illness's.
