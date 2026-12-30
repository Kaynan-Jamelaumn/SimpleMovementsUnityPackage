using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Books as models made by code: standing on a shelf, lying in a pile, or on the ground, and their icons - in any colour, without
/// an asset for each of them.
/// </summary>
public static class BookModel
{
    /// <summary>The paper of old books.</summary>
    public static readonly Color Paper = new Color(0.9f, 0.84f, 0.69f);

    /// <summary>What one book on a shelf looks like (metres). A scroll: thickness = its diameter, height = its length.</summary>
    public struct Volume
    {
        public BookLook look;
        public Color cover, trim, paper;
        public float thickness, height, depth;
        /// <summary>Which of the few patterns the spine has.</summary>
        public int pattern;
    }

    // ------------------------------------------------------------------ on a shelf
    /// <summary>
    /// Adds a book that stands upright at the current place of <paramref name="m"/>: its foot in the middle, the spine to +z.
    /// <paramref name="whole"/> also draws the sides nobody sees in a row (for a book that is pulled out).
    /// </summary>
    public static void Standing(PropMesh m, in Volume v, bool whole = false)
    {
        if (v.look == BookLook.Scroll)
        {
            Scroll(m, v, whole);
            return;
        }
        float x = v.thickness * 0.5f, h = v.height, back = -v.depth * 0.5f, front = v.depth * 0.5f;
        float round = Mathf.Min(v.thickness * 0.22f, 0.012f), flat = x * 0.62f;
        m.Paint(v.cover);
        // The spine, rounded: three faces.
        m.Quad(new Vector3(-flat, 0f, front), new Vector3(flat, 0f, front), new Vector3(flat, h, front), new Vector3(-flat, h, front), Vector3.forward);
        m.Quad(new Vector3(-x, 0f, front - round), new Vector3(-flat, 0f, front), new Vector3(-flat, h, front), new Vector3(-x, h, front - round), new Vector3(-1f, 0f, 1f));
        m.Quad(new Vector3(flat, 0f, front), new Vector3(x, 0f, front - round), new Vector3(x, h, front - round), new Vector3(flat, h, front), new Vector3(1f, 0f, 1f));
        m.Quad(new Vector3(-x, 0f, back), new Vector3(-x, 0f, front - round), new Vector3(-x, h, front - round), new Vector3(-x, h, back), Vector3.left);
        m.Quad(new Vector3(x, 0f, back), new Vector3(x, 0f, front - round), new Vector3(x, h, front - round), new Vector3(x, h, back), Vector3.right);
        Ends(m, v, h, x, flat, front, round, back, Vector3.up);
        if (whole)
        {
            Ends(m, v, 0f, x, flat, front, round, back, Vector3.down);
            float cover = Mathf.Min(0.003f, x * 0.3f);
            m.Paint(v.cover);
            m.Quad(new Vector3(-x, 0f, back), new Vector3(-x + cover, 0f, back), new Vector3(-x + cover, h, back), new Vector3(-x, h, back), Vector3.back);
            m.Quad(new Vector3(x, 0f, back), new Vector3(x - cover, 0f, back), new Vector3(x - cover, h, back), new Vector3(x, h, back), Vector3.back);
            m.Paint(v.paper);
            m.Quad(new Vector3(-x + cover, 0f, back + 0.004f), new Vector3(x - cover, 0f, back + 0.004f), new Vector3(x - cover, h, back + 0.004f), new Vector3(-x + cover, h, back + 0.004f), Vector3.back);
        }
        Spine(m, v, flat * 0.96f, front + 0.0008f);
    }

    /// <summary>The upper or lower end: the cover's edge with the paper between.</summary>
    private static void Ends(PropMesh m, in Volume v, float y, float x, float flat, float front, float round, float back, Vector3 up)
    {
        m.Paint(v.cover);
        Corners[0] = new Vector3(-x, y, back);
        Corners[1] = new Vector3(-x, y, front - round);
        Corners[2] = new Vector3(-flat, y, front);
        Corners[3] = new Vector3(flat, y, front);
        Corners[4] = new Vector3(x, y, front - round);
        Corners[5] = new Vector3(x, y, back);
        m.Polygon(Corners, up);
        float edge = Mathf.Min(0.003f, x * 0.3f), over = up.y * 0.0006f;
        m.Paint(v.paper);
        m.Quad(new Vector3(-x + edge, y + over, back), new Vector3(-x + edge, y + over, front - round - 0.006f), new Vector3(x - edge, y + over, front - round - 0.006f),
            new Vector3(x - edge, y + over, back), up);
    }

