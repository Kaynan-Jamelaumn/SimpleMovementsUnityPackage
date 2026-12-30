# Player Setup Validator — reference

What the **Player Setup Validator** checks on a player, how to read it, and how another system adds its own scripts to it.
Building a player step by step is [Player 01](01-Player-Setup.md).

**Scripts:** `Characters/Player/PlayerSetupValidator.cs` (the component and the list of scripts),
`EditorTools/Characters/Player/PlayerSetupValidatorEditor.cs` (its inspector). *Setup ▸ Scenes and Prefabs ▸ Player Prefab* shows
the same checks as a page of its own window ([Validation 02](../Validation/02-Scene-and-Prefab-Setup.md)).

---

## 1. Using it

1. Select the player and use *Characters ▸ Player ▸ Add Setup Validator To Selection* (or Add Component).
2. Every script is listed as present or missing, with an **Add** button; **Add All Required** and **Add All Recommended** do it in one go.
3. Below the scripts are the references and the setup of the scene and the project (§3), each with a button that puts it right.
4. Leave it on the prefab: it does nothing while playing, except (*Log Problems On Play*) say in the Console what is missing.

## 2. The scripts

| Importance | What it means |
|---|---|
| **Required** | the player does not work without it |
| **Recommended** | a normal player has it |
| **Optional** | a feature you may not use |
| **Added automatically** | other scripts add it while playing; add it yourself only to change its settings |

*wizard*: made and wired by the Player Status Controller's **Complete Setup Wizard**.

| | Scripts |
|---|---|
| **Required** | `CharacterController`, `PlayerMovementModel`, `PlayerMovementController`, `MovementStateMachine`, `AvailabilityStateMachine`, `PlayerStatusController`, `Player`; *wizard:* `HealthManager`, `StaminaManager`, `SpeedManager` |
| **Recommended** | *wizard:* `ManaManager`, `WeightManager`, `ExperienceManager`, `TraitManager`, `PlayerDashModel`, `PlayerRollModel`, `HungerManager`, `ThirstManager`, `SleepManager`, `SanityManager`, `BodyHeatManager`, `OxygenManager` · animation: `PlayerAnimationModel`, `PlayerAnimationController` · camera: `PlayerCameraModel`, `PlayerCameraController`, `PlayerCameraView` · items: `InventoryManager`, `WeaponController` · `PlayerNameComponent`, `CharacterIdentity`, Unity's `PlayerInput` · survival: `Unconsciousness`, `DeathPenalty`, `SleepController` |
| **Optional** | `AbilitiesStateMachine`, `PlayerAbilityController`, `AbilityCharger`, `CharacterBody`, `BodyPartController`, `PlayerStartItemController`, `SanityScreenEffect`, `AudioSource` |
| **Added automatically** | `CombatEntity`, `CombatStats`, `EquipmentManager`, `ArmorSetManager`, `EquipmentVisuals`, `BlockController`, `QuickSlotBar`, `PlayerHUD`, `CharacterAppearance`; the journals `CraftKnowledge`, `AlchemyKnowledge`, `HarvestKnowledge` the first time the player uses a station or a carcass |

Systems that register themselves are listed after these (§4): with Rune Magic switched on, its Rune Soul and Meditation Controller,
and `NetRuneMagic` on a networked prefab.

## 3. References, scene and project

| Check | Why |
|---|---|
| Animator on the model; **Animator states have a clip** | a state that plays nothing folds the body into the floor ([08 §2](08-Character-Size-Animator-Audio.md)) |
| Weapon Controller ▸ Hand, Inventory Manager ▸ Hand Parent | without them weapons and held items have nowhere to appear |
| Layer in Combat Settings ▸ Character Layers | nothing can hit a player on another layer |
| Body part hitboxes; hitboxes follow the body off screen | hits are else located by height ([01 §5](01-Player-Setup.md)) |
| Player HUD, Status UI, Abilities UI | built when the game starts; build them now to restyle them ([11](11-Player-HUD.md)) |
| Unconsciousness, Death Penalty, Injuries, Sleep input, sleep spots, body temperature, absorption milestones | what the survival systems are set to ([12](12-Survival-Death-and-Respawn.md), [13](13-Injuries-and-Treatment.md)) |
| Combat Settings, Trait Database | the project's assets; **Create** makes them |
| EventSystem, pause menu, character creation screen, a camera | the open scene |

## 4. Adding your own script to the list

A system tells the validator once, when the editor loads, which scripts its players need. They are then listed, added and reported
like the built-in ones, also in the Scenes and Prefabs window.

```csharp
#if UNITY_EDITOR
[UnityEditor.InitializeOnLoad]
public static class MySystemPlayerSetup
{
    static MySystemPlayerSetup() =>
        PlayerSetupValidator.Register(new PlayerSetupValidator.Check
        {
            type       = typeof(MyComponent),
            importance = PlayerSetupValidator.Importance.Recommended,
            purpose    = "What it is for, in one sentence.",
            applies    = root => MySettings.Enabled,          // optional: not listed while the system is off
            add        = root => root.AddComponent<MyComponent>(), // optional: when it needs more than Add Component
        });
}
#endif
```

| Field | |
|---|---|
| `type`, `importance`, `purpose` | the script, how important it is, and the sentence shown next to it |
| `inChildren` | it may sit on a child (the model, a hand), not only on the root |
| `applies` | asked for each player; `false` = neither listed nor reported |
| `add` | how to add it. It gets the player's root and also runs on prefab contents, so it must not use Undo |
| `group` | its group in the Scenes and Prefabs window (empty = chosen from its type) |

Registering the same type again replaces the entry.

## 5. From code

```csharp
foreach (PlayerSetupValidator.Check c in PlayerSetupValidator.Missing(player, PlayerSetupValidator.Importance.Required))
    Debug.LogError($"{c.Name}: {c.purpose}", player);

bool has = PlayerSetupValidator.Has(player, check);      // on the root, or on a child when the check allows it
```

`Checks` is the whole list, `Applies(root, check)` asks its `applies`.
