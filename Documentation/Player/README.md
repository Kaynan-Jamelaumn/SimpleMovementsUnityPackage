# Player — Guide

How to build the player prefab and what each of its scripts does: movement and input, stamina and the other status
bars, classes, races, traits and experience, combat stats, body parts, the camera, animation and ability keys. The inventory, items, armor and weapons
the player carries are in the [Inventory guide](../Inventory/README.md).

| Chapter | Covers |
|---|---|
| [01 — Player Setup](01-Player-Setup.md) | Combat Settings, Absorption Settings and the other project assets (what and why), the hierarchy, every component (added by you or automatically), the Player Setup Validator, body parts, the Armor Sets window, input, the character creation screen, the pause and settings menu (key bindings), checklist |
| [02 — Movement & Input](02-Movement-and-Input.md) | Movement state machine (idle, walk, sprint, crouch, jump, dash, roll), input actions, jump buffering, stamina costs, stun and death |
| [03 — Status, Classes, Traits & Experience](03-Status-Classes-Traits-XP.md) | The 11 status managers, `PlayerStatusController`, player classes, traits - including 82 ready-made **disabilities** that give trait points (a limp, a missing hand, a blind eye, deafness, narcolepsy, migraines, chronic pain...) -, experience and level-ups |
| [04 — Camera, Animation & Abilities](04-Camera-Animation-Abilities.md) | Cinemachine cameras, the Animator parameters, interaction, ability keys |
| [05 — Troubleshooting](05-Troubleshooting.md) | Symptoms → causes → fixes |
| [06 — Races, Classes, Advanced Stats, Buffs & Threat](06-Races-Classes-Stats-and-Threat.md) | Races / classes / backgrounds on one archetype model, character identity and height, every combat stat with formulas and caps, the damage pipeline, timed buffs and debuffs, threat and multiplayer aggro |
| [07 — Swimming, Water & Streamed Ground](07-Swimming-Water-and-Streamed-Ground.md) | Subnautica-style swimming (swim where you look, stay at your depth, float at the surface) and its settings, swimmable water, the oxygen fix, and how long dashes wait for terrain chunks to load |
| [08 — Character Size, Animator, Audio, Interaction](08-Character-Size-Animator-Audio.md) | Character Identity vs Character Body (height, Scale Limits, CharacterController), completing the Animator controller, movement sounds and realm music, Player Interactor / Net Interactor |
| [09 — Targeting, Party, Guild, Inspect](09-Targeting-Party-Guild-Inspect.md) | Clicking another player (highlight ring, target frame, menu), parties (invite, accept, leader, no damage between members, buffs still work, duels override), guilds and alliances, fame, inspecting equipment and stats, the NetSocial relay |
| [10 — Character Creation, Appearance & Menus](10-Character-Creation-Appearance-and-Menus.md) | Start screens (solo, host, join, settings), character select and creation (race, class, traits, appearance with a 3D preview), saved characters, the server check, Character Appearance (body type, hair, beard, eyes, nose, colours; placeholder shapes until your art is set up), the inventory's character panel, the restyled pause and settings menu |
| [11 — Player HUD](11-Player-HUD.md) | The HUD built in code: player frame (health, mana, stamina, level, experience), needs gauges, abilities bar (icons, keys, casting glow, cooldown countdowns, hover info), active trait, the restyled hotbar and quickslots, the palette and your own slot prefabs |
| [12 — Survival, Death & Respawn](12-Survival-Death-and-Respawn.md) | Hunger / thirst numbers (tick rates, values, factors), the conditions of hunger, thirst and rest with their own effects (Full, Peckish, Hungry, Starving; Quenched, Dry Throat, Thirsty, Dehydrated; Refreshed, Sleepy, Tired, Falling Asleep), rest and sleeping (beds, benches, ground, potions, sleep quality, tiredness), sanity (sources, consequences, restoring it), body temperature (ideal range per race / class, resistances and immunity, weather), unconsciousness (death threshold, revive, give up), death penalties (lose items, character reset, lose experience, milestone regression) and respawn |
| [13 — Injuries, Limb Loss & Treatment](13-Injuries-and-Treatment.md) | Project-Zomboid-like body damage (optional, Injury Settings): body parts with their own condition, scratches / cuts / deep wounds / fractures / burns / infections with severities, bleeding, effects on movement, weapons, hands and survival, losing limbs (armour and held items drop, the limb drops as an item), reattaching them within a time limit, medical items and healing abilities, the Health tab of the inventory, city treatment (placeholder) |
| [14 — Damage Forms & Injury Resistances](14-Damage-Forms-and-Injury-Resistances.md) | Slash, pierce, blunt, bite, claw and crush hits (from the weapon category, the attack, the ammo, the ability, the mob's attack): slashes bleed, blunt blows bruise, break bones and concuss, bites tear and infect; resisting them by race, class, trait, item or buff (Tough Skin, Strong Bones, Thick Blood, Fast Healer...), the injury character stats, creature presets (skeleton, golem, troll...) |
| [15 — Powers: Size, Invisibility, Mirage](15-Powers-Size-Invisibility-Mirage.md) | Multiplayer powers; Soul Link, Leech, Heist, Twin Gates, Lucky Coin, Phantom Exchange, Fate's Debt, Acid Blood; Gigantification and Minimization (body, colliders, hitboxes and health follow the size), Shockwave Leap scaled by size, Mirage copies that idle or wander and draw attacks, Immovable Force, Vanish, Sky Walk; the Power effect, Power While Worn items and sets, writing your own power |
| [16 — Illnesses, Falls, Sight & Saves](16-Illnesses-Falls-Sight-and-Saves.md) | Illnesses as injuries of the whole body: sepsis, tetanus, rabies, cold → flu → pneumonia, dysentery, food poisoning, parasites, heatstroke, venom; what brings them (complications of wounds, cold and heat, contagion, food and drink, abilities), incubation, immunity, their medicines; rest, hunger and cold change healing; hard landings (sprained ankles, broken legs); eye injuries and what injuries do to the screen; injuries kept between sessions |
| [17 — Sound & Animation](17-Sound-and-Animation.md) | Playing any sound through `GameAudio` (sliders with or without an Audio Mixer, pooled voices), Audio Cues, the sounds of characters and of things that happen, Animator parameters that may be missing, playing one clip (item use), the Animation Clip Overlay. Music, places and creature voices: [Sound](../Audio/README.md) |
| [18 — Character Vision](18-Character-Vision.md) | Characters your character cannot see are not drawn: what counts as seen, who is always drawn, settings, cost, what it does not do |
| [19 — Sight & Hearing](19-Sight-and-Hearing.md) | What a character's eyes and ears do, in the picture and the sound: short sight, colour blindness, cataracts, blind spots, double vision, a deaf ear, ringing; the disabilities that use them, comfort settings |
| [Player Setup Validator](Player-Setup-Validator.md) | Reference: every script it checks, the references and project assets, adding your own scripts to its list |

## The player at a glance

```mermaid
flowchart TB
    IN["Input<br/>(generated PlayerInput class + Player Input component)"] --> MSM["MovementStateMachine<br/>idle · walk · run · crouch · jump · dash · roll"]
    IN --> ASM["AbilitiesStateMachine<br/>ability keys"]
    IN --> INV["InventoryManager<br/>inventory, hotbar, use item"]
    IN --> PL["Player<br/>interaction (pick up, open)"]
    MSM --> MC["PlayerMovementController<br/>gravity, rotation, ground check"]
    MC --> CC["CharacterController"]
    AV["AvailabilityStateMachine<br/>unaffected · stunned · dead"] -. blocks .-> MSM
    AV -. blocks .-> ASM
    PSC["PlayerStatusController<br/>11 status managers, class, traits, XP"] --> MSM
    INV --> WC["WeaponController<br/>attacks with the weapon in hand"]
    MSM --> ANIM["PlayerAnimationModel / Controller<br/>Animator parameters"]
    WC --> ANIM
    CE["CombatEntity<br/>(added automatically)"] --- PSC
    INV --> EQ["EquipmentManager · ArmorSetManager<br/>EquipmentVisuals · BlockController · QuickSlotBar<br/>(added automatically)"]
    EQ --> CS["CombatStats<br/>Strength, Defense, crit, penetration…"]
    ID["CharacterIdentity<br/>race, class stats, height, level"] --> CS
    CS --- CE
    BP["BodyPartController<br/>head · torso · arms · legs"] --- CE
    IJ["InjuryController<br/>condition, injuries, bleeding, limbs<br/>(added when the injury system is on)"] --- CE
```

## Ten-minute setup

1. Create the Combat Settings and Trait Database: *Setup ▸ Create Settings and Databases ▸ Combat Settings* and
   *▸ Trait Database*; put the player's layer in *Combat Settings ▸ Character Layers*
   ([01 §1](01-Player-Setup.md#1-project-wide-assets-once-per-project)).
2. Make a player GameObject with a `CharacterController` and the movement scripts; press each component's
   **Auto-assign References** ([01 §3](01-Player-Setup.md)).
3. Add `PlayerStatusController` and press **Complete Setup Wizard**: it adds every status manager, the experience and
   trait managers and the dash / roll models, and wires them.
4. Add the model with its Animator as a child; add `PlayerAnimationModel` and `PlayerAnimationController`.
5. Add an `InventoryManager` and a `WeaponController` (Hand Game Object = the right hand bone). Select the player: the
   inventory UI, quickslots, status bars, interaction prompt and Armor Sets window are built automatically.
6. Optional: `CharacterIdentity` + `CharacterBody` (race, class stats, height), `BodyPartController` with
   **Add Hitboxes (Humanoid)** ([01 §5](01-Player-Setup.md#5-body-parts-on-the-player)).
7. Add a **Player Input** component for the camera and interaction events ([01 §7](01-Player-Setup.md#7-input)).
8. Add a **[Player Setup Validator](Player-Setup-Validator.md)** and fix anything red. In the scene: *Setup ▸ Build Pause & Settings Menu*,
   and where characters are created *Setup ▸ Build Character Creation Screen*
   ([01 §8](01-Player-Setup.md#8-the-scene-character-creation-and-the-pause-menu)).
9. Press Play.
