# Terrain 13 — Weather

**Scripts** (`Procedural/World/Weather/`): `WeatherSystem.cs` (+ `.Effects.cs`, `.Storms.cs`), `WeatherModel.cs`
(`WeatherModel`, `WeatherClimateSampler`), `WeatherTypes.cs` (`WeatherType`, `WeatherState`, `BiomeWeather`, presets),
`WeatherEvents.cs` (lightning and tornadoes), `WeatherText.cs` (names and warnings); what one sees and hears:
`WeatherView.cs`, `WeatherSky.cs`, `WeatherLens.cs`, `WeatherBodies.cs`, `WeatherStormView.cs`, `WeatherCover.cs`,
`WeatherNoise.cs`, `WeatherSounds.cs`; shaders in `Resources/`; editor
`CustomEditor/TerrainGenerator/WeatherSystemEditor.cs`; tests `CustomEditor/TerrainGenerator/Tests/WeatherSystemTests.cs`.

**Status:** Implemented as a **runtime layer**. It does **not** change terrain shape, erosion, water bodies, biome
layout or object placement. What it does to the land is visual (wet, snowy) through shader globals. It is optional:
add a `WeatherSystem` component to any object of the World scene.

---

## 1. Concept

Weather is the *short-term* state of the atmosphere (rain now, sun in ten minutes); climate is the *long-term*
average (this place is usually wet). Here:

- **Climate** (static) = the world's temperature/moisture fields + each biome's ideal climate + altitude.
- **Weather** (changes over time) = a deterministic function of **position, time and climate**:
  large **weather systems** drift over the world with the prevailing wind, growing and fading; storm cells, gusts, fog
  banks and heat build up inside them.

Same seed + same weather time → same weather, everywhere. `WeatherSystem.SampleWeather(position, time)` works for any
place and time (forecasts, NPC logic, save/load).

## 2. Weather types and state

`WeatherType`: Clear, Cloudy, Windy, Mist, Fog, Rain, Thunderstorm, Hail, Snow, Blizzard, Sandstorm, HeatWave, Tornado.

`WeatherState` holds each kind's strength (0–1): Clouds, Rain, Snow, Hail, Thunder, Dust, Fog, Mist, Heat, Tornado,
plus WindSpeed (u/s), WindDirection, Temperature (°C), Humidity, derived Visibility, and `Type` = the most dramatic kind
clearly present (a tornado over its storm, a blizzard over plain snow, …).

## 3. Weather system diagram

```mermaid
flowchart TD
    subgraph CLIM["Climate at the viewer (WeatherClimateSampler)"]
        C1["5 samples around the viewer (centre ×4)<br/>biome at each: ideal T/M, flatness, BiomeWeather multipliers"]
        C2["world climate: ClimateGenerator + TerrainClimate"]
        C3["T, M = lerp(world, biomes, Biome Influence 0.75)"]
        C4["altitude cooling (snow line)"]
        C1 --> C3
        C2 --> C3
        C3 --> C4
    end
    subgraph MODEL["WeatherModel.Evaluate(x, z, time, climate, hour)"]
        M1["drifting noise fields:<br/>systems, regime, convection, gusts,<br/>heat, fog, mist, hail, tornado"]
        M2["clouds & precipitation<br/>(wetter places rain with weaker systems)"]
        M0["sandstorm instead of rain<br/>(dry & warm)"]
        M3["rain or snow by the temperature of the air<br/>(night, rain and afternoon sun in it)"]
        M4["thunder (warm & wet), hail (strong showers),<br/>blizzard (snow + squalls), heat wave (hot & clear),<br/>fog (humid & calm), mist (lowlands, mornings),<br/>tornado (strong storm over flat warm land)"]
        M5["wind, temperature °C, humidity"]
        M1 --> M2 --> M0 --> M3 --> M4 --> M5
    end
    subgraph SYS["WeatherSystem (every frame)"]
        S1["every 0.5 s: target = SampleWeather(viewer)<br/>(or forced weather)"]
        S2["current = Blend(current, target, dt / Transition Seconds)"]
        S3["WeatherChanged event when the type settles"]
        S4["Accumulate: ground wetness, snow cover (melts when warm)"]
        S5["What one sees and hears (§5): rain, snow, hail, sand,<br/>clouds, fog, light, lightning, tornado, the camera's glass,<br/>breath and splashes on the players, wind zone, sounds"]
        S6["Shader globals: _SMWeatherWetness, _SMWeatherSnow, _SMWeatherRain,<br/>_SMWeatherSky, _SMWeatherArea, _SMSnowCaps, _SMSnowLine"]
        S1 --> S2 --> S3
        S2 --> S4 --> S6
        S2 --> S5
    end
    C4 --> M1
    M5 --> S1
    S6 --> SH["Terrain, grass, trees, stones, painted ground: wet, snow<br/>Water: rings of the rain, a clouded sky"]
```

