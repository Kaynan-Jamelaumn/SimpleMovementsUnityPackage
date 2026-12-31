using System;
using System.Collections.Generic;
using RuneMagic;
using UnityEngine;

/// <summary>
/// The pictures of the ledger look (<see cref="LedgerUI"/>): the leather board with its brass corners, paper, tabs, item slots, coins, buttons and fields, painted
/// in code the first time a window asks for them. No image file is needed. They have their colours already: show them untinted (white), or a little darker for
/// what is not under the pointer.
/// </summary>
public static class LedgerArt
{
    /// <summary>Little pictures: the kinds of goods, and what one does at a counter.</summary>
    public enum Sign { All, Weapon, Armor, Ring, Flask, Ingot, Pouch, Basket, Tag, Scroll, Parcel, Glass }

    private static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

    // ------------------------------------------------------------------ what windows ask for

    /// <summary>The board everything lies on: leather in a brass frame with corners (9-sliced).</summary>
    public static Sprite Board => Get("board", PaintBoard, Border(BoardBorder));
    public const float BoardBorder = 72f;
    /// <summary>The page of the ledger (9-sliced).</summary>
    public static Sprite Page => Get("page", PaintPage, Border(26f));
    /// <summary>A slip of paper on the page (9-sliced).</summary>
    public static Sprite Slip => Get("slip", PaintSlip, Border(16f));
    /// <summary>A paper tab: round at the top, open at the bottom (9-sliced).</summary>
    public static Sprite Tab => Get("tab", PaintTab, new Vector4(14f, 4f, 14f, 16f));
    /// <summary>A slot for an item: a dark well in a bronze frame (9-sliced).</summary>
    public static Sprite Slot => Get("slot", PaintSlot, Border(14f));
    /// <summary>The light around the chosen slot (9-sliced, a little larger than the slot).</summary>
    public static Sprite SlotGlow => Get("slotglow", PaintGlow, Border(18f));
    /// <summary>A coin of a currency's colour.</summary>
    public static Sprite Coin(Color color)
    {
        uint rgb = RuneUI.U(color);
        return Get("coin " + RuneArtPixels.Hex(rgb), () => PaintCoin(rgb), Vector4.zero, true);
    }
    /// <summary>A dark plate for a sum of money (9-sliced).</summary>
    public static Sprite Plate => Get("plate", PaintPlate, Border(16f));
    public static Sprite GoldButton => Get("gold", () => PaintButton(0xF7D386, 0xDDA244, 0xB97A28, 0x6B4316), Border(14f));
    public static Sprite PaperButton => Get("paper", () => PaintButton(0xFFF7E1, 0xEBD9B2, 0xD3BB8B, 0x9A7B4C), Border(14f));
    public static Sprite RedButton => Get("red", () => PaintButton(0xC9604C, 0xA03F30, 0x7E2C22, 0x571A14), Border(14f));
    /// <summary>A field to write in: bright paper, set in (9-sliced).</summary>
    public static Sprite Field => Get("field", PaintField, Border(12f));
    /// <summary>A small round label: a number of things, "wanted" (9-sliced).</summary>
    public static Sprite Pill => Get("pill", PaintPill, Border(13f));
    /// <summary>A seal of wax with scales on it, to hang on a window's head.</summary>
    public static Sprite Seal(uint wax = 0xA8382A) => Get("seal " + wax, () => PaintSeal(wax), Vector4.zero, true);

    public static Sprite Of(Sign sign) => Get("sign" + (int)sign, () => Paint(sign), Vector4.zero, true);

    /// <summary>All of it, painted one by one as somebody goes through it (see <see cref="LedgerUI.Prepare"/>).</summary>
    internal static IEnumerable<Sprite> OneByOne()
    {
        yield return Board;
        yield return Page;
        yield return Slip;
        yield return Tab;
        yield return Slot;
        yield return Plate;
        yield return GoldButton;
        yield return PaperButton;
        yield return RedButton;
        yield return Field;
        yield return Pill;
        yield return Seal();
        foreach (Sign sign in Enum.GetValues(typeof(Sign)))
            yield return Of(sign);
        // (These belong to all windows of the package.)
        yield return RuneUIArt.Vignette;
        yield return RuneUIArt.Shadow;
        yield return RuneUIArt.Grain;
        foreach (RuneIcon icon in new[] { RuneIcon.Close, RuneIcon.Sparkle, RuneIcon.Check, RuneIcon.Diamond, RuneIcon.ChevronLeft, RuneIcon.ChevronRight })
            yield return RuneUIArt.Icon(icon);
    }

