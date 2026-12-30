# Player 04 — Camera, Animation, Interaction & Abilities

**Scripts:** `Characters/Player/Model/PlayerCameraModel.cs`, `Characters/Player/Controller/PlayerCameraController.cs`,
`Characters/Player/View/PlayerCameraView.cs`, `Characters/Player/Animation/*`, `Characters/Player/Player.cs`,
`Characters/Player/Controller/StateMachines/Abilities/*`, `Characters/Player/Controller/StateMachines/Ability/*`,
`Combat/Abilities/Player/PlayerAbilityController.cs`, `Combat/Abilities/Core/AbilityDefinition.cs`.

---

## 1. Camera

The camera uses **Cinemachine**. Put your Cinemachine cameras under the player (or in the scene) and list them in
`PlayerCameraModel`:

| Field | Meaning |
|---|---|
| Camera List | One entry per camera: the camera object, *Is First Person*, a name, transition settings (smoothing, duration, curve) |
| Player Should Rotate By Camera Angle | The player turns to face where the camera looks (shooter style) |
| Camera Transform | The transform movement directions are taken from (camera-relative WASD) |
| Default FOV / Zoomed FOV / FOV Transition Speed | Zoom |
| Max Look Up / Max Look Down | Pitch limits |
| Default Noise Settings | Cinemachine noise used for camera shake |

