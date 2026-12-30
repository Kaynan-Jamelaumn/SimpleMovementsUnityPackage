# Player 17 — Sound and animation

How sounds and animations are played from the game's own scripts: the one way in for every sound, Audio Cues, the sounds a
character makes, the sounds of things that happen, and how a clip or an Animator parameter is played without errors when a
character does not have it.

Music, soundscapes, creature voices and the Sounds window are in [Sound](../Audio/README.md). The Animator controller, its states
and the full list of parameters are in [Player 08 §2](08-Character-Size-Animator-Audio.md).

---

## 1. One way in: `GameAudio`

Every system (abilities, weapons, injuries, mobs, stations, weather, UI) plays through `GameAudio`, so every sound follows the
sliders, goes out of the right mixer group and reuses a small pool of sources.

```csharp
GameAudio.Play(clip, position);                                       // at a place
GameAudio.Play(clip, position, volume: 0.8f, pitch: 1.1f);
GameAudio.Play2D(clickClip);                                          // a menu click: not in the world
GameAudio.PlayOn(characterSource, clip);                              // on a source that moves with its object
GameAudio.SetLevel(loopSource, 0.6f, AudioCategory.Ambient);          // a loop you keep: follows the slider from now on
```

| | |
|---|---|
| **Volume** | five sliders: master, music, SFX, ambient, voice. With an Audio Mixer that exposes their parameters the mixer does it; without one (or without a parameter) the sounds themselves are scaled. Both work, also together |
| **Voices** | at most `MaxVoices` (32) one-shot sounds at once; the oldest is cut when a new one needs its place |
| **Distance** | `maxDistance` above 0 fades out evenly, is silent beyond, and is not played at all for a listener further away |
| **What the player hears** | `SetListenerFactor(key, 0..1)` turns everything down for one reason (a deaf ear, a stun); several reasons multiply, `ClearListenerFactor` takes one away ([19](19-Sight-and-Hearing.md)) |
| **Dedicated server** | plays nothing and creates nothing (`GameAudio.Enabled`) |

Use `SetLevel` instead of `source.volume = …` on a source you keep: the slider is applied on top and follows when it moves.

## 2. Audio Cues

An **Audio Cue** (*Assets ▸ Create ▸ SimpleMovements ▸ Audio ▸ Audio Cue*, or select clips and use *Audio Cue From Selected Clips*) is
a sound as one reusable asset. A script names the cue; how it sounds is tuned there, once.

| Setting | |
|---|---|
| **Clips** | one is picked each time, never the same twice in a row |
| **Volume Variation**, **Pitch** | a little different every time |
| **Category** | the slider and mixer group it follows |
| **Spatial Blend**, **Max Distance** | in the world or not, and how far it carries |
| **Cooldown** | seconds before it can play again (a burst of the same sound is one) |
| **Effect**, **Effect Lifetime** | particles shown where it plays |
| **Animator Trigger** | set on the character it plays on, when its Animator has that trigger |

```csharp
[SerializeField] private AudioCue opened;
AudioCue.Play(opened, transform.position);   // an empty slot plays nothing
AudioCue.Play(opened, gameObject);           // on a character: the effect is attached, the trigger is set
```

## 3. The sounds of a character

**Character Sounds** goes on anything with a `CombatEntity`: a player, a mob, an NPC. Each slot is an Audio Cue; what is empty comes
from its **Voice** (a Creature Voice), and a mob without one gets the voice that fits its name.

| Group | Slots |
|---|---|
| Hits | *Hurt*, *Hurt Badly* (a hit that takes a big share of the health); at most one per *Hurt Interval*, none for damage over time |
| Life | *Death*, *Revive*, *Healed*, *Level Up* |
| Creature voice | *Idle* now and then, *Alert*, *Attack*, *Dodge* |
| Steps | *Footstep*, one per so many metres |

The player's own steps, jumps and swimming are in **Player Movement Audio** ([08 §3](08-Character-Size-Animator-Audio.md)).

**Item and treatment sounds.** An item's *Use Audio Clip* plays when it is used. A bandage or a splint plays it for the patient, and in
a session every client hears it (`InjuryController.ItemSoundPlayed`), like the sound of a lost limb.

## 4. The sounds of things that happen

**Game Cues** gives a sound (and an effect, and an Animator trigger) to events that have none of their own: a carcass harvested, loot
dropping, an ingredient added, something taken, a knock-out and a revival, an ability gained, a purchase, a refused trade, money going up
or down, and in dungeons a chest, a lever, a solved puzzle, a shrine, a destroyed nest and a rest point. Put **one** in the scene (on the Sound Manager's object, for instance) and fill the slots you
want; for an empty one the package's own sound is heard when it has one. It only listens to events the systems raise anyway.

## 5. Animator parameters

`PlayerAnimationModel` sets the parameters by name and skips what a controller does not have, without an error and without garbage
each frame.

```csharp
animationModel.SetParameterSafe("IsCrouching", true);   // false when the controller has no such parameter
```

* A Trigger of that name is set whatever the value; a Float parameter takes an Int and the other way round.
* After giving the Animator another controller nothing has to be done: the list is read again when a parameter is asked for.
* For other characters use `AnimatorParameterCache`, which abilities and mobs use: parameter lists are kept per controller.

`CharacterStateAnimationHandler` sets the general state (on the ground, falling, stunned, dead, hit, asleep, unconscious) on every
machine that shows the character. **Animation Events** named `OnFootstep` and `OnLanding` on your clips raise
`PlayerAnimationController.Footstep` and `Landed`.

## 6. Playing one clip: item use and gestures

```csharp
animationController.PlayActionClip(clip, "UseItemTrigger");
```

What is played is the first that works:

1. the state of the Animator Controller that is **named after the clip**;
2. the **clip itself**, when the character has an **Animation Clip Overlay**;
3. the **trigger** given as second argument (`UseItemTrigger`: one generic "use" animation for every item);
4. nothing, and `false` is returned.

Using an item plays its *Use Animation* this way; medical items too.

**Animation Clip Overlay** (Add Component, next to the Player Animation Controller) is optional. It lays a clip over the controller's pose,
blends it in and out again, and so plays the clips of items and weapons that have no state in the controller. *Play Action Clips* and
*Play Attack Clips* choose which. Without the component a clip plays only when the controller has a state for it.

## 7. When something is silent or does not move

| What you see | Look at |
|---|---|
| No sound at all | the scene needs one **Audio Listener**; *Mute Audio* in the Game view; the sliders in the settings menu |
| A slider does nothing | the mixer has the parameter but the source goes past it: play through `GameAudio`, or call `GameAudio.Route` on your source |
| A cue plays only now and then | its *Cooldown*, or its *Max Distance* |
| An item is used without an animation | no state named after the clip, no Animation Clip Overlay, and no `UseItemTrigger` in the controller |
| The body sinks into the floor in one state | the state has no clip ([08 §2](08-Character-Size-Animator-Audio.md)) |
