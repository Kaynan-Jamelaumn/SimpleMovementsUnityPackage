using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// The look of the counters where things change hands for money (the player market, the Black Market): an open ledger on a leather board. Dark ink on bright
/// paper, sums in large figures beside a coin, things in slots, buttons one sees from afar. Everything is built from code, with the pictures of
/// <see cref="LedgerArt"/> and the typefaces in Resources/Ledger; without those the game's own font is used.
/// </summary>
public static class LedgerUI
{
    // ------------------------------------------------------------------ colours (every ink is read easily on the paper it is meant for: tested)

    /// <summary>On paper: what matters, what goes with it, what is wrong, what is good.</summary>
    public static readonly Color Ink = RuneUI.C(0x33231A), Soft = RuneUI.C(0x5C4735), Red = RuneUI.C(0x94291C), Green = RuneUI.C(0x2A5F31);
    /// <summary>On leather: text, and what shines.</summary>
    public static readonly Color Cream = RuneUI.C(0xF8EED9), Gold = RuneUI.C(0xF6CC78);
    /// <summary>The paper, a slip on it, the line between two rows, the dark band of what is chosen, the light on a chosen row.</summary>
    public static readonly Color Paper = RuneUI.C(0xF5E9CD), Slip = RuneUI.C(0xFBF3DF), Line = RuneUI.C(0x8A6A3E), Band = RuneUI.C(0x55382A), Lit = RuneUI.C(0xFBDD94);

    private static readonly Color Clear = new Color(0f, 0f, 0f, 0f);

    // ------------------------------------------------------------------ typefaces

    public enum Face { Body, Bold, Head }

