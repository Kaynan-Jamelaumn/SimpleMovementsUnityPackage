# Rune Magic 12 — The look of the Runebound windows

Every Runebound screen shares one warm, cozy look: dark wood-brown windows with a fine gold frame, books with parchment pages, each rune drawn as its own sigil, and slow, gentle motion. It is a new coat of paint only: **every button, request, rule and message works exactly as before.**

Everything is drawn by code when the game runs: there are **no textures, fonts, prefabs or other assets to import and nothing to set up**. The pictures (frames, parchment, grain, icons, sigils) are made in memory once and shared.

## What each screen looks like

| Screen | The look |
|---|---|
| **Rune Soul** | Three cards under the title: *Soul integrity*, *Soul slots*, *Magical energy*. On the left, the runes in your soul (each with its sigil, rank, quality and an energy meter) and, under them, the runes in your bag with **Absorb**. On the right, a card for the selected rune: its sigil glowing softly, chips for its alignment, rank and quality, the energy meter with **Give** and **Give all**, the details, **Release**. At the bottom: **Synthesis**, **Spellbook**, **Grimoire**. |
| **Rune Synthesis** | Under the title, *Make* (Spell / New rune / Rank advancement) and the step bar: numbered marks, a check on the steps you finished, the current one in gold. The step itself on a card on the left; **Your Formula** on a parchment page on the right. Choices are rows with a round mark; runes show their sigils; the order is changed with up and down arrows; energy with sliders; the Review step shows the estimated score as a band on a track; the Result step shows a medallion with the tier and a meter that fills to the score. At the bottom: **Back**, **Next** (*Continue* on Review), **Rune Soul**. |
| **Spellbook** | A green-bound book. The left page lists your spells (each with its seal: the sigil of its first rune). The right page is the selected spell: its seal, *intention → effect*, chips (rank, form, quality, key, flawed), how it casts, what it was made from (the formula as a row of sigils), one row per ability key, and **Take off key** / **Dismiss spell** under them. Chips under the title show the soul. At the bottom: **Synthesis**, **Rune Soul**. |
| **Grimoire** | A leather-bound book: *Contents* on the left page, the open page on the right with a ribbon bookmark. |
| **Discovery** | The rune circle turning slowly, the lit arcs and the marker with its glow, **Seal**; the riddle's answers as lettered rows (A, B, C); a medallion with the concept's name when it is learned. At the bottom: **Give up**, **Close**. |
| **Spelling overlay** | The letters as keys on a warm card, the spell's name between two gold lines, the time bars and the seconds left. A key that was hit sits pressed down. |
| **Meditation** | A warm dusk over the world, darker towards the edges; a rune circle turning slowly behind the words with a glow that breathes; the words on a card with the **soul meter** under them (red once the soul has collapsed; the part deep damage has taken is marked at its top end). |

The debug panel keeps its plain look: it is a developer tool.

## What changed for the player

- **Closing:** the × in the window's corner or Escape (as before). The *Close* buttons at the bottom of the Rune Soul, Synthesis, Grimoire and Spellbook windows are gone; the × does the same thing. The Discovery window keeps **Close** on its result.
- **Opening:** a window settles into place with a short fade (with reduced motion: a shorter fade and no movement).
- **Messages** (refusals, the server's answers, notes) fade in at the bottom of the window, coloured by what they are (information, good news, a warning, a problem) with a matching icon.
- **The Spellbook's actions** sit on the right page, under the selected spell.

## Accessibility

- **Readable text:** every text colour has a contrast of at least 4.5:1 on the surface it is drawn on (WCAG AA), checked by `RuneArtTests`; the one exception is the faint ink on parchment, kept for decoration and large text, at 3:1 or more. Rune colours come from your data, so they are lightened or darkened until they reach 4.5:1 where they are used as text (`RuneArtPixels.Readable`).
- **The Spelling overlay** keeps everything that does not depend on colour: a word for every state (`>` now, `OK`, `OK (off beat)`, `X`, `MISS` with the letter struck through), a thick outline around the key to press now and the colour-blind-safe blue / orange.
- **Reduced motion** (*Settings ▸ Interface ▸ Reduce Camera Motion*): windows appear without settling, circles stop turning, glows stop breathing, meters jump to their value and the drifting motes are hidden.
- **UI scale:** the windows follow the game's UI scale and shrink to fit a small screen, like every window of the game.
- **Icons are pictures,** not font characters, so they show with any font.

## Changing the look

| To change | Where |
|---|---|
| The colours | `RuneArtPixels.Tokens` (one place; the tests check the contrast of every pair) |
| The shapes (window, book, page, card, buttons, rows, chips, meters, sliders, messages) | `RuneUI` |
| The pictures (frame, parchment, grain, icons, sigils, rune circle, vignette) | `RuneArtPixels` (`RuneUIArt` turns them into cached sprites) |
| The motion (opening, pulse, turning, motes, meters) | `RuneUIMotion.cs` |
| A window's sizes and spacing | its `Build` method |

**Sigils:** every rune gets its own sigil, made from its id: the same rune has the same sigil on every machine, the built-in runes are tested to look different from each other, and a rune you add gets one by itself.

## Files

| File | What |
|---|---|
| `RuneMagic/UI/Art/RuneArtPixels.cs` | Pure C#: the colour tokens and the contrast maths, the pictures (shadow, frame, outline, parchment, grain, sheen, lines, ornament, ribbon, vignette, rune circle, book fold, icons, sigils) |
| `RuneMagic/UI/Art/RuneUIArt.cs` | Makes the pictures into sprites once and shares them |
| `RuneMagic/UI/Style/RuneUI.cs` | The building blocks every Runebound screen is made of |
| `RuneMagic/UI/Style/RuneButton.cs` | The button (primary, secondary, quiet, danger, row) |
| `RuneMagic/UI/Style/RuneUIMotion.cs` | Window opening, pulse, turning, motes, meters that glide, fade |
| `RuneMagic/UI/*.cs`, `RuneMagic/Runtime/MeditationController.cs` | The screens, rebuilt with the above (their behaviour unchanged) |

## Tests

- `CustomEditor/RuneMagic/Tests/RuneArtTests.cs` (pure, 15 tests): the contrast formula, every text colour readable on its surface, rune colours made readable, the same rune always getting the same sigil, sigils staying inside their picture, the built-in runes getting sigils that look different, the glow fading before its edge, 9-sliced pictures not changing across their stretched middle, the grain tiling without a seam, every icon drawn with a clear edge, the parchment and the book fold, the ribbon's notch, the vignette and the rune circle.
- `CustomEditor/RuneMagic/Tests/RuneWindowsBuildTests.cs` (Unity's Test Runner, category *RequiresEngine*, 6 tests): each window builds its whole canvas without a soul and starts closed; the Spelling overlay builds its keys, starts hidden and never catches the pointer.

## Not checked in Unity

The art is tested by numbers and the screens compile against Unity's own UI code, but I could not look at them on screen. Expect to adjust sizes and spacing in each screen's `Build` once you see them.
