# 15 — Black Market

Weapons and armour in chests and on monsters can be pieces that **players made**, as in Albion Online. A dealer buys what players make at a workshop, and
pays by supply and demand: more for what loot asks for, less for what he has plenty of. What he bought turns up again when somebody opens a chest or
fells a monster.

It is an **option**: off until you turn it on, and off means that every drop table gives exactly what stands in it, as before.

**Scripts:** `Items/BlackMarket/` (rules, the market, the dealer and his window), `Items/Loot/LootSupply.cs` (the one place where it takes hold of the drop
tables), `EditorTools/Items/BlackMarket/` (its window), `Tests/Items/BlackMarket/`.

- [1. See it in three minutes](#1-see-it-in-three-minutes)
- [2. What comes out of a chest](#2-what-comes-out-of-a-chest)
- [3. The dealer](#3-the-dealer)
- [4. The settings](#4-the-settings)
- [5. One table that is different](#5-one-table-that-is-different)
- [6. How close it is to Albion Online](#6-how-close-it-is-to-albion-online)
- [7. What your other systems do in it](#7-what-your-other-systems-do-in-it)
- [8. Multiplayer and saves](#8-multiplayer-and-saves)
- [9. In code](#9-in-code)
- [10. Troubleshooting](#10-troubleshooting)

---

## 1. See it in three minutes

1. **Items ▸ Black Market… ▸ Turn On.** (The same switch is in the Item Drop Manager.)
2. Under **Is Everything There?** stands what is still missing, each point with a button that puts it right: a drop table that asks for something, a
   dealer, a workshop, attacks for crafted weapons.
3. Press **Play**. The window now shows **What Happens Now**.
4. **Give Me A Piece To Sell**: a finished weapon or piece of armour lies in your bag, as if you had made it.
5. Sell it to the dealer (Interact, *Sell*, *Sure?*), or press **Sell It For Me**.
6. **Into The Loot Now**, then **Open A Chest Here**. Your piece lies in front of you.

Playing alone you find your own pieces again. With others you find theirs, and they yours.

## 2. What comes out of a chest

A drop table is rolled as always. Then, for each weapon or piece of armour in the roll, the market is asked: *has a player sold such a thing?* "Such a thing"
is the kind and about the worth, not the very item: any sword worth 30 to 90 answers an Iron Sword worth 50.

| Who Makes The Loot | There is one | There is none |
|---|---|---|
| **Players First** (from the start) | the player's piece drops | the table's own item drops, as without a market |
| **Half And Half** | every other time the player's piece, else the table's own | the table's own |
| **Only Players** | the player's piece drops | nothing — but only once players have sold three of its kind. Until then the table's own. So chests are handed over to players as they take them up, and never stand empty from the first day |
| **Only In Some Tables** | every table gives its own, except those that say otherwise ([§5](#5-one-table-that-is-different)) | |

Whatever is chosen, these always drop as they stand in the table:

- what the dealer does not deal in: potions and food (players' own too), materials, ammunition, bags, coins, books;
- **pieces of a set**, and items with an **effect, a trait, an element or a resistance**, or a sword that scales with Intelligence: whoever collects a set or hunts for a
  boss's own sword still finds it;
- what is listed under **Never Swapped**;
- what ordinary work cannot reach (no steel dagger is worth 300), and what no crafting design makes (crossbows, wands, a mage's staff);
- items that cannot be sold.

Rings, amulets and trinkets nearly always have a power. They stay in the chest, and when a player has sold a ring, it comes **with** them.

An axe that fells trees (its *Tool Type* is Axe) asks for a woodcutter's axe, not for a battle axe. Of a pile one can be a player's: ten throwing knives in one stack ask
once, and nine stay the table's own. Who finds a player's piece reads who made it (*Made by players: Steel arming sword (Ana)*), and
the piece is as good, and as worn, as it was sold.

**Who asks** can be chosen: Chests, Bosses, Elites, Mobs, and Urns And Barrels (off from the start). Mobs only ask when a player or somebody's summon killed
them. Trees and rocks never do, nor do quest rewards.

## 3. The dealer

Any NPC can be one: **Characters ▸ NPCs ▸ Create Black Market Dealer** makes a new one, or gives the selected NPC the option beside what it does already
(a merchant with a back room). What he buys and pays is the same at every dealer. Players cannot buy anything from him.

His window shows on the left what the player carries that a player made, with the price of each piece or the reason why he does not take it, and on the right
what he looks for. A sale takes two clicks (*Sell*, *Sure?*): it cannot be undone.

**What he pays** = the work × *He Pays* × how the price stands + the material × 0.4.

- **The work** is what a design is worth by how well it is made: the better, the more.
- **How the price stands** goes from 50 % (he has plenty) over 100 % (as usual) to 165 % (much is wanted). It is as usual while players bring half of what loot
  asks for; each wish that finds nothing raises it, each sale lowers it. Both are forgotten within a day or two of play. But while pieces of a kind wait in his store
  its price stays low, until somebody finds them.
- **The material** (metal, stones, jewels fixed on it) he pays like a merchant, whatever is wanted. Otherwise one could melt gold into a pommel and get rich.
- A piece dearer than what loot asks for is bought too, but paid like the dearest of what is asked for.
- Worn pieces fetch less; with less than half of their uses left he does not take them.

He buys only what a **player** made at a workshop: weapons, tools, armour, shields and jewellery. Bought and found things are nothing for him, and each piece he buys
**once**: what came out of a chest before can go to a merchant.

He looks for what your drop tables can ask for. A table that only drops where nobody asks (that of the urns, while *Urns And Barrels* are off) is no reason to buy.

## 4. The settings

**Items ▸ Black Market…**, page *Settings*. They are kept in `Assets/Resources/SimpleMovements/Settings/BlackMarketSettings.asset`.

| Setting | Meaning |
|---|---|
| **Turn On / Turn Off** | The whole option. What the dealer holds is kept for when it is turned on again |
| Who Makes The Loot | [§2](#2-what-comes-out-of-a-chest) |
| Who Asks | Chests, Bosses, Elites, Mobs, Urns And Barrels |
| Never Swapped | Items nothing takes the place of: a story item, a reward you made by hand |
| Tell Who Made It | The line for the finder |
| He Buys | Weapons, Tools, Armour, Shields, Jewellery. What he does not buy, loot does not ask for |
| Nothing Worse Than | The makers' words from *Crude* to *Masterwork* |
| He Pays | In percent of what the work is worth, at the usual price. A line under it shows what a sword would fetch |
| His Purse Can Run Dry | Off: he can always pay. On: he pays from a purse that fills with every hour somebody plays, and with 40 % of the worth of everything loot asked for and did not find |
| Your Drop Tables | What of each table can be a player's, and who makes its gear |
| Prices Move | Slowly, Normal, Fast |
| Into The Loot After | Minutes of play until a piece he bought can be found (2) |
| Currency | Empty = the project's default currency |

**What Happens Now**, while the game runs: the last things that happened in plain words (*A chest asked for Swords worth 30 to 90: there is none, so the table's own
Iron Sword came out*), what is wanted and how its price stands, what waits to be found, and the buttons of [§1](#1-see-it-in-three-minutes). *Start Over…* forgets everything.
With *Log Drops* on in the Item Drop Manager the same sentences are written into the Console.

**I want to…**

| … | Do this |
|---|---|
| make loot like Albion's | *Who Makes The Loot*: Only Players |
| keep the treasure of my boss as I made it | open its drop table, *Made By Players*, *Who Makes Its Gear*: Server-Made |
| let players' work into a table that holds only potions and materials | open the table, *Made By Players*, *One Thing More*: for example 25 % |
| make crafting worth more | raise *He Pays*; or sell no finished weapons at your merchants |
| have livelier prices | *Prices Move*: Fast |

## 5. One table that is different

Every drop table has a section **Made By Players** in its inspector:

- **Who Makes Its Gear**: as in the settings, or something else for this table. A table that is rolled inside another one keeps its own answer; when two rows
  give the same item, *Server-Made* wins.
- Which of its items a player's piece can come instead of, which it can come with, and which always stay.
- **One Thing More**: the chance of a player's piece on top of the roll, and of what kinds. Any piece that waits, whatever it is worth. It also counts for a table that is
  rolled inside another one, whenever that one comes up. The *Drop Chance* of the Item Drop Manager multiplies it like every other chance.

## 6. How close it is to Albion Online

| In Albion Online | Here |
|---|---|
| When a mob dies, the game looks through the stock of the Black Market. In stock: the mob drops it. Not in stock: a buy order is made | the same, for chests, bosses, elites, mobs and (if you like) urns |
| From a number of open orders on the price rises; plenty in stock lowers it | the same, by what was asked for and sold lately |
| Only equipment | the same: weapons, tools, armour, shields, jewellery |
| Players cannot buy at the Black Market | the same |
| Orders are for one item of one tier and quality | orders are for a kind and a price class: every piece here is one of its own, no two swords are alike |
| The money of the orders comes from the silver mobs would have dropped | with *His Purse Can Run Dry* on, from what loot missed; else he can always pay |
| The merchant keeps a part of the cheap goods for himself | he does not. A piece leaves the game at a merchant: it lies on his shelf (*Resell Bought Items*), and what nobody bought there is gone when he restocks |
| All equipment in the game is made by players | your choice: *Only Players*. Sets and items with powers still come from the tables, because players cannot make those here |
| NPC shops sell little; players trade with each other on markets | let your [merchants](../NPC/03-Merchant-Setup.md) sell materials and tools rather than finished gear. Players sell to each other at the [player market](16-Player-Market.md) (an option of its own), or trade face to face |

## 7. What your other systems do in it

| System | Changed? |
|---|---|
| **Drop tables** ([12](12-Item-Drops.md)) | Rolled as before. Between the roll and the drop there is one new place where something may change what was rolled (`ItemDropManager.Supplier`); it is empty while the market is off. Tables have three new fields; older ones work as they are |
| **Crafting** ([Crafting](../Crafting/README.md)) | Not changed. What a workshop makes remembers its design, maker, quality and wear, and that is what is sold and found. A made piece notes that a dealer had it once |
| **Inventory, wallet** | Used as they are, with the same care as at a merchant: the piece leaves the bag, the money comes, both are stored |
| **Saved characters** (servers with accounts) | A bag with much forged gear is written smaller ([§8](#8-multiplayer-and-saves)); characters saved before are read as they are |
| **Dungeon chests, urns, mobs** | They now say who opened, broke or killed them. A chest that stays empty while the market is on says so |
| **Merchants** ([NPC](../NPC/README.md)) | Not changed. They pay 40 % for everything, always; the dealer pays more for good work, and only for that |

## 8. Multiplayer and saves

The market is where the game rules run: offline, on the host, on the server. Clients ask the server through the dealer's window, and see players' pieces like any other
item. There is nothing to set up.

- **Saved** with the world (`WorldStore`, part `blackMarket`): what waits, what was asked for and sold, the purse. Its clock is hours of play, so nothing happens while nobody plays
  (a server that runs day and night counts only while somebody is on it).
- The pieces themselves are the crafting system's own files (`Crafting/Items` in the save folder). Copying a world to another machine, copy that folder too: pieces whose files
  are missing are kept aside until they are back.
- **A crash may lose a piece, never double one.**
- **Servers with accounts:** crafting is locked for players of the character database until *Allow Unordered Flows* is on in the Persistence Settings
  ([Networking 15](../Networking/15-Persistence-Login-and-Transfers.md)). Until then the market stays closed there, and every table gives what stands in it.
  - A forged thing remembers all its parts and how each was worked, and that is saved with the character. A record has room for seven daggers, or for about twenty-five
    pieces of armour, worn and in the bag together. With more the bag can no longer be saved, and every sale, drop and pickup is refused: sell what you forge, do not hoard it.
  - What is found is written to disk before it is handed out: three at once and two a second for the whole server. When a raid fells a room in one blow, some give the table's own instead.
- **Each server process has its own market.** City and dungeon servers that run as separate programs with separate worlds do not share one.
- When the world cannot be saved (it is open in another window of the game), the market is closed as well.

## 9. In code

| Class | What it is |
|---|---|
| `BlackMarketRules` | The numbers and what they mean: price classes, how a price stands, what a piece fetches |
| `BlackMarketBook` | The book: what was asked for, sold, and waits. Pure C#, no scene |
| `BlackMarket` | The market of this game: open or closed, saved with the world, and the `ILootSupplier` of the drop tables. `Changed`, `Lately` |
| `BlackMarketGoods` | What an item is to the market: its kind, its worth, whether it is special, who made it |
| `BlackMarketService` | Looks at a bag and buys, where the rules run |
| `BlackMarketDealer`, `BlackMarketWindow` | The NPC option and its window |
| `ILootSupplier`, `LootDrop` | The place in the drop tables. Write your own to change loot in another way |
| `INPCService`, `NPCServices` | An NPC option whose window asks questions: at once offline, through the server online. For options of your own |

- Loot from your own scripts can ask as well: name the looter, `ItemDropManager.Drop(table, tier, position, gameObject, 1f, player)`. Without one the table gives what stands in it.
- Another price rule: `BlackMarketRules.Level`. Another idea of what is special: `BlackMarketGoods.IsSpecial`.
- **To take the option out of the project** delete `Items/BlackMarket`, `EditorTools/Items/BlackMarket` and `Tests/Items/BlackMarket`. Nothing else names them.

## 10. Troubleshooting

| What you see | Why |
|---|---|
| Chests give what they always gave | *What Happens Now* says why in words. The market is off, or nobody has sold such a thing, or it is still on its way (2 minutes), or the table holds nothing players could make, or that source does not ask (*Who Asks*) |
| My sword does not come out | It answers only what asks for its kind and price class (*What Waits To Be Found* says which). A table must hold such a weapon, or give *One Thing More* |
| He does not take a piece | The reason stands under it. *Nobody looks for such things here* = no drop table holds one of that kind; *Only dearer ones are wanted* = the tables hold only dearer ones; *Nobody could fight with that* = Create Design Templates; *I had that one before* = he buys a piece once |
| Weapons no longer drop | *Only Players* is chosen, and players sell too few. That is meant; *Players First* never gives less than before |
| My boss's own sword was replaced by another | It has no effect, trait, element or resistance, so it counts as a plain one: put it under *Never Swapped*, or set the table to *Server-Made* |
| He is closed | He says why. A saved market that cannot be read is never written over: *What Happens Now ▸ Start Over…* puts it aside |
| Old pieces turn up after testing | They were saved with the world: *Start Over…* |
| Nobody can craft on my server | *Allow Unordered Flows* ([§8](#8-multiplayer-and-saves)) |
| *Black Market…* is not in the Items menu | A folder is missing. The option needs `Items/BlackMarket`, `EditorTools/Items/BlackMarket` and the other files of the same update |
