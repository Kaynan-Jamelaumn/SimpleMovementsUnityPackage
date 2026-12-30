using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Tokens = RuneMagic.RuneArtPixels.Tokens;

namespace RuneMagic
{
    /// <summary>The colours of text for one kind of surface: the dark windows or a parchment page.</summary>
    public sealed class RuneInk
    {
        public readonly bool paper;
        public readonly Color text, muted, faint, accent, heading, good, warn, bad, energy, arcane;
        public readonly string textHex, mutedHex, faintHex, accentHex, headingHex, goodHex, warnHex, badHex, energyHex, arcaneHex;

        internal RuneInk(bool paper, uint text, uint muted, uint faint, uint accent, uint heading, uint good, uint warn, uint bad,
            uint energy, uint arcane)
        {
            this.paper = paper;
            this.text = RuneUI.C(text); textHex = RuneArtPixels.Hex(text);
            this.muted = RuneUI.C(muted); mutedHex = RuneArtPixels.Hex(muted);
            this.faint = RuneUI.C(faint); faintHex = RuneArtPixels.Hex(faint);
            this.accent = RuneUI.C(accent); accentHex = RuneArtPixels.Hex(accent);
            this.heading = RuneUI.C(heading); headingHex = RuneArtPixels.Hex(heading);
            this.good = RuneUI.C(good); goodHex = RuneArtPixels.Hex(good);
            this.warn = RuneUI.C(warn); warnHex = RuneArtPixels.Hex(warn);
            this.bad = RuneUI.C(bad); badHex = RuneArtPixels.Hex(bad);
            this.energy = RuneUI.C(energy); energyHex = RuneArtPixels.Hex(energy);
            this.arcane = RuneUI.C(arcane); arcaneHex = RuneArtPixels.Hex(arcane);
        }

        public string Muted(string s) => $"<color={mutedHex}>{s}</color>";
        public string Faint(string s) => $"<color={faintHex}>{s}</color>";
        public string Accent(string s) => $"<color={accentHex}>{s}</color>";
        public string Good(string s) => $"<color={goodHex}>{s}</color>";
        public string Warn(string s) => $"<color={warnHex}>{s}</color>";
        public string Bad(string s) => $"<color={badHex}>{s}</color>";
        public string Energy(string s) => $"<color={energyHex}>{s}</color>";
        public string Arcane(string s) => $"<color={arcaneHex}>{s}</color>";

        /// <summary>A small-caps heading line for a block of rich text.</summary>
        public string Heading(string s) => $"<smallcaps><cspace=0.06em><color={headingHex}>{s}</color></cspace></smallcaps>";
    }

    /// <summary>
    /// The look of the Runebound windows (Rune Soul, Synthesis, Grimoire, Spellbook, Discovery, the spelling overlay and
    /// the meditation screen): a warm, dark "hearth" for the windows, parchment for the pages of books, gold hairlines, rune
    /// sigils in each rune's colour and calm motion. Everything is made from code (<see cref="RuneUIArt"/>): no asset or
    /// setup is needed. Every text colour is paired with the surface it is read on (<see cref="OnDark"/>,
    /// <see cref="OnPaper"/>), and its contrast is checked by tests.
    /// </summary>
    public static class RuneUI
    {
        // ------------------------------------------------------------------ palette
        public static Color C(uint rgb, float alpha = 1f) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

        public static uint U(Color c) =>
            ((uint)Mathf.RoundToInt(Mathf.Clamp01(c.r) * 255f) << 16) | ((uint)Mathf.RoundToInt(Mathf.Clamp01(c.g) * 255f) << 8)
            | (uint)Mathf.RoundToInt(Mathf.Clamp01(c.b) * 255f);

        public static readonly Color Base = C(Tokens.Base);
        public static readonly Color Panel = C(Tokens.Panel);
        public static readonly Color PanelHi = C(Tokens.PanelHi);
        public static readonly Color Sunken = C(Tokens.Sunken);
        public static readonly Color Line = C(Tokens.Line);
        public static readonly Color Text = C(Tokens.Text);
        public static readonly Color Muted = C(Tokens.Muted);
        public static readonly Color Faint = C(Tokens.Faint);
        public static readonly Color Accent = C(Tokens.Accent);
        public static readonly Color Amber = C(Tokens.Amber);
        public static readonly Color Energy = C(Tokens.Energy);
        public static readonly Color Good = C(Tokens.Good);
        public static readonly Color Warn = C(Tokens.Warn);
        public static readonly Color Bad = C(Tokens.Bad);
        public static readonly Color Arcane = C(Tokens.Arcane);
        public static readonly Color Ember = C(Tokens.Ember);
        public static readonly Color Paper = C(Tokens.Paper);
        public static readonly Color PaperDeep = C(Tokens.PaperDeep);
        public static readonly Color PaperEdge = C(Tokens.PaperEdge);
        public static readonly Color Ink = C(Tokens.Ink);
        public static readonly Color InkMuted = C(Tokens.InkMuted);
        public static readonly Color InkFaint = C(Tokens.InkFaint);
        public static readonly Color Heading = C(Tokens.Heading);
        public static readonly Color Gilded = C(Tokens.Gilded);
        public static readonly Color GrimoireCover = C(Tokens.GrimoireCover);
        public static readonly Color SpellbookCover = C(Tokens.SpellbookCover);

        /// <summary>Text on the dark windows.</summary>
        public static readonly RuneInk OnDark = new RuneInk(false, Tokens.Text, Tokens.Muted, Tokens.Faint, Tokens.Accent, Tokens.Accent,
            Tokens.Good, Tokens.Warn, Tokens.Bad, Tokens.Energy, Tokens.Arcane);

        /// <summary>Ink on a parchment page.</summary>
        public static readonly RuneInk OnPaper = new RuneInk(true, Tokens.Ink, Tokens.InkMuted, Tokens.InkFaint, Tokens.Gilded, Tokens.Heading,
            Tokens.InkGood, Tokens.InkWarn, Tokens.InkBad, Tokens.InkEnergy, Tokens.InkArcane);

        public static RuneInk InkFor(bool onPaper) => onPaper ? OnPaper : OnDark;

        public const int RadiusWindow = 18, RadiusCard = 12, RadiusButton = 10, RadiusChip = 11;

        // ------------------------------------------------------------------ rune colours
        /// <summary>The colour of a rune: its own, else its first alignment's, else the soft teal of rune light.</summary>
        public static Color RuneColor(RuneCatalog c, string runeId, IList<string> alignments = null)
        {
            RuneDef def = c != null ? c.Rune(runeId) : null;
            if (def != null && def.color != Color.white) return def.color;
            IList<string> al = def != null ? def.alignments : alignments;
            if (c != null && al != null)
                for (int i = 0; i < al.Count; i++)
                {
                    AlignmentDef a = c.Alignment(al[i]);
                    if (a != null && a.color != Color.white) return a.color;
                }
            return def != null ? def.color : Arcane;
        }

        /// <summary>A rune colour made readable on the surface it is drawn on (sigils, names): 3:1 for shapes, 4.5:1 for text.</summary>
        public static Color Readable(Color c, bool onPaper, bool forText = false, bool onCard = false)
        {
            uint surface = onPaper ? Tokens.Paper : onCard ? Tokens.PanelHi : Tokens.Base;
            return C(RuneArtPixels.Readable(U(c), surface, forText ? 4.5 : 3.2));
        }

