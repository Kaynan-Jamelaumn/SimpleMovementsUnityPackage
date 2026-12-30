using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The pictures of the weather panel and the status strip, drawn in code (no art needed): a coloured one for every kind of weather, with
/// the moon instead of the sun at night, and small white ones for the elements of a status. Made once, when they are first needed.
/// </summary>
public static class WeatherIcons
{
    private const int Size = 112, SmallSize = 48;

    private static readonly Dictionary<int, Sprite> weather = new Dictionary<int, Sprite>();
    private static readonly Dictionary<ElementType, Sprite> elements = new Dictionary<ElementType, Sprite>();
    private static Sprite arrow, roof, up, down;

    private static readonly Color Sun = new Color(1f, 0.8f, 0.32f), Moon = new Color(0.86f, 0.89f, 1f), Light = new Color(0.94f, 0.95f, 0.98f), Grey = new Color(0.72f, 0.76f, 0.83f),
        Dark = new Color(0.46f, 0.5f, 0.6f), Water = new Color(0.42f, 0.72f, 1f), Snow = Color.white, Ice = new Color(0.78f, 0.92f, 1f), Bolt = new Color(1f, 0.87f, 0.3f),
        Sand = new Color(0.93f, 0.73f, 0.44f), SandDark = new Color(0.76f, 0.55f, 0.3f), Heat = new Color(1f, 0.5f, 0.24f), Funnel = new Color(0.66f, 0.69f, 0.76f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        weather.Clear();
        elements.Clear();
        arrow = roof = up = down = null;
    }

    /// <summary>The picture of a kind of weather, by day or by night.</summary>
    public static Sprite For(WeatherType type, bool night = false)
    {
        int key = (int)type * 2 + (night ? 1 : 0);
        if (weather.TryGetValue(key, out Sprite s) && s != null)
            return s;
        s = Make("Weather Icon " + type, Size, (x, y) => Paint(type, night, x, y));
        weather[key] = s;
        return s;
    }

    /// <summary>The white picture of a status: a drop for water, a flame, a flake... or an arrow when it has no element.</summary>
    public static Sprite For(ElementType element, bool bad)
    {
        switch (element)
        {
            case ElementType.Water: return InjuryIcons.Shape(InjuryIconShape.Drop);
            case ElementType.Fire: return InjuryIcons.Shape(InjuryIconShape.Flame);
            case ElementType.Ice: return InjuryIcons.Shape(InjuryIconShape.Frost);
            case ElementType.Poison: return InjuryIcons.Shape(InjuryIconShape.Fang);
            case ElementType.Dark: return InjuryIcons.Shape(InjuryIconShape.Skull);
            case ElementType.None: return bad ? Down() : Up();
        }
        if (elements.TryGetValue(element, out Sprite s) && s != null)
            return s;
        s = Make("Element Icon " + element, SmallSize, (x, y) => White(Element(element, x, y), 2f / SmallSize));
        elements[element] = s;
        return s;
    }

    /// <summary>The colour of a status with this element.</summary>
    public static Color ColorOf(ElementType element, bool bad)
    {
        switch (element)
        {
            case ElementType.Water: return new Color(0.45f, 0.75f, 1f);
            case ElementType.Fire: return new Color(1f, 0.55f, 0.27f);
            case ElementType.Ice: return new Color(0.66f, 0.9f, 1f);
            case ElementType.Lightning: return new Color(1f, 0.9f, 0.4f);
            case ElementType.Poison: return new Color(0.62f, 0.86f, 0.36f);
            case ElementType.Holy: return new Color(1f, 0.93f, 0.65f);
            case ElementType.Dark: return new Color(0.76f, 0.58f, 0.95f);
            case ElementType.Wind: return new Color(0.72f, 0.95f, 0.86f);
            case ElementType.Earth: return new Color(0.88f, 0.69f, 0.43f);
            default: return bad ? new Color(1f, 0.5f, 0.44f) : new Color(0.6f, 0.88f, 0.5f);
        }
    }

    /// <summary>An arrow that points up (the wind's direction: turn it).</summary>
    public static Sprite Arrow() => arrow != null ? arrow : arrow = Make("Wind Arrow", SmallSize, (x, y) =>
        White(Mathf.Min(Triangle(x, y, 0f, 0.86f, -0.52f, 0.06f, 0.52f, 0.06f), Segment(x, y, 0f, 0.1f, 0f, -0.78f, 0.13f)), 2f / SmallSize));