## 4. The model in detail (`WeatherModel.Evaluate`)

All fields are gradient noise moving along the wind: `noise((x − wind·drift) / scale)`, with
`drift = time × Drift Speed`.

| Quantity | Formula (simplified) |
|---|---|
| Systems | `0.65 · fbm(size) + 0.35 · fbm(0.7·size, rotated 35°, slower)`, contrast-stretched |
| Rain threshold | `lerp(0.8, 0.5, moisture) − 0.16·(regime − 0.5) − precipitation adjustments` |
| Clouds | `smoothstep(threshold − 0.3, threshold, systems)` |
| Precipitation | `smoothstep(threshold, threshold + 0.2, systems) × biome × global multipliers` |
| Sandstorm | in dry, warm places a strong system raises sand **instead of** rain (never both); only a long wet spell brings the rare desert rain |
| Air (°C) | `Celsius(T) − (9…3 by moisture)·night − 4·precip + 4·sunny afternoon` (+ 5·heat wave) |
| Snow share | `1 − smoothstep(−2.5 °C, 1.5 °C, air)`: rain and snow go by the real temperature of the air |
| Thunder | `precipitation × convection × warmWet × biome (+30 % afternoons)` |
| Hail | in strong showers with or without thunder, where it is neither freezing nor hot |
| Wind (u/s) | `1.5 + 5·gusts + 7·clouds·systems + 4·altitude + 9·thunder + 7·breeze (+14 dust, +11 blizzard, +10 tornado)` × Windiness × biome; above 24 it grows ever slower (38 at most) |
| Gust (0–1) | runs over the land with the wind, about one every 13 seconds; leaves, rain, sounds, the camera and the shoves on players follow the same one |

**Temperature.** The 0–1 climate temperature is not a straight line in °C: 0 = −25, 0.37 = 0 (freezing), 0.5 = 14 (a
mild, temperate place), 0.65 = 22, 0.85 = 34, 1 = 42 (`WeatherModel.Celsius`).

**Day cycle** (`Time Of Day` 0–24 or −1 = off): misty mornings, warmer and stormier afternoons, colder nights (most of
all where the sky is dry).

**Biome multipliers** (`BiomeWeather`, 0–3 per kind): above 1 they also *widen* the climate window that allows the kind
(a Desert preset on a mild biome still gets sandstorms), below 1 they only scale it down. Presets: From Climate,
Temperate, Grassland, Desert, Tundra & Snow, Rainforest, Swamp & Wetland, Mountains, Coast, Always Calm.

### 4.1 What the biomes get

Measured with the default settings (Biome weather *From Climate*, a day of 24 minutes, 30 places). A shower lasts about
3 minutes, a thunderstorm or a blizzard 2–3, a sandstorm 5, a heat wave 5–7, the pass of a tornado 1–2.

| Biome | Air (night … day) | Share of the time |
|---|---|---|
| Tundra, Glacial | −34 … −16 °C | snow 12 %, blizzard 7–10 %, windy 10–17 % |
| Mountain | −20 … −5 °C | snow 11 %, blizzard 11 %, windy 20 % |
| Highland Forest | −4 … 9 °C | rain 13 %, snow 9 %, blizzard 6 %, fog and mist 12 % |
| Forest | 3 … 17 °C | rain 21 %, thunderstorm 4 %, hail 2 %, fog and mist 12 % |
| Grassland | 6 … 20 °C | rain 17 %, thunderstorm 3 %, hail 1.5 %, tornado 0.4 % |
| Swamp | 12 … 23 °C | rain 28 %, thunderstorm 8 %, hail 3 %, fog and mist 15 %, tornado 2 % |
| Beach | 13 … 26 °C | rain 18 %, thunderstorm 5 %, tornado 1 % |
| Jungle | 25 … 38 °C | rain 27 %, thunderstorm 9 %, fog and mist 13 %, heat wave 4 % |
| Desert | 21 … 38 °C | sandstorm 13 %, heat wave 8 %, rain 2 % |

