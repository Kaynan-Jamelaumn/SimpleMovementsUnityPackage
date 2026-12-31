# 16 — Player Market

Players **sell to each other** at an NPC, as at Albion Online's marketplace: put something up at a price, and somebody buys it, also while you are away. Who looks
for something orders it and pays in advance; whoever has it sells it to them at once. Money and goods wait until their owner comes.

It is an **option**: off until you turn it on. It is not the [Black Market](15-Black-Market.md): there an NPC buys what players made and puts it into the loot. Here players
deal with players, and nobody else buys or sells. Both can be on together.

**Scripts:** `Items/PlayerMarket/` (the book of offers and orders, the server side, the clerk and the window), `EditorTools/Items/PlayerMarket/` (its editor window),
`UI/Ledger/` (the look of both markets' windows), `Tests/Items/PlayerMarket/`, `Tests/UI/`.

- [1. See it in three minutes](#1-see-it-in-three-minutes)
- [2. The clerk's window](#2-the-clerks-window)
- [3. Where do I sell it?](#3-where-do-i-sell-it)
- [4. The rules](#4-the-rules)
- [5. The settings](#5-the-settings)
- [6. With a second player](#6-with-a-second-player)
- [7. What is kept](#7-what-is-kept)
- [8. How close it is to Albion Online](#8-how-close-it-is-to-albion-online)
- [9. Servers](#9-servers)
- [10. In code](#10-in-code)
- [11. Troubleshooting](#11-troubleshooting)

---

## 1. See it in three minutes

1. **Items ▸ Player Market… ▸ Turn On.**
2. Under **Is Everything There?** press the buttons until its title says *yes* (blue lines are only good to know): the Item Database, which must know your items, and a market clerk in the scene.
3. Press **Play**, and turn to the page **What Happens Now**.
4. **Give Me Things And Money.** Bars, fresh meat and a used tool lie in your bag.
5. Talk to the clerk (Interact). On the tab **Sell** choose the bars, write a price, **Put Up For Sale**, *Sure?*
6. Back in the editor: **A Stranger Buys What I Offer**. The game tells you so, and the money is in your purse.
7. **A Stranger Sells Something**, **A Stranger Orders What I Carry**: buy it, or sell it to them at once.

The strangers are pretended players, for trying both sides alone. They are saved with the world like everybody else: **Send The Strangers Away** takes them and all
that is theirs out again.

## 2. The clerk's window

| Tab | What is there |
|---|---|
| **Buy** | *For Sale*: what players offer, with the lowest price of each. *Wanted*: what players look for, and what they pay (**Sell Yours** leads to it in your bag). *Everything*: all goods there are in your game, also those nobody sells, to order them. On the left the kinds of goods, above a search |
| **Sell** | Your bag. What cannot be sold says why. Beside a stack somebody looks for stands what they pay |
| **My Offers** | What you sell and what you ordered: ask another price, or take it back |
| **Waiting For You** | What you ordered and somebody brought, what nobody bought in time, and what happened lately. **Take Everything** |

- What is all alike (ore, bars, new swords) is bought **by number**, from the cheapest offer on. What there is something to say about - a used sword, a forged one, a rune, a casting - is a line of its own, with what
  it can do.
- **Order** a thing on its page: how many, for how much each, and for forged gear how good it must be at least. The money is paid at once and waits; what is not brought comes back.
- What somebody **worked by hand** - a skinned hide, a bar from the smelter, a cut stone - cannot be ordered, for no two are alike: it is put up for sale. (The hide and the bar of the same name under *Everything* are
  those of merchants and chests.)
- **Sell … Now** sells to those who ordered it, at their price. **Put Up For Sale** asks your own price; if somebody pays that much already, it is sold at once.
- The price that stands there first is a proposal: what the cheapest one like it costs, or what such things usually fetch, or something between what a merchant pays and asks.
- Everything that cannot be undone takes two clicks. With *Shift* the − and + buttons go in tens. *Escape* first lets go of what is chosen, then closes.

The **usual price** is the middle one of the last nine sales. Between the same two players only the newest counts, so two friends cannot make a price. It is shown from three sales on.

## 3. Where do I sell it?

| | Merchant | Black Market dealer | Player market |
|---|---|---|---|
| Who buys | the NPC, always | the NPC, what loot asks for | other players |
| What | nearly everything | weapons, tools, armour, shields and jewellery players made | nearly everything |
| Pays | 40 % of the worth | about 60 % of the work, by demand | what a player will give: as a rule between 40 % and 100 % |
| When | at once | at once | when somebody comes; at once if somebody ordered it |
| Costs | nothing | nothing | a small fee, and a tax on the sale |

**Give the market room.** A merchant who sells iron bars for 10 leaves nobody a reason to dig for ore. *Is Everything There?* says which of your merchants stock things that players gather or make; let them
sell tools and seeds instead.

## 4. The rules

- **One market for the whole world.** Every clerk opens the same one. Put one in the city, near the merchants and the dealer.
- The **better price** comes first, among equal ones the **older**. When an offer and an order meet, the price of the one that **stood there first** counts. Nobody trades with themselves.
- The **fee** is paid for putting something up, at least one coin, and is not given back. Another price costs it again. Ordering is free (a setting), buying and selling to an order are too.
- The **tax** is taken from what the seller gets. It takes money out of the game, which merchants and quests bring in.
- An offer or an order **ends by itself** after 100 hours of play; goods and money go back to their owner. An hour counts only while somebody plays.
- Every player has **30 places**: offers, orders, and things that wait for them. In the whole market there is room for 1,500 offers and 500 orders; when all of those are in use, a bigger order takes the place
  of the smallest one, whose money comes back.
- **Food spoils** while it is for sale. What is spoiled is taken down and goes back.
- An order must pay at least what any merchant pays.
- **Never sold here:** packed bags (unpack them), severed limbs, grimoires, crates with an animal in them, quest things, items with *Can Be Sold* off, the coin item itself, what is worn, loaded, or used up,
  and what you list under *Never Traded*.
- Wear and quality stay with each piece. Nothing is repaired or made new by lying in the market.

## 5. The settings

**Items ▸ Player Market…**, page *Settings*. They are kept in `Assets/Resources/SimpleMovements/Settings/PlayerMarketSettings.asset`.

| Setting | Meaning | From the start |
|---|---|---|
| **Turn On / Turn Off** | The whole option. Off, all clerks are closed; what lies in the market is kept | off |
| Fee (%) | For putting something up | 1 |
| Fee On Orders Too | As in Albion Online | off |
| Tax (%) | Of what a sale brings | 5 |
| Currency | Empty = the project's default currency | empty |
| Players May Order | Off: only offers | on |
| End After (hours) | Hours of play; 0 = never | 100 |
| Places Per Player | Offers, orders and waiting things together | 30 |
| Show Names | Buyers see who sells, and sellers who ordered. Off, as in Albion Online, nobody does; who made a forged piece always stands on it | off |
| Never Traded | Items that are never sold here | none |
| Log Every Deal | Who, what, how many, for how much, in the Console. A dedicated server always does it | off |

Three buttons set fee and tax: **Normal** (1 and 5), **Like Albion** (2.5 and 8, orders cost the fee too), **Among Friends** (0 and 0, names shown).

**How long are 100 hours?** For four friends who play a few evenings a week about two months, for twenty players about ten days. A server that is never empty has them in four days: take 200 or more there.

**Another currency** later: a market that holds money keeps the money it has, and is closed until the settings say that one again, or until you start over (*What Happens Now* has a button for each while the game runs).
Making the project's *Default Currency* later is no other currency for the market: it takes the place of the Gold the game makes itself until then. Purses do not follow, though: everybody begins with the starting
amount again. Make it before people play.

**What Happens Now** shows, while the game runs, every offer and order with who and how much, what waits for whom, usual prices, who is here, and the last deals in plain words. It is also the way to look into a world
that was played before: press Play. *Start Over…* empties the market, also of other people's things; it asks first, and puts what there was aside in the world's file.

## 6. With a second player

1. Put the clerk into the **City** scene, and save the scene (Ctrl+S): a session loads it from its file.
2. **Network ▸ Build ▸ Client.** A client that was built before does not know the market.
3. **Network ▸ Play In Editor As ▸ Host.** The game starts by itself ([Networking 00](../Networking/00-Start-Here-Multiplayer-Basics.md)).
4. Start the built client (double click), with **another character**, and join.
5. Put something up in the editor, and buy it in the client. The seller is told at once, wherever they are.
6. The other way round: put something up in the client, close it, buy the thing in the editor, and join again with the same character. The market greets them with what they earned.

Alone, without a second machine: two characters of your own trade with each other too. Put something up with the first, go back to the character selection, and buy it with the second.

## 7. What is kept

| | Bag | Purse | Player market |
|---|---|---|---|
| Single player | no | yes | yes |
| Host | no | yes | yes |
| Dedicated server **without** a character database | no | yes | yes |
| Dedicated server **with** one | yes | yes | yes |

- Where bags are not kept, take things out of the market when you want to use them, not before you leave: what lies in the market is safe, what lies in the bag is gone when the game ends. The window says so.
- **Single player and hosting are two worlds.** What you put up alone is not there when you host.
- The market is part of the world's file (`Worlds/`), under `playerMarket`. Forged pieces are files of the crafting system beside it (`Crafting/`): copy both when you move a world.
- **A crash never doubles anything.** What was just handed in or out may be lost with the last seconds; the log says so when it can (*LOST*, with every piece and whose it was).

## 8. How close it is to Albion Online

| In Albion Online | Here |
|---|---|
| Sell orders and buy orders; the best price first; the older order's price counts | the same |
| 2.5 % for putting up and changing, 8 % tax (4 % with Premium) | 1 % and 5 %, or *Like Albion* |
| Buy orders cost the fee | free, unless *Fee On Orders Too* is on: on a small server they are what gets trade going |
| 30 days | hours of play, because a small world is not played day and night |
| A market of its own in every city | one for the whole world: with few players several would all be empty |
| Nobody sees who sells | the same, or with names |
| Money of a sale comes at once, goods wait at the market | the same |
| Orders by tier, enchantment and quality | by design and least quality for forged gear, else by item: things have no tiers here |
| Price history as a chart | the usual price and the number of sales |
| NPCs sell a few basics, players the rest | your choice: see [§3](#3-where-do-i-sell-it) |

## 9. Servers

- The market runs where the rules run. A client only asks: which slot, which offer, how many, what price it saw. Everything is looked up again on the server, and only goods that exist can be asked for or ordered.
- With a character database, what a player hands in is stored with the character first, then the book has it; what they take out is written out of the world first, then stored with the character.
  Taking everything along is one write of the world, however much it is.
- *Allow Unordered Flows* in the Persistence Settings: the market works without it, but crafting, brewing and farming are locked for database characters until it is on ([Networking 15](../Networking/15-Persistence-Login-and-Transfers.md)).
- **Back up the database and the `Worlds` folder together.** An older one of the two brings goods back that were sold, or loses some.
- A player is known by their character. Turning **accounts** on gives everybody a new one: let them empty their places in the market before.
- While the world cannot be written, the market is closed: nothing is handed out that could not be noted.
- Each server process has its own market. City and dungeon servers with separate worlds do not share one.

## 10. In code

| Class | What it is |
|---|---|
| `PlayerMarketBook` | Offers, orders, boxes, prices. Pure C#, no scene |
| `PlayerMarketRules` | The numbers and what they mean |
| `PlayerMarket` | The market of this game: open or closed, saved with the world. `Changed`, `Lately` |
| `PlayerMarketGoods` | What a thing is to the market: its kind, its words, its worth, whether it may be sold |
| `PlayerMarketService` | What the clerk does: puts up, sells, buys, orders, takes back, hands over |
| `PlayerMarketFlows` | The two ways goods and money go in and out, and what happens when the database does not answer |
| `PlayerMarketClerk`, `PlayerMarketWindow` | The NPC option and its window |
| `NPCAsking` | Asks an NPC's questions one after the other, and again when an answer is lost. For windows of your own |
| `LedgerUI`, `LedgerArt` | The look: board, paper, tabs, slots, coins, buttons, drawn in code. For windows of your own too |

- **Another look:** the colours stand at the top of `LedgerUI`. The three typefaces lie in `UI/Ledger/Resources/Ledger`; put others there under the same names. A currency's own *Icon* takes the place of the coin, else the
  coin has the currency's *Color*.
- **To take the option out of the project** delete `Items/PlayerMarket`, `EditorTools/Items/PlayerMarket` and `Tests/Items/PlayerMarket`. Nothing else names them. (`UI/Ledger` stays: the Black Market's
  window uses it.)

## 11. Troubleshooting

| What you see | Why |
|---|---|
| *There is no player market in this game* | It is off: Items ▸ Player Market… ▸ Turn On |
| *… is not in the Item Database: it cannot be kept here* | *Is Everything There?* ▸ *Add Them* |
| Nobody buys | Alone nobody else exists: only another character of yours could. Try the strangers. With others: it costs more than at your merchants |
| *You play without a character of your own* | The scene was started without a character, or the same character is in the game twice |
| *All your 30 places are in use* | Take something back or along, or raise *Places Per Player* |
| My things are gone after a restart | They lay in the bag, which only a character database keeps ([§7](#7-what-is-kept)) |
| It is closed | It says why: the world cannot be saved, another money, or a saved market that cannot be read. The last is never written over: *Start Over…* puts it aside |
| *That is being confirmed* | The database takes its time. A message tells how it ended; nothing is lost |
| An offer is gone | It ended after its hours, or went bad: look under *Waiting For You* |
