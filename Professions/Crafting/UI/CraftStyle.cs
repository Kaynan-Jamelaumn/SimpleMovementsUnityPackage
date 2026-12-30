using System;
using System.Text;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// The look of the craft station's window (<see cref="CraftStationUI"/>) and of its work areas' controls
/// (<see cref="CraftMode"/>): the warm workshop look the Runebound windows share (<see cref="RuneUI"/>) - wood-brown
/// cards, honey-gold hairlines, cream text, buttons that light up smoothly under the pointer, and the journal an open
/// book of parchment. Everything is made from code: no asset or setup is needed.
/// <para>This is the one place the station takes its look from: the work areas build their controls through
/// <see cref="CraftMode"/>'s helpers (Btn, Text, Slide, Drop, InfoRow), which come here, so an area never names a
/// colour or a sprite of its own. Code that marks the chosen tool or place with <see cref="UITheme.SetSelected"/> works
/// as before: the workshop's buttons show it their own way (<see cref="IUIChoosable"/>).</para>
/// </summary>
public static class CraftStyle
{
    // ------------------------------------------------------------------ ink
    /// <summary>The text colours on the window (cream, muted, faint, honey, good, warn, bad), with their rich-text hex strings.</summary>
    public static RuneInk Ink => RuneUI.OnDark;

    /// <summary>The ink on the journal's parchment pages.</summary>
    public static RuneInk PageInk => RuneUI.OnPaper;

    /// <summary>
    /// A colour of the general theme (<see cref="UITheme"/>) as the workshop shows it: its text, muted text, gold, accent,
    /// good and bad become the workshop's own; any other colour stays as it is.
    /// </summary>
    public static Color Warm(Color c)
    {
        if (Same(c, UITheme.Text)) return RuneUI.Text;
        if (Same(c, UITheme.Muted)) return RuneUI.Muted;
        if (Same(c, UITheme.Gold) || Same(c, UITheme.Accent)) return RuneUI.Accent;
        if (Same(c, UITheme.Good)) return RuneUI.Good;
        if (Same(c, UITheme.Bad)) return RuneUI.Bad;
        return c;
    }