    [System.ThreadStatic] private static Vector3[] corners;
    private static Vector3[] Corners => corners ?? (corners = new Vector3[6]);

    /// <summary>Lines and a label across the spine.</summary>
    private static void Spine(PropMesh m, in Volume v, float half, float z)
    {
        float h = v.height;
        switch (v.pattern % 5)
        {
            case 0: // two lines, a label
                Band(m, v.trim, half, z, h * 0.14f, h * 0.16f);
                Band(m, v.trim, half, z, h * 0.84f, h * 0.86f);
                Band(m, Dark(v.cover), half, z, h * 0.6f, h * 0.76f);
                break;
            case 1: // raised cords
                for (int i = 1; i <= 4; i++) Band(m, v.trim, half, z, h * (0.19f * i) - 0.002f, h * (0.19f * i) + 0.003f);
                break;
            case 2: // a light label
                Band(m, Color.Lerp(v.paper, v.trim, 0.25f), half * 0.9f, z, h * 0.66f, h * 0.8f);
                Band(m, v.trim, half, z, h * 0.08f, h * 0.095f);
                break;
            case 3: // metal at both ends
                Band(m, v.trim, half, z, 0f, h * 0.055f);
                Band(m, v.trim, half, z, h * 0.945f, h);
                break;
            default: // plain, one line
                Band(m, v.trim, half, z, h * 0.72f, h * 0.735f);
                break;
        }
    }

    private static Color Dark(Color c) => new Color(c.r * 0.5f, c.g * 0.5f, c.b * 0.5f, 1f);

    private static void Band(PropMesh m, Color color, float half, float z, float from, float to)
    {
        m.Paint(color);
        m.Quad(new Vector3(-half, from, z), new Vector3(half, from, z), new Vector3(half, to, z), new Vector3(-half, to, z), Vector3.forward);
    }

    /// <summary>A rolled sheet, its end to +z, resting on the foot.</summary>
    private static void Scroll(PropMesh m, in Volume v, bool whole)
    {
        float r = v.thickness * 0.5f, z = v.height * 0.5f;
        m.Push(new Vector3(0f, r, 0f), new Vector3(90f, 0f, 0f));
        m.Paint(v.paper);
        m.Turn(new Vector3(0f, -z, 0f), 7, r, 0f, r, v.height);
        m.Paint(Dark(v.paper));
        m.Turn(new Vector3(0f, z - 0.0005f, 0f), 7, r * 0.55f, 0f, r * 0.55f, 0.001f);
        if (v.pattern % 3 != 0 || whole)
        {
            m.Paint(v.cover);
            m.Turn(new Vector3(0f, z - v.height * 0.3f, 0f), 7, r * 1.05f, 0f, r * 1.05f, 0.012f);
        }
        m.Pop();
    }

