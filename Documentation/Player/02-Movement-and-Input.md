# Player 02 — Movement & Input

**Scripts:** `Characters/Player/Controller/StateMachines/Movement/MovementStateMachine.cs`, `MovementContext.cs`,
`MovementState.cs`, `States/*`, `Characters/Player/Controller/Movement/PlayerMovementController.cs`,
`Characters/Player/Model/PlayerMovementModel.cs`, `PlayerDashModel.cs`, `PlayerRollModel.cs`,
`Characters/Player/Controller/SharedPlayerInput.cs`, `Characters/Player/Controller/StateMachines/Availability/*`.

---

## 1. The movement state machine

Every frame the current state is asked for the next one (`GetNextState`), then updated. Changing state runs the old
state's `ExitState` and the new one's `EnterState`.

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Walking: move
    Walking --> Idle: no input
    Walking --> Running: Sprint held + stamina
    Walking --> Crouching: Crouch held + stamina
    Running --> Walking: Sprint released / out of stamina
    Running --> Crouching: Crouch
    Crouching --> Walking: released / out of stamina
    Running --> Idle: no input
    Crouching --> Idle: no input
    Idle --> Jumping: Jump
    Walking --> Jumping: Jump
    Running --> Jumping: Jump
    Crouching --> Jumping: Jump
    Jumping --> Walking: landed, moving
    Jumping --> Idle: landed
    Idle --> Dashing: Dash
    Walking --> Dashing: Dash
    Running --> Dashing: Dash
    Dashing --> Walking: duration over
    Idle --> Rolling: Roll
    Walking --> Rolling: Roll
    Running --> Rolling: Roll
    Rolling --> Walking: duration over