        public static string Hex(Color c) => RuneArtPixels.Hex(U(c));

        // ------------------------------------------------------------------ canvas and window
        /// <summary>A screen canvas for a Runebound window (made for 1920×1080, following the game's UI scale), kept between scenes.</summary>
        public static Canvas Canvas(string name, int sortingOrder)
        {
            Canvas canvas = UITheme.Canvas(name, sortingOrder, null);
            if (Application.isPlaying)
            {
                InventoryEventSystems.EnsureSingle();
                Object.DontDestroyOnLoad(canvas.gameObject);
            }
            return canvas;
        }

        /// <summary>
        /// A window: a full-screen layer (with the window's <see cref="CanvasGroup"/>) holding a soft vignette and the window
        /// itself, centred, with a shadow, the body in <paramref name="body"/>'s colour with a fine grain and a warm sheen, a
        /// double gold frame, a title with a close button, a divider, the content and a footer. The window shrinks to fit a
        /// small screen (<see cref="UIWindowFit"/>) and settles into place when it opens (<see cref="RuneWindow.Play"/>).
        /// </summary>
        public static RuneWindow Window(Transform canvas, string name, Vector2 size, string title, UnityAction onClose,
            Color? body = null, RuneIcon titleIcon = RuneIcon.Sparkle)
        {
            var w = new RuneWindow();
            w.Layer = InventoryUIFactory.Rect(name, canvas);
            InventoryUIFactory.Stretch(w.Layer);
            w.Group = w.Layer.gameObject.AddComponent<CanvasGroup>();

            Image vignette = Img("Vignette", w.Layer, RuneUIArt.Vignette, new Color(0.04f, 0.025f, 0.015f, 0.42f));
            InventoryUIFactory.Stretch(vignette.rectTransform);

            w.Root = InventoryUIFactory.Rect("Window", w.Layer);
            w.Root.anchorMin = w.Root.anchorMax = w.Root.pivot = new Vector2(0.5f, 0.5f);
            w.Root.sizeDelta = size;
            w.Root.gameObject.AddComponent<UIWindowFit>();

            w.Sheet = InventoryUIFactory.Rect("Sheet", w.Root);
            InventoryUIFactory.Stretch(w.Sheet);
            CanvasGroup sheetFade = w.Sheet.gameObject.AddComponent<CanvasGroup>();
            w.Motion = w.Root.gameObject.AddComponent<RuneWindowMotion>();
            w.Motion.sheet = w.Sheet;
            w.Motion.fade = sheetFade;

            Color bodyColor = body ?? Base;
            Image shadow = Img("Shadow", w.Sheet, RuneUIArt.Shadow, new Color(0f, 0f, 0f, 0.6f), Image.Type.Sliced);
            float inset = RuneArtPixels.ShadowInset;
            UITheme.Place(shadow.rectTransform, Vector2.zero, Vector2.one, new Vector2(-inset, -inset - 10f), new Vector2(inset, inset - 10f));
            w.Body = Img("Body", w.Sheet, UITheme.RoundedSprite(RadiusWindow), bodyColor, Image.Type.Sliced);
            w.Body.raycastTarget = true; // the window catches the pointer: clicks never fall through to the world
            InventoryUIFactory.Stretch(w.Body.rectTransform);
            Image grain = Img("Grain", w.Sheet, RuneUIArt.Grain, new Color(1f, 0.95f, 0.85f, 0.035f), Image.Type.Tiled);
            InventoryUIFactory.Stretch(grain.rectTransform, 6f, 6f);
            Image sheen = Img("Sheen", w.Sheet, RuneUIArt.Sheen, new Color(Accent.r, Accent.g, Accent.b, 0.07f));
            UITheme.Place(sheen.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(3f, -170f), new Vector2(-3f, -3f));
            Image frame = Img("Frame", w.Sheet, RuneUIArt.Frame, new Color(Line.r, Line.g, Line.b, 0.5f), Image.Type.Sliced);
            InventoryUIFactory.Stretch(frame.rectTransform, 8f, 8f);

            RectTransform layout = InventoryUIFactory.Rect("Layout", w.Sheet);
            InventoryUIFactory.Stretch(layout);
            VerticalLayoutGroup v = InventoryUIFactory.Vertical(layout.gameObject, 0, 10f, false);
            v.padding = new RectOffset(34, 34, 24, 26);

            // Title row: an icon, the title (small caps, gold, a soft glow), a subtitle under it, the close button.
            RectTransform head = UITheme.Row("Header", layout, 52f, 12f);
            HorizontalLayoutGroup hh = head.GetComponent<HorizontalLayoutGroup>();
            hh.childForceExpandHeight = false;
            hh.childAlignment = TextAnchor.MiddleLeft;
            Image icon = Img("Icon", head, RuneUIArt.Icon(titleIcon), Accent);
            InventoryUIFactory.Size(icon, 26f, 26f, 0f);
            RectTransform titles = UITheme.Column("Titles", head, 0, 0f);
            InventoryUIFactory.Size(titles, -1f, 52f, 1f);
            titles.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
            w.Title = Label(titles, title, 28f, Accent, FontStyles.SmallCaps | FontStyles.Bold);
            w.Title.characterSpacing = 3f;
            w.Title.textWrappingMode = TextWrappingModes.NoWrap;
            w.Title.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(w.Title, -1f, 32f, 1f);
            Glow(w.Title, new Color(Amber.r, Amber.g, Amber.b, 0.55f));
            w.Subtitle = Label(titles, "", 15f, Muted);
            w.Subtitle.textWrappingMode = TextWrappingModes.NoWrap;
            w.Subtitle.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(w.Subtitle, -1f, 20f, 1f);
            w.CloseButton = IconButton(head, RuneIcon.Close, onClose, false, 38f);

            w.Extras = UITheme.Column("Extras", layout, 0, 8f);
            w.Extras.gameObject.SetActive(false); // a window that puts something here shows it
            w.Divider = Divider(layout, false);

            w.Content = InventoryUIFactory.Rect("Content", layout);
            LayoutElement cle = InventoryUIFactory.Size(w.Content, -1f, 120f, 1f);
            cle.flexibleHeight = 1f;

            w.Footer = UITheme.Row("Footer", layout, 44f, 10f);
            HorizontalLayoutGroup fh = w.Footer.GetComponent<HorizontalLayoutGroup>();
            fh.childForceExpandHeight = false;
            fh.childAlignment = TextAnchor.MiddleLeft;
            return w;
        }

        /// <summary>A plain image that never catches the pointer.</summary>
        public static Image Img(string name, Transform parent, Sprite sprite, Color color, Image.Type type = Image.Type.Simple)
        {
            Image img = InventoryUIFactory.Panel(name, parent, color);
            img.sprite = sprite;
            img.type = type;
            img.raycastTarget = false;
            if (type == Image.Type.Simple) img.preserveAspect = false;
            return img;
        }

