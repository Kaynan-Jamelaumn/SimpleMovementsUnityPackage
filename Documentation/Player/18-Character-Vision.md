# Player 18: Character vision

Characters that your character cannot see are not drawn on your screen. A character is seen when a straight line from
your character's **eyes** reaches it with nothing solid in between: walls, rock, closed doors, terrain. It works like a
fog of war that follows your character's eyes, not the camera. An enemy round a corner stays hidden even when a
third-person camera could see over the wall.

The code is in `Essentials/Vision/CharacterVision.cs` (the component) and `Essentials/Vision/Core/VisionCore.cs` (its
rules, in plain C#). The menu item is in `CustomEditor/Vision/`, the tests in `CustomEditor/Vision/Tests/`.

## 1. Setup

Nothing to do. A **Character Vision** is created by itself when a game starts on a machine with graphics. It is not
created on a dedicated server.

- **To change the settings:** **Tools ▸ SimpleMovements ▸ Scene ▸ Create Character Vision (open scene)**, then select
  it. Put it in a scene that stays loaded (the City, or the Bootstrap scene); it keeps itself across scene changes and
  replaces the automatic one.
- **To go without it:** untick the component on the object you created. From code, set
  `CharacterVision.AutoCreate = false` before the first scene loads.

**What blocks sight** is the same as for the mobs' sight: colliders on **Combat Settings ▸ Obstacle Layers** (every
layer by default). Triggers never block, and characters never block. Closed dungeon doors block; their colliders switch
off when they open. Obstacle Layers also stop projectiles and beams and block the mobs' sight. Taking a layer out (for
glass, or an invisible wall) changes all of those.

## 2. How it decides

**The eyes** are at 90% of your character's height above its feet. This is the same height a mob's eyes have when its
profile sets no *Eye Height*.

**The points** tested on each character: its aim point (the chest, 70% of its height, unless it has its own aim
point), its head (90%), its middle (50%), both shoulders (70%, just inside the edges of the body as your eyes see it)
and its knees (25%). The character is seen when **any one** line is clear, so a shoulder showing past a corner is
enough. The point that saw it last is tried first. A character in plain sight therefore costs one line per check, and
one out of sight costs six.

