# Player 19: Sight and hearing

What a character's eyes and ears do is what its player sees and hears. A short-sighted character's player sees far
things blurred, a colour-blind one sees red and green alike, a deaf one hears nothing. This changes only the **camera's
picture** and the **sound**. The HUD, the inventory, containers, dialogue, shops, crafting windows and menus are drawn
above it and stay readable whatever the character's eyes do.

The sight comes from disabilities ([Player 03](03-Status-Classes-Traits-XP.md#disabilities-drawbacks-that-give-points):
*Impaired Sight* and episodes such as migraines) and from injuries and illnesses
([Player 13](13-Injuries-and-Treatment.md), [Player 16 §6](16-Illnesses-Falls-Sight-and-Saves.md)). The hearing comes
from disabilities (*Impaired Hearing* and episodes such as tinnitus).

The code is in `Essentials/Senses/`:

- `SightScreen.cs`, the component that shows the sight;
- `SightPost.cs`, what goes through URP post-processing;
- `SightCamera.cs`, which turns the picture while it is drawn;
- `SightGhost.cs`, the second picture of double vision;
- `SightSprites.cs`, the shapes it draws;
- `HearingFilter.cs`, the sound;
- `Core/SenseMath.cs`, the rules in plain C#.

The layer order is in `Essentials/UI/Theme/ScreenOrder.cs`. Disabilities hand over their part through
`Essentials/UI/HUD/DisabilityEffects.cs`, injuries through `InjuryScreenEffect`. The tests are in
`CustomEditor/Senses/Tests/`.

## 1. Setup

Nothing to do. A **Sight Screen** is created by itself on the machine of a player whose sight changes. It is never
created on a dedicated server. The **Hearing Filter** puts itself on the scene's Audio Listener when the character's
ears need it, and switches itself off when they are fine again.

- **Trait assets made by an earlier version** keep their old sight until you update them: **Tools ▸ SimpleMovements ▸
  Player ▸ Create Disability Traits ▸ Create missing + update senses**. Only the sight, the hearing and the tics change;
  costs, stats, messages, sounds and your other edits are kept ([Player 03](03-Status-Classes-Traits-XP.md#disabilities-drawbacks-that-give-points)).
- **URP** draws the blur, the colours, the glare, the static and the bending (§3). The project's URP Renderer asset
  needs **Post-processing** ticked; it is ticked in new URP projects. The camera's own *Post Processing* box is ticked
  for you while an effect shows and put back afterwards. Without URP, plainer stand-ins are drawn (§4).
- **Your own canvases**: make anything the player has to read **Screen Space - Overlay** with a **Sort Order of 0 or
  more** (0 is the default). See §2.

## 2. The interface stays readable

Unity draws the camera's picture first, then every Screen Space - Overlay canvas, lowest Sort Order first. The sight
is drawn between the two:

| Sort Order | What | Changed by the sight? |
|---|---|---|
| (camera) | The world, its post-processing, Screen Space - Camera and World Space canvases | **yes**: blur, colours, shaking and bending happen here |
| -60 `ScreenOrder.WorldLabels` | Names and health bars over players ([Player 09 §8](09-Targeting-Party-Guild-Inspect.md#8-nameplates-of-other-players)) | **yes**: covered by a blind eye or tunnel vision, see §6 |
| -50 `ScreenOrder.Sight` | The Sight Screen: dark eyes, tunnel vision, eyelids, spots, double vision | |
| -49, -48, -47 | The needs' heavy eyelids and light-headed edges; blood loss and the flash of a new injury; low sanity | |
| 0 and up `ScreenOrder.ReadableUI` | HUD, inventory, containers, dialogue, shops, crafting and alchemy windows, trade, the character sheet, menus | **never** |

The needs', injuries' and sanity's screen effects used to be drawn over the HUD and the inventory (orders 44, 45 and
50). They are now under every window too.

Each kind of effect keeps off the interface in its own way:

- post-processing runs on the camera, before any overlay canvas is drawn;
- the turn of the picture (shaking, spinning, jolts) is put on the camera only while the camera draws, and taken off
  before the overlays are drawn, so the HUD never moves;
- everything else is on the Sight Screen's own canvas at -50, under order 0.

**Screen Space - Camera canvases** on the main camera are part of its picture, so blur, colours and shaking change them
too. The first time a sight shows in a session, their names are written to the Console as a warning. Switch them to
Screen Space - Overlay to keep them readable; the game's own interface already is. World Space canvases (a health bar
you put over a mob) belong to the world and blur with it.

Screens of states in which the character can do nothing (asleep, unconscious, dead, meditating) still cover
everything, as before. The noise arcs of Player Hearing stay above the sight: they are what the character hears (§7).

## 3. What each part of a sight does

Each part goes from 0 to 1 (**Impaired Sight** ▸ *Sight*, an injury stage's *Vision*, an episode's *Sight*). Every
part eases in and out at its own pace: a faint greys the picture first, then darkens it. When several sources are
active (injuries and disabilities together), each part shows the strongest of them.

"Post" means URP post-processing, "turn" the picture turned while it is drawn (§5), "canvas" the Sight Screen.

**Dark and dim**

| Part | What the player sees | Drawn by |
|---|---|---|
| Darkness | With *Eye* Left or Right: that side of the screen goes dark, fully to about 40% of the width, fading out just past the middle. With Center (both eyes): the whole view darkens. Both eyes blind: a faint glimmer is all that is left | canvas |
| Haze | A milky veil: the picture loses contrast and some colour | post and canvas |
| Tunnel | The edges of the view close in | canvas |

**Focus**

| Part | What the player sees | Drawn by |
|---|---|---|
| Far Blur | Far things blur, the farther the more. The picture is sharp up to about 100 m with next to no blur, 24 m at 0.3, 7 m at 0.5 and 2 m at 0.65, and fully blurred from 2.5 times that plus 2 m. From 0.65 on, everything past arm's length (0.8 m) is a blur | post (Depth Of Field) |
| Near Blur | The eyes focus far away, from 3 m when slight to 18 m at 1: your hands and an opponent at sword's length blur while the distance stays sharp | post (Depth Of Field) |
| Double Vision | A second, half-transparent picture of the scene beside the first, up to about 6% of the screen width away. It drifts apart over about a second, stays apart a few seconds, snaps back and stays together a few seconds: the worse the eyes, the longer apart and the shorter together. From 0.85 it never comes back together | a second camera (§8) |

A new kind of blur (far, everything, near) only replaces another once the old one has faded out, so the picture never
jumps from one to the other.

**Colour and light**

| Part | What the player sees | Drawn by |
|---|---|---|
| Colour Loss | Colours fade toward grey | post |
| Colour Blindness | Red-blind (protan) and green-blind (deutan): red and green look alike. Blue-blind (tritan): blue and yellow are mixed up. No colour: shades of grey only. The colour mixing is that of Machado, Oliveira and Fernandes (2009), done in linear light | post (Channel Mixer) |
| Colour Blind Degree | 1 = the full colour blindness, less = a colour weakness | post |
| Yellowing | The picture yellows and dulls, as through an old, clouded lens | post |
| Nausea | A sickly green tinge that pulses slowly; the world swells and shrinks, and the horizon leans a little | post and turn |
| Glare | Bright things bloom with wide halos and the picture washes out; the eyes narrow a little | post and canvas |

**Spots**

| Part | What the player sees | Drawn by |
|---|---|---|
| Blind Spot | A dark smudge right where you look, 16% to 34% of the screen height, wobbling a little. What is under the crosshair is hidden; you see around it | canvas |
| Floaters | Five specks and threads. Turning the view sends them the other way; then they drift back and slowly sink | canvas |
| Snow | Fine static over everything, with new specks about twelve times a second | post and canvas |
| Aura | A shimmering zigzag arc grows from near the middle out of the view over 30 s, then a new one starts at another angle. It shows even with the eyes shut (it is in the brain, not the eye). It shimmers about 1.5 times a second | canvas |

**Eyelids**

| Part | What the player sees | Drawn by |
|---|---|---|
| Blinks | The eyelids twitch shut at random: hard blinks, flutters, and squeezes that hold them shut for a moment. At full strength, 12 to 40 closings a minute, shut 3% to 20% of the time | canvas |
| Squint | The eyelids narrow the view from above and below (42% shut at 1) | canvas |

**Motion** (see §5)

| Part | What the player sees | Drawn by |
|---|---|---|
| Sway | The horizon slowly leans one way, then the other (up to 2.4°), and the edges pulse | turn and canvas |
| Shake | Shaking eyes (nystagmus): the view drifts slowly to one side and jerks back about three times a second (up to 0.85°), with a small tremble | turn |
| Spin | The world spins: it keeps sliding one way (up to 3.5°) and snapping back, rolls like the deck of a boat (up to 4°) and swells | turn and post |

## 4. Without URP post-processing

Without URP the Sight Screen cannot use post-processing, and draws plainer stand-ins on its canvas instead:

- a thicker haze veil, which also stands in for blur;
- a grey veil for faded colours;
- an amber or green veil for yellowing and nausea;
- a white veil for glare;
- stronger static.

Colour blindness, real blur and the bending of the world need URP, and are not shown in the picture without it. The
names over players still change: their colours follow the colour blindness, and they fade past the readable distance
(§6).

If URP is there but the URP Renderer has post-processing switched off, the Sight Screen cannot tell. It then draws its
lighter veils alone, and blur and colour blindness do not show. Tick **Post-processing** on the URP Renderer asset.

## 5. Shaking, spinning and jolts

**The picture turns, the aim does not.** The turn is put on the main camera only while it draws: in URP's
begin-camera event, and taken off in its end event. The camera itself, what the game aims with and what the camera
scripts move, is never touched. The crosshair stays where the aim truly is and the picture moves around it, so an
enemy seems to slip off the crosshair. Lining the crosshair up with an enemy in a shaking picture misses by as much as
the picture is off. Cameras parented under the main camera (an overlay camera of a URP camera stack, a weapon camera)
turn with it.

**Tics** are what the body does over and over during an episode: *Tic* on an episodic disability. Each one jolts the
local player's view and swings back in about a quarter of a second:

| Tic | The view |
|---|---|
| Hiccup | bobs up about 2° |
| Sneeze | the eyes narrow as it builds up, then shut for about a third of a second as the head jerks down about 7° |
| Cough | dips about 3.5°, with a short blink |
| Stumble | lurches about 4° down and tilts about 5° |
| Retch | the eyes narrow, then the head lurches about 5° down with the eyes shut |
| Gasp | lifts about 3° |

**Reduce Camera Motion** (Settings ▸ Interface): shaking, spinning, swaying, jolts and the bending of the world drop to
35%. The static and the aura's shimmer change half as often. It never removes them: it is meant for players prone to
motion sickness, not as a way out of a disability.

**Flicker.** Nothing in the sight flashes three times a second or more.

## 6. Names over players

The nameplates ([Player 09 §8](09-Targeting-Party-Guild-Inspect.md#8-nameplates-of-other-players)) belong to the world:

- they are drawn under the sight: a blind eye or tunnel vision covers them;
- they stay on their players' heads while the picture shakes or spins (`SightScreen.ScreenPoint`);
- their colours are the colours as the character's eyes see them (`SightScreen.AsSeen`). A red-green colour-blind
  player can take an enemy's red name for an ally's green one;
- past the **readable distance** they fade out (`SightScreen.ReadableDistance`). With far blur this is a little past
  where the picture stops being sharp: that distance times 1.5, plus 1 m. A haze shortens it, down to 6 m in the
  thickest haze. Blind: no names at all.

Characters your character cannot see at all ([Player 18](18-Character-Vision.md)) have no nameplate either.

## 7. Hearing

| Part | What the player hears |
|---|---|
| Volume | Everything quieter, down to silence. It multiplies with the player's Master Volume, never replaces it |
| Muffled | High sounds go first, as with real hearing loss: a low-pass filter from 22 kHz (nothing lost) down to 900 Hz at 1, on a logarithmic scale. Voices blur, a bowstring becomes a thud |
| Ear | Left or Right: that ear loses the volume. Its side's sounds reach the other ear only, at about half strength (the head is in the way), so it is hard to tell where they come from. Surround speakers follow their ear; the centre and the subwoofer get the average |
| Ringing | A steady high whine at 4.5 kHz, swelling a little, never louder than about -29 dB (amplitude 0.035) |

The filter sits on the scene's Audio Listener, so it shapes the whole mix, and follows the listener to a new camera.
Every change glides over one audio buffer, so nothing clicks.

**Noises on the screen** (the arcs around the middle of the screen that show where footsteps and blows come from,
[Mobs 07 §5](../Mob/07-Senses-and-Noise.md#5-what-players-hear)) follow the character's ears:

- noises are heard from as far as the volume left allows: half the volume, half the distance. A deaf character hears
  no noise at all, and sees no arcs;
- with one ear deaf, the arcs lean toward the ear that hears, most of the way, and are wider. A sound from right
  beside the deaf ear seems to come from in front of or behind the hearing one, as it does for people deaf in one
  ear;
- what the character's eyes cannot see is never "in plain sight": with both eyes blind, or on the dark side of a blind
  eye, sources that the camera shows still get their arcs (*Hide Seen Sources* hides only what the character sees).

## 8. Cost

- **The Sight Screen**: one canvas. Its images are switched on only while they show; with the sight fine the canvas is
  switched off and the component does almost nothing.
- **Post-processing**: up to nine hidden global Volumes, named *Sight: Focus*, *Sight: Haze* and so on, each switched
  on only while its part shows. Depth of field costs the most, and its Bokeh mode (heavy blur, near blur) more than its
  Gaussian mode (far blur).
- **Double vision** draws the scene a second time with a camera of its own, at half the screen's resolution, while the
  two pictures are apart. The extra camera is off while they are together.
- **The hearing filter**: a few multiplications per sample, only while the ears are impaired.

## 9. Multiplayer and PvP

Only the player who controls the character sees and hears what its eyes and ears do. Other players see nothing
different, and a dedicated server runs none of it. The server decides when an episode starts and how bad it is; each
machine plays the tics of its copy of the character at its own moments. The tic's jolt and blink are the local
player's only, but everyone near hears it, and the server's creatures hear the server's copy.

The sight and the hearing are **presentation**, like Character Vision: a modified game client could leave them out.
The traits' effects on the character (critical chance, ability range, cast time, the actions they block) are part of
the character, not of the screen.

What the disabilities change in a fight (the ready-made ones are listed in
[Player 03](03-Status-Classes-Traits-XP.md#disabilities-drawbacks-that-give-points)):

- **Colour blindness**: red and green names and bars look alike, so an enemy can pass for an ally.
- **Short sight, poor eyesight, cataracts**: names past the readable distance cannot be read, and far enemies are
  shapes. **Long sight**: the opponent at sword's length is the blurred one.
- **A central blind spot**: whatever is under the crosshair is hidden.
- **Shaking eyes, vertigo, dizziness, nausea**: the picture is never where the aim is (§5).
- **Double vision**: which of the two is the real enemy?
- **Twitching eyelids, sneezes, coughs, retches**: the eyes shut at the worst moment.
- **Light sensitivity, glare**: fights in daylight wash out. **Night blindness**: fights at night go dark and grainy.
- **One blind eye**: a whole side of the screen is dark, and flanks come from there. Its arcs still show.
- **Loud tics**: a sneeze is heard 14 m away, a hiccup 6 m, a gasp 4 m. Hiding with allergies is hard.
- **Deaf**: no footsteps and no arcs. **Hard of hearing**: the arcs come late. **Deaf in one ear**: the arcs point the
  wrong way.
- **Reduce Camera Motion** leaves 35% of the motion: it eases motion sickness, not the fight.

## 10. Scripting

```csharp
// Your own source of sight (a potion, a spell, a cloud of smoke), for the local player.
// Each part shows the strongest of all sources; the same key replaces its own.
var sight = new InjuryVision();
sight.Include(new VisionEffect { farBlur = 0.4f, glare = 0.3f }, BodyPartSide.Center);
SightScreen.SetSight(this, sight);
SightScreen.ClearSight(this);
SightScreen.Kick(EpisodeTic.Stumble, 1f);                    // a jolt of the view (a punch, an explosion)

InjuryVision shown = SightScreen.Seen;                       // what is on screen right now (eased)
float metres = SightScreen.ReadableDistance;                 // how far names can be read (infinity: no limit, 0: blind)
Color seen = SightScreen.AsSeen(Color.red);                  // a colour as the local player's eyes see it
Vector3 p = SightScreen.ScreenPoint(Camera.main, worldPos);  // where a point is drawn, shaking included

// A character's disabilities (on any copy; only the local player's are shown and heard).
DisabilityEffects fx = DisabilityEffects.For(player);
fx.SetSight(key, BodyPartSide.Left, new VisionEffect(1f), 1f);          // the left eye blind
fx.SetHearing(key, 0.5f, 0.3f, 0f, BodyPartSide.Center);                // half as loud, a little muffled
float reach = fx.HearingRange;                                          // how far its ears reach (1 = normal)

GameSettings.SetReduceMotion(true);                          // GameSettings.MotionScale: 1, or 0.35 with it on
```

`SightScreen.SetSight` only shows anything on the machine it is called on: call it for the local player. On
**Disability Effects** (added to the player by the traits that need it), *Sight Strength* scales everything the
disabilities do to the sight, and *Change Volume* off leaves the player's hearing alone (no volume, filter or arc
changes).

## 11. With the other systems

- **Character Vision** ([Player 18](18-Character-Vision.md)): what your character cannot see at all is not drawn. The
  sight then changes how what it can see looks.
- **Injuries and illnesses** ([Player 13](13-Injuries-and-Treatment.md),
  [Player 16 §6](16-Illnesses-Falls-Sight-and-Saves.md)): eye injuries, concussions, fevers and the rest feed the same
  Sight Screen. The Health tab says what each one does to the sight.
- **Needs and sanity**: their screen effects are just above the sight and under the interface.
- **Death**: the sight is cleared while the character is dead; the death screen has its own picture.

## 12. Verification and limits

- **Tested outside Unity (pure C#, passing):** 42 tests. `SenseMathTests` (34) covers the colour mixing, how far the
  picture stays sharp, the blur settings, the readable distance, the eyelids, the shaking, spinning and swaying, the
  jolts of the tics, the aura and the floaters, the muffling filter, the ringing and where a sound seems to come from
  with one deaf ear. `SightSourcesTests` (8) covers how sources add up: sides, the strongest of each part, strength,
  colour blindness and the descriptions on the Health tab. A mutation check made 76 deliberate changes to that code;
  the tests catch every change that alters a result, and two changes cannot alter any. The tests also run in Unity's
  Test Runner (Edit Mode).
- **Compiled, not run in Unity:** the Sight Screen, the post-processing, the turn of the picture, double vision, the
  hearing filter, the nameplates, Player Hearing, the settings and the update tool compile cleanly against the Unity
  7000 API (editor, player and cluster define sets). The author did not run them inside Unity.
- **Limits:**
  - With post-processing off on the URP Renderer, blur and colour blindness do not show, and the Sight Screen cannot
    tell (§4).
  - A blind eye darkens nearly half of the screen. That is more than a real one-eyed person loses (the other eye still
    sees most of the view): it is made strong on purpose, so that the trait matters.
  - Double vision costs a second render at half resolution while the pictures are apart. The names over players and
    Screen Space - Camera canvases are not doubled.
  - Everything heard goes through the listener: music and interface sounds are quieter and muffled with the rest.
  - Tics happen at different moments on each machine. The server decides only when an episode starts and how bad
    it is.
  - Scripts that read the main camera's rotation from inside URP's camera-rendering events see the turned picture.