        /// <summary>A rounded panel (<paramref name="radius"/> in canvas units).</summary>
        public static Image Rounded(string name, Transform parent, Color color, int radius = RadiusCard)
        {
            Image img = Img(name, parent, UITheme.RoundedSprite(radius), color, Image.Type.Sliced);
            return img;
        }

        /// <summary>A rounded outline over the whole of <paramref name="parent"/>.</summary>
        public static Image OutlineOver(Transform parent, Color color, int radius = RadiusCard, float thickness = 1.5f)
        {
            Image o = Img("Outline", parent, RuneUIArt.Outline(radius, thickness), color, Image.Type.Sliced);
            InventoryUIFactory.Stretch(o.rectTransform, -1f, -1f); // the line's outer edge on the panel's edge
            o.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            return o;
        }

        // ------------------------------------------------------------------ text
        /// <summary>A rich-text label (no wrapping limits; give it a size with a layout element).</summary>
        public static TextMeshProUGUI Label(Transform parent, string text, float size, Color color, FontStyles style = FontStyles.Normal,
            TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            TextMeshProUGUI t = InventoryUIFactory.Text("Text", parent, text, size, color, align, style);
            t.richText = true;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>A paragraph that wraps and takes the height of its text (put it in a vertical layout, which sizes it).</summary>
        public static TextMeshProUGUI Paragraph(Transform parent, string text, float size, Color color, FontStyles style = FontStyles.Normal,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft)
        {
            TextMeshProUGUI t = Label(parent, text, size, color, style, align);
            t.lineSpacing = 6f;
            t.textWrappingMode = TextWrappingModes.Normal;
            return t;
        }

        /// <summary>A small-caps heading with a hairline after it.</summary>
        public static TextMeshProUGUI Header(Transform parent, string text, bool onPaper = false, float height = 24f)
        {
            RectTransform row = UITheme.Row("Heading", parent, height, 10f);
            row.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            RuneInk ink = InkFor(onPaper);
            TextMeshProUGUI t = Label(row, text, 15f, ink.heading, FontStyles.SmallCaps | FontStyles.Bold);
            t.characterSpacing = 4f;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            float w = Mathf.Ceil(t.GetPreferredValues(text).x) + 4f;
            InventoryUIFactory.Size(t, Mathf.Max(20f, w), height, 0f);
            Image line = Img("Line", row, RuneUIArt.FadeLine, onPaper ? new Color(Gilded.r, Gilded.g, Gilded.b, 0.45f) : new Color(Line.r, Line.g, Line.b, 0.3f));
            line.rectTransform.localScale = new Vector3(-1f, 1f, 1f); // bright next to the text, fading away from it
            InventoryUIFactory.Size(line, -1f, 3f, 1f);
            return t;
        }

        /// <summary>The ornamental divider: two hairlines fading out from a jewel in the middle.</summary>
        public static RectTransform Divider(Transform parent, bool onPaper, float height = 16f)
        {
            RectTransform row = UITheme.Row("Divider", parent, height, 6f);
            HorizontalLayoutGroup h = row.GetComponent<HorizontalLayoutGroup>();
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleCenter;
            Color c = onPaper ? new Color(Gilded.r, Gilded.g, Gilded.b, 0.6f) : new Color(Line.r, Line.g, Line.b, 0.42f);
            Image left = Img("Left", row, RuneUIArt.FadeLine, c);
            InventoryUIFactory.Size(left, -1f, 3f, 1f);
            Image jewel = Img("Jewel", row, RuneUIArt.Ornament, c);
            InventoryUIFactory.Size(jewel, 40f, 16f, 0f);
            Image right = Img("Right", row, RuneUIArt.FadeLine, c);
            right.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            InventoryUIFactory.Size(right, -1f, 3f, 1f);
            return row;
        }

        /// <summary>Gives a title a soft glow of <paramref name="glow"/> (a shared material per font and colour).</summary>
        public static void Glow(TMP_Text t, Color glow)
        {
            if (t == null || t.font == null || t.font.material == null) return;
            Material baseMat = t.font.material;
            Material m = null;
            for (int i = glowMaterials.Count - 1; i >= 0; i--)
            {
                GlowMaterial g = glowMaterials[i];
                if (g.made == null || g.from == null) { glowMaterials.RemoveAt(i); continue; }
                if (ReferenceEquals(g.from, baseMat) && g.color == glow) { m = g.made; break; }
            }
            if (m == null)
            {
                if (!baseMat.HasProperty("_UnderlayColor")) return;
                m = new Material(baseMat) { name = baseMat.name + " (Runebound glow)", hideFlags = HideFlags.DontSave };
                m.EnableKeyword("UNDERLAY_ON");
                m.SetColor("_UnderlayColor", glow);
                if (m.HasProperty("_UnderlayOffsetX")) m.SetFloat("_UnderlayOffsetX", 0f);
                if (m.HasProperty("_UnderlayOffsetY")) m.SetFloat("_UnderlayOffsetY", 0f);
                if (m.HasProperty("_UnderlayDilate")) m.SetFloat("_UnderlayDilate", 0.35f);
                if (m.HasProperty("_UnderlaySoftness")) m.SetFloat("_UnderlaySoftness", 0.75f);
                glowMaterials.Add(new GlowMaterial { from = baseMat, color = glow, made = m });
            }
            t.fontSharedMaterial = m;
        }

        private struct GlowMaterial
        {
            public Material from, made;
            public Color color;
        }

        private static readonly List<GlowMaterial> glowMaterials = new List<GlowMaterial>();

        // ------------------------------------------------------------------ buttons
        /// <summary>
        /// A button. <paramref name="width"/> above 0 fixes its width; 0 lets it share the row's free width. Its label shrinks
        /// to fit a long text rather than overflow.
        /// </summary>
        public static RuneButton Button(Transform parent, string label, UnityAction onClick, RuneButtonKind kind = RuneButtonKind.Secondary,
            bool onPaper = false, float width = 0f, float height = 40f, RuneIcon? icon = null)
        {
            RuneButton b = MakeButton("Button " + label, parent, kind, onPaper, RadiusButton);
            HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(b.face.gameObject, 8f);
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childForceExpandHeight = false;
            h.padding = new RectOffset(14, 14, 0, 0);
            if (icon.HasValue)
            {
                b.icon = Img("Icon", b.face, RuneUIArt.Icon(icon.Value), Color.white);
                InventoryUIFactory.Size(b.icon, 18f, 18f, 0f);
            }
            TextMeshProUGUI t = Label(b.face, label, 17f, Color.white,
                kind == RuneButtonKind.Primary || kind == RuneButtonKind.Danger ? FontStyles.Bold : FontStyles.Normal, TextAlignmentOptions.Center);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.enableAutoSizing = true;
            t.fontSizeMin = 12f;
            t.fontSizeMax = 17f;
            InventoryUIFactory.Size(t, -1f, height - 8f, icon.HasValue ? 0f : 1f); // with an icon, the two stay together in the middle
            b.label = t;
            LayoutElement le = InventoryUIFactory.Size(b, width > 0f ? width : -1f, height, width > 0f ? 0f : 1f);
            if (width <= 0f) le.minWidth = 80f;
            if (onClick != null) b.onClick.AddListener(onClick);
            b.Refresh();
            return b;
        }

        /// <summary>
        /// A small button for dense panels (a workshop's controls, a row of tabs): tight padding, a label that shrinks from
        /// <paramref name="fontMax"/> down to 10 rather than overflow, and an optional icon. <paramref name="width"/> above 0
        /// fixes its width; 0 lets it share the row's free width. <paramref name="radius"/> below 0 rounds it to suit its height.
        /// </summary>
        public static RuneButton CompactButton(Transform parent, string label, UnityAction onClick, RuneButtonKind kind = RuneButtonKind.Secondary,
            float width = 0f, float height = 32f, float fontMax = 15f, bool onPaper = false, RuneIcon? icon = null, int radius = -1)
        {
            if (radius < 0) radius = Mathf.Clamp(Mathf.RoundToInt(height * 0.3f), 6, RadiusButton);
            RuneButton b = MakeButton("Button " + label, parent, kind, onPaper, radius);
            HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(b.face.gameObject, 6f);
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childForceExpandHeight = false;
            h.padding = new RectOffset(8, 8, 0, 0);
            if (icon.HasValue)
            {
                b.icon = Img("Icon", b.face, RuneUIArt.Icon(icon.Value), Color.white);
                float s = Mathf.Clamp(height * 0.5f, 12f, 18f);
                InventoryUIFactory.Size(b.icon, s, s, 0f);
            }
            TextMeshProUGUI t = Label(b.face, label, fontMax, Color.white,
                kind == RuneButtonKind.Primary || kind == RuneButtonKind.Danger ? FontStyles.Bold : FontStyles.Normal, TextAlignmentOptions.Center);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.enableAutoSizing = true;
            t.fontSizeMin = Mathf.Min(10f, fontMax);
            t.fontSizeMax = fontMax;
            InventoryUIFactory.Size(t, -1f, Mathf.Max(10f, height - 4f), icon.HasValue ? 0f : 1f);
            b.label = t;
            LayoutElement le = InventoryUIFactory.Size(b, width > 0f ? width : -1f, height, width > 0f ? 0f : 1f);
            if (width <= 0f) le.minWidth = 36f;
            if (onClick != null) b.onClick.AddListener(onClick);
            b.Refresh();
            return b;
        }

        /// <summary>A round button holding only an icon (close, move up, move down).</summary>
        public static RuneButton IconButton(Transform parent, RuneIcon icon, UnityAction onClick, bool onPaper = false, float size = 34f,
            RuneButtonKind kind = RuneButtonKind.Quiet)
        {
            RuneButton b = MakeButton("Button " + icon, parent, kind, onPaper, Mathf.RoundToInt(size * 0.5f));
            b.icon = Img("Icon", b.face, RuneUIArt.Icon(icon), Color.white);
            UITheme.Place(b.icon.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-size * 0.3f, -size * 0.3f),
                new Vector2(size * 0.3f, size * 0.3f));
            InventoryUIFactory.Size(b, size, size, 0f);
            if (onClick != null) b.onClick.AddListener(onClick);
            b.Refresh();
            return b;
        }

