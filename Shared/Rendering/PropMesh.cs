using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What a painted surface is like. Every finish is one material (<see cref="PropPaint"/>).</summary>
public enum PaintFinish
{
    /// <summary>Wood, stone, cloth, paper.</summary>
    Matte,
    /// <summary>Glazed pots, glass, wax, gems, ice, wet things.</summary>
    Glossy,
    /// <summary>Iron, gold, brass.</summary>
    Metal,
    /// <summary>Flames, embers, glowing crystals.</summary>
    Glow,
    /// <summary>
    /// What the walls of a building are made of: a piece that is built into one (a plinth, a half column) takes over its
    /// wall material. Anywhere else it is matte paint.
    /// </summary>
    Wall,
    /// <summary>The same for the building's trim: door frames, beams.</summary>
    Trim,
}

/// <summary>
/// A part of a <see cref="PropMesh"/>: all that was drawn between two moments (a mug on a table), so that it can be left out later (see
/// <see cref="PropMesh.Begin"/>). It is where its points and triangles are in the finished mesh.
/// </summary>
[Serializable]
public sealed class PropPiece
{
    /// <summary>Its points: from the first up to (not with) the last.</summary>
    public int from, to;
    /// <summary>The corners of its triangles, for each <see cref="PaintFinish"/>: from the first up to (not with) the last.</summary>
    public int[] first = new int[PropMesh.Finishes], end = new int[PropMesh.Finishes];
    /// <summary>The space it takes.</summary>
    public Bounds bounds;

    public bool IsEmpty => to <= from;
}

/// <summary>
/// Builds a low-poly model from code: boxes, turned shapes, balls, rocks, rods, cloths and leaves, every part in a colour of
/// its own. However many parts it has, the model is one mesh with one material per finish at most, because all colours come
/// from one shared texture (<see cref="PropPaint"/>) - so a furnished room costs a few draw calls instead of hundreds.
/// <para>Metres, +y is up, +z is the front. Faces are flat (rounded shapes too: that is the look). No Unity object is made
/// before <see cref="ToMesh"/>, so a model can be put together on any thread and looked at in tests.</para>
/// </summary>
public sealed class PropMesh
{
    /// <summary>How many finishes there are.</summary>
    public const int Finishes = 6;

    private readonly List<Vector3> points = new List<Vector3>(256);
    private readonly List<Vector3> normals = new List<Vector3>(256);
    private readonly List<Vector2> uvs = new List<Vector2>(256);
    private readonly List<int>[] triangles = { new List<int>(384), new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>() };
    private readonly Stack<Matrix4x4> outer = new Stack<Matrix4x4>();
    private Matrix4x4 at = Matrix4x4.identity;
    private Vector2 uv = PropPaint.UV(Color.white);
    private List<int> into;
    private Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;

    public PropMesh() => into = triangles[0];

    public int VertexCount => points.Count;
    public IReadOnlyList<Vector3> Points => points;
    public IReadOnlyList<Vector3> Normals => normals;
    public IReadOnlyList<Vector2> UVs => uvs;
    /// <summary>The triangles painted with a finish.</summary>
    public IReadOnlyList<int> Triangles(PaintFinish finish) => triangles[(int)finish];
    public bool IsEmpty => points.Count == 0;
    /// <summary>The space the model takes (empty: a point at the pivot).</summary>
    public Bounds Bounds => IsEmpty ? new Bounds() : new Bounds((min + max) * 0.5f, max - min);

    /// <summary>Empties the model (its memory is kept for the next one).</summary>
    public PropMesh Clear()
    {
        points.Clear();
        normals.Clear();
        uvs.Clear();
        foreach (List<int> list in triangles)
            list.Clear();
        outer.Clear();
        at = Matrix4x4.identity;
        min = Vector3.positiveInfinity;
        max = Vector3.negativeInfinity;
        return this;
    }

    // ------------------------------------------------------------------ colour and place

