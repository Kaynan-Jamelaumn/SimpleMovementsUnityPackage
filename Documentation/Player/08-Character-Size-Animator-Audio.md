# Player 08: Character size, Animator controller, movement audio, interaction

**Scripts:** `Combat/Core/CharacterBody.cs`, `Characters/Player/Progression/Archetypes/CharacterIdentity.cs`,
`Characters/Player/Animation/CharacterStateAnimationHandler.cs`, `EditorTools/Characters/Player/AnimatorClipCheck.cs`,
`Characters/Player/Audio/PlayerMovementAudio.cs`, `World/HubWorld/Runtime/RealmAudio.cs`, `Networking/Runtime/Economy/NetInteractor.cs`.

---

## 1. Character size: Character Identity vs Character Body

The two components work as a pair:

| | Character Identity | Character Body |
|---|---|---|
| What it is | **Who** the character is: race, class, archetypes, level, and the **chosen** height | **How big** the character is physically: the engine that scales the model and the colliders |
| Its height field | The height you pick (character creation). 0 = the race's default. **Clamped to the race's Height Range** | The base height before buffs. **Overwritten** by the Identity's height when the game starts |
| What it changes | Nothing visible by itself: it passes its height to the Character Body (`SetHeight`) | The model's scale, the **CharacterController** (height, radius, centre, step offset; feet stay on the ground), NavMeshAgent / capsule |

The final size, applied **when the game runs** (Edit mode never changes the prefab):

```
scale = height / Model Height × Height stat (races, traits, items, buffs)
scale = clamp(scale, Scale Limits.x, Scale Limits.y)
final height = Model Height × scale
```

* **Model Height**: how tall your model is at scale 1 (measure it once; 1.8 for a normal humanoid). If you raise
  Model Height and Height by the same amount, the scale stays 1 and nothing changes.
* **Scale Limits**: the smallest and largest scale allowed (0.5-2 = half to double the model's size). It protects
  against a giant or tiny character from a typo or stacked buffs. The inspector says when the limits cut your height.
* **Model**: the child that holds the meshes (for your player: **PlayerShellObject**). Empty = found automatically: the
  Movement Model's Player Shell Object, else the child holding an Animator or the skinned meshes. Never the root (the
  root is not scaled, so cameras and rigs keep their size).
* **CharacterController**: found on the same object or on the character's root. Its height, radius, centre and step
  offset are resized, keeping the bottom of the capsule where it was.

**Why nothing seemed to change:**

1. The size is applied in Play mode only. The Character Body inspector now shows, in Edit mode, the scale and the final
   height it will give, which model and which controller it will resize.
2. The Model field was empty, so only the controller was resized. It is now found automatically.
3. The Identity overwrites the Body's height, and clamps it to the race's Height Range.
4. While playing, changing Height on either component now updates the character at once.

Turn on **Log Changes** on the Character Body to see what was resized in the Console.

## 2. Animator controller

The player prefab uses `Characters/Player/Prefab/Character/Player.controller`. Its **base layer** moves the whole body:

| State | Runs while | Plays |
|---|---|---|
| Idle, Walk, Run, Crouch | nothing below does (picked by IsWalking, IsRunning, IsCrouching) | the four directions, blended by MovementX and MovementZ |
| **Death** | IsDead: dead or unconscious | Dying |
| **Sleep** | IsSleeping | Dying (the character lies down) |
| **Swim** | IsSwimming | Swim Idle, and Swim Down / Forward / Up by SwimPitch once SwimSpeed rises |
| **Climbing Up** | IsClimbing (Wall Climb, ladders, vines) | Climbing Up at ClimbSpeed: backwards on the way down, held still while holding on |
| **Jump** | JumpTrigger, while IsJumping | Jump up to its highest pose, then Fall takes over |
| **Fall**, **Land** | IsFalling for more than 0.3 s, until IsGrounded | Falling, then Landing when the player does not keep moving |
| **Roll**, **Dash** | IsRolling, IsDashing | Roll, Run Forward faster |

All but the first row are entered from **Any State**, in that order of importance: a dead player does not swim, a
climbing one does not fall. The **upper layer** (masked to the upper body) plays the attacks over whatever the legs do, at *AttackSpeed*,
until IsAttacking turns off.

**Give every state of the base layer a clip.** A state that plays nothing does not keep the last pose: the body folds
into the zero pose of its muscles, **half sunk in the floor**, for as long as it is in that state. That was the "player
snaps into the ground" bug: Fall, Swim and Death were empty. The **Player Setup Validator** (and the *Player Prefab*
profile of the Setup Validator) finds such states; **Use Standing Clip** makes the character stand in them until they get
a clip of their own. On the layers above the first an empty state is fine: it lets the base layer show.