        /// <summary>
        /// A row of a list: a card that lights up under the pointer, with a face to put content in (laid out left to right).
        /// Mark the selected row with <see cref="RuneButton.Chosen"/>.
        /// </summary>
        public static RuneButton Row(Transform parent, float height, UnityAction onClick, bool onPaper = false, float spacing = 12f)
        {
            RuneButton b = MakeButton("Row", parent, RuneButtonKind.Row, onPaper, RadiusCard);
            HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(b.face.gameObject, spacing);
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.padding = new RectOffset(12, 12, 6, 6);
            LayoutElement le = InventoryUIFactory.Size(b, -1f, height, 1f);
            le.minHeight = height;
            if (onClick != null) b.onClick.AddListener(onClick);
            b.Refresh();
            return b;
        }

        /// <summary>A row that is not a button (a card that holds its own buttons); returns it (its content goes left to right).</summary>
        public static RectTransform Tile(Transform parent, float height, bool onPaper = false, float spacing = 12f)
        {
            Image bg = Rounded("Tile", parent, onPaper ? A(PaperDeep, 0.6f) : Panel, RadiusCard);
            OutlineOver(bg.transform, onPaper ? A(Gilded, 0.3f) : A(Line, 0.1f));
            HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(bg.gameObject, spacing);
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.padding = new RectOffset(12, 12, 6, 6);
            LayoutElement le = InventoryUIFactory.Size(bg, -1f, height, 1f);
            le.minHeight = height;
            return bg.rectTransform;
        }

        private static RuneButton MakeButton(string name, Transform parent, RuneButtonKind kind, bool onPaper, int radius)
        {
            Image fill = InventoryUIFactory.Panel(name, parent, Color.white);
            fill.sprite = UITheme.RoundedSprite(radius);
            fill.type = Image.Type.Sliced;
            var b = fill.gameObject.AddComponent<RuneButton>();
            b.transition = Selectable.Transition.None;
            b.kind = kind;
            b.onPaper = onPaper;
            b.fill = fill;
            b.targetGraphic = fill;
            b.outline = Img("Outline", fill.transform, RuneUIArt.Outline(radius, 1.5f), Color.clear, Image.Type.Sliced);
            InventoryUIFactory.Stretch(b.outline.rectTransform, -1f, -1f);
            b.face = InventoryUIFactory.Rect("Face", fill.transform);
            InventoryUIFactory.Stretch(b.face);
            Navigation nav = b.navigation;
            nav.mode = Navigation.Mode.None; // the windows are used with the pointer; arrow keys stay with the game
            b.navigation = nav;
            return b;
        }