    /// <summary>The colour and finish of the parts that follow.</summary>
    public PropMesh Paint(Color color, PaintFinish finish = PaintFinish.Matte)
    {
        uv = PropPaint.UV(color);
        into = triangles[(int)finish];
        return this;
    }

    /// <summary>The parts that follow glow in this colour (strength 0-4, like the emission of a material).</summary>
    public PropMesh Shine(Color color, float strength = 2f)
    {
        uv = PropPaint.GlowUV(color, strength);
        into = triangles[(int)PaintFinish.Glow];
        return this;
    }

    /// <summary>The parts up to the matching <see cref="Pop"/> are placed from here.</summary>
    public PropMesh Push(Vector3 position, Vector3 euler = default, float scale = 1f)
    {
        outer.Push(at);
        at = at * Matrix4x4.TRS(position, Quaternion.Euler(euler), Vector3.one * scale);
        return this;
    }

    public PropMesh Pop()
    {
        if (outer.Count > 0)
            at = outer.Pop();
        return this;
    }

    // ------------------------------------------------------------------ faces

    private int Vertex(Vector3 p, Vector3 n)
    {
        p = at.MultiplyPoint3x4(p);
        min = Vector3.Min(min, p);
        max = Vector3.Max(max, p);
        points.Add(p);
        normals.Add(at.MultiplyVector(n).normalized);
        uvs.Add(uv);
        return points.Count - 1;
    }

    /// <summary>A triangle seen from the side it runs clockwise on.</summary>
    public PropMesh Triangle(Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 n = Vector3.Cross(b - a, c - a);
        if (n.sqrMagnitude < 1e-14f)
            return this;
        n.Normalize();
        into.Add(Vertex(a, n));
        into.Add(Vertex(b, n));
        into.Add(Vertex(c, n));
        return this;
    }

