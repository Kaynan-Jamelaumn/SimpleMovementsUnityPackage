using UnityEngine;

/// <summary>
/// The pictures the sight screen draws with, made in code once per session (no assets to import): an eye's half of the
/// screen, the dark edges of tunnel vision, an eyelid, a soft blot, floaters, the shimmering arc of a migraine aura and
/// a grain of static.
/// </summary>
internal static class SightSprites
{
    private static Sprite side, vignette, lid, blot, aura;
    private static Sprite[] floaters;
    private static Texture2D noise;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        side = vignette = lid = blot = aura = null;
        floaters = null;
        noise = null;
    }

    /// <summary>Opaque at the left edge, fading out past the middle (an eye's half of the screen).</summary>
    public static Sprite Side
    {
        get
        {
            if (side != null)
                return side;
            const int width = 128;
            Color32[] px = new Color32[width * 2];
            for (int x = 0; x < width; x++)
            {
                float f = (x + 0.5f) / width;
                byte a = (byte)Mathf.RoundToInt((1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.62f, 1f, f))) * 255f);
                px[x] = px[width + x] = new Color32(255, 255, 255, a);
            }
            return side = Make("Sight Eye", width, 2, px);
        }
    }

    /// <summary>A clear centre that darkens toward the edges.</summary>
    public static Sprite Vignette
    {
        get
        {
            if (vignette != null)
                return vignette;
            const int size = 128;
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.4142f;
                    byte a = (byte)Mathf.RoundToInt(Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.22f, 0.92f, d)) * 255f);
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            return vignette = Make("Sight Vignette", size, size, px);
        }
    }

    /// <summary>An upper eyelid: opaque at the top, a soft curved lower edge (flipped upside down for the lower lid).</summary>
    public static Sprite Lid
    {
        get
        {
            if (lid != null)
                return lid;
            const int w = 64, h = 128;
            Color32[] px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f;
                    float v = (y + 0.5f) / h;
                    // The edge curves: lower in the middle than at the corners, as a lid's rim does.
                    float edge = 0.32f - 0.14f * (1f - u * u);
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge - 0.06f, edge + 0.22f, v));
                    px[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            return lid = Make("Sight Lid", w, h, px);
        }
    }

    /// <summary>A soft round blot, solid in the middle (a blind spot).</summary>
    public static Sprite Blot
    {
        get
        {
            if (blot != null)
                return blot;
            const int size = 128;
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    // A little uneven, as a real blind spot is.
                    float wobble = 0.06f * Mathf.Sin(Mathf.Atan2(dy, dx) * 3f + 0.7f);
                    float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f + wobble, 1f, r));
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            return blot = Make("Sight Blot", size, size, px);
        }
    }

    /// <summary>A floater in the eye (three kinds: a strand, a few specks, a ring), translucent with a darker rim.</summary>
    public static Sprite Floater(int kind)
    {
        if (floaters == null)
            floaters = new Sprite[3];
        kind = Mathf.Abs(kind) % 3;
        if (floaters[kind] != null)
            return floaters[kind];
        const int size = 64;
        float[] alpha = new float[size * size];
        if (kind == 0)
        {
            // A wavy strand.
            for (int i = 0; i <= 60; i++)
            {
                float t = i / 60f;
                Disc(alpha, size, 0.15f + 0.7f * t, 0.5f + 0.16f * Mathf.Sin(t * 9.4f + 0.4f), 0.045f, 0.55f);
            }
        }
        else if (kind == 1)
        {
            Disc(alpha, size, 0.35f, 0.45f, 0.11f, 0.6f);
            Disc(alpha, size, 0.58f, 0.6f, 0.07f, 0.6f);
            Disc(alpha, size, 0.66f, 0.34f, 0.05f, 0.6f);
            Disc(alpha, size, 0.45f, 0.72f, 0.04f, 0.6f);
        }
        else
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size - 0.5f, dy = (y + 0.5f) / size - 0.5f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ring = 1f - Mathf.Clamp01(Mathf.Abs(r - 0.26f) / 0.07f);
                    alpha[y * size + x] = Mathf.Max(alpha[y * size + x], ring * 0.7f);
                }
        }
        Color32[] px = new Color32[size * size];
        for (int i = 0; i < px.Length; i++)
            px[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha[i]) * 255f));
        return floaters[kind] = Make("Sight Floater " + kind, size, size, px);
    }

    /// <summary>
    /// The shimmering zigzag arc of a migraine aura (a "fortification spectrum"), with the grey blind patch it leaves
    /// on its inner side. Coloured, so the image it is drawn with should be white.
    /// </summary>
    public static Sprite Aura
    {
        get
        {
            if (aura != null)
                return aura;
            const int size = 256;
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size - 0.5f, dy = (y + 0.5f) / size - 0.5f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;
                    float angle = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg; // 0 = right, the arc opens to the left
                    float span = Mathf.InverseLerp(125f, 95f, Mathf.Abs(angle)); // 1 inside the arc, fading at its ends
                    if (span <= 0f)
                        continue;
                    // The zigzag: the band's radius goes in and out along the arc.
                    float zig = Mathf.PingPong(angle / 11f, 1f);
                    float band = 0.82f + 0.07f * zig;
                    float d = Mathf.Abs(r - band);
                    float core = 1f - Mathf.Clamp01(d / 0.035f);
                    float fringe = 1f - Mathf.Clamp01(d / 0.075f);
                    // Bright core, coloured fringes changing along the arc.
                    float hue = Mathf.Repeat(angle / 70f, 1f);
                    Color tint = Color.HSVToRGB(hue, 0.55f, 1f);
                    Color c = Color.Lerp(tint, Color.white, core);
                    float a = Mathf.Max(core, fringe * 0.55f) * span;
                    // The blind patch inside the arc: grey, faint toward the middle.
                    float patch = Mathf.Clamp01(Mathf.InverseLerp(0.35f, band - 0.08f, r)) * (r < band - 0.04f ? 1f : 0f) * 0.55f * span;
                    if (patch > a)
                    {
                        c = Color.Lerp(new Color(0.5f, 0.5f, 0.52f, 1f), c, a / Mathf.Max(0.001f, patch));
                        a = patch;
                    }
                    px[y * size + x] = new Color32((byte)(c.r * 255f), (byte)(c.g * 255f), (byte)(c.b * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            return aura = Make("Sight Aura", size, size, px);
        }
    }

    /// <summary>Static: specks dark and light at random, as many of each (drawn over the picture it changes little on average).</summary>
    public static Texture2D Noise
    {
        get
        {
            if (noise != null)
                return noise;
            const int size = 128;
            var random = new System.Random(4511);
            Color32[] px = new Color32[size * size];
            for (int i = 0; i < px.Length; i++)
            {
                byte v = random.NextDouble() < 0.5 ? (byte)0 : (byte)255;
                double speck = random.NextDouble();
                byte a = speck < 0.55 ? (byte)0 : (byte)(80 + random.Next(176));
                px[i] = new Color32(v, v, v, a);
            }
            noise = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Sight Static",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.DontSave,
            };
            noise.SetPixels32(px);
            noise.Apply(false, true);
            return noise;
        }
    }

    private static void Disc(float[] alpha, int size, float cx, float cy, float radius, float strength)
    {
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size - cx, dy = (y + 0.5f) / size - cy;
                float r = Mathf.Sqrt(dx * dx + dy * dy) / radius;
                if (r >= 1f)
                    continue;
                // Clear-ish middle, darker rim: how floaters look against the sky.
                float a = (0.45f + 0.55f * Mathf.SmoothStep(0.4f, 1f, r)) * (1f - Mathf.SmoothStep(0.85f, 1f, r)) * strength;
                int i = y * size + x;
                if (a > alpha[i])
                    alpha[i] = a;
            }
    }

    private static Sprite Make(string name, int width, int height, Color32[] pixels)
    {
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = name,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave,
        };
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        Sprite s = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f);
        s.name = name;
        s.hideFlags = HideFlags.DontSave;
        return s;
    }
}
