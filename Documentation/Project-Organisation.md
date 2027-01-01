# Project Organisation — generated assets and the script layout

Two things live here: **where every asset the tools generate goes** (one place, organised by kind), and **how the
scripts are organised**: which folder holds what, where each folder of the old layout went, and how to add to it.

---

## 1. Generated assets: `Assets/Resources/SimpleMovements/`

Every tool of the package that creates an asset without asking you where (settings, databases, profiles, abilities,
prefabs, materials, meshes, backups) now writes it under one folder, with one subfolder per kind. The paths are defined
once, in `Shared/Project/SMAssets.cs` (runtime) and `EditorTools/Project/SMAssetsEditor.cs` (editor).

```
Assets/Resources/SimpleMovements/
├─ Settings/          Combat, Absorption, Hub World, Injury, Housing, Security and Persistence Settings, ElementalSystem, GoodsTable, BlackMarketSettings;
│                     the Alchemy, Crafting, Harvest, Agriculture, Animal and Rune Magic Databases
├─ Databases/         AbilityDatabase, TraitDatabase, ItemDatabase, ItemCategoryDatabase, CharacterCatalog
├─ Economy/           DefaultCurrency
├─ Characters/
│  ├─ Races/          example races (Human, Dwarf, Elf, Barbarian), race presets
│  ├─ Classes/        class archetypes, class presets, "New Player Class"
│  └─ Traits/         traits made from presets (Trait Manager, Trait Database, Assets ▸ Create); Disabilities/
├─ Abilities/         ability definitions from presets, converted legacy abilities, saved runtime copies
├─ Mobs/
│  └─ <Type>/         one folder per mob type: <Type> Profile, <Type> Basic Attack, its abilities and body parts
├─ Combat/
│  └─ Body Parts/     body part profiles of non-mob characters
├─ Items/
│  ├─ Weapons/        weapon templates; Combo Trees/
│  ├─ Armor/          armor sets (Armor Set Wizard)
│  ├─ Consumables/    consumable presets
│  ├─ Ammo/           ammo presets, ammo made from a weapon
│  ├─ Medical/        medical item presets (bandage, splint, suture kit...) and their icons / model
│  ├─ Limbs/          severed limb items (one per body part that can be lost), icons, models
│  ├─ Containers/     bags, satchels, potion belts
│  ├─ Books/          books of the Book Maker: the text, the item, the model
│  ├─ Alchemy/        Ingredients/, Potions/ (one per outcome tier), Icons/, Models/, Pickables/
│  ├─ Crafting/       Stock/, Templates/, Icons/
│  ├─ Harvesting/     Tools/, Icons/, Models/, Containers/, one folder per creature
│  ├─ Agriculture/    Seeds/, Produce/, Soil Materials/, Equipment/, Icons/, Models/
│  └─ Drops/          ItemDropManager; Tables/ (Chest Drops, Breakable Drops, your tables)
├─ UI/
│  ├─ HUD/            HUD prefabs made from the Player HUD inspector
│  └─ Inventory/      slot / item prefabs and sprites of the Inventory UI Builder
├─ World/
│  ├─ Weather/        Weather Condition assets
│  ├─ Hub World/      hub city materials and wall meshes
│  ├─ Biomes/         biomes made with the Biome Library; Biome Backups/ (JSON files)
│  ├─ Props/          rocks, shells, corals, crystals... the Biome Library has made
│  ├─ Placement Rules/ your own rules for what grows and lies where
│  ├─ Grass/, Trees/  grass and tree types, their materials, painted fields
│  └─ Water/          your own looks of the water
├─ Alchemy/
│  └─ Equipment/      vessel presets (Iron Cauldron, Copper Alembic, Glass Retort, Frost Basin)
├─ Harvesting/
│  └─ Anatomies/      creature anatomies
├─ Agriculture/       Species/ (plants), Materials/ (of wells, barrels, greenhouses)
├─ Animals/           Species/, Foods/
├─ Minigames/         card game rules
├─ Dungeons/          default folder of Dungeon ▸ Create Default Setup / Create Dungeon Type, and portals
├─ Networking/        NetWorldItem and AnimalCarcass prefabs, RealmObserverCondition
└─ Generated/         anything else older versions put in Assets/Generated
```