    // ------------------------------------------------------------------ on the ground
    private static GameObject root;
    private static readonly Dictionary<string, GameObject> lying = new Dictionary<string, GameObject>();
    private static readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();
    private static readonly Dictionary<BookLook, Color32[]> parts = new Dictionary<BookLook, Color32[]>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        root = null;
        lying.Clear();
        icons.Clear();
        parts.Clear();
    }

    private static string KeyOf(BookLook look, Color cover, Color trim, Color paper) =>
        $"{(int)look}{(Color32)Rounded(cover)}{(Color32)Rounded(trim)}{(Color32)Rounded(paper)}";

    /// <summary>Nearly the same colour is the same model and the same icon (there are far fewer of them than books).</summary>
    private static Color Rounded(Color c) => new Color(Mathf.Round(c.r * 24f) / 24f, Mathf.Round(c.g * 24f) / 24f, Mathf.Round(c.b * 24f) / 24f, 1f);

    /// <summary>How big a book of a look is when it lies (across, thick, deep).</summary>
    public static Vector3 SizeOf(BookLook look)
    {
        switch (look)
        {
            case BookLook.ThinBook: return new Vector3(0.15f, 0.022f, 0.215f);
            case BookLook.BigBook: return new Vector3(0.225f, 0.075f, 0.31f);
            case BookLook.Scroll: return new Vector3(0.31f, 0.05f, 0.05f);
            default: return new Vector3(0.165f, 0.045f, 0.245f);
        }
    }

    /// <summary>
    /// The model of a book lying on the ground: it can be read there and taken along. A template (switched off): the item system
    /// makes copies of it.
    /// </summary>
    public static GameObject OnTheGround(BookLook look, Color cover, Color trim, Color paper)
    {
        string key = KeyOf(look, cover, trim, paper);
        if (lying.TryGetValue(key, out GameObject known) && known != null) return known;
        if (root == null)
        {
            root = new GameObject("[Book Models]") { hideFlags = HideFlags.DontSave };
            root.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(root);
        }
        var m = new PropMesh();
        Vector3 size = SizeOf(look);
        Lying(m, new Volume { look = look, cover = Rounded(cover), trim = Rounded(trim), paper = Rounded(paper), thickness = size.y, height = size.z, depth = size.x });
        GameObject go = m.ToObject("Book", root.transform);
        go.GetComponent<MeshFilter>().sharedMesh.hideFlags = HideFlags.DontSave;
        var box = go.AddComponent<BoxCollider>();
        box.center = m.Bounds.center;
        box.size = Vector3.Max(m.Bounds.size, new Vector3(0.05f, 0.04f, 0.05f));
        var pick = go.AddComponent<ItemPickable>();
        pick.quantity = 1;
        pick.spinInWorld = false;
        go.AddComponent<ReadableBook>(); // reads the item it belongs to
        lying[key] = go;
        return go;
    }

    /// <summary>A closed book on its back cover: x is its width (the spine at -x), z its height.</summary>
    public static void Lying(PropMesh m, in Volume v)
    {
        if (v.look == BookLook.Scroll)
        {
            Volume roll = v;
            roll.height = 0.31f;
            roll.thickness = 0.046f;
            m.Push(Vector3.zero, new Vector3(0f, 90f, 0f));
            Scroll(m, roll, true);
            m.Pop();
            return;
        }
        float w = v.depth, t = v.thickness, d = v.height, board = Mathf.Min(0.006f, t * 0.2f);
        m.Paint(v.cover);
        m.Block(new Vector3(0f, board * 0.5f, 0f), new Vector3(w, board, d), 0f);
        m.Block(new Vector3(0f, t - board * 0.5f, 0f), new Vector3(w, board, d), board * 0.4f);
        m.Box(new Vector3(-w * 0.5f + 0.004f, t * 0.5f, 0f), new Vector3(0.012f, t * 0.98f, d));
        m.Paint(v.paper);
        m.Box(new Vector3(0.002f, t * 0.5f, 0f), new Vector3(w - 0.016f, t - board * 2f, d - 0.012f));
        m.Paint(v.trim, PaintFinish.Metal);
        float y = t + 0.0004f, a = w * 0.5f - 0.014f, b = d * 0.5f - 0.014f;
        foreach (float s in Signs)
        {
            m.Box(new Vector3(0.006f, y, s * b), new Vector3(a * 1.88f, 0.001f, 0.003f));
            m.Box(new Vector3(0.006f + s * a * 0.94f, y, 0f), new Vector3(0.003f, 0.001f, b * 2f));
        }
        m.Box(new Vector3(0.006f, y, 0f), new Vector3(w * 0.22f, 0.0012f, w * 0.22f), new Vector3(0f, 45f, 0f));
        for (int i = 1; i <= 3; i++) m.Box(new Vector3(-w * 0.5f - 0.002f, t * 0.5f, d * (i * 0.25f - 0.5f)), new Vector3(0.003f, t * 0.9f, 0.006f));
    }

    private static readonly float[] Signs = { -1f, 1f };

    /// <summary>An open book lying on its back, to be read from +z: the pages rise from the fold and fall to the edges.</summary>
    public static void Open(PropMesh m, in Volume v)
    {
        float w = v.depth, h = v.height * 0.5f, t = Mathf.Max(0.012f, v.thickness * 0.42f);
        m.Paint(v.cover);
        foreach (float s in Signs)
            m.Box(new Vector3(s * (w * 0.5f + 0.002f), 0.003f, 0f), new Vector3(w + 0.012f, 0.005f, h * 2f + 0.012f));
        // How high the pages lie, from the fold to the edge.
        float[] across = { 0f, 0.1f, 0.3f, 0.65f, 1f }, high = { 0.45f, 0.95f, 1.1f, 0.92f, 0.55f };
        foreach (float s in Signs)
        {
            m.Paint(v.paper);
            for (int i = 0; i + 1 < across.Length; i++)
            {
                float x0 = s * across[i] * w, x1 = s * across[i + 1] * w, y0 = 0.005f + high[i] * t, y1 = 0.005f + high[i + 1] * t;
                m.Quad(new Vector3(x0, y0, -h), new Vector3(x1, y1, -h), new Vector3(x1, y1, h), new Vector3(x0, y0, h), Vector3.up);
                m.Quad(new Vector3(x0, 0.005f, h), new Vector3(x1, 0.005f, h), new Vector3(x1, y1, h), new Vector3(x0, y0, h), Vector3.forward);
                m.Quad(new Vector3(x0, 0.005f, -h), new Vector3(x1, 0.005f, -h), new Vector3(x1, y1, -h), new Vector3(x0, y0, -h), Vector3.back);
            }
            m.Quad(new Vector3(s * w, 0.005f, -h), new Vector3(s * w, 0.005f, h), new Vector3(s * w, 0.005f + high[4] * t, h), new Vector3(s * w, 0.005f + high[4] * t, -h), new Vector3(s, 0f, 0f));
            // The writing.
            m.Paint(Color.Lerp(v.paper, new Color(0.2f, 0.13f, 0.09f), 0.55f));
            for (int line = 0; line < 8; line++)
            {
                float z = Mathf.Lerp(-h * 0.76f, h * 0.76f, line / 7f), end = line == 7 ? 0.5f : line % 3 == 1 ? 0.86f : 0.92f;
                Strip(m, s, w, t, s > 0f ? 0.12f : 0.1f, 0.3f, 0.95f, 1.1f, z);
                Strip(m, s, w, t, 0.3f, Mathf.Min(0.65f, end), 1.1f, Mathf.Lerp(1.1f, 0.92f, (Mathf.Min(0.65f, end) - 0.3f) / 0.35f), z);
                if (end > 0.65f) Strip(m, s, w, t, 0.65f, end, 0.92f, Mathf.Lerp(0.92f, 0.55f, (end - 0.65f) / 0.35f), z);
            }
        }
        m.Paint(v.trim);
        m.Box(new Vector3(0.004f, 0.005f + 0.5f * t, h + 0.012f), new Vector3(0.008f, 0.002f, 0.05f), new Vector3(12f, 0f, 0f)); // a ribbon between the pages
    }

    private static void Strip(PropMesh m, float side, float w, float t, float from, float to, float y0, float y1, float z)
    {
        float over = 0.0062f, half = 0.0022f;
        m.Quad(new Vector3(side * from * w, over + y0 * t, z - half), new Vector3(side * to * w, over + y1 * t, z - half), new Vector3(side * to * w, over + y1 * t, z + half),
            new Vector3(side * from * w, over + y0 * t, z + half), Vector3.up);
    }

    // ------------------------------------------------------------------ icons
    /// <summary>The picture of a book in the bag, painted in its colours (null on a machine without a screen).</summary>
    public static Sprite Icon(BookLook look, Color cover, Color trim, Color paper)
    {
        string key = KeyOf(look, cover, trim, paper);
        if (icons.TryGetValue(key, out Sprite known) && known != null) return known;
        Color32[] from = Parts(look);
        if (from == null) return null;
        int side = Mathf.RoundToInt(Mathf.Sqrt(from.Length));
        cover = Rounded(cover);
        trim = Rounded(trim);
        var to = new Color32[from.Length];
        for (int i = 0; i < to.Length; i++)
        {
            Color32 p = from[i];
            // How bright each part is there: red = the cover, green = the lines, blue = the paper.
            Color c = cover * (p.r / 200f) + trim * (p.g / 200f) + paper * (p.b / 200f);
            to[i] = new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), p.a / 255f);
        }
        var picture = new Texture2D(side, side, TextureFormat.RGBA32, false) { name = "Book Icon", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        picture.SetPixels32(to);
        picture.Apply(false, true);
        Sprite icon = Sprite.Create(picture, new Rect(0f, 0f, side, side), new Vector2(0.5f, 0.5f), 100f);
        icon.name = picture.name;
        icon.hideFlags = HideFlags.DontSave;
        icons[key] = icon;
        return icon;
    }

    private static Color32[] Parts(BookLook look)
    {
        if (parts.TryGetValue(look, out Color32[] known)) return known;
        var picture = Resources.Load<Texture2D>("ReadableBooks/Icon Parts/" + look);
        Color32[] p = picture != null && picture.isReadable && picture.width == picture.height ? picture.GetPixels32() : null;
        parts[look] = p;
        return p;
    }
}
