# 09 — Setting Jewels on Gear

**Scripts:** `Professions/Crafting/Core/CraftGearSetting.cs` (the rules, pure C#), `Professions/Crafting/Runtime/CraftStation.GearSetting.cs` (the
bench's step), `Professions/Crafting/Runtime/CraftSetGearItems.cs` (the items), `Professions/Crafting/Items/SetGearParts.cs`, `SetWeaponSO.cs`,
`SetArmorSO.cs`, `Professions/Crafting/UI/CraftGearSettingMode.cs` (the work area), `Tests/Professions/Crafting/CraftGearSettingTests.cs` and
`CraftSetGearItemsTests.cs` (tests).

A jewel made at the jeweller's bench - or any trinket - can be fixed onto a weapon or a piece of armour, by hand, at a
jeweller's bench. Gear with jewels on it is one item that adds each jewel's own effects (its defence, its magic defence,
what its stone holds, its traits), as strong as the jewel is held and as whole as its stone came through the work.

Nothing here is a craft button: the jewel is riveted on blow by blow with the hammer or soldered on with flux and the
torch, by the same rules as the bench's other rivets and solder joints, and the work can go wrong in the same ways.

## In the game

1. Make a jewel. Any trinket can be set: a **gem collet** (a stone in a bezel collet on a foot plate) or a **claw mount** (a
   faceted stone held up in claws on a foot plate) - the two designs made for it, in the Jewellery menu's *Mounts for gear*
   group - or a brooch, a charm, or a trinket of the project's own.
2. Carry the jewel and the gear in your bag (neither worn: take it off first).
3. At a station with a **Jeweller's Bench**, open **Jewellery → Gear setting**. Choose the gear, the **place** on it, the
   jewel and how it goes on (**Rivet it on** or **Solder it on**), then **Lay on the bench**.
4. Do the work (below), then **Done**. The gear and the jewel leave your bag; the set gear takes their place, with the
   gear's own wear. **Stop** takes them off the bench as they were - nothing is lost.

The places each kind of gear has (`CraftGearSites`), one jewel on each:

| Gear | Places |
|---|---|
| A weapon | pommel, guard |
| A shield | boss, face |
| A helmet | brow |
| Chest armour | breast |
| Leg armour | knee |
| Boots | instep |
| Gloves | cuff |
| Shoulders | pauldron |
| Bracers | cuff |
| A belt | buckle |
| A cloak | clasp |

Rings, amulets and trinkets are worn as they are: nothing is fixed onto them. A piece of set gear can take a jewel on a place
still free (a sword set on its pommel can be set on its guard too).

### Riveting

Two rivets go through the jewel's foot. Hold on a rivet to raise the hammer, let go to strike: the **BLOW** meter is the blow
as it would land (a tired arm's lighter, one held too long weaker), banded round the ideal blow for what the gear is made of
- the bench's own (`CraftAssembly.IdealCharge`): 0.6 of a full blow through leather, 0.7 through wood, 0.8 metal on metal.

* A blow is judged as an assembly's rivet is (`CraftAssembly.BlowQuality`): best at the ideal, *a little light* or *a little
  hard* either side; a rivet set worse than 0.4 is **loose** and does not hold - strike it again: a new rivet each time.
* Harder than 1.25 × the ideal (`CraftAssembly.TooHard`) **crushes leather** or **splits wood** round the rivet (as on an
  assembly); it takes from both rivets' hold, and a gear crushed far enough will not hold a rivet at all.
* A stone already in its setting feels the hammer: a blow harder than the bench's setting limit
  (`CraftJewelry.ChipPress`) on a brittle stone (toughness under `CraftJewelry.ChipToughness`) **chips** it - the bench's own
  rule for a setting pushed too hard.

The jewel holds once both rivets are set and the gear round them is whole enough.

### Soldering (metal gear only)

Solder does not take on leather, cloth or wood. Brush flux round the foot (drag over the ring: ten stretches of its edge),
then hold the torch on the plate - it glows as metal does at the forge - and let go when the heat is in the green.

* The solder flows as the bench's solder joints do (`CraftJewelry.SolderFlow`): from 85 % of its flow point, fully at it,
  reaching as far as the flux and the joint's gap let it. The foot is filed to its place: the gap is taken as 0.05 mm
  (`CraftGearFixWork.SolderGap` - silver brazing is usually given joint clearances of about 0.025-0.125 mm), so a jewel
  soldered on holds a little less than a perfect seam, as on the bench.
* It holds once the solder has taken (half its flow or more, the bench's `SolderHolds`).
* Past 1.12 × the flow point the metal **pits and firescales**, taking from the hold.
* The heat reaches the stone: past 0.6 of the flow point a heat-sensitive stone (opal, emerald, tanzanite...) or a tender
  one (toughness under 0.45) is **hurt** - the bench's rule for soldering with the stone in.

### What it gives

The set gear (`SetWeaponSO` / `SetArmorSO`) is a copy of the gear - its damage, its defence, its handling, its model - that,
worn, adds each jewel's own effects at a share of their strength (`CraftFixedJewel.Strength`):

    strength = (0.5 + 0.5 × hold) × (1 − harm to the stone)

so a jewel riveted on firmly with its stone whole gives its full effect; one barely held gives half; a stone chipped half
away halves it again. Numbers scale; a trait is given whole (as the equipment system does for any effect at a strength).

Its **name** is the gear's and its jewels' ("Iron sword, set with a ruby and an opal" - a jewel of the bench's making is
named for its stone); it **weighs** the gear and its jewels; it is **worth** the gear and its jewels, a hurt stone that much
less. Its tooltip shows the gear's own lines (a crafted piece's maker and quality too), then each jewel: where, how
(riveted, soldered), how firmly, whether its stone was hurt, and what it gives.

## The items

Set gear is a runtime item named `set:` and the first 32 hex digits of the SHA-256 of its **definition**
(`CraftSetGear`): the gear as it was and each jewel - its item id, its place, rivet or solder, its hold and the harm to its
stone in thousandths. The definition is a short text written one way only (`Encode`; ids are percent-escaped, so no id can
forge a line), and read back only when it is exactly such a text (`TryDecode`). The same work is therefore the same item on
every machine, and nothing can change what a piece of gear carries without changing its id.

* **The network**: a client that meets a `set:` id it does not know asks the server for its definition (the Item Database's
  usual request) and takes it only if it hashes to the id. If the gear or a jewel in it is a crafted item it has not been sent
  yet, the set gear **waits** (`IRuntimeItemWaiting`) and is made as soon as that arrives - the client does not warn about it.
* **Character saves**: an inventory carries the definitions of its set gear and of the gear and jewels in them
  (`ItemDatabase.RuntimeClosure`, through `IRuntimeItemReferences`), parts first, so a load never meets a definition whose
  parts are unknown.
* **The world's file**: the definitions of the set gear the world's other parts name (a chest holding a set sword, a packed
  bag in one holding a set helmet) are kept in the world part `setgear`, written in the last phase of each commit
  (`WorldStore.Sealing`). Set gear the server made is kept in memory until a commit has written the ones the world names.
* **Never assets**: the items are made at runtime (`HideFlags.DontSaveInEditor | DontSaveInBuild`) and unloaded when nothing
  holds them; the definitions bring them back.

## Multiplayer and fair play

* Each step - laying them on, a blow, a stroke of flux, a heat, done, stop - is one request to the station
  (`CraftRequestKind.FixToGear`), bounded by the player's `CraftRequestGuard` like every other: a blow no faster or harder than
  the time since the last one and the arm allow (with the hand's tremble), flux never laid more evenly than these hands lay
  it, the torch one heat at a time, the rest one thing at a time. The server decides every outcome.
* The work stays on the server's bench, one per player per station; the player's screen is told what it is like after each
  step (`CraftGearFixView`, a short text read back only when it is exactly one, sent through the station's network side).
* Done checks everything again on the server: the gear and the jewel still in the bag and not worn, the place still free.
  It takes the jewel, then the gear, and gives the set gear with the gear's own wear; if anything fails on the way, what was
  taken is given back (dropped at the player's feet when the bag is full) and nothing is made.

## Limits (by design, stated plainly)

* **A jewel once fixed is not taken off again.**
* **Armour-set bonuses**: set membership is by asset reference, so set gear no longer counts toward its armour set's bonus.
* **Work in progress is not saved**: after a server restart the gear and the jewel are simply still in the bag, as they were.
* **The jewel's own wear** is not kept on the set gear (the gear's is).
* **Rivets, flux and solder** come from the bench's own stock and are not counted.
* **What gear is made of** is read from it: a crafted piece by its design's main part (hide, fibre or yarn: leather; wood:
  wood; the rest metal); a weapon of the project's own by its kind (bows, crossbows, staves and wands: wood; the rest metal);
  armour of the project's own by its name (leather, hide, cloth, robe, padded, quilted, wool, linen, silk, fur, fabric, cape,
  hood: leather; wood, oak, yew, bark, plank: wood) and its slot (a cloak or a belt without a metal named: leather) - metal when
  nothing says otherwise.

## Scripting

| Member | What it does |
|---|---|
| `CraftGearFixWork` | the work: `Strike(rivet, force)`, `ApplyFlux(cover)`, `Heat(heat)`, `Fix`, `Holds(out why)`, `Result()`, `View()` |
| `CraftSetGear` | the definition: `Encode`, `TryDecode`, `Id`, `IdOf`, `IsSetId`, `Taken(place)`, `Escape` |
| `CraftSetGearItems` | `Make(definition)`, `Find(id)`, `DefinitionOf(id)`, `FromDefinition(id, text, mayWait)`, `DefinitionFor(gear)`, `IsGear`, `IsJewel`, `MaterialOf`, `StoneOf`, `StoneIn`, `ItemSource` |
| `ISetGear.Parts` | the gear as it was (`Base`), its jewels' items (`Jewels`), the definition and the id |
| `CraftStation.FixingFor(player)` / `GearFixView(player)` / `GearFixChanged` | the work on the bench, and what the player's screen shows of it |

## Verification

* **Run in this repository's container (pure C#)**: the rules and the definition - 18 tests in
  `CraftGearSettingTests` (rivets set by the ideal blow; a light blow loose and a new rivet; the ideal blow by material;
  leather crushed and the hold taken; a brittle stone chipped by a hard blow and not by a light one or a tough stone; solder
  only fluxed and hot enough; overheating; the torch hurting a sensitive stone while rivets leave it whole; solder only on
  metal; the jewel's strength; the places; the definition and the screen's view read back exactly, escaped, refused when
  forged; set ids; the result in thousandths), run against the real `CraftMath`, `CraftAssembly` and `CraftJewelry` code.
* **Type-checked only (Unity code)**: the station's step, the items, the network message, the work area and the Edit Mode
  tests in `CraftSetGearItemsTests` (the same work the same item, weight and worth, the jewel's effects scaled, the
  definition exported and imported only when it matches its id, places refused, a second jewel, what gear is made of) - run
  them in Unity: **Window → General → Test Runner → Edit Mode**.