**Who is hidden** depends on how they stand to you. These are the same relations as the target ring colours
([Player 09](09-Targeting-Party-Guild-Inspect.md#1-what-you-get-no-setup-needed)):

| Who | Ring | When out of sight |
|---|---|---|
| Your own character, and anything it carries or rides | | never hidden |
| Your party | green | never hidden |
| Allies: your guild and alliance, other players wherever they cannot fight you (the city, a safe zone), your team, an allied faction, your own summons | blue | never hidden |
| **Enemies**: anyone who can fight you here. That is every mob (or other character with a Combat Entity, such as an NPC given one) not of your team or of a friendly or neutral faction, peaceful or not; players in PvP areas; and your duel opponent | red | **hidden** (*Hide Enemies*, on) |
| **Neutral** characters: creatures of a faction neutral to yours | grey | shown (*Hide Neutral*, off) |
| Characters in another realm or dungeon run | | left alone (not this system's business) |

To keep a character always drawn (a town guard, a merchant, a pet), put it on the players' team or give it a faction
that is allied with the players' faction or neutral to it. The relations are the combat rules' own
(`CombatRelations.Get`). Character Vision does not decide them.

On top of that:

- **Sense radius.** Characters within 2 m of your eyes (measured to their body) are always seen, even round a corner or
  through a thin wall: you would hear them.
- **Memory.** A character that was seen stays drawn for 0.5 s after the last clear line, so it does not blink out when
  it steps behind a pillar. A character that comes into sight is shown at its next check, with no wait.
- **Sight range.** 0 (the default) means no limit: only walls, rock and terrain hide characters. Set a range and
  characters farther away are hidden even in the open.
- **Relations change.** A duel starting, a party forming or a PvP zone entered changes who is hidden within *Far
  Interval* (half a second by default).

**How often.** A character right by you is checked every 0.05 s. The time between checks grows with distance up to
0.5 s at 60 m and beyond. At most 48 lines are tested per frame. When more characters are near than that allows, their
checks are spread over the next frames, and no character is left waiting.

## 3. What is hidden, and what is not

Hidden while out of sight:

- every renderer of the character: body, armour, held weapons, effects that are part of it, and its **shadow**. This
  uses `Renderer.forceRenderingOff`, which only stops drawing;
- the [Player Highlights](09-Targeting-Party-Guild-Inspect.md#9-highlights-party-guild-alliance-and-duellists) glow,
  silhouette and ground glow on it. They are drawn on the same renderers or under the character. Your party is never
  hidden, so its silhouettes through walls stay;
- its **nameplate** ([Player 09 §8](09-Targeting-Party-Guild-Inspect.md#8-nameplates-of-other-players));
- **targeting**: a hidden character cannot be selected, a click passes through it to what is behind, the Cycle key
  skips it, and your current target is dropped once it has stayed out of sight for the memory time.

Not hidden, and still working:

- its **colliders**, scripts, AI, movement and hits. It can still hit you, and an area attack still hits it;
- its **sounds**: you can hear what you cannot see;
- its **animation**. While a character is hidden, its Animators (and legacy Animation components) are set to *Always
  Animate*, so it animates exactly as if seen: root motion still moves it and animation events still fire. Each one
  gets its own culling mode back when the character shows again, unless a script changed it meanwhile;
- **lights** it carries: a torch still lights the walls round the corner, as a real one would;
- projectiles and spell effects it creates in the world (not as its children);
- **world-space canvases** you add to characters yourself (a Canvas is not a Renderer). Hide them with
  `CharacterVision.Changed` (§6).

The renderers it switched off are the only ones it turns back on. A renderer that other code had already switched off
(a crafting view, the dungeon culler) is left alone. A hidden character's renderers are looked at again at its first
check a quarter of a second after the last look: about half a second at most with the default settings. Then a
renderer that something drew again is switched off again, gear gained while hidden is hidden too, and gear it dropped
is drawn again.

## 4. Settings

On the component (**Character Vision**):

| Setting | Range (default) | What it does |
|---|---|---|
| Hide Enemies | On/Off (On) | Enemies are hidden while out of sight |
| Hide Neutral | On/Off (Off) | Neutral characters are hidden while out of sight too |
| Sense Radius | 0 m and up (2) | Characters this close are always seen |
| Sight Range | 0 m and up (0 = no limit) | Characters farther than this are hidden even in the open |
| Memory | 0–5 s (0.5) | How long a character stays drawn after it was last seen |
| Near Interval | 0.02–1 s (0.05) | Time between two checks of a character right by you. Shorter: enemies coming round a corner appear sooner |
| Far Interval | 0.05–3 s (0.5) | Time between two checks of a character at *Far Distance* or farther |
| Far Distance | 1 m and up (60) | From this distance characters are checked only every *Far Interval* |
| Lines Per Frame | 1–512 (48) | Most lines of sight tested per frame |

Hide Enemies and Hide Neutral both off, or the component unticked: everything is drawn as usual.

**It is not a player option on purpose.** A player who could turn it off in a PvP game would see through walls. For a
single-player game you can add a toggle yourself: `CharacterVision.Instance.enabled = false` draws everything again.

## 5. Multiplayer, and what it cannot stop

It runs on each player's own machine, for that player's character only. The server and the other players are not
affected. It does nothing on a dedicated server.

It is **presentation only**. The server still sends each client the position of every nearby character, because
movement, combat and prediction need them. A modified game client could therefore draw everyone. Keeping hidden enemies
from ever reaching a client would need the server to decide visibility (a Fish-Net observer condition based on line of
sight). That is **not included**. It would cost the server a line test per pair of players several times a second.
Enemies would also appear later round corners on slow connections, and characters would be spawned and despawned on
clients all the time.

## 6. Scripting

```csharp
bool hidden = CharacterVision.Hides(enemy);            // hidden by this machine's character vision right now?
CharacterVision.Changed += (character, shown) =>       // hidden (shown == false) or shown again (true)
{
    if (character == myMob) myHealthBar.SetActive(shown);
};
CharacterVision vision = CharacterVision.Instance;     // null on a dedicated server
vision.hideNeutral = true;                             // settings can change while playing
vision.sightRange = 25f;
vision.enabled = false;                                // everything drawn again
Vector3 eyes = CharacterVision.EyeOf(PlayerLocator.Local);
```

`HiddenCount`, `WatchedCount` and `LinesLastFrame` are there for a debug display. Select the Character Vision object
during Play Mode to see, in the Scene view, a line from your character's eyes to every character it watches:
**green** seen, **yellow** out of sight but still drawn (memory), **red** hidden. The white sphere is the sense radius.

## 7. With the other systems

- **Dungeon Occlusion Culler** ([Rendering 01 §5](../Rendering/01-LOD-and-Occlusion-Culling.md#5-generated-dungeons))
  hides what the walls block from the **camera** and never touches characters. Hiding characters is left to Character
  Vision.
- **Invisibility** ([Player 15](15-Powers-Size-Invisibility-Mirage.md)): an invisible character stays invisible.
  The power switches its renderers off in another way, and Character Vision does not undo it.
- **Nameplates' Hide Behind Walls** (a camera line-of-sight test) still applies on top.
- **Mobs** see with the same line-of-sight rule (their eyes to your aim point or middle). With default eye heights,
  a mob you cannot see usually cannot see you either.

## 8. Verification and limits

- **Tested outside Unity (pure C#, passing):** `VisionCoreTests`, 18 tests. They cover who is hidden, the sense radius
  and sight range, the memory, the order in which points are tested, and how often characters are checked within the
  line budget with nobody left waiting. A walk past a wall on a flat map checks that a character is hidden only once
  fully behind the wall and the memory has run out. They are in `CustomEditor/Vision/Tests/` and also run in Unity's
  Test Runner (Edit Mode).
- **Run outside Unity on stand-in Unity types:** the component itself, in 17 scenarios:
  - an enemy behind a wall, then the wall removed;
  - friends, and neutral characters before and after *Hide Neutral* is turned on;
  - the sense radius, the memory and the sight range;
  - renderers switched off by other code are left alone;
  - a rider on a mount;
  - Animators and legacy Animation components;
  - characters despawned, or returned to a pool;
  - a new body;
  - turning the component off;
  - gear gained and gear dropped while hidden;
  - other realms, and characters your own character carries;
  - 100 characters within a line budget of 12;
  - one line per check in plain sight;
  - a shoulder round a corner;
  - destroying the component.

  The stand-ins only imitate Unity and are not shipped.
- **Compiled, not run in Unity:** the component, the menu item and the changes to the nameplates, the targeting and
  the dungeon culler compile cleanly against the Unity 7000 API (editor, player and cluster define sets). The author
  did not run them inside Unity.
- **Limits:**
  - An enemy appears up to one check after it comes into sight: 0.05 s close by, with the defaults.
  - Lines use the physics positions of the last physics update.
  - Your own scripts that react to `OnBecameInvisible` see hidden characters as unseen.
  - In the Scene view during Play Mode, hidden characters are missing too: `forceRenderingOff` applies to every camera.
