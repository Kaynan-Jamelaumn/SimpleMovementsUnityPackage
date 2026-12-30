using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>A straight piece of a room's wall, between two corners or openings.</summary>
    internal sealed class WallRun
    {
        /// <summary>The direction from the room to the wall.</summary>
        public Dir4 Side;
        /// <summary>Its beginning, on the wall's face (cell units). It goes on to the right, seen from the room facing the wall.</summary>
        public Vector2 From;
        /// <summary>The room's cells in front of it, in order (one cell long each).</summary>
        public readonly List<int> Cells = new List<int>();
        /// <summary>Where it begins on the way round the room (cells, clockwise); 0 = the middle of the focal wall.</summary>
        public float Start;
        /// <summary>It begins / ends at an inner corner (another wall), not at an opening or a corner sticking out.</summary>
        public bool CornerBefore, CornerAfter;
        /// <summary>Where the theme's pilasters stand on it (cells from its beginning, in order).</summary>
        public readonly List<float> Pilasters = new List<float>();

        public int Length => Cells.Count;
        public Vector2 Along => (Vector2)Side.Right().Delta();
        public Vector2 Out => (Vector2)Side.Delta();
        /// <summary>The point on the wall's face <paramref name="u"/> cells from its beginning.</summary>
        public Vector2 At(float u) => From + Along * u;
        /// <summary>How far along it a point is (cells from its beginning).</summary>
        public float Project(Vector2 point) => Vector2.Dot(point - From, Along);
        /// <summary>The room's cell in front of position <paramref name="u"/>.</summary>
        public int CellAt(float u) => Cells[Mathf.Clamp(Mathf.FloorToInt(u), 0, Cells.Count - 1)];

        /// <summary>The middle of the bay around position <paramref name="u"/>: between two pilasters, or the last one and the wall's end.</summary>
        public float BayMiddle(float u)
        {
            float from = 0f, to = Length;
            foreach (float at in Pilasters)
            {
                if (at <= u)
                    from = Mathf.Max(from, at);
                else
                    to = Mathf.Min(to, at);
            }
            return (from + to) * 0.5f;
        }
    }

    /// <summary>
    /// How a built room is laid out, as someone furnishing it would see it: its main rectangle and middle, the way people
    /// come in, the wall they look at then (the focal wall: where a throne or an altar belongs), every straight piece of
    /// wall in order round the room, and - in half cells - what is taken and what must stay free so that every way in stays
    /// joined to every other. Everything is in cell units.
    /// </summary>
    internal sealed class RoomFrame
    {
        /// <summary>Something standing, lying or hanging in the room.</summary>
        public struct Thing
        {
            public float X0, X1, Y0, Y1;
            /// <summary>Bottom and top above the floor (meters).</summary>
            public float Low, High;
            public PropBody Body;

            public bool Overlaps(in Thing o, float gap) =>
                X0 < o.X1 + gap && X1 > o.X0 - gap && Y0 < o.Y1 + gap && Y1 > o.Y0 - gap && Low < o.High && High > o.Low;
        }

        /// <summary>A table: chairs and benches go beside it.</summary>
        public struct Table
        {
            public Vector2 Centre;
            /// <summary>Along its long side (unit).</summary>
            public Vector2 Along;
            public float HalfLength, HalfWidth;
            /// <summary>Seats already on its two long sides.</summary>
            public int Seats;
        }

        public readonly Area Area;
        /// <summary>The largest rectangle of floor in the room (pillars inside it count as floor).</summary>
        public RectInt Inner;
        /// <summary>The middle of the room (cell units).</summary>
        public Vector2 Middle;
        /// <summary>Towards the way in players use first.</summary>
        public Dir4 Front = Dir4.South;
        /// <summary>Towards the wall people look at when they come in.</summary>
        public Dir4 Focus = Dir4.North;
        /// <summary>The straight pieces of the wall round the room.</summary>
        public readonly List<WallRun> Runs = new List<WallRun>();
        /// <summary>Straight pieces of wall inside the room (the core of a cloister, houses between streets).</summary>
        public readonly List<WallRun> CoreRuns = new List<WallRun>();
        /// <summary>Length of the way round the room (cells).</summary>
        public float Around;
        /// <summary>One room, rather than a net of streets or galleries.</summary>
        public bool Compact = true;
        /// <summary>The room's cells right inside its openings.</summary>
        public readonly List<int> Doorsteps = new List<int>();
        public readonly List<Thing> Things = new List<Thing>();
        public readonly List<Table> Tables = new List<Table>();
        /// <summary>The piece the room is about (a throne, an altar), if one was placed.</summary>
        public Thing? Focal;
        /// <summary>Its yaw's direction (where it faces).</summary>
        public Dir4 FocalFacing;
        /// <summary>The corner things are heaped in (more goes there), if any.</summary>
        public Vector2? HeapCorner;
        /// <summary>How far the theme's plinth sticks out of the walls (cells): what stands on the floor stays clear of it.</summary>
        public float Plinth;
        /// <summary>The ways through the floor that furniture must leave free (null: only those of this room count).</summary>
        public FreeWays Ways;

        private readonly TileGrid g;
        private readonly int bx, by, bw, bh;
        // Half cells: 0 outside the room, 1 free, 2 taken by something solid (or too close to it to pass).
        private readonly byte[] spots;
        // Places that must stay joined to each other: of each group (the quarters of a doorstep, a point) at least one.
        private readonly List<int[]> mustReach = new List<int[]>();
        private int freeSpots;

        /// <summary>How close to something solid a way through may pass (cells): about half a meter each side.</summary>
        private const float Clearance = 0.3f;

        /// <summary>Can this area be furnished like a room (built walls, not natural rock or a prefab)?</summary>
        public static bool Suits(TileGrid g, Area area)
        {
            if (area.Cells.Count < 4 || area.Style == ZoneStyle.Cavern)
                return false;
            int natural = 0;
            foreach (int c in area.Cells)
                if (g.Has(c, CellFlags.Organic | CellFlags.Prefab))
                    natural++;
            return natural * 10 < area.Cells.Count;
        }

        public RoomFrame(TileGrid grid, Area area, int[] reach)
        {
            g = grid;
            Area = area;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (int c in area.Cells)
            {
                x0 = Mathf.Min(x0, g.X(c));
                y0 = Mathf.Min(y0, g.Y(c));
                x1 = Mathf.Max(x1, g.X(c));
                y1 = Mathf.Max(y1, g.Y(c));
            }
            bx = x0;
            by = y0;
            bw = x1 - x0 + 1;
            bh = y1 - y0 + 1;
            Compact = area.Cells.Count >= bw * bh * 0.4f && bw <= 48 && bh <= 48;
            spots = new byte[bw * bh * 4];
            foreach (int c in area.Cells)
                for (int k = 0; k < 4; k++)
                    spots[Spot(c, k)] = 1;
            freeSpots = area.Cells.Count * 4;

            FindInner();
            FindWaysIn(reach);
            Trace();
        }

        /// <summary>
        /// A pilaster of the theme's on the wall: nothing stands or hangs in it, and what goes round the room is centred
        /// between them. Sizes in cells.
        /// </summary>
        public void AddPilaster(Vector2 at, Dir4 side, float halfWidth, float depth)
        {
            Vector2 along = side.Right().Delta(), into = -(Vector2)side.Delta();
            Vector2 a = at - along * halfWidth, b = at + along * halfWidth + into * depth;
            Things.Add(new Thing
            {
                X0 = Mathf.Min(a.x, b.x), X1 = Mathf.Max(a.x, b.x), Y0 = Mathf.Min(a.y, b.y), Y1 = Mathf.Max(a.y, b.y),
                Low = 0f, High = 100f, Body = PropBody.Wall,
            });
            Mark(Runs);
            Mark(CoreRuns);

            void Mark(List<WallRun> runs)
            {
                foreach (WallRun run in runs)
                {
                    float u = run.Project(at);
                    if (run.Side != side || Mathf.Abs(Vector2.Dot(at - run.From, run.Out)) > 0.05f || u <= 0f || u >= run.Length)
                        continue;
                    run.Pilasters.Add(u);
                    run.Pilasters.Sort();
                }
            }
        }

        private bool In(int cell) => cell >= 0 && g.Area[cell] == Area.Id && g.IsWalkable(cell);

        /// <summary>Wall a thing can stand against or hang on: rock, not a lone pillar and not a chasm's edge.</summary>
        private bool IsWall(int cell, int side)
        {
            int nb = g.Neighbor(cell, side);
            if (!g.IsRock(nb))
                return false;
            if (nb < 0 || !g.Has(nb, CellFlags.Pillar))
                return true;
            int behind = g.Neighbor(nb, side);
            return behind >= 0 && g.Has(behind, CellFlags.Pillar);   // the core of a cloister
        }

        // ------------------------------------------------------------------ the plan

        private void FindInner()
        {
            // Largest rectangle under a histogram, row by row.
            var height = new int[bw];
            var best = new RectInt(bx, by, 1, 1);
            float bestScore = -1f;
            var centre = new Vector2(bx + bw * 0.5f, by + bh * 0.5f);
            for (int y = 0; y < bh; y++)
            {
                for (int x = 0; x < bw; x++)
                {
                    int c = g.Index(bx + x, by + y);
                    height[x] = In(c) || g.Has(c, CellFlags.Pillar) ? height[x] + 1 : 0;
                }
                for (int left = 0; left < bw; left++)
                {
                    int low = int.MaxValue;
                    for (int right = left; right < bw; right++)
                    {
                        low = Mathf.Min(low, height[right]);
                        if (low == 0)
                            break;
                        int w = right - left + 1;
                        var rect = new RectInt(bx + left, by + y - low + 1, w, low);
                        // The biggest; of equals, the one nearest the middle.
                        float score = w * low - 0.05f * (rect.center - centre).magnitude;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = rect;
                        }
                    }
                }
            }
            Inner = best;
            // A symmetric plan (round, cross, octagon...) has its middle where its outline has it.
            Middle = Symmetric() ? centre : best.center;
        }

        private bool Symmetric()
        {
            int odd = 0;
            foreach (int c in Area.Cells)
            {
                int mx = 2 * bx + bw - 1 - g.X(c), my = 2 * by + bh - 1 - g.Y(c);
                if (!In(g.Index(mx, g.Y(c))) || !In(g.Index(g.X(c), my)))
                    odd++;
            }
            return odd * 20 <= Area.Cells.Count;
        }

        private void FindWaysIn(int[] reach)
        {
            int first = int.MaxValue;
            foreach (int c in Area.Cells)
            {
                bool opening = false;
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (nb < 0 || !((g.IsWalkable(nb) && g.Area[nb] != Area.Id) || g.Type[nb] == CellType.Link))
                        continue;
                    opening = true;
                    int distance = reach != null && reach[c] >= 0 ? reach[c] : int.MaxValue - 1;
                    if (distance < first)
                    {
                        first = distance;
                        Front = (Dir4)d;
                    }
                }
                if (!opening)
                    continue;
                Doorsteps.Add(c);
                mustReach.Add(new[] { Spot(c, 0), Spot(c, 1), Spot(c, 2), Spot(c, 3) });
            }
        }

        // ------------------------------------------------------------------ the walls

        private void Trace()
        {
            var seen = new HashSet<int>();
            int first = -1;
            foreach (int c in Area.Cells)
                if (In(c) && (first < 0 || c < first))
                    first = c;
            if (first < 0)
                return;
            // The south-west cell's south side is on the outline.
            List<(int cell, int side)> outline = Loop(first, 2, seen);
            Around = outline.Count;
            AddRuns(outline, Runs);
            foreach (int c in Area.Cells)
                for (int d = 0; d < 4; d++)
                    if (In(c) && !In(g.Neighbor(c, d)) && !seen.Contains(c * 4 + d))
                    {
                        List<(int cell, int side)> core = Loop(c, d, seen);
                        if (core.Count > 4)
                            AddRuns(core, CoreRuns);
                    }

            // The focal wall: across from the way in where it can be, in the middle of the room, long enough for something.
            float bestScore = float.MinValue;
            for (int d = 0; d < 4; d++)
            {
                WallRun run = CentralRun((Dir4)d, 1f, out bool central);
                float score = ((Dir4)d == Front.Opposite() ? 3f : (Dir4)d == Front ? -2.5f : 0f) + (central ? 2.2f : 0f) + (run != null ? Mathf.Min(run.Length, 8) * 0.1f : -4f);
                if (score > bestScore)
                {
                    bestScore = score;
                    Focus = (Dir4)d;
                }
            }

            // Count the way round from the middle of the focal wall.
            float zero = 0f, nearest = float.MaxValue;
            for (int i = 0; i < outline.Count; i++)
            {
                if ((Dir4)outline[i].side != Focus)
                    continue;
                Vector2 at = g.Center(outline[i].cell) + (Vector2)Focus.Delta() * 0.5f;
                Vector2 off = at - Middle;
                float along = Vector2.Dot(off, (Vector2)Focus.Right().Delta());
                float distance = Mathf.Abs(along) * 4f - Vector2.Dot(off, (Vector2)Focus.Delta());
                if (distance < nearest)
                {
                    nearest = distance;
                    zero = i + 0.5f - along;
                }
            }
            foreach (WallRun run in Runs)
                run.Start = Mathf.Repeat(run.Start - zero + Around * 0.5f, Around) - Around * 0.5f;
        }

        /// <summary>Follows a wall from an edge until it comes round again (the room on its right hand: clockwise inside a room).</summary>
        private List<(int cell, int side)> Loop(int cell0, int side0, HashSet<int> seen)
        {
            var edges = new List<(int, int)>();
            int cell = cell0, side = side0, limit = Area.Cells.Count * 4 + 4;
            do
            {
                edges.Add((cell, side));
                seen.Add(cell * 4 + side);
                int right = (side + 1) & 3;
                int next = g.Neighbor(cell, right);
                if (!In(next))
                    side = right;                              // an inner corner
                else
                {
                    int diagonal = g.Neighbor(next, side);
                    if (In(diagonal))
                    {
                        cell = diagonal;                       // round a corner that sticks out
                        side = (side + 3) & 3;
                    }
                    else
                        cell = next;
                }
            }
            while ((cell != cell0 || side != side0) && edges.Count < limit);
            return edges;
        }

        private void AddRuns(List<(int cell, int side)> loop, List<WallRun> into)
        {
            int n = loop.Count;
            // Begin where a run begins, so none is cut in two.
            int start = 0;
            for (int i = 0; i < n; i++)
            {
                var prev = loop[(i + n - 1) % n];
                if (prev.side != loop[i].side || !IsWall(prev.cell, prev.side) || !IsWall(loop[i].cell, loop[i].side) || !Next(prev, loop[i]))
                {
                    start = i;
                    break;
                }
            }
            WallRun run = null;
            for (int k = 0; k < n; k++)
            {
                int i = (start + k) % n;
                var e = loop[i];
                var prev = loop[(i + n - 1) % n];
                if (!IsWall(e.cell, e.side))
                {
                    run = null;
                    continue;
                }
                if (run == null || prev.side != e.side || !Next(prev, e))
                {
                    run = new WallRun { Side = (Dir4)e.side, Start = i };
                    run.From = g.Center(e.cell) + run.Out * 0.5f - run.Along * 0.5f;
                    run.CornerBefore = IsWall(prev.cell, prev.side) && InnerCorner(prev, e);
                    into.Add(run);
                }
                run.Cells.Add(e.cell);
                var after = loop[(i + 1) % n];
                run.CornerAfter = IsWall(after.cell, after.side) && InnerCorner(e, after);
            }
        }

        private bool Next((int cell, int side) a, (int cell, int side) b) => g.Neighbor(a.cell, (a.side + 1) & 3) == b.cell;

        /// <summary>Two edges in a row on the same cell: the walls meet in a corner of the room.</summary>
        private static bool InnerCorner((int cell, int side) a, (int cell, int side) b) => a.cell == b.cell && a.side != b.side;

        /// <summary>
        /// The piece of wall on one side of the room that is nearest to the room's middle line and at least
        /// <paramref name="length"/> cells long. <paramref name="central"/>: it crosses the middle line.
        /// </summary>
        public WallRun CentralRun(Dir4 side, float length, out bool central)
        {
            WallRun best = null;
            float bestScore = float.MinValue;
            central = false;
            foreach (WallRun run in Runs)
            {
                if (run.Side != side || run.Length < length)
                    continue;
                float u = run.Project(Middle);
                bool crosses = u >= length * 0.5f - 0.01f && u <= run.Length - length * 0.5f + 0.01f;
                float beside = Mathf.Max(0f, Mathf.Max(length * 0.5f - u, u - run.Length + length * 0.5f));
                float depth = Vector2.Dot(run.From - Middle, run.Out);
                float score = (crosses ? 100f : -beside * 2f) + depth + run.Length * 0.05f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = run;
                    central = crosses;
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ what fits where

        private int Spot(int cell, int quarter)
        {
            int hx = (g.X(cell) - bx) * 2 + (quarter & 1), hy = (g.Y(cell) - by) * 2 + (quarter >> 1);
            return hx + hy * bw * 2;
        }

        /// <summary>
        /// Can something stand (lie, hang) there: inside the room, on level floor, touching nothing else, not on a doorstep,
        /// and - when it blocks the way - with every way in still joined to every other?
        /// </summary>
        public bool Fits(in Thing t, float gap = 0.02f)
        {
            bool hangs = t.Body == PropBody.Wall || t.Body == PropBody.Hanging;
            // (What touches a wall may count as a hair inside it, unless the wall has a plinth.)
            float e = t.Body == PropBody.Solid && Plinth > 0f ? 0.004f - Plinth : 0.03f;
            int cx0 = Mathf.FloorToInt(t.X0 + e), cx1 = Mathf.FloorToInt(t.X1 - e), cy0 = Mathf.FloorToInt(t.Y0 + e), cy1 = Mathf.FloorToInt(t.Y1 - e);
            for (int y = cy0; y <= cy1; y++)
                for (int x = cx0; x <= cx1; x++)
                {
                    if (!g.InBounds(x, y))
                        return false;
                    int c = g.Index(x, y);
                    if (!In(c) || g.Type[c] != CellType.Floor)
                        return false;
                    if (!hangs && t.Body != PropBody.Cover && (g.Has(c, CellFlags.Landing | CellFlags.Pit | CellFlags.Locked | CellFlags.NoCeiling | CellFlags.Chasm) || Doorsteps.Contains(c)))
                        return false;
                    if (t.Body == PropBody.Cover && g.Has(c, CellFlags.Landing | CellFlags.Pit))
                        return false;
                }
            foreach (Thing o in Things)
            {
                if (t.Body == PropBody.Cover ? o.Body != PropBody.Cover : o.Body == PropBody.Cover)
                    continue;   // a rug lies under things
                if (t.Overlaps(o, gap))
                    return false;
            }
            return t.Body != PropBody.Solid || (StaysOpen(t) && (Ways == null || Ways.Keeps(new WideWays.Ground(t.X0, t.X1, t.Y0, t.Y1))));
        }

        /// <summary>Would every way in (and everything that must be reached) still be joined with this in the way?</summary>
        private bool StaysOpen(in Thing t)
        {
            int w = bw * 2, h = bh * 2;
            Covered(t, out int hx0, out int hx1, out int hy0, out int hy1);
            bool Taken(int hx, int hy) => hx >= hx0 && hx <= hx1 && hy >= hy0 && hy <= hy1;
            int newly = 0;
            for (int hy = hy0; hy <= hy1; hy++)
                for (int hx = hx0; hx <= hx1; hx++)
                    if (spots[hx + hy * w] == 1)
                        newly++;
            // Never more than half the floor under furniture.
            if (freeSpots - newly < Area.Cells.Count * 4 * 0.5f)
                return false;
            int start = -1;
            foreach (int[] group in mustReach)
            {
                bool was = false, stays = false;
                foreach (int m in group)
                {
                    if (spots[m] != 1)
                        continue;
                    was = true;
                    if (Taken(m % w, m / w))
                        continue;
                    stays = true;
                    start = m;
                }
                if (was && !stays)
                    return false;
            }
            if (start < 0)
            {
                for (int i = 0; i < spots.Length && start < 0; i++)
                    if (spots[i] == 1 && !Taken(i % w, i / w))
                        start = i;
                if (start < 0)
                    return false;
            }
            var seen = new bool[spots.Length];
            var queue = new Queue<int>();
            seen[start] = true;
            queue.Enqueue(start);
            int count = 1;
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int hx = i % w, hy = i / w;
                for (int d = 0; d < 4; d++)
                {
                    int nx = hx + Dir4Util.DX[d], ny = hy + Dir4Util.DY[d];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h || Taken(nx, ny))
                        continue;
                    int n = nx + ny * w;
                    if (seen[n] || spots[n] != 1)
                        continue;
                    seen[n] = true;
                    count++;
                    queue.Enqueue(n);
                }
            }
            foreach (int[] group in mustReach)
            {
                bool was = false, reached = false;
                foreach (int m in group)
                {
                    was |= spots[m] == 1;
                    reached |= seen[m];
                }
                if (was && !reached)
                    return false;
            }
            // A corner or two behind it may be lost, not a whole part of the room.
            return freeSpots - newly - count <= 3;
        }

        /// <summary>The half cells something solid takes: those whose middle is under it or too close to it to pass.</summary>
        private void Covered(in Thing t, out int hx0, out int hx1, out int hy0, out int hy1)
        {
            hx0 = Mathf.Max(0, Mathf.CeilToInt((t.X0 - Clearance - bx) * 2f - 0.5f));
            hx1 = Mathf.Min(bw * 2 - 1, Mathf.FloorToInt((t.X1 + Clearance - bx) * 2f - 0.5f));
            hy0 = Mathf.Max(0, Mathf.CeilToInt((t.Y0 - Clearance - by) * 2f - 0.5f));
            hy1 = Mathf.Min(bh * 2 - 1, Mathf.FloorToInt((t.Y1 + Clearance - by) * 2f - 0.5f));
        }

        /// <summary>Puts something there (whether it fits or not). Returns the cells nothing else should be put in.</summary>
        public List<int> Put(in Thing t)
        {
            Things.Add(t);
            var cells = new List<int>();
            if (t.Body == PropBody.Wall || t.Body == PropBody.Hanging || t.Body == PropBody.Cover)
                return cells;
            int cx0 = Mathf.FloorToInt(t.X0 + 0.12f), cx1 = Mathf.FloorToInt(t.X1 - 0.12f), cy0 = Mathf.FloorToInt(t.Y0 + 0.12f), cy1 = Mathf.FloorToInt(t.Y1 - 0.12f);
            for (int y = cy0; y <= cy1; y++)
                for (int x = cx0; x <= cx1; x++)
                    if (g.InBounds(x, y) && In(g.Index(x, y)))
                        cells.Add(g.Index(x, y));
            if (t.Body != PropBody.Solid)
                return cells;
            Ways?.Stand(new WideWays.Ground(t.X0, t.X1, t.Y0, t.Y1));
            Covered(t, out int hx0, out int hx1, out int hy0, out int hy1);
            for (int hy = hy0; hy <= hy1; hy++)
                for (int hx = hx0; hx <= hx1; hx++)
                {
                    int i = hx + hy * bw * 2;
                    if (spots[i] != 1)
                        continue;
                    spots[i] = 2;
                    freeSpots--;
                    // A cell with no room left to stand in.
                    int cell = g.Index(bx + hx / 2, by + hy / 2);
                    int free = 0;
                    for (int k = 0; k < 4; k++)
                        if (spots[Spot(cell, k)] == 1)
                            free++;
                    if (free < 2 && !cells.Contains(cell))
                        cells.Add(cell);
                }
            ShutOff(cells);
            return cells;
        }

        /// <summary>What can't be walked to any more (a corner behind crates) counts as taken: no key, no mob goes there.</summary>
        private void ShutOff(List<int> cells)
        {
            int w = bw * 2, h = bh * 2;
            var seen = new bool[spots.Length];
            var queue = new Queue<int>();
            foreach (int[] group in mustReach)
                foreach (int m in group)
                    if (spots[m] == 1 && !seen[m])
                    {
                        seen[m] = true;
                        queue.Enqueue(m);
                    }
            if (queue.Count == 0)
                return;
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int hx = i % w, hy = i / w;
                for (int d = 0; d < 4; d++)
                {
                    int nx = hx + Dir4Util.DX[d], ny = hy + Dir4Util.DY[d];
                    int n = nx + ny * w;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h || seen[n] || spots[n] != 1)
                        continue;
                    seen[n] = true;
                    queue.Enqueue(n);
                }
            }
            for (int i = 0; i < spots.Length; i++)
            {
                if (spots[i] != 1 || seen[i])
                    continue;
                spots[i] = 2;
                freeSpots--;
                int cell = g.Index(bx + i % w / 2, by + i / w / 2);
                int free = 0;
                for (int k = 0; k < 4; k++)
                    if (spots[Spot(cell, k)] == 1)
                        free++;
                if (free < 2 && !cells.Contains(cell))
                    cells.Add(cell);
            }
        }

        /// <summary>Can someone stand there?</summary>
        public bool IsFree(Vector2 at)
        {
            int hx = Mathf.FloorToInt((at.x - bx) * 2f), hy = Mathf.FloorToInt((at.y - by) * 2f);
            return hx >= 0 && hy >= 0 && hx < bw * 2 && hy < bh * 2 && spots[hx + hy * bw * 2] == 1;
        }

        /// <summary>
        /// A point that must stay reachable (in front of a chest, a portal, an altar) - or, where nobody could stand there
        /// now, the next one <paramref name="onward"/> from it, else (in a narrow nook) the nearest one at arm's length.
        /// </summary>
        public void KeepReachable(Vector2 at, Vector2 onward = default)
        {
            for (int k = 0; k <= 3; k++)
            {
                Vector2 point = at + onward * (k * 0.25f);
                if (!IsFree(point))
                    continue;
                mustReach.Add(new[] { Mathf.FloorToInt((point.x - bx) * 2f) + Mathf.FloorToInt((point.y - by) * 2f) * bw * 2 });
                return;
            }
            int best = -1;
            float nearest = 1.1f;
            for (int i = 0; i < spots.Length; i++)
            {
                if (spots[i] != 1)
                    continue;
                float away = (new Vector2(bx + (i % (bw * 2) + 0.5f) * 0.5f, by + (i / (bw * 2) + 0.5f) * 0.5f) - at).magnitude;
                if (away >= nearest)
                    continue;
                nearest = away;
                best = i;
            }
            if (best >= 0)
                mustReach.Add(new[] { best });
        }

        /// <summary>The free stretches (from, to) of a wall for something <paramref name="depth"/> deep between two heights.</summary>
        public List<Vector2> Spans(WallRun run, float depth, float low, float high, bool stands, float gap)
        {
            var blocked = new List<Vector2>();
            void Block(float x0, float x1, float y0, float y1)
            {
                Vector2 a = new Vector2(x0, y0) - run.From, b = new Vector2(x1, y1) - run.From;
                float in0 = -Vector2.Dot(a, run.Out), in1 = -Vector2.Dot(b, run.Out);
                if (Mathf.Min(in0, in1) >= depth - 0.01f || Mathf.Max(in0, in1) <= 0.01f)
                    return;   // farther out than it reaches, or behind the wall
                float u0 = Vector2.Dot(a, run.Along), u1 = Vector2.Dot(b, run.Along);
                blocked.Add(new Vector2(Mathf.Min(u0, u1) - gap, Mathf.Max(u0, u1) + gap));
            }
            foreach (Thing o in Things)
                if (o.Body != PropBody.Cover && o.Low < high && o.High > low)
                    Block(o.X0, o.X1, o.Y0, o.Y1);
            if (stands)
                foreach (int c in Doorsteps)
                    Block(g.X(c), g.X(c) + 1f, g.Y(c), g.Y(c) + 1f);
            blocked.Sort((a, b) => a.x.CompareTo(b.x));
            var free = new List<Vector2>();
            // In a corner a little air; at an opening or a corner that sticks out, off the edge.
            float from = run.CornerBefore ? 0.03f : 0.12f, end = run.Length - (run.CornerAfter ? 0.03f : 0.12f);
            foreach (Vector2 b in blocked)
            {
                if (b.y <= from)
                    continue;
                if (b.x >= end)
                    break;
                if (b.x > from + 0.05f)
                    free.Add(new Vector2(from, Mathf.Min(b.x, end)));
                from = Mathf.Max(from, b.y);
            }
            if (end > from + 0.05f)
                free.Add(new Vector2(from, end));
            return free;
        }
    }
}