    /// <summary>A flat four-sided face, turned so that it is seen from <paramref name="outside"/> (a direction).</summary>
    public PropMesh Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outside)
    {
        Vector3 n = Vector3.Cross(c - a, d - b);
        if (n.sqrMagnitude < 1e-14f)
            return this;
        if (Vector3.Dot(n, outside) < 0f)
        {
            Vector3 t = b;
            b = d;
            d = t;
            n = -n;
        }
        n.Normalize();
        int i = Vertex(a, n);
        Vertex(b, n);
        Vertex(c, n);
        Vertex(d, n);
        into.Add(i); into.Add(i + 1); into.Add(i + 2);
        into.Add(i); into.Add(i + 2); into.Add(i + 3);
        return this;
    }

    /// <summary>A four-sided face seen from both sides (paper, cloth, leaves).</summary>
    public PropMesh Sheet(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        Vector3 n = Vector3.Cross(c - a, d - b);
        Quad(a, b, c, d, n);
        return Quad(a, b, c, d, -n);
    }

    /// <summary>A flat, convex face with any number of corners, seen from <paramref name="outside"/>.</summary>
    public PropMesh Polygon(IReadOnlyList<Vector3> corners, Vector3 outside)
    {
        int count = corners.Count;
        if (count < 3)
            return this;
        Vector3 n = Vector3.zero;
        for (int i = 0; i < count; i++)
            n += Vector3.Cross(corners[i], corners[(i + 1) % count]);
        if (n.sqrMagnitude < 1e-14f)
            return this;
        bool turned = Vector3.Dot(n, outside) < 0f;
        n = (turned ? -n : n).normalized;
        int first = points.Count;
        for (int i = 0; i < count; i++)
            Vertex(corners[turned ? count - 1 - i : i], n);
        for (int i = 2; i < count; i++)
        {
            into.Add(first);
            into.Add(first + i - 1);
            into.Add(first + i);
        }
        return this;
    }

    // ------------------------------------------------------------------ boxes

    /// <summary>A box around its middle. <paramref name="top"/> scales the upper side (x, z): below 1 it narrows upwards.</summary>
    public PropMesh Box(Vector3 center, Vector3 size, Vector3 euler = default, Vector2? top = null)
    {
        Vector2 t = top ?? Vector2.one;
        float x = size.x * 0.5f, y = size.y * 0.5f, z = size.z * 0.5f, tx = x * t.x, tz = z * t.y;
        Push(center, euler);
        Vector3 a = new Vector3(-x, -y, -z), b = new Vector3(x, -y, -z), c = new Vector3(x, -y, z), d = new Vector3(-x, -y, z);
        Vector3 e = new Vector3(-tx, y, -tz), f = new Vector3(tx, y, -tz), g = new Vector3(tx, y, tz), h = new Vector3(-tx, y, tz);
        Quad(a, b, c, d, Vector3.down);
        Quad(e, f, g, h, Vector3.up);
        Quad(a, b, f, e, Vector3.back);
        Quad(d, c, g, h, Vector3.forward);
        Quad(a, d, h, e, Vector3.left);
        Quad(b, c, g, f, Vector3.right);
        return Pop();
    }

    /// <summary>A box standing on <paramref name="foot"/>.</summary>
    public PropMesh Post(Vector3 foot, Vector3 size, Vector3 euler = default, Vector2? top = null)
    {
        Push(foot, euler);
        Box(new Vector3(0f, size.y * 0.5f, 0f), size, default, top);
        return Pop();
    }

    /// <summary>A box whose upper edges are cut off (cut stone, cushions, crates): <paramref name="bevel"/> metres.</summary>
    public PropMesh Block(Vector3 center, Vector3 size, float bevel, Vector3 euler = default)
    {
        bevel = Mathf.Min(bevel, Mathf.Min(size.x, Mathf.Min(size.y * 1.9f, size.z)) * 0.49f);
        if (bevel <= 0.0005f)
            return Box(center, size, euler);
        float x = size.x * 0.5f, y = size.y * 0.5f, z = size.z * 0.5f, m = y - bevel;
        Push(center, euler);
        Vector3 a = new Vector3(-x, -y, -z), b = new Vector3(x, -y, -z), c = new Vector3(x, -y, z), d = new Vector3(-x, -y, z);
        Vector3 e = new Vector3(-x, m, -z), f = new Vector3(x, m, -z), g = new Vector3(x, m, z), h = new Vector3(-x, m, z);
        float ix = x - bevel, iz = z - bevel;
        Vector3 i = new Vector3(-ix, y, -iz), j = new Vector3(ix, y, -iz), k = new Vector3(ix, y, iz), l = new Vector3(-ix, y, iz);
        Quad(a, b, c, d, Vector3.down);
        Quad(i, j, k, l, Vector3.up);
        Quad(a, b, f, e, Vector3.back);
        Quad(d, c, g, h, Vector3.forward);
        Quad(a, d, h, e, Vector3.left);
        Quad(b, c, g, f, Vector3.right);
        Quad(e, f, j, i, new Vector3(0f, 1f, -1f));
        Quad(h, g, k, l, new Vector3(0f, 1f, 1f));
        Quad(e, h, l, i, new Vector3(-1f, 1f, 0f));
        Quad(f, g, k, j, new Vector3(1f, 1f, 0f));
        return Pop();
    }

    /// <summary>A flat outline (x, y; its corners in order, convex) with a thickness along z, around z = 0.</summary>
    public PropMesh Plate(IReadOnlyList<Vector2> outline, float thickness)
    {
        int n = outline.Count;
        if (n < 3)
            return this;
        var front = new Vector3[n];
        var back = new Vector3[n];
        Vector2 middle = Vector2.zero;
        for (int i = 0; i < n; i++)
        {
            front[i] = new Vector3(outline[i].x, outline[i].y, thickness * 0.5f);
            back[i] = new Vector3(outline[i].x, outline[i].y, -thickness * 0.5f);
            middle += outline[i] / n;
        }
        Polygon(front, Vector3.forward);
        Polygon(back, Vector3.back);
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Vector2 edge = outline[j] - outline[i];
            var side = new Vector2(edge.y, -edge.x);
            if (Vector2.Dot(side, (outline[i] + outline[j]) * 0.5f - middle) < 0f)
                side = -side;
            Quad(back[i], back[j], front[j], front[i], side);
        }
        return this;
    }

    // ------------------------------------------------------------------ round things

    /// <summary>
    /// A shape turned around the y axis, from pairs of radius and height going up: <c>Turn(foot, 8, 0.3f, 0f, 0.35f, 0.5f)</c>
    /// is a cup. Its ends are closed where the radius is above 0.
    /// </summary>
    public PropMesh Turn(Vector3 foot, int sides, params float[] radiusAndHeight)
    {
        sides = Mathf.Max(3, sides);
        int rings = radiusAndHeight.Length / 2;
        if (rings < 2)
            return this;
        Push(foot);
        float turn = Mathf.PI / sides;
        for (int r = 0; r + 1 < rings; r++)
        {
            float r0 = radiusAndHeight[r * 2], y0 = radiusAndHeight[r * 2 + 1], r1 = radiusAndHeight[r * 2 + 2], y1 = radiusAndHeight[r * 2 + 3];
            // Out of a wall that goes up; a step inwards looks up, one outwards looks down (or into a hollow, going back down).
            for (int s = 0; s < sides; s++)
            {
                float a = s * Mathf.PI * 2f / sides + turn, b = (s + 1) * Mathf.PI * 2f / sides + turn, m = (a + b) * 0.5f;
                Vector3 p0 = OnRing(r0, y0, a), p1 = OnRing(r0, y0, b), p2 = OnRing(r1, y1, b), p3 = OnRing(r1, y1, a);
                var outside = new Vector3(Mathf.Sin(m) * (y1 - y0), r0 - r1, Mathf.Cos(m) * (y1 - y0));
                if (r0 < 0.0005f)
                    Turned(p0, p2, p3, outside);
                else if (r1 < 0.0005f)
                    Turned(p0, p1, p2, outside);
                else
                    Quad(p0, p1, p2, p3, outside);
            }
        }
        Disc(radiusAndHeight[0], radiusAndHeight[1], sides, turn, false);
        Disc(radiusAndHeight[rings * 2 - 2], radiusAndHeight[rings * 2 - 1], sides, turn, true);
        return Pop();
    }

    private static Vector3 OnRing(float radius, float height, float angle) => new Vector3(Mathf.Sin(angle) * radius, height, Mathf.Cos(angle) * radius);

    private void Turned(Vector3 a, Vector3 b, Vector3 c, Vector3 outside)
    {
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), outside) < 0f)
            Triangle(a, c, b);
        else
            Triangle(a, b, c);
    }

    private void Disc(float radius, float height, int sides, float turn, bool up)
    {
        if (radius < 0.0005f)
            return;
        var rim = new Vector3[sides];
        for (int s = 0; s < sides; s++)
            rim[s] = OnRing(radius, height, s * Mathf.PI * 2f / sides + turn);
        Polygon(rim, up ? Vector3.up : Vector3.down);
    }

    /// <summary>A straight rod between two points (a pole, a leg, a bone, a branch).</summary>
    public PropMesh Rod(Vector3 from, Vector3 to, float radius, float? endRadius = null, int sides = 6)
    {
        Vector3 along = to - from;
        float length = along.magnitude;
        if (length < 1e-5f)
            return this;
        outer.Push(at);
        at = at * Matrix4x4.TRS(from, Along(along / length), Vector3.one);
        Turn(Vector3.zero, sides, radius, 0f, endRadius ?? radius, length);
        return Pop();
    }

    /// <summary>Rods from point to point (a chain of them, thinner towards the end when <paramref name="endRadius"/> says so).</summary>
    public PropMesh Path(IReadOnlyList<Vector3> way, float radius, float? endRadius = null, int sides = 5)
    {
        float end = endRadius ?? radius;
        for (int i = 0; i + 1 < way.Count; i++)
            Rod(way[i], way[i + 1], Mathf.Lerp(radius, end, i / (float)(way.Count - 1)), Mathf.Lerp(radius, end, (i + 1) / (float)(way.Count - 1)), sides);
        return this;
    }

    /// <summary>The rotation that turns up (+y) into a direction.</summary>
    public static Quaternion Along(Vector3 direction)
    {
        direction.Normalize();
        if (direction.y > 0.99999f)
            return Quaternion.identity;
        if (direction.y < -0.99999f)
            return Quaternion.Euler(180f, 0f, 0f);
        float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg, pitch = Mathf.Acos(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
        return Quaternion.Euler(pitch, yaw, 0f);
    }

    /// <summary>
    /// A ball or an egg around its middle. <paramref name="from"/> and <paramref name="to"/> keep only a part of its height
    /// (-1 the bottom, 1 the top): 0 to 1 is a dome.
    /// </summary>
    public PropMesh Ball(Vector3 center, Vector3 radii, int sides = 8, int rings = 4, float from = -1f, float to = 1f)
    {
        float low = Mathf.Asin(Mathf.Clamp(from, -1f, 1f)), high = Mathf.Asin(Mathf.Clamp(to, -1f, 1f));
        rings = Mathf.Max(2, rings);
        var profile = new float[(rings + 1) * 2];
        for (int i = 0; i <= rings; i++)
        {
            float a = Mathf.Lerp(low, high, i / (float)rings);
            profile[i * 2] = Mathf.Cos(a) < 0.001f ? 0f : Mathf.Cos(a);
            profile[i * 2 + 1] = Mathf.Sin(a);
        }
        outer.Push(at);
        at = at * Matrix4x4.TRS(center, Quaternion.identity, radii);
        int first = points.Count;
        Turn(Vector3.zero, sides, profile);
        Pop();
        // The three radii may differ: the normals are taken from the faces as they are now.
        FlatNormals(first);
        return this;
    }

    private void FlatNormals(int first)
    {
        foreach (List<int> list in triangles)
        {
            for (int i = list.Count - 3; i >= 0; i -= 3)
            {
                int a = list[i], b = list[i + 1], c = list[i + 2];
                if (a < first || b < first || c < first)
                    break;
                Vector3 n = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                if (n.sqrMagnitude < 1e-16f)
                    continue;
                normals[a] = normals[b] = normals[c] = n.normalized;
            }
        }
    }

    /// <summary>A band around the y axis (a barrel's hoop, a ring, a rim), its lower edge at <paramref name="foot"/>.</summary>
    public PropMesh Hoop(Vector3 foot, float radius, float height, float thickness, int sides = 10)
    {
        Push(foot);
        float turn = Mathf.PI / sides, inner = Mathf.Max(0.001f, radius - thickness);
        for (int s = 0; s < sides; s++)
        {
            float a = s * Mathf.PI * 2f / sides + turn, b = (s + 1) * Mathf.PI * 2f / sides + turn, m = (a + b) * 0.5f;
            var outside = new Vector3(Mathf.Sin(m), 0f, Mathf.Cos(m));
            Quad(OnRing(radius, 0f, a), OnRing(radius, 0f, b), OnRing(radius, height, b), OnRing(radius, height, a), outside);
            Quad(OnRing(inner, 0f, a), OnRing(inner, 0f, b), OnRing(inner, height, b), OnRing(inner, height, a), -outside);
            Quad(OnRing(radius, height, a), OnRing(radius, height, b), OnRing(inner, height, b), OnRing(inner, height, a), Vector3.up);
            Quad(OnRing(radius, 0f, a), OnRing(radius, 0f, b), OnRing(inner, 0f, b), OnRing(inner, 0f, a), Vector3.down);
        }
        return Pop();
    }

    /// <summary>A stone: a many-sided lump that fills about the given size, a different one for every seed.</summary>
    public PropMesh Rock(Vector3 center, Vector3 size, int seed, Vector3 euler = default, float roughness = 0.28f)
    {
        var random = new System.Random(seed * 7919 + 17);
        const float g = 1.618034f;
        Vector3[] v =
        {
            new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0), new Vector3(0, -1, g), new Vector3(0, 1, g),
            new Vector3(0, -1, -g), new Vector3(0, 1, -g), new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1),
        };
        for (int i = 0; i < v.Length; i++)
        {
            float k = 1f - roughness * (float)random.NextDouble();
            v[i] = Vector3.Scale(v[i].normalized * k, size * 0.54f);
        }
        Push(center, euler);
        for (int i = 0; i < RockFaces.Length; i += 3)
        {
            Vector3 a = v[RockFaces[i]], b = v[RockFaces[i + 1]], c = v[RockFaces[i + 2]];
            Turned(a, b, c, a + b + c);
        }
        return Pop();
    }

    private static readonly int[] RockFaces =
    {
        0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
        3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
    };

    // ------------------------------------------------------------------ soft and growing things

    /// <summary>
    /// A cloth: <paramref name="point"/> gives the place of (across 0-1, down 0-1). Seen from both sides.
    /// </summary>
    public PropMesh Cloth(int across, int down, Func<float, float, Vector3> point)
    {
        for (int y = 0; y < down; y++)
            for (int x = 0; x < across; x++)
            {
                float x0 = x / (float)across, x1 = (x + 1) / (float)across, y0 = y / (float)down, y1 = (y + 1) / (float)down;
                Sheet(point(x0, y0), point(x1, y0), point(x1, y1), point(x0, y1));
            }
        return this;
    }

    /// <summary>A leaf or a blade of grass: from its root to its tip, bending down by <paramref name="droop"/> (metres).</summary>
    public PropMesh Leaf(Vector3 root, Vector3 tip, float width, float droop = 0f, int pieces = 3)
    {
        Vector3 along = tip - root;
        Vector3 side = Vector3.Cross(along, Vector3.up);
        if (side.sqrMagnitude < 1e-8f)
            side = Vector3.right;
        side = side.normalized * (width * 0.5f);
        pieces = Mathf.Max(2, pieces);
        Vector3 l = root, r = root;
        for (int i = 1; i <= pieces; i++)
        {
            float t = i / (float)pieces;
            float wide = i == pieces ? 0f : Mathf.Sin(Mathf.Pow(t, 0.7f) * Mathf.PI);
            Vector3 p = root + along * t + Vector3.up * (Mathf.Sin(t * Mathf.PI * 0.5f) * droop - droop * t * t * 1.6f);
            Vector3 l1 = p - side * wide, r1 = p + side * wide;
            if (i == 1)
            {
                Triangle(l, l1, r1);
                Triangle(l, r1, l1);
            }
            else if (i == pieces)
            {
                Triangle(l, p, r);
                Triangle(l, r, p);
            }
            else
                Sheet(l, l1, r1, r);
            l = l1;
            r = r1;
        }
        return this;
    }

    /// <summary>A flame standing on a point: a dark outer and a bright inner tongue.</summary>
    public PropMesh Flame(Vector3 foot, float height, Color color, float strength = 3.5f)
    {
        float w = height * 0.3f;
        Shine(color, strength * 0.75f);
        Turn(foot, 5, w * 0.35f, 0f, w, height * 0.28f, w * 0.62f, height * 0.6f, 0f, height);
        Shine(Color.Lerp(color, new Color(1f, 0.95f, 0.7f), 0.65f), strength);
        return Turn(foot + new Vector3(w * 0.32f, 0f, w * 0.42f), 5, w * 0.3f, 0f, w * 0.72f, height * 0.2f, 0f, height * 0.66f);
    }

    /// <summary>Adds another model at a place.</summary>
    public PropMesh Add(PropMesh other, Vector3 position, Vector3 euler = default, float scale = 1f)
    {
        if (other == null || other.IsEmpty)
            return this;
        Push(position, euler, scale);
        int first = points.Count;
        Vector2 was = uv;
        for (int i = 0; i < other.points.Count; i++)
        {
            uv = other.uvs[i];
            Vertex(other.points[i], other.normals[i]);
        }
        uv = was;
        for (int f = 0; f < Finishes; f++)
            foreach (int i in other.triangles[f])
                triangles[f].Add(first + i);
        return Pop();
    }

    // ------------------------------------------------------------------ parts of it

    /// <summary>What is drawn from now on, up to <see cref="End"/>, is a part of its own.</summary>
    public PropPiece Begin()
    {
        var piece = new PropPiece { from = points.Count, to = points.Count };
        for (int f = 0; f < Finishes; f++)
            piece.first[f] = piece.end[f] = triangles[f].Count;
        return piece;
    }

    /// <summary>The part ends here. False when nothing was drawn.</summary>
    public bool End(PropPiece piece)
    {
        piece.to = points.Count;
        for (int f = 0; f < Finishes; f++)
            piece.end[f] = triangles[f].Count;
        if (piece.IsEmpty)
            return false;
        Vector3 low = points[piece.from], high = low;
        for (int i = piece.from + 1; i < piece.to; i++)
        {
            low = Vector3.Min(low, points[i]);
            high = Vector3.Max(high, points[i]);
        }
        piece.bounds = new Bounds((low + high) * 0.5f, high - low);
        return true;
    }

    /// <summary>A part as a model of its own, at the place where it is in this one.</summary>
    public PropMesh Only(PropPiece piece)
    {
        var part = new PropMesh();
        if (piece == null || piece.IsEmpty)
            return part;
        for (int i = piece.from; i < piece.to; i++)
        {
            part.uv = uvs[i];
            part.Vertex(points[i], normals[i]);
        }
        for (int f = 0; f < Finishes; f++)
            for (int i = piece.first[f]; i < piece.end[f]; i++)
                part.triangles[f].Add(triangles[f][i] - piece.from);
        return part;
    }

    // ------------------------------------------------------------------ into Unity (main thread)

    /// <summary>The finishes this model uses, in the order of its sub-meshes.</summary>
    public List<PaintFinish> UsedFinishes()
    {
        var used = new List<PaintFinish>(Finishes);
        for (int f = 0; f < Finishes; f++)
            if (triangles[f].Count > 0)
                used.Add((PaintFinish)f);
        return used;
    }

    /// <summary>The model as a Unity mesh: one sub-mesh per used finish (materials: <see cref="PropPaint.For(PropMesh)"/>).</summary>
    public Mesh ToMesh(string name)
    {
        var mesh = new Mesh { name = name };
        Fill(mesh);
        return mesh;
    }

    /// <summary>Writes the model into a mesh that exists (what it held is replaced).</summary>
    public void Fill(Mesh mesh)
    {
        mesh.Clear();
        if (points.Count > 65000)
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        List<PaintFinish> used = UsedFinishes();
        mesh.subMeshCount = Mathf.Max(1, used.Count);
        for (int i = 0; i < used.Count; i++)
            mesh.SetTriangles(triangles[(int)used[i]], i, false);
        mesh.bounds = Bounds;
    }

    /// <summary>A scene object that shows the model (no collider).</summary>
    public GameObject ToObject(string name, Transform parent = null)
    {
        var go = new GameObject(name);
        if (parent != null)
            go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = ToMesh(name);
        go.AddComponent<MeshRenderer>().sharedMaterials = PropPaint.For(this);
        return go;
    }
}
