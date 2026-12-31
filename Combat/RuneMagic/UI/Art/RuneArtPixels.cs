using System;
using System.Collections.Generic;

namespace RuneMagic
{
    /// <summary>
    /// The Runebound windows' art, made from code as plain pixels: no image asset is needed, and nothing here uses the
    /// engine, so every piece is tested outside Unity (<see cref="RuneUIArt"/> turns them into sprites).
    /// <list type="bullet">
    /// <item><b>Palette</b> (<see cref="Tokens"/>): a warm, dark "hearth" for the windows and parchment for book pages,
    /// with the contrast of every text colour on its surface checked by tests.</item>
    /// <item><b>Panels</b>: a soft shadow, an ornate double gold rule with corner lozenges, a rounded outline, a top sheen,
    /// a fine grain that tiles, parchment with darker edges, a ribbon bookmark and a vignette.</item>
    /// <item><b>Rune sigils</b>: every rune id gets its own staves-and-branches sigil (the same id always draws the same
    /// sigil) and a soft glow to put behind it.</item>
    /// <item><b>Icons</b>: close, check, chevrons, plus, sparkle, diamond, lock, key, book, drop, soul, dot and quill, the
    /// workshop's anvil, hammer, bag, eye, flame and clock, and the shop's coin, scales and magnifier.</item>
    /// </list>
    /// Pictures are white (or grey) shapes with alpha, tinted by the image that shows them; only the parchment has its own colour.
    /// Rows run bottom to top, like Unity's textures.
    /// </summary>
    public static class RuneArtPixels
    {
        // ================================================================== palette
        /// <summary>The Runebound palette, sRGB 0xRRGGBB. Text colours are paired with the surfaces they are read on.</summary>
        public static class Tokens
        {
            // Dark "hearth" surfaces.
            public const uint Base = 0x1E1712;      // window body
            public const uint Panel = 0x2A2019;     // cards
            public const uint PanelHi = 0x3A2C21;   // a card under the pointer
            public const uint TabChosen = 0x543D26; // the open tab: the raised panel warmed toward amber
            public const uint Sunken = 0x15100C;    // wells and tracks
            public const uint Line = 0xE8C98F;      // gold hairlines (used with alpha)
            public const uint GrimoireCover = 0x3A2318; // the Grimoire's leather
            public const uint SpellbookCover = 0x1E302C; // the Spellbook's leather

            // Text and accents on the dark surfaces.
            public const uint Text = 0xF6EBD6;
            public const uint Muted = 0xC9B597;
            public const uint Faint = 0xA8957B;
            public const uint Accent = 0xF2C46D;    // honey gold
            public const uint Amber = 0xC98B3A;
            public const uint Energy = 0xFFD27A;
            public const uint Good = 0x9CCB86;
            public const uint Warn = 0xF0A463;
            public const uint Bad = 0xE8806E;
            public const uint Arcane = 0x8FE0D0;    // the soft teal of rune light
            public const uint Ember = 0xE9A25A;

            // Buttons.
            public const uint PrimaryFill = 0xF2C46D;
            public const uint PrimaryLabel = 0x3B2A1E;
            public const uint DangerFill = 0x5A2A22;
            public const uint DangerLabel = 0xFFD9CF;

            // Parchment surfaces and their ink.
            public const uint Paper = 0xF3E6C8;
            public const uint PaperDeep = 0xE9D7B0;
            public const uint PaperEdge = 0xD9C29A;
            public const uint Ink = 0x3B2A1E;
            public const uint InkMuted = 0x5F4B39;
            public const uint InkFaint = 0x857055;  // decoration and large text only
            public const uint Heading = 0x8A3B2B;   // oxblood
            public const uint Gilded = 0x765216;
            public const uint InkGood = 0x2E6835;
            public const uint InkWarn = 0x8A4815;
            public const uint InkBad = 0x9A352B;
            public const uint InkEnergy = 0x76520F;
            public const uint InkArcane = 0x245C54;
        }

        /// <summary>"#RRGGBB" for rich text.</summary>
        public static string Hex(uint rgb) => "#" + (rgb & 0xFFFFFF).ToString("X6");

        /// <summary>WCAG relative luminance of an sRGB colour.</summary>
        public static double RelativeLuminance(uint rgb)
        {
            double Channel(uint c)
            {
                double v = c / 255.0;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel((rgb >> 16) & 0xFF) + 0.7152 * Channel((rgb >> 8) & 0xFF) + 0.0722 * Channel(rgb & 0xFF);
        }

        /// <summary>WCAG contrast ratio of two colours (1 to 21).</summary>
        public static double Contrast(uint a, uint b)
        {
            double la = RelativeLuminance(a), lb = RelativeLuminance(b);
            if (la < lb) { double t = la; la = lb; lb = t; }
            return (la + 0.05) / (lb + 0.05);
        }

        /// <summary>A colour drawn with <paramref name="alpha"/> over another (what a translucent tint looks like).</summary>
        public static uint Over(uint top, double alpha, uint under)
        {
            alpha = Clamp01(alpha);
            uint Mix(int shift)
            {
                double t = (top >> shift) & 0xFF, u = (under >> shift) & 0xFF;
                return (uint)Math.Round(u + (t - u) * alpha) & 0xFF;
            }
            return (Mix(16) << 16) | (Mix(8) << 8) | Mix(0);
        }

        // ================================================================== small maths
        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
        internal static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        internal static float Smooth(float a, float b, float x)
        {
            float t = Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// <paramref name="color"/> made readable on <paramref name="surface"/>: unchanged when its contrast is already at
        /// least <paramref name="minContrast"/>, else blended a step at a time toward cream (on a dark surface) or toward a
        /// warm brown ink (on a light one) until it is, keeping its hue as long as it can. Rune colours range from near
        /// black (Null) to near white (Light), so a sigil or a name in the rune's colour needs this on every surface.
        /// </summary>
        public static uint Readable(uint color, uint surface, double minContrast)
        {
            color &= 0xFFFFFF;
            if (Contrast(color, surface) >= minContrast)
                return color;
            bool darkSurface = RelativeLuminance(surface) < 0.18;
            uint toward = darkSurface ? 0xFFF8ECu : 0x24160Du;
            for (int step = 1; step <= 20; step++)
            {
                uint c = Over(toward, step / 20.0, color);
                if (Contrast(c, surface) >= minContrast)
                    return c;
            }
            return toward;
        }

        /// <summary>FNV-1a over the UTF-16 code units: a stable hash of a string (the same on every machine and run).</summary>
        public static uint Hash(string s)
        {
            uint h = 2166136261u;
            if (s != null)
                foreach (char ch in s)
                {
                    h ^= (byte)(ch & 0xFF);
                    h *= 16777619u;
                    h ^= (byte)(ch >> 8);
                    h *= 16777619u;
                }
            return h;
        }

        /// <summary>Spreads the bits of a hash (MurmurHash3's finaliser), so similar ids start far apart.</summary>
        private static uint Mix(uint h)
        {
            h ^= h >> 16;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }

        /// <summary>A tiny deterministic random sequence (xorshift32).</summary>
        private struct Rng
        {
            private uint state;
            public Rng(uint seed) { state = seed == 0 ? 0x9E3779B9u : seed; }
            public uint Next()
            {
                uint x = state;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                state = x;
                return x;
            }
            public int Range(int n) => (int)(Next() % (uint)n);
            public float Value() => (Next() & 0xFFFFFF) / 16777216f;
        }

        private static float Lattice(int x, int y, uint seed)
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u + seed * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFF) / 65535f;
        }