    /// <summary>A small roof: under shelter.</summary>
    public static Sprite Roof() => roof != null ? roof : roof = Make("Shelter Icon", SmallSize, (x, y) =>
        White(Mathf.Min(Mathf.Min(Segment(x, y, -0.8f, 0f, 0f, 0.66f, 0.13f), Segment(x, y, 0.8f, 0f, 0f, 0.66f, 0.13f)),
            Mathf.Max(Box(x, y, 0f, -0.35f, 0.5f, 0.42f), -Box(x, y, 0f, -0.5f, 0.17f, 0.32f))), 2f / SmallSize));

    private static Sprite Up() => up != null ? up : up = Make("Status Up", SmallSize, (x, y) =>
        White(Mathf.Min(Chevron(x, y - 0.12f), Chevron(x, y + 0.42f)), 2f / SmallSize));

    private static Sprite Down() => down != null ? down : down = Make("Status Down", SmallSize, (x, y) =>
        White(Mathf.Min(Chevron(x, -y - 0.12f), Chevron(x, -y + 0.42f)), 2f / SmallSize));

    // ------------------------------------------------------------------ the pictures (x and y from -1 to 1, y up)

    private const float Pixel = 2f / Size;

    private static Color Paint(WeatherType type, bool night, float x, float y)
    {
        Color c = Color.clear;
        switch (type)
        {
            case WeatherType.Clear:
                Star(ref c, night, x, y, 0f, 0f, 1f);
                break;
            case WeatherType.Cloudy:
                Star(ref c, night, x, y, 0.34f, 0.36f, 0.62f);
                Cloud(ref c, Light, x, y, -0.1f, -0.2f, 0.86f);
                break;
            case WeatherType.Windy:
                Wind(ref c, Light, x, y);
                break;
            case WeatherType.Mist:
                Star(ref c, night, x, y, 0f, 0.3f, 0.7f);
                for (int i = 0; i < 3; i++)
                    Over(ref c, Grey, Wave(x, y, -0.22f - i * 0.27f, 0.86f - 0.12f * i, 0.075f, i));
                break;
            case WeatherType.Fog:
                Cloud(ref c, Grey, x, y, 0f, 0.26f, 0.78f);
                for (int i = 0; i < 3; i++)
                    Over(ref c, Light, Wave(x, y, -0.3f - i * 0.24f, 0.86f - 0.14f * i, 0.07f, i));
                break;
            case WeatherType.Rain:
                Cloud(ref c, Grey, x, y, 0f, 0.24f, 0.92f);
                for (int i = 0; i < 4; i++)
                    Over(ref c, Water, Segment(x, y, -0.5f + i * 0.36f, -0.36f - 0.1f * (i & 1), -0.62f + i * 0.36f, -0.7f - 0.1f * (i & 1), 0.065f));
                break;
            case WeatherType.Thunderstorm:
                Cloud(ref c, Dark, x, y, 0f, 0.24f, 0.92f);
                Over(ref c, Water, Segment(x, y, -0.5f, -0.38f, -0.6f, -0.66f, 0.06f));
                Over(ref c, Water, Segment(x, y, 0.52f, -0.38f, 0.42f, -0.66f, 0.06f));
                Over(ref c, Bolt, Zigzag(x, y, 0f, -0.36f, 0.62f));
                break;
            case WeatherType.Hail:
                Cloud(ref c, Dark, x, y, 0f, 0.24f, 0.92f);
                for (int i = 0; i < 5; i++)
                    Over(ref c, Ice, Circle(x, y, -0.52f + i * 0.26f, (i & 1) == 0 ? -0.44f : -0.74f, 0.105f));
                break;
            case WeatherType.Snow:
                Cloud(ref c, Grey, x, y, 0f, 0.24f, 0.92f);
                for (int i = 0; i < 3; i++)
                    Over(ref c, Snow, Flake(x, y, -0.44f + i * 0.44f, i == 1 ? -0.68f : -0.5f, 0.19f, 0.04f));
                break;
            case WeatherType.Blizzard:
                Cloud(ref c, Dark, x, y, 0.06f, 0.34f, 0.8f);
                Over(ref c, Light, Curl(x, y, -0.86f, -0.12f, 0.95f, 0.17f, 0.065f));
                Over(ref c, Light, Segment(x, y, -0.7f, -0.42f, 0.34f, -0.42f, 0.065f));
                Over(ref c, Snow, Flake(x, y, 0.62f, -0.44f, 0.2f, 0.04f));
                Over(ref c, Snow, Flake(x, y, -0.46f, -0.74f, 0.18f, 0.04f));
                Over(ref c, Snow, Flake(x, y, 0.1f, -0.78f, 0.16f, 0.036f));
                break;
            case WeatherType.Sandstorm:
                Over(ref c, Sand, Curl(x, y, -0.88f, 0.3f, 1.05f, 0.22f, 0.085f));
                Over(ref c, SandDark, Curl(x, y, -0.6f, -0.06f, 1.15f, 0.17f, 0.075f));
                Over(ref c, Sand, Segment(x, y, -0.9f, -0.4f, 0.3f, -0.4f, 0.08f));
                for (int i = 0; i < 6; i++)
                    Over(ref c, i % 2 == 0 ? Sand : SandDark, Circle(x, y, -0.75f + i * 0.3f, -0.68f - 0.12f * ((i * 7) % 3), 0.065f));
                break;
            case WeatherType.HeatWave:
                Star(ref c, false, x, y, 0f, 0.26f, 0.82f, Heat);
                for (int i = 0; i < 3; i++)
                    Over(ref c, Heat, Wave(x, y, -0.5f - i * 0.21f, 0.72f - 0.12f * i, 0.06f, i));
                break;
            case WeatherType.Tornado:
                for (int i = 0; i < 6; i++)
                {
                    float t = i / 5f, wide = Mathf.Lerp(0.82f, 0.1f, Mathf.Pow(t, 0.8f)), at = 0.78f - i * 0.3f, off = 0.14f * Mathf.Sin(i * 1.4f);
                    Over(ref c, i % 2 == 0 ? Funnel : Dark, Segment(x, y, -wide + off, at + 0.03f, wide + off, at - 0.03f, 0.105f - 0.008f * i));
                }
                break;
        }
        return c;
    }