        /// <summary>The colours of a button in a state (used by <see cref="RuneButton"/>).</summary>
        public static void ButtonColors(RuneButtonKind kind, bool onPaper, bool disabled, bool hover, bool pressed, bool chosen,
            out Color fill, out Color outline, out Color label)
        {
            Color clear = new Color(0f, 0f, 0f, 0f);
            if (!onPaper)
            {
                switch (kind)
                {
                    case RuneButtonKind.Primary:
                        fill = Accent; outline = new Color(1f, 0.92f, 0.7f, 0.5f); label = C(Tokens.PrimaryLabel);
                        if (hover) fill = Color.Lerp(Accent, Color.white, 0.18f);
                        if (pressed) fill = Color.Lerp(Accent, Color.black, 0.14f);
                        break;
                    case RuneButtonKind.Danger:
                        fill = C(Tokens.DangerFill); outline = A(Bad, 0.5f); label = C(Tokens.DangerLabel);
                        if (hover) { fill = Color.Lerp(fill, Bad, 0.22f); outline = A(Bad, 0.85f); }
                        if (pressed) fill = Color.Lerp(C(Tokens.DangerFill), Color.black, 0.2f);
                        break;
                    case RuneButtonKind.Quiet:
                        fill = clear; outline = clear; label = Muted;
                        if (hover) { fill = A(PanelHi, 0.9f); label = Text; }
                        if (pressed) { fill = Sunken; label = Text; }
                        break;
                    case RuneButtonKind.Row:
                        fill = Panel; outline = A(Line, 0.1f); label = Text;
                        if (chosen) { fill = PanelHi; outline = A(Accent, 0.85f); }
                        if (hover) { fill = Color.Lerp(PanelHi, Line, chosen ? 0.06f : 0.03f); outline = A(chosen ? Accent : Line, chosen ? 1f : 0.35f); }
                        if (pressed) fill = Sunken;
                        break;
                    case RuneButtonKind.Tab:
                        fill = clear; outline = A(Line, 0.14f); label = Muted;
                        if (chosen) { fill = TabChosen; outline = A(Accent, 0.95f); label = Accent; }
                        if (hover) { fill = chosen ? Color.Lerp(TabChosen, Amber, 0.08f) : A(PanelHi, 0.9f); outline = chosen ? Accent : A(Line, 0.45f); if (!chosen) label = Text; }
                        if (pressed) { fill = Sunken; if (!chosen) label = Text; }
                        break;
                    case RuneButtonKind.Soft:
                        fill = clear; outline = A(Line, 0.3f); label = Text;
                        if (chosen) { fill = PanelHi; outline = A(Accent, 0.9f); label = Accent; }
                        if (hover) { fill = A(PanelHi, 0.9f); outline = A(chosen ? Accent : Line, chosen ? 1f : 0.6f); }
                        if (pressed) fill = Sunken;
                        break;
                    default:
                        fill = Panel; outline = A(Line, 0.42f); label = Text;
                        if (chosen) { fill = PanelHi; outline = A(Accent, 0.9f); label = Accent; }
                        if (hover) { fill = PanelHi; outline = A(Line, 0.8f); }
                        if (pressed) fill = Sunken;
                        break;
                }
                bool bare = kind == RuneButtonKind.Quiet || kind == RuneButtonKind.Tab || kind == RuneButtonKind.Soft;
                if (disabled && chosen)
                {
                    // The chosen one of a list that cannot be chosen again (the book that is open): it stays lit, without hover.
                    fill = kind == RuneButtonKind.Tab ? TabChosen : PanelHi;
                    outline = A(Accent, 0.85f);
                    label = Accent;
                }
                else if (disabled)
                {
                    fill = bare ? clear : A(Panel, 0.75f);
                    outline = kind == RuneButtonKind.Quiet ? clear : A(Line, bare ? 0.08f : 0.12f);
                    label = Faint;
                }
                return;
            }
            switch (kind)
            {
                case RuneButtonKind.Primary:
                    fill = Ink; outline = A(Gilded, 0.6f); label = Paper;
                    if (hover) fill = Color.Lerp(Ink, Gilded, 0.25f);
                    if (pressed) fill = Color.Lerp(Ink, Color.black, 0.25f);
                    break;
                case RuneButtonKind.Danger:
                    fill = clear; outline = A(C(Tokens.InkBad), 0.75f); label = C(Tokens.InkBad);
                    if (hover) fill = A(C(Tokens.InkBad), 0.12f);
                    if (pressed) fill = A(C(Tokens.InkBad), 0.22f);
                    break;
                case RuneButtonKind.Quiet:
                    fill = clear; outline = clear; label = InkMuted;
                    if (hover) { fill = A(PaperDeep, 0.9f); label = Ink; }
                    if (pressed) { fill = PaperEdge; label = Ink; }
                    break;
                case RuneButtonKind.Row:
                    fill = clear; outline = clear; label = Ink;
                    if (chosen) { fill = PaperDeep; outline = A(Gilded, 0.85f); }
                    if (hover) { fill = chosen ? Color.Lerp(PaperDeep, PaperEdge, 0.35f) : A(PaperDeep, 0.9f); outline = A(Gilded, chosen ? 1f : 0.35f); }
                    if (pressed) fill = PaperEdge;
                    break;
                case RuneButtonKind.Tab:
                    fill = clear; outline = A(InkMuted, 0.25f); label = InkMuted;
                    if (chosen) { fill = PaperDeep; outline = A(Gilded, 0.95f); label = Ink; }
                    if (hover) { fill = chosen ? Color.Lerp(PaperDeep, PaperEdge, 0.35f) : A(PaperDeep, 0.9f); outline = chosen ? Gilded : A(InkMuted, 0.5f); label = Ink; }
                    if (pressed) { fill = PaperEdge; label = Ink; }
                    break;
                case RuneButtonKind.Soft:
                    fill = clear; outline = A(InkMuted, 0.45f); label = Ink;
                    if (chosen) { fill = PaperDeep; outline = A(Gilded, 0.9f); }
                    if (hover) { fill = A(PaperDeep, 0.9f); outline = A(chosen ? Gilded : Ink, 0.7f); }
                    if (pressed) fill = PaperEdge;
                    break;
                default:
                    fill = clear; outline = A(InkMuted, 0.6f); label = Ink;
                    if (chosen) { fill = PaperDeep; outline = A(Gilded, 0.9f); }
                    if (hover) { fill = PaperDeep; outline = A(Ink, 0.85f); }
                    if (pressed) fill = PaperEdge;
                    break;
            }
            if (disabled && chosen)
            {
                fill = PaperDeep;
                outline = A(Gilded, 0.85f);
                label = Ink;
            }
            else if (disabled)
            {
                fill = clear;
                outline = kind == RuneButtonKind.Quiet || kind == RuneButtonKind.Row ? clear : A(InkFaint, 0.35f);
                label = InkFaint;
            }
        }

        public static Color A(Color c, float alpha) => new Color(c.r, c.g, c.b, alpha);

        /// <summary>The fill of the open tab on a dark window: the raised panel warmed toward amber.</summary>
        public static readonly Color TabChosen = C(Tokens.TabChosen);

        // ------------------------------------------------------------------ cards, pages and lists
        /// <summary>A card on the dark window: a slightly lighter panel with a faint gold edge; returns its vertical content.</summary>
        public static RectTransform Card(Transform parent, string name, int padding = 16, float spacing = 10f, Color? color = null)
        {
            Image bg = Rounded(name, parent, color ?? Panel, RadiusCard);
            OutlineOver(bg.transform, A(Line, 0.12f));
            VerticalLayoutGroup v = InventoryUIFactory.Vertical(bg.gameObject, padding, spacing, false);
            v.childForceExpandHeight = false;
            return bg.rectTransform;
        }

        /// <summary>A parchment page; returns it (its children are laid out top to bottom with the given padding).</summary>
        public static RectTransform Page(Transform parent, string name, int padX = 30, int padY = 26, float spacing = 10f)
        {
            Image page = Img(name, parent, RuneUIArt.Parchment, Color.white, Image.Type.Sliced);
            page.raycastTarget = true;
            VerticalLayoutGroup v = InventoryUIFactory.Vertical(page.gameObject, 0, spacing, false);
            v.padding = new RectOffset(padX, padX, padY, padY);
            v.childForceExpandHeight = false;
            return page.rectTransform;
        }

