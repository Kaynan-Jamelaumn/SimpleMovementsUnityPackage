using System;
using System.Collections.Generic;
using ProceduralCommon;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Opens the tight spots left after carving, so every way is as wide as passages should be (see
    /// <see cref="ConnectionSettings.minPassageWidth"/>): where two caves touch in a single cell, where a cave narrows to a
    /// neck, or where a corridor found no room for its whole width. Only rock right beside the way that is there already is
    /// opened, and only where that joins nothing that wasn't joined before - except caves, which may grow into each other.
    /// Deterministic (no random numbers).
    /// </summary>
    public sealed class TightSpots
    {
        private readonly DungeonContext ctx;
        private readonly FloorLayout floor;
        private readonly TileGrid g;
        private readonly int width;
        private readonly BinaryHeap<int> open = new BinaryHeap<int>(256);
        private readonly int[] seen, parent, near, goal;
        private readonly float[] cost;
        /// <summary>The areas the way being widened may lie in and grow into.</summary>
        private readonly HashSet<int> own = new HashSet<int>();
        /// <summary>The way may lead through any area, not only those of <see cref="own"/>.</summary>
        private bool anywhere;
        private int stamp;
        private int opened;

        public TightSpots(DungeonContext ctx, FloorLayout floor)
        {
            this.ctx = ctx;
            this.floor = floor;
            g = floor.Grid;
            width = ctx.Profile.PassageCells;
            seen = new int[g.Count];
            parent = new int[g.Count];
            near = new int[g.Count];
            goal = new int[g.Count];
            cost = new float[g.Count];
        }

        /// <summary>Widens what is too narrow on the floor. Returns the number of cells opened.</summary>
        public int Run()
        {
            if (width < 2)
                return 0;
            opened = 0;
            foreach (Area area in floor.Areas)
            {
                ctx.ThrowIfCancelled();
                if (area.Cells.Count == 0 || IsPrefab(area))
                    continue;
                // The parts of the area a wide walker can't get between.
                List<List<int>> parts = Parts(area);
                if (parts.Count == 0)
                    Grow(area);
                for (int k = 1; k < parts.Count; k++)
                    Join(parts[k], parts[0], area.Id, area.Id);
            }
            foreach (Connection c in floor.Connections)
            {
                ctx.ThrowIfCancelled();
                if (c.Failed || !c.Routed || c.Kind.IsJump() || (c.Kind != ConnectionKind.Opening && c.Width >= width))
                    continue;
                Area a = floor.Areas[c.A], b = floor.Areas[c.B];
                if (a.Cells.Count == 0 || b.Cells.Count == 0 || IsPrefab(a) || IsPrefab(b))
                    continue;
                List<List<int>> from = Parts(a), to = Parts(b);
                if (from.Count > 0 && to.Count > 0 && Join(from[0], to[0], a.Id, b.Id))
                    c.Width = width;
            }
            JoinTheRest();
            return opened;
        }

        /// <summary>
        /// What a wide walker still can't get to: from the biggest part of the floor on, the nearest place he can't reach is
        /// joined to it, whatever lies between them (areas too small for him, necks where two passages meet).
        /// </summary>
        private void JoinTheRest()
        {
            List<List<int>> parts = Parts(null);
            var partOf = new Dictionary<int, int>();
            for (int k = 0; k < parts.Count; k++)
                foreach (int corner in parts[k])
                    partOf[corner] = k;
            for (int k = 0; k < parts.Count; k++)
            {
                var tried = new HashSet<int>();
                while (parts[k].Count > 0)
                {
                    ctx.ThrowIfCancelled();
                    anywhere = true;
                    int end = Way(parts[k], corner => partOf.TryGetValue(corner, out int p) && p != k && !tried.Contains(p));
                    if (end < 0)
                        break;
                    int other = partOf[end];
                    own.Clear();
                    for (int c = end; c >= 0; c = parent[c])
                        if (g.Area[c] >= 0)
                            own.Add(g.Area[c]);
                    List<int> way = Widen(parts[k], parts[other]);
                    if (way == null)
                    {
                        tried.Add(other);
                        continue;
                    }
                    way.AddRange(parts[other]);
                    parts[other].Clear();
                    foreach (int corner in way)
                    {
                        partOf[corner] = k;
                        parts[k].Add(corner);
                    }
                }
            }
            anywhere = false;
        }

        /// <summary>
        /// Where a square as wide as a passage fits in an area (null: anywhere on the floor), known by its south-west corners,
        /// split into the parts it can walk between, the biggest first.
        /// </summary>
        private List<List<int>> Parts(Area area)
        {
            int id = area != null ? area.Id : -1;
            var parts = new List<List<int>>();
            var stack = new Stack<int>();
            int mark = ++stamp;
            void From(int start)
            {
                if (seen[start] == mark || !Fits(start, id))
                    return;
                var part = new List<int>();
                seen[start] = mark;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    part.Add(c);
                    for (int d = 0; d < 4; d++)
                    {
                        int nb = g.Neighbor(c, d);
                        if (nb >= 0 && seen[nb] != mark && Fits(nb, id))
                        {
                            seen[nb] = mark;
                            stack.Push(nb);
                        }
                    }
                }
                parts.Add(part);
            }
            if (area != null)
                foreach (int start in area.Cells)
                    From(start);
            else
                for (int start = 0; start < g.Count; start++)
                    From(start);
            // (Not List.Sort: parts of the same size must keep their order.)
            for (int k = 1; k < parts.Count; k++)
                if (parts[k].Count > parts[0].Count)
                {
                    List<int> swap = parts[0];
                    parts[0] = parts[k];
                    parts[k] = swap;
                }
            return parts;
        }

        private bool Fits(int corner, int area)
        {
            int x = corner % g.Width, y = corner / g.Width;
            if (x + width > g.Width || y + width > g.Height)
                return false;
            for (int k = 0; k < width * width; k++)
            {
                int cell = corner + k % width + k / width * g.Width;
                if (!g.IsWalkable(cell) || (area >= 0 && g.Area[cell] != area))
                    return false;
            }
            return true;
        }

        private bool Join(List<int> from, List<int> to, int areaA, int areaB)
        {
            own.Clear();
            own.Add(areaA);
            own.Add(areaB);
            int mark = ++stamp;
            foreach (int corner in to)
                goal[corner] = mark;
            return Way(from, corner => goal[corner] == mark) >= 0 && Widen(from, to) != null;
        }

        /// <summary>Open floor the way may lie on: of corridors, and of the areas it goes through.</summary>
        private bool Usable(int cell) => g.IsWalkable(cell) && (anywhere || g.Area[cell] < 0 || own.Contains(g.Area[cell]));

        /// <summary>
        /// The way that is there now, one cell wide, from a part of the floor to the nearest goal: its last cell (the others
        /// follow in <see cref="parent"/>), or -1. Marks the rock near it, all that may be opened to make it wider.
        /// </summary>
        private int Way(List<int> from, Func<int, bool> isGoal)
        {
            stamp++;
            var queue = new Queue<int>();
            foreach (int corner in from)
            {
                seen[corner] = stamp;
                parent[corner] = -1;
                queue.Enqueue(corner);
            }
            while (queue.Count > 0)
            {
                int c = queue.Dequeue();
                if (isGoal(c))
                {
                    int reach = width - 1;
                    for (int step = c; step >= 0; step = parent[step])
                    {
                        int x = step % g.Width, y = step / g.Width;
                        for (int dy = -reach; dy <= reach; dy++)
                            for (int dx = -reach; dx <= reach; dx++)
                                if (g.InBounds(x + dx, y + dy))
                                    near[g.Index(x + dx, y + dy)] = stamp;
                    }
                    return c;
                }
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (nb < 0 || seen[nb] == stamp || !Usable(nb))
                        continue;
                    seen[nb] = stamp;
                    parent[nb] = c;
                    queue.Enqueue(nb);
                }
            }
            return -1;
        }

        /// <summary>
        /// Makes the way just found (<see cref="Way"/>) wide: over open floor, opening rock beside it where it has to. Returns
        /// where the wide walker goes (his corners), or null when that isn't possible.
        /// </summary>
        private List<int> Widen(List<int> from, List<int> to)
        {
            int beside = stamp;
            // The square's way: over open cells for (nearly) nothing, through rock beside the present way where it must.
            float Price(int corner)
            {
                int x = corner % g.Width, y = corner / g.Width;
                if (x + width > g.Width || y + width > g.Height)
                    return -1f;
                float sum = 0.05f;
                for (int k = 0; k < width * width; k++)
                {
                    int cell = corner + k % width + k / width * g.Width;
                    if (Usable(cell))
                        continue;
                    float rock = near[cell] == beside ? Rock(cell) : -1f;
                    if (rock < 0f)
                        return -1f;
                    sum += rock;
                }
                return sum;
            }
            stamp++;
            foreach (int corner in to)
                goal[corner] = stamp;
            open.Clear();
            foreach (int corner in from)
            {
                seen[corner] = stamp;
                parent[corner] = -1;
                cost[corner] = 0f;
                open.Push(corner, 0f);
            }
            int end = -1;
            while (open.Count > 0)
            {
                int c = open.Pop();
                if (goal[c] == stamp)
                {
                    end = c;
                    break;
                }
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (nb < 0)
                        continue;
                    float price = Price(nb);
                    if (price < 0f)
                        continue;
                    float total = cost[c] + price;
                    if (seen[nb] == stamp && total >= cost[nb] - 1e-5f)
                        continue;
                    seen[nb] = stamp;
                    parent[nb] = c;
                    cost[nb] = total;
                    open.Push(nb, total);
                }
            }
            if (end < 0)
                return null;
            var way = new List<int>();
            for (int corner = end; corner >= 0; corner = parent[corner])
            {
                way.Add(corner);
                for (int k = 0; k < width * width; k++)
                {
                    int cell = corner + k % width + k / width * g.Width;
                    if (!g.IsWalkable(cell))
                        Open(cell);
                }
            }
            return way;
        }

        /// <summary>An area too small for a wide walker anywhere: opens rock where the least is missing.</summary>
        private void Grow(Area area)
        {
            own.Clear();
            own.Add(area.Id);
            int best = -1;
            float least = float.MaxValue;
            foreach (int c in area.Cells)
                for (int k = 0; k < width * width; k++)
                {
                    int x = c % g.Width - k % width, y = c / g.Width - k / width;
                    if (x < 0 || y < 0 || x + width > g.Width || y + width > g.Height)
                        continue;
                    float price = 0f;
                    for (int n = 0; n < width * width && price >= 0f; n++)
                    {
                        int cell = g.Index(x + n % width, y + n / width);
                        if (g.IsWalkable(cell) && g.Area[cell] == area.Id)
                            continue;
                        float rock = g.IsWalkable(cell) ? -1f : Rock(cell);
                        price = rock < 0f ? -1f : price + rock;
                    }
                    if (price >= 0f && price < least)
                    {
                        least = price;
                        best = g.Index(x, y);
                    }
                }
            for (int n = 0; best >= 0 && n < width * width; n++)
            {
                int cell = best + n % width + n / width * g.Width;
                if (!g.IsWalkable(cell))
                    Open(cell, area.Id);
            }
        }

        /// <summary>What opening a rock cell costs; negative when it must stay.</summary>
        private float Rock(int cell)
        {
            if (g.Type[cell] != CellType.Solid || g.Has(cell, CellFlags.Pillar | CellFlags.Roofed))
                return -1f;
            bool edge = !g.IsCarvable(cell);
            if (edge && !IsBeyondTheEdge(cell))
                return -1f;
            bool caves = true;
            for (int d = 0; d < 4; d++)
            {
                int nb = g.Neighbor(cell, d);
                if (nb < 0)
                    continue;
                if (g.Type[nb] == CellType.Link || g.Has(nb, CellFlags.Prefab))
                    return -1f;
                if (!g.IsWalkable(nb))
                    continue;
                if (g.Type[nb] == CellType.Door && g.Has(nb, CellFlags.Secret))
                    return -1f;
                int area = g.Area[nb];
                caves &= g.Has(nb, CellFlags.Organic) && (area < 0 || own.Contains(area));
            }
            float price = JoinsNothing(cell) ? 1f : caves || JoinedNearby(cell) ? 2f : -1f;
            return edge && price > 0f ? price + 3f : price;
        }

        /// <summary>
        /// Rock right outside the floor's ground (<see cref="FloorSpec.Footprint"/>): nothing is planned there, but a passage
        /// squeezed in along the edge may grow into it. Not round a tower: its outer wall is there.
        /// </summary>
        private bool IsBeyondTheEdge(int cell)
        {
            if (floor.Spec.Style == FloorStyle.Tower)
                return false;
            int x = cell % g.Width, y = cell / g.Width, reach = width - 1;
            RectInt ground = floor.Spec.Footprint;
            return x > 0 && y > 0 && x < g.Width - 1 && y < g.Height - 1 && !ground.Contains(new Vector2Int(x, y)) &&
                   x >= ground.xMin - reach && y >= ground.yMin - reach && x < ground.xMax + reach && y < ground.yMax + reach;
        }

        /// <summary>
        /// Are the open cells beside this rock cell joined to each other already, right round it? Then opening it makes the
        /// place wider, but no new way.
        /// </summary>
        private bool JoinsNothing(int cell)
        {
            int x = cell % g.Width, y = cell / g.Width;
            int Ring(int k)
            {
                // The eight cells round it, one after the other, from the north.
                int dx = k == 0 || k == 4 ? 0 : k < 4 ? 1 : -1, dy = k == 2 || k == 6 ? 0 : k == 7 || k <= 1 ? 1 : -1;
                return g.InBounds(x + dx, y + dy) ? g.Index(x + dx, y + dy) : -1;
            }
            int sides = 0, joined = 0;
            for (int k = 0; k < 8; k += 2)
            {
                if (!g.IsWalkable(Ring(k)))
                    continue;
                sides++;
                if (g.IsWalkable(Ring(k + 1)) && g.IsWalkable(Ring((k + 2) & 7)))
                    joined++;
            }
            return sides <= 1 || sides - joined <= 1;
        }

        /// <summary>The steps from one side of a rock cell to its other sides for them to count as one place.</summary>
        private const int Nearby = 7;

        /// <summary>
        /// Can one walk between the open cells beside this rock cell in a few steps, along the way being widened? Then the
        /// cell stands next to a doorway, and opening it makes that wider.
        /// </summary>
        private bool JoinedNearby(int cell)
        {
            steps.Clear();
            int first = -1, others = 0;
            for (int d = 0; d < 4; d++)
            {
                int nb = g.Neighbor(cell, d);
                if (nb < 0 || !g.IsWalkable(nb))
                    continue;
                if (!Usable(nb))
                    return false;
                if (first < 0)
                    first = nb;
                else
                    others++;
            }
            steps.Add((first, 0));
            for (int k = 0; k < steps.Count && others > 0; k++)
            {
                (int c, int far) = steps[k];
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (nb < 0 || far == Nearby || !Usable(nb) || (g.Type[nb] == CellType.Door && g.Has(nb, CellFlags.Secret)) || steps.Exists(s => s.cell == nb))
                        continue;
                    steps.Add((nb, far + 1));
                    if (Mathf.Abs(nb % g.Width - cell % g.Width) + Mathf.Abs(nb / g.Width - cell / g.Width) == 1)
                        others--;
                }
            }
            return others == 0;
        }

        private readonly List<(int cell, int far)> steps = new List<(int, int)>();

        /// <summary>The cell becomes part of what is open beside it (a corridor before a room), or of the area named.</summary>
        private void Open(int cell, int into = -1)
        {
            int best = -1;
            for (int d = 0; d < 4; d++)
            {
                int nb = g.Neighbor(cell, d);
                if (!Usable(nb) || g.Has(nb, CellFlags.Niche) || (into >= 0 && g.Area[nb] != into))
                    continue;
                if (best < 0 || (g.Area[nb] < 0 && g.Area[best] >= 0))
                    best = nb;
            }
            int area = best >= 0 ? g.Area[best] : into;
            if (best < 0 && area < 0)
                foreach (int a in own)
                    if (area < 0 || a < area)
                        area = a;
            g.Clear(cell, CellFlags.Reserved);
            g.SetFloor(cell, area, best >= 0 ? g.Has(best, CellFlags.Organic) : area >= 0 && floor.Areas[area].Style == ZoneStyle.Cavern);
            opened++;
            if (best >= 0 && g.Has(best, CellFlags.Outdoor))
                g.Set(cell, CellFlags.Outdoor);
            if (area >= 0)
            {
                g.Clear(cell, CellFlags.Chasm);
                floor.Areas[area].Cells.Add(cell);
                return;
            }
            g.Set(cell, CellFlags.Corridor);
            int connection = best >= 0 ? g.Connection[best] : -1;
            g.Connection[cell] = connection;
            if (connection >= 0)
                floor.Connections[connection].Cells.Add(cell);
        }

        /// <summary>A room whose walls are a prefab's: they can't be moved.</summary>
        private bool IsPrefab(Area area) => area.TemplateIndex >= 0 && area.TemplateApplied && ctx.Profile.Templates[area.TemplateIndex].IsPrefab;
    }
}