| You create… | With | Goes to |
|---|---|---|
| Any settings asset or database | Setup ▸ Create Settings and Databases ▸ … | `Settings/`, `Databases/`, `Economy/` |
| Item Drop Manager, drop tables | Items ▸ Create Item Drop Manager, its *New Drop Table* button | `Items/Drops/`, `Items/Drops/Tables/` |
| The Black Market's settings | Items ▸ Black Market… ▸ Turn On | `Settings/` |
| Medical items, severed limb items | Characters ▸ Injuries ▸ Create Medical Items / Create Severed Limb Items | `Items/Medical/`, `Items/Limbs/` |
| Crafting, harvesting and farming items; plant and animal species, anatomies | Professions ▸ Crafting, Harvesting, Agriculture, Animals ▸ Create … | `Items/Crafting/`, `Items/Harvesting/`, `Items/Agriculture/`; `Agriculture/`, `Animals/`, `Harvesting/` |
| Books | Items ▸ Books ▸ Book Maker | `Items/Books/` |
| Biomes, with their grass, trees, rocks and tinted water | World ▸ Biome Library, the terrain generator's inspector | `World/Biomes/`, `World/Grass/`, `World/Trees/`, `World/Props/`, `World/Water/` |
| Placement rules, water looks | the terrain generator's inspector | `World/…` |
| Grass and tree types, painted fields | World ▸ Grass Painter, Tree Painter | `World/Grass/`, `World/Trees/` |
| Alchemy ingredients, potions, vessels | Professions ▸ Alchemy ▸ Create Ingredient Items / Create Potion Items / Create Equipment Presets | `Items/Alchemy/…`, `Alchemy/Equipment/` |
| A mob's profile, basic attack, abilities, body parts | Characters ▸ Mobs ▸ Create New Mob, Quick Setup Mob, the mob inspectors | `Mobs/<Type>/` |
| Player abilities | Ability presets on the player, casters, legacy conversion | `Abilities/` |
| Example races, class archetypes | Setup ▸ Create Settings and Databases ▸ Example Races; *Create Class Archetype* in a Player Class | `Characters/Races/`, `Characters/Classes/` |
| Weather conditions | World ▸ Weather ▸ Create Default Weather Condition Assets | `World/Weather/` |
| Hub city materials and meshes | World ▸ Hub World ▸ Build City Scene | `World/Hub World/` |
| HUD prefabs | Player HUD inspector ▸ … Prefab buttons | `UI/HUD/` |
| Inventory slot / item prefabs | Inventory UI Builder (Prefab Folder) | `UI/Inventory/` |
| World item carrier, observer condition | Network ▸ Create World Item Prefab, Network ▸ Create Bootstrap Scene | `Networking/` |
| Dungeon setups, world portals | World ▸ Dungeon ▸ Create Default Setup… / Create Dungeon Type… (the folder dialog starts in `Dungeons/`) | the folder you pick |

**Assets ▸ Create menus** (weapon templates, item presets, ability and trait presets, archetype presets, mob profile
presets) keep Unity's convention: the asset goes into the folder **selected in the Project window**; with nothing
selected (or only `Assets`) it goes into its organised folder above.

### How the game finds them

Project-wide assets are loaded with `SMAssets.Load<T>(folder, name)`: the organised path first
(`Resources/SimpleMovements/Settings/CombatSettings`), then the place older versions used (`Resources/CombatSettings`,
at the root of any Resources folder), then any asset of that type under `Resources/SimpleMovements`. So **nothing
breaks before you organise an older project**.

### Organising an older project

**Setup ▸ Project Files ▸ Organise Generated Assets…** lists every asset older versions generated and
moves them into the layout above after you confirm:

| From | To |
|---|---|
| `CombatSettings`, `AbsorptionSettings`, `HubWorldSettings`, `ElementalSystem` at the root of a Resources folder (`Assets/Resources`, `Assets/SimpleMovements/Resources`…) | `Settings/` |
| `AbilityDatabase`, `TraitDatabase`, `ItemDatabase`, `ItemCategoryDatabase`, `CharacterCatalog` (same) | `Databases/` |
| `DefaultCurrency` | `Economy/` |
| `ItemDropManager` | `Items/Drops/` |
| `NetWorldItem.prefab` | `Networking/` |
| `Assets/Generated/Mobs/…` | `Mobs/…` |
| `Assets/Generated/…` (ability definitions → `Abilities/`) | `Generated/…` |
| `Assets/HubWorld Materials` | `World/Hub World/` |
| `Assets/SimpleMovements/Weather Conditions` | `World/Weather/` |
| `Assets/SimpleMovements/Item Drops` | `Items/Drops/Tables/` |
| `Assets/BiomeBackups` | `World/Biome Backups/` |
| `Assets/UI/HUD` | `UI/HUD/` |
| `Assets/Inventory/Generated` | `UI/Inventory/` |
| `Assets/Characters/Races` | `Characters/Races/` |
| `Assets/Networking/RealmObserverCondition.asset` | `Networking/` |

