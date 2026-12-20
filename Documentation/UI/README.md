# UI — responsive layout and settings

Every menu, window and HUD of the game fits the screen it is shown on: any size, any shape (16:9, 16:10, ultrawide,
4:3, a small window) and any resolution up to 4K. Players choose how big the UI is. The settings menu has pages for the
interface, audio, graphics, controls and key bindings. Nothing has to be set up.

| Chapter | Covers |
|---|---|
| [01 — Responsive UI and Settings](01-Responsive-UI-and-Settings.md) | the scaling rule, UI scale, windows that fit the screen, keeping a canvas as made, every settings page and what each option changes, where the settings are saved, scripting, limits |

## Quick start

1. Press Play. Every screen-space canvas already follows the scaling rule; there is nothing to add.
2. If a scene has a pause menu saved by an older version of the package, rebuild it once with
   **Tools ▸ SimpleMovements ▸ Scene ▸ Build Pause & Settings Menu** ▸ **Rebuild It**. The rebuilt menu has the new
   **Interface** page (UI scale) and the new graphics options (render scale, shadows, level of detail, occlusion
   culling). The menu's sounds and main menu scene name are kept. A Pause Menu Manager with no menu of its own builds
   the new menu by itself when the game starts.
3. Open the pause menu (Escape, or Start on a gamepad) and choose **Settings**.

## Find the answer to…

| Question | Read |
|---|---|
| Why does my canvas look different in Play Mode? | 01 §1 — the scaling rule |
| How do I keep one canvas exactly as I made it? | 01 §4 — Keep As Made |
| A window is cut off on small screens | 01 §3 — windows that fit the screen |
| What does each graphics option really change? | 01 §5.3 |
| Where are the settings saved? | 01 §6 |
| How do I change a setting from my own code? | 01 §7 |

Related: [Rendering — LOD and Occlusion Culling](../Rendering/README.md), the editor tool behind the
**Level of Detail** and **Occlusion Culling** options.