    private static readonly string[] files = { "Ledger/LibreBaskerville-Regular", "Ledger/LibreBaskerville-Bold", "Ledger/Cinzel-Bold" };
    private static readonly TMP_FontAsset[] faces = new TMP_FontAsset[3];
    private static readonly bool[] tried = new bool[3];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Array.Clear(faces, 0, faces.Length);
        Array.Clear(tried, 0, tried.Length);
        prepared = false;
    }

    private const string Letters = "etaoinsrhldcumfgpywbvkxjzqETAOINSRHLDCUMFGPYWBVKXJZQ0123456789.,:;?!'()+-−/%·…";
    private static bool prepared;

    /// <summary>
    /// Paints the pictures and the letters before a window needs them, a few in each frame: else the game would stand still for a moment when the first one
    /// opens. An NPC that opens such windows runs it when it comes into the scene; it does its work once.
    /// </summary>
    public static IEnumerator Prepare()
    {
        if (prepared || Application.isBatchMode)   // (a server without a screen has nobody to show them)
            yield break;
        prepared = true;
        yield return null;
        foreach (Sprite _ in LedgerArt.OneByOne())
            yield return null;
        Coin(CurrencyDefinition.Default);
        var ruler = new GameObject("Ledger letters");   // (it goes with the scene, should the NPC go before this is done)
        try
        {
            TextMeshProUGUI t = ruler.AddComponent<TextMeshProUGUI>();
            foreach (Face face in Enum.GetValues(typeof(Face)))
            {
                Write(t, face);
                for (int i = 0; i < Letters.Length; i += 5)
                {
                    yield return null;
                    t.GetPreferredValues(Letters.Substring(i, Mathf.Min(5, Letters.Length - i)));   // (a typeface draws what it is asked to measure)
                }
            }
        }
        finally
        {
            UnityEngine.Object.Destroy(ruler);
        }
    }

    /// <summary>A typeface of the ledger (null = it is not there: the game's own font does).</summary>
    public static TMP_FontAsset Font(Face face)
    {
        int i = (int)face;
        if (faces[i] != null || tried[i])
            return faces[i];
        tried[i] = true;
        Font file = Resources.Load<Font>(files[i]);
        if (file == null)
            return null;
        try
        {
            faces[i] = TMP_FontAsset.CreateFontAsset(file);   // (it fills itself with the letters that are needed)
            if (faces[i] != null)
                faces[i].name = file.name;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[UI] The font '{file.name}' could not be used ({e.Message}): the game's own font is used. Is Include Font Data on in its import settings?", file);
        }
        return faces[i];
    }

    public static void Write(TMP_Text t, Face face)
    {
        TMP_FontAsset f = Font(face);
        if (f != null)
            t.font = f;
        t.fontStyle = f == null && face != Face.Body ? FontStyles.Bold : FontStyles.Normal;
    }

    // ------------------------------------------------------------------ text

    /// <summary>
    /// One line that ends in "..." when it is too long; a width below 0 takes what is left. What it shows is taken as it is: a name with a &lt; in it is a name.
    /// </summary>
    public static TextMeshProUGUI Label(Transform parent, string text, float size, Color color, Face face = Face.Body, float width = -1f, float height = 28f,
        TextAlignmentOptions align = TextAlignmentOptions.Left)
    {
        TextMeshProUGUI t = InventoryUIFactory.Text("Text", parent, text, size, color, align);
        Write(t, face);
        t.richText = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Ellipsis;
        InventoryUIFactory.Size(t, width, height, width < 0f ? 1f : 0f);
        return t;
    }

    /// <summary>A label as wide as what stands in it.</summary>
    public static TextMeshProUGUI Tight(Transform parent, string text, float size, Color color, Face face = Face.Body, float height = 28f)
    {
        TextMeshProUGUI t = InventoryUIFactory.Text("Text", parent, text, size, color, TextAlignmentOptions.Left);
        Write(t, face);
        t.richText = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Size(t, -1f, height, 0f);
        return t;
    }

    /// <summary>Text that breaks into lines and is as high as they are.</summary>
    public static TextMeshProUGUI Paragraph(Transform parent, string text, float size, Color color, Face face = Face.Body)
    {
        TextMeshProUGUI t = InventoryUIFactory.Text("Paragraph", parent, text, size, color, TextAlignmentOptions.TopLeft);
        Write(t, face);
        t.richText = false;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.lineSpacing = 8f;
        return t;
    }

    private static readonly Regex coloured = new Regex("<color=#([0-9a-fA-F]{6})[0-9a-fA-F]{0,2}>");

    /// <summary>Rich text whose colours were chosen for a dark window, in inks that are read on paper: the same colours, as dark as they have to be.</summary>
    public static string OnPaper(string rich) => string.IsNullOrEmpty(rich) ? "" : coloured.Replace(rich, m =>
        $"<color={RuneArtPixels.Hex(RuneArtPixels.Readable(Convert.ToUInt32(m.Groups[1].Value, 16), RuneUI.U(Slip), 5.5))}>");

    /// <summary>A label that is written smaller, down to this size, before it is cut.</summary>
    public static T Shrinks<T>(T t, float least) where T : TMP_Text
    {
        t.fontSizeMax = t.fontSize;
        t.fontSizeMin = least;
        t.enableAutoSizing = true;
        return t;
    }

    // ------------------------------------------------------------------ rows and lines

    /// <summary>A row whose things keep their own height, in the middle of it.</summary>
    public static RectTransform Row(string name, Transform parent, float height, float spacing)
    {
        RectTransform row = UITheme.Row(name, parent, height, spacing);
        row.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
        return row;
    }

    /// <summary>A line ruled with ink.</summary>
    public static Image Rule(Transform parent, float alpha = 0.45f)
    {
        Image line = RuneUI.Img("Rule", parent, null, RuneUI.A(Line, alpha));
        InventoryUIFactory.Size(line, -1f, 1.5f, 1f);
        return line;
    }

    /// <summary>A slip of paper that holds things from top to bottom.</summary>
    public static RectTransform Note(Transform parent, string name, int padding = 18, float spacing = 8f, int above = -1)
    {
        Image slip = RuneUI.Img(name, parent, LedgerArt.Slip, Color.white, Image.Type.Sliced);
        VerticalLayoutGroup v = InventoryUIFactory.Vertical(slip.gameObject, padding, spacing, false);
        v.childForceExpandHeight = false;
        if (above >= 0)
            v.padding = new RectOffset(padding, padding, above, padding);
        return slip.rectTransform;
    }

    /// <summary>A list that scrolls; what is returned holds its rows.</summary>
    public static RectTransform Scroll(Transform parent, string name, out ScrollRect scroll, float spacing = 0f)
    {
        RectTransform content = RuneUI.Scroll(parent, name, out scroll, spacing, true, 0);
        content.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(0, 6, 2, 8);
        scroll.viewport.GetComponent<RectMask2D>().softness = Vector2Int.zero;
        Scrollbar bar = scroll.verticalScrollbar;
        UITheme.Place((RectTransform)bar.transform, new Vector2(1f, 0f), Vector2.one, new Vector2(-10f, 2f), new Vector2(0f, -2f));
        ColorBlock c = bar.colors;
        c.normalColor = c.selectedColor = RuneUI.A(Line, 0.7f);
        c.highlightedColor = c.pressedColor = RuneUI.A(Band, 0.95f);
        bar.colors = c;
        return content;
    }

    /// <summary>Nothing is there: a sign, what to say about it, and what could be done.</summary>
    public static RectTransform Empty(Transform parent, LedgerArt.Sign sign, out TextMeshProUGUI text, out TextMeshProUGUI hint)
    {
        RectTransform box = UITheme.Column("Empty", parent, 0, 10f);
        VerticalLayoutGroup v = box.GetComponent<VerticalLayoutGroup>();
        v.childAlignment = TextAnchor.UpperCenter;
        v.padding = new RectOffset(50, 50, 70, 20);
        RectTransform middle = InventoryUIFactory.Rect("Sign", box);
        InventoryUIFactory.Size(middle, -1f, 84f, 1f);
        Image image = RuneUI.Img("Picture", middle, LedgerArt.Of(sign), RuneUI.A(Line, 0.55f));
        UITheme.Place(image.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-38f, -38f), new Vector2(38f, 38f));
        text = Paragraph(box, "", 20f, Ink, Face.Bold);
        hint = Paragraph(box, "", 16f, Soft);
        text.alignment = hint.alignment = TextAlignmentOptions.Top;
        return box;
    }

    // ------------------------------------------------------------------ buttons

    public enum Look
    {
        /// <summary>What one came for: buy, put up for sale.</summary>
        Gold,
        /// <summary>Everything else one can do.</summary>
        Paper,
        /// <summary>What cannot be undone: the second click.</summary>
        Red,
        /// <summary>A tab the page grows out of.</summary>
        Tab,
        /// <summary>One of a few, side by side or in a column: the chosen one is a dark band.</summary>
        Choice,
        /// <summary>A line of a list.</summary>
        Row,
    }

    /// <summary>Gives a button another look (a second click turns it red).</summary>
    public static void Dress(RuneButton b, Look look)
    {
        RuneButtonPaint paint;
        switch (look)
        {
            case Look.Gold: paint = Painted(LedgerArt.GoldButton, RuneUI.C(0x35200E)); break;
            case Look.Paper: paint = Painted(LedgerArt.PaperButton, Ink); break;
            case Look.Red:
                paint = Painted(LedgerArt.RedButton, RuneUI.C(0xFFF6E6));
                paint.disabledFill = RuneUI.C(0xDDD2BE, 0.85f);
                paint.disabledLabel = paint.label;
                break;
            case Look.Tab:
                paint = Painted(LedgerArt.Tab, RuneUI.C(0x4A3524));
                paint.fill = RuneUI.C(0xD8CCB2);
                paint.chosenFill = Color.white;
                paint.hoverVeil = 0.6f;
                paint.chosenLabel = Ink;
                break;
            case Look.Choice:
                paint = Flat(8);
                paint.fill = RuneUI.A(Line, 0.14f);
                paint.chosenFill = Band;
                paint.chosenLabel = Cream;
                paint.veil = Lit;
                paint.hoverVeil = 0.32f;
                break;
            default:
                paint = Flat(8);
                paint.chosenFill = Lit;
                paint.chosenOutline = RuneUI.C(0xB97A28);
                paint.veil = RuneUI.C(0xD9BE8C);
                paint.hoverVeil = 0.45f;
                break;
        }
        b.fill.type = Image.Type.Sliced;
        b.kind = look == Look.Row ? RuneButtonKind.Row : look == Look.Tab || look == Look.Choice ? RuneButtonKind.Tab : look == Look.Red ? RuneButtonKind.Danger : look == Look.Gold ? RuneButtonKind.Primary : RuneButtonKind.Secondary;
        b.Paint = paint;

        // A picture that has its colours: a little darker until the pointer is on it.
        RuneButtonPaint Painted(Sprite picture, Color label)
        {
            b.fill.sprite = picture;
            RuneButtonPaint p = RuneButtonPaint.Plain(RuneUI.C(0xEEEAE2), label, Clear);
            p.chosenOutline = p.disabledOutline = Clear;
            p.disabledFill = RuneUI.C(0xCFC4B0, 0.55f);
            p.disabledLabel = RuneUI.A(Soft, 0.85f);
            p.veil = Color.white;
            p.hoverVeil = 1f;
            return p;
        }

        RuneButtonPaint Flat(int radius)
        {
            b.fill.sprite = UITheme.RoundedSprite(radius);
            RuneButtonPaint p = RuneButtonPaint.Plain(Clear, Ink, Clear);
            p.chosenOutline = p.disabledOutline = p.disabledFill = Clear;
            p.disabledLabel = Soft;
            return p;
        }
    }

    private static RuneButton NewButton(string name, Transform parent, Look look, UnityAction click)
    {
        Image fill = InventoryUIFactory.Panel(name, parent, Color.white);
        var b = fill.gameObject.AddComponent<RuneButton>();
        b.transition = Selectable.Transition.None;
        b.onPaper = true;
        b.targetGraphic = b.fill = fill;
        b.face = InventoryUIFactory.Rect("Face", fill.transform);
        InventoryUIFactory.Stretch(b.face);
        if (look == Look.Row)
        {
            b.outline = RuneUI.Img("Outline", fill.transform, RuneUIArt.Outline(8, 2f), Clear, Image.Type.Sliced);
            InventoryUIFactory.Stretch(b.outline.rectTransform);
        }
        Navigation n = b.navigation;
        n.mode = Navigation.Mode.None;   // (these windows are used with the pointer; the arrow keys stay with the game)
        b.navigation = n;
        Dress(b, look);
        if (click != null)
            b.onClick.AddListener(click);
        return b;
    }

    /// <summary>A button with a label and, if there is one, a picture before it. A width below 0 takes what is left of its row.</summary>
    public static RuneButton Button(Transform parent, string label, UnityAction click, Look look, float width, float height, float size, Sprite icon = null, Face face = Face.Bold,
        TextAnchor align = TextAnchor.MiddleCenter)
    {
        RuneButton b = NewButton("Button " + label, parent, look, click);
        InventoryUIFactory.Size(b, width, height, width < 0f ? 1f : 0f);
        HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(b.face.gameObject, 9f);
        h.childAlignment = align;
        h.childForceExpandHeight = false;
        h.padding = new RectOffset(12, 12, 0, look == Look.Tab ? 2 : 0);
        if (icon != null)
        {
            b.icon = RuneUI.Img("Icon", b.face, icon, Color.white);
            InventoryUIFactory.Size(b.icon, height * 0.5f, height * 0.5f, 0f);
        }
        TextMeshProUGUI t = Tight(b.face, label, size, Color.white, face, height - 6f);
        t.alignment = align == TextAnchor.MiddleCenter ? TextAlignmentOptions.Center : TextAlignmentOptions.Left;
        t.overflowMode = TextOverflowModes.Ellipsis;
        b.label = Shrinks(t, Mathf.Min(size, 13f));
        b.Refresh();
        return b;
    }

    /// <summary>A square button with nothing but a picture on it.</summary>
    public static RuneButton IconButton(Transform parent, RuneIcon icon, UnityAction click, Look look, float size)
    {
        RuneButton b = NewButton("Button " + icon, parent, look, click);
        InventoryUIFactory.Size(b, size, size, 0f);
        b.icon = RuneUI.Img("Icon", b.face, RuneUIArt.Icon(icon), Color.white);
        float half = size * 0.27f;
        UITheme.Place(b.icon.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-half, -half), new Vector2(half, half));
        b.Refresh();
        return b;
    }

    /// <summary>A line of a list: things lie in its <see cref="RuneButton.face"/> from left to right.</summary>
    public static RuneButton ListRow(Transform parent, float height, UnityAction click, float spacing = 14f)
    {
        RuneButton b = NewButton("Row", parent, Look.Row, click);
        HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(b.face.gameObject, spacing);
        h.childForceExpandHeight = false;
        h.childAlignment = TextAnchor.MiddleLeft;
        h.padding = new RectOffset(8, 12, 0, 0);
        InventoryUIFactory.Size(b, -1f, height, 1f);
        Ruled(b.transform);
        return b;
    }

    /// <summary>A line of a list that is no button itself (it may hold some).</summary>
    public static RectTransform PlainRow(Transform parent, float height, float spacing = 14f)
    {
        RectTransform row = Row("Row", parent, height, spacing);
        row.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(8, 12, 0, 0);
        Ruled(row);
        return row;
    }

    private static void Ruled(Transform row)
    {
        Image line = RuneUI.Img("Rule", row, null, RuneUI.A(Line, 0.35f));
        line.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        UITheme.Place(line.rectTransform, Vector2.zero, new Vector2(1f, 0f), new Vector2(8f, -0.75f), new Vector2(-8f, 0.75f));
        line.transform.SetAsFirstSibling();
    }

    /// <summary>A name and a line under it; long ones are written smaller before they are cut.</summary>
    public static void Words(Transform parent, float size, float small, out TextMeshProUGUI name, out TextMeshProUGUI under)
    {
        RectTransform words = UITheme.Column("Words", parent, 0, 1f);
        words.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
        InventoryUIFactory.Size(words, 80f, -1f, 1f);
        name = Shrinks(Label(words, "", size, Ink, Face.Bold, -1f, Mathf.Round(size * 1.35f)), 13f);
        under = Shrinks(Label(words, "", small, Soft, Face.Body, -1f, Mathf.Round(small * 1.4f)), 12.5f);
    }

    // ------------------------------------------------------------------ things and money

    /// <summary>A slot a thing lies in, with how many there are in its corner.</summary>
    public sealed class Slot
    {
        private readonly TextMeshProUGUI count;
        private readonly Image picture;
        private readonly float edge;

        internal Slot(Transform parent, float size)
        {
            Image frame = RuneUI.Img("Slot", parent, LedgerArt.Slot, Color.white, Image.Type.Sliced);
            InventoryUIFactory.Size(frame, size, size, 0f);
            picture = RuneUI.Img("Picture", frame.transform, null, Color.white);
            picture.preserveAspect = true;
            edge = Mathf.Round(size * 0.12f);
            InventoryUIFactory.Stretch(picture.rectTransform, edge, edge);
            float high = Mathf.Clamp(size * 0.27f, 14f, 20f);
            count = InventoryUIFactory.Text("Count", frame.transform, "", high, Color.white, TextAlignmentOptions.BottomRight);
            Write(count, Face.Bold);
            count.richText = false;
            count.textWrappingMode = TextWrappingModes.NoWrap;
            RuneUI.Glow(count, new Color(0f, 0f, 0f, 1f));
            UITheme.Place(count.rectTransform, Vector2.zero, new Vector2(1f, 0f), new Vector2(4f, 3f), new Vector2(-6f, high * 1.5f + 3f));
        }

        /// <summary>The picture of a thing; one that has none is shown by the sign of its kind, if that is said.</summary>
        public void Show(Sprite sprite, bool dim = false, LedgerArt.Sign? instead = null)
        {
            bool own = sprite != null;
            picture.sprite = own ? sprite : instead.HasValue ? LedgerArt.Of(instead.Value) : null;
            picture.enabled = own || instead.HasValue;
            picture.color = RuneUI.A(own ? Color.white : RuneUI.C(0xD9BE8C), dim ? 0.45f : own ? 1f : 0.7f);
            float inset = own ? edge : edge * 2f;
            InventoryUIFactory.Stretch(picture.rectTransform, inset, inset);
        }

        /// <summary>How many lie in it (one alone needs no number).</summary>
        public void Count(int n) => count.text = n > 1 ? n > 9999 ? $"{n / 1000}k" : n.ToString("#,0") : "";
    }

    public static Slot NewSlot(Transform parent, float size) => new Slot(parent, size);

    /// <summary>A sum of money: a word before it if need be, the coin, the figures.</summary>
    public sealed class Sum
    {
        public readonly RectTransform Row;
        private readonly TextMeshProUGUI word, figures;
        private readonly Image coin;
        private readonly Color ink;
        private readonly float size;

        internal Sum(Transform parent, float size, Color ink, float width, float height, TextAnchor align)
        {
            this.ink = ink;
            this.size = size;
            Row = LedgerUI.Row("Sum", parent, height, Mathf.Round(size * 0.3f));
            Row.GetComponent<HorizontalLayoutGroup>().childAlignment = align;
            InventoryUIFactory.Size(Row, width > 0f ? width : -1f, height, width < 0f ? 1f : 0f);
            word = Tight(Row, "", Mathf.Clamp(size * 0.66f, 14f, 17f), RuneUI.A(ink, 0.85f), Face.Body, height);
            coin = RuneUI.Img("Coin", Row, null, Color.white);
            coin.preserveAspect = true;
            InventoryUIFactory.Size(coin, size * 1.05f, size * 1.05f, 0f);
            figures = Tight(Row, "", size, ink, Face.Bold, height);
        }

        /// <summary>What stands there, as one would say it ("from 12").</summary>
        public string Text => word.text.Length > 0 && Row.gameObject.activeSelf ? $"{word.text} {figures.text}" : figures.text;

        /// <summary>Shows a sum of this money (below 0 = nothing).</summary>
        public void Show(long sum, CurrencyDefinition money, string before = "", Color? color = null)
        {
            bool some = sum >= 0;
            coin.enabled = some;
            figures.text = some ? Figures(sum, money) : "";
            // (Hundreds of millions are written a little smaller: they stay on their plate.)
            figures.fontSize = size * Mathf.Min(1f, 10f / Mathf.Max(1, figures.text.Length));
            figures.color = color ?? ink;
            word.text = some ? before : "";
            if (word.gameObject.activeSelf != before.Length > 0)
                word.gameObject.SetActive(before.Length > 0);
            if (some)
                coin.sprite = Coin(money);
        }
    }

    /// <param name="width">Above 0: as wide as that. 0: as wide as what stands there. Below 0: what is left of the row.</param>
    public static Sum NewSum(Transform parent, float size, Color ink, float width, float height, TextAnchor align = TextAnchor.MiddleRight) => new Sum(parent, size, ink, width, height, align);

    /// <summary>The coin of a money: its own icon, else one of its colour.</summary>
    public static Sprite Coin(CurrencyDefinition money) => money != null && money.Icon != null ? money.Icon : LedgerArt.Coin(money != null ? money.Color : new Color(1f, 0.84f, 0.35f, 1f));

    /// <summary>"12,500"</summary>
    public static string Figures(long sum, CurrencyDefinition money)
    {
        int n = (int)Math.Max(0L, Math.Min(int.MaxValue, sum));
        return money != null ? money.FormatNumber(n) : n.ToString("N0");
    }

    /// <summary>"Usually ........ 52": what is known about a thing, a line each, made once and shown again and again.</summary>
    public sealed class Facts
    {
        private readonly Transform parent;
        private readonly List<(RectTransform row, TextMeshProUGUI word, Sum sum, TextMeshProUGUI text)> lines = new List<(RectTransform, TextMeshProUGUI, Sum, TextMeshProUGUI)>();
        private int used;

        internal Facts(Transform parent)
        {
            RectTransform box = UITheme.Column("Facts", parent, 0, 0f);
            this.parent = box;
        }

        public void Begin() => used = 0;

        public void Money(string word, long sum, CurrencyDefinition money, string before = "") => Next(word, true).sum.Show(sum, money, before);

        public void Say(string word, string text) => Next(word, false).text.text = text;

        public void End()
        {
            for (int i = used; i < lines.Count; i++)
                lines[i].row.gameObject.SetActive(false);
            parent.gameObject.SetActive(used > 0);
        }

        private (RectTransform row, TextMeshProUGUI word, Sum sum, TextMeshProUGUI text) Next(string word, bool sum)
        {
            if (used == lines.Count)
            {
                RectTransform row = LedgerUI.Row("Fact", parent, 28f, 10f);
                TextMeshProUGUI w = Label(row, "", 16f, Soft, Face.Body, -1f, 28f);
                lines.Add((row, w, NewSum(row, 18f, Ink, 190f, 28f), Label(row, "", 16f, Ink, Face.Bold, 230f, 28f, TextAlignmentOptions.Right)));
            }
            var line = lines[used++];
            line.row.gameObject.SetActive(true);
            line.word.text = word;
            line.sum.Row.gameObject.SetActive(sum);
            line.text.gameObject.SetActive(!sum);
            return line;
        }
    }

    public static Facts NewFacts(Transform parent) => new Facts(parent);

    /// <summary>A small red label with a number on it ("3 wait for you").</summary>
    public static RectTransform Pill(Transform parent, out TextMeshProUGUI text)
    {
        Image pill = RuneUI.Img("Pill", parent, LedgerArt.Pill, Color.white, Image.Type.Sliced);
        InventoryUIFactory.Size(pill, 34f, 26f, 0f);
        text = InventoryUIFactory.Text("Text", pill.transform, "", 15f, RuneUI.C(0xFFF6E6), TextAlignmentOptions.Center);
        Write(text, Face.Bold);
        text.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Stretch(text.rectTransform);
        return pill.rectTransform;
    }

    // ------------------------------------------------------------------ fields

    /// <summary>A field to write in: dark ink on the brightest paper. A sign may stand at its beginning.</summary>
    public static TMP_InputField Field(Transform parent, string hint, int letters, float width, float height, float size, LedgerArt.Sign? sign = null, bool figures = false)
    {
        TMP_InputField f = UITheme.Input("Input", parent, hint, letters, height);
        InventoryUIFactory.Size(f, width, height, width < 0f ? 1f : 0f);
        if (f.TryGetComponent(out UIRoundedImage round))
            UnityEngine.Object.DestroyImmediate(round);   // (it would put its own sprite back)
        if (f.TryGetComponent(out Image paper))
        {
            paper.sprite = LedgerArt.Field;
            paper.type = Image.Type.Sliced;
            paper.color = Color.white;
        }
        ColorBlock c = f.colors;
        c.normalColor = RuneUI.C(0xF6F0E2);
        c.highlightedColor = c.selectedColor = c.pressedColor = Color.white;
        c.disabledColor = RuneUI.C(0xE6DAC0);
        f.colors = c;
        float left = 12f;
        if (sign != null)
        {
            float half = height * 0.27f;
            Image picture = RuneUI.Img("Sign", f.transform, LedgerArt.Of(sign.Value), Soft);
            UITheme.Place(picture.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(11f, -half), new Vector2(11f + 2f * half, half));
            left = 18f + 2f * half;
        }
        if (f.textViewport != null)
            UITheme.Place(f.textViewport, Vector2.zero, Vector2.one, new Vector2(left, 3f), new Vector2(-10f, -3f));
        foreach (TMP_Text t in new[] { f.textComponent, f.placeholder as TMP_Text })
        {
            if (t == null)
                continue;
            bool written = t == f.textComponent;
            Write(t, written ? Face.Bold : Face.Body);
            t.color = written ? Ink : RuneUI.A(Soft, 0.9f);
            t.fontSize = written ? size : size * 0.9f;
            t.alignment = figures ? TextAlignmentOptions.Center : TextAlignmentOptions.Left;
        }
        f.caretColor = Ink;
        f.customCaretColor = true;
        f.caretWidth = 2;
        f.selectionColor = RuneUI.A(RuneUI.C(0xE9AE3C), 0.45f);
        Navigation n = f.navigation;
        n.mode = Navigation.Mode.None;   // (the arrow keys and W A S D do not lead from this field into the next one)
        f.navigation = n;
        return f;
    }

    // ------------------------------------------------------------------ the window

    /// <summary>The parts of a window in the ledger look.</summary>
    public sealed class Window
    {
        public RectTransform Layer, Root;
        /// <summary>The row of tabs above the page, the page (it has no layout of its own), the strip of leather below it.</summary>
        public RectTransform Tabs, Page, Footer;
        public RuneWindowMotion Motion;
        public RuneButton Close;
        public TextMeshProUGUI Title, Subtitle;
        public Image Seal;
        /// <summary>What the player has.</summary>
        public Sum Purse;
        public RuneMessage Message;
    }

    private const float Rim = 30f, HeadHeight = 82f, TabHeight = 50f, FootHeight = 46f;

    /// <summary>
    /// A window: the board, its head with a seal, the title, the purse and the button that closes it, a row for tabs (<paramref name="tabs"/>), the page, and a
    /// strip below for what the clerk says. It shrinks to fit a small screen and settles into place when it opens.
    /// </summary>
    public static Window NewWindow(Transform canvas, string name, Vector2 size, string title, string subtitle, bool tabs = true)
    {
        var w = new Window { Layer = InventoryUIFactory.Rect(name, canvas) };
        InventoryUIFactory.Stretch(w.Layer);
        w.Layer.gameObject.AddComponent<CanvasGroup>();
        Image dusk = RuneUI.Img("Vignette", w.Layer, RuneUIArt.Vignette, new Color(0.04f, 0.025f, 0.015f, 0.5f));
        InventoryUIFactory.Stretch(dusk.rectTransform);

        w.Root = InventoryUIFactory.Rect("Window", w.Layer);
        w.Root.anchorMin = w.Root.anchorMax = w.Root.pivot = new Vector2(0.5f, 0.5f);
        w.Root.sizeDelta = size;
        w.Root.gameObject.AddComponent<UIWindowFit>();
        RectTransform sheet = InventoryUIFactory.Rect("Sheet", w.Root);
        InventoryUIFactory.Stretch(sheet);
        w.Motion = w.Root.gameObject.AddComponent<RuneWindowMotion>();
        w.Motion.sheet = sheet;
        w.Motion.fade = sheet.gameObject.AddComponent<CanvasGroup>();
        w.Motion.playOnEnable = true;

        float shade = RuneArtPixels.ShadowInset;
        Image shadow = RuneUI.Img("Shadow", sheet, RuneUIArt.Shadow, new Color(0f, 0f, 0f, 0.75f), Image.Type.Sliced);
        UITheme.Place(shadow.rectTransform, Vector2.zero, Vector2.one, new Vector2(-shade, -shade - 12f), new Vector2(shade, shade - 12f));
        Image board = RuneUI.Img("Board", sheet, LedgerArt.Board, Color.white, Image.Type.Sliced);
        board.raycastTarget = true;   // the window catches the pointer: clicks never fall through to the world
        InventoryUIFactory.Stretch(board.rectTransform);
        Image grain = RuneUI.Img("Grain", sheet, RuneUIArt.Grain, new Color(0f, 0f, 0f, 0.16f), Image.Type.Tiled);
        InventoryUIFactory.Stretch(grain.rectTransform, 10f, 10f);

        // The head.
        RectTransform head = Row("Header", sheet, HeadHeight, 16f);
        UITheme.Place(head, new Vector2(0f, 1f), Vector2.one, new Vector2(Rim + 14f, -Rim + 14f - HeadHeight), new Vector2(-Rim - 6f, -Rim + 14f));
        w.Seal = RuneUI.Img("Seal", head, LedgerArt.Seal(), Color.white);
        InventoryUIFactory.Size(w.Seal, 74f, 74f, 0f);
        RectTransform titles = UITheme.Column("Titles", head, 0, 0f);
        titles.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
        InventoryUIFactory.Size(titles, -1f, HeadHeight - 6f, 1f);
        w.Title = Label(titles, title, 36f, Gold, Face.Head, -1f, 49f);
        RuneUI.Glow(w.Title, new Color(0f, 0f, 0f, 0.7f));
        w.Subtitle = Label(titles, subtitle, 16f, RuneUI.C(0xDCC9A8), Face.Body, -1f, 23f);
        Image plate = RuneUI.Img("Purse", head, LedgerArt.Plate, Color.white, Image.Type.Sliced);
        InventoryUIFactory.Size(plate, 210f, 52f, 0f);
        w.Purse = NewSum(plate.transform, 24f, Gold, -1f, 52f, TextAnchor.MiddleCenter);
        UITheme.Place(w.Purse.Row, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-12f, 0f));
        w.Close = IconButton(head, RuneIcon.Close, null, Look.Red, 46f);

        // The page, and the tabs that grow out of it.
        float top = Rim - 14f + HeadHeight + (tabs ? TabHeight : 8f);
        Image page = RuneUI.Img("Page", sheet, LedgerArt.Page, Color.white, Image.Type.Sliced);
        UITheme.Place(page.rectTransform, Vector2.zero, Vector2.one, new Vector2(Rim, Rim - 12f + FootHeight), new Vector2(-Rim, -top));
        Image fibres = RuneUI.Img("Grain", page.transform, RuneUIArt.Grain, RuneUI.C(0x8A6A3E, 0.07f), Image.Type.Tiled);
        InventoryUIFactory.Stretch(fibres.rectTransform, 2f, 2f);
        w.Page = InventoryUIFactory.Rect("Content", page.transform);
        UITheme.Place(w.Page, Vector2.zero, Vector2.one, new Vector2(22f, 18f), new Vector2(-22f, -18f));
        w.Tabs = Row("Tabs", sheet, TabHeight, 6f);
        HorizontalLayoutGroup h = w.Tabs.GetComponent<HorizontalLayoutGroup>();
        h.childAlignment = TextAnchor.LowerLeft;
        UITheme.Place(w.Tabs, new Vector2(0f, 1f), Vector2.one, new Vector2(Rim + 16f, -top - 2f), new Vector2(-Rim - 16f, -top + TabHeight - 2f));
        w.Tabs.gameObject.SetActive(tabs);

        // What the clerk says.
        w.Footer = Row("Footer", sheet, FootHeight, 12f);
        UITheme.Place(w.Footer, Vector2.zero, new Vector2(1f, 0f), new Vector2(Rim + 34f, Rim - 14f), new Vector2(-Rim - 34f, Rim - 14f + FootHeight));
        w.Message = RuneUI.Message(w.Footer, false, FootHeight - 6f);
        Write(w.Message.text, Face.Body);
        w.Message.text.color = Cream;
        w.Message.text.richText = false;
        w.Message.text.fontSize = w.Message.text.fontSizeMax = 17f;
        w.Message.text.fontSizeMin = 13f;
        w.Message.text.alignment = TextAlignmentOptions.Left;
        return w;
    }
}