    private static bool Same(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.004f && Mathf.Abs(a.g - b.g) < 0.004f && Mathf.Abs(a.b - b.b) < 0.004f && Mathf.Abs(a.a - b.a) < 0.004f;

    // ------------------------------------------------------------------ controls
    /// <summary>What a button of the general theme's style is in the workshop.</summary>
    public static RuneButtonKind KindOf(UITheme.ButtonStyle style)
    {
        switch (style)
        {
            case UITheme.ButtonStyle.Primary: return RuneButtonKind.Primary;
            case UITheme.ButtonStyle.Danger: return RuneButtonKind.Danger;
            case UITheme.ButtonStyle.Ghost: return RuneButtonKind.Soft;
            case UITheme.ButtonStyle.Tab: return RuneButtonKind.Tab;
            case UITheme.ButtonStyle.ListItem: return RuneButtonKind.Row;
            default: return RuneButtonKind.Secondary;
        }
    }

    /// <summary>
    /// A button: <paramref name="width"/> above 0 fixes its width, 0 lets it share the row's free width; its label shrinks
    /// (down to 10) rather than overflow. Change its words through its label (<c>GetComponentInChildren&lt;TMP_Text&gt;</c>)
    /// and mark the chosen one of a set with <see cref="UITheme.SetSelected"/>, as with any button.
    /// </summary>
    public static RuneButton Button(Transform parent, string label, UnityAction onClick, UITheme.ButtonStyle style = UITheme.ButtonStyle.Normal,
        float width = 0f, float height = 32f, float fontMax = 15f, RuneIcon? icon = null, int radius = -1) =>
        RuneUI.CompactButton(parent, label, onClick, KindOf(style), width, height, fontMax, false, icon, radius);

    /// <summary>A label in the workshop's ink: a colour of the general theme is warmed (<see cref="Warm(Color)"/>); none, the muted ink.</summary>
    public static TextMeshProUGUI Label(Transform parent, string text, float size, Color? color = null,
        TextAlignmentOptions align = TextAlignmentOptions.Left, FontStyles style = FontStyles.Normal)
    {
        TextMeshProUGUI t = RuneUI.Label(parent, text, size, color.HasValue ? Warm(color.Value) : RuneUI.Muted, style, align);
        WarmTags(t);
        return t;
    }

    /// <summary>A slider: a sunken track, a honey fill and a round cream handle.</summary>
    public static UnityEngine.UI.Slider Slider(Transform parent, float min, float max, float value, bool whole) =>
        RuneUI.Slider(parent, min, max, value, whole);

    /// <summary>A drop-down in the workshop's colours, its list too (one line per option, a list tall enough to choose from).</summary>
    public static TMP_Dropdown Dropdown(Transform parent)
    {
        TMP_Dropdown d = UITheme.BareDropdown("Choice", parent);
        if (d.TryGetComponent(out Image bg))
        {
            UITheme.Round(bg, RuneUI.RadiusButton);
            Color field = Color.Lerp(RuneUI.Panel, RuneUI.PanelHi, 0.55f);
            ColorBlock c = d.colors;
            c.normalColor = field;
            c.highlightedColor = RuneUI.PanelHi;
            c.selectedColor = field; // still chosen after its list closed: it looks like the others, not stuck lit
            c.pressedColor = RuneUI.Sunken;
            c.disabledColor = RuneUI.A(RuneUI.Panel, 0.6f);
            c.colorMultiplier = 1f;
            d.colors = c;
            RuneUI.OutlineOver(bg.transform, RuneUI.A(RuneUI.Line, 0.38f), RuneUI.RadiusButton, 1.5f);
        }
        if (d.captionText != null)
        {
            d.captionText.color = RuneUI.Text;
            d.captionText.fontSize = 15f;
        }
        Transform arrow = d.transform.Find("Arrow");
        if (arrow != null && arrow.TryGetComponent(out Image a))
            a.color = RuneUI.Accent;
        if (d.template != null)
        {
            if (d.template.TryGetComponent(out Image list))
            {
                list.color = RuneUI.A(RuneUI.Base, 0.98f);
                UITheme.Round(list, RuneUI.RadiusButton);
            }
            RuneUI.OutlineOver(d.template, RuneUI.A(RuneUI.Line, 0.35f), RuneUI.RadiusButton, 1.5f);
            foreach (Image img in d.template.GetComponentsInChildren<Image>(true))
            {
                if (img.name == "Item Checkmark") img.color = RuneUI.Accent;
                else if (img.name == "Scrollbar") img.color = RuneUI.A(RuneUI.Sunken, 0.6f);
                else if (img.name == "Handle") img.color = RuneUI.A(RuneUI.Line, 0.32f);
            }
            foreach (Toggle item in d.template.GetComponentsInChildren<Toggle>(true))
            {
                ColorBlock c = item.colors;
                c.normalColor = new Color(1f, 1f, 1f, 0f);
                c.highlightedColor = RuneUI.A(RuneUI.Accent, 0.16f);
                c.selectedColor = RuneUI.A(RuneUI.Accent, 0.16f);
                c.pressedColor = RuneUI.A(RuneUI.Accent, 0.32f);
                item.colors = c;
            }
            foreach (TMP_Text t in d.template.GetComponentsInChildren<TMP_Text>(true))
                t.color = RuneUI.Text;
        }
        return d;
    }

    /// <summary>
    /// A line of guidance on a soft sunken note under an area's controls (what to do now, what the work shows); returns
    /// its text, which takes the note's height less a little padding.
    /// </summary>
    public static TextMeshProUGUI Note(Transform parent, float height)
    {
        Image bg = RuneUI.Rounded("Info", parent, RuneUI.A(RuneUI.Sunken, 0.5f), 8);
        RuneUI.OutlineOver(bg.transform, RuneUI.A(RuneUI.Line, 0.08f), 8, 1f);
        HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(bg.gameObject, 8f);
        h.padding = new RectOffset(12, 10, 4, 4);
        InventoryUIFactory.Size(bg, -1f, height, 1f);
        TextMeshProUGUI t = RuneUI.Label(bg.transform, "", 13f, RuneUI.Text, FontStyles.Normal, TextAlignmentOptions.Left);
        InventoryUIFactory.Size(t, -1f, Mathf.Max(10f, height - 8f), 1f);
        WarmTags(t);
        return t;
    }

    /// <summary>A small-caps heading with an icon before it and a hairline after it.</summary>
    public static TextMeshProUGUI Header(Transform parent, string text, RuneIcon icon)
    {
        TextMeshProUGUI t = RuneUI.Header(parent, text, false, 24f);
        Image i = RuneUI.Icon(t.transform.parent, icon, RuneUI.A(RuneUI.Accent, 0.85f), 16f);
        i.transform.SetAsFirstSibling();
        return t;
    }

    /// <summary>
    /// Gives what a work area built with the general theme's own helpers the workshop's colours: its labels' text, muted
    /// and gold ink (and the colours their rich text names, <see cref="WarmTags"/>), its scrolling lists' wells and
    /// scrollbars. Run over an area's controls once they are built (anything already in the workshop's colours is left as
    /// it is).
    /// </summary>
    public static void WarmAll(Transform root)
    {
        if (root == null)
            return;
        foreach (TMP_Text t in root.GetComponentsInChildren<TMP_Text>(true))
        {
            Color w = Warm(t.color);
            if (w != t.color) t.color = w;
            if (t.GetComponentInParent<TMP_InputField>(true) == null) WarmTags(t); // what the player types is shown as typed
        }
        foreach (ScrollRect s in root.GetComponentsInChildren<ScrollRect>(true))
        {
            if (s.TryGetComponent(out Image well) && White(well.color) && well.color.a < 0.1f)
                well.color = RuneUI.A(RuneUI.Sunken, 0.45f);
            if (s.verticalScrollbar != null && s.verticalScrollbar.targetGraphic is Image handle && White(handle.color))
                handle.color = RuneUI.A(RuneUI.Line, Mathf.Clamp01(handle.color.a + 0.1f));
        }
    }

    private static bool White(Color c) => c.r > 0.99f && c.g > 0.99f && c.b > 0.99f;

    // ------------------------------------------------------------------ rich text from the rest of the game
    /// <summary>
    /// The colours the rest of the game names in its rich text - the general theme's cool greys, its gold, orange, coral
    /// and green, made for its blue-grey panels - and what they become in the workshop's ink: muted, faint, honey, warn,
    /// bad, good. Any other colour (a piece's heat, the colours a work surface draws in) is a colour of the thing itself and
    /// stays as it is.
    /// </summary>
    private static readonly string[] CoolColours = { "9aa0a6", "a0a4aa", "8a8f96", "7d838b", "6b6f76", "ffcc61", "ffb070", "ff8a70", "ff9a80", "7fd18b", "7fd18c" };

    private static string WarmColour(int i, RuneInk ink)
    {
        switch (i)
        {
            case 0: case 1: return ink.mutedHex;
            case 2: case 3: case 4: return ink.faintHex;
            case 5: return ink.accentHex;
            case 6: return ink.warnHex;
            case 7: case 8: return ink.badHex;
            default: return ink.goodHex;
        }
    }

    /// <summary>
    /// <paramref name="text"/> with the colours of its rich-text tags that the rest of the game names for its own panels
    /// (<see cref="CoolColours"/>) in <paramref name="ink"/>'s instead. Each colour is swapped for one of the same length,
    /// so the text lays out exactly as before; a text without such a tag comes back as it is (no new string).
    /// </summary>
    public static string WarmRich(string text, RuneInk ink)
    {
        const string Tag = "<color=#";
        if (string.IsNullOrEmpty(text) || ink == null)
            return text;
        int at = text.IndexOf(Tag, StringComparison.OrdinalIgnoreCase);
        StringBuilder sb = null;
        int copied = 0;
        while (at >= 0)
        {
            int hex = at + Tag.Length;
            if (hex + 7 <= text.Length && text[hex + 6] == '>')
                for (int i = 0; i < CoolColours.Length; i++)
                {
                    if (string.Compare(text, hex, CoolColours[i], 0, 6, StringComparison.OrdinalIgnoreCase) != 0)
                        continue;
                    sb ??= new StringBuilder(text.Length);
                    sb.Append(text, copied, hex - 1 - copied).Append(WarmColour(i, ink)); // "#rrggbb" for "#rrggbb"
                    copied = hex + 6;
                    break;
                }
            at = text.IndexOf(Tag, hex, StringComparison.OrdinalIgnoreCase);
        }
        if (sb == null)
            return text;
        sb.Append(text, copied, text.Length - copied);
        return sb.ToString();
    }

    /// <summary>
    /// Shows <paramref name="t"/>'s rich text in the workshop's ink as it is drawn (<see cref="WarmRich"/>; on the
    /// journal's parchment with <paramref name="onPaper"/>): what the text says - and what code reads back from it - is
    /// not changed. A text that already has a preprocessor of its own keeps it.
    /// </summary>
    public static void WarmTags(TMP_Text t, bool onPaper = false)
    {
        if (t == null || t.textPreprocessor != null)
            return;
        t.textPreprocessor = onPaper ? PaperTags : DarkTags;
        string now = t.text;
        if (!string.IsNullOrEmpty(now) && now.IndexOf("<color=#", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            t.text = string.Empty; // read again through the preprocessor (the same text again would not be)
            t.text = now;
        }
    }

    private sealed class TagWarmer : ITextPreprocessor
    {
        private readonly RuneInk ink;

        public TagWarmer(RuneInk ink) => this.ink = ink;

        public string PreprocessText(string text) => WarmRich(text, ink);
    }

    private static readonly TagWarmer DarkTags = new TagWarmer(RuneUI.OnDark);
    private static readonly TagWarmer PaperTags = new TagWarmer(RuneUI.OnPaper);
}
