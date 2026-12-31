# 12 — Item Drops: Drop Tables and the Item Drop Manager

What chests, urns, barrels, crates, mobs, elites and bosses drop: which items, how many, how likely, and from which
tier. Two assets do it:

| Asset | What it is |
|---|---|
| **Item Drop Table** (`ItemDropTable`) | One loot list: items that always drop, a weighted random pool rolled a number of times, and other tables used as groups. Every entry has its chance, quantity and tier range. |
| **Item Drop Manager** (`ItemDropManager`) | The one place that holds every table of the game (the "inventory" of what can drop and from where, like Albion Online's loot tables), the default tables for chests, breakables, mobs, elites and bosses, global multipliers and items that never drop. |

## 1. Setup (once)

1. **Items ▸ Create Item Drop Manager.** It creates
   `Assets/Resources/SimpleMovements/Items/Drops/ItemDropManager.asset` (keep it there under that name) with two
   empty tables in `Assets/Resources/SimpleMovements/Items/Drops/Tables`: **Chest Drops** and **Breakable Drops**, already set as the
   manager's Chest and Breakable tables.
2. Select **Chest Drops** and drag items, or whole folders of items, onto the list **By Chance** (what may come out) or **Always** (what comes out every time). *Add Items...*
   opens a list of every item with its picture and a search field; several can be taken at once. Then set how often, how many and from which tier on.
3. Do the same for **Breakable Drops** (it starts with one draw, half of them empty: urns are often empty).
4. Look at **What Comes Out** at the top: how often each item is in a drop, before anybody plays.
5. Press Play: every dungeon chest and breakable (urns, barrels, crates) without its own table now drops from these.

Without a manager asset nothing breaks: defaults are used, but there are no default tables, so only sources with a table
of their own drop items.

## 2. An Item Drop Table

Create more with **Create ▸ SimpleMovements ▸ Items ▸ Item Drop Table**, or with the manager's *New Drop Table*; or drop items on a chest, an urn or a mob in the dungeon's
editors ([Dungeon 11 §5](../Dungeon/11-Editor-Tools-and-Testing.md#5-chests-mobs-and-drop-tables)), which makes one for them.

| In the inspector | Field | Meaning |
|---|---|---|
| Name, Notes | Display Name, Notes | Name in the manager and the logs (empty = the asset's name) |
| **What Comes Out** | — | How often each item is in a drop at a tier, and how many (worked out by drawing many times). *Drop Once* shows one drop |
| **Always** | Guaranteed | Comes out every time (each still has its own *Chance*: 50 % = half the time) |
| **By Chance** | Pool | The random items, drawn by *How often* |
| How Many Draws | Rolls | How many times something is drawn from *By Chance* (min – max) |
| More Per Tier | Extra Rolls Per Tier | More draws at higher tiers (0.5 = one more every two tiers; the fraction is a chance) |
| Empty Draws | Nothing Chance | Chance that a draw gives nothing (an empty urn) |
| No Repeats | Unique Picks | The same row cannot come out twice in one drop |
| *Add A Table...* | Groups | Other tables drawn as one row ("common materials", "rare gems"), with the items |
| **Made By Players** | Makers, Players Chance, Players Gear | Only with the [Black Market](15-Black-Market.md) on: which of its weapons and armour can be a player's piece, and one thing more on top |
| **Who Drops This** | — | Every chest, prop, mob and manager that uses the table |

Each row (`ItemDropEntry`):

| Column | Field | Meaning |
|---|---|---|
| Item | Item | The item asset (it needs a prefab to appear in the world). Click the name to go to it |
| How often | Weight | Compared with the other rows; the share is shown as a bar and in percent. Click the percentage for *Common*, *Rare*… |
| How many | Quantity | Min – max; above the item's stack size it is split into several pickups |
| + / tier | Quantity Per Tier | So many more per tier above its lowest |
| Tiers | Min Tier / Max Tier | The tiers of the source at which it can drop (∞ = no limit) |
| Chance | Chance | Chance that it really drops once drawn |

**Tools** adds every item of a kind, copies the rows of another table, makes dear items rare by their price, sorts, or takes everything out. Everything can be undone.

**Tier** is the source's level: the dungeon placement's tier for chests, breakables and mobs (deeper floors, treasure
and boss rooms give higher tiers), plus the source's *Tier Bonus*; elites and bosses add the manager's bonuses. Outside
dungeons it is 0 unless set.

The inspector shows problems (items without a prefab, a table that contains itself, an empty table, one the manager does not know yet), most of them with a button that puts
it right.

## 3. The Item Drop Manager

| Section | What it holds |
|---|---|
| **Who Drops What** | The tables of *Chests*, of *Urns, Barrels, Crates*, of *Mobs*, *Elites* (empty = the Mobs' with the elite bonuses) and *Bosses* (empty = the Elites', else the Mobs'), each with what it gives in a few words; *Drop From Every Mob*; *Only Player Kills* |
| **Black Market** | Off from the start. On: plain weapons and armour that drop can be pieces players made and sold ([15](15-Black-Market.md)) |
| **Every Drop Table** | All tables of the game. *New Drop Table* makes one, *Find All In The Project* fills the list, or drop tables and folders onto it |
| **Where An Item Comes From** | Every item that can drop, and from which tables |
| **Never Dropped** | No table drops these (quest items, unfinished items) |
| **How Much** | Drop Chance and Quantity Multiplier, Elite / Boss Tier Bonus, Elite Chance Multiplier |
| **In The World** | Spread Radius, Drop Height (items fall to the ground around the source); Log Drops |

## 4. Who uses which table

| Source | Table used (first one set) |
|---|---|
| Dungeon **loot entry** (DungeonLoot asset ▸ entry ▸ *Drop Table*) | the entry's table → the chest / breakable's own → the manager's Chest / Breakable table |
| Dungeon **prop entry** (DungeonProps ▸ entry ▸ *Drop Table*), e.g. Barrel, Crate, Urn | the entry's table → the manager's Breakable / Chest table |
| A **DungeonChest** placed by hand | its *Drop Table* → the manager's Chest table; plus its *Drops* prefabs |
| A **DungeonBreakable** placed by hand | its *Drop Table* → the manager's Breakable table (*Use Default Table*) |
| A mob with **Item Drop On Death** | its *Table* → the manager's Mob / Elite / Boss table; plus *Extra Prefabs* |
| A mob with an **Item Spawner** that has a *Drop Table* | that table (rolled with *Table Tier*) and its prefabs |
| Any other mob | the manager's Mob / Elite / Boss table, when *Drop From Every Mob* is on |

Summons never drop. With *Only Player Kills* mobs drop only when a player (or a player's summon) killed them.

Dungeon loot entries also have **Roles**: an urn only in crypts, a weapon crate only in armories (empty = any room), and a switch that turns one off without deleting it.
With a prefab of your own, *Add Mechanics* gives it the placeholder's behaviour (a Chest placeholder makes it a chest,
a Barrel a breakable) when it has none, so it opens / breaks and drops.

## 5. Multiplayer

Drops are rolled where the game rules run (offline, or on the server) and become networked world items; clients never
roll. Nothing to set up. Whoever opened, broke or killed the source is known to the drop: with the [Black Market](15-Black-Market.md) on,
players' own work can be in it.

## 6. Scripts

| Script | Role |
|---|---|
| `ItemDropTable` (+ `ItemDropEntry`, `ItemDropGroup`, `DropAmount`, `ItemStack`) | A table and its rolling |
| `ItemDropManager` | Registry, defaults, multipliers; `Roll`, `Drop`, `Spawn`, `Give` (into an inventory), the `Dropped` event; drops for mobs without a component |
| `ILootSupplier`, `LootDrop` | Something that may change what was rolled before it lies in the world (`ItemDropManager.Supplier`; empty unless the Black Market is on, or you put in your own) |
| `ItemDropOnDeath` | A mob's own table |
| `ItemSpawner` | Now also takes a *Drop Table* |
| `DungeonChest`, `DungeonBreakable` | Drop from their table at their tier |

From code: `ItemDropManager.Drop(table, tier, position, source)` drops in the world (name the player as the last argument, `looter`, and players'
work can be among it while the Black Market is on);
`ItemDropManager.Give(ItemDropManager.Roll(table, tier), inventory)` puts a roll straight into an inventory (quest
rewards) and returns what did not fit.

## 7. Troubleshooting

| Symptom | Cause / fix |
|---|---|
| A chest / urn opens or breaks but drops nothing | No table: set the entry's *Drop Table* or the manager's Chest / Breakable table; check *Empty Draws* and the rows' tiers in *What Comes Out* |
| "has no prefab: it cannot be dropped" | The item asset needs a world prefab |
| Mobs drop nothing | *Drop From Every Mob* off, no Mob table, *Only Player Kills* and a non-player killer, or the mob has its own Item Drop On Death / Item Spawner |
| An item never drops | It is under *Never Dropped*, or its lowest tier is above the source's tier (*Looked At For Tier* shows what comes out there) |
| A custom urn prefab cannot be broken | *Add Mechanics* off on its entry, or its placeholder is not Barrel / Crate / Urn-like: pick the placeholder whose behaviour it should get |
