using System;
using System.Collections.Generic;
using ProceduralCommon;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Routes and carves one connection with A* over the floor grid. What looks for the way is not a single cell but a
    /// square as wide as the way (see <see cref="ConnectionSettings.minPassageWidth"/>), so a passage keeps its width round
    /// every corner and through both its doorways; only where there is no room for that a narrower one is tried. Corridors
    /// prefer straight lines (turn penalty), merge into existing corridors (cheap to reuse), keep clear of other areas and
    /// shafts (a corridor may only open into the two areas it joins), enter template rooms only through their sockets, and
    /// get doors at their ends. Doors keep to the middle of their wall, away from corners and from other doors; ways two
    /// cells wide get double doors. Tunnels wander (noise-weighted costs) and vary in width. One router per floor (it owns
    /// its search buffers).
    /// </summary>
    public sealed class CorridorRouter
    {
        private readonly DungeonContext ctx;
        private readonly FloorLayout floor;
        private readonly TileGrid g;
        private readonly GridPathfinder finder;
        private readonly ConnectionSettings cs;
        private readonly int seed;
        private readonly int noiseSalt;
        /// <summary>The narrowest a way should be (cells).</summary>
        private readonly int passage;
        private readonly List<int> path = new List<int>();
        /// <summary>Per area and width: where a square of that width fits in it (see <see cref="Inside"/>).</summary>
        private readonly Dictionary<int, List<int>> inside = new Dictionary<int, List<int>>();
        private readonly int[] goal;
        private int goalStamp;

        private const float WallHugPenalty = 3f;
        private const float FramePenalty = 4f;
        /// <summary>For ways narrower than they should be: each cell that couldn't be made wider afterwards.</summary>
        private const float TightPenalty = 2.5f;
        /// <summary>The widest way a door closes (two leaves); wider ones are open archways.</summary>
        private const int WidestDoor = 2;

        public CorridorRouter(DungeonContext ctx, FloorLayout floor)
        {
            this.ctx = ctx;
            this.floor = floor;
            g = floor.Grid;
            finder = new GridPathfinder(g.Width, g.Height);
            cs = ctx.Profile.Connections;
            seed = ctx.Seed;
            noiseSalt = DungeonRandom.Salt("TunnelNoise") + floor.Index * 31;
            passage = ctx.Profile.PassageCells;
            goal = new int[g.Count];
        }

        /// <summary>Per-search description of the two ends.</summary>
        private sealed class Ends
        {
            public int A, B;
            /// <summary>Cells across the way: the square looking for it. It is known by its south-west corner.</summary>
            public int Width = 1;
            /// <summary>
            /// Template rooms are entered through their sockets only: the cells beside a wall there, each as cell * 4 + the side
            /// the wall is on. Null = anywhere.
            /// </summary>
            public HashSet<int> CrossA, CrossB;
            /// <summary>Outside cells that may be carved next to a template room (those in front of its sockets); null = any.</summary>
            public HashSet<int> OutsideA, OutsideB;
            public RectInt TargetBounds;
            public bool Natural;
            /// <summary>There was no way of the full width: keep to where there is room to widen this one.</summary>
            public bool Tight;
            /// <summary>Repairs: any reached cell will do.</summary>
            public Func<int, bool> TargetPredicate;
        }

        /// <summary>How wide a connection is all the way through (cells). What it has beyond that is added where there is room.</summary>
        private int RouteWidth(Connection c)
        {
            switch (c.Kind)
            {
                case ConnectionKind.Secret: return passage;
                case ConnectionKind.Bridge: return Mathf.Max(passage, c.Width);
                case ConnectionKind.Tunnel:
                case ConnectionKind.Breach: return Mathf.Max(passage, Mathf.Min(c.Width, 2));
                default: return Mathf.Max(passage, cs.doubleDoors ? Mathf.Min(c.Width, WidestDoor) : 1);
            }
        }

        public bool Route(Connection c)
        {
            int wanted = RouteWidth(c);
            if (c.Kind == ConnectionKind.Secret)
                c.Width = wanted;
            for (int width = wanted; width >= 1; width--)
                if (Route(c, width, wanted, false) || (NeedsOtherDoors(width, c.A, c.B) && Route(c, width, wanted, true)))
                    return true;
            c.Failed = true;
            return false;
        }

        /// <summary>
        /// Painted rooms are entered where their doors were painted. When only a gap too narrow for a passage leads there, a
        /// door elsewhere in their walls is better than the gap.
        /// </summary>
        private bool NeedsOtherDoors(int width, int a, int b)
        {
            return width == passage && passage > 1 && (IsPainted(a) || IsPainted(b));
            bool IsPainted(int area) => area >= 0 && floor.Areas[area].TemplateApplied && !ctx.Profile.Templates[floor.Areas[area].TemplateIndex].IsPrefab;
        }

        private bool Route(Connection c, int width, int wanted, bool otherDoors)
        {
            Area a = floor.Areas[c.A], b = floor.Areas[c.B];
            List<int> sources = Inside(a, width), targets = Inside(b, width);
            if (sources.Count == 0 || targets.Count == 0)
                return false;
            var ends = new Ends
            {
                A = a.Id,
                B = b.Id,
                Width = width,
                Natural = c.Kind == ConnectionKind.Tunnel || c.Kind == ConnectionKind.Breach,
                Tight = width < wanted,
                TargetBounds = b.Bounds,
            };
            Crossings(a, width, otherDoors, out ends.CrossA, out ends.OutsideA);
            Crossings(b, width, otherDoors, out ends.CrossB, out ends.OutsideB);
            goalStamp++;
            foreach (int cell in targets)
                goal[cell] = goalStamp;

            float turn = ends.Natural ? 0.15f : cs.turnPenalty;
            float minStep = ends.Natural ? 0.3f : Mathf.Min(1f, cs.reuseCost);
            bool found = finder.FindPath(sources, cell => goal[cell] == goalStamp,
                cell => minStep * DistanceToRect(cell, ends.TargetBounds),
                (from, to, dir) => StepCost(from, to, dir, ends), turn, path, 400000);
            if (found)
                Carve(c, path, ends, wanted);
            return found;
        }

        /// <summary>
        /// Repairs an unreachable area: carves a connection from it to the nearest cell accepted by
        /// <paramref name="reached"/>. Returns the new connection or null.
        /// </summary>
        public Connection RouteToReached(Area area, Func<int, bool> reached)
        {
            for (int width = passage; width >= 1; width--)
            {
                Connection c = RouteToReached(area, reached, width, false);
                if (c == null && NeedsOtherDoors(width, area.Id, -1))
                    c = RouteToReached(area, reached, width, true);
                if (c != null)
                    return c;
            }
            return null;
        }

        private Connection RouteToReached(Area area, Func<int, bool> reached, int width, bool otherDoors)
        {
            var ends = new Ends
            {
                A = area.Id,
                B = -1,
                Width = width,
                Natural = area.Style == ZoneStyle.Cavern && !floor.Spec.Style.HasChasm(),
                Tight = width < passage,
                TargetPredicate = reached,
            };
            Crossings(area, width, otherDoors, out ends.CrossA, out ends.OutsideA);
            List<int> sources = Inside(area, width);
            if (sources.Count == 0)
                return null;
            bool Arrived(int corner)
            {
                for (int k = 0; k < width * width; k++)
                {
                    int cell = corner + k % width + k / width * g.Width;
                    if (cell >= g.Count || g.Area[cell] == area.Id || !reached(cell))
                        return false;
                }
                return true;
            }
            bool found = finder.FindPath(sources, Arrived, null,
                (from, to, dir) => StepCost(from, to, dir, ends), ends.Natural ? 0.15f : cs.turnPenalty, path, 400000);
            if (!found)
                return null;

            int end = path[path.Count - 1];
            int other = g.Area[end];
            if (other < 0)
            {
                // Reached a corridor: join the area on one of that corridor's ends.
                int conn = g.Connection[end];
                other = conn >= 0 ? floor.Connections[conn].A : -1;
            }
            if (other < 0 || other == area.Id)
                other = floor.ArrivalArea;
            ConnectionKind kind = ends.Natural || floor.Areas[other].Style == ZoneStyle.Cavern ? (ends.Natural && floor.Areas[other].Style == ZoneStyle.Cavern ? ConnectionKind.Tunnel : ConnectionKind.Breach) : ConnectionKind.Corridor;
            if (floor.Spec.Style.HasChasm())
                kind = ConnectionKind.Bridge;   // over a chasm, a repair is a walkway (no doors)
            Connection c = floor.AddConnection(area.Id, other, kind);
            c.IsRepair = true;
            c.Width = passage;
            ends.B = other;
            Carve(c, path, ends, passage);
            return c;
        }

        // ------------------------------------------------------------------ ends

        /// <summary>
        /// Where a way of that width may start or end in an area: the corners of the squares that lie in it, those that are
        /// joined to each other (the biggest such part of the area).
        /// </summary>
        private List<int> Inside(Area area, int width)
        {
            int key = area.Id * 16 + width;
            if (inside.TryGetValue(key, out List<int> known))
                return known;
            var best = new List<int>();
            var seen = new HashSet<int>();
            var stack = new Stack<int>();
            foreach (int start in area.Cells)
            {
                if (seen.Contains(start) || !Fits(area.Id, start, width))
                    continue;
                var part = new List<int>();
                seen.Add(start);
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    part.Add(c);
                    for (int d = 0; d < 4; d++)
                    {
                        int nb = g.Neighbor(c, d);
                        if (nb >= 0 && !seen.Contains(nb) && Fits(area.Id, nb, width))
                        {
                            seen.Add(nb);
                            stack.Push(nb);
                        }
                    }
                }
                if (part.Count > best.Count)
                    best = part;
            }
            inside[key] = best;
            return best;
        }

        /// <summary>Does the whole square with that south-west corner lie in the area?</summary>
        private bool Fits(int area, int corner, int width)
        {
            int x = corner % g.Width, y = corner / g.Width;
            if (x + width > g.Width || y + width > g.Height)
                return false;
            for (int dy = 0; dy < width; dy++)
                for (int dx = 0; dx < width; dx++)
                {
                    int cell = corner + dx + dy * g.Width;
                    if (g.Area[cell] != area || !g.IsWalkable(cell))
                        return false;
                }
            return true;
        }

        /// <summary>
        /// Template rooms: where a way may go through their walls - at the sockets, straight through. A wide way through the
        /// socket of a room made of cells takes the wall beside it too; a room's prefab has an opening as wide as its sockets.
        /// With <paramref name="otherDoors"/> a room made of cells may be entered anywhere (null = anywhere).
        /// </summary>
        private void Crossings(Area area, int width, bool otherDoors, out HashSet<int> cross, out HashSet<int> outside)
        {
            cross = null;
            outside = null;
            if (area.TemplateIndex < 0 || !area.TemplateApplied)
                return;
            TemplateInfo t = ctx.Profile.Templates[area.TemplateIndex];
            if (otherDoors && !t.IsPrefab)
                return;
            cross = new HashSet<int>();
            outside = new HashSet<int>();
            foreach (Vector2Int s in TemplateStamp.SocketCells(floor, area, t))
            {
                int front = g.Neighbor(s.x, s.y);
                if (front < 0)
                    continue;
                cross.Add(s.x * 4 + s.y);
                outside.Add(front);
                if (t.IsPrefab)
                    continue;
                for (int turn = 1; turn <= 3; turn += 2)
                {
                    int side = (s.y + turn) & 3, cell = s.x;
                    for (int k = 1; k < width; k++)
                    {
                        cell = g.Neighbor(cell, side);
                        int wall = cell >= 0 ? g.Neighbor(cell, s.y) : -1;
                        if (wall < 0 || g.Area[cell] != area.Id || !g.IsWalkable(cell) || !g.IsSolid(wall) || !g.IsCarvable(wall))
                            break;
                        cross.Add(cell * 4 + s.y);
                        outside.Add(wall);
                    }
                }
            }
        }

        // ------------------------------------------------------------------ costs

        /// <summary>Manhattan distance (cells) from a cell to a rectangle (0 inside).</summary>
        private float DistanceToRect(int cell, RectInt r)
        {
            int x = cell % g.Width, y = cell / g.Width;
            int dx = x < r.xMin ? r.xMin - x : (x >= r.xMax ? x - r.xMax + 1 : 0);
            int dy = y < r.yMin ? r.yMin - y : (y >= r.yMax ? y - r.yMax + 1 : 0);
            return dx + dy;
        }

        /// <summary>What it costs the square to move by one cell: the row of cells it moves onto, and the doorway it makes. Negative = it can't.</summary>
        private float StepCost(int from, int to, int dir, Ends e)
        {
            int width = e.Width;
            if (to % g.Width + width > g.Width || to / g.Width + width > g.Height)
                return -1f;
            int row = dir == 0 ? to + (width - 1) * g.Width : dir == 1 ? to + width - 1 : to;
            int along = (dir & 1) == 0 ? 1 : g.Width;
            int behind = dir == 0 ? -g.Width : dir == 1 ? -1 : dir == 2 ? g.Width : 1;
            float cost = 0f;
            int outOfA = 0, intoB = 0;
            for (int k = 0; k < width; k++)
            {
                int cell = row + along * k;
                float c = CellCost(cell + behind, cell, dir, e, ref outOfA, ref intoB);
                if (c < 0f)
                    return -1f;
                cost += c;
            }
            cost /= width;
            if (outOfA > 0)
                cost += DoorCost(floor.Areas[e.A], row + behind, dir, outOfA == width, e);
            if (intoB > 0)
                cost += DoorCost(floor.Areas[e.B], row, (dir + 2) & 3, intoB == width, e);
            return cost;
        }

        private float CellCost(int from, int to, int dir, Ends e, ref int outOfA, ref int intoB)
        {
            int ta = g.Area[to], fa = g.Area[from];
            if (e.CrossA != null && (fa == e.A) != (ta == e.A) && !e.CrossA.Contains(fa == e.A ? from * 4 + dir : to * 4 + ((dir + 2) & 3)))
                return -1f;
            if (e.CrossB != null && (fa == e.B) != (ta == e.B) && !e.CrossB.Contains(fa == e.B ? from * 4 + dir : to * 4 + ((dir + 2) & 3)))
                return -1f;
            if (ta >= 0)
            {
                if (ta == e.A)
                    return 0f;
                if (ta == e.B)
                {
                    if (fa == e.B)
                        return 0f;
                    // Coming in through a wall opens a doorway there; through one that is there already, it doesn't.
                    if (g.Type[from] == CellType.Solid)
                        intoB++;
                    return 1f;
                }
                if (e.TargetPredicate != null)
                    return 1f;   // repairs: reached areas end the search, unreached ones are walked through
                if (e.Natural && floor.Areas[ta].Style == ZoneStyle.Cavern)
                    return 0.8f; // a tunnel may run through another chamber (it just joins it too)
                return -1f;
            }

            switch (g.Type[to])
            {
                case CellType.Link:
                    return -1f;
                case CellType.Floor:
                case CellType.Door:
                    // An existing corridor or tunnel: walking it carves nothing.
                    if (e.TargetPredicate != null && e.TargetPredicate(to))
                        return 1f;
                    return e.Natural ? 0.6f : cs.reuseCost;
            }

            if (!g.IsCarvable(to))
                return -1f;

            bool leaving = fa >= 0 && (fa == e.A || fa == e.B);
            bool hug = false;
            float extra = 0f;
            for (int d = 0; d < 4; d++)
            {
                int nb = g.Neighbor(to, d);
                if (nb < 0)
                    continue;
                if (g.Type[nb] == CellType.Link)
                    return -1f;
                int na = g.Area[nb];
                if (na < 0)
                {
                    // The wall beside a door: opening it would leave the door hanging in the air.
                    if (g.Type[nb] == CellType.Door && g.IsWalkable(g.Neighbor(nb, (d + 1) & 3)) && g.IsWalkable(g.Neighbor(nb, (d + 3) & 3)))
                        extra += FramePenalty;
                    continue;
                }
                if (na == e.A)
                {
                    if (e.OutsideA != null && !e.OutsideA.Contains(to))
                        return -1f;
                    hug = true;
                }
                else if (na == e.B)
                {
                    if (e.OutsideB != null && !e.OutsideB.Contains(to))
                        return -1f;
                    hug = true;
                }
                else if (e.TargetPredicate != null)
                {
                    // Repairs are the last resort: they may open into anything.
                }
                else if (e.Natural && floor.Areas[na].Style == ZoneStyle.Cavern)
                {
                    // Underground, a tunnel brushing past another chamber just makes one more natural opening
                    // (recorded as a connection after carving) - mildly discouraged.
                    extra += 0.75f;
                }
                else
                {
                    // Carving here would open into an unrelated room.
                    return -1f;
                }
            }

            float cost = 1f + extra;
            if (e.Tight && !Roomy(g.Neighbor(to, (dir + 1) & 3), e) && !Roomy(g.Neighbor(to, (dir + 3) & 3), e))
                cost += TightPenalty;
            if (hug && !leaving)
                cost += WallHugPenalty;
            else if (leaving && fa == e.A)
                outOfA++;
            if (e.Natural)
            {
                int x = to % g.Width, y = to / g.Width;
                float noise = PlacementRandom.Noise(x * 0.14f, y * 0.14f, seed, noiseSalt, 2);
                cost *= 0.3f + noise * noise * 2.4f * ctx.Profile.Caves.tunnelWinding;
            }
            return cost;
        }

        /// <summary>Is a cell beside the way open, or rock that could be opened to make the way wider?</summary>
        private bool Roomy(int cell, Ends e) => g.IsWalkable(cell) || CanWiden(cell, e);

        /// <summary>
        /// What a doorway costs in the wall on the <paramref name="dir"/> side of a built room, from the inside cell
        /// <paramref name="cell"/> on (as wide as the way): nothing in the middle of a straight wall, more towards its corners
        /// and next to other openings (a wall is as long as its unbroken part), a little more where the wall isn't one of the
        /// room's outer ones, and more where the wall isn't straight across the way (<paramref name="whole"/> is false).
        /// </summary>
        private float DoorCost(Area area, int cell, int dir, bool whole, Ends e)
        {
            float strength = cs.doorCentering;
            if (strength <= 0f || e.Natural || area.Style == ZoneStyle.Cavern || g.Has(cell, CellFlags.Organic) || (area.Id == e.A ? e.CrossA : e.CrossB) != null)
                return 0f;
            if (!whole)
                return strength;   // round the corner of a wall, or through a curved one: no place for a door
            // (The way's other cells are east of the first, or north of it.)
            int side = (dir & 1) == 0 ? 1 : 0, last = cell + (e.Width - 1) * (side == 1 ? 1 : g.Width);
            int near = WallRun(area.Id, cell, dir, side + 2), far = WallRun(area.Id, last, dir, side);
            int want = Mathf.Min(3, (near + far) / 2);
            int have = Mathf.Min(near, far);
            float cost = have >= want ? 0f : strength * (want - have) / want;
            cost += 0.12f * Mathf.Abs(near - far);
            int x = g.X(cell), y = g.Y(cell);
            RectInt b = area.Bounds;
            bool outer = dir == 0 ? y == b.yMax - 1 : dir == 1 ? x == b.xMax - 1 : dir == 2 ? y == b.yMin : x == b.xMin;
            return outer ? cost : cost + strength * 0.25f;
        }

        /// <summary>Cells of unbroken wall from a cell sideways (<paramref name="step"/>), the wall being on the <paramref name="dir"/> side.</summary>
        private int WallRun(int area, int cell, int dir, int step)
        {
            int n = 0;
            for (int c = g.Neighbor(cell, step); c >= 0 && g.Area[c] == area && g.IsWalkable(c); c = g.Neighbor(c, step))
            {
                int wall = g.Neighbor(c, dir);
                if (wall >= 0 && g.Type[wall] != CellType.Solid)
                    break;
                n++;
            }
            return n;
        }

        // ------------------------------------------------------------------ carving

        private void Carve(Connection c, List<int> route, Ends e, int wanted)
        {
            int width = e.Width;
            bool natural = c.Kind == ConnectionKind.Tunnel || c.Kind == ConnectionKind.Breach;

            // The way itself is the lane of the square's corner: from the last cell in A to the first one in B (or to what a
            // repair reaches). It comes first in the connection's cells, each next to the one before; the rest follow.
            var lane = new List<int>();
            int before = -1, after = -1;
            foreach (int cell in route)
            {
                int a = g.Area[cell];
                if (a >= 0 && a == e.A)
                {
                    lane.Clear();
                    before = cell;
                    after = -1;
                    continue;
                }
                bool there = (a >= 0 && a == e.B) || (e.TargetPredicate != null && e.TargetPredicate(cell));
                if (there)
                {
                    after = cell;
                    break;
                }
                if (a < 0)
                    lane.Add(cell);   // (else another area on the way: a chamber a tunnel runs through, or what a repair walks through)
            }

            var rest = new List<int>();
            var seen = new HashSet<int>(lane);
            foreach (int corner in route)
                for (int dy = 0; dy < width; dy++)
                    for (int dx = 0; dx < width; dx++)
                    {
                        int cell = corner + dx + dy * g.Width;
                        if (g.Type[cell] == CellType.Solid && seen.Add(cell))
                            rest.Add(cell);
                    }

            c.Routed = true;
            c.Cells.Clear();
            foreach (int cell in lane)
            {
                if (g.Type[cell] == CellType.Solid)
                    Open(cell, c, natural);
                c.Cells.Add(cell);
            }
            foreach (int cell in rest)
            {
                Open(cell, c, natural);
                c.Cells.Add(cell);
            }
            if (lane.Count == 0)
            {
                c.Kind = ConnectionKind.Opening;
                return;
            }

            // Where there was no room for the width it should have all the way, it gets it where there is.
            if (width < wanted)
                for (int k = 0; k < lane.Count; k++)
                    WidenBeside(c, lane, k, width, wanted - width, e, natural);

            if (c.Kind == ConnectionKind.Breach)
                Rubble(c);
            if (c.Kind == ConnectionKind.Corridor || c.Kind == ConnectionKind.Door || c.Kind == ConnectionKind.Secret)
                HangDoors(c, lane, before, after, e);

            // The rest of its width between the doorways: tunnels are now wider, now narrower.
            for (int k = 1; k < lane.Count - 1; k++)
            {
                int extra = c.Width - width;
                if (natural)
                {
                    float n = PlacementRandom.Noise(g.X(lane[k]) * 0.2f, g.Y(lane[k]) * 0.2f, seed, noiseSalt + 7, 1);
                    extra = Mathf.Clamp(Mathf.RoundToInt(c.Width - 0.6f + n * 1.4f), 1, c.Width + 1) - width;
                }
                if (extra > 0)
                    WidenBeside(c, lane, k, width, extra, e, natural);
            }
            if (width < wanted)
                c.Width = width;
        }

        /// <summary>Rubble where the rough passage meets built structure.</summary>
        private void Rubble(Connection c)
        {
            foreach (int cell in c.Cells)
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(cell, d);
                    if (nb >= 0 && g.Area[nb] >= 0 && floor.Areas[g.Area[nb]].Style != ZoneStyle.Cavern)
                        g.Set(cell, CellFlags.Rubble);
                }
        }

        /// <summary>
        /// Doors where a constructed corridor leaves its rooms (a short one has a single door), and the secret one of a hidden
        /// passage: at the end that opens into the ordinary room.
        /// </summary>
        private void HangDoors(Connection c, List<int> lane, int before, int after, Ends e)
        {
            Area a = e.A >= 0 && before >= 0 ? floor.Areas[e.A] : null;
            Area b = e.B >= 0 && after >= 0 && g.Area[after] == e.B ? floor.Areas[e.B] : null;
            bool secret = c.Kind == ConnectionKind.Secret;
            if (lane.Count == 1 && !secret)
                c.Kind = ConnectionKind.Door;
            bool hideB = secret && (b == null || b.Role != AreaRole.Secret);
            for (int k = 0; k < 2; k++)
            {
                if (k == 1 && lane.Count <= 2 && (c.DoorA >= 0 || c.DoorB >= 0))
                    break;   // (two doors would stand one right behind the other)
                if ((k == 0) != hideB)
                    c.DoorA = a != null && Doorable(a) ? Doorway(lane, 0, 1, before, 3) : -1;
                else
                    c.DoorB = b != null && Doorable(b) ? Doorway(lane, lane.Count - 1, -1, after, 3) : -1;
            }
            if (!secret)
                return;
            int hidden = hideB ? (c.DoorB >= 0 ? c.DoorB : c.DoorA) : (c.DoorA >= 0 ? c.DoorA : c.DoorB);
            if (hidden < 0)
            {
                // No straight wall at its ends: somewhere on the way.
                hidden = hideB && after >= 0 ? Doorway(lane, lane.Count - 1, -1, after, lane.Count) : before >= 0 ? Doorway(lane, 0, 1, before, lane.Count) : -1;
                if (hideB)
                    c.DoorB = hidden;
                else
                    c.DoorA = hidden;
            }
            if (hidden < 0)
            {
                c.Kind = ConnectionKind.Corridor;   // nowhere to hide it
                return;
            }
            int twin = g.DoorTwin(hidden);
            g.Set(hidden, CellFlags.Secret);
            if (twin >= 0)
                g.Set(twin, CellFlags.Secret);
        }

        private bool Doorable(Area area)
        {
            if (area.Style == ZoneStyle.Cavern)
                return false;
            // (A room's prefab brings its own doorway.)
            return area.TemplateIndex < 0 || !area.TemplateApplied || !ctx.Profile.Templates[area.TemplateIndex].IsPrefab;
        }

        /// <summary>
        /// Hangs a door across the way at the first place from one of its ends (<paramref name="from"/>, going on by
        /// <paramref name="step"/>) that has walls on both sides: right at the room's wall when that is straight, else a step
        /// or two further. Returns the door's cell on the way, or -1 when there is no such place within <paramref name="reach"/>
        /// cells before the first bend (an open archway).
        /// </summary>
        private int Doorway(List<int> lane, int from, int step, int room, int reach)
        {
            int dir = Direction(room, lane[from]);
            for (int k = 0; k < reach && from + step * k >= 0 && from + step * k < lane.Count; k++)
            {
                int cell = lane[from + step * k];
                if (k > 0 && Direction(lane[from + step * (k - 1)], cell) != dir)
                {
                    if (reach < lane.Count)
                        break;
                    dir = Direction(lane[from + step * (k - 1)], cell);
                }
                if (HangDoor(cell, dir))
                    return cell;
            }
            return -1;
        }

        private int Direction(int from, int to) => (int)Dir4Util.FromDelta(g.X(to) - g.X(from), g.Y(to) - g.Y(from));

        /// <summary>Makes a doorway of the one or two cells across the way at a cell, if there are walls on both sides of them.</summary>
        private bool HangDoor(int cell, int dir)
        {
            if (!Hangs(cell, dir))
                return false;
            int right = g.Neighbor(cell, (dir + 1) & 3), left = g.Neighbor(cell, (dir + 3) & 3);
            if (g.IsRock(right) && g.IsRock(left))
            {
                g.Type[cell] = CellType.Door;
                return true;
            }
            bool toRight = g.IsRock(left);
            if (!toRight && !g.IsRock(right))
                return false;
            int other = toRight ? right : left;
            if (!Hangs(other, dir) || !g.IsRock(g.Neighbor(other, (dir + (toRight ? 1 : 3)) & 3)))
                return false;
            g.Type[cell] = CellType.Door;
            g.Type[other] = CellType.Door;
            return true;
        }

        /// <summary>Plain corridor floor with open floor in front of it and behind it (no other door).</summary>
        private bool Hangs(int cell, int dir)
        {
            if (cell < 0 || g.Type[cell] != CellType.Floor || g.Area[cell] >= 0 ||
                g.Has(cell, CellFlags.Organic | CellFlags.Outdoor | CellFlags.Chasm | CellFlags.Prefab | CellFlags.Niche))
                return false;
            int front = g.Neighbor(cell, dir), back = g.Neighbor(cell, (dir + 2) & 3);
            return front >= 0 && back >= 0 && g.Type[front] == CellType.Floor && g.Type[back] == CellType.Floor;
        }

        private void Open(int cell, Connection c, bool natural)
        {
            g.SetFloor(cell, -1, natural);
            g.Connection[cell] = c.Id;
            g.Set(cell, CellFlags.Corridor);
        }

        /// <summary>
        /// Makes the way up to <paramref name="extra"/> cells wider at one of its cells, on the side where there is room: round
        /// a bend on the outside, so it keeps its width.
        /// </summary>
        private void WidenBeside(Connection c, List<int> lane, int k, int width, int extra, Ends e, bool natural)
        {
            int cell = lane[k];
            int next = k + 1 < lane.Count ? Direction(cell, lane[k + 1]) : k > 0 ? Direction(lane[k - 1], cell) : -1;
            int came = k > 0 ? Direction(lane[k - 1], cell) : next;
            if (next < 0)
                next = came = g.IsWalkable(g.Neighbor(cell, 0)) && g.IsWalkable(g.Neighbor(cell, 2)) ? 0 : 1;
            for (int pass = 0; pass < (came == next ? 1 : 2); pass++)
            {
                // (The square's other cells are east and north of its corner.)
                int side = ((pass == 0 ? next : came) & 1) == 0 ? 1 : g.Width;
                int plus = cell + side * width, minus = cell - side;
                for (int n = 0; n < extra; n++)
                {
                    if (TryWiden(plus, c, e, natural))
                        plus += side;
                    else if (TryWiden(minus, c, e, natural))
                        minus -= side;
                    else
                        break;
                }
            }
        }

        private bool TryWiden(int cell, Connection c, Ends e, bool natural)
        {
            if (!CanWiden(cell, e))
                return false;
            Open(cell, c, natural);
            c.Cells.Add(cell);
            return true;
        }

        /// <summary>Rock beside a way that may be opened: next to nothing but the way itself and the two areas it joins.</summary>
        private bool CanWiden(int cell, Ends e)
        {
            if (cell < 0 || cell >= g.Count || g.Type[cell] != CellType.Solid || !g.IsCarvable(cell))
                return false;
            for (int d = 0; d < 4; d++)
            {
                int nb = g.Neighbor(cell, d);
                if (nb < 0)
                    continue;
                if (g.Type[nb] == CellType.Link || g.Type[nb] == CellType.Door)
                    return false;
                int na = g.Area[nb];
                if (na >= 0 && na != e.A && na != e.B)
                    return false;
                if (na >= 0 && ((na == e.A && e.OutsideA != null) || (na == e.B && e.OutsideB != null)))
                    return false;
            }
            return true;
        }
    }
}
