# 08 — Spoilage and Preservation

A piece taken from a carcass keeps spoiling after it is taken — in the bag, in a chest, on the ground — unless it is
**kept**: salted, smoked, dried, pickled, cooked or embalmed, or stored somewhere cold. Keeping is an action with a
place: a salting barrel, a smokehouse, a drying rack, a brine crock, a cooking pot, an embalming vat, and a cold cellar
or freezer that only slows the rot.

Everything here is **on by default and needs no setup** to spoil; the places that keep food are chests you make from a
menu. Switch the whole thing off with *Harvest Settings ▸ Spoil In Inventory* and pieces go back to keeping the freshness
they had when they were taken.

**What was already there, and what this adds.** Before: a piece got its freshness when it came off the carcass
(*spoiling*, *spoiled*) and kept it for ever; only the carcass itself spoiled, while you worked it. Now: pieces go on
spoiling by themselves; six treatments keep them (each in a place of its own: a salting barrel, a smokehouse, a drying
rack, a brine crock, a cooking pot, an embalming vat) and a cold cellar or a freezer only slows or stops the rot; and a
kept piece is its own item with its own price, weight and food value. The carcass's own spoiling clock is unchanged
(a *bled* carcass's meat keeps a little longer: [03](03-The-Work.md#blood-and-the-bled-carcass)).

* [How a piece spoils](#how-a-piece-spoils)
* [Keeping pieces: the treatments](#keeping-pieces-the-treatments)
* [Preserving Storage](#preserving-storage) — the places that keep food
* [What the player sees](#what-the-player-sees) · [While you are away](#while-you-are-away)
* [Settings](#settings) · [Scripting](#scripting) · [Multiplayer](#multiplayer)
* [Precision and verification](#precision-and-verification) · [Known limitations](#known-limitations)

```mermaid
flowchart LR
    C["Carcass<br/>(its own clock)"] -->|take the piece| F["Fresh piece<br/>freshness 100%"]
    F -->|"time passes<br/>(bag · chest · ground)"| T["Starting to turn<br/>below 45%"]
    T -->|time passes| S["Spoiled<br/>5% or less"]
    F -->|"Preserving Storage<br/>salt · smoke · dry · pickle · cook · embalm"| K["Kept piece<br/>(its own item)"]
    T -->|"if not too far gone"| K
    K -->|"spoils 2.5 to 100 times slower"| T
```

A cold cellar or a freezer (a Preserving Storage with a *Spoil Factor* below 1) is not in the picture: it slows the
*time passes* arrows, or stops them.

## Quick start

1. Nothing to place for spoiling: harvest something and look at its tooltip — *Freshness 100%: starts to turn in about 1 h
   14 at 20 °C.* Leave it in the bag and it ages.
2. *Tools ▸ SimpleMovements ▸ Harvesting ▸ Create Preserving Storage ▸ Salting Barrel* (or *Smokehouse*, *Drying Rack*,
   *Brine Crock*, *Cooking Pot*, *Embalming Vat*, *Cold Cellar*, *Freezer*). It is a chest with a placeholder model at the
   Scene view's pivot, already set up: replace the model with your own art.
3. Press Play, open it like any chest, put harvested pieces in and leave a free slot. Close it and come back later: the
   pieces it can keep have become *Salted deer haunch* and the like, and spoil many times slower. A chest you already
   have becomes a barrel with *Make Selected Chest Preserving* (or add a **Preserving Storage** to it in the Inspector).

The *Cooking Pot* is a keeping treatment over time, not a meal. To cook meat, fat, organs, blood and bones by hand over a fire -
the heat worked out layer by layer, the dish named by what it did, germs and trichinae killed or not - use a kitchen
([Crafting 10 — The Kitchen](../Crafting/10-Kitchen.md)). A dish keeps longer than the raw meat and spoils by the same rules.

## How a piece spoils

A piece's **freshness** is one of 61 levels, 60 (fresh) down to 0, kept in its own value together with its quality and
marks ([04 — Quality](04-Skills-Tools-and-Quality.md#quality)). A piece that never spoils (bones, claws, horns, teeth —
*Spoil Minutes* 0) never ages.

| Freshness | What it means |
|---|---|
| **above 45%** | Fresh. |
| **below 45%** (*Spoiling Below*) | *Starting to turn*: the piece is marked *spoiling*. |
| **5% or less** | *Spoiled*: marked *spoiled*. Eating it makes you sick (it hurts over time and sates about a third; with the injury system on it may give food poisoning). |

* **Quality follows freshness**: the piece's quality × (1 − 0.75 × staleness) (*Freshness Weight*), so a piece at the end
  of its shelf life keeps about a quarter of the quality it had. Merchants, the tooltip and what eating does read that.
* **Shelf life** — how long a piece keeps in a bag at 20 °C — is its material's *Spoil Minutes* × *Inventory Shelf Life
  Scale* (3) × the treatment's *Shelf Life* (1 for a fresh piece). The scale is there so a hunter can carry the catch
  home: the carcass's own clock is unchanged.
* **Temperature** speeds it up and slows it down exactly as on the carcass: twice as fast for every 10 °C above 20 °C
  (*Doubling Degrees*), half as fast for every 10 °C below, not at all at or below the *Freezing Point* (0 °C). The
  temperature is the Weather System's where the piece lies (the carrier's position for a bag, the chest's for a chest, the
  piece's for the ground), else the database's *Default Temperature*. A closed building is not a cooler place: use a
  Preserving Storage's *Spoil Factor* for a cellar.
* **Worked example** (tuning defaults, not measurements): a deer haunch has Spoil Minutes 45, so it keeps 45 × 3 = 135
  minutes in a bag at 20 °C. It starts to turn after 135 × 0.55 ≈ **74 minutes** and spoils after ≈ **128 minutes**. At
  30 °C both come in half the time, at 10 °C after twice as long, at or below 0 °C never. Salted (× 10) the same haunch
  keeps 1350 minutes.
* **Where pieces age**: the hotbar, bag and equipment of every character the rules run for; a chest while its window is
  open and while it is closed; pieces lying on the ground. **Where they do not**: a character that is logged out (see
  [While you are away](#while-you-are-away)), items that are not harvested pieces. A spoiled piece **never disappears**:
  it stays until the player throws it away.
* **Passes**: every *Aging Pass Seconds* (30 s) the service ages everything by the real time that went by (at most 10
  minutes in one pass, so a stopped debugger does not rot the world). Shorter passes are smoother, longer ones cheaper; the
  result is the same.
* **Each piece ages by itself**: a stack is a list of one value per piece, so the oldest piece spoils first and a stack
  shows *3 fresh, 2 starting to turn, 1 spoiled*. Values are changed in place, so the tooltip, the price and eating all
  see the piece turn.

## Keeping pieces: the treatments

A **treatment** is data (*Harvest Settings ▸ Treatments*): what kinds of material it works on, how much longer a kept
piece keeps, what it costs in quality, how it changes the price, weight and food, how fresh a piece must still be to be
saved, and how long a station takes. These are the built-in six — **tuning defaults chosen so each method has its own
character, not measurements of real food**; edit them in the settings.

| Treatment | Works on | Shelf Life | Quality | Value | Food | Weight | Min Freshness | Process Minutes |
|---|---|---|---|---|---|---|---|---|
| **Salted** | meat, fat, organs, hides | × 10 | × 0.95 | × 1.15 | × 0.9 | × 0.9 | 50% | 20 |
| **Smoked** | meat, fat, organs | × 16 | × 0.98 | × 1.35 | × 1.0 | × 0.7 | 45% | 30 |
| **Dried** | meat, organs, glands, tendons, other, blood | × 30 | × 0.9 | × 1.2 | × 0.75 | × 0.4 | 50% | 45 |
| **Pickled** | meat, organs | × 12 | × 0.95 | × 1.1 | × 0.85 | × 1.2 | 50% | 15 |
| **Cooked** | meat, fat, organs, blood | × 2.5 | × 1.0 | × 1.1 | × 1.25 | × 1.0 | 40% | 5 |
| **Embalmed** | meat, fat, organs, glands, hides, feathers, tendons, essence, other, blood | × 100 | × 0.92 | × 1.5 | not food | × 1.0 | 30% | 10 |

*Min Freshness*: a piece must be at least this fresh to be saved. *Process Minutes*: real minutes a Preserving Storage takes
to treat one batch.

* A kept piece is **its own item**: `harvest:deer/haunch~salted` is *Salted deer haunch*, so kept and fresh pieces never
  share a stack (stack of 20). Its price is the material's × the treatment's *Value*, its weight likewise, and a bite sates
  by the treatment's *Food* (embalmed pieces sate nothing: they are for alchemists, not for eating).
* A kept piece **keeps the freshness it had** when it was treated and spoils *Shelf Life* times slower from there; its
  quality is multiplied by the treatment's *Quality* once. So treat it early: salting a piece that is at 60% freshness
  leaves it at 60% and makes it spoil ten times slower from then on; it does not make it fresh again.
* **What cannot be kept**: a piece that never spoils, one of a kind the treatment does not work on (you cannot smoke a
  tendon), one that has already **spoiled**, one too far gone (under the treatment's *Min Freshness*), and one already kept
  (a salted piece is not salted twice, and cannot be smoked on top).
* Every treatment's id must be a plain word (no spaces, `~` or `/`): it is part of every item id it makes. *Validate Harvest
  Database* checks that, and warns of a treatment that works on nothing.
* Older Harvest Databases have no treatments listed and use the built-in ones (an id the list lacks falls back to the
  built-in treatment of that name). *Harvest Database ▸ Add Built-in Treatments* copies them into the list so you can tune
  them; they work without it. Delete a **custom** treatment that stacks already exist for and those stacks become
  *unresolved* items, like any item whose asset is gone: change a treatment, do not delete it.

## Preserving Storage

A **Preserving Storage** (`PreservingStorage`) turns a `Storage` — any chest, crate or barrel — into a place that keeps
food. Put pieces in, close it, come back later.

| Field | Meaning |
|---|---|
| **Treatment** | The id of a treatment of the Harvest Settings: `salted`, `smoked`, `dried`, `pickled`, `cooked`, `embalmed`. Empty: it treats nothing and only slows spoiling. |
| **Spoil Factor** | How fast what is inside spoils against the open air: 1 = as fast, 0.2 = a cold cellar, 0 = a freezer (nothing spoils). It is independent of the treatment and of the weather. |
| **Batch Size** | How many pieces one run treats. |
| **Speed** | How fast it works against the treatment's *Process Minutes*: 2 = twice as fast. |

*Tools ▸ SimpleMovements ▸ Harvesting ▸ Create Preserving Storage ▸ …* makes one from a preset (starting points to tune,
with a placeholder model that has no collider and a box to interact with):

| Preset | Treatment | Spoil Factor | Batch | Slots |
|---|---|---|---|---|
| Salting Barrel | salted | 1 | 8 | 12 |
| Smokehouse | smoked | 1 | 16 | 24 |
| Drying Rack | dried | 1 | 8 | 12 |
| Brine Crock | pickled | 1 | 6 | 8 |
| Cooking Pot | cooked | 1 | 4 | 6 |
| Embalming Vat | embalmed | 1 | 6 | 8 |
| Cold Cellar | — | 0.2 | 8 | 24 |
| Freezer | — | 0 | 8 | 16 |

The Inspector explains what it does under the project's settings ("Salted: it works on meat, fat, organ, hide; up to 8
piece(s) in 20 min of real time; kept pieces keep about 10 times longer."), warns of a treatment the settings do not have,
a chest with no slots, or *Spoil In Inventory* switched off, and has an **Apply Preset** menu.

**How it works** — where the rules run (offline, the server), by the same service that ages everything:

* **Only while nobody has the chest open.** Time spent open still ages the contents (by the Spoil Factor) but the barrel
  does no work then. Closing a chest starts the work.
* **Work, not magic**: a run takes the treatment's *Process Minutes* (divided by *Speed*) and treats up to *Batch Size* pieces,
  finishing them one by one over that time: the pieces done in a stretch are `batch × minutes ÷ process minutes`. Time spent
  with nothing to treat is not saved up, and a barrel that sat idle never does more than one batch at once. A long stretch
  (a sleep, a long absence) earns every run it spans.
* **Slot order**: the pieces are treated in slot order, the piece used next first; pieces that cannot be kept stay as they are.
* **Room**: a stack that is kept whole turns into the kept item **where it lies** (no room needed). Otherwise the kept
  pieces move into a stack of the same kept item that has room, or a free slot of the chest: **leave a free slot**, or a
  barrel with no room treats nothing it would have to move.
* **Cold storage**: a Spoil Factor below 1 slows every piece inside, kept or not. It multiplies the rate the weather
  gives where the chest stands (a cellar in a desert spoils its contents at 0.2 of the desert's rate, not at the rate of a
  cool day), and the factor 0 stops it altogether.

A chest you already have: *Make Selected Chest Preserving* (menu) adds a salting barrel's set-up to the selected scene
chests or prefab assets — and tells you what it did; or add **Preserving Storage** (*Add Component ▸ SimpleMovements ▸
Harvesting*) and pick the treatment. From code: `chest.gameObject.AddComponent<PreservingStorage>().Configure("smoked", 1f, 16, 1f)`.

## What the player sees

* **Tooltip of a perishable piece**: *Perishable: it starts to turn after about 1 h 14 in a bag at 20 °C (less in the
  heat, more in the cold); salt, smoke or dry it to keep it.* — and for the piece in hand its own state: *Freshness 70%:
  starts to turn in about 34 min at 20 °C.* / *Freshness 38%: starting to turn.* / *Spoiled: it has rotted.* A stack says how
  many of its pieces are fresh, turning or spoiled (*It keeps: 3 fresh, 2 starting to turn, 1 spoiled*).
* **A kept piece**: *Salted: it keeps about 10 times as long.*, its own name (*Salted deer haunch*) and the price, weight and
  food the treatment gave it.
* **The carcass window** keeps its own timers (*turns in 12 min*, *frozen*): the carcass's clock is unchanged.
* **Chests** (and the inventory) show the pieces' values after the usual slow refresh; nothing new is sent.

## While you are away

A saved character that logs out does not age in the world. When it comes back (offline or on the server) its harvested
stacks are caught up by the share of the time away that the settings count: *Offline Spoil Share* (0.5) of the time away,
at most *Offline Spoil Max Hours* (72) of it, at the default temperature. A share of 0 means nothing spoils while away;
1 means real time. Records saved before this existed carry no time of leaving and get no catch-up. It is not applied when
a trade is reverted.

*Chests and ground items are not caught up for time the server was down*: they age while the rules run.
**Time skips** (sleeping through a night, a fast-forward) can age everything at once with
`HarvestFreshnessService.Advance(minutes)`.

## Settings

*Harvest Database ▸ Spoiling in the inventory* and *Carcass and spoiling*:

| Setting | Default | |
|---|---|---|
| **Spoil In Inventory** | on | Off: pieces keep the freshness they had when taken and Preserving Storages treat nothing. |
| **Inventory Shelf Life Scale** | 3 | Shelf life = Spoil Minutes × this × the treatment's. 1 = the carcass's clock. |
| **Aging Pass Seconds** | 30 | Seconds between passes (5–600). |
| **Offline Spoil Share** | 0.5 | The share of the time away that counts (0–1). |
| **Offline Spoil Max Hours** | 72 | Most hours of absence that count (0 = none). |
| **Treatments** | built-in six | See above. *Add Built-in Treatments* fills the list. |
| **Bled Spoil Factor** | 0.85 | A bled carcass's meat, fat and hide spoil this much slower ([03](03-The-Work.md#blood-and-the-bled-carcass)). |
| Doubling Degrees, Freezing Point, Default Temperature, Spoiling Below, Freshness Weight | 10, 0, 18, 0.45, 0.75 | The same as for the carcass. |

## Scripting

```csharp
HarvestSettings rules = HarvestDatabase.Instance.Settings;
HarvestTreatment salted = rules.Treatment("salted");

// A salted copy of an item: the item of the same material, kept.
ItemSO haunch = HarvestItems.ItemFor(deer, deer.Material("haunch"));
ItemSO kept = HarvestItems.Treated(haunch, "salted");                       // "harvest:deer/haunch~salted"
bool spoils = HarvestAging.Spoils(haunch);                                  // false for bones, and when the setting is off
double minutes = HarvestAging.LifeMinutes(haunch);                          // shelf life in a bag at 20 °C

// Give a hunter three salted haunches of 80% quality that are 70% fresh (one value per copy).
List<int> codes = HarvestItems.Codes(kept, 3, quality: 0.8, marks: HarvestMarks.None, freshness: 0.7);
inventory.AddItem(kept, 3, codes);

// Keep a piece by hand (a script's way of salting): its freshness stays, its quality is the treatment's.
if (HarvestPreservation.CanTreat(salted, material, code, out string why))
    code = HarvestPreservation.Treat(salted, code);

HarvestFreshnessService.Advance(8 * 60);                                    // a night's sleep: age everything 8 hours (rules machine only)
HarvestFreshnessService.Passed += result => Debug.Log($"{result.newlySpoiled} pieces spoiled");
```

* `HarvestAging` — `Describe(item, out material, out treatment)`, `LifeMinutes`, `Spoils`, `TreatmentOf`, `Age(item, codes, count,
  effectiveMinutes, pass)`, `AgeAway(...)`, `TemperatureAt(position)`.
* `HarvestFreshness` (plain C#) — `LifeMinutes`, `EffectiveMinutes`, `OfflineMinutes`, `Age` (a stack's values), `PassIndex`.
  `HarvestPreservation` — `Defaults`, `Builtin(id)`, `CanTreat`, `Treat`, `TreatedId` / `SplitTreatment`, `PiecesToTreat`,
  `TakeTreatable`, `CountTreatable`.
* `HarvestItemCode` — the piece's value: `IsAged`, `LevelOf`, `FreshnessOf`, `EncodeAged`, `TryDecodeAged`, `TryDecode`.
* `HarvestFreshnessService` — made by itself when the game starts (`Ensure()`), `Advance(minutes)`, `Last`, the `Passed` event.
* `PreservingStorage` — `Configure(treatment, spoil, batch, speed)`, `Treatment`, `SpoilFactor`, `BatchSize`, `TreatmentIn(settings)`,
  `Process(settings, minutes)` (what the service calls; a script that wants a barrel to work *now* may too).
* `IItemTimeAging` (an item interface) — `AgeAway(values, count, awaySeconds)`: how a stack ages while its holder is away; the
  harvested items implement it, and any item of yours can.
* An item with `IHarvestedTreatment` knows the treatment that kept it (`TreatmentId`).

## Multiplayer

Spoiling and treating are **server-side**: the service runs only where the rules run (offline, or the server); a client
never ages anything and never calls `Process`. **No new network messages were added** (no new RPCs): the values live in the
inventory's per-copy values, which already replicate, and an owner's view updates through the inventory's own slow refresh,
so what a client shows may lag behind the server's values by that interval. Pieces lying on the ground change on the server and are republished to clients
only when their number of values changes, so a client may see an old freshness on a piece that has been lying there (cosmetic;
picking it up gives the real one). A hand-held action — "salt this stack in my inventory" — would need a new message and
window, and was **not** added: preserving happens in chests.

## Precision and verification

* The rules of spoiling and keeping (`HarvestFreshness`, `HarvestPreservation`, the piece's value) are plain C# and were run
  outside Unity: 132 tests of the harvesting rules pass (`HarvestingCoreTests`, `HarvestingMinigameTests`,
  `HarvestingDiscoveryTests`, `HarvestingFreshnessTests`, `HarvestingPartsTests`), among them how a stack's values age over a
  long time (the levels lost follow the time passed to within a level or two), the thresholds, the treatments, the work model of a
  barrel, the item ids, the offline share, and that a piece can be encoded and read back unchanged.
* The aging is a **numerical** model: a level is a 61st of a shelf life, so one pass cannot take a fraction of a level. The rounding
  is a golden-ratio dither (no random numbers): over many passes the levels lost follow the time passed, identical pieces lose
  levels together, and the same stack, pass and time always give the same result (tests, replays and the server agree). The
  numbers above (shelf lives, temperature steps, the treatments' effects) are **tuning defaults**, not measurements of real food.
* The Unity side (the service, the Preserving Storage component, the inventory and persistence wiring, the tooltips, the
  menus and Inspector, the offline catch-up) was **type-checked against the Unity API under the six define sets of the package**
  but **has not been run in Unity**. `HarvestingAgingRuntimeTests` (13 Edit Mode tests: what is aged, kept pieces as their own
  items, price and weight, a barrel keeping a stack in place or moving two to a free slot, no room means no treatment, other
  items and other treatments left alone, every preset, a created preset, making a chest preserving) is written and has not
  been run either: run it first. Edit Mode runs no `OnEnable`, so the service's pass over bags and chests is not covered.

## Known limitations

* **Preserving needs a chest and a free slot.** There is no "salt this stack" action in the bag (it would need a new network
  message and window); a stack that is kept whole turns where it lies, otherwise leave a free slot.
* A Preserving Storage works **only while closed**, and its work is limited by its Batch Size and the treatment's Process Minutes.
* **Chests and ground items do not catch up on server downtime.** Characters do (the share of the time away).
* Housing chests are recorded when their window closes and at tenancy end or world close: what aging or a barrel did in
  between is recorded at the next write.
* A **spoiled piece never disappears**; the player throws it away.
* The temperature of a piece is the outdoor weather at its position: a closed building is not cooler. Use *Spoil Factor*.
* A value change of a piece **on the ground** is not sent to clients (they see the freshness it had when it dropped).
* Old character records without a time of leaving get no offline catch-up; it is not applied in the trade-revert path.
* Stacks of an item kept with a **custom** treatment become *unresolved* if that treatment is deleted from the Harvest Settings
  (the built-in six fall back to their built-in definition).
* Cost: a pass visits every bag, chest and ground item once per *Aging Pass Seconds*; it has **not been profiled** in a
  large world. Raise *Aging Pass Seconds* if it shows.