* Moves keep the assets' GUIDs, so **every reference in scenes and prefabs stays**. Folders left empty are removed.
* Nothing is overwritten: when the organised folder already has an asset with the same name, the old one stays.
* Copies of settings outside every Resources folder (which the game never loaded) are left where they are.
* Mob profiles and basic attacks that older versions saved **next to a mob prefab** are not moved (they are your
  folders); new ones go to `Mobs/<Type>/`.
* The **Project Validator** (Project Assets checks) says when there is something to organise and has an *Organise*
  button. *Setup ▸ Project Files ▸ Show Generated Assets Folder* selects the folder.

### Resources and builds

Everything inside a `Resources` folder is included in builds, whether or not a scene uses it. That is what lets the
game load settings and databases by name, and it keeps every generated asset in one predictable place. The cost is
build size for generated assets no scene uses (old HUD prefabs, unused profiles, biome backups): delete the ones you no
longer need.

---

## 2. The script layout

Sorted by what a thing is **about**. The first level says which part of the game, the second which system; inside a system the
folders are the same everywhere. The six menus in Unity's menu bar have the same names ([the menus](Validation/README.md#the-menus)).

```
Assets/Scripts/
├─ Characters/     Player · Mob · NPC · Appearance · Creation · Status · Senses · Vision · Social
├─ Combat/         Core · Abilities · BodyParts · Injuries · Blocking · Buffs · Downed · Noise · Projectiles · RuneMagic
├─ Items/          Definitions · Inventory · Equipment · Armor · Weapons · Containers · Storage · Pickups · Loot · Goods · Currency · Books
├─ Professions/    Alchemy · Crafting · Harvesting · Agriculture · Animals
├─ World/          Terrain · Weather · Dungeon · Caves · HubWorld · Housing · Minigames · Common
├─ Scenery/        Grass · Trees · LowPolyTrees · PaintedTerrain · MedievalHouses      what is painted or placed in a scene
├─ UI/             HUD · CharacterSheet · PauseMenu · Responsive · Theme               what belongs to no single system
├─ Audio/          Runtime · Sounds · Soundscapes · Voices · Resources
├─ Networking/     Core (plain logic) · Runtime (Fish-Net components)
├─ Shared/         Input · Interaction · Physics · Project · Rendering · Settings · StateMachine · Utilities · Validation
├─ EditorTools/    inspectors, windows and menus, in the same folders as what they edit; Menus/SMMenu.cs is the menu layout
├─ Tests/          Edit Mode tests, in the same folders as what they test
├─ Legacy/         old code nothing in the game uses (see its README)
├─ Documentation/  these guides
└─ Tools~/         programs outside Unity (the hub server, code checks): Unity ignores folders that end in ~
```

### 2.1 Inside a system

| Folder | What is in it |
|---|---|
| `Core/` | the rules, in plain C#: no MonoBehaviour, testable without a scene |
| `Items/` | the item assets of the system |
| `Runtime/` | components, databases, the scene side |
| `UI/` | its windows |
| `Config/` | settings assets (terrain, dungeons, caves, hub world) |
| `Legacy/` | an older way that existing scenes and prefabs may still use: `Combat/Abilities/Legacy`, `Characters/Creation/Legacy`, `World/Dungeon/Legacy` |
| `Resources/` | loaded by name while playing. Do not rename: the name after `Resources/` is in the code |
| `Editor/` | only in the packs that bring their own tools (`Items/Books`, `Scenery/LowPolyTrees`, `PaintedTerrain`, `MedievalHouses`): Unity compiles a folder of this name for the editor only |

### 2.2 Where is…