        /// <summary>Smooth value noise; repeats every <paramref name="period"/> cells when it is above 0.</summary>
        private static float ValueNoise(float x, float y, uint seed, int period = 0)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            float fx = x - x0, fy = y - y0;
            int x1 = x0 + 1, y1 = y0 + 1;
            if (period > 0)
            {
                x0 = ((x0 % period) + period) % period; x1 = ((x1 % period) + period) % period;
                y0 = ((y0 % period) + period) % period; y1 = ((y1 % period) + period) % period;
            }
            float sx = fx * fx * (3f - 2f * fx), sy = fy * fy * (3f - 2f * fy);
            float a = Lattice(x0, y0, seed), b = Lattice(x1, y0, seed), c = Lattice(x0, y1, seed), d = Lattice(x1, y1, seed);
            return (a + (b - a) * sx) + ((c + (d - c) * sx) - (a + (b - a) * sx)) * sy;
        }

        internal static float Fbm(float x, float y, uint seed, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += ValueNoise(x, y, seed + (uint)i * 101u) * amp;
                norm += amp;
                x *= 2f; y *= 2f; amp *= 0.5f;
            }
            return sum / norm;
        }

        /// <summary>Signed distance from a point to a rounded rectangle [lo, hi]² with corner radius r (negative inside).</summary>
        private static float RoundedBox(float px, float py, float lo, float hi, float r) => RoundedRect(px, py, lo, lo, hi, hi, r);

        /// <summary>Signed distance from a point to the rounded rectangle [x0, x1] × [y0, y1] with corner radius r (negative inside).</summary>
        internal static float RoundedRect(float px, float py, float x0, float y0, float x1, float y1, float r)
        {
            float cx = (x0 + x1) * 0.5f, cy = (y0 + y1) * 0.5f;
            float qx = Math.Abs(px - cx) - ((x1 - x0) * 0.5f - r), qy = Math.Abs(py - cy) - ((y1 - y0) * 0.5f - r);
            float ox = Math.Max(qx, 0f), oy = Math.Max(qy, 0f);
            return (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0f) - r;
        }

        internal static float SegmentDistance(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float len = dx * dx + dy * dy;
            float t = len > 1e-12f ? Clamp01(((px - ax) * dx + (py - ay) * dy) / len) : 0f;
            float x = ax + dx * t - px, y = ay + dy * t - py;
            return (float)Math.Sqrt(x * x + y * y);
        }

        // ================================================================== panels
        /// <summary>A soft shadow (9-slice it with <see cref="ShadowBorder"/>; show it <see cref="ShadowInset"/> pixels larger than the panel).</summary>
        public static RunePixels SoftShadow()
        {
            const int size = 128;
            var p = new RunePixels(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float sd = RoundedBox(x + 0.5f, y + 0.5f, ShadowInset, size - ShadowInset, 18f);
                    float t = Clamp01(1f - (sd + 6f) / (ShadowInset + 4f));
                    p.SetWhite(x, y, t * t * (3f - 2f * t));
                }
            return p;
        }

        public const int ShadowInset = 28;
        public const int ShadowBorder = 52;

        /// <summary>The window frame: an outer gold rule, a fainter inner one and a lozenge in each corner (9-slice: <see cref="FrameBorder"/>).</summary>
        public static RunePixels Frame()
        {
            const int size = 64;
            var p = new RunePixels(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    float outer = Math.Abs(RoundedBox(fx, fy, 2.5f, size - 2.5f, 14f));
                    float inner = Math.Abs(RoundedBox(fx, fy, 7f, size - 7f, 9.5f));
                    float a = Clamp01(0.7f - outer + 0.5f);
                    a = Math.Max(a, Clamp01(0.5f - inner + 0.5f) * 0.55f);
                    // Corner lozenges on the inner rule's corners.
                    float cx = fx < size * 0.5f ? 9.8f : size - 9.8f, cy = fy < size * 0.5f ? 9.8f : size - 9.8f;
                    float diamond = (Math.Abs(fx - cx) + Math.Abs(fy - cy) - 3.6f) * 0.7071f;
                    a = Math.Max(a, Clamp01(0.5f - diamond));
                    p.SetWhite(x, y, a);
                }
            return p;
        }

        public const int FrameBorder = 20;

        /// <summary>A rounded outline <paramref name="thickness"/> pixels wide (9-slice: radius + 3).</summary>
        public static RunePixels Outline(int radius, float thickness)
        {
            radius = Math.Max(2, Math.Min(radius, 48));
            int size = radius * 2 + 8;
            var p = new RunePixels(size, size);
            float half = Math.Max(0.5f, thickness * 0.5f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float sd = RoundedBox(x + 0.5f, y + 0.5f, 1f + half, size - 1f - half, radius);
                    p.SetWhite(x, y, Clamp01(half - Math.Abs(sd) + 0.5f));
                }
            return p;
        }

        /// <summary>A vertical fade, opaque at the top: the warm light on the top of a window.</summary>
        public static RunePixels Sheen()
        {
            const int w = 4, h = 64;
            var p = new RunePixels(w, h);
            for (int y = 0; y < h; y++)
            {
                float t = (y + 0.5f) / h;
                for (int x = 0; x < w; x++) p.SetWhite(x, y, (float)Math.Pow(t, 1.6));
            }
            return p;
        }

        /// <summary>A soft horizontal line fading in from the left (dividers: mirror it for the right side).</summary>
        public static RunePixels FadeLine()
        {
            const int w = 64, h = 3;
            var p = new RunePixels(w, h);
            for (int x = 0; x < w; x++)
            {
                float t = Smooth(0f, 1f, (x + 0.5f) / w);
                p.SetWhite(x, 0, t * 0.25f);
                p.SetWhite(x, 1, t);
                p.SetWhite(x, 2, t * 0.25f);
            }
            return p;
        }

        /// <summary>
        /// The shadow in the fold of an open book: clear on the left, deepening toward the right edge (the spine). Stretch it
        /// over the inner edge of a left page; mirror it for a right page.
        /// </summary>
        public static RunePixels Gutter()
        {
            const int w = 64, h = 4;
            var p = new RunePixels(w, h);
            for (int x = 0; x < w; x++)
            {
                float t = Smooth(0f, 1f, (x + 0.5f) / w);
                for (int y = 0; y < h; y++) p.SetWhite(x, y, t * t);
            }
            return p;
        }

        /// <summary>The ornament in the middle of a divider: a lozenge between two small ones.</summary>
        public static RunePixels Ornament()
        {
            const int w = 40, h = 16;
            var p = new RunePixels(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    float big = (Math.Abs(fx - 20f) + Math.Abs(fy - 8f) - 6.2f) * 0.7071f;
                    float a = Clamp01(0.5f - big);
                    // A hollow centre makes it read as jewellery, not a blob.
                    float hole = (Math.Abs(fx - 20f) + Math.Abs(fy - 8f) - 2.2f) * 0.7071f;
                    a *= Clamp01(hole + 0.5f) * 0.65f + 0.35f;
                    foreach (float sx in new[] { 8.5f, 31.5f })
                    {
                        float small = (Math.Abs(fx - sx) + Math.Abs(fy - 8f) - 2.6f) * 0.7071f;
                        a = Math.Max(a, Clamp01(0.5f - small) * 0.8f);
                    }
                    p.SetWhite(x, y, a);
                }
            return p;
        }

        /// <summary>A fine grain that tiles seamlessly (white with alpha: tint it light on dark surfaces, dark on paper).</summary>
        public static RunePixels Grain(int seed = 7)
        {
            const int size = 128;
            var p = new RunePixels(size, size);
            uint s = (uint)seed;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float white = Lattice(x, y, s ^ 0xA5A5u);
                    float soft = ValueNoise(x / 8f, y / 8f, s, size / 8);
                    float n = white * 0.6f + soft * 0.4f;
                    p.SetWhite(x, y, n * n * 0.9f);
                }
            return p;
        }

        /// <summary>
        /// Parchment: the paper colour, gently mottled, with faint fibres and darker, warmer edges (rounded corners;
        /// 9-slice: <see cref="ParchmentBorder"/>).
        /// </summary>
        public static RunePixels Parchment(int seed = 11)
        {
            const int size = 256;
            const float edge = 30f;
            var p = new RunePixels(size, size);
            uint s = (uint)seed;
            float br = (Tokens.Paper >> 16) & 0xFF, bg = (Tokens.Paper >> 8) & 0xFF, bb = Tokens.Paper & 0xFF;
            float er = 150f, eg = 104f, eb = 58f; // the warm brown of an old page's edge
            var fibres = new float[size * size];
            var rng = new Rng(s * 7919u + 1u);
            for (int i = 0; i < 160; i++)
            {
                float x0 = rng.Value() * size, y0 = rng.Value() * size;
                float ang = rng.Value() * 6.2831853f, len = 4f + rng.Value() * 9f, dark = 0.01f + rng.Value() * 0.02f;
                float dx = (float)Math.Cos(ang), dy = (float)Math.Sin(ang);
                for (float t = 0f; t < len; t += 0.5f)
                {
                    int fx = (int)(x0 + dx * t), fy = (int)(y0 + dy * t);
                    if (fx >= 0 && fy >= 0 && fx < size && fy < size)
                        fibres[fy * size + fx] = Math.Max(fibres[fy * size + fx], dark);
                }
            }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    float mottle = Fbm(fx / 64f, fy / 64f, s, 4) - 0.5f;          // about -0.25..0.25
                    float shade = 1f - mottle * 0.16f - fibres[y * size + x];
                    float sd = RoundedBox(fx, fy, 0.5f, size - 0.5f, 14f);
                    float inside = -sd;                                             // distance to the edge
                    float wobble = (Fbm(fx / 18f, fy / 18f, s + 5u, 3) - 0.5f) * 10f;
                    float burn = (float)Math.Pow(1f - Smooth(0f, edge, inside + wobble), 1.7) * 0.55f;
                    float r = br * shade, g = bg * shade, b = bb * shade * 0.995f;
                    r += (er - r) * burn; g += (eg - g) * burn; b += (eb - b) * burn;
                    float a = Clamp01(0.5f - sd);
                    p.Set(x, y, ToByte(r), ToByte(g), ToByte(b), ToByte(a * 255f));
                }
            return p;
        }

        public const int ParchmentBorder = 40;

        /// <summary>A ribbon bookmark with a notched tail (grey shading: tint it; 9-slice: <see cref="RibbonBorderBottom"/> at the bottom).</summary>
        public static RunePixels Ribbon()
        {
            const int w = 40, h = 128;
            var p = new RunePixels(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float cover = 0f;
                    for (int sy = 0; sy < 4; sy++)
                        for (int sx = 0; sx < 4; sx++)
                        {
                            float fx = x + (sx + 0.5f) / 4f, fy = y + (sy + 0.5f) / 4f;
                            bool body = fx >= 5f && fx <= 35f;
                            bool notch = fy < 18f && Math.Abs(fx - 20f) < (18f - fy) * (15f / 18f);
                            if (body && !notch) cover += 1f / 16f;
                        }
                    float fold = 1f - Math.Abs(x + 0.5f - 20f) / 15f;              // lighter along the middle
                    float edgeDark = Math.Min(x + 0.5f - 5f, 35f - (x + 0.5f)) < 2f ? 0.82f : 1f;
                    float v = (0.78f + 0.22f * Clamp01(fold)) * edgeDark;
                    p.Set(x, y, ToByte(v * 255f), ToByte(v * 255f), ToByte(v * 255f), ToByte(cover * 255f));
                }
            return p;
        }

        public const int RibbonBorderBottom = 22;

        /// <summary>Dark corners fading to a clear middle (a backdrop that frames a window without hiding the world).</summary>
        public static RunePixels Vignette()
        {
            const int size = 128;
            var p = new RunePixels(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size - 0.5f, dy = (y + 0.5f) / size - 0.5f;
                    float r = (float)Math.Sqrt(dx * dx + dy * dy) / 0.5f;
                    float a = (float)Math.Pow(Smooth(0.25f, 1.45f, r), 1.2);
                    p.Set(x, y, 255, 255, 255, ToByte((0.35f + 0.65f * a) * 255f));
                }
            return p;
        }

        /// <summary>A rune circle: a ring with ticks, a thin inner ring and eight small lozenges (discovery and meditation).</summary>
        public static RunePixels RuneRing(int size = 384)
        {
            var p = new RunePixels(size, size);
            float px = 1f / size;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) * px - 0.5f, v = (y + 0.5f) * px - 0.5f;
                    float r = (float)Math.Sqrt(u * u + v * v);
                    float ang = (float)Math.Atan2(u, v); // 0 at the top, clockwise positive
                    float a = Clamp01((0.0065f - Math.Abs(r - 0.4f)) / px + 0.5f);
                    a = Math.Max(a, Clamp01((0.0032f - Math.Abs(r - 0.34f)) / px + 0.5f) * 0.6f);
                    // Ticks: every 10 degrees, longer every 30.
                    float step = 6.2831853f / 36f;
                    float k = (float)Math.Round(ang / step);
                    float off = Math.Abs(ang - k * step) * r;                   // distance along the arc
                    bool major = ((int)k % 3 + 3) % 3 == 0;
                    float r0 = 0.405f, r1 = major ? 0.455f : 0.432f;
                    if (r >= r0 - px && r <= r1 + px)
                    {
                        float along = Math.Max(r0 - r, r - r1);
                        float tick = Math.Max(off - (major ? 0.0045f : 0.003f), along);
                        a = Math.Max(a, Clamp01(-tick / px + 0.5f) * (major ? 0.95f : 0.6f));
                    }
                    // Eight lozenges on the inner ring.
                    float step8 = 6.2831853f / 8f;
                    float k8 = (float)Math.Round((ang - step8 * 0.5f) / step8);
                    float a8 = k8 * step8 + step8 * 0.5f;
                    float lx = (float)Math.Sin(a8) * 0.37f, ly = (float)Math.Cos(a8) * 0.37f;
                    float d8 = (Math.Abs(u - lx) + Math.Abs(v - ly) - 0.014f) * 0.7071f;
                    a = Math.Max(a, Clamp01(-d8 / px + 0.5f) * 0.85f);
                    p.SetWhite(x, y, a);
                }
            return p;
        }

        // ================================================================== rune sigils
        /// <summary>The strokes of a sigil, in a unit box (y up), and the dots beside them.</summary>
        public sealed class SigilShape
        {
            public readonly List<float[]> strokes = new List<float[]>(); // {ax, ay, bx, by}
            public readonly List<float[]> dots = new List<float[]>();    // {x, y, radius}
            public int family, variant, mark;
            public bool mirrored;

            public void Line(float ax, float ay, float bx, float by) => strokes.Add(new[] { ax, ay, bx, by });

            public void Path(params float[] xy)
            {
                for (int i = 0; i + 3 < xy.Length; i += 2) Line(xy[i], xy[i + 1], xy[i + 2], xy[i + 3]);
            }

            public void Dot(float x, float y, float r) => dots.Add(new[] { x, y, r });

            /// <summary>Distance from a point to the nearest stroke centre line, or dot edge (minus the stroke's half width for dots).</summary>
            public float Distance(float x, float y, float halfWidth)
            {
                float d = float.MaxValue;
                foreach (float[] s in strokes) d = Math.Min(d, SegmentDistance(x, y, s[0], s[1], s[2], s[3]));
                foreach (float[] o in dots) d = Math.Min(d, (float)Math.Sqrt((x - o[0]) * (x - o[0]) + (y - o[1]) * (y - o[1])) - o[2] + halfWidth);
                return d;
            }
        }

        /// <summary>Stroke width of a sigil, in its unit box.</summary>
        public const float SigilStroke = 0.074f;

        /// <summary>How much larger the glow picture is shown than the sigil (the glow needs room around the strokes).</summary>
        public const float SigilGlowScale = 1.45f;

        /// <summary>
        /// The sigil of a rune id, in the manner of old runic staves: a body (a stave with branches, two joined staves, a
        /// lozenge, angles, bumps, hooks or a ring) drawn or mirrored, and a small mark beside it (dots or a bar). About three
        /// hundred and fifty different looks; the same id always gets the same one.
        /// </summary>
        public static SigilShape Sigil(string id) => Sigil(id, 0);

        /// <summary>The sigil of a rune id drawn with another roll of the dice (<paramref name="salt"/> above 0): see <see cref="DistinctSalts"/>.</summary>
        public static SigilShape Sigil(string id, int salt)
        {
            var rng = new Rng(Mix(Hash(id ?? "") + (uint)salt * 0x9E3779B9u));
            var s = new SigilShape();
            const float T = 0.82f, B = 0.18f;
            // Families by weight: the stave with branches has the most forms, rings and hooks the fewest.
            int pick = rng.Range(13);
            s.family = pick < 3 ? 0 : pick < 5 ? 1 : pick < 7 ? 2 : pick < 9 ? 3 : pick < 11 ? 4 : pick < 12 ? 5 : 6;
            switch (s.family)
            {
                case 0: // a stave with branches
                {
                    s.Line(0.5f, B, 0.5f, T);
                    float[] rows = { 0.82f, 0.66f, 0.5f, 0.34f };
                    int branches = 1 + rng.Range(3), used = 0;
                    for (int i = 0; i < branches; i++)
                    {
                        int row = rng.Range(rows.Length);
                        if ((used & (1 << row)) != 0) continue;
                        used |= 1 << row;
                        float y = rows[row];
                        float dy = rng.Range(2) == 0 ? -0.18f : 0.18f;
                        if (y + dy > T) dy = -0.18f;
                        if (y + dy < B) dy = 0.18f;
                        int side = rng.Range(3); // right, left, both
                        if (side != 1) s.Line(0.5f, y, 0.72f, y + dy);
                        if (side != 0) s.Line(0.5f, y, 0.28f, y + dy);
                        s.variant = s.variant * 31 + row * 7 + side * 2 + (dy > 0f ? 1 : 0) + 1;
                    }
                    break;
                }
                case 1: // two staves and what joins them
                {
                    s.Line(0.31f, B, 0.31f, T);
                    s.Line(0.69f, B, 0.69f, T);
                    s.variant = rng.Range(4);
                    switch (s.variant)
                    {
                        case 0: s.Line(0.31f, 0.63f, 0.69f, 0.4f); break;
                        case 1: s.Line(0.31f, T, 0.69f, B); s.Line(0.31f, B, 0.69f, T); break;
                        case 2: s.Path(0.31f, T, 0.5f, 0.58f, 0.69f, T); break;
                        default: s.Line(0.31f, 0.69f, 0.69f, 0.52f); s.Line(0.31f, 0.48f, 0.69f, 0.31f); break;
                    }
                    break;
                }
                case 2: // a lozenge
                {
                    s.variant = rng.Range(3);
                    switch (s.variant)
                    {
                        case 0: s.Path(0.5f, 0.8f, 0.75f, 0.5f, 0.5f, 0.2f, 0.25f, 0.5f, 0.5f, 0.8f); break;
                        case 1:
                            s.Path(0.5f, T, 0.71f, 0.6f, 0.5f, 0.38f, 0.29f, 0.6f, 0.5f, T);
                            s.Line(0.395f, 0.49f, 0.25f, B);
                            s.Line(0.605f, 0.49f, 0.75f, B);
                            break;
                        default:
                            s.Path(0.5f, 0.72f, 0.69f, 0.5f, 0.5f, 0.28f, 0.31f, 0.5f, 0.5f, 0.72f);
                            s.Line(0.5f, B, 0.5f, T);
                            break;
                    }
                    break;
                }
                case 3: // angles
                {
                    s.variant = rng.Range(5);
                    switch (s.variant)
                    {
                        case 0: s.Path(0.67f, 0.79f, 0.33f, 0.5f, 0.67f, 0.21f); break;
                        case 1: s.Line(0.5f, B, 0.5f, T); s.Line(0.5f, T, 0.28f, 0.6f); s.Line(0.5f, T, 0.72f, 0.6f); break;
                        case 2: s.Line(0.27f, 0.8f, 0.73f, 0.2f); s.Line(0.27f, 0.2f, 0.73f, 0.8f); break;
                        case 3: s.Path(0.35f, T, 0.65f, 0.61f, 0.35f, 0.39f, 0.65f, B); break;
                        default: s.Path(0.44f, T, 0.26f, 0.61f, 0.44f, 0.4f); s.Path(0.56f, 0.6f, 0.74f, 0.39f, 0.56f, B); break;
                    }
                    break;
                }
                case 4: // a stave with bumps
                {
                    s.Line(0.38f, B, 0.38f, T);
                    s.variant = rng.Range(4);
                    switch (s.variant)
                    {
                        case 0: s.Path(0.38f, 0.78f, 0.65f, 0.61f, 0.38f, 0.44f); break;
                        case 1: s.Path(0.38f, T, 0.63f, 0.66f, 0.38f, 0.5f, 0.63f, 0.34f, 0.38f, B); break;
                        case 2: s.Line(0.38f, T, 0.63f, 0.69f); s.Line(0.38f, B, 0.63f, 0.31f); break;
                        default: s.Path(0.38f, T, 0.65f, 0.65f, 0.38f, 0.52f); s.Line(0.38f, 0.38f, 0.61f, 0.25f); break;
                    }
                    break;
                }
                case 5: // a stave with hooked ends
                {
                    s.Line(0.5f, B, 0.5f, T);
                    s.variant = rng.Range(2);
                    if (s.variant == 0) { s.Line(0.5f, T, 0.68f, 0.66f); s.Line(0.5f, B, 0.32f, 0.34f); }
                    else { s.Line(0.5f, T, 0.69f, 0.7f); s.Line(0.5f, 0.5f, 0.31f, 0.38f); }
                    break;
                }
                default: // a stave through a ring
                {
                    s.family = 6;
                    s.Line(0.5f, B, 0.5f, T);
                    s.variant = rng.Range(2);
                    float cy = s.variant == 0 ? 0.64f : 0.5f, r = s.variant == 0 ? 0.12f : 0.15f;
                    const int n = 20;
                    for (int i = 0; i < n; i++)
                    {
                        double a0 = Math.PI * 2.0 * i / n, a1 = Math.PI * 2.0 * (i + 1) / n;
                        s.Line(0.5f + (float)Math.Cos(a0) * r, cy + (float)Math.Sin(a0) * r, 0.5f + (float)Math.Cos(a1) * r, cy + (float)Math.Sin(a1) * r);
                    }
                    break;
                }
            }
            if (rng.Range(2) == 0)
            {
                s.mirrored = true;
                foreach (float[] st in s.strokes) { st[0] = 1f - st[0]; st[2] = 1f - st[2]; }
            }
            // A slightly hand-drawn line: every end moves a little (less than a stroke width, so joints stay closed).
            foreach (float[] st in s.strokes)
                for (int i = 0; i < 4; i++)
                    st[i] = Math.Max(0.06f, Math.Min(0.94f, st[i] + (rng.Value() - 0.5f) * 0.022f));
            // The mark beside the body, in the margin around it.
            s.mark = rng.Range(8);
            switch (s.mark)
            {
                case 1: s.Dot(0.5f, 0.075f, 0.038f); break;
                case 2: s.Dot(0.09f, 0.5f, 0.032f); s.Dot(0.91f, 0.5f, 0.032f); break;
                case 3: s.Line(0.4f, 0.925f, 0.6f, 0.925f); break;
                case 4: s.Dot(0.42f, 0.925f, 0.03f); s.Dot(0.58f, 0.925f, 0.03f); break;
                case 5: s.Line(0.38f, 0.075f, 0.62f, 0.075f); break;
                case 6: s.Dot(0.5f, 0.925f, 0.038f); break;
                case 7: s.Dot(0.42f, 0.075f, 0.03f); s.Dot(0.58f, 0.075f, 0.03f); break;
            }
            return s;
        }

        /// <summary>
        /// How alike two sigils look, 0 to 1: the share of their ink they have in common, seen small (24 pixels), the way a
        /// player compares them at a glance. The small marks barely count; the body does.
        /// </summary>
        public static float LookAlike(SigilShape a, SigilShape b) => Likeness(Mask(a), Mask(b));

        private static float Likeness(bool[] ma, bool[] mb)
        {
            int both = 0, any = 0;
            for (int i = 0; i < ma.Length; i++)
            {
                if (ma[i] && mb[i]) both++;
                if (ma[i] || mb[i]) any++;
            }
            return any == 0 ? 1f : (float)both / any;
        }

        private const int MaskSize = 24;

        private static bool[] Mask(SigilShape s)
        {
            var m = new bool[MaskSize * MaskSize];
            float half = SigilStroke * 0.5f, px = 1f / MaskSize;
            for (int y = 0; y < MaskSize; y++)
                for (int x = 0; x < MaskSize; x++)
                    m[y * MaskSize + x] = s.Distance((x + 0.5f) * px, (y + 0.5f) * px, half) < half + px * 0.5f;
            return m;
        }

        /// <summary>
        /// A salt for each id, in order, so that every sigil looks unlike the ones before it (<see cref="LookAlike"/> below
        /// <paramref name="maxLikeness"/>), trying up to <paramref name="tries"/> rolls and keeping the least alike when none is.
        /// Given the same ids in the same order it always answers the same.
        /// </summary>
        public static int[] DistinctSalts(IList<string> ids, float maxLikeness = 0.55f, int tries = 48)
        {
            var salts = new int[ids.Count];
            var chosen = new List<bool[]>();   // the masks of the sigils already given out
            for (int i = 0; i < ids.Count; i++)
            {
                int best = 0;
                float bestScore = float.MaxValue;
                bool[] bestMask = null;
                for (int salt = 0; salt < tries; salt++)
                {
                    bool[] candidate = Mask(Sigil(ids[i], salt));
                    float worst = 0f;
                    foreach (bool[] c in chosen)
                    {
                        worst = Math.Max(worst, Likeness(candidate, c));
                        if (worst >= bestScore) break;
                    }
                    if (worst < bestScore) { bestScore = worst; best = salt; bestMask = candidate; }
                    if (worst < maxLikeness) break;
                }
                salts[i] = best;
                chosen.Add(bestMask ?? Mask(Sigil(ids[i], best)));
            }
            return salts;
        }

        /// <summary>A rune's sigil, white strokes with smooth edges.</summary>
        public static RunePixels SigilPicture(string id, int size = 96, int salt = 0)
        {
            SigilShape s = Sigil(id, salt);
            var p = new RunePixels(size, size);
            float half = SigilStroke * 0.5f, px = 1f / size;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = s.Distance((x + 0.5f) * px, (y + 0.5f) * px, half);
                    p.SetWhite(x, y, Clamp01((half - d) / px + 0.5f));
                }
            return p;
        }

        /// <summary>The soft glow of a rune's sigil (shown <see cref="SigilGlowScale"/> times the sigil's size, behind it).</summary>
        public static RunePixels SigilGlow(string id, int size = 64, int salt = 0)
        {
            SigilShape s = Sigil(id, salt);
            var p = new RunePixels(size, size);
            float half = SigilStroke * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = ((x + 0.5f) / size - 0.5f) * SigilGlowScale + 0.5f;
                    float v = ((y + 0.5f) / size - 0.5f) * SigilGlowScale + 0.5f;
                    float d = Math.Max(0f, s.Distance(u, v, half) - half);
                    float g = (float)Math.Exp(-(d / 0.085f) * (d / 0.085f));
                    // Fade to nothing at the picture's edge so the glow never shows a square.
                    float ex = Math.Min(x + 0.5f, size - x - 0.5f) / (size * 0.12f), ey = Math.Min(y + 0.5f, size - y - 0.5f) / (size * 0.12f);
                    p.SetWhite(x, y, g * 0.85f * Clamp01(Math.Min(ex, ey)));
                }
            return p;
        }

        // ================================================================== icons
        /// <summary>A small white icon with smooth edges.</summary>
        public static RunePixels Icon(RuneIcon icon, int size = 64)
        {
            var p = new RunePixels(size, size);
            const float w = 0.11f;
            var lines = new List<float[]>();
            Func<float, float, bool> fill = null;
            void L(float ax, float ay, float bx, float by) => lines.Add(new[] { ax, ay, bx, by });
            void P(params float[] xy) { for (int i = 0; i + 3 < xy.Length; i += 2) L(xy[i], xy[i + 1], xy[i + 2], xy[i + 3]); }
            void Arc(float cx, float cy, float r, float from, float to)
            {
                const int n = 20;
                for (int i = 0; i < n; i++)
                {
                    float a0 = from + (to - from) * i / n, a1 = from + (to - from) * (i + 1) / n;
                    L(cx + (float)Math.Cos(a0) * r, cy + (float)Math.Sin(a0) * r, cx + (float)Math.Cos(a1) * r, cy + (float)Math.Sin(a1) * r);
                }
            }
            switch (icon)
            {
                case RuneIcon.Close: L(0.3f, 0.3f, 0.7f, 0.7f); L(0.3f, 0.7f, 0.7f, 0.3f); break;
                case RuneIcon.Check: P(0.22f, 0.52f, 0.42f, 0.32f, 0.79f, 0.7f); break;
                case RuneIcon.ChevronLeft: P(0.6f, 0.24f, 0.35f, 0.5f, 0.6f, 0.76f); break;
                case RuneIcon.ChevronRight: P(0.4f, 0.24f, 0.65f, 0.5f, 0.4f, 0.76f); break;
                case RuneIcon.ChevronUp: P(0.24f, 0.38f, 0.5f, 0.64f, 0.76f, 0.38f); break;
                case RuneIcon.ChevronDown: P(0.24f, 0.62f, 0.5f, 0.36f, 0.76f, 0.62f); break;
                case RuneIcon.Plus: L(0.5f, 0.22f, 0.5f, 0.78f); L(0.22f, 0.5f, 0.78f, 0.5f); break;
                case RuneIcon.Sparkle:
                    fill = (x, y) => Star(x, y, 0.44f, 0.46f, 0.36f) || Star(x, y, 0.78f, 0.78f, 0.14f);
                    break;
                case RuneIcon.Diamond:
                    fill = (x, y) => Math.Abs(x - 0.5f) + Math.Abs(y - 0.5f) <= 0.32f;
                    break;
                case RuneIcon.Lock:
                    Arc(0.5f, 0.54f, 0.15f, 0f, 3.14159265f);
                    L(0.35f, 0.54f, 0.35f, 0.5f); L(0.65f, 0.54f, 0.65f, 0.5f);
                    fill = (x, y) => RoundedRect(x, y, 0.26f, 0.16f, 0.74f, 0.52f, 0.06f) <= 0f
                                     && (x - 0.5f) * (x - 0.5f) + (y - 0.36f) * (y - 0.36f) > 0.045f * 0.045f;
                    break;
                case RuneIcon.Key:
                    Arc(0.31f, 0.5f, 0.12f, 0f, 6.2831853f);
                    L(0.43f, 0.5f, 0.82f, 0.5f); L(0.7f, 0.5f, 0.7f, 0.37f); L(0.8f, 0.5f, 0.8f, 0.4f);
                    break;
                case RuneIcon.Book:
                    P(0.5f, 0.28f, 0.16f, 0.34f, 0.16f, 0.74f, 0.5f, 0.68f, 0.5f, 0.28f);
                    P(0.5f, 0.28f, 0.84f, 0.34f, 0.84f, 0.74f, 0.5f, 0.68f);
                    break;
                case RuneIcon.Drop:
                    fill = (x, y) =>
                    {
                        float dx = x - 0.5f, dy = y - 0.4f;
                        if (dx * dx + dy * dy <= 0.2f * 0.2f) return true;
                        if (y < 0.4f || y > 0.84f) return false;
                        float half = 0.2f * (0.84f - y) / 0.44f * 1.06f;
                        return Math.Abs(dx) <= half;
                    };
                    break;
                case RuneIcon.Soul:
                    Arc(0.5f, 0.5f, 0.3f, 0f, 6.2831853f);
                    fill = (x, y) => Math.Abs(x - 0.5f) + Math.Abs(y - 0.5f) <= 0.13f;
                    break;
                case RuneIcon.Dot:
                    fill = (x, y) => (x - 0.5f) * (x - 0.5f) + (y - 0.5f) * (y - 0.5f) <= 0.3f * 0.3f;
                    break;
                case RuneIcon.Quill:
                    L(0.2f, 0.16f, 0.5f, 0.48f);
                    fill = (x, y) =>
                    {
                        // A vane along the shaft from (0.36, 0.33) to (0.82, 0.84).
                        float ax = 0.36f, ay = 0.33f, bx = 0.82f, by = 0.84f;
                        float dx = bx - ax, dy = by - ay, len = (float)Math.Sqrt(dx * dx + dy * dy);
                        float t = ((x - ax) * dx + (y - ay) * dy) / (len * len);
                        if (t < 0f || t > 1f) return false;
                        float dist = Math.Abs((x - ax) * dy - (y - ay) * dx) / len;
                        return dist <= 0.12f * (float)Math.Sin(Math.PI * t);
                    };
                    break;
                case RuneIcon.Anvil:
                    fill = (x, y) =>
                    {
                        if (y >= 0.58f && y <= 0.7f && x >= 0.3f && x <= 0.86f) return true; // the face
                        if (x >= 0.1f && x < 0.3f) // the horn, tapering to a point
                        {
                            float t = (0.3f - x) / 0.2f;
                            return y <= 0.7f - 0.02f * t && y >= 0.58f + 0.085f * t;
                        }
                        if (y >= 0.38f && y < 0.58f) // the waist
                        {
                            float t = (0.58f - y) / 0.2f;
                            return x >= 0.4f + 0.07f * t && x <= 0.75f - 0.08f * t;
                        }
                        if (y >= 0.2f && y < 0.38f) // the foot
                        {
                            float t = (0.38f - y) / 0.18f;
                            return x >= 0.47f - 0.16f * t && x <= 0.67f + 0.15f * t;
                        }
                        return false;
                    };
                    break;
                case RuneIcon.Hammer:
                    L(0.22f, 0.16f, 0.6f, 0.6f); // the handle
                    fill = (x, y) =>
                    {
                        // The head, across the top of the handle.
                        const float dx = 0.6526f, dy = 0.7577f; // along the handle
                        float px = x - 0.63f, py = y - 0.635f;
                        float along = px * dx + py * dy, across = px * -dy + py * dx;
                        return Math.Abs(along) <= 0.09f && Math.Abs(across) <= 0.24f;
                    };
                    break;
                case RuneIcon.Bag:
                    fill = (x, y) =>
                    {
                        float bx = x - 0.5f, by = y - 0.39f, side = Math.Abs(x - 0.5f);
                        if (bx * bx + by * by <= 0.27f * 0.27f) return true; // the sack
                        if (y >= 0.6f && y <= 0.67f) return side <= 0.075f; // the tied neck
                        if (y < 0.67f || y > 0.84f) return false;
                        // The cloth above the tie, fanning out to two ears.
                        float spread = 0.075f + (y - 0.67f) / 0.17f * 0.115f, k = side / 0.19f;
                        return side <= spread && y <= 0.84f - 0.045f * (1f - k * k);
                    };
                    break;
                case RuneIcon.Eye:
                    Arc(0.5f, 0.276f, 0.424f, 0.557f, 2.585f);
                    Arc(0.5f, 0.724f, 0.424f, -2.585f, -0.557f);
                    fill = (x, y) => (x - 0.5f) * (x - 0.5f) + (y - 0.5f) * (y - 0.5f) <= 0.12f * 0.12f;
                    break;
                case RuneIcon.Flame:
                    fill = (x, y) => (InFlame(x, y, 0.5f, 0.33f, 0.25f, 0.9f, 0.12f) // the flame
                                      || InFlame(x, y, 0.33f, 0.47f, 0.075f, 0.7f, -0.06f)) // a tongue licking up its side
                                     && !InFlame(x, y, 0.5f, 0.27f, 0.105f, 0.58f, -0.04f); // the bright heart
                    break;
                case RuneIcon.Clock:
                    Arc(0.5f, 0.5f, 0.31f, 0f, 6.2831853f);
                    L(0.5f, 0.5f, 0.5f, 0.69f);
                    L(0.5f, 0.5f, 0.64f, 0.42f);
                    break;
                case RuneIcon.Coin:
                    fill = (x, y) =>
                    {
                        float r = (float)Math.Sqrt((x - 0.5f) * (x - 0.5f) + (y - 0.5f) * (y - 0.5f));
                        return r <= 0.32f && (r < 0.195f || r > 0.25f); // the face and its milled rim
                    };
                    break;
                case RuneIcon.Scales:
                    L(0.5f, 0.2f, 0.5f, 0.76f); // the post
                    L(0.18f, 0.68f, 0.82f, 0.68f); // the beam
                    L(0.33f, 0.2f, 0.67f, 0.2f); // the foot
                    fill = (x, y) =>
                    {
                        if ((x - 0.5f) * (x - 0.5f) + (y - 0.8f) * (y - 0.8f) <= 0.065f * 0.065f) return true; // the finial
                        for (int side = 0; side < 2; side++)
                        {
                            // A pan hung from each end of the beam by two fine cords.
                            float cx = side == 0 ? 0.2f : 0.8f;
                            float dx = x - cx, dy = y - 0.42f;
                            if (dy <= 0f && dx * dx + dy * dy <= 0.125f * 0.125f) return true;
                            if (SegmentDistance(x, y, cx, 0.68f, cx - 0.105f, 0.42f) <= 0.022f
                                || SegmentDistance(x, y, cx, 0.68f, cx + 0.105f, 0.42f) <= 0.022f) return true;
                        }
                        return false;
                    };
                    break;
                case RuneIcon.Search:
                    Arc(0.43f, 0.57f, 0.2f, 0f, 6.2831853f); // the lens
                    L(0.58f, 0.42f, 0.79f, 0.21f);
                    fill = (x, y) => SegmentDistance(x, y, 0.64f, 0.36f, 0.78f, 0.22f) <= 0.075f; // the grip
                    break;
            }
            float half = w * 0.5f, pxs = 1f / size;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) * pxs, v = (y + 0.5f) * pxs;
                    float a = 0f;
                    if (lines.Count > 0)
                    {
                        float d = float.MaxValue;
                        foreach (float[] l in lines) d = Math.Min(d, SegmentDistance(u, v, l[0], l[1], l[2], l[3]));
                        a = Clamp01((half - d) / pxs + 0.5f);
                    }
                    if (fill != null && a < 1f)
                    {
                        int hits = 0;
                        for (int sy = 0; sy < 4; sy++)
                            for (int sx = 0; sx < 4; sx++)
                                if (fill((x + (sx + 0.5f) / 4f) * pxs, (y + (sy + 0.5f) / 4f) * pxs)) hits++;
                        a = Math.Max(a, hits / 16f);
                    }
                    p.SetWhite(x, y, a);
                }
            return p;
        }

        /// <summary>
        /// A flame: a round base of radius <paramref name="r"/> centred on (cx, cy), tapering up to a point at
        /// <paramref name="tipY"/>, the point leaning <paramref name="lean"/> to the right.
        /// </summary>
        private static bool InFlame(float x, float y, float cx, float cy, float r, float tipY, float lean)
        {
            float dx = x - cx, dy = y - cy;
            if (dx * dx + dy * dy <= r * r) return true;
            if (y < cy || y > tipY) return false;
            float t = (y - cy) / (tipY - cy);
            float centre = cx + lean * t * t;
            return Math.Abs(x - centre) <= r * (float)Math.Pow(1f - t, 0.85);
        }

        /// <summary>A four-pointed star centred on (cx, cy) of the given radius.</summary>
        private static bool Star(float x, float y, float cx, float cy, float radius)
        {
            float dx = x - cx, dy = y - cy;
            float r = (float)Math.Sqrt(dx * dx + dy * dy);
            if (r > radius) return false;
            float ang = (float)Math.Atan2(dy, dx);
            float reach = radius * (0.16f + 0.84f * (float)Math.Pow(Math.Abs(Math.Cos(2f * ang)), 4.0));
            return r <= reach;
        }

        private static byte ToByte(float v) => (byte)(v <= 0f ? 0 : v >= 255f ? 255 : (int)(v + 0.5f));

        internal static byte AlphaByte(float a) => ToByte(Clamp01(a) * 255f);
    }

    /// <summary>The icons <see cref="RuneArtPixels.Icon"/> draws.</summary>
    public enum RuneIcon
    {
        Close, Check, ChevronLeft, ChevronRight, ChevronUp, ChevronDown, Plus, Sparkle, Diamond, Lock, Key, Book, Drop, Soul, Dot, Quill,
        // The workshop's (the crafting station's window).
        Anvil, Hammer, Bag, Eye, Flame, Clock,
        // The shop's (the merchant's window).
        Coin, Scales, Search,
    }

    /// <summary>An RGBA picture, 8 bits per channel, rows from the bottom up (Unity's texture order).</summary>
    public sealed class RunePixels
    {
        public readonly int Width, Height;
        public readonly byte[] Rgba;

        public RunePixels(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            Width = width;
            Height = height;
            Rgba = new byte[width * height * 4];
        }

        public byte Alpha(int x, int y) => Rgba[(y * Width + x) * 4 + 3];

        public void Set(int x, int y, byte r, byte g, byte b, byte a)
        {
            int i = (y * Width + x) * 4;
            Rgba[i] = r; Rgba[i + 1] = g; Rgba[i + 2] = b; Rgba[i + 3] = a;
        }

        public void SetWhite(int x, int y, float alpha) => Set(x, y, 255, 255, 255, RuneArtPixels.AlphaByte(alpha));
    }
}
