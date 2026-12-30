using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The open book as it is drawn on the screen: covers, the two stacks of pages and the page that is being turned, bent like paper and seen
/// a little from the front. Only numbers (points, colours, triangles): <see cref="BookGraphic"/> shows them, <see cref="BookPageText"/> bends the
/// writing with the same pages.
/// <para>The book's own space: x to the right from the spine, y up the page, z out of the page to the reader. One unit is one unit of the canvas.</para>
/// </summary>
public sealed class BookShape
{
    /// <summary>The size of a page.</summary>
    public const float PageWidth = 548f, PageHeight = 768f;

    /// <summary>The faces something can be written on.</summary>
    public enum Face { Left, Right, Front, Back, Cover }

    /// <summary>How the book stands at this moment.</summary>
    public struct Pose
    {
        /// <summary>A single sheet (a letter, a note) instead of a book.</summary>
        public bool sheet;
        /// <summary>How far the cover is open: 0 closed, 1 open.</summary>
        public float open;
        /// <summary>A page is being turned: 1 to the next one, -1 back, 0 none.</summary>
        public int turning;
        /// <summary>How far that page has come, 0 to 1.</summary>
        public float turned;
        /// <summary>Pages in the book, and the share of them that lies on the left.</summary>
        public int pages;
        public float read;
        public Color cover, trim, paper;
        /// <summary>Which faces have a frame of thin lines (the title page).</summary>
        public bool frameLeft, frameRight, frameFront, frameBack;
        public Color ink;
    }

    /// <summary>Points, colours and triangles in the order they are painted.</summary>
    public sealed class Layer
    {
        public readonly List<Vector3> points = new List<Vector3>(2048);
        public readonly List<Color32> colors = new List<Color32>(2048);
        public readonly List<int> triangles = new List<int>(6144);

        public void Clear()
        {
            points.Clear();
            colors.Clear();
            triangles.Clear();
        }

        internal int Add(Vector2 p, Color c)
        {
            points.Add(new Vector3(p.x, p.y, 0f));
            colors.Add(ToColor32(c));
            return points.Count - 1;
        }

        internal void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
        {
            int i = Add(a, ca);
            Add(b, cb);
            Add(c, cc);
            Add(d, cd);
            triangles.Add(i);
            triangles.Add(i + 1);
            triangles.Add(i + 2);
            triangles.Add(i);
            triangles.Add(i + 2);
            triangles.Add(i + 3);
        }