    // The sun with its rays, or a crescent moon.
    private static void Star(ref Color c, bool night, float x, float y, float cx, float cy, float size, Color? own = null)
    {
        x = (x - cx) / size;
        y = (y - cy) / size;
        if (night)
        {
            Over(ref c, Moon, Mathf.Max(Circle(x, y, -0.05f, 0f, 0.68f), -Circle(x, y, 0.3f, 0.2f, 0.58f)) * size);
            return;
        }
        Color sun = own ?? Sun;
        Over(ref c, sun, Circle(x, y, 0f, 0f, 0.46f) * size);
        float angle = Mathf.Repeat(Mathf.Atan2(y, x), Mathf.PI / 4f) - Mathf.PI / 8f, far = Mathf.Sqrt(x * x + y * y);
        Over(ref c, sun, Segment(far * Mathf.Cos(angle), far * Mathf.Sin(angle), 0.68f, 0f, 0.88f, 0f, 0.075f) * size);
    }

    private static void Cloud(ref Color c, Color of, float x, float y, float cx, float cy, float size)
    {
        x = (x - cx) / size;
        y = (y - cy) / size;
        float shape = Mathf.Min(Mathf.Min(Circle(x, y, -0.46f, -0.1f, 0.33f), Circle(x, y, 0.02f, 0.13f, 0.47f)), Mathf.Min(Circle(x, y, 0.52f, -0.08f, 0.35f), Box(x, y, 0.02f, -0.24f, 0.52f, 0.19f)));
        // A little darker below.
        Color shade = Color.Lerp(of, new Color(of.r * 0.8f, of.g * 0.82f, of.b * 0.87f), Mathf.Clamp01(0.35f - y));
        shade.a = 1f;
        Over(ref c, shade, shape * size);
    }

    private static void Wind(ref Color c, Color of, float x, float y)
    {
        Over(ref c, of, Curl(x, y, -0.88f, 0.2f, 0.95f, 0.26f, 0.08f));
        Over(ref c, Grey, Curl(x, y, -0.6f, -0.14f, 1.12f, 0.2f, 0.075f));
        Over(ref c, of, Segment(x, y, -0.88f, -0.48f, 0.24f, -0.48f, 0.075f));
    }

