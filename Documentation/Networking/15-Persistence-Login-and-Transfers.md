# 15 - Persistence: accounts, login, saved characters and safe transfers

Stage 1 of the scaling plan. Before this page a networked character lived and died with the session: the client brought
a character file, the server played it, and nothing the player earned was kept anywhere the server could trust. Now
the **server keeps the characters**: players log in to an account, choose a character the server holds, play it, and
everything they own is stored by the server in a database - safely, even when the server crashes, restarts, or hands
the player from the city to the open world to a dungeon.

**Nothing changes until you ask for it.** Without the `PersistenceSettings` asset (or with `-nodb` on the command line)
the network game works exactly as before. With it, running everything on one machine from the editor still takes
four clicks and no installation (see [Quick local run](#quick-local-run-in-the-editor)).

| You want | Read |
|---|---|
| To try it in the editor, now | [Quick local run](#quick-local-run-in-the-editor) |
| To know what a player goes through | [From the login to the world](#from-the-login-to-the-world) |
| To know what is stored | [What is saved](#what-is-saved-and-what-is-not) |
| To trust it | [The authority model](#the-authority-model-one-authoritative-copy) and [What was proven](#what-was-proven-and-what-was-not) |
| To run a real server | [PostgreSQL](#postgresql-for-a-real-server) and [Security](#security) |
| To find something that does not work | [Troubleshooting](#troubleshooting) |
| To plan Stage 2 | [What this prepares](#what-this-prepares-for-stage-2) |

---

## Quick local run in the editor

Everything below happens on your machine. The default database is **a folder of files** (no installation, no server).

1. **Network ▸ Persistence ▸ Create Settings (quick local run)**.
   This makes `Assets/Resources/SimpleMovements/Settings/PersistenceSettings.asset`. (Delete the asset, or untick
   *Use Database* in it, and the game is as it was before.)
2. Open the **Bootstrap** scene and run **Network ▸ Add Missing Relays To Network World
   (open scenes)**. This gives the **Net Login** relay an object of its own, **Network Login** (and, in a scene made before,
   takes it off the *Network World* object). Save the scene, then run **Fix Scene Network Ids (open scenes)** once.
   (**Network ▸ Persistence ▸ Check Setup** lists anything else that is missing: the Item Database, the Character Catalog.)
3. **Network ▸ Play In Editor As ▸ Host**.
4. The host's own player logs in by itself as the account `dev` (no password: the *dev login*, only for the host's own
   window). A brand-new account goes straight to the **character creation** screen - the same one the offline start
   screens use. Make a character and you are in the city. Next time, the character you played last is entered at once.

Look for these lines in the Console:

```
[Persistence] Character database open: local file (<folder>), server 'main' (generation 1).
[Persistence] 'dev' enters the world as 'Aria'.
[Persistence] 'Aria' loaded (version 3).
```

Stop the game and play again: the character is back with its inventory, money, level, health and place. To see what is in
the database: **Network ▸ Persistence ▸ Show Local Database Contents**. To open the folder: **Open Local Database Folder**. To start
over: **Reset Local Database** (deletes every account and character).

Several windows on one machine (**Network ▸ Run ▸ Server And Two Clients**; the editor builds them as development builds and starts them
with `-allowinsecuredev`, which is what lets the local server run without a pepper or a key of its own): the two clients are *not*
the host, so they show the login screen. Make two accounts there. (To let every window enter as `dev` while testing on your own machine, tick *Dev Login For
All Connections* - never on a server other people can reach.)

> Only one process can use the local-file database at a time: the folder is locked while it is open. A host in the editor
> and a built dedicated server on the same folder cannot run together - the second one is refused with "in use by another
> process" (use PostgreSQL, below, when several processes must share characters).

---

## From the login to the world

```
client connects ─► server says what it offers (accounts? dev login? registration?)
        │
        ▼
 login screen ──► Log in / Make a new account      (or the dev login on the host's own window)
        │
        ▼
 character list ─► Play / New character / Delete   (skipped when "Auto Enter Last Character" is on)
        │             the server checks the account owns the character and nobody holds it
        ▼
 the server takes the character (a lease), loads it ─► spawn gate opens ─► the player appears in the city
        │             the player is frozen while the character is put back: profile, progression, inventory,
        ▼             money, vitals, knowledge, place. Nothing is stored until ALL of it is back.
   playing ─► autosave, saves after changes, hand-offs between realms, trades ─► disconnect: final save, lease released
```

Rules the server applies, whatever the client says:

- **The client never sends a character any more** (when accounts are on). The server loads it from the database; the old
  "client sends its character file" path is closed (`ServerSetCharacter` and `ServerSetName` return at once).
- A character is made on the creation screen, sent once, **validated by the server's own rules**, and stored. The copy the
  creation screen keeps on the player's machine is deleted: the database is the truth.
- Account names: 3-32 of letters, digits, `_ - .`. Passwords: 8-128 characters, not the account name, not on the short list
  of the worst passwords. Character names: 2-20 characters of letters, digits, single spaces, `-`, `'`, `_`; unique among living
  characters (case-insensitive). At most `Max Characters Per Account` (default 5).
- A wrong name and a wrong password look the same (and cost the same time). After 5 wrong passwords an account waits a growing
  time; one connection that tries many accounts is slowed too.
- A character that is **held** by another session cannot be entered. If the holder is a connection that is gone, the server
  lets the old session go first, so a player who lost their connection can come straight back.
- A character that **cannot be loaded** (damaged data, an error while putting it back) is released **untouched** and the player
  returns to the login screen: a half-loaded character never overwrites the stored one.
- If the database is down, nobody can log in (the screen says so): the server does not let players play unsaved.
- **Game version check (optional).** With *Only Same Build* on, or builds listed in *Accepted Builds* (or `SM_ACCEPTED_BUILDS`), a
  game whose version (Unity's `Application.version`, from Player Settings) is not on the list is refused at login, registration and
  resume with a plain message ("This game is older than the server... Update the game to play here."), before any character is
  loaded: two builds never share a world, so a save written by a newer build is never read by an older one. See
  [Game version check](#game-version-check) below.

To go back to the character list in the game, call `NetLogin.Instance.RequestLeave()` from a menu of your own (the player
is stored and removed, and the list comes back by itself when the server answers; the last character is not entered again by itself).
During a fight the player first waits: see [Leaving during a fight](#leaving-during-a-fight). Without such a menu, disconnect and
connect again; with *Auto Enter Last Character* off you get the list at every login.

---

## What is saved, and what is not

A character is a **header** (id, owner, name, version, lease) and **sections** of text the database treats as opaque. Each save
sends only the sections that changed.

| Section | Holds |
|---|---|
| `profile` | The character made on the creation screen: race, class, traits chosen, appearance. Written when it is created. |
| `card` | One line for the character list ("Elf · Ranger · Lv 7"). |
| `progression` | Level, experience, skill / attribute / stat-upgrade points, every stat point spent, trait points, traits learned in play. |
| `vitals` | Health, stamina, mana, hunger, thirst, sleep, sanity, body heat, oxygen. |
| `inventory` | Every item in the hotbar, bag and equipment slots, in its slot, with its uses, rounds and state; the quick slots; the definitions of items **made at runtime** (crafted pieces), so a server that never saw them can rebuild them. In a record longer than 64 KiB they are packed to about a fifth (`DefinitionText`): a forged blade is more than 100,000 characters long, and a second one did not fit before. |
| `wallet` | Money (with `Keep Wallet In Database` on, the default). |
| `location` | The realm and place the character was last seen. |
| `knowledge` | The crafting, alchemy, harvesting and agriculture journals and skills (`Save Knowledge`). |
| `injuries` | The body: every part's condition, injuries and illnesses with treatment and progress, missing limbs, immunities (base64 of the injury controller's own save; `""` = healthy). |
| `runes` | The rune user's soul: integrity, the absorbed runes, concept knowledge, spells and their ability keys, the grimoire's serial and "given" flag (the soul's own JSON). |
| `effects` | What runs on a clock: the **timed effects** of the status managers (a heal or a poison over time, a regeneration, a healing / damage / speed / carry factor for a while), the **ability cooldowns and charges**, the **temporary traits**. See [Timed effects, cooldowns and temporary traits](#timed-effects-cooldowns-and-temporary-traits). |

Things that **cannot be put back are kept, not dropped**: a stack of an item that is no longer in the Item Database stays in the
section (`unresolved`) and is tried again at every load; a balance of a currency this build does not know stays in the wallet
section. A rename or a removal of content never destroys a player's property.

**One record, one source of truth.** With a database running, the injuries and the rune soul are sections of the record, and the old side
stores that kept them in the server's world file (`InjurySaves`, `RuneSoulSaves`), the wallet store (`WalletSaves`) and the four
per-character journal files (`CraftKnowledge`, `AlchemyKnowledge`, `HarvestKnowledge`, `AgriKnowledge`: a file keyed by the character's *name*)
are **switched off for database characters** (`PersistenceHooks.ServerManaged`): they neither load nor write. Without a database they work exactly as before.
Every section that is read goes through a bounded, strict shape check first (`SectionLimits`: size, nesting, array lengths, no NaN, no raw control
characters; the injury bytes are walked field by field): the text may come from a database a compromised node wrote. A damaged *injuries* or
*runes* section restores the default (healthy body, fresh soul) and logs a line; a damaged section that holds items or money **refuses the load** (the
character is released untouched) rather than being overwritten with a default. What the server is about to write is checked the same way, so a
section that could not be read back (a NaN position, say) is never stored.

**Not part of the character record** (they are not lost; they live where they always did, the server's world file): housing leases and
the animals' book, the rune **grimoire ledger** (the pages of a grimoire are world state keyed by the book's serial, not character state: the soul keeps
the serial and the "given" flag), the agriculture notebook (a per-name file, not economic). A character's housing follows it between *sessions on the
same server*, but **not between separate server processes** - that is Stage 2 work (see below). Anything else a player carries around that is not in the table
starts fresh at login, exactly as it did on an offline start: a cast in progress (it is not resumed), what an animation or a weapon was in the middle of.
If your game adds player state that must last, add a section (see [Adding your own data](#adding-your-own-data)).

### Timed effects, cooldowns and temporary traits

Before the `effects` section a relog was a cure: every poison, sickness from bad meat and debuff was gone, and every cooldown was ready. Now:

| What | While the player is away | At the next login |
|---|---|---|
| An effect that adds an amount **tick by tick** (a heal or a poison over time) | waits | the ticks it still owed, each the same size as before, over (at most) the time it had left |
| An effect that added its amount **at its start** and then only waited | - | nothing: its amount is already in the saved `vitals` (starting it again would give it twice) |
| A **modifier** applied at once (a healing / damage factor, a regeneration, a speed or a carry limit, for a while) | waits | the whole of it, for the time it had left |
| A modifier that **builds up** tick by tick | waits | what it held at the save, at once, plus the ticks still to come (the part still to build ends up to one tick early) |
| An **ability cooldown**, a lock, a missing charge | **keeps running** (wall clock) | what is left; a charge whose recharge ended while away is back |
| A **temporary trait** | waits | for the time it had left |

Relogging is not a way to gain anything: a heal relogged every second still heals exactly its amount, and a poison still hurts exactly its amount (a test
replays that; the first tick of a resumed effect comes at once, up to one tick earlier than it would have, so a relog can make it come a little sooner, never bigger).
Effects and temporary traits wait while the player is away because they act on the character; cooldowns run on the wall clock so a relog never resets one, and
never extends one either.

How it works: each status manager records what a timed effect was started with (amount, length, tick, routine, whether it changes something for a while and
gives it back), the save writes what is left, and the restore starts it again **through the manager's own public `Add...Effect` method**, named in a fixed switch
(`TimedStateSections`; no reflection). Every rule of what comes back is plain C# in `TimedStateRules` (tested in a container), and a section read from the database
passes the shape check and then `TimedStateRules.Sanitize`: a record a compromised node wrote cannot start a routine the game would not start (a strict
`Apply...Routine` name **and** the fixed switch), nor an absurd amount, length, tick or count (64 effects, 64 cooldowns, 32 traits at most). For an effect of your
own to be kept, start it through `AddEffect(..., routineName: nameof(YourRoutine))` and add it to the switch; an effect started without a routine name is not saved.
A cooldown comes back to the same slot when it still holds the ability, else to the first slot that does; an ability the character no longer has, or a trait the
catalog no longer knows, is skipped.

A fix that came with it: the carry-limit effect (`WeightManager.ApplyWeightIncreaseEffectRoutine`) now raises the limit by its amount and gives exactly that back,
like every other timed modifier. Before, its all-at-once form *set* the limit to the amount, and an effect that was replaced or stopped early never gave its change back.

---

## When it is saved

| When | What happens |
|---|---|
| Every `Autosave Seconds` (30) | The whole character is captured; **only the sections that changed** are written. The first autosave of each player is spread randomly so a server does not save everyone in the same frame. |
| `Change Save Delay Seconds` (2) after an item, money or level changes | The same, sooner; changes in between go together. |
| A **trade** completes | Both players are stored in **one atomic transaction** (items and money of both, or neither). |
| A player **moves** between the city, the world and a dungeon | A hand-off (below): the realm left is committed first. |
| The player **disconnects**, quits or is kicked | The final state is stored and the lease released (during a fight, once the fight is over for the character: see [Leaving during a fight](#leaving-during-a-fight)). |
| The **server stops** (Stop Play, Ctrl+C, quit) | Every player is captured and stored before the database closes. |

If a save fails (the database does not answer), it is **tried again** every couple of seconds. A write whose answer never came is
resolved by looking at the stored *nonce* (every save carries a unique one), so the server knows whether it landed and never writes
it twice or assumes it did not. If the database stays away for most of the lease's life, the server **freezes the player** ("Reconnecting
to the character database...") because another server could take the character after the lease runs out.

---

## Leaving during a fight

A character that leaves the world while it is **in a fight** (it hit or was hit less than *Fight Calm Seconds* ago, 10 by default) does
not vanish at once: otherwise quitting would save a character that is losing a fight.

| What the player does | What happens |
|---|---|
| Goes back to the character list (`RequestLeave`) outside a fight | They leave at once, as before. |
| ... during a fight | The server answers *"You are in a fight: you leave the world after 10 s without fighting, in 60 s at the latest. Attacking calls it off."* The character stays, still played, and leaves by itself once it has not fought for *Fight Calm Seconds*, and at the latest *Fight Max Stay Seconds* (60) after the request. `NetLogin.Leaving`, `NetLogin.LeaveWaiting` and the `LeaveWaitChanged` event let a menu show it. |
| ... and then lands a hit (their own direct hit: damage over time, reflected damage and a summon's hits do not count) | The leave is called off: *"You attacked, so you stay in the world. Ask to leave again when the fight is over."* |
| Quits the game, loses the connection or is disconnected (kick, ban, idle while the server is full) during a fight | The character **stays in the world, owned by nobody**: it stands still and can still be hit, until it has not fought for *Fight Calm Seconds*, at the latest *Fight Max Stay Seconds* after the drop (or after the leave request, if they had asked first). Then it is stored and removed like any other player. Nothing calls this off. |
| Logs in again while that character still stands there | The standing character is stored and removed at once, and the player enters again where it stood, with what it had. |

- Being hit again moves the leave later, but never past the latest time: somebody who keeps hitting a body cannot keep it in the world
  for ever. Both times are held to ten minutes, whatever the settings say.
- A character stays only while its saves work: if its session is lost or fails, it goes at once (and nothing is written over the stored
  character, as always).
- The host's own player is never kept (it leaves only when the server stops), and a server that stops stores everybody first, as always.
- The times are **tuning values**, not measured ones: choose what suits your game's fights. With *Stay During Fights* off everybody leaves at once.
- In the server's log: *"'Name' dropped during a fight: the character stays in the world until the fight is over for it (60 s at most)."*
  and later *"'Name' leaves the world (its connection had dropped during a fight)."*

**How the body is kept.** When a connection drops, Fish-Net first raises its "client left" event and only then despawns the objects
the connection still owns. This was read in Fish-Net's own source (`ServerManager`, `ServerObjects.ClientDisconnected` and
`NetworkObject.RemoveOwnership`) on its main branch (4.7.5); the 4.6 release tags could not be listed from here. The login relay takes the
player object's ownership away during that event, so the object is no longer one of the connection's objects. If your Fish-Net version
behaves differently, the body simply goes with the connection and is stored as before: nothing is lost. Check for the first log line
above in your first test.

The rule itself (`CombatLogRule`: who waits, until when, and when a leave is called off) is pure C# with its own tests
(`PersistenceCombatLogTests`, run outside Unity, every deliberate break of the rule caught). The Fish-Net glue in `NetLogin` was
type-checked against stand-ins and not run in Unity.

---

## The authority model: one authoritative copy

The point of Stage 1 is that **a character can never be played in two places at once, an item can never be duplicated by moving
or crashing, and an acknowledged save is never lost.** The mechanism is small and the same for every database:

**Leases and epochs.** To play a character a server takes a *lease* on it: (which server, which realm, an *epoch*, an expiry). Taking a
lease succeeds only when nobody holds a live one, and **every grant increments the epoch**. A lease is live until it expires *or* its server
restarts (every server registers a new *generation* when it starts, which voids all its earlier leases at once - a crashed server's
players can log in again immediately, not after a timeout).

**Compare-and-swap saves.** Every write names the lease (server, epoch) **and the version it expects**. The database applies it only if
both still hold, in one transaction:

| Answer | Meaning |
|---|---|
| `Fenced` | The lease changed hands (another epoch, another server, a restart): this writer is a **zombie** and its write is refused. It can never overwrite the new holder's data. |
| `Conflict` | The stored version moved: someone wrote in between. |
| `Frozen` | The character was handed off: the source can no longer write it. |
| `Unavailable` | The database did not answer. The write may or may not have landed: the nonce settles it later. |

**Hand-offs (city ↔ world ↔ dungeon).** Leaving a realm is a *transfer* with three steps, each one atomic in the database:

1. **Begin** (source): in one transaction the source's *final* state is committed, the lease becomes `InTransit` (every further write
   by the source is `Frozen`), and a *ticket* names the destination realm, with an expiry (`Transfer Seconds`, 60).
2. **Accept** (destination): only the realm named in the ticket, before it expires, can take the character: a **new epoch**, the ticket
   consumed. Asking again with the same transfer id (an answer was lost) returns the same grant: it is **idempotent**.
3. **Abort** (source, if the destination cannot take it): the source takes the character back under a new epoch.

If the destination never accepts, the ticket's expiry ends the lease and the next login takes the character **with the state the source
committed in step 1**. There is no moment where two realms may both write, and none where the state is only in memory.

**Trades.** Before a trade, both characters' earlier writes are settled; after the items and money change places, both are stored in **one
atomic multi-character commit** (`SaveMany`). If that commit cannot be made, **both** characters are marked lost and reloaded from their last
stored (pre-trade) state: neither side keeps the goods nor loses them.

| Guarantee | Held by |
|---|---|
| **No duplicate items** | One writer per character (epoch fencing); a trade changes both sides in one commit; a hand-off commits before it releases; a failed commit reloads the stored state rather than keeping the in-memory one. |
| **No lost committed transaction** | A save is acknowledged only after the commit (the local-file database also flushes to disk; PostgreSQL commits). Unanswered writes are settled by nonce, never assumed. Failed saves are retried. |
| **Never two authoritative copies** | Leases with epochs; generation registry; `Frozen`/`Fenced`; a server that cannot reach the database freezes its players before a lease could be taken over. |

---

## Databases

Three providers, **one set of rules** (`CharacterRules`) so they behave identically - the same test suite runs against all of them.

| | Local file (default) | PostgreSQL | SQLite |
|---|---|---|---|
| For | The editor, a LAN host, a small server | A real server; separate city / dungeon processes (Stage 2) | One file shared by several processes on one machine |
| Install | Nothing | The **Npgsql** driver in `Assets/Plugins` | `Microsoft.Data.Sqlite` (or `Mono.Data.Sqlite`) and its native library in `Assets/Plugins` |
| Processes | One (folder lock) | Many | Several on one machine |
| Setup | None | An empty database and a user | None |

**Local file.** All data is in memory; every commit is appended to a write-ahead log (`wal-N.log`) as **one frame with a length and a
CRC32**; the whole state is periodically written to `snapshot.bin` (written aside, then swapped in). After a crash, a frame that is not
complete and valid was never acknowledged and is cut off; a damaged frame in the *middle* of the log makes the database **refuse to open**
instead of guessing. The folder is `<persistent data path>/Database` unless you set `Folder` (`Open Local Database Folder` shows it).
Back it up while the game is stopped (copy the whole folder). `Flush To Disk` (on) makes every commit reach the disk before it is
acknowledged; off is faster, and a power cut (not a crash of the game) may lose the last second.

### PostgreSQL for a real server

1. Install the **Npgsql** DLL **and the DLLs it depends on** (the NuGet package's `.nuspec` lists them) in `Assets/Plugins`. The package
   itself only needs `System.Data.Common`: it finds the driver by name when the database opens, and says exactly what to install when it is
   missing. Be aware: the database code was tested against Npgsql 8 on .NET 8 **outside Unity**. Npgsql inside Unity's Mono runtime needs its
   dependencies copied by hand and some versions do not load there, so try your Npgsql version in your Unity version early (**Persistence ▸
   Check Setup** says whether the driver is found; a server start says why it could not connect). If the version you chose does not
   load, try another one; the local-file database needs no driver at all, so the game stays runnable meanwhile.
2. Create an empty database and a user that owns it.
3. **Network ▸ Persistence ▸ Create Settings (PostgreSQL server)**. It turns the dev login and the auto-enter off.
4. Give the server its connection string **outside the build**:
   ```bash
   export SM_DB_CONNECTION="Host=db.example;Port=5432;Database=simplemovements;Username=sm;Password=...;SSL Mode=VerifyFull"
   ./Game.exe -batchmode -nographics -server -serverid city-1
   ```
   (a password belongs in `SM_DB_CONNECTION` or in a file named by `-dbconnfile`, never in `-dbconn`: the command line is visible to every user of the machine.) Do **not** put a password
   in the settings asset: it is built into the game. *Check Setup* and the build refuse it. `SSL Mode=VerifyFull` is required for a database on another machine (add
   `Root Certificate=<ca file>` for a private CA).
5. The first server that starts creates the tables (or run **Copy Schema Script (PostgreSQL)** yourself and turn `Create Schema` off).
6. A build with **IL2CPP and managed code stripping** may strip the driver (it is found by name, so nothing references it). Keep it with a
   `link.xml` next to your assets: `<linker><assembly fullname="Npgsql" preserve="all"/></linker>`. (Mono builds, the editor and a Windows /
   Linux dedicated server on Mono need nothing.)

### Command line and environment

| Option | Environment | Meaning |
|---|---|---|
| `-nodb` | | No accounts, no saved characters: the game as it was before (for this run). |
| `-db local\|postgres\|sqlite` | `SM_DB_TYPE` | Which database (overrides the asset). |
| `-dbpath <folder>` | | The local database's folder (or the SQLite file's folder). |
| `-dbconn "<connection string>"` | `SM_DB_CONNECTION` | PostgreSQL / SQLite connection string. **Without a password** on the command line (a password there is a startup problem). |
| `-dbconnfile <file>` | `SM_DB_CONNECTION_FILE` | A file (owner-only) that holds the connection string, password included. |
| | `SM_DB_ALLOW_INSECURE=1` | Accept a link to another machine without verified TLS (a network you trust). |
| | `SM_PASSWORD_PEPPER_FILE` | A file (owner-only) with the password pepper(s): the current one first, retired ones after it. Safer than `SM_PASSWORD_PEPPER` (and `SM_PASSWORD_PEPPER_OLD`), which stay for development. |
| `-noconsole` | | A dedicated server does not read commands from its terminal. |
| `-allowstaffcommandsunencrypted` | | Take staff commands from the game over a transport that is not declared encrypted (see [Operator commands](#operator-commands-on-a-running-server)). |
| | `SM_STAFF_ACCOUNTS` / `SM_ADMIN_ACCOUNTS` | Staff accounts added to the settings' lists, separated by commas. |
| `-serverid <id>` | `SM_SERVER_ID` | This server's name in the database (`city-1`, `dungeons-1`...). Leases are held under it. **Give every process of one game its own**; a restart of the same id voids its earlier leases at once. Default `main`. |

---

## Editor tools

**Network ▸ Persistence**

| Entry | Does |
|---|---|
| Create Settings (quick local run) | Makes the asset with the zero-setup defaults. |
| Create Settings (PostgreSQL server) | Makes it for a real server (no dev login, no auto-enter). |
| Select Settings | Selects the asset. |
| **Create Account...** | Makes an account by hand in the configured database - the way in when `Allow Registration` is off (a server for invited players). Works with PostgreSQL while the server runs; the local-file database must not be in use. |
| **Account Admin (ban, unban, reset password)...** | Look an account up; **ban** it (a number of days, or for good, with a reason); **unban**; **reset its password**; **end every session** of it. Every action is written to the audit trail under the name you give. Works on the configured database: PostgreSQL while the server runs (through a VPN or an SSH tunnel; never expose the database to the internet), the local-file database only while nothing else has it open. A player who is online leaves within about a minute when the server is another process. |
| **Server Console (Play Mode)...** | The operator's commands for the host or server that is playing (the same as a dedicated server's terminal): players, kick, say, ban, save, stop... |
| **Generate Invite Codes...** | Makes strong random codes for a launch and copies them as the `SM_INVITE_CODES` value. Also tick *Invite Code Required* in the settings. |
| **Backup Local Database...** / **Restore Local Database From Backup...** | Copies the local-file database folder to a time-stamped folder, and puts one back (what it replaces is kept next to it as `.before-restore-<time>`). Both refuse while the game or a server has the database open. |
| **PostgreSQL: Copy Backup And Restore Commands** | The `pg_dump` / `pg_restore` commands for the configured database, without its password. |
| **After Restoring A Backup...** | The step that must follow a restore (a new database instance id, every resume token deleted, every session ended). Run it once with every server stopped. |
| Open Local Database Folder | Shows the folder in the file manager. |
| Show Local Database Contents | A **read-only** window: accounts, characters, who holds each (server, epoch, state), where each was last seen, and the recent changes of authority. Works while a server is running. |
| Reset Local Database | Deletes the folder (every account and character). Not while playing. |
| Copy Schema Script (PostgreSQL / SQLite) | The SQL on the clipboard. |
| Check Setup | Lists what is missing: the asset, the driver, the Item Database, the Character Catalog, the Net Login relay, a password in the connection string, an open dev login. |

**Network ▸ Build** also has **Live Dedicated Server (release)...** and **Live Client (release)...**: release builds for real players into `Builds/Live/`, after a check of the settings (a client with no pinned server key, or one that trusts the first key it sees, and a server with no accounts or with an open dev login are refused; a transport that is not declared encrypted, a guard that is not on Enforce and the local-file database are warnings). The *Local ...* builds of the same menu are development builds for the Run menu only.

**Setup ▸ Validate ▸ Network Setup** (and the Project Validator window) also warns when Persistence is on but the open scene's Network World has no Net Login relay.

---

## Settings reference

`PersistenceSettings` (`Assets/Resources/SimpleMovements/Settings/`). Every field has a tooltip; the important ones:

| Field | Default | Notes |
|---|---|---|
| Use Database | on | Off = the old behaviour (same as `-nodb`). |
| Backend | Local File | Local File / PostgreSQL / SQLite. |
| Connection String | empty | Never a password here: use `SM_DB_CONNECTION`. |
| Server Id | `main` | See `-serverid`. |
| Allow Registration | on | Off: the login screen has no account creation; use **Create Account...**. |
| Max Characters Per Account | 5 | |
| Password Iterations | 600 000 | PBKDF2-HMAC-SHA256. The server never uses fewer than 600 000 whatever this says. A hash made with fewer is **upgraded at the owner's next login**. |
| Dev Login For Host | on | The host's own player logs in without a password as `Dev Account Name`. **Off for anything other people can join.** |
| Dev Login For All Connections | off | Lets every window enter as the dev account (local multi-window tests). **Never on a reachable server.** |
| Auto Enter Last Character | on | Skip the list. |
| Autosave Seconds / Change Save Delay Seconds | 30 / 2 | |
| Lease Seconds | 45 | Renewed by every save and a heartbeat (every third of it). |
| Transfer Seconds | 60 | How long a hand-off may stay unfinished. |
| Restore Timeout Seconds | 30 | A character that takes longer to load is given up (released untouched). |
| Keep Wallet In Database | on | Money lives in the character record (so a trade moves items and money in one commit). Off: money stays in the world file as before. |
| Save Knowledge | on | The crafting / alchemy / harvesting / agriculture sections. |
| Log Saves | off | One log line per save. |
| Only Same Build | off | Refuse a game whose version (`Application.version`) is not the server's own. See [Game version check](#game-version-check). |
| Accepted Builds | empty | Other versions that may log in, separated by commas (e.g. `1.4.0, 1.4.1`). `SM_ACCEPTED_BUILDS` on the command line adds to it. |
| Moderator Accounts | empty | Accounts with the moderator commands in the game (F8), separated by commas. `SM_STAFF_ACCOUNTS` adds more. See [Operator commands](#operator-commands-on-a-running-server). |
| Admin Accounts | empty | Accounts with every command in the game. `SM_ADMIN_ACCOUNTS` adds more. Keep it short. |
| Server Console | on | A dedicated server reads commands from its terminal. `-noconsole` turns it off. |
| Stay During Fights | on | A character that leaves or drops during a fight stays in the world until the fight is over for it. See [Leaving during a fight](#leaving-during-a-fight). |
| Fight Calm Seconds | 10 | Seconds without hitting or being hit after which a character is out of the fight. A tuning value. |
| Fight Max Stay Seconds | 60 | The longest a character stays after its player asked to leave or dropped. A tuning value. |

---

## Game version check

Two builds of a game in one world is a source of bugs no test catches: a newer build writes a section an older one misreads, an older client sends what a newer
server no longer expects. The version check keeps them apart, **off by default** (a game that is never patched needs nothing):

- Turn on **Only Same Build** (the server accepts its own `Application.version`), and/or list versions in **Accepted Builds** or `SM_ACCEPTED_BUILDS`
  (comma, semicolon or one per line; at most 16, each at most 40 printable ASCII characters). A hub (`Tools~/Hub`) reads `SM_ACCEPTED_BUILDS` the same way.
- A game on the list logs in as before. A game **not** on it is refused at **login, registration and resume** with a message that says which version the server
  accepts and that the game must be updated; nothing is loaded, no account is made, the connection stays open (the player can read it), a resume keeps its token
  (the updated game resumes with it). A refused try is counted (`sm_account_build_refused_total`) and logged as a security event.
- **An older game that does not send its version is refused too**, with "This game is older than the server": a game from before this check cannot be told apart
  from one that hides its version, and the point is that it does not play.
- Not checked: the host's dev login (the host's own window is the same build) and a redirect redeem between servers (the player was already checked by the first one).

How it travels: when the check is on, the server's feature frame (a `Pong` with a reserved nonce, which older clients ignore) says so, and the game answers inside the
secure login channel with its version (a `Ping` with another reserved nonce, so the cluster's relay list of account messages does not change). The server keeps the first
one it receives. **This is not anti-cheat**: a modified game can send any version it likes. It is a guard against honest mismatches - a player who did not update, a
server that was not restarted.

Upgrading with it on: put the new version in *Accepted Builds* next to the old one, update the servers, publish the game, then remove the old version. With a cluster,
the hub is updated before the nodes (the order in Stage 2's runbook): the hub's section allow-list must know the `effects` section before a node writes it, or that
node's saves are refused.

## Operator commands on a running server

The same commands work in three places:

- **The terminal of a dedicated server.** Type into the server's standard input; the replies go to the server's log (`[Console] ...`). On for a batch-mode build
  (*Server Console* in the settings; `-noconsole` turns it off). A server started by a service manager usually has no terminal: the reader then simply ends.
- **The editor.** **Network ▸ Accounts ▸ Server Console (Play Mode)...** while a host or a server is playing.
- **In the game, for staff.** The accounts in *Moderator Accounts* and *Admin Accounts* (and in `SM_STAFF_ACCOUNTS` / `SM_ADMIN_ACCOUNTS`) are told their role after
  the login and get a console on **F8**; the game's own controls pause while it is open. The host's own player counts as the server's console. A player without a
  role sees nothing, and a staff command typed by one is answered "Unknown command." (the staff verbs are not revealed).

| Command | Who | What it does |
|---|---|---|
| `help` (`?`) | moderator | The commands this caller may use. |
| `players` (`who`, `list`) | moderator | Every connection: client id, account, character, and how long it has not moved (from one minute on). |
| `status` | moderator | How many are connected and in the world, whether the server keeps accounts, a restart that is counting down. |
| `kick <player> [reason]` | moderator | Disconnects the player, who sees the reason on the start screen. The character is stored as at any disconnect. A player is named by account, by character, or as `#clientId`; when an account and another player's character have the same name, the account is meant. |
| `say <message>` (`announce`, `broadcast`) | moderator | A banner every player sees (at most 200 characters; line breaks and characters that reorder or hide text are removed). |
| `ban <account> <days\|perm> <reason>` | moderator: at most 7 days; admin: any length | Bans the account and ends its sessions now: whoever is playing on it is disconnected. The reason is required and kept in the audit trail. Days are `3` or `3d`; `perm`, `permanent`, `forever` or `0` mean for good. |
| `unban <account>` | admin | Lifts a ban. |
| `endsessions <account>` | admin | Ends every session and remembered device of the account (an incident). |
| `save` (`save-all`) | admin | Stores every character in the world now. |
| `stop [seconds] [reason]` (`restart`, `shutdown`) | admin | Tells everyone "The server restarts in 1 minute (reason). Your character is stored.", warns again at 30, 15, 10, 5, 2 and 1 minutes and at 30, 10, 5, 4, 3, 2 and 1 seconds (those shorter than the countdown), then stores everyone and ends the process. Default 60 seconds, at most 3600; `stop 0` stops now. One countdown at a time. |
| `cancel` | admin | Calls off the countdown and tells everyone. |

The rules:

- **Rank.** A staff member never acts on an account whose role is the same as theirs or higher: a moderator cannot kick or ban another moderator, an admin cannot ban
  themself or another admin. The console can.
- **Audit.** Every staff command, and every console command except `help`, `players` and `status`, is written to the server's log as
  `[Operator] <who>: <line> -> <reply>`, with control characters removed so a typed line cannot forge a log line. Bans and unbans are also in the account audit trail
  under `console` or `staff:<account>`.
- **Over the network.** A staff command can ban people or stop the server, and gameplay traffic is only as safe as the transport (page 16, 5.1). So the server takes
  staff commands from the network only when *Transport Is Encrypted* is ticked in the Security Settings, from the host's own player, in the editor (or a development
  build started with `-allowinsecuredev`), or when it was started with `-allowstaffcommandsunencrypted`. That last option is printed as a relaxation at start: someone on
  the network path of a staff member could inject a ban or a restart as them. The terminal and the editor window always work.
- **Rate.** The staff command is a guarded server call (`login.staff`: 4 at once, 1 a second, 512 characters a line).
- **Staff lists** are read when the server starts: change them, then restart the server. A name that is not a valid account name is ignored with a warning.
- **Restarting.** `stop` ends the process. Bringing it back is the job of whatever runs the server: a service manager (`Restart=always` in systemd,
  `restart: always` in Docker) or your hosting panel.
- A database error is told to staff as "The account database is not available right now."; the detail stays in the server's log.
- A server that keeps no accounts (no database, `-nodb`) answers bans with "This server keeps no accounts"; kick, say, save and stop still work. For a cluster, use
  **Account Admin** in the editor against the shared PostgreSQL database.

## Security

- **Passwords are never stored**: PBKDF2-HMAC-SHA256 with a random salt per password and at least 600 000 iterations (the server raises anything lower
  to that floor; a hash made with fewer is upgraded at the owner's next login), compared in constant time. With a **pepper** (a secret that lives outside
  the database: `SM_PASSWORD_PEPPER_FILE`, the safer place, or `SM_PASSWORD_PEPPER` for development) the derived key is also wrapped with it, so a stolen database
  alone cannot be attacked offline. The database remembers that a pepper protects it: a server that starts with no pepper, or another one, for such a database
  **refuses to start** (it would otherwise register new accounts with the weaker hash or answer every login as a wrong password); the first start with a pepper wraps
  every older unpeppered hash without anybody's password (`AccountService.WrapLegacyHashes`, so dormant accounts are protected too) and raises the minimum scheme,
  after which an unpeppered hash is no longer accepted. Hashing runs off the main thread, under a budget. The login answer for an unknown name costs the same as
  for a wrong password (an account with an older, cheaper hash, or one whose pepper is not held, pays the difference).
- **The password travels inside an encrypted, authenticated channel** (`SecureChannel`: Noise NK, X25519, AES-256-CBC + HMAC-SHA256). A client connects only to a
  server that proves it holds a key pinned in the Security Settings (or, in development, the first key it saw). Frames that carry a password are padded to a multiple of
  256 bytes, so their size does not tell a person on the path how long the password is. The channel ends **in the process that runs the account gateway**: in
  single-process mode (a host, or one dedicated server) that is the game process itself, so the server's operator, and any mod or plugin loaded into that process, sees a
  password in plain text after the channel ends there. Only in the **cluster** (hub and nodes, `SM_CLUSTER`) does a game server relay the encrypted frames
  without being able to read them (blind relay). Do not run code you do not trust inside the process that logs players in; do not tell players the operator
  cannot see their password unless you run the cluster.
- **The failed-login throttle is per account and per address, not per connection** (`LoginThrottle`): wrong passwords are counted for the (account, address) pair, for
  the address across accounts (credential stuffing and **spraying** many accounts), and for the account overall. An address the owner has logged in from is not held by the
  address-wide lock (a sprayer or a clumsy neighbour behind the same NAT does not lock the players known there), and the account-wide "distributed guess" rate does not apply to it.
  **Known limit (L1-F5):** the (account, address) pair keeps its own lock, so somebody who shares the owner's public address (a household, a dorm, a carrier's NAT) and knows the
  account *name* can keep failing and make the owner's **password** login from that address wait (30 s, doubling to 15 minutes; the attacker must keep failing about once per
  lock to hold it). A throttle cannot tell the two apart (the only difference is the password, and checking the password is the guess), so every rule that lets the owner through
  lets the neighbour guess at the same rate. The owner's ways in are a **remembered device** (a resume token never goes through this counter), another network, and the
  operator's reset. Admission to the hash is budgeted per address and for the whole server before any hashing starts.
- **A database on another machine needs verified TLS.** The driver's default (`SSL Mode=Prefer`) falls back to plain text and does not check the certificate, so
  everything that crosses the link (every password hash, every device-token hash, every transfer hash, and the ability to write any password hash) would be open to a
  person on the path. Opening a PostgreSQL link to a non-local host without `SSL Mode=VerifyFull` (or `VerifyCA`, or `Require` with the certificate checked) fails
  with the reason, unless `SM_DB_ALLOW_INSECURE=1` says you accept the risk on a network you trust. Passwords are never taken from the command line: `-dbconn` with a password
  is a startup problem; use `SM_DB_CONNECTION` or a file named by `-dbconnfile` / `SM_DB_CONNECTION_FILE` (owner-only).
- **The local-file database** (account names, password hashes, every character) lives in a folder only its owner can enter (0700) with files that only its owner can
  read (0600) on Linux and macOS; on Windows it is as private as the user's profile it lives in.
- **A stranger sees only the login relay.** A connection that has not logged in observes one object, **Network Login** (the login relay and nothing
  else: its observer ignores the realm rule so that a stranger can reach it). The **Network World** object with the game relays (parties,
  duels, door locks, housing, animals, terrain) has no observer of its own, so it follows the realm rule, whose first test is "has this connection
  logged in" (`ObserverGate`, tested in `SecurityObserverGateTests`). Players, mobs and everything in a scene follow the same rule. The server logs an
  error at start, and its self-check "Login relay" FAILS (a batch-mode server exits), when another relay shares the login relay's object, which is
  how a Bootstrap scene made before this change looks: run **Add Missing Relays To Network World** with it open and save it.
- **Every call a client can make is gated first** (`NetRpcGuard`, the first statement of every `[ServerRpc]` method; `Tools~/rpc_lint.py` and the
  build check refuse a handler that skips it): a connection that has not logged in may call nothing but the login relay's own two calls; a payload above
  its call's bound is dropped and struck; a call rate above its limit is dropped, and **sustained** excess collects strike points (one stall's burst
  of queued calls never does: the excess must go on, second after second, which is counted in seconds that had a real excess in them and forgiven
  slowly, so a flood that pulses with rests of a second or two is caught too). A connection at 6 points is disconnected. The mode is in the
  Security Settings: **Enforce** (the default), **Report Only** (everything goes through, what would have been dropped is counted and printed on the
  server's status line: use it while you calibrate the limits with a load test, never in production) or Off. The limits are modelled from how often
  the client really sends each call, **not yet measured with real players**: calibrate before you publish.
- **What the server sends back is budgeted too** (`NetPayloadBudget`): a few bytes of request can make the server send a whole field, workshop,
  carcass or housing picture, so each connection has an output budget for these replies (Security Settings: mode, burst, KiB per second; the status
  line prints what was refused). A relay that knows the size of what it would send asks first and builds nothing for a connection that cannot take
  it. Same advice: run it in Report Only first.
- **The biggest message a client may send** is capped by the network library (Fish-Net's Transport Manager ▸ *Maximum Client Packet Size*, 20 KiB by
  default, which honest traffic fits in: two secure frames are about 16.5 KiB). A call's argument is decoded by the library *before* any call limit can
  look at it, so this cap is the only bound on what a stranger's first message may cost. Security Settings ▸ *Max Client Message* (64 KiB by default) is
  the most this game allows: `NetBootstrap` LOWERS the library's cap to it when a server starts if it is higher or unlimited (never raises it; by
  reflection: the member is probed, never assumed), and the server's self-check "Network packet limit" reads it back, FAILS when the cap is unlimited,
  above the setting or below what honest traffic needs, and says what to set by hand when it cannot read it (Check Setup and the build refuse a
  setting outside 20-256 KiB). Not verifiable outside Unity: check it in the first server log.
- **Prediction input is not an RPC.** Fish-Net's `[Replicate]` (today only the player's movement) is a second way for a client to feed the server;
  the guard does not see it. Only the owner of a spawned player can use it, Fish-Net's own per-object queue bounds it (the Prediction Manager's limit on the replicates the server
  queues per client, "Maximum Server Replicates" in recent Fish-Net versions: check it in yours and keep it small) and the server sanitises every number before the step. `rpc_lint.py` flags every `[Replicate]` and
  `RegisterBroadcast` that is not marked `// rpc-guard-ok: reason`, so each stays a decision.
- **The dev login** never works for anyone but the host's own client unless you tick *Dev Login For All Connections*; *Check Setup* warns when it is on.
- `TokenSigner` (HMAC-SHA256 signed, expiring tokens bound to a purpose) is included for Stage 2: it lets one server give a client a proof it
  can show another server without the password. It is not used between realms of one process.
- **Account-level abuse controls** (`AccountService`, `AccountSessions`, `AccountSessionHandler`; every number is a **placeholder to calibrate** with the load test
  and the `sm_account_*` metrics, and a limit of 0 turns it off):
  - *Registration* checks the cheap things first and hashes last: a taken name is answered from one indexed lookup (same text as ever, no hash, no share of the
    server-wide ceiling) but still spends the address's registration budget, so probing names is rate limited (an answer for a taken name is faster than for a free
    one: the oracle is limited, not removed). Registrations are limited per exact address (8 an hour), per network (an IPv4 /24 or an IPv6 /48: 20 an hour) and
    for the whole server (60 a minute, split into a **reserved** 40 % that only a request in good standing may use (a valid invitation code, or a network that has
    made at most three attempts lately) and a **best-effort** 60 % for everybody, so one flood cannot take all of it). A request refused for budget or capacity reasons is
    answered "busy" and never starts a hash. A botnet of single attempts from thousands of networks still looks like quiet strangers: only the proof of work
    of the design (F2) closes that. Set `Persistence Settings > Invite Code Required` (or `SM_INVITE_REQUIRED=1`) and the codes in the environment variable
    `SM_INVITE_CODES` (comma separated; `InviteCodeBook.NewCode()` makes a strong one) for a launch or a flood: codes are kept only as keyed hashes, compared in constant
    time, and with no code set nobody can register (existing accounts log in as usual).
  - *Character names* are checked when a character is made: letters (one writing system per name), ASCII digits, single spaces, `-` and `'`; names that are the
    lookalike of a reserved word (`admin`, `gm`, `mod`, `system`, `support`, `staff`, `server`, `root`, `owner`, `dev`, `npc`, `guard`, `null`, `undefined` ... also
    as a word of a longer name or written with `0 1 3 4 5 7`, accents, full-width or Cyrillic/Greek lookalike letters) are refused. `NameSkeleton.Of(name)` is the
    comparison key (the uniqueness key of a character name uses it too). Account (login) names stay ASCII letters, digits, `.` `_` `-`.
  - *Per account, not per connection*: two sessions at most (a third login ends the oldest with "Logged in from another place"), six EnterWorld/LeaveWorld events a minute
    and ten seconds before entering again after a leave, ten character creations and three deletions a day, and a password change ends the account's other
    sessions (and a login that began before the change cannot finish after it). Limits answer with a message; they are never a strike or a kick.
  - *Strikes are calibrated*: a request sent before its minimum interval is not carried out and is a quarter of a point (forgiven at 0.05 a second), only a sustained pace (about
    eight such requests with almost no pause) turns each further one into a full point; a double-click while a request is pending, an outdated client, a
    profile the server does not know and a "busy" answer are never strikes. The first early requests of a burst are answered "Please wait a moment and try again"
    (a failed login result, a refused enter or a notice, whichever the client expects), so a client that clicked again a moment after a refusal is never left
    waiting for an answer that will not come; a sustained pace gets no answer.
  - *Logs and what clients are told*: an account name is logged only when it is a valid account name, otherwise as `invalid-name:` and eight hex digits of a keyed hash;
    every field the accounts module logs is escaped and cut to 96 characters; passwords, tokens, hashes and transfer ids are never logged. Clients get short fixed
    sentences: a banned account is told `This account is banned (ref 7F3A).` (the reason an operator wrote stays in the server's log under the same reference), a
    kicked client one fixed sentence (never text a relay or a client chose), and a database failure "not available: try again" (the detail stays in the log).

---

## Effect after acknowledgement: which flows are protected, and the crash windows

The rule (DESIGN2 3.5): **nothing outside a character's record (another record, the ground, a vendor's stock, a chest, the housing books) is released before the commit
that took the value out of the character is acknowledged by the database**, and a commit that fails or is unknown never lets the effect through. The pure part
(`ValueMove`, `CommitBarrier`, `ValueMoveGuard`, the escrow) is tested; the Unity call sites use it through `PersistenceHooks.CheckValueMove` / `CommitValueMove`
(and `ValueMoves`, the small door the item flows use). The value-move door (`ValueMoves.Active`) is open only while a database is configured (`PersistenceHooks.ServerManaged`); the login relay installs the hooks whenever it exists, but with no database every one of them does nothing for a player and the game behaves as before accounts (single player, the Editor and a Host with no setup keep working). With a database configured and the hooks missing (the relay was unhooked while players were online) a value move is **refused**, never let through unguarded.

Two directions, two orders (a crash between two writes must lose, never duplicate):

- **Value leaves the character** (a purse payment, a drop, a sale, a consumed item): the **character is stored first**, then the effect is released. A failed commit undoes
  the move in memory and announces nothing; an unknown one leaves the value in escrow (no further value move, no save of that character) and the effect is released, or
  the move undone, when the pump finds out (exactly once). A crash after the character commit and before the effect **loses the value** (a payment that bought nothing).
- **Value leaves the books or the ground for the character** (a withdrawal, a claim, eggs, a pickup): the **source is made durable first**, then the character is stored. If
  the character's commit is late nothing is undone (the source is final): the character keeps what it holds and the save is retried. A crash in between **loses the value**
  (money withdrawn that was never stored); it can never leave it in both places.

| Flow | Status |
|---|---|
| **Trades** (`NetTrading`) and the **Heist** ability (`StealItemEffect`: an item changes hands between two characters) | Protected: both characters in one atomic commit (`ValueMove.RunExchange`), "completed" is announced after it. A refused commit undoes **exactly that exchange** (the items and money that moved), never "back to the last stored state" (that would also undo every other flow since the last save). An answer that was lost (the database may hold the new state) leaves memory as the exchange made it, allows no further value move of either character, announces nothing, and is decided later by the session layer (stored: keep and announce; not stored: the undo runs). |
| **Housing, purse to books** (rent a room, extend a stay, place or change an order, deposit into the rent account) - `HousingService.Pay` | Protected, character first (the order is the pure `PaymentFlow`, tested against the real session layer with a background writer that writes the books at every possible instant): the books change (and are written) only after the purse's commit is acknowledged; if the books refuse, the money returns; an unknown commit says "being confirmed" and the player is told the result when it is settled. |
| **Housing, books to purse** (withdraw from the rent account) and **claim** of held items | Protected, books first: the world file is written and flushed (`WorldStore.CommitNow`), then the character. If the books cannot be written the move is undone in memory (a withdrawal exactly; a claim to the picture taken before it). |
| **Animals** (`AnimalDirector.Perform`): the vet's fee, feed, water | Protected, character first (`Settle` runs only after the commit is acknowledged; a failed commit gives everything back). |
| **Animals**: eggs, manure, a crated animal | Protected, book first: the animals' book is written synchronously (`AnimalDirector.SaveDurable`), then the character. |
| **Housing, the office pays what it owes** (`HousingDirector.PayOut`) | Protected, books first (the pure `PaymentFlow.BooksToPurse`): the books are written durably without the debt, then the purse is stored; refused while the character is not settled and tried again later. |
| **Drops** (drag out of the bag, forced death drops, a lost limb, an item with no room), **pickups**, **merchants**, **chest windows** | Wired through `ValueMoves` (see the header of `Networking/Core/Persistence/Game/ValueMoves.cs` and the comments at each call site). A drop removes the item from the bag in memory, stores the character and creates the world item only after the acknowledgement. A pickup **reserves** the world item, adds it to the bag, stores the character and only then destroys the world item (ground items are not durable, so a crash loses an item that was on the ground, never duplicates it). A merchant deal stores the character and releases the shelf only after the acknowledgement. A chest window is settled when it closes (see "what the player sees"). When a drop, pickup or deal is **not stored** it is undone to the picture of the bag taken before it, but only while nothing else changed the bag since (else only its own units are taken out, by type); units used while an answer was missing do not come back to the ground. |
| **Black Market** (`BlackMarketService`, `BlackMarket`; optional) | A sale: protected, character first - the piece leaves the bag, the money comes, the character is stored, and only then the market has the piece. A find: protected, market first - the world file is written without the piece (`WorldStore.CommitNow`) before it lies in the world; if that fails the table's own item drops. That write is limited for each player, and to three at once and two a second for the whole server (a raid that fells a room in one blow): what comes too late is the table's own item, too. Closed while *Allow Unordered Flows* is off, because then nobody can craft. |
| **Player market** (`PlayerMarketFlows`, `PlayerMarket`; optional) | In (an offer with its fee, an order with its money, a purchase): protected, character first - goods and money leave the bag and the purse, the character is stored, and only then the book has them; from then until the world file is written (a moment) a crash loses what was handed in. Out (what waits, a purchase, the money of sales): protected, book first - the world file is written without it, then the character is stored with it; what could not be stored waits in the box again. Taking everything along is one write of the world, limited for each player, and to four at once and three a second for the whole server. Nothing goes back to a place while the other one may hold it still, so nothing is ever doubled; what is lost for certain stands in the log (`LOST`) with every piece, its wear and the player's key, so that it can be given back by hand. Works with *Allow Unordered Flows* off. |
| **Crafting and alchemy stations, farming** (`SoilField`) | **Refused** for characters of the database (a short message) unless `Persistence Settings > Allow Unordered Flows` is on: these keep their own files (a workshop file, a soil file), and a crash between that file and the character record could double or lose an item. Looking at a field stays possible. Turn the setting on only if you accept that risk. |
| **Not protected** (listed, each with its crash window) | The card table's stakes (a crash can lose a stake: the table is not durable, so it cannot double one; a stake is taken only while the character is settled, like any value move), a rune absorbed into the soul right before a drop or a sale (value-move commits store the inventory and the wallet only: a crash before the next save loses the rune, never duplicates it), carcass loot, the item that a slot reduction drops (`SlotCreationManager`) and the ground items other flows spawn when a bag is full (`AnimalToolkit`, `AgriToolkit`, `OreDeposit`, `HarvestableCreature`): they keep the ordinary autosave crash window (a second or two, at most one autosave interval). |

### What the player (and the operator) sees

These are the rules a player runs into with a database running; each refusal is a short fixed sentence, never a kick and never a strike.

- **A housing chest window is open**: the character's inventory is **not written** to the database while the window is open, and drops, pickups, trades, sales and rent payments are refused with *"Close the chest first."* The stored
  chest and the stored character both stay as they were when the window opened; the close settles them in a fixed order (the stacks taken out leave the chest durably first, then one commit of the character, then the stacks put in
  enter the chest). A commit that is not stored undoes the window (the chest and the bag go back to what they were when it opened); one that is unknown waits and the chest shows *"Settling"* and cannot be opened meanwhile;
  one that can never be known gives the deposits up (a loss, never a duplicate; logged). A character whose persistence is already closed (it left, or lost its lease) never settles a window as if it were not a database
  character: the settlement is **not stored** and the window is undone. While an answer about anything else of the character is missing, the chest is not opened (*"Saving... try again in a moment."*): nothing of the
  character is written until then, so what it took out would be nowhere if it left before.
- **Saving...** (a trade or an earlier write of the character is unanswered, or a value move is in escrow), **Reconnecting to the character database...** (the lease was not confirmed for most of its life), **Your character is still loading**
  and **Your character cannot be saved right now** (a character of the database whose inventory cannot be captured or validated: too big, damaged, not ready; every drop, pickup and sale is refused, the server logs an error once, and the
  character is never let through unguarded): try again in a moment, or tell the operator if the last one stays.
- **A forced death drop** cannot be refused (a busy database must not dodge the penalty): when the character cannot be committed the loss stands, nothing is created on the ground and every item is logged with its place so an
  operator can compensate. A **lost limb** keeps the worn or held items on when its commit is refused. An item that finds **no room** when the bag is re-packed is dropped through the same commit, or waits out of sight and is dropped as
  soon as the character is settled (never left hidden for good).
- **Operator alarms**: a settlement that failed after the character's commit began, a value move that could not be undone because the bag changed meanwhile, a deal that could not be undone, a drop whose item could not be created after
  its removal was stored, and a character whose inventory can no longer be captured are logged as errors; each names the item so the audit history (`sm_character_history`) can be used to compensate.

**Crash windows that remain (honestly):**

- Between the character commit and the effect (above): a payment lost, an item not spawned. The audit history (`sm_character_history`) keeps a version of the record at hand-offs, trades,
  releases and every Kth autosave, so an operator can see and restore what a player lost.
- A disk that refuses the world file while a withdrawal or a claim is made: the move is undone, but if the process dies between a failed write and the undo, the books still hold the value
  (nothing duplicated, nothing lost). With the animals' book, a failed synchronous write is only logged: the character is stored by the next autosave, and a crash in that window could let the same
  eggs be collected twice (low value, rare, documented in the code).
- An outcome that can never be known (the character was taken by another server and written since): the session layer takes the safe direction of each kind (a drop does not spawn, a pickup
  consumes the reservation): at worst a loss.
- The grimoire ledger, the animals' book and the housing books are world files of ONE server process: the crash windows above are between a character and its own server's files, not between servers.

---

## The session executor and the pump

`SessionManager` can run in two modes (`PersistenceService` chooses; `ExecutorPlan` is the tested rule):

| Mode | Used by | What it means |
|---|---|---|
| **Inline** | the Editor, a Host, single player | Every database call runs on the calling (main) thread and returns its real outcome. Nothing to start, nothing to leak between play sessions. |
| **Pooled** | a dedicated server outside the Editor, or any headless (batch-mode) process | A small pool of dedicated background threads (`sm-session-*`) drains one mailbox per character: a save is queued (the newest capture wins) and the main thread never waits for it; a trade, a drop or a deposit waits at most the value-move deadline (1.5 s). |

Force either with `-sessionexecutor inline|pooled` or `SM_SESSION_EXECUTOR`. In pooled mode the **results come back on the main thread** (save results, lost sessions, the continuation of a value
move that was unknown): the runner raises queued events **every frame** within a 2 ms budget and runs the full maintenance pass (renewals, retries, parked redirects) **four times a second**, instead of once a second. A queued save that
the database could not take is retried by the character after about three seconds; every alarm of the session layer is written as an error line.

The server's status line (`PersistenceHooks.StatusLine`, printed by the headless server) carries: sessions by state (`LOST!` marks a lost one), the executor and backend, writes in flight, queue depth, events waiting,
**value moves in escrow** (`escrow N!` when above zero), unsettled trades, saves (average / maximum ms, KB), trades and value moves (how many unknown), failures, fenced / conflicts / alarms / faults, and log lines left out by the flood limit.
These are measurements of a running server: none of the numbers in this document were measured.

## Service lifecycle and the log

`ServiceHost` (pure registry `ServiceRegistry` + a thin Unity class) is the one place where every owner of a thread, a socket or a timer registers how to stop it. It stops everything, **last registered first**, on application quit, when the
Editor leaves play mode and **before the Editor reloads its assemblies**, so a thread or a port never outlives a play session and the next Play starts clean. A service whose stop raises game events on the main thread
(the persistence service, which stores every player first) runs on the caller's thread; the others run on a helper thread and are abandoned (never aborted) after the timeout, with one log line naming what did not stop. Registered today: the RPC
guard (state), the telemetry host (sampler thread, optional status socket), and the persistence service (stores and releases every character, then stops the account work queue, the executor pool and the database). The cluster node and the hub link
register the same way when they start (`ServiceHost.Register(name, stop)`). Reviewed and not registered: `WorldStore`'s writer (a short thread-pool job that drains itself) and the animals' book write (a one-shot task awaited by its own director).

`UnityLogSink` is the last gate before the log file: secret **keys** (password, pwd, psw, secret, token, pepper, privatekey, proof, cookie, grant, apikey, authorization, credential, ...) are written as `***` (a `nonce` is not secret), `password=x` and `Authorization: Bearer <token>` inside free text are scrubbed (an authorization scheme word is followed to the token behind it),
every control character is escaped so a line is one line, lines are capped (1 KiB; 2 KiB for errors), and a flood limiter bounds lines per category per second, over all categories, and characters per minute: a hostile client that makes the server log
cannot fill the disk, and what was left out is counted and reported in one summary line.

---

## What was proven, and what was not

**Proven, outside Unity, on the database and protocol (pure C#, ~150 NUnit tests, run against four providers - memory, local file, SQLite
and a real PostgreSQL 16):**

- the same contract on every provider (accounts, characters, leases, saves, hand-offs, deletion, audit);
- **crash injection** at each point of a commit (before, during and after the write; torn tail; corrupt middle; interrupted compaction; a
  second process on the same folder);
- **fault injection** in the session layer (writes that fail, writes whose answer is lost, a database that is down for a while);
- a **randomized chaos simulation** (several seeds x all providers): servers restart, hang and come back as zombies, characters are
  traded, handed off and taken over, with the database failing at random. After every step the checks hold: **every item exists exactly
  once, money is conserved, a character has at most one authoritative session, epochs and versions only grow**;
- **concurrency** on SQLite and PostgreSQL from several real connections: exactly one winner of a race for a lease, and opposite-order trades
  never deadlock;
- **mutation testing**: breaking the protocol on purpose (no fencing, a non-atomic trade, a single save during a trade, no recovery of an
  unanswered write, accepting any ticket) makes the tests fail, so they would notice such a bug.

**Not proven here - check when you first run it in Unity:**

- The Unity and Fish-Net layer (`Networking/Runtime/Persistence`, the editor tools, the section capture / restore, the login screen) was
  written and **type-checked against the repository's real declarations with stand-ins for Unity and Fish-Net, but never compiled or run in
  Unity**. Expect to read a Console message or two on the first run.
- Fish-Net serialization of `LoginInfo` / `CharacterEntry`, `JsonUtility` round trips of every section, and the login screen on your resolution.
- The Edit Mode tests in `Tests/Networking/Persistence/Persistence*Tests.cs` (run them in **Window ▸ General ▸ Test Runner ▸ EditMode**);
  the PostgreSQL ones run when `SM_TEST_POSTGRES` holds the connection string of an **empty test database** and Npgsql is installed (else they are skipped).

## Known limits

- **Ground items between players** (a player drops an item, another picks it up): a drop is spawned only after the dropper's removal is acknowledged and a pickup destroys the world item only after the picker's
  record is acknowledged, so a crash can **lose** an item that was on the ground (ground items are not durable) but never duplicate it. The flows listed as "not protected" in the table above still have the autosave window.
- **An answer that never comes**: a commit whose answer is lost keeps its value in escrow (the character may start no other value move) until the session layer finds out; if it can never be known (the character was taken by
  another server and written since) the safe direction is taken (a drop does not spawn, a pickup consumes the reserved world item, a trade keeps memory): at worst a loss.
- **Using what is in escrow**: while a pickup's answer is missing the character may still use the picked units. If it then turns out not stored, the units that were used are taken out of the ground item too (they are
  not released again), so nothing is doubled.
- **Value moves are rationed**: a character may start about six value moves at once and three a second (`ValueMoveBudget`), and a chest window that closes with changes costs up to two whole-world writes, so a character
  gets four such closes at once and one a second (`ValueMoves.DurableWriteBudget`); over the budget a move is refused ("One moment...") and a chest window is **undone** (nothing was stored). After several commits in a
  row that did not answer in time (`ValueMoveBreakerMisses`) value moves are refused at once for a while ("The character database is slow"), and when every commit thread of a pooled executor is waiting the move is refused
  immediately, so a hung database never makes the server's main thread wait out the deadline for every player.
- **Saves run on the main thread in the Editor and in a Host; a dedicated or headless server uses a thread pool** (see "The session executor and the pump" above; the
  paragraph that follows is about the inline mode). With the local-file database a save is a memory update and a
  small append; with a remote PostgreSQL it is a network round trip per save, so a slow database shows up as server hitches. A dedicated server's
  status line prints the average and maximum save time (`avg ... ms, max ... ms`): watch it before raising the player count, and treat moving saves to
  a worker as a Stage 2 optimisation to measure first, not to guess.
- Housing, the animals' book and the grimoire ledger are in the world file, not the character record (above). A Mage who moves to another server finds no ledger
  entry for the serial it carries and is given a new grimoire there: until the ledger is shared state, that is a duplicate book.
- Timed effects, cooldowns and temporary traits are kept (the `effects` section) to the precision of the routines' ideal ticks: the managers' own routines run on the frame clock,
  so a tick that lands within a frame of an effect's end can come or not, with or without a relog. A cast in progress is not resumed (its charge recharges from the save on).
  An effect started by code without its routine's name (`AddEffect(..., routineName: ...)`) is not saved.
- With a cluster, update the hub before the nodes: an older hub does not know the `effects` section and refuses saves that carry it (and counts them as policy strikes against the node).
- **Leaving during a fight**: a character that stays after a drop is owned by nobody, so it stands still and does not defend itself.
  Logging in again during the stay removes it and enters again where it stood (a few seconds out of the world while the scene loads).
  With a cluster, a player who comes back through **another** node during the stay is told to try again in a moment until the stay ends.
- One server process per local-file database (use PostgreSQL / SQLite to share).
- Passwords travel inside the secure login channel, but **everything after login (gameplay) is not encrypted or authenticated** by this package: run on a private network, a VPN or an encrypting transport, and read page 16 (Security model) for the full list of limits, including the ones that concern the owner of a shared address and the operator of a single-process server.

## Upgrading a Stage 1 database to schema 2

A server start never changes a Stage 1 database: it refuses it ("made by Stage 1 (schema 1)") and says to run the migration. **Stop every game server that uses the database first** - a
Stage 1 server that is still running keeps working on the old layout (it checks the schema only when it starts), and the rows it writes after the migration lack what schema 2 needs. For the
local-file database the operating-system lock on the folder refuses a second process; for SQLite and PostgreSQL the order "stop the servers, back up, migrate, start the new servers" is the only guard.

| Database | How | Backup it takes first |
|---|---|---|
| Local file (the folder) | *Network > Persistence > Migrate Local Database To Schema 2*, or `DatabaseMigrator.MigrateLocalFile(folder)` | the whole folder to `<folder>.bak-v1-<utc>`, verified byte for byte |
| SQLite, PostgreSQL | the menu entry *Migrate SQLite or PostgreSQL Database To Schema 2*, or `DatabaseMigrator.MigrateSql(options, new MigrateOptions { Backup = ... })` | `SqliteFileBackup(directory)` (a `VACUUM INTO` copy), `PgDumpBackup(directory)` (`pg_dump -Fc`, needs the tool and has a time limit), or a `DeclaredBackup` for one you made yourself |

* The change is made in one transaction (SQL) or one swap of the snapshot (local file): killed at any step, the old data is untouched and the next run finishes it. A migration without a backup is refused.
* `MigrationReport.Committed` says the database IS schema 2 now. It can be true while `Success` is false: the integrity check of the result found problems in the *data* (an orphan character, for example).
  Nothing was lost; the findings are in `Integrity`, the Stage 1 original is in the backup.
* Names are compared by a skeleton key. Names that now look the same as an older character's keep their own key and still work (`NameCollisions`; one audit line each); rename one of each pair.
  When the skeleton algorithm changes later, run the migrator again: it makes the keys again (backup first) and reports the collisions, in the same way, for a schema 2 database.
* Stage 1 had no size limits except 2,000,000 characters a section. Schema 2 caps a section at 256 KiB and a character at 2 MiB. Such characters keep every byte; they can be saved, made smaller and
  logged out, but not made bigger. They are listed in `MigrationReport.Oversize`, in audit lines of kind `migration.oversize`, and as warnings of the integrity check. (A character far over the caps
  also gets no history snapshot, because a snapshot that large could not be read back.)
* Accounts that ever logged in, or have a character that was ever played, count as having entered the world (the "never entered" account clean-up never erases them).
* Do not run the printed schema script on a Stage 1 database; if it was run, the migrator still finishes (every step can be repeated).
* The migration uses a PostgreSQL advisory lock (`727274001`) that every schema creation also takes; a hub's "one hub" guard must use another key.

## Troubleshooting

| You see | Cause and fix |
|---|---|
| Console: *The Bootstrap scene has no Net Login relay (on its own 'Network Login' object)* | Run **Network ▸ Add Missing Relays To Network World (open scenes)** with the Bootstrap scene open, save it, then **Fix Scene Network Ids (open scenes)**. In the editor the run then goes on *without* accounts so you can still play. |
| Console: *the login relay shares its NetworkObject ... with NetSocial, ...* (and the self-check "Login relay" FAILS) | The Bootstrap scene is from before the login relay got its own object: a stranger would receive the state of the game relays. Run **Network ▸ Add Missing Relays To Network World (open scenes)** with it open and save it. |
| Console: *Output budget ... replies dropped* / *Call guard ...* on the status line | The guards refused something. In Report Only they only count; in Enforce a call over its limit or a reply over the budget is dropped. If honest players are affected the limits are too low for your game: calibrate them with a load test (Security Settings). |
| Console: *The character database could not be opened: ... in use by another process* | Another process (a built server, a second editor) holds the local database folder. Close it, or use PostgreSQL. |
| Console: *PostgreSQL needs its ADO.NET driver, which is not installed* | Put the Npgsql DLL (and dependencies) in `Assets/Plugins`. |
| Login screen: *This server's character database is not available* | The server could not open the database; its Console says why. Nobody can log in until it can. |
| *The character could not be loaded in time* / *could not be loaded (...)* | The player did not start in `Restore Timeout Seconds`, or one of the sections failed to apply. The character was released **untouched**; read the Console exception above it. |
| *Your character is being played from another place (or could not be saved)* | The database says this server no longer holds the character (a takeover after the lease ran out, or a restart): the player is disconnected so it cannot overwrite the new holder. |
| *Reconnecting to the character database...* | The server cannot reach the database; players are frozen until it can. |
| *A character is still loading* (trade) | One of the two characters has not finished loading, or a previous save could not be settled: the trade is cancelled, nothing moved. |
| A client joins a server **without** accounts but never gets a character | The client has the Persistence Settings on, so it did not ask for a character on its own screens (it expects the server to keep them), but the server runs with `-nodb` or has no asset. Give both sides the same setting: untick *Use Database* (or pass `-nodb`) on the client too, and it picks its character locally as before. |

## Adding your own data

Player state that must last goes in a **section**: a short text (JSON) the database stores without reading it.

1. Add a `[Serializable]` data class and `Capture...` / `Restore...` methods to `CharacterSections` (they read and write through the components
   the game already has).
2. Add the name to `SectionNames` (lower case letters, digits, `_ . -`, at most 64 characters).
3. Call them from `PlayerPersistence.CaptureAll()` and `Restore()`.

Give the data class a `version` field: sections outlive the code that wrote them.

## What this prepares for Stage 2

Stage 2 (separate processes for the city and dungeon hosts, open-world zone servers, dynamic dungeon-host allocation, monitoring, anti-cheat,
bot load tests) is **only partly built**: the pure building blocks (the secure node link, the hub core, the node client, the redirect logic, telemetry,
anti-cheat engines, the capacity governor, the load-test kit) exist and are tested in a container, and a hub program (`sm-hub`) serves the players' login
through nodes that only relay it, but the runnable cluster (the redirect and takeover coordinator, the Unity glue that moves a player between processes) does not.
Page 17 lists what exists, what does not and in which order to build the rest.
What Stage 1 put in place for it:

- **Realms are named** (`city`, `world`, `dungeon:<run id>`) and every hand-off between them already goes through the database protocol
  (begin / accept / abort with tickets and epochs) - **today inside one process, with the same calls two processes would make.**
- **Servers are named** (`-serverid`), have generations, and the database tells a restarted server's leases apart from live ones.
- **PostgreSQL** is the shared store several processes can use; every operation is a transaction that locks only the rows it touches.
- `TokenSigner` can sign the "you may continue on host X" proof a client carries between processes.
- Every change of authority goes to an **audit trail** (`Network ▸ Persistence ▸ Show Local Database Contents`, or the `sm_audit` table), and
  `HeadlessServer`'s status line already prints saves, failures, fenced writes, trades and hand-offs (the beginning of monitoring).

Still to do for Stage 2 is listed, item by item, on page 17 (Stage 2: what exists, what does not, and what to do next).

---

## Script reference

| Script | Where | What it does |
|---|---|---|
| `PersistenceModel`, `ICharacterDatabase` | `Networking/Core/Persistence/Data` | The data model and the database contract (plain C#, no Unity). |
| `CharacterRules` | same | The authority rules every provider shares: leases, fencing, saves, hand-offs, names. |
| `LocalFileDatabase`, `SqlCharacterDatabase` | same | The providers (write-ahead log; PostgreSQL / SQLite through `System.Data.Common`). |
| `SessionManager` | same | Per server: opens characters, saves only changes, settles unanswered writes, trades, hand-offs, retries, authority-doubt freeze. |
| `AccountService` | same | Registration, login, the dev login, operator-made accounts, password hashing, the throttle, `TokenSigner`. |
| `PersistenceLaunchOptions` | same | `-nodb`, `-db`, `-dbpath`, `-dbconn`, `-serverid` and their environment variables. |
| `PersistenceSettings`, `PersistenceService`, `PersistenceHooks` | `Networking/Core/Persistence/Game` | The asset; the static service that opens the database and runs the session manager; the always-compiled hooks the network layer calls. |
| `CharacterSections` | same | Capture and restore of each section from the player's components. |
| `TimedStateSections` | same | The `effects` section: captures the status managers' timed effects, the ability slots' timers and the temporary traits, and starts them again through the game's own public methods. |
| `TimedStateRules`, `TimedStateData` | `Networking/Core/Persistence/Sections` | What of a saved effect, cooldown or trait comes back, and how much (plain C#, no Unity); the section's data classes and its sanitizer. |
| `ClientBuildGate` | `Networking/Core/Accounts` | The game version check: which versions are accepted, the refusal text (plain C#). |
| `ServerCommandRunner`, `StaffList`, `StaffCommandPolicy` | `Networking/Core/Persistence/Operations` | The operator's commands: parsing, who may do what, what is sent to players, the restart countdown, the staff lists, when a staff command from the network is taken (plain C#). |
| `CombatLogRule` | `Networking/Core/Persistence/Operations` | Leaving during a fight: who waits, until when, when a leave is called off, when a dropped character's body goes (plain C#). |
| `NetLogin` | `Networking/Runtime/Persistence` | The scene relay: hello, login, register, character list / create / delete / enter, with the client API; the staff command call; leaving during a fight (the wait, and the body that stays after a drop). |
| `ServerConsole` | same | The Unity side of the operator's commands: the terminal reader, the staff lists, kick, bans through the account service, saving and stopping. |
| `StaffConsoleScreen` | same | The staff console in the game (F8). |
| `PlayerPersistence` | same | Added to each player by `NetLogin`: loads, saves, hand-offs, trades, leaving. |
| `ServerLoginScreen` | same | The login, character list and creation screens (shown again after leaving the world). |
| `InventoryManager.Persistence` | `Items/Inventory` | The restore entry points of the inventory. |
| `PersistenceMenu` | `EditorTools/Networking` | The menu above and the database window. |
| `ServerConsoleWindow` | same | The editor's Server Console window. |
| `Persistence*Tests` | `Tests/Networking` | The test suites described above. |

Small hooks in existing scripts: `NetPlayerSpawner` (a spawn gate), `NetPlayer` / `NetPlayer.Character` (the client's character is ignored when the server
keeps it; the player stores itself when it stops), `NetTrading` (the trade guard and the atomic store), `NetBootstrap`, `HeadlessServer`,
`ExperienceManager.RestoreProgression`, `NetworkSetupMenu`.
