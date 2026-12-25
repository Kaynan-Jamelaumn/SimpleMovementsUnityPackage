using System;
using System.Collections.Generic;
using ProceduralCommon;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Routes and carves one connection with A* over the floor grid. Corridors prefer straight lines (turn penalty),
    /// merge into existing corridors (cheap to reuse), keep clear of other areas and shafts (a corridor may only open
    /// into the two areas it joins), enter template rooms only through their sockets, and get doors at their ends. Doors
    /// keep to the middle of their wall, away from corners and from other doors; wide corridors get double doors.
    /// Tunnels wander (noise-weighted costs) and vary in width. One router per floor (it owns its search buffers).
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
        private readonly List<int> path = new List<int>();

        private const float WallHugPenalty = 3f;

        public CorridorRouter(DungeonContext ctx, FloorLayout floor)
        {
            this.ctx = ctx;
            this.floor = floor;
            g = floor.Grid;
            finder = new GridPathfinder(g.Width, g.Height);
            cs = ctx.Profile.Connections;
            seed = ctx.Seed;
            noiseSalt = DungeonRandom.Salt("TunnelNoise") + floor.Index * 31;
        }

        /// <summary>Per-search description of the two ends.</summary>
        private sealed class Ends
        {
            public int A, B;
            public HashSet<int> Targets;
            /// <summary>For socketed (template) targets: the direction the last step must take into the socket.</summary>
            public Dictionary<int, int> TargetDirection;
            /// <summary>Outside cells allowed next to a socketed area (the cells in front of its sockets); null = any.</summary>
            public HashSet<int> OutsideA, OutsideB;
            public RectInt TargetBounds;
            public bool Natural;
            /// <summary>Cells the doorway takes (2 = a double door: the cell on the right-hand side of the way goes with it).</summary>
            public int DoorWidth = 1;
            /// <summary>Repairs: any reached cell is a target.</summary>
            public Func<int, bool> TargetPredicate;
        }

        public bool Route(Connection c)
        {
            Area a = floor.Areas[c.A], b = floor.Areas[c.B];
            var ends = new Ends
            {
                A = a.Id,
                B = b.Id,
                Natural = c.Kind == ConnectionKind.Tunnel || c.Kind == ConnectionKind.Breach,
                TargetBounds = b.Bounds,
                DoorWidth = DoubleDoor(c) ? 2 : 1,
            };
            List<int> sources = EntryCells(a, out ends.OutsideA, out _);
            List<int> targets = EntryCells(b, out ends.OutsideB, out ends.TargetDirection);
            ends.Targets = new HashSet<int>(targets);
            if (sources.Count == 0 || targets.Count == 0)
            {
                c.Failed = true;
                return false;
            }

            float turn = ends.Natural ? 0.15f : cs.turnPenalty;
            float minStep = ends.Natural ? 0.3f : Mathf.Min(1f, cs.reuseCost);
            bool found = finder.FindPath(sources, cell => ends.Targets.Contains(cell),
                cell => minStep * DistanceToRect(cell, ends.TargetBounds),
                (from, to, dir) => StepCost(from, to, dir, ends), turn, path, 400000);
            if (!found)
            {
                c.Failed = true;
                return false;
            }
            Carve(c, path, ends);
            return true;
        }

        /// <summary>
        /// Repairs an unreachable area: carves a connection from it to the nearest cell accepted by
        /// <paramref name="reached"/>. Returns the new connection or null.
        /// </summary>
        public Connection RouteToReached(Area area, Func<int, bool> reached)
        {
            var ends = new Ends
            {
                A = area.Id,
                B = -1,
                Natural = area.Style == ZoneStyle.Cavern && !floor.Spec.Style.HasChasm(),
                TargetPredicate = reached,
            };
            List<int> sources = EntryCells(area, out ends.OutsideA, out _);
            if (sources.Count == 0)
                return null;
            bool found = finder.FindPath(sources, cell => g.Area[cell] != area.Id && reached(cell), null,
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
            c.Width = 1;
            ends.B = other;
            Carve(c, path, ends);
            return c;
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

        private float StepCost(int from, int to, int dir, Ends e)
        {
            int ta = g.Area[to];
            if (ta >= 0)
            {
                if (ta == e.A)
                    return 0f;
                if (e.Targets != null && e.Targets.Contains(to))
                {
                    if (e.TargetDirection != null && e.TargetDirection.TryGetValue(to, out int needed) && needed != dir)
                        return -1f;
                    // Coming in through a wall opens a doorway there; through a door that is there already, it doesn't.
                    return 1f + (g.Type[from] == CellType.Door ? 0f : DoorCost(floor.Areas[ta], to, (dir + 2) & 3, (dir + 1) & 3, e));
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

            int fromArea = g.Area[from];
            bool leaving = fromArea >= 0 && (fromArea == e.A || fromArea == e.B);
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
                    continue;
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
            if (hug && !leaving)
                cost += WallHugPenalty;
            else if (leaving && fromArea == e.A)
                cost += DoorCost(floor.Areas[fromArea], from, dir, (dir + 1) & 3, e);
            if (e.Natural)
            {
                int x = to % g.Width, y = to / g.Width;
                float noise = PlacementRandom.Noise(x * 0.14f, y * 0.14f, seed, noiseSalt, 2);
                cost *= 0.3f + noise * noise * 2.4f * ctx.Profile.Caves.tunnelWinding;
            }
            return cost;
        }

        /// <summary>
        /// What a doorway costs at a cell of a built room, in the wall on its <paramref name="dir"/> side: nothing in the
        /// middle of a straight wall, more towards its corners and next to other openings (a wall is as long as its
        /// unbroken part), a little more where the wall isn't one of the room's outer ones. A double door also takes the
        /// cell on the <paramref name="twin"/> side.
        /// </summary>
        private float DoorCost(Area area, int cell, int dir, int twin, Ends e)
        {
            float strength = cs.doorCentering;
            if (strength <= 0f || e.Natural || area.Style == ZoneStyle.Cavern || g.Has(cell, CellFlags.Organic) || (area.TemplateIndex >= 0 && area.TemplateApplied))
                return 0f;
            int near = WallRun(area.Id, cell, dir, (twin + 2) & 3), far = WallRun(area.Id, cell, dir, twin);
            int spare = e.DoorWidth - 1;
            if (far < spare)
                return strength + 1f;   // no room for the other half: a single door in the corner
            far -= spare;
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

        /// <summary>Does the connection get double doors (a wide built corridor)?</summary>
        private bool DoubleDoor(Connection c) => cs.doubleDoors && c.Width >= 2 && (c.Kind == ConnectionKind.Corridor || c.Kind == ConnectionKind.Door);

        /// <summary>
        /// Cells a route may start from / end in. Plain areas: every cell. Template areas: their socket cells only,
        /// entered straight through (and only the cells in front of the sockets may be carved next to the area).
        /// </summary>
        private List<int> EntryCells(Area area, out HashSet<int> outside, out Dictionary<int, int> direction)
        {
            outside = null;
            direction = null;
            if (area.TemplateIndex >= 0 && area.TemplateApplied)
            {
                TemplateInfo t = ctx.Profile.Templates[area.TemplateIndex];
                var list = new List<int>();
                outside = new HashSet<int>();
                direction = new Dictionary<int, int>();
                foreach (Vector2Int s in TemplateStamp.SocketCells(floor, area, t))
                {
                    int front = g.Neighbor(s.x, s.y);
                    if (front < 0)
                        continue;
                    list.Add(s.x);
                    outside.Add(front);
                    direction[s.x] = (s.y + 2) & 3;   // stepping into the socket from the front cell
                }
                return list;
            }
            return new List<int>(area.Cells);
        }

        // ------------------------------------------------------------------ carving

        private void Carve(Connection c, List<int> route, Ends e)
        {
            var outsideCells = new List<int>();
            foreach (int cell in route)
            {
                int a = g.Area[cell];
                if (a >= 0 && (a == e.A || a == e.B))
                    continue;
                if (a >= 0)
                {
                    // Another area on the way (a chamber a tunnel runs through, or what a repair walks through).
                    if (e.TargetPredicate != null && e.TargetPredicate(cell))
                        break;
                    continue;
                }
                outsideCells.Add(cell);
                if (e.TargetPredicate != null && e.TargetPredicate(cell) && g.IsWalkable(cell))
                    break;
            }

            c.Routed = true;
            c.Cells.Clear();
            if (outsideCells.Count == 0)
            {
                c.Kind = ConnectionKind.Opening;
                return;
            }

            bool natural = c.Kind == ConnectionKind.Tunnel || c.Kind == ConnectionKind.Breach;
            foreach (int cell in outsideCells)
            {
                if (g.Type[cell] == CellType.Solid)
                    Open(cell, c, natural);
                c.Cells.Add(cell);
            }

            if (c.Kind == ConnectionKind.Breach)
            {
                // Rubble where the rough passage meets built structure.
                for (int k = 0; k < outsideCells.Count; k++)
                {
                    int cell = outsideCells[k];
                    for (int d = 0; d < 4; d++)
                    {
                        int nb = g.Neighbor(cell, d);
                        if (nb >= 0 && g.Area[nb] >= 0 && floor.Areas[g.Area[nb]].Style != ZoneStyle.Cavern)
                            g.Set(cell, CellFlags.Rubble);
                    }
                }
            }

            // Doors at built ends of constructed corridors.
            bool constructed = c.Kind == ConnectionKind.Corridor || c.Kind == ConnectionKind.Door || c.Kind == ConnectionKind.Secret;
            if (constructed)
            {
                if (outsideCells.Count == 1)
                    c.Kind = c.Kind == ConnectionKind.Secret ? ConnectionKind.Secret : ConnectionKind.Door;
                int first = outsideCells[0], last = outsideCells[outsideCells.Count - 1];
                if (e.A >= 0 && IsDoorable(floor.Areas[e.A], first))
                {
                    MakeDoor(first);
                    c.DoorA = first;
                }
                if (e.B >= 0 && IsDoorable(floor.Areas[e.B], last))
                {
                    MakeDoor(last);
                    c.DoorB = last;
                }
                if (c.Kind == ConnectionKind.Secret)
                {
                    // Hide the end that opens into the ordinary area.
                    bool bIsSecret = e.B >= 0 && floor.Areas[e.B].Role == AreaRole.Secret;
                    int hidden = bIsSecret ? c.DoorA : (c.DoorB >= 0 ? c.DoorB : c.DoorA);
                    if (hidden < 0)
                        hidden = bIsSecret ? first : last;
                    MakeDoor(hidden);
                    g.Set(hidden, CellFlags.Secret);
                }
            }

            // Width.
            bool twoLeaves = DoubleDoor(c);
            int corridorEnd = outsideCells.Count - 1;
            if (c.Width >= 2 && outsideCells.Count >= 3)
            {
                for (int k = 1; k < outsideCells.Count - 1; k++)
                {
                    int cell = outsideCells[k];
                    int nextCell = outsideCells[k + 1];
                    int dx = g.X(nextCell) - g.X(cell), dy = g.Y(nextCell) - g.Y(cell);
                    Dir4 forward = Dir4Util.FromDelta(dx, dy);
                    int width = c.Width;
                    if (natural)
                    {
                        float n = PlacementRandom.Noise(g.X(cell) * 0.2f, g.Y(cell) * 0.2f, seed, noiseSalt + 7, 1);
                        width = Mathf.Clamp(Mathf.RoundToInt(c.Width - 0.6f + n * 1.4f), 1, c.Width + 1);
                    }
                    if (width >= 2)
                        TryWiden(g.Neighbor(cell, (int)forward.Right()), c, e, natural);
                    if (width >= 3)
                        TryWiden(g.Neighbor(cell, (int)forward.Left()), c, e, natural);
                    // Round a left turn, the outer corner as well, so the corridor keeps its width.
                    Dir4 came = Dir4Util.FromDelta(g.X(cell) - g.X(outsideCells[k - 1]), g.Y(cell) - g.Y(outsideCells[k - 1]));
                    if (width >= 2 && !natural && came.Left() == forward)
                    {
                        int side = g.Neighbor(cell, (int)came.Right());
                        TryWiden(side, c, e, false);
                        if (side >= 0)
                            TryWiden(g.Neighbor(side, (int)came), c, e, false);
                    }
                }
            }

            // Double doors: the second leaf on the right-hand side of the way, where the corridor is wide.
            if (twoLeaves && constructed)
            {
                if (outsideCells.Count == 1 && e.A >= 0 && e.B >= 0)
                {
                    int only = outsideCells[0];
                    for (int d = 0; d < 4; d++)
                        if (g.Type[only] == CellType.Door && AreaAt(g.Neighbor(only, d)) == e.B && AreaAt(g.Neighbor(only, (d + 2) & 3)) == e.A)
                        {
                            SecondLeaf(only, d, c, e.A, e.B);
                            break;
                        }
                }
                else if (outsideCells.Count >= 3)
                {
                    if (c.DoorA >= 0)
                        SecondLeaf(outsideCells[0], (int)Dir4Util.FromDelta(g.X(outsideCells[1]) - g.X(outsideCells[0]), g.Y(outsideCells[1]) - g.Y(outsideCells[0])), c, e.A, -1);
                    if (c.DoorB >= 0)
                        SecondLeaf(outsideCells[corridorEnd], (int)Dir4Util.FromDelta(g.X(outsideCells[corridorEnd]) - g.X(outsideCells[corridorEnd - 1]), g.Y(outsideCells[corridorEnd]) - g.Y(outsideCells[corridorEnd - 1])), c, -1, e.B);
                }
            }
        }

        private int AreaAt(int cell) => cell >= 0 && g.IsWalkable(cell) ? g.Area[cell] : -1;

        /// <summary>
        /// Opens the cell on the right of a door (walking <paramref name="dir"/>) as its other half: it must be plain wall
        /// with floor in front of and behind it - of the given areas, or corridor where none is given - and wall beyond.
        /// </summary>
        private void SecondLeaf(int door, int dir, Connection c, int behind, int ahead)
        {
            if (g.Type[door] != CellType.Door || g.Has(door, CellFlags.Secret))
                return;
            int right = (dir + 1) & 3;
            int cell = g.Neighbor(door, right);
            if (cell < 0 || g.Type[cell] != CellType.Solid || !g.IsCarvable(cell))
                return;
            int back = g.Neighbor(cell, (dir + 2) & 3), front = g.Neighbor(cell, dir), beyond = g.Neighbor(cell, right);
            if (back < 0 || front < 0 || beyond < 0 || !g.IsWalkable(back) || !g.IsWalkable(front) || !g.IsRock(beyond) || !g.IsRock(g.Neighbor(door, (dir + 3) & 3)))
                return;
            // A corridor side must be this corridor (or one it runs into), never another room or a door.
            if ((behind >= 0 ? g.Area[back] != behind : g.Area[back] >= 0) || (ahead >= 0 ? g.Area[front] != ahead : g.Area[front] >= 0))
                return;
            if (g.Type[back] != CellType.Floor || g.Type[front] != CellType.Floor || g.Has(back, CellFlags.Organic) || g.Has(front, CellFlags.Organic))
                return;
            Open(cell, c, false);
            c.Cells.Add(cell);
            MakeDoor(cell);
        }

        private bool IsDoorable(Area area, int cell)
        {
            if (area.Style == ZoneStyle.Cavern)
                return false;
            if (area.TemplateIndex >= 0 && area.TemplateApplied && ctx.Profile.Templates[area.TemplateIndex].IsPrefab)
                return false;   // the prefab brings its own doorway
            return g.Type[cell] == CellType.Floor;
        }

        private void MakeDoor(int cell)
        {
            if (g.Type[cell] == CellType.Floor)
                g.Type[cell] = CellType.Door;
        }

        private void Open(int cell, Connection c, bool natural)
        {
            g.SetFloor(cell, -1, natural);
            g.Connection[cell] = c.Id;
            g.Set(cell, CellFlags.Corridor);
        }

        private void TryWiden(int cell, Connection c, Ends e, bool natural)
        {
            if (cell < 0 || g.Type[cell] != CellType.Solid || !g.IsCarvable(cell))
                return;
            for (int d = 0; d < 4; d++)
            {
                int nb = g.Neighbor(cell, d);
                if (nb < 0)
                    continue;
                if (g.Type[nb] == CellType.Link || g.Type[nb] == CellType.Door)
                    return;
                int na = g.Area[nb];
                if (na >= 0 && na != e.A && na != e.B)
                    return;
                if (na >= 0 && ((na == e.A && e.OutsideA != null) || (na == e.B && e.OutsideB != null)))
                    return;
            }
            Open(cell, c, natural);
            c.Cells.Add(cell);
        }
    }
}