    /// <summary>The sign that goes with a kind of goods, by its name ("Weapons").</summary>
    public static Sign For(string category)
    {
        bool Has(params string[] words) => Array.Exists(words, w => (category ?? "").IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
        return string.IsNullOrEmpty(category) ? Sign.All : Has("weapon", "ammo", "tool") ? Sign.Weapon : Has("armor", "armour", "cloth") ? Sign.Armor : Has("accessor", "jewel", "ring") ? Sign.Ring
            : Has("consum", "potion", "food", "drink") ? Sign.Flask : Has("material", "ore", "ingot", "resource") ? Sign.Ingot : Sign.Pouch;
    }

    private static Vector4 Border(float b) => new Vector4(b, b, b, b);

    private static Sprite Get(string key, Func<RunePixels> paint, Vector4 border, bool small = false)
    {
        if (sprites.TryGetValue(key, out Sprite known) && known != null)
            return known;
        RunePixels p = paint();
        var texture = new Texture2D(p.Width, p.Height, TextureFormat.RGBA32, small)
        {
            name = "Ledger " + key, wrapMode = TextureWrapMode.Clamp, filterMode = small ? FilterMode.Trilinear : FilterMode.Bilinear, hideFlags = HideFlags.DontSave,
        };
        var pixels = new Color32[p.Width * p.Height];
        for (int i = 0, j = 0; i < pixels.Length; i++, j += 4)
            pixels[i] = new Color32(p.Rgba[j], p.Rgba[j + 1], p.Rgba[j + 2], p.Rgba[j + 3]);
        texture.SetPixels32(pixels);
        texture.Apply(small, false);
        Sprite s = Sprite.Create(texture, new Rect(0f, 0f, p.Width, p.Height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        s.name = texture.name;
        s.hideFlags = HideFlags.DontSave;
        return sprites[key] = s;
    }

    // ------------------------------------------------------------------ painting (y goes up, as in a texture)

    /// <summary>A colour as three numbers, 0 to 1.</summary>
    private struct Ink
    {
        public float r, g, b;

        public Ink(uint rgb)
        {
            r = ((rgb >> 16) & 0xFF) / 255f;
            g = ((rgb >> 8) & 0xFF) / 255f;
            b = (rgb & 0xFF) / 255f;
        }

        public Ink To(Ink o, float t)
        {
            t = RuneArtPixels.Clamp01(t);
            return new Ink { r = r + (o.r - r) * t, g = g + (o.g - g) * t, b = b + (o.b - b) * t };
        }

        public Ink Lit(float f) => new Ink { r = r * f, g = g * f, b = b * f };
    }

    private static readonly Ink White = new Ink(0xFFFFFF), Black = new Ink(0x120A05);

    private static void Set(RunePixels p, int x, int y, Ink c, float alpha) => p.Set(x, y, Byte(c.r), Byte(c.g), Byte(c.b), Byte(alpha));

    private static byte Byte(float v) => (byte)Math.Round(RuneArtPixels.Clamp01(v) * 255f);

    /// <summary>1 inside a shape, 0 outside, soft for one pixel along its edge.</summary>
    private static float In(float distance) => RuneArtPixels.Clamp01(0.5f - distance);

    private static float Box(float x, float y, float inset, float size, float radius) => RuneArtPixels.RoundedRect(x, y, inset, inset, size - inset, size - inset, radius);

    /// <summary>How much light falls on the slope of a raised shape, from above and the left: -1 (away from it) to 1. <paramref name="shape"/> gives the distance to its edge.</summary>
    private static float Slope(Func<float, float, float> shape, float x, float y)
    {
        float gx = shape(x + 0.5f, y) - shape(x - 0.5f, y), gy = shape(x, y + 0.5f) - shape(x, y - 0.5f);
        return RuneArtPixels.Clamp01((gy * 0.8f - gx * 0.6f + 1f) * 0.5f) * 2f - 1f;
    }

    private static readonly Ink BrassDark = new Ink(0x5B3C17), Brass = new Ink(0xB98A42), BrassBright = new Ink(0xF6DFA2);

    /// <summary>Brass with this much light on it (-1 to 1).</summary>
    private static Ink Metal(float light) => light < 0f ? Brass.To(BrassDark, -light) : Brass.To(BrassBright, light);

    private static RunePixels PaintBoard()
    {
        const int size = 160;
        const float reach = 58f;
        var p = new RunePixels(size, size);
        Ink leather = new Ink(0x3A2719), deep = new Ink(0x1D120A), warm = new Ink(0x4D3522);
        float Outer(float x, float y) => RuneArtPixels.RoundedRect(x, y, 1f, 1f, size - 1f, size - 1f, 15f);
        float Inner(float x, float y) => RuneArtPixels.RoundedRect(x, y, 8f, 8f, size - 8f, size - 8f, 10f);
        // The fitting of a corner: what a circle leaves of it, cut straight at both ends.
        float Fitting(float x, float y)
        {
            float u = Math.Min(x, size - x), v = Math.Min(y, size - y);
            float hollow = 44f - (float)Math.Sqrt((u - reach - 4f) * (u - reach - 4f) + (v - reach - 4f) * (v - reach - 4f));
            return Math.Max(Math.Max(hollow, Math.Max(u, v) - reach), Outer(x, y));
        }
        Func<float, float, float> outside = Outer, plate = Fitting;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f, outer = Outer(fx, fy), inner = Inner(fx, fy);
                float u = Math.Min(fx, size - fx), v = Math.Min(fy, size - fy);
                float grain = RuneArtPixels.Fbm(fx / 5f, fy / 5f, 3u, 2) - 0.5f;
                Ink c = leather.To(warm, 0.35f + grain * 0.5f).To(deep, RuneArtPixels.Smooth(-26f, 0f, inner) * 0.75f);
                // A stitched line, drawn as one: the slices would pull stitches apart.
                c = c.To(new Ink(0xC59A55), In(Math.Abs(inner + 8f) - 0.6f) * 0.55f);
                // The rail.
                float rail = In(Math.Max(outer, -inner));
                if (rail > 0f)
                {
                    float round = 1f - Math.Abs((outer - -3.6f) / 3.4f);
                    c = c.To(Metal(Slope(outside, fx, fy) * 0.75f * (round < 0.55f ? 1f : 0.35f) + (round - 0.4f) * 0.35f), rail);
                }
                c = c.To(deep, In(Math.Abs(inner) - 0.9f) * 0.85f);
                if (Math.Max(u, v) < reach + 8f)
                {
                    // The shadow of the fitting, and the fitting.
                    c = c.To(Black, RuneArtPixels.Clamp01(1f - Fitting(fx + 1.2f, fy + 2.2f) / 5f) * 0.55f);
                    float fitting = Fitting(fx, fy);
                    if (fitting < 1f)
                    {
                        float edge = RuneArtPixels.Clamp01(1f + fitting / 3.2f);
                        float brushed = (RuneArtPixels.Fbm(fx * 0.9f, fy * 0.09f, 8u, 2) - 0.5f) * 0.35f;
                        Ink m = Metal(Slope(plate, fx, fy) * edge * 0.95f + (1f - edge) * (0.12f + brushed + (fy - fx) / size * 0.22f));
                        m = m.To(BrassDark, In(Math.Abs(fitting + 6.5f) - 0.7f) * 0.7f);
                        m = m.To(BrassBright, In(Math.Abs(fitting + 8f) - 0.5f) * 0.35f);
                        // The nail.
                        float nx = (u - 21f) * (fx < size * 0.5f ? 1f : -1f), ny = (v - 21f) * (fy < size * 0.5f ? 1f : -1f), nail = (float)Math.Sqrt(nx * nx + ny * ny);
                        m = m.To(BrassDark, In(nail - 6f) * 0.75f).To(Metal((ny * 0.8f - nx * 0.6f) / 5f * 0.9f + 0.15f), In(nail - 4.7f));
                        c = c.To(m, In(fitting));
                    }
                }
                c = c.To(deep.Lit(0.6f), In(Math.Abs(outer + 0.5f) - 0.8f) * 0.9f);
                Set(p, x, y, c, In(outer));
            }
        return p;
    }

    private static RunePixels PaintPage()
    {
        const int size = 128;
        var p = new RunePixels(size, size);
        Ink paper = new Ink(0xF5E9CD), aged = new Ink(0xD9BE8C), line = new Ink(0x7A5B33);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f, d = Box(fx, fy, 1f, size, 10f);
                // (Older along its edges, except above, where the tabs grow out of it.)
                float side = Math.Min(Math.Min(fx, size - fx), fy);
                Ink c = paper.To(aged, (1f - RuneArtPixels.Smooth(0f, 24f, side)) * 0.6f);
                c = c.To(line, In(Math.Abs(d + 0.8f) - 0.9f) * 0.9f);
                Set(p, x, y, c, In(d));
            }
        return p;
    }

    private static RunePixels PaintSlip()
    {
        const int size = 64;
        var p = new RunePixels(size, size);
        Ink paper = new Ink(0xFBF3DF), shade = new Ink(0xE3CEA2), line = new Ink(0xA88957);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f, d = Box(fx, fy, 1f, size, 9f);
                Ink c = paper.To(shade, RuneArtPixels.Smooth(-12f, 0f, d) * 0.55f);
                c = c.To(line, In(Math.Abs(d + 0.8f) - 0.8f));
                Set(p, x, y, c, In(d));
            }
        return p;
    }