## 5. What the player sees and hears

Everything here is made at runtime, without any asset, in the **Universal Render Pipeline** (Unity 6 and 7).

**Rain, snow, hail, sand, leaves** (`WeatherView`). One mesh of many small squares is drawn for every kind of weather;
the graphics card puts them into a box around each camera that repeats in all directions. So it is as dense at 20 m as
at 2 m, stays where it is in the world while the player runs, and costs the CPU nothing per drop. Farther away whole
curtains of rain and snow hang in the air. Everything leans with the wind and its gusts. Drops burst on the ground and
leave rings on water, hailstones bounce and lie for a moment, sand and powder snow run along the ground.

**Never through a roof** (`WeatherCover`). A map of what lies under the open sky around the camera (half a metre per
square, 31 m far, about 150 rays a frame) ends every drop on the first thing it meets: a roof, a bridge, a rock, water.
*Cover Layers* says what counts; characters and loose objects never do. Under a roof it is dry, the sounds are lower
and duller, and the glass of the camera dries.

**The sky** (`WeatherSky`). Clouds that drift with the wind close over the scene's skybox, light grey for snow, nearly
black for a thunderstorm. Fog, falling snow and sand also hide the sky, not only the land. Sun, ambient light, fog and
reflections follow, by day and by night.

**The camera's glass** (`WeatherLens`, main camera only). Drops that bend the picture and run down, melting flakes,
frost that grows in from the corners when it is freezing (or when the *body* is), sand, shimmering heat, a colder or
warmer picture. *Camera Effects* sets how much; 0 switches it off. Not in VR.

**On the players** (`WeatherBodies`). Breath in the cold, rain that bursts on head and shoulders, wet clothes that drip
for half a minute, and snow, spray or dust thrown up by every step. For all players near the camera.

