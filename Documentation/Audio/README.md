# Sound

Music, the sound of places, the voices of creatures, steps, doors and traps. **Everything makes a sound by itself**: put the package in, press
Play, and a crypt sounds like a crypt. This page says how to choose other sounds.

All music and sounds that come with it were made for this package by a small synthesizer program. They are original, so there is nothing to
license; replace them with recordings of yours wherever you like.

## 1. I want to…

| I want to… | Where |
|---|---|
| listen to everything there is | **Tools ▸ SimpleMovements ▸ Scene ▸ Sounds…** |
| switch a part off (no fight music, no echo, silent mobs) | the switches at the top of that window |
| give a dungeon my own theme song | **Dungeon Studio ▸ Sound** ▸ *New* ▸ *Everywhere* ▸ **Own**, then drag your song into *Music* |
| have a floor, or cave floors, sound different | the same page ▸ *Floors That Sound Different* ▸ **Add Floors**; caves: *In Caves* |
| give a room a mood (boss, library, chapel…) | the same page ▸ *The Mood Of Rooms* ▸ **Own** beside the room |
| change the music of fights and of the boss | the same page ▸ *Fights* |
| have other doors, chests, traps in one dungeon | the same page ▸ *Doors, Chests, Traps* |
| choose sounds for the biomes of my world | **Tools ▸ SimpleMovements ▸ Scene ▸ Add World Sounds** ▸ **Own** beside a biome |
| choose music for the city, or per zone ring | **Realm Audio** (Tools ▸ SimpleMovements ▸ Scene ▸ Create Realm Music) |
| give a mob a voice | nothing to do when its name says what it is; else **Character Sounds** ▸ *Voice* on its prefab |
| make a voice for a kind of creature | Create ▸ SimpleMovements ▸ Audio ▸ **Creature Voice** |
| use my own steps for the player | **Player Movement Audio** on the player: a filled list is used, an empty one takes the package's |
| say that a floor of mine is wood | **Sound Ground Tag** on it (or call its material "Wooden Floor") |
| have a place of my own sound special | **Audio Area** ▸ *Soundscape* (a sphere, a box or a cylinder) |

**Own** always makes a copy of what is heard now, beside your dungeon, and opens the way to change it. The package's own files stay as they are, so
an update never takes your changes away.

## 2. Soundscapes

A **Soundscape** (Create ▸ SimpleMovements ▸ Audio ▸ Soundscape) is what a place sounds like. Every part is optional:

| Part | What it is |
|---|---|
| **Music** | one piece, or several that follow each other. *Quiet*: seconds of silence between two pieces |
| **Silence** | no music here although there is some around: what the boss room does until the fight begins |
| **Ambience**, **Along With It** | loops: wind, water; a fire on top |
| **Scattered** | sounds now and then from somewhere around the player: drops, creaks, an owl. How often, how far away, how high |
| **Echo** | small room, hall, cathedral, cave… Things in the world echo; music and menus do not |
| **Fade** | seconds in which it takes over |

Several apply at once, and **each part comes from the nearest place that has it**. A kitchen with nothing but a fire keeps the dungeon's song.

```
fight or boss  >  room  >  floor  >  dungeon  >  realm music  >  the biome
```

A song that was interrupted (by a fight, by a rest) goes on where it was.

## 3. Dungeons

What is heard, from the first that fits:

1. **A boss is after you:** *Against The Boss*. **Mobs are after you:** *In A Fight*. It goes on for 7 seconds after the last one.
2. **The room** you have been in for a moment: boss, guardian and throne rooms fall silent; treasure rooms shimmer; rest rooms, shrines, libraries,
   prisons, crypts, laboratories, gardens, kitchens, nests and trap rooms have their own mood.
3. **The floor**: your own list first; then flooded, molten, overgrown, dark and frozen floors; then cave floors.
4. **The dungeon**: each of the 17 kinds has a theme song, an air, sounds from around and an echo of its own.

Doors sound like what they are made of: iron in fortresses, prisons and forges, stone in crypts, temples and ice, wood elsewhere. Gates, secret doors,
locks, chests, levers, plates, barrels, urns, spikes, fire jets, blades, darts, teleporters and altars sound, too. A door with clips of its own
(*Open Sound*, *Close Sound*) uses those.

Mining caves are dungeons as well: their profile has the same **Sounds**.

## 4. The open world

The biome under the player decides, by its **name** (Forest, Dunes, Swamp, Snowy Peaks…), else by its temperature and moisture. Each landscape sounds
different by night (*Day Night Cycle*). Near the sea the waves come on top. Rain, wind and thunder are the Weather System's.

## 5. Creatures

A mob without *Character Sounds* gets a voice when a player comes near:

- by a **word in its name**: *Forest Wolf* is a Beast, *Bone Dragon* a Dragon. The Sounds window ▸ *Creatures* says which voice a name gets;
- else by its **size**: Small, Beast or Giant. A peaceful one that nothing fits stays silent.

It calls now and then, when it notices somebody, when it attacks, is hurt and dies, and its steps are heard on what it walks on. A large one
sounds deeper than a small one of the same kind. These are sounds only: what mobs *hear* is the noise system ([Mobs 07](../Mob/07-Senses-and-Noise.md)).

There are 14 voices: Beast, Bird, Demon, Dragon, Ghost, Giant, Golem, Human, Insect, Reptile, Skeleton, Slime, Small, Zombie.

## 6. In code

```csharp
// This place sounds like that until I say otherwise (a cutscene, a shop, a boss of your own):
Soundscapes.Set(this, scape, Soundscapes.Script);
Soundscapes.Clear(this);

GameAudio.Play(clip, position);                  // any sound at a place
SoundLibrary.Play(ThingSound.Coins, position);   // one of the package's
SoundManager.Instance.PlayMusic(song);           // directly: until a soundscape changes
```

Numbers for the importance: World 10, Realm 15, Dungeon 30, Floor 40, Room 50, Audio Areas 60, Fight 70, Boss 80, Script 100.

| File (`AudioSystem/`) | What it does |
|---|---|
| `Soundscape`, `Soundscapes` | what a place sounds like, and which one is heard |
| `FadingTrack` | goes over from one piece to the next with two sources |
| `SoundLibrary`, `SoundSet`, `CreatureVoice` | the package's sounds and how they are found |
| `SoundAround` | the open world, fights, voices for mobs: runs by itself |
| `SoundGrounds` | what the ground is made of |
| `Procedural/Dungeon/Config/DungeonSoundTable`, `Runtime/DungeonSounds` | the sounds of a dungeon |

**Multiplayer:** every machine plays what its own player hears; nothing is sent. A dedicated server plays nothing.

**Volume:** music follows the *Music* slider, ambience and scattered sounds *Ambient*, everything else *SFX*.

## 7. Troubleshooting

| What | Why |
|---|---|
| No sound at all | the scene needs one **Audio Listener** (on the camera); look at *Mute Audio* in the Game view and at the sliders in the settings menu |
| A dungeon plays Realm Audio's *Dungeon Music* no longer | the dungeon's own sounds come first. Give them to its table, or switch *Dungeons* off in the Sounds window |
| A mob sounds wrong | its name has a word of another voice: set *Voice* in **Character Sounds** on its prefab |
| Mob says nothing | it is peaceful and no voice fits, or *Creatures* is switched off |
| Steps sound like stone on wood | put a **Sound Ground Tag** on the floor |
| Everything echoes too much | *Echo* in the Sounds window, or the *Echo* of the soundscape |