        /// <summary>
        /// A scrolling list (top to bottom) that fades softly at its top and bottom edges, with a thin scrollbar that shows
        /// only when needed; returns the content to put rows in. Give the returned list's root (<c>content.parent.parent</c>)
        /// a size with a layout element, or let it take the free height (it does by default).
        /// </summary>
        public static RectTransform Scroll(Transform parent, string name, out ScrollRect scroll, float spacing = 8f, bool onPaper = false,
            int padX = 2)
        {
            RectTransform root = InventoryUIFactory.Rect(name, parent);
            LayoutElement le = InventoryUIFactory.Size(root, -1f, 60f, 1f);
            le.flexibleHeight = 1f;

            RectTransform viewport = InventoryUIFactory.Rect("Viewport", root);
            UITheme.Place(viewport, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-12f, 0f));
            RectMask2D mask = viewport.gameObject.AddComponent<RectMask2D>();
            mask.softness = new Vector2Int(0, 12);
            Image catcher = viewport.gameObject.AddComponent<Image>();
            catcher.color = new Color(0f, 0f, 0f, 0f); // lets the wheel scroll over empty space too

            RectTransform content = InventoryUIFactory.Rect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = content.offsetMax = Vector2.zero;
            VerticalLayoutGroup v = InventoryUIFactory.Vertical(content.gameObject, 0, spacing, true);
            v.padding = new RectOffset(padX, padX, 12, 14);
            v.childForceExpandHeight = false;

            RectTransform bar = InventoryUIFactory.Rect("Scrollbar", root);
            UITheme.Place(bar, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-7f, 10f), new Vector2(-1f, -10f));
            RectTransform sliding = UITheme.Area("Sliding Area", bar, Vector2.zero, Vector2.one);
            Image handle = Rounded("Handle", sliding, Color.white, 3);
            handle.raycastTarget = true;
            InventoryUIFactory.Stretch(handle.rectTransform);
            Scrollbar sb = bar.gameObject.AddComponent<Scrollbar>();
            sb.handleRect = handle.rectTransform;
            sb.targetGraphic = handle;
            sb.direction = Scrollbar.Direction.BottomToTop;
            ColorBlock cb = sb.colors;
            Color baseHandle = onPaper ? A(InkMuted, 0.35f) : A(Line, 0.28f);
            cb.normalColor = baseHandle;
            cb.highlightedColor = onPaper ? A(Ink, 0.6f) : A(Line, 0.55f);
            cb.pressedColor = onPaper ? A(Ink, 0.75f) : A(Accent, 0.8f);
            cb.selectedColor = baseHandle;
            cb.disabledColor = A(baseHandle, 0f);
            sb.colors = cb;
            Navigation nav = sb.navigation;
            nav.mode = Navigation.Mode.None;
            sb.navigation = nav;

            scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 36f;
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.verticalScrollbar = sb;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return content;
        }

        /// <summary>An empty list's friendly message: an icon, a line in italics and, optionally, a hint under it.</summary>
        public static RectTransform Empty(Transform parent, RuneIcon icon, string text, bool onPaper = false, string hint = null)
        {
            RuneInk ink = InkFor(onPaper);
            RectTransform box = UITheme.Column("Empty", parent, 0, 6f);
            VerticalLayoutGroup v = box.GetComponent<VerticalLayoutGroup>();
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = true;
            v.padding = new RectOffset(16, 16, 22, 18);
            RectTransform iconRow = InventoryUIFactory.Rect("Icon Row", box);
            InventoryUIFactory.Size(iconRow, -1f, 34f, 1f);
            Image img = Img("Icon", iconRow, RuneUIArt.Icon(icon), A(onPaper ? Gilded : Accent, 0.65f));
            UITheme.Place(img.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-15f, -15f), new Vector2(15f, 15f));
            Paragraph(box, text, 16f, ink.muted, FontStyles.Italic, TextAlignmentOptions.Top);
            if (!string.IsNullOrEmpty(hint))
                Paragraph(box, hint, 14f, ink.faint, FontStyles.Normal, TextAlignmentOptions.Top);
            return box;
        }

        // ------------------------------------------------------------------ small pieces
        /// <summary>A small rounded tag ("Rank 2", "Composite", "Key 1") in <paramref name="color"/>.</summary>
        public static RectTransform Chip(Transform parent, string text, Color color, bool onPaper = false, RuneIcon? icon = null)
        {
            Image bg = Rounded("Chip", parent, A(color, onPaper ? 0.1f : 0.13f), RadiusChip);
            OutlineOver(bg.transform, A(color, 0.5f), RadiusChip, 1.2f);
            HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(bg.gameObject, 5f);
            h.padding = new RectOffset(9, 10, 2, 2);
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleCenter;
            float w = 19f;
            if (icon.HasValue)
            {
                Image i = Img("Icon", bg.transform, RuneUIArt.Icon(icon.Value), color);
                InventoryUIFactory.Size(i, 13f, 13f, 0f);
                w += 18f;
            }
            TextMeshProUGUI t = Label(bg.transform, text, 13.5f, color, FontStyles.Bold, TextAlignmentOptions.Center);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            float tw = Mathf.Ceil(t.GetPreferredValues(text).x) + 2f;
            InventoryUIFactory.Size(t, tw, 18f, 0f);
            InventoryUIFactory.Size(bg, w + tw, 24f, 0f);
            return bg.rectTransform;
        }

        /// <summary>A row for chips (they keep their own width, left to right).</summary>
        public static RectTransform ChipRow(Transform parent, float spacing = 6f)
        {
            RectTransform row = UITheme.Row("Chips", parent, 24f, spacing);
            HorizontalLayoutGroup h = row.GetComponent<HorizontalLayoutGroup>();
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            return row;
        }

        /// <summary>A meter: a sunken rounded track and a fill in <paramref name="color"/> that glides to its value.</summary>
        public static RuneMeter Meter(Transform parent, Color color, float height = 10f, bool onPaper = false)
        {
            int radius = Mathf.Max(2, Mathf.RoundToInt(height * 0.5f));
            Image track = Rounded("Meter", parent, onPaper ? A(PaperEdge, 0.9f) : Sunken, radius);
            InventoryUIFactory.Size(track, -1f, height, 1f);
            OutlineOver(track.transform, onPaper ? A(InkMuted, 0.25f) : A(Line, 0.1f), radius, 1f);
            RectTransform area = InventoryUIFactory.Rect("Fill Area", track.transform);
            InventoryUIFactory.Stretch(area, 1f, 1f);
            Image fill = Rounded("Fill", area, color, Mathf.Max(2, radius - 1));
            Image gloss = Img("Gloss", fill.transform, RuneUIArt.Sheen, new Color(1f, 1f, 1f, 0.22f));
            UITheme.Place(gloss.rectTransform, new Vector2(0f, 0.45f), Vector2.one, new Vector2(2f, 0f), new Vector2(-2f, -1f));
            RuneMeter m = track.gameObject.AddComponent<RuneMeter>();
            m.fill = fill.rectTransform;
            m.fillImage = fill;
            m.Snap(0f);
            return m;
        }

        /// <summary>A rune's sigil with its glow behind it (update it with <see cref="RuneSigilView.Show"/>).</summary>
        public static RuneSigilView Sigil(Transform parent, float size, bool glow = true, bool pulse = false)
        {
            RectTransform box = InventoryUIFactory.Rect("Sigil", parent);
            InventoryUIFactory.Size(box, size, size, 0f);
            RuneSigilView v = box.gameObject.AddComponent<RuneSigilView>();
            if (glow)
            {
                v.glow = Img("Glow", box, null, Color.clear);
                float g = size * RuneArtPixels.SigilGlowScale * 0.5f;
                UITheme.Place(v.glow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-g, -g), new Vector2(g, g));
                if (pulse)
                {
                    RunePulse p = v.glow.gameObject.AddComponent<RunePulse>();
                    p.target = v.glow;
                    p.low = 0.35f;
                    p.high = 0.8f;
                }
            }
            v.image = Img("Strokes", box, null, Color.clear);
            InventoryUIFactory.Stretch(v.image.rectTransform);
            return v;
        }

        /// <summary>A small icon image.</summary>
        public static Image Icon(Transform parent, RuneIcon icon, Color color, float size = 18f)
        {
            Image i = Img("Icon " + icon, parent, RuneUIArt.Icon(icon), color);
            InventoryUIFactory.Size(i, size, size, 0f);
            return i;
        }

        /// <summary>
        /// A message line that fades in when it changes (<see cref="RuneMessage.Show"/>): server answers, refusals, notes.
        /// </summary>
        public static RuneMessage Message(Transform parent, bool onPaper = false, float height = 26f)
        {
            RectTransform row = UITheme.Row("Message", parent, height, 8f);
            HorizontalLayoutGroup h = row.GetComponent<HorizontalLayoutGroup>();
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            InventoryUIFactory.Size(row, -1f, height, 1f);
            RuneMessage m = row.gameObject.AddComponent<RuneMessage>();
            m.onPaper = onPaper;
            CanvasGroup g = row.gameObject.AddComponent<CanvasGroup>();
            g.blocksRaycasts = false;
            g.interactable = false;
            m.fade = row.gameObject.AddComponent<RuneFadeIn>();
            m.fade.group = g;
            m.icon = Icon(row, RuneIcon.Sparkle, Accent, 15f);
            m.text = Label(row, "", 15.5f, onPaper ? Ink : Text, FontStyles.Italic);
            m.text.textWrappingMode = TextWrappingModes.Normal;
            m.text.overflowMode = TextOverflowModes.Ellipsis;
            m.text.enableAutoSizing = true;
            m.text.fontSizeMin = 12f;
            m.text.fontSizeMax = 15.5f;
            InventoryUIFactory.Size(m.text, -1f, height, 1f);
            m.Show("");
            return m;
        }

        /// <summary>A themed slider (sunken track, honey fill, a round cream handle).</summary>
        public static Slider Slider(Transform parent, float min, float max, float value, bool whole, bool onPaper = false)
        {
            RectTransform root = InventoryUIFactory.Rect("Slider", parent);
            InventoryUIFactory.Size(root, -1f, 28f, 1f);
            Image track = Rounded("Track", root, onPaper ? PaperEdge : Sunken, 4);
            UITheme.Place(track.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, -4f), new Vector2(0f, 4f));
            track.raycastTarget = true;
            OutlineOver(track.transform, onPaper ? A(InkMuted, 0.3f) : A(Line, 0.12f), 4, 1f);
            RectTransform fillArea = UITheme.Area("Fill Area", root, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, -4f), new Vector2(-11f, 4f));
            Image fill = Rounded("Fill", fillArea, onPaper ? Gilded : Accent, 4);
            InventoryUIFactory.Stretch(fill.rectTransform);
            fill.rectTransform.offsetMax = new Vector2(11f, 0f);
            RectTransform handleArea = UITheme.Area("Handle Slide Area", root, Vector2.zero, Vector2.one, new Vector2(11f, 0f), new Vector2(-11f, 0f));
            Image handle = Rounded("Handle", handleArea, Color.white, 11);
            handle.raycastTarget = true;
            handle.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            handle.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            handle.rectTransform.sizeDelta = new Vector2(22f, 22f);
            OutlineOver(handle.transform, A(Amber, 0.9f), 11, 2f);
            var s = root.gameObject.AddComponent<UnityEngine.UI.Slider>();
            s.fillRect = fill.rectTransform;
            s.handleRect = handle.rectTransform;
            s.targetGraphic = handle;
            s.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            ColorBlock c = s.colors;
            c.normalColor = onPaper ? Paper : Text;
            c.highlightedColor = Color.white;
            c.pressedColor = Accent;
            c.selectedColor = onPaper ? Paper : Text;
            c.disabledColor = onPaper ? A(InkFaint, 0.6f) : A(Faint, 0.6f);
            c.colorMultiplier = 1f;
            s.colors = c;
            Navigation nav = s.navigation;
            nav.mode = Navigation.Mode.None;
            s.navigation = nav;
            s.minValue = min;
            s.maxValue = max;
            s.wholeNumbers = whole;
            s.value = value;
            return s;
        }

        /// <summary>A themed checkbox with its label (the whole row can be clicked).</summary>
        public static Toggle Toggle(Transform parent, string label, bool value, UnityAction<bool> onChanged, bool onPaper = false)
        {
            Image row = InventoryUIFactory.Panel("Toggle " + label, parent, new Color(0f, 0f, 0f, 0f));
            HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(row.gameObject, 10f);
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            InventoryUIFactory.Size(row, -1f, 30f, 1f);
            Image box = Rounded("Box", row.transform, onPaper ? PaperDeep : Sunken, 6);
            box.raycastTarget = true;
            InventoryUIFactory.Size(box, 22f, 22f, 0f);
            OutlineOver(box.transform, onPaper ? A(InkMuted, 0.6f) : A(Line, 0.45f), 6, 1.5f);
            Image check = Img("Check", box.transform, RuneUIArt.Icon(RuneIcon.Check), onPaper ? Ink : Accent);
            InventoryUIFactory.Stretch(check.rectTransform, 2f, 2f);
            RuneInk ink = InkFor(onPaper);
            TextMeshProUGUI t = Label(row.transform, label, 15.5f, ink.muted);
            InventoryUIFactory.Size(t, -1f, 26f, 1f);
            Toggle toggle = row.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = box;
            toggle.graphic = check;
            toggle.isOn = value;
            ColorBlock c = toggle.colors;
            c.highlightedColor = new Color(1.25f, 1.2f, 1.1f, 1f);
            toggle.colors = c;
            Navigation nav = toggle.navigation;
            nav.mode = Navigation.Mode.None;
            toggle.navigation = nav;
            if (onChanged != null) toggle.onValueChanged.AddListener(onChanged);
            return toggle;
        }

        /// <summary>A themed text field.</summary>
        public static TMP_InputField Input(Transform parent, string placeholder, int characterLimit, float height = 44f, bool onPaper = false)
        {
            TMP_InputField field = UITheme.Input("Input", parent, placeholder, characterLimit, height);
            if (field.TryGetComponent(out Image bg))
            {
                bg.sprite = UITheme.RoundedSprite(RadiusButton);
                bg.type = Image.Type.Sliced;
                bg.color = Color.white;
                ColorBlock c = field.colors;
                c.normalColor = onPaper ? PaperDeep : Sunken;
                c.highlightedColor = onPaper ? Color.Lerp(PaperDeep, PaperEdge, 0.4f) : Color.Lerp(Sunken, PanelHi, 0.5f);
                c.selectedColor = onPaper ? Color.Lerp(PaperDeep, PaperEdge, 0.4f) : Color.Lerp(Sunken, PanelHi, 0.6f);
                c.pressedColor = c.selectedColor;
                field.colors = c;
                OutlineOver(bg.transform, onPaper ? A(InkMuted, 0.5f) : A(Line, 0.35f), RadiusButton, 1.5f);
            }
            if (field.textComponent != null)
            {
                field.textComponent.color = onPaper ? Ink : Text;
                field.textComponent.fontSize = 17f;
            }
            if (field.placeholder is TMP_Text ph)
            {
                ph.color = onPaper ? InkFaint : Faint;
                ph.fontSize = 17f;
            }
            field.caretColor = onPaper ? Ink : Accent;
            field.customCaretColor = true;
            field.selectionColor = onPaper ? A(Gilded, 0.3f) : A(Accent, 0.3f);
            return field;
        }

        /// <summary>
        /// A ribbon bookmark hanging from the top edge of <paramref name="page"/>, <paramref name="fromRight"/> units from its
        /// right edge (decoration, drawn under the page's content).
        /// </summary>
        public static Image Bookmark(Transform page, float fromRight, float length, Color color)
        {
            Image r = Img("Bookmark", page, RuneUIArt.Ribbon, color, Image.Type.Sliced);
            r.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            RectTransform rt = r.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(26f, length);
            rt.anchoredPosition = new Vector2(-fromRight, 8f);
            r.transform.SetAsFirstSibling();
            return r;
        }

        /// <summary>
        /// An open book filling <paramref name="parent"/> (which must have no layout of its own): two parchment pages side by
        /// side, with the shadow of the fold between them. The pages lay their children out top to bottom.
        /// </summary>
        public static void Book(Transform parent, out RectTransform left, out RectTransform right, float leftWeight = 1f, float rightWeight = 1.2f)
        {
            HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(parent.gameObject, -6f); // the pages meet in the fold
            h.childForceExpandHeight = true;
            left = Page(parent, "Left Page", 30, 26, 8f);
            right = Page(parent, "Right Page", 32, 26, 10f);
            LayoutElement l = InventoryUIFactory.Size(left, -1f, -1f, leftWeight);
            l.flexibleHeight = 1f;
            LayoutElement r = InventoryUIFactory.Size(right, -1f, -1f, rightWeight);
            r.flexibleHeight = 1f;
            Color fold = new Color(0.25f, 0.13f, 0.05f, 0.4f);
            Image lf = Img("Fold", left, RuneUIArt.Gutter, fold);
            lf.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            UITheme.Place(lf.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-60f, 6f), new Vector2(-2f, -6f));
            lf.transform.SetAsFirstSibling();
            Image rf = Img("Fold", right, RuneUIArt.Gutter, fold);
            rf.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            UITheme.Place(rf.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(2f, 6f), new Vector2(60f, -6f));
            rf.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            rf.transform.SetAsFirstSibling();
        }

        // ------------------------------------------------------------------ rich text
        /// <summary>A short "label  value" line for a block of rich text, the label in the muted colour.</summary>
        public static void Fact(StringBuilder sb, RuneInk ink, string label, string value)
        {
            sb.Append(ink.Muted(label)).Append("  ").Append(value).Append('\n');
        }

        /// <summary>Starts a section of a block of rich text with a small-caps heading (a little space above it).</summary>
        public static void Section(StringBuilder sb, RuneInk ink, string title)
        {
            if (sb.Length > 0) sb.Append("<size=40%>\n</size>");
            sb.Append(ink.Heading(title)).Append('\n');
        }

        /// <summary>A bullet point (the dot in the faint colour), indented, wrapping under its own text.</summary>
        public static void Bullet(StringBuilder sb, RuneInk ink, string text)
        {
            sb.Append("<indent=1em>").Append(ink.Faint("•")).Append("<indent=2.1em>").Append(text).Append("</indent>\n");
        }
    }

    /// <summary>The parts of a window made by <see cref="RuneUI.Window"/>.</summary>
    public sealed class RuneWindow
    {
        /// <summary>The full-screen layer: show or hide the window with <see cref="Group"/>.</summary>
        public RectTransform Layer;
        public CanvasGroup Group;
        /// <summary>The window, centred (it shrinks to fit the screen).</summary>
        public RectTransform Root;
        /// <summary>What moves when the window opens.</summary>
        public RectTransform Sheet;
        public Image Body;
        public TextMeshProUGUI Title, Subtitle;
        public RuneButton CloseButton;
        /// <summary>Under the title: stats and chips (laid out top to bottom; empty by default).</summary>
        public RectTransform Extras;
        public RectTransform Divider;
        /// <summary>The main area (takes the free height).</summary>
        public RectTransform Content;
        /// <summary>The bottom row (left to right).</summary>
        public RectTransform Footer;
        public RuneWindowMotion Motion;

        /// <summary>Plays the opening motion (call it after showing the window).</summary>
        public void Play()
        {
            if (Motion != null) Motion.Play();
        }
    }

    /// <summary>A rune sigil and its glow, shown in the rune's colour.</summary>
    [AddComponentMenu("")]
    public sealed class RuneSigilView : MonoBehaviour
    {
        public Image image, glow;

        /// <summary>Shows <paramref name="runeId"/>'s sigil in <paramref name="color"/> (already made readable for its surface).</summary>
        public void Show(string runeId, Color color, float glowAlpha = 0.55f)
        {
            if (image != null)
            {
                image.sprite = RuneUIArt.Sigil(runeId);
                image.color = color;
            }
            if (glow != null)
            {
                glow.sprite = RuneUIArt.SigilGlow(runeId);
                glow.color = new Color(color.r, color.g, color.b, glowAlpha);
                RunePulse p = glow.GetComponent<RunePulse>();
                if (p != null)
                {
                    p.low = glowAlpha * 0.6f;
                    p.high = Mathf.Min(1f, glowAlpha * 1.35f);
                }
            }
        }
    }

    /// <summary>A message line that fades in each time its text changes, with an icon for its tone.</summary>
    [AddComponentMenu("")]
    public sealed class RuneMessage : MonoBehaviour
    {
        public TextMeshProUGUI text;
        public Image icon;
        public RuneFadeIn fade;
        public bool onPaper;

        /// <summary>The kinds of message (they set the icon and its colour).</summary>
        public enum Tone { Info, Good, Warn, Bad }

        public string Current => text != null ? text.text : "";

        public void Show(string message, Tone tone = Tone.Info)
        {
            if (text == null) return;
            message = message ?? "";
            bool changed = message != text.text;
            text.text = message;
            bool any = message.Length > 0;
            if (icon != null)
            {
                icon.enabled = any;
                RuneInk ink = RuneUI.InkFor(onPaper);
                switch (tone)
                {
                    case Tone.Good: icon.sprite = RuneUIArt.Icon(RuneIcon.Check); icon.color = ink.good; break;
                    case Tone.Warn: icon.sprite = RuneUIArt.Icon(RuneIcon.Diamond); icon.color = ink.warn; break;
                    case Tone.Bad: icon.sprite = RuneUIArt.Icon(RuneIcon.Diamond); icon.color = ink.bad; break;
                    default: icon.sprite = RuneUIArt.Icon(RuneIcon.Sparkle); icon.color = ink.accent; break;
                }
            }
            if (changed && any && fade != null) fade.Play();
        }
    }
}