**Storms** (`WeatherEvents`, `WeatherStormView`). When and where lightning strikes and a tornado passes is worked out
from the seed and the weather's clock, so **every machine sees the same bolt at the same place**. A bolt has branches and
two or three strokes, lights up the land from where it is, and thunder follows after the time sound needs. The tornado
is a snaking funnel that carries leaves and dust and pulls on rigidbodies. In a gale the picture is buffeted a little,
near a tornado or a strike it shakes (the aim does not move; *Reduce Camera Motion* in the player's settings tones it down).

**The land.** Rain makes the package's terrain, grass, trees, stones and painted ground darker and glossier, snow
whitens them from the top, water mirrors the grey sky instead of a blue one and shows the rings of the drops. Under roofs
and bridges near the camera the ground stays dry. Models with other shaders (houses, for example) stay as they are.

**Sounds.** Rain, wind, hail, sand, the roar of a tornado, near and far thunder and the crackle before a strike are made
in code (*Built In Sounds*). A clip of your own in the Audio section replaces the built-in one.

**On the HUD.** The weather panel at the top right and the strip of active statuses:
[Player 11 — Player HUD](../Player/11-Player-HUD.md).

**Without URP** (or with a material of your own in *Materials*) particle systems draw rain, snow and dust as before; they
stop while the player is under a roof.

## 6. Interactions

| With | Interaction | Direction |
|---|---|---|
| Climate | world temperature/moisture + terrain climate + altitude | climate → weather |
| Biomes | ideal climate, flatness (landform), multipliers | biome → weather |
| Terrain, grass, trees, stones, painted ground | wet (rain, hail, snowmelt), settled snow, permanent snow caps; dry under roofs near the camera | weather → shader |
| Water | rings where the rain hits, and the clouded sky in its reflection. Rain doesn't raise lakes or rivers, and waves keep the size of their look | weather → shader |
| Vegetation | the Wind Zone makes trees/wind-aware shaders sway; the world's painted trees and grass follow the wind's direction and strength (*Grass, Trees & Wind → Follow The Weather*) | weather → objects |
| Snow | `snowCover += dt × (snow × 0.004 − melt × 0.004 − rain × 0.006)`, melt ∝ temperature | — |
| Snowmelt | melting snow adds to ground wetness | — |
| Erosion | **none** (erosion uses the static climate rainfall) | — |
| Physics | tornado pushes rigidbodies (swirl, pull, lift), `Tornado Force` | weather → objects |
| Dungeons | `DungeonSession` disables the WeatherSystem while inside | — |
| Players | statuses (Soaked, Chilled, Heatstroke...), body heat, gusts, tornadoes, lightning: **Player Weather Effects** ([21](21-Weather-Players-Day-Night.md)), added by itself with *Affect Players* | weather → players |
| Spawning | mobs, world portals and loot only in / never in some weathers ([21](21-Weather-Players-Day-Night.md) §4) | weather → spawning |
| Day and night | the **Day Night Cycle** sets Time Of Day and darkens the light through Lighting Effects ([21](21-Weather-Players-Day-Night.md) §3) | clock → weather |

Ground wetness per second: `+ rain × 0.02 + hail × 0.01 − (0.003 + 0.01·heat + 0.003·warm) × (1 − rain)`.

## 7. Configuration

| Variable | Default | Increase | Decrease |
|---|---|---|---|
| Terrain Generator / Viewer / Sun | auto | — | — |
| Affect Players | on | — | off: only something to look at (unless *Player Weather Effects* is on the object) |
| System Size | 2500 | weather covers wider areas, lasts longer | patchier |
| Drift Speed | 4 u/s | changes faster | longer spells |
| Weather Time Scale | 1 | faster weather | slower |
| Precipitation / Windiness | 1 / 1 | wetter / windier world | drier / calmer |
| Biome Influence | 0.75 | biome decides more (desert always dry) | world climate decides |
| Climate Sample Radius | 60 | smoother change at borders | sharper |
| Transition Seconds | 12 | slower transitions | abrupt |
| Allow Tornadoes | on | — | — |
| Start Time | 0 | different starting weather | — |
| Time Of Day | −1 | set by the Day Night Cycle (21 §3) | — |
| Max Particles | 8000 | thicker rain, snow, hail and sand | cheaper: 4000 = half as much. Players choose their own share on top (*Settings ▸ Graphics ▸ Weather Effects*) |
| Effect Radius | 35 | particle systems only (no URP): wider | — |
| Cover Layers | all but Ignore Raycast and UI | what keeps rain and snow out | leave out layers of invisible volumes |
| Fog Effects / Max Fog Density | on / 0.03 | thicker fog | — |
| Sky Effects | on | — | off: the sky stays as the scene has it |
| Camera Effects | 1 | more drops, frost and shaking | 0 = none |
| Lighting Effects, Lightning Bolts, Max Lightning / min | on, on, 8 | more flashes | — |
| Wind Zone | on | — | — |
| Ground Effects / Ground Effect Radius | on / 400 | wet/snow visible farther | local only |
| Snow Caps | on | permanent snow above the snow line | — |
| Tornado Force | 40 | stronger pushes | 0 = off |
| Built In Sounds | on | — | off: silent where no clip is assigned |
| Materials, audio clips, volume | optional | — | — |

## 8. Performance

One weather evaluation = a handful of biome lookups + ~15 noise calls, done every 0.5 s. What is drawn is at most about
ten draw calls per camera; the graphics card's cost grows with *Max Particles* and the player's *Weather Effects* setting
(Medium: about 60 % of the pieces, Low: 30 % and simpler clouds). The map of roofs costs about 150 rays a frame. No
per-chunk cost.

## 9. Debugging

The Weather System inspector shows the live state in Play mode, buttons to **force** any weather and to call
**lightning**, a **1-hour forecast** at the viewer and a **weather map** around it. The TerrainGenerator inspector's Weather section summarizes
typical weather per biome (`WeatherModel.TypicalWeather`).

| Symptom | Cause | Fix |
|---|---|---|
| Never rains | biome moisture low, Precipitation 0, biome multipliers 0 | inspector forecast; presets |
| Snow in the desert | Biome Influence low while world climate is cold | raise Biome Influence |
| Ground stays wet far away | Ground Effect Radius 0 (everywhere) | set a radius |
| No wet/snow effect | a shader that is not the package's, Ground Effects off | — |
| It rains into the house | the roof has no collider, or its layer is not in Cover Layers | add a collider, include the layer |
| No rain near a big invisible box | a collider above the player counts as a roof | make it a trigger, or take its layer out of Cover Layers |
| Rain is seen but the sky stays blue | Sky Effects off, or no Universal Render Pipeline | — |
| The player's own drops and frost are too much | Camera Effects | lower it (0 = none) |
| Weather continues in a dungeon | a custom script re-enables it | leave world systems alone while `DungeonSession.InDungeon` |
