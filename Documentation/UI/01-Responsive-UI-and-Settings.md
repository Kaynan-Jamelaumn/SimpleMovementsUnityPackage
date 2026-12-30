# 01 — Responsive UI and Settings

How every canvas fits the screen, how players change the size of the UI, and what each option of the settings menu
changes. The code is in `Essentials/UI/Responsive/` (scaling), `Essentials/Settings/` (graphics settings) and
`Essentials/UI/PauseMenu/` (the menu).

## 1. The scaling rule

Every **root, screen-space canvas with a Canvas Scaler** gets a **Responsive Canvas** component in Play Mode. It
applies one rule: the whole layout the canvas was made for is always on the screen, whatever the screen's size or
shape. The rule then scales the canvas by the player's UI scale (§2).

| The canvas was made with | What happens in Play Mode |
|---|---|
| **Scale With Screen Size** | Keeps its reference resolution, but the Screen Match Mode becomes **Expand**. The canvas scales by the smaller of width ÷ reference width and height ÷ reference height, so nothing is cut off. On a screen narrower than the reference (4:3, 16:10 for a 16:9 layout) the UI is a little smaller than with *Match Width Or Height*; on a wider screen (ultrawide) the extra width is free room at the sides. |
| **Constant Pixel Size** | Fixed pixels are tiny on a 4K screen and cut off in a small window. The canvas becomes *Scale With Screen Size* with a reference of 1920×1080 ÷ its Scale Factor, so it looks exactly as made on a 1920×1080 screen and grows or shrinks with other screens. |
| **Constant Physical Size** | Left alone (made for real-world size). |

Not touched: world-space canvases, nested canvases (their root canvas scales them), canvases without a Canvas
Scaler, and canvases set to Keep As Made (§4).

**When it applies.** Canvases made by the package's UI code (`UITheme.Canvas`) get the component when they are made. A
small helper object, *Responsive UI* (kept between scenes), finds every other canvas: scene canvases, prefabs, other
packages' UI. It looks once the first scene has loaded, again on every scene load, and every 2 seconds after that. It
only acts in Play Mode and in builds, so scenes are never changed while you edit them. It does nothing on a dedicated
server (batch mode).

The Canvas Scaler's own values are remembered. Switching the canvas to Keep As Made, or removing the component, puts
them back. If other code sets the scaler later, its new values become the design that the rule follows.

## 2. UI scale

**Settings ▸ Interface ▸ UI Scale**: the size of every menu and the HUD, from **70% to 150%** in steps of 5%
(100% = as made). The change applies when you let go of the slider, so the window does not resize under the mouse
while you drag. With the keyboard or a gamepad, each step applies at once. **Reset UI Scale** returns to 100%.

A UI scale of 150% divides each canvas's reference resolution by 1.5, so everything is drawn 1.5 times bigger. Code
can set any value from 50% to 200% (§7).

## 3. Windows that fit the screen

A large UI scale or a small game window can make a window bigger than the screen. **Window Fit** (`UIWindowFit`)
keeps windows usable:

- **Shrinks** a window that is bigger than the room left, down to 40% of its size. It only ever shrinks: a window
  that fits keeps the size and place it was made with, and goes back to them when there is room again.
- **Moves it back inside** the screen's *safe area* (notches and rounded corners on phones) when part of it is
  outside, with a margin of 12 canvas units. A window taller than the screen keeps its top on the screen.
- Moving or scaling the window from code (dragging, an opening animation) still works: the new place and size become
  the window's own.

Which panels get it:

- every window made by `UITheme.Window` (the inventory, crafting stations, merchants, the pause and settings menus…);
- on responsive canvases, any panel that looks like a window: anchored to the middle of its parent, at least 320×200
  canvas units, and not placed by a Layout Group. The Responsive Canvas looks for these under the canvas and under
  full-screen holders (backdrops) up to two levels down.

You can also add **Add Component ▸ UI ▸ Window Fit** to any panel yourself. Its settings: **Margin**, **Shrink To
Fit**, **Keep Inside**.

