# Simple Movements — Documentation

Guides for every system in `Assets/Scripts/`. Each part has a README with its chapters; the **setup** chapters are
step-by-step, the others explain how the system works and what every setting does.

| Part | Folder | Start with |
|---|---|---|
| **Player** — the player prefab and its scripts: movement and input, stamina and status bars, classes, traits, experience, camera, animation, ability keys, targeting other players, parties, guilds, inspecting, injuries and limb loss, character vision (enemies your character cannot see are not drawn), sight and hearing (what the character's eyes and ears do - blur, colour blindness, a blind eye, shaking eyes, a deaf ear - in the camera's picture and the sound only: the interface stays readable) | [`Player/`](Player/README.md) | [Player 01 — Setup](Player/01-Player-Setup.md) |
| **Mobs** — creatures and enemies: setup, AI profiles, perception, temperament, combat, abilities, animation, death, spawning; locomotion (flying, swimming, amphibious, hopping, bouncing, zigzagging, crawling, slithering, gliding) | [`Mob/`](Mob/README.md) | [Mobs 01 — Setup](Mob/01-Mob-Setup.md) |
| **Inventory, items, armor and weapons** — inventory UI (slots or grid), items, bags and containers, equipment, armor sets, weapons and attacks, dual wielding, shields and blocking, ranged weapons and ammo, body-part damage, equipment visuals, quickslots, teams / factions / friendly fire | [`Inventory/`](Inventory/README.md) | [Inventory 08 — Setup Guide](Inventory/08-Setup-Guide.md) |
| **NPCs, interaction & merchants** — the player's interaction (key, click, proximity, prompt), NPCs, options and dialogue, merchants (buy / sell, stock, prices, categories and tabs, money), the shop window (slots or grid like the inventory, custom skins, generated fallback) | [`NPC/`](NPC/README.md) | [NPC 03 — Merchant Setup](NPC/03-Merchant-Setup.md) |
| **Terrain** — the endless open world: noise, landforms, mountains, volcanoes, Voronoi biomes, climate, water (oceans, lakes, rivers, waterfalls), erosion, meshes, colliders, textures and shaders, weather (and its effects on players), day and night, objects, world portals and mobs | [`Terrain/`](Terrain/README.md) | [Terrain 01 — Architecture](Terrain/01-Architecture.md) |
| **Dungeons** — multi-floor procedural dungeons entered through world portals: the Dungeon Studio (everything about a dungeon in one window), 17 kinds of dungeons, planning, layouts (rooms, BSP, caves, hybrid, maze), connectivity and corridors, roles, heights, validation, population, built-in models and architecture, meshing and build, runtime | [`Dungeon/`](Dungeon/README.md) | [Dungeon 01 — Architecture](Dungeon/01-Architecture.md) |
| **Caves** — natural entrances in the open world that lead into generated caves: formations, ore veins that stay mined and grow back, plants that grow only there, creatures by depth, saving | [`Caves/`](Caves/README.md) | [Caves 01 — Overview and Setup](Caves/01-Overview-and-Setup.md) |
| **Hub World** — the permanent hub city, the open world regenerated every dimensional cycle (warnings, the jump, loot loss, Dimensional Disorientation, modifiers), dungeons in scenes of their own with their own physics, safe and dangerous zones (PvP, difficulty), visual-only abilities in the city, duels | [`HubWorld/`](HubWorld/README.md) | [Hub World 05 — Setup](HubWorld/05-Setup-and-Configuration.md) |
| **Networking** — Fish-Net multiplayer run locally (host, headless dedicated server, clients on 127.0.0.1): movement prediction, authoritative combat with lag compensation, mobs, inventory, trading, world cycles, stacked dungeon scenes, interest management, and optional accounts, login and a persistent character database | [`Networking/`](Networking/README.md) | [Networking 01 — Architecture and local setup](Networking/01-Architecture-and-Local-Setup.md) · [15 — Persistence and login](Networking/15-Persistence-Login-and-Transfers.md) |
| **Alchemy** — experimentation-based potion crafting: ingredients are made of substances (extraction by grind level, evenness and pH, solubility and saturation per solvent, density and layers, volatility, thermal and pH stability, compatibility, contamination), reactions transform them over time by temperature, concentration, catalysts, stirring, layers, acidity, vessel and surroundings, and the mixture's state decides what is bottled (each bottle's effects follow its own strength and purity); a 3D cauldron showing the real state, an observation-only window outside a test bench; grinding, fire (bellows by hand), spoon-stirring and filtering minigames shaped by the player's stats, filtering, decanting, skimming, evaporation, crystallisation, fermentation and distillation, mid-process additions, failures, a per-player journal of discoveries, the Alchemy Lab | [`Alchemy/`](Alchemy/README.md) | [Alchemy 01 — Overview and Setup](Alchemy/01-Overview-and-Setup.md) |
| **Smithing, metallurgy, leather, wood, cloth, gems and jewellery** — ore deposits that differ, ore cleaning (crushing, brushing, sorting, washing, sieving), bloomery smelting (fuel, bellows, flux, slag, blooms, cast iron, cupellation, matte, cementation), crucible alloying and casting (stock and pattern moulds), a forge and anvil worked blow by blow (forge welds set blow by blow), quenching (media, agitation, cracks, warping), tempering, annealing, normalising, differential hardening, grinding, filing, descaling, polishing, coating, whetstone sharpening, hide preparation, liming, tanning, drying, staking, finishing and cutting, woodwork (debarking, splitting, riving, sawing, steam bending, seasoning, sanding and finishing, carving), fibre and cloth (picking, scouring, carding, combing, spinning, plying, weaving, measuring, layout, cutting, sewing), the lapidary (cleaning, testing, identifying, evaluating, orienting, cleaving, sawing, grinding, faceting, polishing) and the jeweller (sizing, forming, seats, soldering, setting), jewels fixed onto gear, hands-on assembly of weapons, tools, armour, clothes, shields and jewellery; a kitchen (harvested meat, fat, organs, blood, bones, farm produce, eggs and milk cooked by hand over a wood fire with real heat physics, germs and trichinae; seasoning and tasting, what the cook hears, smells and sees, fresh cheese; courses whose meals give effects; a cookbook with feats and lessons; sausages at a butcher's bench); every piece's full state and history; one value rule; normal stations (observation and instruments only) and test stations (everything shown); a guide to what comes next; eight work places worked by hand in 3D; a per-player journal and practice by craft; final inspection; server-authoritative multiplayer with every request answered and bounded alike, and crafted items seen by everyone | [`Crafting/`](Crafting/README.md) | [Crafting 01 — Overview and Setup](Crafting/01-Overview-and-Setup.md), [Crafting 08 — Multiplayer](Crafting/08-Multiplayer.md), [Crafting 10 — The Kitchen](Crafting/10-Kitchen.md) |
| **Rune Magic** — the Mage's magic: absorbing runes, discovering their concepts, combining them into spells, casting by spelling, rune energy and the soul, the database and its tools | [`RuneMagic/`](RuneMagic/README.md) | [Rune Magic](RuneMagic/README.md) |
| **Harvesting** — mob looting, butchering and harvesting: the fight marks the body (every hit by where it landed and what dealt it: weapons, abilities, elements, weak points), the body stays as a carcass that spoils with the weather, and players take what they choose — hides, meat, fat, tendons, bones, organs, claws, teeth, horns — each through its own hands-on minigames (opening cuts, peeling, cutting free, drawing out, sawing, prying, scraping); seven skills, harvesting tools with edges that dull, quality per piece from the fight, the hands, freshness, tools, skills and the creature; creature anatomies as data (four legs, two legs, wings, fins, serpents, many legs, shapeless, shelled, extra heads; sixteen built in); parts of every rarity and value whose uses are learnt by experience, discoveries; hides for the tannery, alchemy ingredients, food; blood drawn into vials, finer cuts, marrow and suet; harvested pieces that spoil in the bag, chests and on the ground unless salted, smoked, dried, pickled, cooked or embalmed in a Preserving Storage (barrel, smokehouse, drying rack, cold cellar, freezer); server-authoritative multiplayer | [`Harvesting/`](Harvesting/README.md) | [Harvesting 01 — Overview and Setup](Harvesting/01-Overview-and-Setup.md) |
| **Agriculture** — cultivation and plant development: defining soil areas in the editor (Soil Fields with an outline, a base soil and sections of every shape with soft edges, painted cells, a property-by-property preview), living soil (types, pH, twelve nutrients, organic matter, salts, water, packing, magic, diseases), fertilizers and amendments, water sources and irrigation, the city's climate, seasons, the moon, light, growing structures, planting by hand, growth stages, health and quality, pests and diseases, companions, produce that ripens piece by piece, dormancy and pruning, seeds with genes, crosses and hybrids, no hints (symptoms, instruments, a notebook, skills), authoring species with a trial plot, multiplayer, performance | [`Agriculture/`](Agriculture/README.md) | [Agriculture 01 — Overview and Setup](Agriculture/01-Overview-and-Setup.md) |
| **Animal husbandry** — keeping animals on a property: pens, species and breeds, feed and water, care, welfare and illnesses, eggs, milk and wool, breeding, trading, the veterinarian, slaughter and carcasses, multiplayer and saving | [`Animals/`](Animals/README.md) | [Animals 01 — Overview and Setup](Animals/01-Overview-and-Setup.md) |
| **Housing** — inns, houses and rentals: placing properties in the editor (land, house and floors, zones with a purpose, gardens) and inns with rooms, truthful areas (no overlaps, nothing standing on a plot), a realtor and an innkeeper, a sealed prepaid market of houses that clears on a schedule (each order wins at most one, winners pay their offer), each house's price from binding offers and empty houses — never from fake interest, the offer a rent rests on held to take the house — sitting tenants and their protection, renewals, inn prices from real occupancy, letting others in, locked doors, chests, beds and gardens, held belongings and claims, sleeping gardens that catch up with their weather, the housing clock, the world save, multiplayer | [`Housing/`](Housing/README.md) | [Housing 01 — Overview and Setup](Housing/01-Overview-and-Setup.md) |
| **Minigames** — tables with benches where players sit and bet money, items or a limb: Truco, blackjack, Texas Hold'em poker, arm wrestling and drinking contests, with bots in empty seats, a table window, cards in the players' hands and networked views | [`Minigames/`](Minigames/01-Card-Games-and-Truco.md) | [Minigames 01 — Card Tables and Truco](Minigames/01-Card-Games-and-Truco.md) · [02 — Blackjack, Poker and Contests](Minigames/02-Blackjack-Poker-and-Contests.md) |
| **UI and settings** — every canvas fits any screen (size, shape, resolution) and the player's UI scale, windows that shrink and stay inside the safe area, keeping a canvas as made; the settings menu: interface (UI scale), audio (master, music, effects, ambient, voice), graphics (quality, display, FPS limit, brightness, render scale, shadows, motion blur, anti-aliasing, level of detail, render distance, occlusion culling), controls and key bindings, all saved and applied when the game starts | [`UI/`](UI/README.md) | [UI 01 — Responsive UI and Settings](UI/01-Responsive-UI-and-Settings.md) |
| **Sound** — music, soundscapes for places, creature voices, steps, doors and traps, and choosing your own | [`Audio/`](Audio/README.md) | [Sound](Audio/README.md) |
| **Rendering: LOD, occlusion culling, grass and trees** — one editor window that builds LOD Groups with simplified meshes (any mesh, skinned too, prefabs), turns on Unity's Mesh LOD for models, sets up GPU occlusion culling (URP) or baked occlusion culling; generated dungeons hide what their walls block with no baking; dense grass that bends in the wind, and trees with their colliders, wind and falling leaves, painted, filled in or converted from what a scene has, culled and simplified on the graphics card | [`Rendering/`](Rendering/README.md) | [Rendering 01 — LOD and Occlusion Culling](Rendering/01-LOD-and-Occlusion-Culling.md), [02 — Grass](Rendering/02-Grass.md), [03 — Trees](Rendering/03-Trees.md) |
| **Packs with their own guide** — painted ground and water, low poly trees and plants, books that can be read | beside their files | [Painted Terrain](../Scenery/PaintedTerrain/README.md) · [Low Poly Trees](../Scenery/LowPolyTrees/README.md) · [Readable Books](../Items/Books/README.md) |
| **Project organisation** — where every generated asset goes (`Assets/Resources/SimpleMovements/...`), moving older ones there, the layout of the scripts and where each folder of the older layout went | [`Project-Organisation.md`](Project-Organisation.md) | [Project Organisation](Project-Organisation.md) |
| **Validation & auto-assign** — the Project Validator window (missing scripts, broken and required references, network prefabs, project assets, one-click fixes), automatic filling of empty references, `[AutoAssign]` / `[RequiredReference]`, the Edit Mode tests | [`Validation/`](Validation/README.md) | [Validation — overview](Validation/README.md) |

## How the parts fit together

```mermaid
flowchart LR
    subgraph Character["Characters"]
        P["Player<br/>(movement, status, traits, abilities)"]
        M["Mobs<br/>(AI, abilities)"]
    end
    subgraph Items["Inventory"]
        I["InventoryManager"] --> E["EquipmentManager"]
        E --> W["Weapon in hand<br/>(WeaponController)"]
        E --> A["Armor, armor sets"]
    end
    subgraph Combat["Combat core (Essentials)"]
        CE["CombatEntity<br/>(health, team, faction, party)"] --> R["Relations & targeting"]
        AB["Abilities"]
    end
    subgraph World["Procedural"]
        T["Terrain world"] --> D["Dungeons"]
    end
    P --> I
    W --> CE
    A --> P
    P --> CE
    M --> CE
    P --> AB
    M --> AB
    T -- "spawns" --> M
    D -- "spawns" --> M
```

* The **player** owns the inventory; items in equipment slots and the weapon in hand change the player's stats,
  traits and attacks.
* The **player** and **mobs** are both `CombatEntity`s: weapons, abilities and AI all damage, heal and target them
  through the same combat core (teams, factions, parties, friendly fire).
* The **terrain** and **dungeons** spawn mobs; dungeons are entered through world portals.
* The **hub world** ties them together: the city, the world reloaded with a new seed every cycle, a scene per dungeon,
  zones and the combat rules of the city (see [`HubWorld/`](HubWorld/README.md)).

---

# Procedural generation

Documentation for the two procedural systems, in `Assets/Scripts/World/Terrain/` and `Assets/Scripts/World/Dungeon/`.

## How the two systems meet

```mermaid
flowchart LR
    subgraph World["Open world (Terrain)"]
        TG["TerrainGenerator<br/>(world seed)"] --> ET["EndlessTerrain<br/>chunk streaming"]
        ET --> PS["PortalSpawner<br/>(per chunk, planned sites)"]
        PS --> WP["World Portal"]
    end
    subgraph Dungeon["Dungeon"]
        DS["DungeonSession"] --> DM["DungeonManager"]
        DM --> PL["Pipeline (worker)"]
        PL --> BD["Builder (main)"]
        BD --> DI["DungeonInstance"]
    end
    WP -- "Enter: seed = hash(world seed, portal position),<br/>size, difficulty" --> DS
    DS -- "pause: EndlessTerrain, WeatherSystem,<br/>SpawnerManager, world spawners" --> World
    DI -- "exit portal: Exit(completed)" --> DS
    DS -- "resume world, player back at the portal,<br/>site may close" --> World
```

The dungeon reuses terrain infrastructure (`TerrainWorkerPool`, `PlacementRandom`, `MeshColliderBaker`,
`GenerationStats`, `WorldSpawnRegistry`) but no terrain data. It is built far below the world (y = −10 000).

## Editor menus

The tools have six menus of their own in the menu bar: **Setup**, **Characters**, **Items**, **Professions**, **World** and
**Network** (their names follow the folders of the scripts). Each begins with a **★**, to tell it from the menus of Unity and of
other packages; the guides leave the star out. Asset templates and scene objects are under one
**SimpleMovements** entry in Unity's *Assets ▸ Create*, *GameObject* and *Add Component* menus. The full layout is in
[Validation ▸ The menus](Validation/README.md#the-menus).

| Menu | Contents |
|---|---|
| *Assets ▸ Create ▸ SimpleMovements ▸ Character* | Player Class, Character Archetype (Race - Class), Archetype Presets (races, class archetypes), Trait, Trait From Preset…, Trait Database |
| *… ▸ Items* | Weapon, Weapon From Template, Armor, Ammo (+ Ammo Preset), Consumable (+ Consumable Preset), Equippable (Accessory), Material, Miscellaneous, Armor Set, Combo Tree, Random Item Spawns (Storage), Item Category, Item Category Database |
| *… ▸ NPC* / *Economy* | Merchant Stock, Merchant UI Skin / Currency |
| *… ▸ Abilities* | Ability Definition, Ability From Preset…, Ability Database, Absorption Settings |
| *… ▸ Combat* | Combat Settings, Faction, Body Part Profile, Elemental Reactions |
| *… ▸ Mobs* / *World* / *Dungeon* | Mob Profile (+ presets) / Biome / dungeon profiles, themes, tables, room templates |
| *… ▸ Hub World* | Hub World Settings, Dimensional Modifier |
| *… ▸ Alchemy* | Alchemy Database, Ingredient, Equipment, Brewed Potion |
| *… ▸ Crafting* | Crafting Database, Stock Material |
| *… ▸ Legacy* | Old ability assets (AbilityEffectSO, PlayerAbilitySO) and the old Player Class template, kept for existing assets — use the entries above for new ones |
| **Setup** | *Project Validator…*, *Check Everything…*; *Scenes and Prefabs* (what each scene and prefab needs, with Fix buttons); *Create Settings and Databases* (one entry per settings asset and database); *Input* (missing input actions, saved key bindings); *Build Character Creation Screen*, *Build Pause & Settings Menu*; *Validate* (one check per system); *Auto-Assign*; *Remove Missing Scripts*; *Fix Scene Setup*; *Project Files* (generated assets, Unity upgrades) |
| **Characters** | *Player* (setup, movement audio, social, interactor, targeting and parties, character vision), *Player HUD*, *Mobs*, *NPCs*, *Abilities and Traits* (power abilities and traits, disability traits, converting old abilities), *Injuries*, *Rune Magic* |
| **Items** | *Everyday Things…*, *Armor Set Wizard…*, *Attack Preview…*; *Inventory UI Builder…*, *Auto-Build Inventory UI When Missing*, *Suggest Grid Sizes For 1x1 Items*; *Generate Starter Item Library*, *Rebuild Starter Weapon Movesets*, *Create* / *Open Item Drop Manager*, *Black Market…*, *Player Market…*; *Books* |
| **Professions** | *Alchemy*, *Crafting* (*Create Station* ▸ smithy, tannery, kitchen…), *Harvesting*, *Agriculture*, *Animals* |
| **World** | *Hub World*, *Dungeon* (Dungeon Studio, Preview, Built-In Models, dungeon types, portals), *Caves*, *Weather*; *Housing*, *Medieval Houses*, *Minigames*; *Grass Painter…*, *Tree Painter…*, *Low Poly Trees*, *Painted Terrain* (painted ground and water); *Sound*, *LOD and Occlusion Culling…*, *Generation Stats…* |
| **Network** | *Create Bootstrap Scene*, *Create Dungeon Instance Scene*; *Create World Item Prefab*, *Create Animal Carcass Prefab*, *Make Selected Networked*, *Make All Mob Prefabs Networked*; *Play In Editor As*, *Run*, *Build*; *Accounts*, *Persistence*, *Security*, *Load Test*; *Fix Scene Network Ids*, *Add Missing Relays To Network World* |
| *Help ▸ SimpleMovements* | The documentation, what is in the menus, and one page per system |
| *GameObject ▸ SimpleMovements* | Quick Setup Mob (right-click a model), NPC ▸ Merchant NPC / Talking NPC / Black Market Dealer / Market Clerk |

## Reading order

1. The two **Architecture** chapters (macro flowcharts, data flow with feedback loops, dependency graphs).
2. The chapter for the system you are working on (each has micro flowcharts of its algorithms).
3. **Configuration Reference** ([Terrain 18](Terrain/18-Configuration-Reference.md),
   [Dungeon 12](Dungeon/12-Configuration-Reference.md)) before tuning.
4. **Debugging** ([Terrain 19](Terrain/19-Debugging.md), [Dungeon 13](Dungeon/13-Debugging.md)) when something looks
   wrong.

## Flowchart index

| Topic | Macro | Micro |
|---|---|---|
| Terrain generation (whole world) | [Terrain 01 §3–4](Terrain/01-Architecture.md) | — |
| Chunk lifecycle, streaming, LOD | [Terrain 02](Terrain/02-World-Chunks-Streaming.md) | lifecycle state diagram, rings |
| How a height is calculated | [Terrain 04 §3](Terrain/04-Height-and-Landforms.md) | coordinate → height ([03 §3](Terrain/03-Noise.md)), base heights per cell, landform suggestion, massif height |
| Landforms and mountains | [Terrain 04](Terrain/04-Height-and-Landforms.md) | massif pipeline, belts, transitions |
| Volcanoes | [Terrain 05](Terrain/05-Volcanoes.md) | placement, cone/caldera profile |
| Biomes (Voronoi + climate) | [Terrain 06](Terrain/06-Voronoi.md), [08](Terrain/08-Biomes.md) | site assignment, blend weights, climate fitness ([07](Terrain/07-Climate.md)) |
| Water | [Terrain 09 §2](Terrain/09-Water.md) | continent, ocean shaping, **lake placement**, springs, **river trace**, junctions, waterfalls, classification |
| Erosion | [Terrain 10](Terrain/10-Erosion.md) | thermal, hydraulic droplet, seamless tiles |
| Mesh and collider | [Terrain 11](Terrain/11-Mesh-and-Collider.md) | collider baking sequence |
| Textures and shaders | [Terrain 12](Terrain/12-Texturing-and-Shaders.md) | splat weights, tri-planar, shader passes |
| Objects | [Terrain 14](Terrain/14-Object-Placement.md) | per-rule stages, landmarks |
| World portals and mobs | [Terrain 15](Terrain/15-Portals-and-Mobs.md) | site planning, spawn resolution |
| Dungeon (portal → dungeon → world) | [Dungeon 01 §2](Dungeon/01-Architecture.md) | pipeline, threads, data flow |
| Dungeon floors, stairs, drops | [Dungeon 03](Dungeon/03-Macro-Plan.md) | style choice, anchors, stairs, drops |
| Dungeon layouts | [Dungeon 04](Dungeon/04-Layout-Styles.md) | rooms, BSP, cellular-automaton caves, hybrid zones, maze |
| Dungeon connections and corridors | [Dungeon 05](Dungeon/05-Connectivity-and-Corridors.md) | loops, dead ends, kinds, A* step cost |
| Dungeon roles and templates | [Dungeon 06](Dungeon/06-Roles-and-Templates.md) | role assignment, area choice, templates |
| Dungeon heights, validation, analysis | [Dungeon 07](Dungeon/07-Carve-Validate-Analysis.md) | height pass, repair loop, analysis |
| Dungeon mobs, loot, props, portals | [Dungeon 08](Dungeon/08-Population.md) | portal wall, budgets, packs, loot tiers, props |
| Dungeon meshes and build | [Dungeon 09](Dungeon/09-Meshing-and-Build.md) | squares, stairs, tile kit, colliders/NavMesh sequence |
| Dungeon runtime and portals | [Dungeon 10](Dungeon/10-Runtime-Session-Portals.md) | full sequence, portal trigger, states, streaming, respawns |

