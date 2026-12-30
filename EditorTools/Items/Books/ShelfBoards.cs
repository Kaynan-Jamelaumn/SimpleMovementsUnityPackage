#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralDungeon.EditorTools;
using UnityEngine;

/// <summary>
/// Finds the boards of a shelf in its model, so that nobody has to measure them: level surfaces with room for books above them, how
/// wide, deep and high each is between the uprights, and to which side the shelf is open. It also sees when books stand there
/// already, and finds the slanted top of a lectern.
/// </summary>
public static class ShelfBoards
{
    /// <summary>The least room a row of books needs (metres).</summary>
    private const float LeastWidth = 0.15f, LeastDepth = 0.09f, LeastHeight = 0.15f;
    /// <summary>Nobody reaches higher.</summary>
    private const float Reach = 2.7f;

    /// <summary>What was found in a model.</summary>
    public sealed class Found
    {
        /// <summary>From the lowest to the highest; its books look to the side where the shelf is open.</summary>
        public readonly List<BookBoard> Boards = new List<BookBoard>();
        /// <summary>The model's own top, which has nothing above it (null = there is none, or it is one of the boards).</summary>
        public BookBoard Top;
        /// <summary>How much of the boards has something on it already (0-1): the model shows its own books.</summary>
        public float Filled;
        /// <summary>The model already has books on most of its boards.</summary>
        public bool HasBooks => Filled > 0.35f;
    }

    // ------------------------------------------------------------------ the model