**Clip settings** (select the clip): *Root Transform Position (Y)* ▸ **Bake Into Pose**, *Root Transform Rotation* ▸ **Bake
Into Pose**, *Based Upon* Original. The CharacterController moves the player and *Apply Root Motion* is off, so whatever
is not baked is lost: a crouch that does not go down, a jump whose feet pass through the floor.

The parameters the game sets (a parameter your controller does not have is skipped):

| Group | Parameters |
|---|---|
| Locomotion | MovementX, MovementZ, MovementSpeed (Float); IsWalking, IsRunning, IsCrouching, IsJumping, IsDashing, IsRolling (Bool) |
| Ground and air | IsGrounded (default on), IsFalling (Bool); AirTime (Float); JumpTrigger, LandTrigger (Trigger) |
| Climbing | IsClimbing (Bool); ClimbSpeed (Float, default 1: a Speed Multiplier) |
| Swimming | IsSwimming, IsUnderwater (Bool); SwimSpeed, SwimPitch, SwimVertical (Float) |
| Actions | DashTrigger, RollTrigger (Trigger); IsInputLocked (Bool) |
| Attacks | IsAttacking (Bool); AttackSpeed (Float, default 1: the Speed Multiplier of the attack states); AttackCombo (Int); AttackTrigger, LightAttackTrigger, HeavyAttackTrigger, ChargedAttackTrigger, SpecialAttackTrigger, AlternateAttackTrigger, OffHandAttackTrigger (Trigger) |
| Blocking | IsBlocking (Bool); BlockHitTrigger, ParryTrigger, GuardBreakTrigger, ShieldBashTrigger (Trigger) |
| State | HitTrigger, DeathTrigger (Trigger); IsStunned, IsDead, IsSleeping, IsUnconscious (Bool) |

`CharacterStateAnimationHandler` (created by `PlayerAnimationController`) sets the ground, air, hit, stun and death
parameters on every machine that shows the character. With an airborne state on the base layer (named Fall, Falling,
In Air, Air...) it leaves falling to it; without one it holds the jump clip in the air (`JumpHoldAt`).

**The editor tool** that adds missing parameters and states (`EditorTools/Characters/Player/PlayerAnimatorSetup-cs`) is switched off
in this project: its file does not end in `.cs`, so its two menus (*Player ▸ Check* and *Complete Player Animator
Controller*) do not exist. The player's controller does not need it. To use it on another controller, rename it to
`PlayerAnimatorSetup.cs`: it now gives each state it adds the standing clip instead of leaving it empty, and *Check* also
reports states that play nothing.

**Footsteps in time with the animation:** add Animation Events named **OnFootstep** to your walk and run clips (on
the frames where a foot touches the ground), and **OnLanding** to landing clips.

## 3. Movement audio and realm music

**Player Movement Audio** (Characters ▸ Player ▸ Add Movement Audio): drag clips into its lists. What you leave empty
takes the package's sounds, with steps that follow the ground (*Built In For Empty Lists*; see [Sound](../Audio/README.md)).

* **Footsteps:** walk, run (or the walk clips a little louder) and crouch (quiet). They follow the OnFootstep events
  when your clips have them, otherwise a timer.
* **Actions:** jump, landing (louder after a long fall), dash, roll.
* **Water:** splash, climbing out, swim strokes, a gasp when surfacing after a long dive, an underwater loop, and the
  world muffled underwater for your own player.
* **Output:** set it to your SFX mixer group.

In multiplayer, every machine plays the movement sounds of every player it shows, in 3D from that player. Replayed
steps play nothing. A dedicated server is silent.

**Realm Audio** (World ▸ Sound ▸ Create Realm Music, in the City scene) plays music and ambience
for where your own player is:
* the City;
* the World, optionally one piece of music per zone ring (calm in the Safe Zone, tense further out);
* dungeons.

It cross-fades through the **SoundManager**. What is empty takes the package's sounds: the biomes, and each dungeon's own ([Sound](../Audio/README.md)).

## 4. Interaction: Player Interactor and Net Interactor

The **Player Interactor** finds doors, chests, NPCs, merchants and items and uses them with the Interact key or a
click. The **Net Interactor** only relays it to the server in a network session. Its *Interactor* field was empty
because the player had no Player Interactor.

Now:
* **Network ▸ Make Selected Networked ▸ Player** adds a Player Interactor to the player root (when missing) and fills the
  field.
* The field fills itself in the inspector when the player has one.
* If a player still has none when the game starts, one is added (with a warning), so interaction always works.