    private static RunePixels PaintTab()
    {
        const int size = 48;
        var p = new RunePixels(size, size);
        Ink paper = new Ink(0xF5E9CD), edge = new Ink(0x7A5B33), shine = new Ink(0xFFFAEE);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f;
                float d = RuneArtPixels.RoundedRect(fx, fy, 1f, -20f, size - 1f, size - 1f, 11f);
                Ink c = paper.To(shine, RuneArtPixels.Smooth(size - 12f, size - 2f, fy) * 0.8f);
                c = c.To(edge, In(Math.Abs(d + 0.8f) - 0.9f) * 0.75f);
                Set(p, x, y, c, In(d));
            }
        return p;
    }

    private static RunePixels PaintSlot()
    {
        const int size = 64;
        var p = new RunePixels(size, size);
        Ink bronze = new Ink(0xA67C45), bright = new Ink(0xE9C98B), dark = new Ink(0x4A3018), deep = new Ink(0x1D130C);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f, d = Box(fx, fy, 1f, size, 9f), inner = Box(fx, fy, 5f, size, 6f);
                // The well: light in its middle, where the thing lies, and dark along its edges, most of all under the upper one.
                float middle = (float)Math.Sqrt((fx - 32f) * (fx - 32f) + (fy - 30f) * (fy - 30f)) / 30f;
                Ink c = new Ink(0x7D6450).To(new Ink(0x3A2B20), RuneArtPixels.Smooth(0f, 1.05f, middle)).To(deep, RuneArtPixels.Smooth(-9f, 0f, inner) * (0.55f + 0.45f * fy / size));
                // The frame: light falls on it from above.
                float light = RuneArtPixels.Clamp01((fy + (size - fx) * 0.35f) / (size * 1.35f));
                Ink frame = dark.To(bronze, light * 1.4f).To(bright, RuneArtPixels.Smooth(0.72f, 1f, light) * 0.85f);
                c = c.To(frame, In(-inner));
                c = c.To(dark.Lit(0.6f), In(Math.Abs(inner) - 0.7f) * 0.9f);
                c = c.To(dark.Lit(0.75f), In(Math.Abs(d + 0.6f) - 0.7f) * 0.8f);
                Set(p, x, y, c, In(d));
            }
        return p;
    }

    private static RunePixels PaintGlow()
    {
        const int size = 64;
        var p = new RunePixels(size, size);
        Ink gold = new Ink(0xFFC44D), core = new Ink(0xFFF0C2);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Math.Abs(Box(x + 0.5f, y + 0.5f, 7f, size, 10f)), line = In(d - 1.6f), halo = 1f - RuneArtPixels.Smooth(0f, 7f, d);
                Set(p, x, y, gold.To(core, line * 0.7f), Math.Max(line, halo * halo * 0.75f));
            }
        return p;
    }

    private static RunePixels PaintCoin(uint rgb)
    {
        const int size = 64;
        var p = new RunePixels(size, size);
        // (The shades of a metal: its shadows are warmer, its lights nearly white.)
        Ink own = new Ink(rgb), gold = own.To(new Ink(0xD98F1E), 0.3f), bright = own.To(White, 0.6f), dark = own.Lit(0.52f).To(new Ink(0x7A4310), 0.35f), line = own.Lit(0.3f).To(new Ink(0x3E2206), 0.4f);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f - 32f, fy = y + 0.5f - 32f, r = (float)Math.Sqrt(fx * fx + fy * fy);
                float light = RuneArtPixels.Clamp01(0.5f + (fy - fx * 0.6f) / 56f);
                Ink c = dark.To(gold, light * 1.7f).To(bright, RuneArtPixels.Smooth(0.6f, 1f, light) * 0.9f);
                // The rim stands up, the field lies lower: its light comes from the other side.
                float field = In(r - 21f);
                c = c.To(dark.To(gold, (1f - light) * 0.9f + 0.55f).To(bright, RuneArtPixels.Clamp01(1f - r / 26f) * 0.25f), field);
                c = c.To(line, In(Math.Abs(r - 21.4f) - 0.8f) * 0.55f);
                // A crown is stamped on it.
                float crown = Crown(fx, fy);
                c = c.To(bright, In(crown) * 0.75f).To(line, In(Math.Abs(crown) - 0.7f) * 0.6f);
                // The milled edge.
                float mill = (float)Math.Sin(Math.Atan2(fy, fx) * 36f);
                if (r > 26f)
                    c = c.Lit(1f + mill * 0.07f);
                c = c.To(line, In(Math.Abs(r - 30f) - 1.1f) * 0.85f);
                Set(p, x, y, c, In(r - 30.6f));
            }
        return p;
    }

    private static float Crown(float x, float y)
    {
        // A band, and three points above it.
        float d = RuneArtPixels.RoundedRect(x, y, -11f, -10f, 11f, -5f, 1f);
        foreach (float at in new[] { -8.5f, 0f, 8.5f })
        {
            float top = at == 0f ? 11f : 8f;
            d = Math.Min(d, RuneArtPixels.SegmentDistance(x, y, at * 0.75f, -5f, at * 1.05f, top) - 1.7f - 2.2f * RuneArtPixels.Clamp01((top - y) / (top + 6f)));
            d = Math.Min(d, (float)Math.Sqrt((x - at * 1.05f) * (x - at * 1.05f) + (y - top - 0.5f) * (y - top - 0.5f)) - 2.6f);
        }
        return d;
    }

    private static RunePixels PaintPlate()
    {
        const int size = 64;
        var p = new RunePixels(size, size);
        Ink top = new Ink(0x4C3423), bottom = new Ink(0x24170E), gold = new Ink(0xD9A64E), bright = new Ink(0xF9E1A8);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f, d = Box(fx, fy, 1f, size, 12f), t = fy / size;
                Ink c = bottom.To(top, RuneArtPixels.Smooth(0.1f, 1f, t));
                c = c.To(Black, RuneArtPixels.Smooth(-9f, -3f, d) * 0.35f);
                c = c.To(gold.To(bright, RuneArtPixels.Smooth(0.6f, 1f, t)), In(Math.Abs(d + 1.4f) - 1f));
                Set(p, x, y, c, In(d));
            }
        return p;
    }

    private static RunePixels PaintButton(uint top, uint middle, uint bottom, uint line)
    {
        const int size = 64;
        var p = new RunePixels(size, size);
        Ink a = new Ink(top), b = new Ink(middle), c0 = new Ink(bottom), l = new Ink(line);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f, d = Box(fx, fy, 1.5f, size, 11f), t = fy / size;
                Ink c = t > 0.5f ? b.To(a, RuneArtPixels.Smooth(0.5f, 1f, t)) : c0.To(b, RuneArtPixels.Smooth(0f, 0.5f, t));
                // A bright line along the upper edge, a dark one along the lower.
                c = c.To(White, In(Math.Abs(d + 2.6f) - 0.8f) * RuneArtPixels.Smooth(0.55f, 0.95f, t) * 0.75f);
                c = c.To(l, In(Math.Abs(d + 2.6f) - 0.8f) * RuneArtPixels.Smooth(0.45f, 0.05f, t) * 0.35f);
                c = c.To(l, In(Math.Abs(d + 0.7f) - 0.9f));
                Set(p, x, y, c, In(d));
            }
        return p;
    }

    private static RunePixels PaintField()
    {
        const int size = 48;
        var p = new RunePixels(size, size);
        Ink paper = new Ink(0xFFFBEE), shade = new Ink(0xC9AE7D), line = new Ink(0x7C5E37);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f, d = Box(fx, fy, 1f, size, 8f);
                Ink c = paper.To(shade, RuneArtPixels.Smooth(-7f, 0f, d) * RuneArtPixels.Smooth(0.3f, 1f, fy / size) * 0.7f);
                c = c.To(line, In(Math.Abs(d + 0.8f) - 0.8f));
                Set(p, x, y, c, In(d));
            }
        return p;
    }

    private static RunePixels PaintPill()
    {
        const int size = 32;
        var p = new RunePixels(size, size);
        Ink top = new Ink(0xB6503D), bottom = new Ink(0x86301F), line = new Ink(0x571A14);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f, d = Box(fx, fy, 1f, size, 13f);
                Set(p, x, y, bottom.To(top, fy / size).To(line, In(Math.Abs(d + 0.6f) - 0.7f) * 0.8f), In(d));
            }
        return p;
    }

    private static RunePixels PaintSeal(uint color)
    {
        const int size = 128;
        var p = new RunePixels(size, size);
        Ink wax = new Ink(color), bright = wax.To(new Ink(0xFFD9C4), 0.55f), dark = wax.Lit(0.55f);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f - 64f, fy = y + 0.5f - 64f, r = (float)Math.Sqrt(fx * fx + fy * fy), edge = 64f;
                if (r > edge)
                    continue;
                // (Its rim ran out unevenly.)
                if (r > 44f)
                {
                    float angle = (float)Math.Atan2(fy, fx);
                    edge = 56f + (RuneArtPixels.Fbm(angle * 1.6f + 9f, 3.1f, 5u, 3) - 0.5f) * 13f + (float)Math.Sin(angle * 5f + 0.7f) * 1.6f;
                }
                float light = RuneArtPixels.Clamp01(0.5f + (fy - fx * 0.7f) / 110f);
                Ink c = dark.To(wax, light * 1.7f).To(bright, RuneArtPixels.Smooth(0.72f, 1f, light) * 0.6f);
                // Pressed in the middle by the stamp.
                float ring = Math.Abs(r - 41f);
                c = c.To(dark, In(ring - 1.4f) * 0.6f).To(bright, In(Math.Abs(r - 44f) - 1f) * light * 0.6f);
                if (r < 41f)
                {
                    c = c.Lit(0.9f + 0.1f * (1f - light));
                    // Scales, stamped.
                    c = c.To(dark, In(Scales(fx / 1.05f, fy / 1.05f)) * 0.8f).To(bright, In(Math.Abs(Scales((fx + 1.2f) / 1.05f, (fy + 1.4f) / 1.05f)) - 0.6f) * 0.5f);
                }
                float shine = (float)Math.Sqrt((fx + 24f) * (fx + 24f) + (fy - 32f) * (fy - 32f));
                c = c.To(White, RuneArtPixels.Clamp01(1f - shine / 17f) * 0.35f);
                Set(p, x, y, c, In(r - edge));
            }
        return p;
    }

    private static float Line(float x, float y, float ax, float ay, float bx, float by, float half) => RuneArtPixels.SegmentDistance(x, y, ax, ay, bx, by) - half;

    /// <summary>The scales of a merchant, about 56 wide.</summary>
    private static float Scales(float x, float y)
    {
        float d = Math.Min(Line(x, y, 0f, -22f, 0f, 22f, 2f), Line(x, y, -22f, 14f, 22f, 14f, 2f));
        d = Math.Min(d, Line(x, y, -11f, -23f, 11f, -23f, 2.4f));
        d = Math.Min(d, (float)Math.Sqrt(x * x + (y - 23f) * (y - 23f)) - 3.6f);
        foreach (float side in new[] { -21f, 21f })
        {
            d = Math.Min(d, Math.Min(Line(x, y, side, 14f, side - 8f, -4f, 0.9f), Line(x, y, side, 14f, side + 8f, -4f, 0.9f)));
            float r = (float)Math.Sqrt((x - side) * (x - side) + (y + 4f) * (y + 4f));
            d = Math.Min(d, Math.Max(r - 9.5f, y + 4f));
        }
        return d;
    }

    // ------------------------------------------------------------------ signs (white: tint them)

    private static RunePixels Paint(Sign sign)
    {
        const int size = 64;
        var p = new RunePixels(size, size);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                p.SetWhite(x, y, In(Shape(sign, x + 0.5f - 32f, y + 0.5f - 32f)));
        return p;
    }

    private static float Shape(Sign sign, float x, float y)
    {
        float r = (float)Math.Sqrt(x * x + y * y);
        switch (sign)
        {
            case Sign.Weapon:
            {
                // A sword, point up and to the right: seen along its own length.
                float u = (x + y) * 0.7071f, v = (y - x) * 0.7071f;
                float blade = Math.Max(Math.Max(Math.Abs(v) - 4.4f, -(u + 9f)), (u + Math.Abs(v) * 1.6f - 33f) * 0.53f);
                float groove = Math.Max(Math.Abs(v) - 0.9f, Math.Max(-(u + 7f), u - 20f));
                blade = Math.Max(blade, -groove);
                float guard = RuneArtPixels.RoundedRect(u, v, -14.5f, -12f, -10f, 12f, 2f), grip = RuneArtPixels.RoundedRect(u, v, -25f, -2.6f, -13f, 2.6f, 1f);
                float knob = (float)Math.Sqrt((u + 27f) * (u + 27f) + v * v) - 4.6f;
                return Math.Min(Math.Min(blade, guard), Math.Min(grip, knob));
            }
            case Sign.Armor:
            {
                // A shield with a cross on it.
                float half = y > 2f ? 21f : 21f * (float)Math.Sqrt(RuneArtPixels.Clamp01(1f - (2f - y) * (2f - y) / 880f));
                float shield = Math.Max(Math.Max((Math.Abs(x) - half) * 0.85f, y - 25f + Math.Abs(x) * 0.12f), -y - 28f);
                float cross = Math.Min(Math.Max(Math.Abs(x) - 2.4f, Math.Abs(y - 1f) - 30f), Math.Max(Math.Abs(y - 8f) - 2.4f, Math.Abs(x) - 30f));
                return Math.Max(shield, -cross);
            }
            case Sign.Ring:
            {
                float ring = Math.Abs((float)Math.Sqrt(x * x + (y + 8f) * (y + 8f)) - 15f) - 3.4f;
                float stone = Math.Max(Math.Abs(x) * 0.8f + Math.Abs(y - 16f) * 0.8f - 9.6f, y - 24f);
                return Math.Min(ring, stone);
            }
            case Sign.Flask:
            {
                float body = (float)Math.Sqrt(x * x + (y + 9f) * (y + 9f)) - 18f, neck = RuneArtPixels.RoundedRect(x, y, -5.5f, 4f, 5.5f, 21f, 1f), lip = RuneArtPixels.RoundedRect(x, y, -8.5f, 20f, 8.5f, 25.5f, 2f);
                float glass = Math.Min(Math.Min(body, neck), lip);
                float empty = Math.Max((float)Math.Sqrt(x * x + (y + 9f) * (y + 9f)) - 14.4f, -(y + 5f));
                return Math.Max(glass, -Math.Min(empty, RuneArtPixels.RoundedRect(x, y, -2.4f, 2f, 2.4f, 18f, 0.5f)));
            }
            case Sign.Ingot:
            {
                // Two bars, and one on top of them.
                float Bar(float cx, float cy)
                {
                    float w = 12.6f - (y - cy) * 0.35f;
                    return Math.Max(Math.Abs(x - cx) - w, Math.Abs(y - cy) - 7f);
                }
                return Math.Min(Math.Min(Bar(-14.4f, -11f), Bar(14.4f, -11f)), Bar(0f, 7f));
            }
            case Sign.Pouch:
            {
                float bag = Math.Max((float)Math.Sqrt(x * x * 0.82f + (y + 8f) * (y + 8f)) - 18f, -(y + 24f)), top = Math.Max(Math.Abs(x) - 6f - Math.Max(0f, y - 14f) * 0.8f, Math.Max(10f - y, y - 24f));
                float cord = RuneArtPixels.RoundedRect(x, y, -9f, 9f, 9f, 12.6f, 1.6f);
                return Math.Min(cord, Math.Max(Math.Min(bag, top), -(RuneArtPixels.RoundedRect(x, y, -11f, 7.4f, 11f, 14.2f, 2f))));
            }
            case Sign.Basket:
            {
                // A woven basket with a handle.
                float wide = 24f + (y + 24f) * 0.16f, body = Math.Max(Math.Abs(x) - wide + 4f, Math.Max(y - 2f, -y - 24f));
                float weave = Math.Min(Math.Min(Math.Abs(y + 7f), Math.Abs(y + 16f)) - 1.1f, Math.Min(Math.Abs(x), Math.Min(Math.Abs(x - 11f), Math.Abs(x + 11f))) - 1.1f);
                float handle = Math.Max(Math.Abs((float)Math.Sqrt(x * x + (y - 4f) * (y - 4f)) - 19f) - 2.2f, 4f - y), rim = RuneArtPixels.RoundedRect(x, y, -28f, 2.4f, 28f, 8f, 2.4f);
                return Math.Min(Math.Min(Math.Max(body, -weave), rim), handle);
            }
            case Sign.Tag:
            {
                // A price tag on a string, hanging to the left.
                float u = (x + y) * 0.7071f, v = (y - x) * 0.7071f;
                float card = Math.Max(Math.Max(Math.Abs(v) - 13.5f, -u - 25f), (u + Math.Abs(v) * 0.9f - 24f) * 0.74f), hole = (float)Math.Sqrt((u - 12f) * (u - 12f) + v * v) - 4f;
                float lines = Math.Min(RuneArtPixels.RoundedRect(u, v, -18f, 2.6f, 1f, 5.6f, 1f), RuneArtPixels.RoundedRect(u, v, -18f, -5.6f, -5f, -2.6f, 1f));
                return Math.Max(card, -Math.Min(hole, lines));
            }
            case Sign.Scroll:
            {
                // A written sheet, rolled at both ends.
                float sheet = RuneArtPixels.RoundedRect(x, y, -17f, -20f, 17f, 20f, 1f), rolls = Math.Min(RuneArtPixels.RoundedRect(x, y, -23f, 16.5f, 23f, 25.5f, 4.4f), RuneArtPixels.RoundedRect(x, y, -23f, -25.5f, 23f, -16.5f, 4.4f));
                float words = Math.Min(Math.Min(RuneArtPixels.RoundedRect(x, y, -11f, 7f, 11f, 10f, 1f), RuneArtPixels.RoundedRect(x, y, -11f, -1.5f, 11f, 1.5f, 1f)), RuneArtPixels.RoundedRect(x, y, -11f, -10f, 3f, -7f, 1f));
                return Math.Min(Math.Max(sheet, -words), rolls);
            }
            case Sign.Parcel:
            {
                // A parcel, tied with a string.
                float box = RuneArtPixels.RoundedRect(x, y, -23f, -23f, 23f, 14f, 2.5f), strings = Math.Min(Math.Abs(x) - 1.7f, Math.Abs(y + 4f) - 1.7f);
                float loops = Math.Min(Bow(x - 7f, y - 19f), Bow(-x - 7f, y - 19f));
                return Math.Min(Math.Max(box, -strings), loops);

                float Bow(float a, float b) => Math.Abs((float)Math.Sqrt(a * a + (b - a * 0.35f) * (b - a * 0.35f) * 2.2f) - 6.4f) - 1.7f;
            }
            case Sign.Glass:
                return Math.Min(Math.Abs((float)Math.Sqrt((x + 6f) * (x + 6f) + (y - 6f) * (y - 6f)) - 15.5f) - 3.2f, Line(x, y, 6.5f, -6.5f, 21f, -21f, 4.2f));
            default:
                return Scales(x, y * 1.02f - 0.5f);
        }
    }
}