## 4. Keeping a canvas as made

Add **Add Component ▸ UI ▸ Responsive Canvas** to the canvas in the editor and set **Mode** to **Keep As Made**. The
helper never changes a canvas that already has the component, so its Canvas Scaler stays exactly as you set it up.
**Fit Windows** (on by default) turns off the automatic Window Fit for the panels of a responsive canvas. Windows made
by `UITheme.Window` keep theirs.

## 5. The settings menu

Open the pause menu (Escape, or Start on a gamepad), then **Settings**. The sidebar has a page for each category,
**Reset All Settings** and **Back**. Every change is saved at once and applied without a restart.

### 5.1 Interface

| Option | Choices | What it does |
|---|---|---|
| UI Scale | 70%–150% | §2 |
| Reset UI Scale | – | Back to 100% |
| Reduce Camera Motion | On/Off (Off) | The shaking, spinning and jolting of the view that the character's eyes and body cause (shaking eyes, vertigo, dizziness, hiccups, sneezes) drop to about a third, as do the buffeting of a gale and the shaking near a tornado or a lightning strike, and the static and a migraine's shimmer change more slowly. For players prone to motion sickness. It never removes them: it is not a way out of a disability ([Player 19](../Player/19-Sight-and-Hearing.md)) |

### 5.2 Audio

| Option | Default | Plays through |
|---|---|---|
| Master Volume | 75% | Everything |
| Music Volume | 75% | Music |
| Effects Volume | 75% | Sound effects |
| Ambient Volume | 50% | Ambient sounds |
| Voice Volume | 80% | Voices |

When the scene has a **Sound Manager**, the sliders go through it. Otherwise they set the exposed parameters
`MasterVolume`, `MusicVolume`, `SFXVolume`, `AmbientVolume` and `VoiceVolume` of the Audio Mixer assigned to
**Pause Menu Settings ▸ Master Mixer**, in decibels (0 dB at 100%, −80 dB at 0%). Sounds played through the package's
`GameAudio` follow the sliders even without a mixer.

### 5.3 Graphics

The **Graphics** page scrolls. Options at their defaults leave the project exactly as you made it, with one
exception: Anti-Aliasing On adds SMAA when the project has no anti-aliasing at all.