`PlayerCameraController` switches cameras, zooms and shakes them (each camera gets a
`CinemachineBasicMultiChannelPerlin` for shake). `PlayerCameraView` receives the input events: **Look**, **Zoom**,
**Change Camera**, **First Person**, **Third Person** (wire them on the Player Input component, [01 §7](01-Player-Setup.md#7-input)).
The scene camera needs a `CinemachineBrain`.

---

## 2. Animation

`PlayerAnimationModel` sets Animator parameters; `PlayerAnimationController` plays attack and action animations
(`AttackAnimationManager`, `MovementAnimationHandler`, `ActionAnimationHandler`). **Parameters that do not exist in
your Animator Controller are ignored**, so add only what you use:

| Group | Parameters |
|---|---|
| Movement (bool) | `IsWalking`, `IsRunning`, `IsCrouching`, `IsDashing`, `IsRolling`, `IsJumping`, `IsFalling`, `IsGrounded`, `IsClimbing`, `IsSwimming` |
| Movement (float) | `MovementX`, `MovementZ`, `MovementSpeed`, `AirTime`, `ClimbSpeed` (1 = climbing up at 2.5 m/s, negative = down, 0 = holding on) |
| Actions (trigger) | `RollTrigger`, `DashTrigger`, `JumpTrigger`, `LandTrigger`, `HitTrigger`, `DeathTrigger` |
| Attacks | `IsAttacking` (bool), `AttackCombo` (int), `AttackTrigger`, `LightAttackTrigger`, `HeavyAttackTrigger`, `ChargedAttackTrigger`, `SpecialAttackTrigger`, `AlternateAttackTrigger` (triggers) |
| Attack speed (float) | `AttackSpeed`: the attack's clip fitted to the weapon's duration. Give it a default of 1 and choose it as the **Speed Multiplier** of your attack states: only the attack is sped up then. Without it the whole Animator changes speed during an attack, legs included |
| State (bool) | `IsInputLocked`, `IsBlocking`, `IsStunned`, `IsDead`, `IsUnconscious`, `IsSleeping` |

`IsAttacking`, `MovementX` and `MovementZ` are checked at start (a warning lists the missing ones). The states and
transitions of the player's own controller, and why no state may be left without a clip, are in
[08 §2](08-Character-Size-Animator-Audio.md#2-animator-controller).

**Weapon attacks:** an attack with an *Animation Clip* plays that clip stretched over the attack's duration; without a
clip it fires the trigger of its input (`AttackTrigger` for Normal, `LightAttackTrigger`, `HeavyAttackTrigger`,
`SpecialAttackTrigger`, `AlternateAttackTrigger`). The **Attack Preview** window plays attack clips on the player in
the editor ([Inventory 06](../Inventory/06-Editor-Tools.md)).

---

## 3. Interaction

`Player` casts a ray from the camera through the mouse / crosshair (up to the interaction distance) and shows the
**interaction prompt** when it points at:

| Target | Component | Interact does |
|---|---|---|
| A world item | `ItemPickable` | Picks it up (holding Interact for items with an *Interaction Time*; the circle fills) |
| A chest | `Storage` | Opens the storage panel |
| Anything else | `Interactable` | Calls its interaction |

The prompt (circle + text) is built by the inventory UI builder and assigned to `Player` ▸ Interaction UI, Filling
Circle and Interaction Text.

---

## 4. Ability keys

An **ability key** = an input + the ability it casts. It is stored in two places, which the inspectors edit as one:

* a line in `AbilitiesStateMachine` ▸ *Keys* (the input action), and
* an `AbilityStateMachine` component (the ability), on a child under **Ability Keys**.

`PlayerAbilityController` casts them: it aims (crosshair or mouse, *Aim Layers*, *Max Aim Distance*), shows
click-to-confirm previews, and lists every key in its inspector.

### Adding a key

1. Select the player's `PlayerAbilityController` (or `AbilitiesStateMachine`).
2. Add a key, pick its **input action** (▾ lists the project's actions) and its **Ability**.
3. Create the ability with **Preset ▾** (saved next to the player prefab) or
   *Assets ▸ Create ▸ SimpleMovements ▸ Abilities ▸ Ability From Preset…*, then edit it.
4. In Play mode, **Cast Now** tests a key.

Repair tools: **Repair Ability Keys**, **Add Keys For Unused**, **Remove Broken**, **Auto-assign References**.
Old `AbilityEffectSO` abilities can be converted (*Characters ▸ Abilities and Traits ▸ Convert Selected Legacy Abilities ▸ For Player*).

### Ability Definition, in short

| Section | Fields |
|---|---|
| Identity | Name, icon, tags (mobs use them: Gap Closer, Escape, Defensive…) |
| Timing | Cast time (wind-up with telegraph), launch, active, cooldown, charges, global cooldown |
| Casting rules | Moving while casting, interruption by damage / stun, refunds |
| Targeting | Unit, point or direction; range; **Target Filter** (Self, Allies, Enemies, Neutral, Party) |
| Actions | What it does: hit areas, projectiles, beams, dashes, summons, barriers… each with **Hit Settings** (filter, effects such as damage, heal, stun, knockback, and optional **Target Rules**: friendly fire, kinds, factions) |
| While Owned | What the ability gives for as long as the character has it in a slot, cast or not: your own script (**Custom ▸ Attach Script**), double jump, glide, wall climb, life steal… |

### While Owned: scripts and passives that come with an ability

The **While Owned** list of an Ability Definition holds the same behaviours as a trait. They start when the ability
lands in one of the character's slots (set in the inspector, `SetSlot`, absorbed, loaded from a save, sent by the
server). They stop when it leaves the last slot that held it: replaced, cleared, forgotten, expired, its asset
destroyed, or the character removed. If two slots hold the same ability, it runs once.

To give the player your own script while they have the ability, add **Custom ▸ Attach Script** and drag your script
onto it (or use a prefab, or turn on a script the player already carries; see
[Player 03](03-Status-Classes-Traits-XP.md#your-own-scripts-on-a-trait-attach-script)). The script is added when the
ability is acquired and destroyed when it is lost. An ability with only While Owned behaviours and no actions is a
passive ability: casting it does nothing.

They run through the player's **Trait Manager**, like a trait's behaviours (movement ones such as double jump are
stepped by the movement simulation and saved in its snapshots). A character without a Trait Manager, such as a mob,
skips them with a warning. If you change `AbilitySlot.ability` directly instead of calling `SetSlot`, call
`caster.RefreshWhileOwned()` afterwards.

Mobs use the same ability assets ([Mobs 03](../Mob/03-Combat-and-Abilities.md)). Who an ability can hit
(teams, factions, parties, friendly fire) is explained in
[Inventory 09](../Inventory/09-Teams-Factions-and-Targeting.md).