    /// <summary>
    /// The corners of all triangles of a model, three for each, in the space of <paramref name="shelf"/>. Parts that are books by their
    /// name are left out and put into <paramref name="books"/>; what a <see cref="BookShelf"/> draws itself does not count.
    /// <paramref name="model"/>: what the shelf is a part of, when the model is not below it.
    /// </summary>
    public static List<Vector3> Corners(Transform shelf, List<Transform> books = null, Transform model = null)
    {
        var all = new List<Vector3>();
        if (model == null)
            model = shelf;
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            Mesh mesh = r is SkinnedMeshRenderer skin ? skin.sharedMesh : r is MeshRenderer && r.TryGetComponent(out MeshFilter f) ? f.sharedMesh : null;
            if (mesh == null || !r.enabled || (r.gameObject.hideFlags & HideFlags.DontSave) != 0 || !IsOn(r.transform, model))
                continue;
            if (r.transform != model && IsBooks(r.name))
            {
                books?.Add(r.transform);
                continue;
            }
            Matrix4x4 at = Matrix4x4.identity;
            for (Transform t = r.transform; t != model && t != null; t = t.parent)
                at = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * at;
            if (model != shelf)
                at = shelf.worldToLocalMatrix * model.localToWorldMatrix * at;
            int from = all.Count;
            PropGuess.Collect(mesh, at, all);
            if (at.determinant < 0f) // mirrored: its triangles are wound the other way round
                for (int i = from; i + 2 < all.Count; i += 3)
                    (all[i], all[i + 1]) = (all[i + 1], all[i]);
        }
        return all;
    }

    private static bool IsOn(Transform t, Transform shelf)
    {
        for (; t != shelf && t != null; t = t.parent)
            if (!t.gameObject.activeSelf)
                return false;
        return true;
    }

    /// <summary>Is a part of a model its books ("Books_03"), and not the shelf ("Bookshelf", "Bookcase")?</summary>
    public static bool IsBooks(string name)
    {
        string s = name.ToLowerInvariant();
        int at = s.IndexOf("book", StringComparison.Ordinal);
        if (at < 0)
            return s.StartsWith("tome", StringComparison.Ordinal) || s.StartsWith("scroll", StringComparison.Ordinal) && !s.StartsWith("scrollrack", StringComparison.Ordinal);
        string rest = s.Substring(at + 4).TrimStart('s', '_', ' ', '-', '.');
        return !new[] { "shel", "helf", "helv", "case", "rack", "stand", "end", "board", "frame", "press", "wall" }.Any(w => rest.StartsWith(w, StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ rows of books

    /// <summary>The boards in a model (see <see cref="Corners"/>).</summary>
    public static Found In(IReadOnlyList<Vector3> corners)
    {
        var found = new Found();
        if (corners.Count < 3)
            return found;
        var grid = new Columns(corners);
        var boards = new List<Place>();
        var tops = new List<Place>();
        float filled = 0f, area = 0f;
        List<Region> surfaces = grid.Regions(0.95f);
        foreach (Region r in surfaces.Where(s => s.Up && s.Height < grid.Bottom + Reach && s.Cells.Count * grid.Cell * grid.Cell > LeastWidth * LeastDepth))
        {
            float above = grid.Ceiling(r, surfaces);
            if (above - r.Height < LeastHeight)
                continue;
            bool open = float.IsPositiveInfinity(above);
            // What stands on it: something begins much lower than the next board.
            float room = open ? 0.34f : above - r.Height;
            int things = r.Cells.Count(c => grid.Free(c.Key, c.Value, above) < room * 0.6f);
            float share = things / (float)r.Cells.Count;
            bool full = !open && share > 0.35f;
            float least = full ? 0f : Mathf.Max(LeastHeight, Mathf.Min(room, 0.4f) * 0.7f);
            foreach (RectInt rect in grid.Rectangles(r.Cells.Where(c => full || grid.Free(c.Key, c.Value, above) >= least).Select(c => c.Key), LeastWidth, LeastDepth))
            {
                // (The top of a stone is no board; one that sags a little is.)
                if (grid.Unevenness(r, rect) > 0.01f + 0.02f * grid.Cell * (rect.width + rect.height))
                    continue;
                var place = new Place { Rect = rect, Height = grid.HeightOf(r, rect), Ceiling = above, Room = full ? room : Mathf.Min(room, grid.RoomOver(r, rect, above)) };
                (open ? tops : boards).Add(place);
                if (open)
                    continue;
                float size = rect.width * rect.height;
                area += size;
                filled += size * share;
            }
        }
        boards.RemoveAll(b => boards.Exists(b.StandsOn));
        // A ground the model stands on is none of its boards.
        if (boards.Count > 1)
            boards.RemoveAll(b => b.Height < grid.Bottom + 0.015f && b.Rect.width * b.Rect.height > boards.Where(o => o != b).Max(o => o.Rect.width * o.Rect.height) * 1.5f);
        if (boards.Select(b => Mathf.RoundToInt(b.Height * 20f)).Distinct().Count() <= 1)
        {
            // A table, one or two boards on a wall: the upper one has nothing above it and holds books all the same.
            boards.AddRange(tops.OrderByDescending(t => t.Rect.width * t.Rect.height).Take(1));
            tops.Clear();
        }
        int front = grid.Front(boards, out bool both);
        foreach (Place b in boards.OrderBy(b => b.Height).ThenBy(b => b.Rect.x))
            Add(found.Boards, grid, b, front, both);
        Place top = tops.OrderByDescending(t => t.Rect.width * t.Rect.height).FirstOrDefault();
        if (top != null)
        {
            var one = new List<BookBoard>();
            Add(one, grid, top, front, false);
            found.Top = one.FirstOrDefault();
        }
        found.Filled = area > 0f ? filled / area : 0f;
        return found;
    }

    /// <summary>One board, or two back to back when the shelf is open to both sides and deep enough.</summary>
    private static void Add(List<BookBoard> to, Columns grid, Place p, int side, bool both)
    {
        Vector2 min = grid.At(p.Rect.xMin, p.Rect.yMin), max = grid.At(p.Rect.xMax, p.Rect.yMax), middle = (min + max) * 0.5f, size = max - min;
        bool along = side % 2 == 0; // it looks along Z
        float width = along ? size.x : size.y, depth = along ? size.y : size.x;
        if (width < LeastWidth || depth < LeastDepth)
            return;
        float height = Round(Mathf.Min(p.Room, 0.6f));
        if (both && depth >= 0.36f)
        {
            Vector2 out1 = along ? new Vector2(0f, depth * 0.25f) : new Vector2(depth * 0.25f, 0f);
            to.Add(new BookBoard(new Vector3(middle.x + out1.x, p.Height, middle.y + out1.y), Round(width), Round(depth * 0.5f), height, along ? 0f : 90f));
            to.Add(new BookBoard(new Vector3(middle.x - out1.x, p.Height, middle.y - out1.y), Round(width), Round(depth * 0.5f), height, along ? 180f : 270f));
            return;
        }
        to.Add(new BookBoard(new Vector3(Fine(middle.x), Fine(p.Height), Fine(middle.y)), Round(width), Round(depth), height, side * 90f));
    }

    private static float Round(float v) => Mathf.Floor(v * 100f + 0.01f) / 100f;
    private static float Fine(float v) => Mathf.Round(v * 1000f) / 1000f;

    // ------------------------------------------------------------------ one open book

    /// <summary>Where one open book lies: the slanted top of a lectern, or else the widest top of a table. Null when there is no such place.</summary>
    public static BookBoard ForOneOpen(IReadOnlyList<Vector3> corners)
    {
        if (corners.Count < 3)
            return null;
        var grid = new Columns(corners);
        BookBoard best = null;
        float most = 0f;
        foreach (Region r in grid.Regions(0.3f))
        {
            if (!r.Up)
                continue;
            Vector3 up = r.Normal;
            float tilt = Mathf.Acos(Mathf.Clamp(up.y, -1f, 1f)) * Mathf.Rad2Deg;
            if (tilt < 4f)
                tilt = 0f;
            float yaw = tilt > 0f ? Mathf.Atan2(up.x, up.z) * Mathf.Rad2Deg : 0f;
            Quaternion turn = Quaternion.Euler(tilt, yaw, 0f), back = Quaternion.Inverse(turn);
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            int free = 0;
            foreach (KeyValuePair<int, float> c in r.Cells)
            {
                Vector2 at = grid.Middle(c.Key);
                Vector3 p = back * new Vector3(at.x, c.Value, at.y);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                if (grid.Free(c.Key, c.Value) > 0.2f)
                    free++;
            }
            float width = max.x - min.x + grid.Cell, depth = max.z - min.z + grid.Cell, high = r.Height - grid.Bottom;
            if (width < 0.2f || depth < 0.14f || max.y - min.y > 0.05f || free < r.Cells.Count * 0.6f)
                continue;
            // A slanted top is made to be read from (a pulpit's is above a man's height); a level one is as high as a table.
            float worth = Mathf.Min(width, 0.7f) * Mathf.Min(depth, 0.5f) *
                          (tilt > 8f ? (high > 0.55f && high < 2.4f ? 4f : 0.5f) : high > 0.5f && high < 1.12f ? 1f : high < 1.6f ? 0.3f : 0.05f);
            if (worth <= most)
                continue;
            most = worth;
            Vector3 middle = turn * ((min + max) * 0.5f);
            best = new BookBoard(new Vector3(Fine(middle.x), Fine(middle.y), Fine(middle.z)), Round(width), Round(depth), 0.3f, Mathf.Round(yaw), Mathf.Round(tilt));
        }
        return best;
    }

    // ------------------------------------------------------------------ measuring

    private sealed class Place
    {
        public RectInt Rect;
        /// <summary>How high it is, where the next board begins, and how much of that is free.</summary>
        public float Height, Ceiling, Room;

        /// <summary>Is it the top of something that stands on <paramref name="board"/>: a pile of books, a box?</summary>
        public bool StandsOn(Place board) => board != this && Height > board.Height + 0.02f && Height < board.Ceiling - 0.02f && !float.IsPositiveInfinity(board.Ceiling) &&
            Rect.xMin >= board.Rect.xMin - 1 && Rect.xMax <= board.Rect.xMax + 1 && Rect.yMin >= board.Rect.yMin - 1 && Rect.yMax <= board.Rect.yMax + 1;
    }

    /// <summary>A surface without steps in it: how high it is at every point of the grid it covers.</summary>
    private sealed class Region
    {
        public readonly Dictionary<int, float> Cells = new Dictionary<int, float>();
        public bool Up;
        public Vector3 Normal;
        public float Height;
    }

    /// <summary>
    /// The model seen from above, a point every centimetre: all surfaces a line straight down goes through there, and the walls that
    /// stand there.
    /// </summary>
    private sealed class Columns
    {
        public readonly float Cell, Bottom;
        private readonly int across, deep;
        private readonly Vector2 from;
        private readonly List<Hit>[] hits;
        private readonly List<Vector2>[] walls;

        private struct Hit
        {
            public float Y;
            public Vector3 Normal;
            public bool Up, Used;
        }

        public Columns(IReadOnlyList<Vector3> corners)
        {
            Vector3 min = corners[0], max = corners[0];
            foreach (Vector3 c in corners)
            {
                min = Vector3.Min(min, c);
                max = Vector3.Max(max, c);
            }
            Bottom = min.y;
            Vector3 size = max - min;
            Cell = Mathf.Max(0.01f, Mathf.Sqrt(Mathf.Max(0.0001f, size.x * size.z) / 40000f));
            // (Half a cell of nothing round it, so that no edge of the model lies right on a point.)
            from = new Vector2(min.x - Cell * 0.55f, min.z - Cell * 0.55f);
            across = Mathf.Clamp(Mathf.CeilToInt(size.x / Cell) + 2, 1, 4000);
            deep = Mathf.Clamp(Mathf.CeilToInt(size.z / Cell) + 2, 1, 4000);
            hits = new List<Hit>[across * deep];
            walls = new List<Vector2>[across * deep];
            for (int i = 0; i + 2 < corners.Count; i += 3)
                Take(corners[i], corners[i + 1], corners[i + 2]);
            foreach (List<Hit> column in hits)
                column?.Sort((a, b) => a.Y.CompareTo(b.Y));
        }

        /// <summary>A corner of the grid, on the floor plan.</summary>
        public Vector2 At(int x, int z) => new Vector2(from.x + x * Cell, from.y + z * Cell);

        public Vector2 Middle(int cell) => new Vector2(from.x + (cell % across + 0.5f) * Cell, from.y + (cell / across + 0.5f) * Cell);

        private void Take(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            float size = normal.magnitude;
            if (size < 1e-9f)
                return;
            normal /= size;
            if (Mathf.Abs(normal.y) < 0.25f)
            {
                Wall(a, b, c, normal);
                return;
            }
            float area = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z);
            if (Mathf.Abs(area) < 1e-10f)
                return;
            int x0 = Column(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - from.x, across), x1 = Column(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - from.x, across);
            int z0 = Column(Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - from.y, deep), z1 = Column(Mathf.Max(a.z, Mathf.Max(b.z, c.z)) - from.y, deep);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = from.x + (x + 0.5f) * Cell, pz = from.y + (z + 0.5f) * Cell;
                    float u = ((b.x - px) * (c.z - pz) - (c.x - px) * (b.z - pz)) / area, v = ((c.x - px) * (a.z - pz) - (a.x - px) * (c.z - pz)) / area, w = 1f - u - v;
                    if (u < -0.0001f || v < -0.0001f || w < -0.0001f)
                        continue;
                    float y = a.y * u + b.y * v + c.y * w;
                    List<Hit> column = hits[z * across + x] ??= new List<Hit>();
                    bool up = normal.y > 0f;
                    // (Two triangles that meet on this very point are one surface.)
                    if (!column.Exists(h => h.Up == up && Mathf.Abs(h.Y - y) < 0.0005f))
                        column.Add(new Hit { Y = y, Normal = normal, Up = up });
                }
        }

        private int Column(float at, int count) => Mathf.Clamp(Mathf.FloorToInt(at / Cell), 0, count - 1);

        /// <summary>A steep triangle: it stands in the columns it goes through.</summary>
        private void Wall(Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
        {
            // Along the wall, seen from above.
            var way = new Vector2(-normal.z, normal.x);
            way = way.sqrMagnitude > 1e-8f ? way.normalized : Vector2.right;
            float Along(Vector3 p) => p.x * way.x + p.z * way.y;
            float sa = Along(a), sb = Along(b), sc = Along(c);
            float s0 = Mathf.Min(sa, Mathf.Min(sb, sc)), s1 = Mathf.Max(sa, Mathf.Max(sb, sc));
            int steps = Mathf.Clamp(Mathf.CeilToInt((s1 - s0) / (Cell * 0.5f)), 1, 8000);
            for (int i = 0; i < steps; i++)
            {
                float s = Mathf.Lerp(s0, s1, (i + 0.5f) / steps), low = float.PositiveInfinity, high = float.NegativeInfinity;
                Vector2 sum = Vector2.zero;
                int n = 0;
                Cut(a, b, sa, sb);
                Cut(b, c, sb, sc);
                Cut(c, a, sc, sa);
                if (n == 0)
                    continue;
                Vector2 at = sum / n;
                int cell = Column(at.y - from.y, deep) * across + Column(at.x - from.x, across);
                (walls[cell] ??= new List<Vector2>()).Add(new Vector2(low, high));

                void Cut(Vector3 p, Vector3 q, float sp, float sq)
                {
                    if (sp == sq || (s - sp) * (s - sq) > 0f)
                        return;
                    Vector3 on = Vector3.LerpUnclamped(p, q, (s - sp) / (sq - sp));
                    low = Mathf.Min(low, on.y);
                    high = Mathf.Max(high, on.y);
                    sum += new Vector2(on.x, on.z);
                    n++;
                }
            }
        }

        /// <summary>
        /// How much room there is above a surface at one point. Below something that faces up there is none: that is the inside of a
        /// thing that stands there (unless it is the next board, <paramref name="ceiling"/>, made of one sheet).
        /// </summary>
        public float Free(int cell, float y, float ceiling = float.PositiveInfinity)
        {
            float free = float.PositiveInfinity;
            if (hits[cell] != null)
                foreach (Hit h in hits[cell])
                    if (h.Y > y + 0.004f)
                    {
                        free = h.Up && h.Y < ceiling - 0.02f ? 0f : h.Y - y;
                        break;
                    }
            if (walls[cell] != null)
                foreach (Vector2 w in walls[cell])
                    if (w.y > y + 0.02f)
                        free = Mathf.Min(free, Mathf.Max(0f, w.x - y));
            return free;
        }

        /// <summary>All surfaces that are flat enough (<paramref name="level"/>: 1 = only level ones, 0.3 = slanted ones too), the tops and the undersides.</summary>
        public List<Region> Regions(float level)
        {
            var all = new List<Region>();
            var todo = new Queue<(int cell, int hit)>();
            for (int start = 0; start < hits.Length; start++)
            {
                if (hits[start] == null)
                    continue;
                for (int first = 0; first < hits[start].Count; first++)
                {
                    Hit h = hits[start][first];
                    if (h.Used || Mathf.Abs(h.Normal.y) < level)
                        continue;
                    var region = new Region { Up = h.Up };
                    Vector3 normal = Vector3.zero;
                    Mark(start, first);
                    while (todo.Count > 0)
                    {
                        (int cell, int hit) = todo.Dequeue();
                        Hit now = hits[cell][hit];
                        region.Cells[cell] = now.Y;
                        normal += now.Normal;
                        int x = cell % across, z = cell / across;
                        if (x > 0) Reach(cell - 1, now, -Cell, 0f);
                        if (x < across - 1) Reach(cell + 1, now, Cell, 0f);
                        if (z > 0) Reach(cell - across, now, 0f, -Cell);
                        if (z < deep - 1) Reach(cell + across, now, 0f, Cell);
                    }
                    if (region.Cells.Count * Cell * Cell < 0.01f)
                        continue;
                    region.Normal = normal.normalized;
                    List<float> heights = region.Cells.Values.OrderBy(y => y).ToList();
                    region.Height = heights[heights.Count / 2];
                    all.Add(region);

                    void Mark(int cell, int hit)
                    {
                        Hit taken = hits[cell][hit];
                        taken.Used = true;
                        hits[cell][hit] = taken;
                        todo.Enqueue((cell, hit));
                    }

                    void Reach(int next, Hit at, float dx, float dz)
                    {
                        if (hits[next] == null)
                            return;
                        // As high as the surface goes on to there, a step of a few millimetres aside.
                        float y = at.Y - (at.Normal.x * dx + at.Normal.z * dz) / at.Normal.y;
                        for (int i = 0; i < hits[next].Count; i++)
                        {
                            Hit o = hits[next][i];
                            if (!o.Used && o.Up == at.Up && Mathf.Abs(o.Y - y) < 0.004f && Vector3.Dot(o.Normal, at.Normal) > 0.98f)
                                Mark(next, i);
                        }
                    }
                }
            }
            return all;
        }

        /// <summary>
        /// How high the next board above a surface is: something level that covers most of it, its underside if it has one (infinite =
        /// nothing does).
        /// </summary>
        public float Ceiling(Region r, List<Region> all)
        {
            float under = float.PositiveInfinity, sheet = float.PositiveInfinity;
            foreach (Region o in all)
            {
                float best = o.Up ? sheet : under;
                if (o.Height <= r.Height + 0.03f || o.Height >= best || o.Cells.Count < r.Cells.Count * 0.6f || r.Cells.Keys.Count(o.Cells.ContainsKey) < r.Cells.Count * 0.6f)
                    continue;
                if (o.Up)
                    sheet = o.Height;
                else
                    under = o.Height;
            }
            if (!float.IsPositiveInfinity(under))
                return under;
            if (!float.IsPositiveInfinity(sheet))
                return sheet;
            // Something that is not level, an arch, may still close it.
            List<float> free = r.Cells.Select(c => Free(c.Key, c.Value)).OrderBy(f => f).ToList();
            return free[free.Count / 4] > 1f ? float.PositiveInfinity : r.Height + free[free.Count / 2];
        }

        /// <summary>The biggest rectangles that fit into some points of the grid (small holes do not count).</summary>
        public List<RectInt> Rectangles(IEnumerable<int> cells, float leastWidth, float leastDepth)
        {
            var free = new bool[across * deep];
            foreach (int c in cells)
                free[c] = true;
            // Holes of one point where nothing stands: triangles of the model just miss each other there.
            for (int z = 0; z < deep; z++)
                for (int x = 1; x < across - 1; x++)
                    if (!free[z * across + x] && walls[z * across + x] == null && free[z * across + x - 1] && free[z * across + x + 1])
                        free[z * across + x] = true;
            var found = new List<RectInt>();
            int least = Mathf.CeilToInt(leastDepth / Cell), leastLong = Mathf.CeilToInt(leastWidth / Cell);
            var high = new int[across];
            while (found.Count < 24)
            {
                RectInt best = default;
                Array.Clear(high, 0, across);
                var open = new Stack<int>();
                for (int z = 0; z < deep; z++)
                {
                    for (int x = 0; x < across; x++)
                        high[x] = free[z * across + x] ? high[x] + 1 : 0;
                    open.Clear();
                    for (int x = 0; x <= across; x++)
                    {
                        int h = x < across ? high[x] : 0;
                        while (open.Count > 0 && high[open.Peek()] >= h)
                        {
                            int tall = high[open.Pop()], left = open.Count > 0 ? open.Peek() + 1 : 0, wide = x - left;
                            if (wide * tall > best.width * best.height && Mathf.Min(wide, tall) >= least && Mathf.Max(wide, tall) >= leastLong)
                                best = new RectInt(left, z - tall + 1, wide, tall);
                        }
                        if (x < across)
                            open.Push(x);
                    }
                }
                if (best.width == 0)
                    break;
                found.Add(best);
                for (int z = best.yMin; z < best.yMax; z++)
                    for (int x = best.xMin; x < best.xMax; x++)
                        free[z * across + x] = false;
            }
            return found;
        }

        public float HeightOf(Region r, RectInt rect)
        {
            List<float> all = HeightsOf(r, rect);
            return all.Count > 0 ? all[all.Count * 3 / 4] : r.Height;
        }

        /// <summary>How far its highest place is above its lowest (a few single ones do not count).</summary>
        public float Unevenness(Region r, RectInt rect)
        {
            List<float> all = HeightsOf(r, rect);
            return all.Count > 0 ? all[all.Count - 1 - all.Count / 50] - all[all.Count / 50] : 0f;
        }

        private List<float> HeightsOf(Region r, RectInt rect)
        {
            var all = new List<float>();
            foreach (int c in In(rect))
                if (r.Cells.TryGetValue(c, out float y))
                    all.Add(y);
            all.Sort();
            return all;
        }

        /// <summary>The room above a rectangle: what nearly all of it has.</summary>
        public float RoomOver(Region r, RectInt rect, float ceiling)
        {
            var all = new List<float>();
            foreach (int c in In(rect))
                if (r.Cells.TryGetValue(c, out float y))
                    all.Add(Free(c, y, ceiling));
            all.Sort();
            return all.Count > 0 ? all[all.Count / 30] : 0f;
        }

        private IEnumerable<int> In(RectInt rect)
        {
            for (int z = rect.yMin; z < rect.yMax; z++)
                for (int x = rect.xMin; x < rect.xMax; x++)
                    yield return z * across + x;
        }

        /// <summary>
        /// To which side the shelf is open: 0 = +z, 1 = +x, 2 = -z, 3 = -x. <paramref name="both"/>: to the opposite side as well.
        /// </summary>
        public int Front(List<Place> boards, out bool both)
        {
            var open = new float[4];
            float all = 0f;
            foreach (Place b in boards)
            {
                float size = b.Rect.width * b.Rect.height;
                all += size;
                for (int side = 0; side < 4; side++)
                    open[side] += Open(b, side) * size;
            }
            both = false;
            if (all <= 0f)
                return 0;
            int best = 0;
            float most = -1f;
            for (int side = 0; side < 4; side++)
            {
                open[side] /= all;
                // Books stand along the longer side of a board; and models look along +z.
                bool along = side % 2 == 0;
                float longer = boards.Sum(b => (along ? b.Rect.width >= b.Rect.height * 0.8f : b.Rect.height >= b.Rect.width * 0.8f) ? b.Rect.width * b.Rect.height : 0f) / all;
                float worth = open[side] * (0.3f + 0.7f * longer) + (side == 0 ? 0.1f : side == 2 ? 0.03f : 0f);
                if (worth <= most)
                    continue;
                most = worth;
                best = side;
            }
            both = open[best] > 0.85f && open[(best + 2) % 4] > 0.85f;
            return best;
        }

        /// <summary>How much of a side of a board nothing stands at (0-1).</summary>
        private float Open(Place b, int side)
        {
            bool along = side % 2 == 0;
            int count = along ? b.Rect.width : b.Rect.height, open = 0, far = Mathf.Max(2, Mathf.RoundToInt(0.07f / Cell));
            for (int i = 0; i < count; i++)
            {
                bool shut = false;
                for (int k = 0; k < far && !shut; k++)
                {
                    int x = along ? b.Rect.xMin + i : side == 1 ? b.Rect.xMax + k : b.Rect.xMin - 1 - k;
                    int z = !along ? b.Rect.yMin + i : side == 0 ? b.Rect.yMax + k : b.Rect.yMin - 1 - k;
                    if (x < 0 || z < 0 || x >= across || z >= deep)
                        break;
                    shut = Stands(z * across + x, b.Height + Mathf.Min(0.12f, b.Room * 0.5f));
                }
                if (!shut)
                    open++;
            }
            return count > 0 ? open / (float)count : 0f;
        }

        /// <summary>Is a wall there at this height, or the inside of something?</summary>
        private bool Stands(int cell, float y)
        {
            if (walls[cell] != null)
                foreach (Vector2 w in walls[cell])
                    if (w.x < y && w.y > y)
                        return true;
            if (hits[cell] == null)
                return false;
            int inside = 0;
            foreach (Hit h in hits[cell])
                if (h.Y > y)
                    inside += h.Up ? 1 : -1;
            return inside > 0;
        }
    }
}
#endif