"Main camera" below means every game camera tagged **MainCamera** that draws to the screen, including cameras
spawned later (each player's camera). "URP asset" means the active Universal Render Pipeline asset: the quality
level's own, or the one in Project Settings ▸ Graphics.

| Option | Choices (default) | What it changes |
|---|---|---|
| Quality | Your quality levels (Project Settings ▸ Quality) | Switches the quality level. The options below are applied again on top of the new level's own values. |
| Resolution, Fullscreen | – | The screen mode |
| VSync | On / Off (On) | Waits for each screen refresh. On desktop platforms Unity ignores the FPS limit while VSync is on. |
| FPS Limit | 30, 60, 120, Unlimited (60) | `Application.targetFrameRate` |
| Show FPS | On / Off (Off) | A frame-rate counter |
| Brightness | 20%–200% (100%) | An exposure change of the whole image: 50% is one stop darker, 200% one stop brighter. It is a hidden global Volume (Color Adjustments ▸ Post Exposure) with a very high priority, so it works in every scene, together with the weather and day-night lighting. While it is not 100% it **replaces** any Post Exposure your own Volumes set, and it turns on post-processing on the main camera. At 100% it is switched off and nothing changes. |
| Render Scale | 50%–150% (100%) | Multiplies the URP asset's own Render Scale (the resolution the 3D image is drawn at). Below 100% is faster and softer; above 100% is sharper and slower. |
| Shadows | Off, Low, High (High) | **Off**: the main camera draws no shadows. **Low**: the URP asset's shadow maps at half resolution (not below 256). On URP versions where the shadow distance is on the URP asset (before Unity 7000), Low also halves the distance. From Unity 7000 that distance is no longer on the asset, so Low there only lowers the resolution. **High**: as made. |
| Motion Blur | On / Off (On) | **On**: as made (your Volumes' Motion Blur, if any). **Off**: a hidden Volume sets Motion Blur intensity to 0. |
| Anti-Aliasing | On / Off (On) | **On**: as made; when the project uses no anti-aliasing at all (no MSAA, none on the camera), SMAA is added to the main camera. **Off**: MSAA off on the URP asset and the camera, and no post-process anti-aliasing on the main camera. |
| Level of Detail | Low, Medium, High, Ultra (High) | The distance at which LOD Groups switch to simpler models: the quality level's own **LOD Bias** × 0.5 / 0.75 / 1 / 1.5. **Low** also sets **Maximum LOD Level** to at least 1, so LOD Groups never draw their full-detail level (LOD 0). Unity's Mesh LOD (6.2+) uses its own *Mesh LOD Threshold* in the Quality settings, which this option does not change. The same factors apply to the distances and the detail of the package's [grass](../Rendering/02-Grass.md#6-grass-field-the-players-options-and-the-numbers) and [trees](../Rendering/03-Trees.md). |
| Render Distance | 100–3000 m | The main camera's far plane. Until the player moves this slider, the cameras keep the far plane they were made with. |
| Occlusion Culling | On / Off (On) | **Off** turns off the main camera's baked occlusion culling and the generated dungeons' wall culling (see [Rendering](../Rendering/01-LOD-and-Occlusion-Culling.md#5-generated-dungeons)), and draws [grass](../Rendering/02-Grass.md#73-occlusion) and [trees](../Rendering/03-Trees.md) that are hidden behind something too. **On**: as made. GPU occlusion culling is a project setting of the URP asset, which this option does not change. |
| Water Quality | Low, Medium, High (High) | The package's two water shaders. **Medium**: waves only as fine as the mesh, no refraction, one layer in the light net and the caustics, no wind streaks, crest foam less torn, no light beams under water. **Low**: also no large lighter and darker areas, no light net, caustics, reflection probe, sun shadows and lamps on the water, and one layer of ripples. |
| Water Waves | Off, Simple, Medium, Full (Full) | How many [wave variations](../../PaintedTerrain/README.md#the-looks-of-the-water) are computed: none, two plain waves, the first three, all six. Swimming always uses the still level, so players of one game may differ. |
| Grass | Low, Medium, High (High) | See [Grass](../Rendering/02-Grass.md#6-grass-field-the-players-options-and-the-numbers) |
| Trees and Leaves | Low, Medium, High (High) | See [Trees](../Rendering/03-Trees.md) |
| Weather Effects | Low, Medium, High (High) | How many drops, flakes, grains of sand and leaves are drawn (Medium about 60%, Low about 30%), and on Low plainer clouds and fewer splashes on the players. See [Weather](../Terrain/13-Weather.md#5-what-the-player-sees-and-hears) |
| Wind Animation | Off, Simple, Full (Full) | How the wind moves grass and trees. **Simple**: they sway, but blades and leaves do not flutter. **Off**: they stand still, and the shaders skip all of the wind. Feet still bend the grass, and a tree that is hit still shakes. |
| Reset Graphics | – | Every option above back to its default. The quality level and resolution are kept, and the cameras get their own far plane back. |

The graphics settings are applied when the game starts, before the first scene loads, whether or not the menu is ever
opened. In the Editor, everything Play Mode changed on the URP asset and the quality levels is put back when Play
Mode ends, so trying settings never changes your project. URP features are looked up by name while the game runs: a
feature your URP version does not have is skipped, and a warning is logged once.

### 5.4 Controls

| Option | Choices (default) |
|---|---|
| Look Sensitivity | 0.1–10 (2) |
| Invert Look Y | On / Off (Off) |
| Reset Controls | – |

### 5.5 Key Bindings

Choose **Keyboard & Mouse** or **Gamepad**, click a key, then press the new one (Escape cancels). **Reset All Keys**
returns to the Input Actions asset's own bindings. The changes are saved as binding overrides (`InputBindingStore`) and
used by every script that reads the Input Actions asset.

### 5.6 Character

The character sheet (class, race, stats, traits and abilities), on menus built with the Character page.

## 6. Where the settings are saved

Everything is in **PlayerPrefs**, for every player of the computer, so it carries over between sessions and scenes.

| Setting | Key |
|---|---|
| UI scale, reduce camera motion | `UIScale` (1 = 100%), `ReduceMotion` |
| Quality, VSync, FPS limit | `QualityLevel`, `VSync`, `FPSLimit` |
| Brightness, render distance, motion blur | `Brightness`, `RenderDistance` (only once chosen), `MotionBlur` |
| Anti-aliasing, shadows, level of detail, render scale, occlusion culling | `AntiAliasing`, `ShadowQuality`, `LodDetail`, `RenderScale`, `OcclusionCulling` |
| Water quality, water waves, grass, trees and leaves, weather, wind | `WaterQuality`, `WaterWaves`, `GrassQuality`, `LeafQuality`, `WeatherQuality`, `WindAnimation` |
| Volumes (when there is no Sound Manager) | `MasterVolume`, `MusicVolume`, `SFXVolume`, `AmbientVolume`, `VoiceVolume` |
| Key bindings | `InputBindingOverrides` |

The older keys of the settings menu (`QualityLevel`, `VSync`, `FPSLimit`, `Brightness`, `RenderDistance`, `MotionBlur`,
`AntiAliasing`) are the same as before, so saved choices carry over.

## 7. Scripting

```csharp
// UI scale (1 = 100%); every responsive canvas follows at once.
ResponsiveUI.SetScale(1.25f);
float scale = ResponsiveUI.Scale;
ResponsiveUI.Changed += () => Debug.Log("UI scale is now " + ResponsiveUI.Scale);

// Make a canvas follow the rule right away, instead of waiting for the helper's next look.
ResponsiveUI.Attach(myCanvas);

// Graphics: each setter saves and applies.
GameSettings.SetLodDetail(1);              // 0 Low, 1 Medium, 2 High, 3 Ultra
GameSettings.SetShadowQuality(1);          // 0 Off, 1 Low, 2 High
GameSettings.SetRenderScale(0.8f);         // 0.5 to 1.5
GameSettings.SetViewDistance(1500f);       // metres; UseCamerasOwnViewDistance() undoes it
GameSettings.SetOcclusionCulling(false);
GameSettings.SetWaterQuality(0);           // 0 Low, 1 Medium, 2 High; also SetGrassQuality, SetLeafQuality
GameSettings.SetWaterWaves(1);             // 0 Off, 1 Simple, 2 Medium, 3 Full
GameSettings.SetWind(0);                   // 0 Off, 1 Simple, 2 Full
GameSettings.SetReduceMotion(true);    // GameSettings.MotionScale: 1, or 0.35 with it on
GameSettings.Changed += OnGraphicsChanged; // raised after any setting changed
```

Windows you build with `UITheme.Window` get Window Fit automatically. For panels built another way, add a
`UIWindowFit` component.

## 8. Limits and verification

- **Verification level.** The scaling rule's maths and the settings' maths (`SettingsMath`) are covered by pure C#
  tests that pass (`CustomEditor/Rendering/Tests/SettingsMathTests.cs`). The Unity code (the Responsive Canvas, Window
  Fit, `GameSettings`, the menu) compiles cleanly against the Unity 7000 API, with the editor, player and cluster
  define sets. It has **not** been run inside Unity by the author. Check it in your project.
- A menu saved in a scene by an older version keeps its old pages until you rebuild it (README, Quick start).
- Brightness replaces your own Post Exposure while it is not 100% (§5.3). If a scene relies on a strong Post Exposure,
  tell players to leave Brightness at 100% there, or move that exposure into the lighting.
- On a build, the URP asset is changed in memory each time the game starts. Nothing is written back to the asset file.
- **Level of Detail ▸ Low** on a LOD Group that has only one level was not checked in Unity. The LOD tool never
  builds such groups (it always makes two levels or more).