| The old folder | is now |
|---|---|
| `Player/` | `Characters/Player/` · `RPGSystem/` → `Progression/` (`Trait/` → `Traits/`) · the four state machines → `Controller/StateMachines/` |
| `PlayerPrefab/` | `Characters/Player/Prefab/` |
| `Mob/`, `NPC/` | `Characters/Mob/` (`Essentials/` → `Utilities/`), `Characters/NPC/` |
| `Essentials/Character/`, `Essentials/CharacterCreation/` | `Characters/Appearance/`, `Characters/Creation/` (the old screen: `Creation/Legacy/`) |
| `Essentials/Status/`, `Senses/`, `Vision/`, `Social/` | `Characters/…`, same names |
| `Essentials/Ability/` | `Combat/Abilities/` (`Core`, `Actions`, `Absorption`, `Player`, `Powers`, `Legacy`); what every fight needs (`CombatEntity`, `DamageTypes`…) → `Combat/Core/` |
| `Essentials/Combat/`, `RuneMagic/` | `Combat/` (one folder per system: `Blocking`, `BodyParts`, `Injuries`…), `Combat/RuneMagic/` |
| `Essentials/UI/` | `UI/` |
| `Essentials/Input/`, `Interactables/`, `Project/`, `Rendering/`, `Settings/`, `StateMachine/` | `Shared/…` (`Interactables/` → `Interaction/`) |
| `Essentials/` root | `Shared/Physics`, `Shared/Utilities`, `Shared/Validation`; `Portal` → `World/Dungeon/Portals/` |
| `Essentials/Currency/` | `Items/Currency/` |
| `Inventory/InventoryManager/`, `Grid/`, `QuickSlots/` | `Items/Inventory/` (`Manager`, `Slots`, `UI`, `Grid`, `QuickSlots`) |
| `Inventory/Items/` | `Items/Definitions/`, `Items/Armor/`, `Items/Weapons/` (`WeaponController/` → `Controller/`); effects every equippable uses → `Items/Equipment/Mechanics/` |
| `Inventory/Equipment/`, `Containers/`, `Goods/`, `Loot/` | `Items/…`, same names |
| `Inventory/` root | `Items/Pickups/`, `Items/Storage/`, `Items/Inventory/UI/` |
| `ReadableBooks/` | `Items/Books/` |
| `Alchemy/`, `Crafting/`, `Harvesting/`, `Agriculture/`, `Animals/` | `Professions/…`, same names |
| `Procedural/World/` | `World/Terrain/` (`Terrain/` → `Heights/`); `Weather/` → `World/Weather/` |
| `Procedural/Dungeon/`, `Caves/`, `Common/` | `World/Dungeon/` (`Runtime/` sorted into `Doors`, `Traps`, `Objects`, `Encounters`), `World/Caves/`, `World/Common/` |
| `HubWorld/`, `Housing/`, `Minigames/CardGames/` | `World/HubWorld/`, `World/Housing/`, `World/Minigames/` |
| `Grass/`, `Trees/`, `PaintedTerrain/`, `MedievalHouses/`, `LowPolyTrees/LowPolyTrees/` | `Scenery/…`, same names (`LowPolyTrees` once instead of twice) |
| `AudioSystem/` | `Audio/` (its scripts: `Audio/Runtime/`) |
| `Shaders/` | `World/Terrain/Shaders/`; `Shaders/Settings/` → `Shared/Rendering/Pipeline Settings/` |
| `Prefabs/` | `Scenery/MedievalHouses/Books/` (the cemeteries use them) |
| `CustomEditor/` | `EditorTools/`, sorted like the game folders: `MobEditor/` → `Characters/Mob/`, `DungeonEditor/` → `World/Dungeon/`, `TerrainGenerator/` → `World/Terrain/`, `InventoryManager/` → `Items/…`, `Sound/` → `Audio/` |
| every `Tests/` folder and `*Tests.cs` | `Tests/`, sorted the same way; the network tests by subject (`Accounts`, `AntiCheat`, `Capacity`, `Cluster`, `Persistence`, `Security`, `Telemetry`…) |
| `Procedural/LEGACY/`, `Procedural/Dungeon/Old/`, backups | `Legacy/` |

Every file kept its `.meta`, so scenes, prefabs and assets find their scripts, models and materials as before. Class names and
namespaces did not change: they do not depend on folders.

### 2.3 Adding to it

* **A new script** goes to the system it is about; its inspector or window to the same path under `EditorTools/`; its tests to the same
  path under `Tests/`. Wrap editor code in `#if UNITY_EDITOR` and tests in `#if UNITY_INCLUDE_TESTS && UNITY_EDITOR`: these two folders
  are *not* Unity "Editor" folders, so that game code and tests see the same types.
* **A menu entry** takes its path from `EditorTools/Menus/SMMenu.cs`; its summary shows how.
* **Move in Unity's Project window**, or move the `.meta` file together with the file. Without it Unity gives the file a new identity and
  every scene that uses it loses it.
* **Shaders include each other by path** (`#include "../../../World/Weather/Resources/…"`): the grass, the trees, the painted ground, the water
  and the terrain use the weather's file. Moving one of these folders means correcting those lines.
* **Some tests read the sources** (`Tests/Networking`): they look for `Networking/`, `EditorTools/Networking/` and `Tools~/` beside `Tests/`.