        internal void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color) => Quad(a, b, c, d, color, color, color, color);
    }

    private const int Columns = 28;
    private const float Tilt = 19f * Mathf.Deg2Rad;
    private const float Eye = 2700f; // how far the reader's eye is from the page
    private const float Board = 9f; // how thick a cover is
    private const float Rim = 13f; // how far it stands out beyond the pages
    private const float Soft = 1.4f; // the edges fade out over this width: smooth without anti-aliasing

    private static readonly float CosTilt = Mathf.Cos(Tilt), SinTilt = Mathf.Sin(Tilt);
    private static readonly Vector3 Light = new Vector3(-0.36f, 0.34f, 0.87f);

    /// <summary>One page's course from the spine to its outer edge.</summary>
    private sealed class Curve
    {
        public readonly float[] x = new float[Columns + 1], z = new float[Columns + 1], shade = new float[Columns + 1];
        public readonly bool[] front = new bool[Columns]; // does this column show the side that faces the reader when the page lies on the right?

        public void At(float s, out float px, out float pz)
        {
            float f = Mathf.Clamp(s / PageWidth, 0f, 1f) * Columns;
            int i = Mathf.Min(Columns - 1, (int)f);
            f -= i;
            px = x[i] + (x[i + 1] - x[i]) * f;
            pz = z[i] + (z[i + 1] - z[i]) * f;
        }
    }

    private readonly Curve left = new Curve(), right = new Curve(), leaf = new Curve();
    private Pose pose;
    private float shift, gutter, hinge, coverAngle;
    private bool coverMoving, leafMoving;

    /// <summary>What lies still: shadow, covers, both stacks. Drawn first, the writing of the left and the right page over it.</summary>
    public readonly Layer Still = new Layer();
    /// <summary>What moves: the page that is being turned or the front cover. Drawn over them, with its own writing on top.</summary>
    public readonly Layer Moving = new Layer();

    /// <summary>Is there something in <see cref="Moving"/>?</summary>
    public bool Moves => coverMoving || leafMoving;

    // ------------------------------------------------------------------ building
    public void Build(in Pose p)
    {
        pose = p;
        Still.Clear();
        Moving.Clear();
        coverMoving = !p.sheet && p.open < 1f;
        leafMoving = !p.sheet && !coverMoving && p.turning != 0;
        if (p.sheet)
        {
            BuildSheet();
            return;
        }
        float all = Mathf.Clamp(16f + p.pages * 1.1f, 20f, 76f);
        float l = Mathf.Max(3f, all * Mathf.Clamp(p.read, 0f, 1f)), r = Mathf.Max(3f, all - l);
        if (coverMoving) { l = 3f; r = all; }
        gutter = Board + 0.3f * Mathf.Min(l, r) + 1f;
        float opened = Ease(p.open);
        shift = -PageWidth * 0.5f * (1f - opened);
        Rest(right, r, 1f);
        Rest(left, l, -1f);
        hinge = Mathf.Lerp(Board * 1.5f + all, Board * 0.5f, opened);
        coverAngle = Mathf.PI * opened;
        if (leafMoving) Turn(p.turning > 0 ? p.turned : 1f - p.turned, p.turning > 0);

        Shadow();
        BoardFace(1f);
        if (!coverMoving) BoardFace(-1f);
        else Spine(all);
        Stack(right, 1f, r);
        if (!coverMoving) Stack(left, -1f, l);
        Page(Still, right, 1f, p.frameRight, true);
        if (!coverMoving) Page(Still, left, -1f, p.frameLeft, true);
        if (leafMoving) Leaf();
        if (coverMoving) Cover();
    }

    /// <summary>A page lying on its stack: up out of the spine, then almost flat.</summary>
    private void Rest(Curve c, float stack, float side)
    {
        float top = Board + stack;
        for (int i = 0; i <= Columns; i++)
        {
            float s = PageWidth * i / Columns;
            c.x[i] = side * s;
            c.z[i] = Height(s, top);
        }
        for (int i = 0; i <= Columns; i++)
        {
            int a = Mathf.Max(0, i - 1), b = Mathf.Min(Columns, i + 1);
            float dx = Mathf.Abs(c.x[b] - c.x[a]), dz = c.z[b] - c.z[a];
            float s = PageWidth * i / Columns;
            c.shade[i] = Shade(new Vector3(-side * dz, 0f, dx)) * (1f - 0.42f * Mathf.Exp(-s / 20f));
        }
    }

    private float Height(float s, float top) =>
        gutter + (top - gutter) * (1f - Mathf.Exp(-s / 30f)) + 9f * Mathf.Sin(Mathf.PI * Mathf.Pow(Mathf.Clamp(s / PageWidth, 0f, 1f), 0.6f));

    /// <summary>
    /// The page on its way over, at <paramref name="t"/> (0 on the right, 1 on the left). It is pulled at its outer edge: that hurries ahead at
    /// first and lags behind a little when the page comes down.
    /// </summary>
    private void Turn(float t, bool forward)
    {
        // Turning back is the same movement seen in a mirror.
        float u = forward ? t : 1f - t;
        Curve from = forward ? right : left, to = forward ? left : right;
        float mid = u * u * (3f - 2f * u);
        float lead = 0.62f * Mathf.Sin(Mathf.PI * u) * (1f - 1.32f * u);
        float x = 0f, z = gutter + 0.5f, step = PageWidth / Columns;
        leaf.x[0] = 0f;
        leaf.z[0] = z;
        for (int i = 0; i < Columns; i++)
        {
            float s = (i + 0.5f) / Columns;
            float a = Mathf.Atan2(from.z[i + 1] - from.z[i], step), b = Mathf.PI - Mathf.Atan2(to.z[i + 1] - to.z[i], step);
            float q = Mathf.Clamp(mid + lead * (s - 0.3f), 0f, 1f);
            float angle = a + (b - a) * q;
            x += step * Mathf.Cos(angle);
            z += step * Mathf.Sin(angle);
            leaf.x[i + 1] = forward ? x : -x;
            leaf.z[i + 1] = z;
        }
        // Flat on the page at both ends of the way, without a jump.
        float settle = Mathf.Clamp((u - 0.86f) / 0.14f, 0f, 1f);
        settle = settle * settle * (3f - 2f * settle);
        for (int i = 0; i <= Columns && settle > 0f; i++)
        {
            leaf.x[i] = Mathf.Lerp(leaf.x[i], to.x[i], settle);
            leaf.z[i] = Mathf.Lerp(leaf.z[i], to.z[i], settle);
        }
        for (int i = 0; i <= Columns; i++)
        {
            int a = Mathf.Max(0, i - 1), b = Mathf.Min(Columns, i + 1);
            float dx = leaf.x[b] - leaf.x[a], dz = leaf.z[b] - leaf.z[a];
            var n = new Vector3(-dz, 0f, dx);
            if (n.z < 0f) n = -n; // the side that is seen
            leaf.shade[i] = Shade(n) * (1f - 0.42f * Mathf.Exp(-PageWidth * i / Columns / 20f));
        }
    }

    // ------------------------------------------------------------------ light and view
    private static float Shade(Vector3 n)
    {
        float m = Mathf.Sqrt(n.x * n.x + n.y * n.y + n.z * n.z);
        if (m < 1e-5f) return 1f;
        float d = (n.x * Light.x + n.y * Light.y + n.z * Light.z) / m / Light.z;
        return Mathf.Clamp(0.5f + 0.5f * d, 0.46f, 1.05f);
    }

    /// <summary>Where a point of the book is seen.</summary>
    private Vector2 See(float x, float y, float z)
    {
        x += shift;
        float up = y * CosTilt + z * SinTilt, near = z * CosTilt - y * SinTilt;
        float k = Eye / (Eye - near);
        return new Vector2(x * k, up * k);
    }

    private static Color Dim(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

    private static Color Fade(Color c, float a) => new Color(c.r, c.g, c.b, c.a * a);

    private static Color Mix(Color a, Color b, float t) => new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);

    internal static Color32 ToColor32(Color c)
    {
        byte B(float v) => (byte)(Mathf.Clamp(v, 0f, 1f) * 255f + 0.5f);
        return new Color32(B(c.r), B(c.g), B(c.b), B(c.a));
    }

    private static float Ease(float t)
    {
        t = Mathf.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // ------------------------------------------------------------------ pages
    /// <summary>How dark the page that is being turned makes the one below it, at <paramref name="s"/> from the spine.</summary>
    private float UnderLeaf(float s, float side)
    {
        if (!leafMoving) return 1f;
        float tip = leaf.x[Columns] * side, high = leaf.z[Columns] - gutter;
        float reach = 24f + Mathf.Max(0f, high) * (side > 0f ? 0.75f : 0.3f), d = s - Mathf.Max(0f, tip);
        if (d < 0f) d = 0f;
        float k = 1f - d / reach;
        return k <= 0f ? 1f : 1f - (side > 0f ? 0.34f : 0.26f) * k * k * Mathf.Clamp(high / 60f, 0f, 1f);
    }

    /// <summary>How the paper has aged: a little darker towards its edges.</summary>
    private Color Aged(float shade, float s, float v)
    {
        float e = Mathf.Min(PageWidth - s, PageHeight * 0.5f - Mathf.Abs(v));
        float k = 1f - 0.1f * Mathf.Exp(-Mathf.Max(0f, e) / 34f);
        Color c = pose.paper;
        return new Color(c.r * shade * (0.5f + 0.5f * k), c.g * shade * k, c.b * shade * k * k, 1f);
    }

    private static readonly float[] Rows = { -0.5f, -0.46f, -0.38f, 0f, 0.38f, 0.46f, 0.5f };

    private void Page(Layer to, Curve c, float side, bool framed, bool lies)
    {
        for (int i = 0; i < Columns; i++)
        {
            float s0 = PageWidth * i / Columns, s1 = PageWidth * (i + 1) / Columns;
            float k0 = c.shade[i], k1 = c.shade[i + 1];
            if (lies)
            {
                k0 *= UnderLeaf(s0, side);
                k1 *= UnderLeaf(s1, side);
            }
            for (int j = 0; j + 1 < Rows.Length; j++)
            {
                float v0 = Rows[j] * PageHeight, v1 = Rows[j + 1] * PageHeight;
                to.Quad(See(c.x[i], v0, c.z[i]), See(c.x[i + 1], v0, c.z[i + 1]), See(c.x[i + 1], v1, c.z[i + 1]), See(c.x[i], v1, c.z[i]),
                    Aged(k0, s0, v0), Aged(k1, s1, v0), Aged(k1, s1, v1), Aged(k0, s0, v1));
            }
        }
        Hem(to, c);
        if (framed) Frame(to, c, 0, Columns);
    }

    /// <summary>The soft edge round a page.</summary>
    private void Hem(Layer to, Curve c)
    {
        float h = PageHeight * 0.5f;
        for (int e = -1; e <= 1; e += 2)
            for (int i = 0; i < Columns; i++)
            {
                Vector2 a = See(c.x[i], e * h, c.z[i]), b = See(c.x[i + 1], e * h, c.z[i + 1]);
                Vector2 o = new Vector2(0f, e * Soft);
                Color ca = Aged(c.shade[i], PageWidth * i / Columns, h), cb = Aged(c.shade[i + 1], PageWidth * (i + 1) / Columns, h);
                to.Quad(a, b, b + o, a + o, ca, cb, Fade(cb, 0f), Fade(ca, 0f));
            }
        Vector2 p = See(c.x[Columns], -h, c.z[Columns]), q = See(c.x[Columns], h, c.z[Columns]);
        Vector2 back = See(c.x[Columns - 1], 0f, c.z[Columns - 1]);
        var out_ = new Vector2(p.x >= back.x ? Soft : -Soft, 0f);
        Color edge = Aged(c.shade[Columns], PageWidth, 0f);
        to.Quad(p, q, q + out_, p + out_, edge, edge, Fade(edge, 0f), Fade(edge, 0f));
    }

    /// <summary>Two thin lines round the page, with a small diamond in the middle of each side.</summary>
    private void Frame(Layer to, Curve c, int from, int until)
    {
        for (int k = 0; k < 2; k++)
        {
            float m = k == 0 ? 34f : 42f, w = k == 0 ? 2.4f : 1f;
            Color line = Fade(pose.ink, k == 0 ? 0.5f : 0.38f);
            float s0 = m + 6f, s1 = PageWidth - m, h = PageHeight * 0.5f - m;
            Along(to, c, s0, s1, -h, w, line, from, until);
            Along(to, c, s0, s1, h, w, line, from, until);
            Up(to, c, s0, -h, h, w, line, from, until);
            Up(to, c, s1, -h, h, w, line, from, until);
        }
        float mid = (40f + PageWidth - 34f) * 0.5f, y = PageHeight * 0.5f - 38f;
        Diamond(to, c, mid, y, 9f, from, until);
        Diamond(to, c, mid, -y, 9f, from, until);
        Diamond(to, c, 44f, 0f, 9f, from, until);
        Diamond(to, c, PageWidth - 38f, 0f, 9f, from, until);
    }

    private static bool Shown(float s, int from, int until)
    {
        int i = Mathf.Min(Columns - 1, (int)(Mathf.Clamp(s / PageWidth, 0f, 1f) * Columns));
        return i >= from && i < until;
    }

    private Vector2 On(Curve c, float s, float v)
    {
        c.At(s, out float x, out float z);
        return See(x, v, z);
    }

    private void Along(Layer to, Curve c, float s0, float s1, float v, float w, Color color, int from, int until)
    {
        const int n = 40;
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.Lerp(s0, s1, i / (float)n), b = Mathf.Lerp(s0, s1, (i + 1) / (float)n);
            if (Shown((a + b) * 0.5f, from, until))
                to.Quad(On(c, a, v - w * 0.5f), On(c, b, v - w * 0.5f), On(c, b, v + w * 0.5f), On(c, a, v + w * 0.5f), color);
        }
    }

    private void Up(Layer to, Curve c, float s, float v0, float v1, float w, Color color, int from, int until)
    {
        if (Shown(s, from, until))
            to.Quad(On(c, s - w * 0.5f, v0), On(c, s + w * 0.5f, v0), On(c, s + w * 0.5f, v1), On(c, s - w * 0.5f, v1), color);
    }

    private void Diamond(Layer to, Curve c, float s, float v, float r, int from, int until)
    {
        if (!Shown(s, from, until)) return;
        Color paper = Aged(1f, s, 0f), ink = Fade(pose.ink, 0.62f);
        to.Quad(On(c, s - r * 1.7f, v), On(c, s, v - r * 1.7f), On(c, s + r * 1.7f, v), On(c, s, v + r * 1.7f), paper);
        to.Quad(On(c, s - r, v), On(c, s, v - r), On(c, s + r, v), On(c, s, v + r), ink);
    }

    /// <summary>The page that is being turned: column by column, each with the side that faces the reader.</summary>
    private void Leaf()
    {
        for (int i = 0; i < Columns; i++)
        {
            Vector2 a = See(leaf.x[i], 0f, leaf.z[i]), b = See(leaf.x[i + 1], 0f, leaf.z[i + 1]);
            leaf.front[i] = b.x > a.x;
        }
        Page(Moving, leaf, 1f, false, false);
        // the frame of a title page, on the columns that show it (it is measured from the spine: the same from both sides)
        for (int i = 0; i < Columns;)
        {
            int j = i;
            while (j < Columns && leaf.front[j] == leaf.front[i]) j++;
            if (leaf.front[i] ? pose.frameFront : pose.frameBack) Frame(Moving, leaf, i, j);
            i = j;
        }
    }

    // ------------------------------------------------------------------ stacks and covers
    /// <summary>The edges of the pages below: at the foot of the page and along its outer side.</summary>
    private void Stack(Curve c, float side, float stack)
    {
        float h = PageHeight * 0.5f;
        int sheets = Mathf.Clamp((int)(stack / 3.4f), 1, 14);
        float fan = Mathf.Min(8f, stack * 0.24f);
        for (int k = 0; k < sheets; k++)
        {
            float t0 = k / (float)sheets, t1 = (k + 1) / (float)sheets;
            float tone = (k % 2 == 0 ? 0.86f : 0.76f) - 0.1f * (1f - t0);
            for (int i = 0; i < Columns; i++) // the foot
            {
                float za = Board + (c.z[i] - Board) * t0, zb = Board + (c.z[i + 1] - Board) * t0;
                float zc = Board + (c.z[i + 1] - Board) * t1, zd = Board + (c.z[i] - Board) * t1;
                float dark = 1f - 0.4f * Mathf.Exp(-PageWidth * i / Columns / 26f);
                Color q = Dim(pose.paper, tone * dark);
                Still.Quad(See(c.x[i], -h, za), See(c.x[i + 1], -h, zb), See(c.x[i + 1], -h, zc), See(c.x[i], -h, zd), q);
            }
            // the outer side, fanned a little
            float x0 = c.x[Columns] + side * fan * (1f - t0), x1 = c.x[Columns] + side * fan * (1f - t1);
            float z0 = Board + (c.z[Columns] - Board) * t0, z1 = Board + (c.z[Columns] - Board) * t1;
            Color o = Dim(pose.paper, tone * (side > 0f ? 0.94f : 1.02f));
            Still.Quad(See(x0, -h, z0), See(x1, -h, z1), See(x1, h, z1), See(x0, h, z0), o);
            Still.Quad(See(c.x[Columns], -h, z0), See(x0, -h, z0), See(x1, -h, z1), See(c.x[Columns], -h, z1), o);
        }
    }

    private static Vector2 Corner(float s0, float s1, float h, float r, int corner, int step, int steps)
    {
        // 0 outer foot, 1 outer head: only the outer corners of a cover are round
        float a = (corner == 0 ? -90f : 0f) + 90f * step / steps;
        float cx = s1 - r, cy = corner == 0 ? -h + r : h - r;
        a *= Mathf.Deg2Rad;
        return new Vector2(cx + r * Mathf.Cos(a), cy + r * Mathf.Sin(a));
    }

    private readonly List<Vector2> outline = new List<Vector2>(24);

    /// <summary>A cover's outline, seen from the front as if it lay on the right: (from the spine, up).</summary>
    private void CoverOutline(float s0, float s1, float h, float r)
    {
        outline.Clear();
        outline.Add(new Vector2(s0, -h));
        for (int c = 0; c < 2; c++)
            for (int i = 0; i <= 5; i++)
                outline.Add(Corner(s0, s1, h, r, c, i, 5));
        outline.Add(new Vector2(s0, h));
    }

    /// <summary>A cover lying on the table under its pages.</summary>
    private void BoardFace(float side)
    {
        float h = PageHeight * 0.5f + Rim;
        CoverOutline(0f, PageWidth + Rim, h, 14f);
        Color top = Dim(pose.cover, 0.86f), low = Dim(pose.cover, 0.6f);
        Flat(Still, p => See(side * p.x, p.y, Board), p => See(side * p.x, p.y, 0f), top, low);
    }

    /// <summary>A flat piece with its lower edge: <paramref name="at"/> places its face, <paramref name="under"/> the same points below it.</summary>
    private void Flat(Layer to, Func<Vector2, Vector2> at, Func<Vector2, Vector2> under, Color face, Color edge)
    {
        int n = outline.Count;
        var a = new Vector2[n];
        var b = new Vector2[n];
        Vector2 mid = Vector2.zero;
        for (int i = 0; i < n; i++)
        {
            a[i] = at(outline[i]);
            b[i] = under(outline[i]);
            mid += a[i] / n;
        }
        for (int i = 0; i < n; i++) // the edge below shows where it stands out
        {
            int j = (i + 1) % n;
            to.Quad(b[i], b[j], a[j], a[i], edge);
            Rim2(to, b[i], b[j], mid, edge);
        }
        int first = to.Add(mid, face);
        for (int i = 0; i < n; i++) to.Add(a[i], face);
        for (int i = 0; i < n; i++)
        {
            to.triangles.Add(first);
            to.triangles.Add(first + 1 + i);
            to.triangles.Add(first + 1 + (i + 1) % n);
        }
        for (int i = 0; i < n; i++) Rim2(to, a[i], a[(i + 1) % n], mid, face);
    }

    /// <summary>The soft outside of an edge.</summary>
    private static void Rim2(Layer to, Vector2 a, Vector2 b, Vector2 mid, Color c)
    {
        Vector2 d = b - a;
        float m = Mathf.Sqrt(d.x * d.x + d.y * d.y);
        if (m < 1e-3f) return;
        var n = new Vector2(d.y / m, -d.x / m);
        Vector2 o = (a + b) * 0.5f - mid;
        if (n.x * o.x + n.y * o.y < 0f) n = -n;
        n *= Soft;
        to.Quad(a, b, b + n, a + n, c, c, Fade(c, 0f), Fade(c, 0f));
    }

    /// <summary>The back of the closed book.</summary>
    private void Spine(float all)
    {
        float h = PageHeight * 0.5f + Rim;
        const int n = 6;
        float high = all + Board * 2f;
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.PI * i / n, b = Mathf.PI * (i + 1) / n;
            float za = high * 0.5f - high * 0.5f * Mathf.Cos(a), zb = high * 0.5f - high * 0.5f * Mathf.Cos(b);
            float xa = -9f * Mathf.Sin(a), xb = -9f * Mathf.Sin(b);
            za = Mathf.Min(za, Mathf.Max(Board, hinge));
            zb = Mathf.Min(zb, Mathf.Max(Board, hinge));
            Color ca = Dim(pose.cover, 0.5f + 0.4f * i / n), cb = Dim(pose.cover, 0.5f + 0.4f * (i + 1) / n);
            Still.Quad(See(xa, -h, za), See(xb, -h, zb), See(xb, h, zb), See(xa, h, za), ca, cb, cb, ca);
            Still.Quad(See(xa, -h, za), See(xb, -h, zb), See(0f, -h, zb), See(0f, -h, za), Dim(ca, 0.8f));
        }
    }

    private Vector3 CoverPoint(float s, float v, float off)
    {
        float c = Mathf.Cos(coverAngle), n = Mathf.Sin(coverAngle);
        return new Vector3(s * c - off * n, v, hinge + s * n + off * c);
    }

    private Vector2 SeeCover(float s, float v, float off)
    {
        Vector3 p = CoverPoint(s, v, off);
        return See(p.x, p.y, p.z);
    }

    /// <summary>Is the outside of the front cover seen (true) or its inside?</summary>
    private bool CoverOutside => SeeCover(PageWidth, 0f, 0f).x > SeeCover(0f, 0f, 0f).x;

    /// <summary>The front cover: leather with a golden frame outside, a page glued to it inside.</summary>
    private void Cover()
    {
        float h = PageHeight * 0.5f + Rim, w = PageWidth + Rim;
        bool outside = CoverOutside;
        float off = outside ? Board * 0.5f : -Board * 0.5f;
        var n = new Vector3(-Mathf.Sin(coverAngle), 0f, Mathf.Cos(coverAngle));
        float k = Shade(outside ? n : -n);
        CoverOutline(0f, w, h, 14f);
        Flat(Moving, p => SeeCover(p.x, p.y, off), p => SeeCover(p.x, p.y, -off), Dim(pose.cover, k), Dim(pose.cover, 0.6f * k));
        if (outside)
        {
            Color light = Dim(Mix(pose.cover, Color.white, 0.16f), k), dark = Dim(pose.cover, 0.66f * k), gold = Dim(pose.trim, k);
            Bar(0f, 20f, -h, h, off, Dim(pose.cover, 0.82f * k)); // the joint beside the spine
            Bar(20f, 23f, -h, h, off, dark);
            Bar(23f, 25f, -h, h, off, light);
            Ring(48f, w - 26f, h - 26f, 3.6f, off, gold);
            Ring(58f, w - 36f, h - 36f, 1.4f, off, gold);
            for (int i = 0; i < 4; i++) // the corners
            {
                float cs = i % 2 == 0 ? 53f : w - 31f, cv = i < 2 ? -(h - 31f) : h - 31f;
                Quad4(cs, cv, 15f, off, Dim(pose.cover, k));
                Quad4(cs, cv, 11f, off, gold);
                Quad4(cs, cv, 5f, off, dark);
            }
            float m = (48f + w - 26f) * 0.5f;
            Quad4(m, -96f, 13f, off, gold);
            Quad4(m, -96f, 6f, off, dark);
            Bar(m - 118f, m - 24f, -97f, -95f, off, gold);
            Bar(m + 24f, m + 118f, -97f, -95f, off, gold);
        }
        else
        {
            float ph = PageHeight * 0.5f; // the first page, on the inside
            Color a = Aged(k, PageWidth * 0.5f, 0f), b = Aged(k, PageWidth, ph);
            Moving.Quad(SeeCover(0f, -ph, off * 1.6f), SeeCover(PageWidth, -ph, off * 1.6f), SeeCover(PageWidth, ph, off * 1.6f), SeeCover(0f, ph, off * 1.6f), Dim(a, 0.86f), b, b, Dim(a, 0.86f));
            if (pose.frameLeft) CoverFrame(off * 1.6f, k);
        }
    }

    private void CoverFrame(float off, float k)
    {
        for (int i = 0; i < 2; i++)
        {
            float m = i == 0 ? 34f : 42f;
            Ring(m + 6f, PageWidth - m, PageHeight * 0.5f - m, i == 0 ? 2.4f : 1f, off, Fade(Dim(pose.ink, k), i == 0 ? 0.5f : 0.38f));
        }
    }

    private void Bar(float s0, float s1, float v0, float v1, float off, Color c) =>
        Moving.Quad(SeeCover(s0, v0, off), SeeCover(s1, v0, off), SeeCover(s1, v1, off), SeeCover(s0, v1, off), c);

    private void Ring(float s0, float s1, float h, float w, float off, Color c)
    {
        Bar(s0, s1, -h, -h + w, off, c);
        Bar(s0, s1, h - w, h, off, c);
        Bar(s0, s0 + w, -h + w, h - w, off, c);
        Bar(s1 - w, s1, -h + w, h - w, off, c);
    }

    private void Quad4(float s, float v, float r, float off, Color c) =>
        Moving.Quad(SeeCover(s - r, v, off), SeeCover(s, v - r, off), SeeCover(s + r, v, off), SeeCover(s, v + r, off), c);

    /// <summary>The shadow the book throws on what is behind it.</summary>
    private void Shadow()
    {
        float h = PageHeight * 0.5f + Rim, w = PageWidth + Rim;
        float l = coverMoving ? Mathf.Lerp(-10f, -w, Mathf.Clamp((pose.open - 0.5f) * 2f, 0f, 1f)) : -w;
        Halo(See(l, -h, 0f), See(w, -h, 0f), See(w, h, 0f), See(l, h, 0f), 74f, 0.5f);
    }

    private void Halo(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float wide, float dark)
    {
        var drop = new Vector2(6f, -16f);
        Vector2[] p = { a + drop, b + drop, c + drop, d + drop };
        Color k = new Color(0f, 0f, 0f, dark), none = new Color(0f, 0f, 0f, 0f);
        Still.Quad(p[0], p[1], p[2], p[3], k);
        const int rings = 4, arc = 6;
        for (int r = 0; r < rings; r++) // softer and softer outwards
        {
            float r0 = wide * r / rings, r1 = wide * (r + 1) / rings;
            float q0 = 1f - r / (float)rings, q1 = 1f - (r + 1) / (float)rings;
            Color c0 = Mix(none, k, q0 * q0), c1 = Mix(none, k, q1 * q1);
            for (int i = 0; i < 4; i++)
            {
                float start = 180f + 90f * i;
                for (int j = 0; j < arc; j++)
                {
                    float a0 = (start + 90f * j / arc) * Mathf.Deg2Rad, a1 = (start + 90f * (j + 1) / arc) * Mathf.Deg2Rad;
                    var d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0));
                    var d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
                    Still.Quad(p[i] + d0 * r0, p[i] + d0 * r1, p[i] + d1 * r1, p[i] + d1 * r0, c0, c1, c1, c0);
                }
                float e = (start + 90f) * Mathf.Deg2Rad;
                var o = new Vector2(Mathf.Cos(e), Mathf.Sin(e));
                Vector2 s = p[i], t = p[(i + 1) % 4];
                Still.Quad(s + o * r0, s + o * r1, t + o * r1, t + o * r0, c0, c1, c1, c0);
            }
        }
    }

    /// <summary>A letter: one sheet, bent a little along the folds it was sent with.</summary>
    private void BuildSheet()
    {
        shift = -PageWidth * 0.5f;
        gutter = 0f;
        for (int i = 0; i <= Columns; i++)
        {
            float s = i / (float)Columns;
            right.x[i] = PageWidth * s;
            right.z[i] = 26f * Mathf.Pow(Mathf.Abs(s - 0.5f) * 2f, 2f);
        }
        for (int i = 0; i <= Columns; i++)
        {
            int a = Mathf.Max(0, i - 1), b = Mathf.Min(Columns, i + 1);
            right.shade[i] = Shade(new Vector3(-(right.z[b] - right.z[a]), 0f, right.x[b] - right.x[a]));
        }
        float h = PageHeight * 0.5f;
        Halo(See(4f, -h, 0f), See(PageWidth - 4f, -h, 0f), See(PageWidth - 4f, h, 0f), See(4f, h, 0f), 46f, 0.42f);
        Page(Still, right, 1f, false, false);
        Vector2 p = See(right.x[0], -h, right.z[0]), q = See(right.x[0], h, right.z[0]);
        var o = new Vector2(-Soft, 0f);
        Color edge = Aged(right.shade[0], PageWidth, 0f);
        Still.Quad(p, q, q + o, p + o, edge, edge, Fade(edge, 0f), Fade(edge, 0f));
        for (int f = -1; f <= 1; f += 2) // the folds
        {
            float v = f * PageHeight / 6f;
            Along(Still, right, 0f, PageWidth, v, 5f, Fade(Dim(pose.paper, 0.6f), 0.16f), 0, Columns);
            Along(Still, right, 0f, PageWidth, v + 3f, 3f, new Color(1f, 1f, 1f, 0.16f), 0, Columns);
        }
    }

    // ------------------------------------------------------------------ for the writing
    /// <summary>
    /// Where a point of a page's writing is seen: <paramref name="u"/> from the page's left edge as one reads it, <paramref name="v"/> up from its
    /// middle. False where that part of the page is turned away from the reader.
    /// </summary>
    public bool Place(Face face, float u, float v, out Vector2 at)
    {
        switch (face)
        {
            case Face.Left:
                left.At(PageWidth - u, out float lx, out float lz);
                at = See(lx, v, lz);
                return true;
            case Face.Right:
                right.At(u, out float rx, out float rz);
                at = See(rx, v, rz);
                return true;
            case Face.Cover:
                at = SeeCover(u, v, Board * 0.5f);
                return CoverOutside;
            default:
                bool back = face == Face.Back;
                float s = back ? PageWidth - u : u;
                if (coverMoving) // the first page, glued to the inside of the cover
                {
                    at = SeeCover(s, v, -Board * 0.8f);
                    return back && !CoverOutside;
                }
                leaf.At(s, out float x, out float z);
                at = See(x, v, z);
                int i = Mathf.Min(Columns - 1, (int)(Mathf.Clamp(s / PageWidth, 0f, 1f) * Columns));
                return leaf.front[i] != back;
        }
    }

    /// <summary>The whole open book's half width on the screen, for the frame round it.</summary>
    public static float HalfWidth => PageWidth + Rim;
}