```

| State | Speed | Stamina | Notes |
|---|---|---|---|
| Idle | 0 | regenerates | |
| Walking | Speed Manager ▸ Speed | regenerates | |
| Running | Speed × Running Multiplier | Sprint Cost every *Stamina Consume Interval* | Needs Sprint held |
| Crouching | Speed × Crouching Multiplier | Crouch Cost per interval | Needs Crouch held |
| Jumping | keeps horizontal speed | Jump Cost once | Running jumps use 1.75× the force |
| Dashing | Dash Speed × speed for Dash Duration | Dash Cost once | Cooldown |
| Rolling | Roll Speed × speed for Roll Duration | Roll Cost once | Cooldown |

Every transition also requires `AvailabilityStateMachine.CanMove()`: nothing moves while **stunned** or **dead**.
Stamina costs only apply when the model's **Should Consume Stamina** is on. The speed is read every step: a slow, a
root or a haste that begins or ends in the middle of a run counts at once.

### Jumping

* **Jump height** ≈ `Jump Force² / (2 × |Gravity × Gravity Multiplier|)`. Example: force 6, gravity −9.81,
  multiplier 2 → 0.92 m.
* **Jump buffering**: a press is remembered for *Jump Buffer Time* (0.2 s, `MovementContext`). Pressing slightly
  before landing, or on a frame the state machine is busy, still jumps.
* The jump lasts while the player moves upward or is in the air and ends on landing, so a jump started while the
  feet still touch the ground is never lost.
* Hitting a ceiling ends the rise: the player falls at once instead of hanging under it.

### Staying on the ground (`PlayerMovementController`)

The ground is felt with the **round underside of the CharacterController**, the shape that really rests on it, from
where the controller is.

| Setting | Default | Meaning |
|---|---|---|
| Ground Layers | everything | What counts as ground. The player's own colliders (hitboxes, weapons) and triggers never do |
| Ground Tolerance | 0.05 m | How far under the body (on top of the controller's *Skin Width*) the ground still counts as standing on it |
| Stay On Ground | on | Walking, running, crouching, dashing and rolling follow bumps, slopes and steps down (as high as the controller's *Step Offset*). Off: the player leaves the ground for a moment at each one |
| Max Standing Slope | 60° | The steepest surface to stand on; the player slides down steeper ones. The controller's *Slope Limit* is the steepest it can walk **up** |

* A drop higher than a step is a fall. Jumps, knockbacks, leaps, climbing and swimming are not held to the ground.
* From code: `IsGrounded()`; `CheckGround(out GroundContact ground)` also says what is there (`Standing`, `Step`: between
  two steps, `Steep`: it slides, `None`: in the air) with the point, the normal and the collider; `StaysOnGround`.
* This replaced *Ground Check Distance*, one thin ray down from the feet. On a slope, at the edge of a step or on the lip
  of a hole the ray hit nothing: the player was "in the air" while it stood there, its fall speed grew, the falling
  animation started, and the next step snapped it down.

---

## 2. Input actions

Create an Input Actions asset, tick **Generate C# Class** and name the class **`PlayerInput`** (leave *C# Class
Namespace* empty: the scripts use the class from the global namespace). The movement states read these actions of
the **Player** map (names must match):

| Action | Type | Used by |
|---|---|---|
| `Movement` | Value, Vector2 (WASD / left stick) | Walking, running, crouching |
| `Sprint` | Button (hold) | Running |
| `Crouch` | Button (hold) | Crouching |
| `Jump` | Button | Jumping (buffered) |
| `Dash` | Button | Dashing |
| `Roll` | Button | Rolling |
| `OpenEmoteWheel` | Button | Emote wheel |

The emote wheel also follows the pointer through the **`UI`** map: the asset needs a `UI` map with a **`Point`**
action (Pass Through or Value, Vector2, `<Pointer>/position`); the UI map Unity creates by default has it.

These actions (the table above and `UI/Point`) and the two map names, `Player` and `UI`, are compiled into the scripts
through the generated class: when one is missing or renamed, no script compiles any more (for example
`'PlayerInput.UIActions' does not contain a definition for 'Point'`); it is not just one key that stops working.

Other systems find their actions **by name**, so missing ones are simply unused:

| System | Action names looked for | Fallback |
|---|---|---|
| Inventory open / close | `Inventory`, `OpenInventory`, `ToggleInventory` | Tab and I |
| Use item / attack with the weapon | `UseItem`, `Use`, `Attack`, `PrimaryAttack`, `Fire`, then any Player action bound to the left mouse button | Left mouse button |
| Armor Sets window | `ArmorSetUI`, `ArmorSets`, `Sets` | The Sets button on the inventory |
| Ability keys | Chosen per key in the ability key inspector | — |

Camera look, zoom, interaction and the extra attack inputs come through a **Player Input** component's events
([01 §7](01-Player-Setup.md#7-input)).

`SharedPlayerInput` keeps **one** generated `PlayerInput` per player for every reader (each `new PlayerInput()`
otherwise builds and enables a full copy of the actions). It counts holders and enables, so one component turning
off never cuts the input of the others.

---

## 3. Settings

### Movement Model

| Field | Meaning |
|---|---|
| Speed Increment Factor | How fast speed ramps up (1 = normal) |
| Amount Of Sprint / Crouch Stamina Cost | Stamina per tick while sprinting / crouch-walking |
| Stamina Consume Interval | Seconds between those ticks (0.2) |
| Gravity | Negative acceleration (−9.81) |
| Gravity Multiplier | Higher = snappier jumps, faster falls |
| Jump Force | Upward speed when jumping |
| Amount Of Jump Stamina Cost | Per jump |
| Player Shell Object | The object that holds the visible body and turns with the character (its position is the feet) |
| Player Transform | What rotates to face the movement / camera |
| Controller | The `CharacterController` |
| Should Consume Stamina | Sprint, crouch, jump (and traits like wall climb) spend stamina |

### Dash / Roll Models

| Field | Dash | Roll |
|---|---|---|
| Speed | `Dash Speed` (× current speed) | `Roll Speed Modifier` (× current speed) |
| Duration (s) | `Dash Duration` | `Roll Duration` |
| Cooldown (s) | `Dash Cool Down` | `Roll Cool Down` |
| Stamina | `Amount Of Dash Stamina Cost` | `Amount Of Roll Stamina Cost` |

### Speed Manager

Base **Speed**, the **running** and **crouching** multipliers, and speed effects (slows and hastes from abilities,
traits, weight). The weight carried can slow the player (Weight Manager).

---

## 4. Availability (stun, silence, death)

`AvailabilityStateMachine` has three states: **Unaffected**, **Stunned** (cannot move or act) and **Death**. It also
tracks silence (no abilities), slows and poison as status effects. Combat effects call it; its inspector has test
buttons in Play mode (Stun 2s, Silence 3s, Clear, Kill, Revive).

When health reaches 0 through combat damage the player is killed (*Combat Settings ▸ Kill Players At Zero Health*).