    // A line to the right that curls up at its end.
    private static float Curl(float x, float y, float fromX, float at, float length, float radius, float thick)
    {
        float end = fromX + length, line = Segment(x, y, fromX, at, end, at, thick);
        float dx = x - end, dy = y - (at + radius), ring = Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - radius) - thick;
        bool open = dx < 0f && dy < radius * 0.55f; // it does not close
        return Mathf.Min(line, open ? Segment(x, y, end - radius * 0.72f, at + radius * 1.62f, end - radius * 0.7f, at + radius * 1.6f, thick) : ring);
    }

    private static float Wave(float x, float y, float at, float half, float thick, int number)
    {
        float bent = y - at - 0.045f * Mathf.Sin(x * 7f + number * 2f);
        return Segment(x, bent, -half, 0f, half, 0f, thick);
    }

    private static float Flake(float x, float y, float cx, float cy, float size, float thick)
    {
        x -= cx;
        y -= cy;
        float d = Segment(x, y, 0f, -size, 0f, size, thick);
        d = Mathf.Min(d, Segment(x, y, -size * 0.866f, -size * 0.5f, size * 0.866f, size * 0.5f, thick));
        return Mathf.Min(d, Segment(x, y, -size * 0.866f, size * 0.5f, size * 0.866f, -size * 0.5f, thick));
    }

    private static float Zigzag(float x, float y, float cx, float cy, float size)
    {
        x = (x - cx) / size;
        y = (y - cy) / size;
        return Mathf.Min(Triangle(x, y, 0.22f, 0.95f, -0.42f, -0.12f, 0.16f, 0.06f), Triangle(x, y, -0.2f, -0.98f, 0.42f, 0.14f, -0.14f, -0.02f)) * size;
    }

    private static float Chevron(float x, float y) => Mathf.Min(Segment(x, y, -0.56f, -0.1f, 0f, 0.36f, 0.13f), Segment(x, y, 0.56f, -0.1f, 0f, 0.36f, 0.13f));

    private static float Element(ElementType element, float x, float y)
    {
        switch (element)
        {
            case ElementType.Lightning: return Zigzag(x, y, 0f, 0f, 0.95f);
            case ElementType.Wind: return Mathf.Min(Curl(x, y, -0.86f, 0.1f, 0.95f, 0.3f, 0.11f), Segment(x, y, -0.7f, -0.36f, 0.4f, -0.36f, 0.11f));
            case ElementType.Earth: return Mathf.Min(Mathf.Min(Circle(x, y, -0.4f, -0.3f, 0.34f), Circle(x, y, 0.38f, -0.22f, 0.4f)), Circle(x, y, 0f, 0.4f, 0.3f));
            case ElementType.Holy: return Mathf.Min(Circle(x, y, 0f, 0f, 0.4f), Flake(x, y, 0f, 0f, 0.86f, 0.09f));
            default: return Circle(x, y, 0f, 0f, 0.5f);
        }
    }

    // ------------------------------------------------------------------ drawing

    private static void Over(ref Color c, Color with, float distance)
    {
        float a = Mathf.Clamp01(0.5f - distance / Pixel) * with.a;
        if (a <= 0f)
            return;
        float all = a + c.a * (1f - a);
        c = new Color((with.r * a + c.r * c.a * (1f - a)) / all, (with.g * a + c.g * c.a * (1f - a)) / all, (with.b * a + c.b * c.a * (1f - a)) / all, all);
    }

    private static Color White(float distance, float pixel) => new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - distance / pixel));

    private static float Circle(float x, float y, float cx, float cy, float r) => Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r;

    private static float Box(float x, float y, float cx, float cy, float w, float h)
    {
        float dx = Mathf.Abs(x - cx) - w, dy = Mathf.Abs(y - cy) - h;
        float outX = Mathf.Max(dx, 0f), outY = Mathf.Max(dy, 0f);
        return Mathf.Sqrt(outX * outX + outY * outY) + Mathf.Min(Mathf.Max(dx, dy), 0f);
    }

    private static float Segment(float x, float y, float ax, float ay, float bx, float by, float thick)
    {
        float dx = bx - ax, dy = by - ay, t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / Mathf.Max(1e-6f, dx * dx + dy * dy));
        float ex = x - ax - dx * t, ey = y - ay - dy * t;
        return Mathf.Sqrt(ex * ex + ey * ey) - thick;
    }

    private static float Triangle(float x, float y, float ax, float ay, float bx, float by, float cx, float cy)
    {
        float Edge(float px, float py, float qx, float qy)
        {
            float dx = qx - px, dy = qy - py;
            return ((x - px) * dy - (y - py) * dx) / Mathf.Max(1e-6f, Mathf.Sqrt(dx * dx + dy * dy));
        }
        float turn = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        float d = Mathf.Max(Edge(ax, ay, bx, by), Mathf.Max(Edge(bx, by, cx, cy), Edge(cx, cy, ax, ay)));
        return turn >= 0f ? d : Mathf.Max(-Edge(ax, ay, bx, by), Mathf.Max(-Edge(bx, by, cx, cy), -Edge(cx, cy, ax, ay)));
    }

    private delegate Color Painter(float x, float y);

    private static Sprite Make(string name, int size, Painter paint)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.DontSave,
        };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Color c = paint((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
                if (c.a <= 0f)
                    c = new Color(1f, 1f, 1f, 0f);
                px[y * size + x] = c;
            }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        Sprite s = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        s.name = name;
        s.hideFlags = HideFlags.DontSave;
        return s;
    }
}
