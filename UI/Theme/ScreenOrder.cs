/// <summary>
/// Where the screen-wide layers are drawn (the Sort Order of their Screen Space - Overlay canvases). Overlay canvases
/// are drawn after every camera, lowest order first, so this is the whole picture from bottom to top:
/// <list type="number">
/// <item>The camera's picture: the world, its post-processing, and every Screen Space - Camera or World Space canvas
/// (those are part of the picture, so what changes the picture changes them too).</item>
/// <item><see cref="WorldLabels"/>: labels that belong to the world (names over players). What the character cannot
/// see clearly, it cannot read on them either.</item>
/// <item><see cref="Sight"/> and the few orders above it: what the character's eyes do to the picture (a blind eye,
/// blur, tunnel vision, heavy eyelids, low sanity, blood loss).</item>
/// <item>Everything else, from 0 up: the HUD, the inventory, containers, dialogue, shops, windows, menus. They are
/// above the sight, so they stay readable whatever the character's eyes do.</item>
/// </list>
/// A new screen-wide overlay that shows what the character perceives goes between <see cref="Sight"/> and 0; anything
/// the player has to read goes at 0 or above.
/// </summary>
public static class ScreenOrder
{
    /// <summary>Labels of the world: names and bars over players and creatures.</summary>
    public const int WorldLabels = -60;

    /// <summary>The character's sight: disabilities and injuries (the lowest of the sight layers).</summary>
    public const int Sight = -50;

    /// <summary>Heavy eyelids and light-headed edges of the needs (sleep, hunger, thirst).</summary>
    public const int Needs = Sight + 1;

    /// <summary>Blood loss closing in and the flash of a new injury.</summary>
    public const int Injuries = Sight + 2;

    /// <summary>Low sanity darkening the edges.</summary>
    public const int Sanity = Sight + 3;

    /// <summary>The lowest order that is readable UI: anything at or above it is never covered by the sight layers.</summary>
    public const int ReadableUI = 0;
}
