using System.Collections.Generic;
using ProceduralCommon;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Stage 4. Looks at the whole dungeon as one graph (areas joined by connections, stairs and one-way drops) and
    /// works out its structure: the main path from the entrance to the exit, how deep and how far along that path
    /// every area is, which areas are dead ends and hubs. Then it gives areas their roles by the profile's rules -
    /// required roles first, each placed in the area that best fits its constraints (floor, progress, dead end /
    /// main path / hub, size, style) - and assigns templates for roles that have them. The built rooms that are left get
    /// an everyday purpose (<see cref="RoomPurposes"/>).
    /// </summary>
    public sealed class RolesStage : IDungeonStage
    {
        public string Name => "Roles and main path";

        private sealed class Graph
        {
            public readonly List<AreaRef> Nodes = new List<AreaRef>();
            public readonly Dictionary<long, int> Index = new Dictionary<long, int>();
            public readonly List<List<(int to, float cost, int conn, int link)>> Edges = new List<List<(int, float, int, int)>>();

            public int Id(int floor, int area) => Index[((long)floor << 32) | (uint)area];
        }

        public void Run(DungeonContext ctx)
        {
            DungeonLayout layout = ctx.Layout;
            Graph graph = BuildGraph(layout);

            // Entrance and exit.
            FloorLayout first = layout.Floors[0], last = layout.Floors[layout.Floors.Count - 1];
            layout.Entrance = new AreaRef(0, first.ArrivalArea);
            layout.Exit = new AreaRef(last.Index, last.DepartureArea);
            if (!layout.Entrance.IsValid || !layout.Exit.IsValid)
                ctx.Fail("Entrance or exit area missing.");

            int start = graph.Id(0, layout.Entrance.Area);
            int goal = graph.Id(last.Index, layout.Exit.Area);

            // Depth (hops from the entrance, following one-way drops only downwards).
            var depth = Bfs(graph, start, true);
            for (int i = 0; i < graph.Nodes.Count; i++)
                layout.GetArea(graph.Nodes[i]).Depth = depth[i];

            // Main path: cheapest walk entrance -> exit (drops allowed but discouraged).
            List<int> path = ShortestPath(graph, start, goal);
            if (path == null)
                ctx.Fail("The exit can't be reached from the entrance.");
            layout.MainPath.Clear();
            for (int k = 0; k < path.Count; k++)
            {
                AreaRef r = graph.Nodes[path[k]];
                layout.MainPath.Add(r);
                Area a = layout.GetArea(r);
                a.OnMainPath = true;
                a.Progress = path.Count > 1 ? k / (float)(path.Count - 1) : 0f;
                if (k > 0)
                {
                    AreaRef prev = graph.Nodes[path[k - 1]];
                    if (prev.Floor == r.Floor)
                    {
                        Connection c = layout.Floors[r.Floor].FindConnection(prev.Area, r.Area);
                        if (c != null)
                            c.OnMainPath = true;
                    }
                    else
                    {
                        foreach (VerticalLink link in layout.Links)
                            if (link.UpperFloor == prev.Floor && link.UpperArea == prev.Area && link.LowerArea == r.Area)
                                link.OnMainPath = true;
                    }
                }
            }

            // Branches: progress and depth of the main-path area they hang from.
            var branch = new int[graph.Nodes.Count];
            var origin = new int[graph.Nodes.Count];
            for (int i = 0; i < branch.Length; i++)
            {
                branch[i] = -1;
                origin[i] = -1;
            }
            var queue = new Queue<int>();
            foreach (int p in path)
            {
                branch[p] = 0;
                origin[p] = p;
                queue.Enqueue(p);
            }
            while (queue.Count > 0)
            {
                int a = queue.Dequeue();
                foreach (var e in graph.Edges[a])
                {
                    if (branch[e.to] >= 0)
                        continue;
                    branch[e.to] = branch[a] + 1;
                    origin[e.to] = origin[a];
                    queue.Enqueue(e.to);
                }
            }
            for (int i = 0; i < graph.Nodes.Count; i++)
            {
                Area a = layout.GetArea(graph.Nodes[i]);
                a.BranchDepth = Mathf.Max(0, branch[i]);
                if (!a.OnMainPath && origin[i] >= 0)
                    a.Progress = layout.GetArea(graph.Nodes[origin[i]]).Progress;
                int degree = graph.Edges[i].Count;
                a.IsLeaf = degree <= 1;
                a.IsHub = degree >= 3;
                a.Difficulty = layout.Floors[a.Floor].Spec.Difficulty * (0.75f + 0.5f * a.Progress);
            }

            AssignRoles(ctx, graph);
            RoomPurposes.Assign(ctx);
        }

        private static Graph BuildGraph(DungeonLayout layout)
        {
            var g = new Graph();
            foreach (FloorLayout f in layout.Floors)
            {
                foreach (Area a in f.Areas)
                {
                    g.Index[((long)f.Index << 32) | (uint)a.Id] = g.Nodes.Count;
                    g.Nodes.Add(new AreaRef(f.Index, a.Id));
                    g.Edges.Add(new List<(int, float, int, int)>());
                }
            }
            foreach (FloorLayout f in layout.Floors)
            {
                foreach (Connection c in f.Connections)
                {
                    if (c.Failed)
                        continue;
                    int a = g.Id(f.Index, c.A), b = g.Id(f.Index, c.B);
                    float cost = 1f + c.EstimatedCost * 0.05f;
                    g.Edges[a].Add((b, cost, c.Id, -1));
                    g.Edges[b].Add((a, cost, c.Id, -1));
                }
            }
            foreach (VerticalLink link in layout.Links)
            {
                int up = g.Id(link.UpperFloor, link.UpperArea), down = g.Id(link.LowerFloor, link.LowerArea);
                if (link.Kind == LinkKind.Drop)
                {
                    g.Edges[up].Add((down, 4f, -1, link.Id));
                }
                else
                {
                    // Climbing is slow: the main path prefers stairs.
                    float cost = link.Kind == LinkKind.Climb ? 6f : 1f;
                    g.Edges[up].Add((down, cost, -1, link.Id));
                    g.Edges[down].Add((up, cost, -1, link.Id));
                }
            }
            return g;
        }

        private static int[] Bfs(Graph g, int start, bool directed)
        {
            var dist = new int[g.Nodes.Count];
            for (int i = 0; i < dist.Length; i++)
                dist[i] = -1;
            dist[start] = 0;
            var q = new Queue<int>();
            q.Enqueue(start);
            while (q.Count > 0)
            {
                int a = q.Dequeue();
                foreach (var e in g.Edges[a])
                {
                    if (dist[e.to] >= 0)
                        continue;
                    dist[e.to] = dist[a] + 1;
                    q.Enqueue(e.to);
                }
            }
            return dist;
        }

        private static List<int> ShortestPath(Graph g, int start, int goal)
        {
            int n = g.Nodes.Count;
            var dist = new float[n];
            var prev = new int[n];
            for (int i = 0; i < n; i++)
            {
                dist[i] = float.MaxValue;
                prev[i] = -1;
            }
            dist[start] = 0f;
            var heap = new BinaryHeap<int>();
            heap.Push(start, 0f);
            while (heap.Count > 0)
            {
                int a = heap.Pop(out float d);
                if (d > dist[a])
                    continue;
                if (a == goal)
                    break;
                foreach (var e in g.Edges[a])
                {
                    float nd = d + e.cost;
                    if (nd < dist[e.to])
                    {
                        dist[e.to] = nd;
                        prev[e.to] = a;
                        heap.Push(e.to, nd);
                    }
                }
            }
            if (dist[goal] == float.MaxValue)
                return null;
            var path = new List<int>();
            for (int v = goal; v >= 0; v = prev[v])
                path.Add(v);
            path.Reverse();
            return path;
        }

        // ------------------------------------------------------------------ roles

        private static void AssignRoles(DungeonContext ctx, Graph graph)
        {
            DungeonLayout layout = ctx.Layout;
            CompiledProfile p = ctx.Profile;
            DungeonRandom rng = ctx.Random("Roles");
            int lastFloor = layout.Floors.Count - 1;

            // Required rules first, otherwise in the order of the list.
            var rules = new List<RoleRuleInfo>(p.Roles.Count);
            rules.AddRange(p.Roles.FindAll(r => r.Required));
            rules.AddRange(p.Roles.FindAll(r => !r.Required));
            var spaces = new TemplateSpace[layout.Floors.Count];

            foreach (RoleRuleInfo rule in rules)
            {
                int total = 0;
                for (int f = 0; f < layout.Floors.Count; f++)
                {
                    if (rule.LastFloorOnly && f != lastFloor)
                        continue;
                    if (f < rule.MinFloor || (rule.MaxFloor >= 0 && f > rule.MaxFloor))
                        continue;
                    if (rule.MaxTotal >= 0 && total >= rule.MaxTotal)
                        break;

                    int count = rule.PerFloor.Random(rng);
                    if (rule.Required)
                        count = Mathf.Max(1, count);
                    else if (!rng.Chance(rule.Chance))
                        count = 0;
                    if (rule.MaxTotal >= 0)
                        count = Mathf.Min(count, rule.MaxTotal - total);

                    FloorLayout floor = layout.Floors[f];
                    TemplateSpace space = rule.Templates.Length == 0 ? null : spaces[f] ??= new TemplateSpace(floor, p.PassageCells);
                    for (int k = 0; k < count; k++)
                    {
                        Area area = Choose(ctx, floor, rule, space, rng, 0);
                        if (area == null && rule.Required)
                            for (int relax = 1; relax <= 4 && area == null; relax++)
                                area = Choose(ctx, floor, rule, space, rng, relax);
                        if (area == null)
                        {
                            if (rule.Required)
                                ctx.Fail($"Required role '{rule.Name}' has no suitable area on floor {f}.");
                            break;
                        }
                        if (!TakeTemplate(ctx, floor, area, rule, space, rng) && rule.Size == SizePreference.Large)
                            Grow(floor, area, Mathf.Max(rule.MinCells, rule.Placement == RolePlacement.EndOfMainPath ? BossCells : HallCells));
                        spaces[f]?.Forget();
                        Give(floor, area, rule);
                        total++;
                    }
                }
                if (rule.Required && total == 0)
                    ctx.Fail($"Required role '{rule.Name}' was not placed (check its floor limits).");
            }
        }

        /// <summary>The cells a boss's room, and the other rooms that ask for a large one (arenas, throne rooms), try to have.</summary>
        private const int BossCells = 72, HallCells = 56;
        /// <summary>
        /// The rock a growing room leaves between itself and everything else: room for a passage and its walls - or, where
        /// that is not to be had, just the wall.
        /// </summary>
        private const int GrowMargin = 3, TightMargin = 1;

        /// <summary>
        /// Lets a small room grow into the rock around it until it has <paramref name="target"/> cells: a boss deserves a
        /// hall. The room is stretched, row by row, in the direction that keeps it closest to square, so it keeps its shape.
        /// Only plain built rooms grow (no templates, no pillared halls, no caves), and only before the passages are carved.
        /// </summary>
        private static void Grow(FloorLayout floor, Area area, int target)
        {
            TileGrid g = floor.Grid;
            if (area.Cells.Count >= target || area.Fixed || area.TemplateIndex >= 0 || area.Kind != AreaKind.Room || area.Style == ZoneStyle.Cavern)
                return;
            RectInt b = area.Bounds;
            for (int y = b.yMin; y < b.yMax; y++)
                for (int x = b.xMin; x < b.xMax; x++)
                    if (g.Has(g.Index(x, y), CellFlags.Pillar | CellFlags.Roofed | CellFlags.Outdoor | CellFlags.Chasm | CellFlags.Organic))
                        return;

            var added = new List<int>();
            int margin = GrowMargin;
            while (area.Cells.Count < target)
            {
                // Along the shorter side first; the other way when there is no room.
                b = area.Bounds;
                bool tallFirst = b.height <= b.width, grown = false;
                for (int turn = 0; turn < 4 && !grown; turn++)
                {
                    bool tall = turn < 2 == tallFirst;
                    if (tall ? b.height >= b.width * 2 : b.width >= b.height * 2)
                        continue;
                    Dir4 d = tall ? (turn % 2 == 0 ? Dir4.North : Dir4.South) : (turn % 2 == 0 ? Dir4.East : Dir4.West);
                    grown = Stretch(floor, area, d, margin, added);
                }
                if (!grown)
                {
                    if (margin == TightMargin)
                        return;
                    margin = TightMargin;
                    continue;
                }
                foreach (int c in added)
                {
                    g.SetFloor(c, area.Id, false);
                    area.Cells.Add(c);
                }
                area.RecomputeBounds(g);
            }
        }

        /// <summary>The cells a room gains when its half towards <paramref name="d"/> moves out by one cell; false if something is in the way.</summary>
        private static bool Stretch(FloorLayout floor, Area area, Dir4 d, int margin, List<int> added)
        {
            TileGrid g = floor.Grid;
            RectInt b = area.Bounds, inside = floor.Spec.Footprint;
            Vector2Int step = d.Delta();
            int middle = d.IsVertical() ? b.yMin + (b.height - 1) / 2 : b.xMin + (b.width - 1) / 2;
            added.Clear();
            foreach (int c in area.Cells)
            {
                int x = g.X(c), y = g.Y(c), at = d.IsVertical() ? y : x;
                if ((step.x + step.y > 0) ? at < middle : at > middle)
                    continue;   // (the half that stays)
                int nx = x + step.x, ny = y + step.y;
                if (!g.InBounds(nx, ny))
                    return false;
                int n = g.Index(nx, ny);
                if (g.Area[n] == area.Id && g.IsWalkable(n))
                    continue;
                if (!g.IsCarvable(n) || !g.IsRock(n) || !inside.Contains(new Vector2Int(nx, ny)))
                    return false;
                for (int oy = -margin; oy <= margin; oy++)
                    for (int ox = -margin; ox <= margin; ox++)
                    {
                        if (!g.InBounds(nx + ox, ny + oy))
                            continue;
                        int o = g.Index(nx + ox, ny + oy);
                        if (g.Type[o] != CellType.Solid && g.Area[o] != area.Id)
                            return false;
                    }
                added.Add(n);
            }
            return added.Count > 0;
        }

        /// <summary>How many of the main path's last rooms may become "the end of the main path".</summary>
        private const int EndRooms = 6;

        /// <summary>How much better a room is when one of the rule's templates has a place in it.</summary>
        private const float TemplateBonus = 6f;

        /// <summary>Best free area for a rule. <paramref name="relax"/> drops constraints: 1 progress, 2 placement, 3 style, 4 size.</summary>
        private static Area Choose(DungeonContext ctx, FloorLayout floor, RoleRuleInfo rule, TemplateSpace space, DungeonRandom rng, int relax)
        {
            float averageCells = 0f;
            int counted = 0;
            foreach (Area a in floor.Areas)
                if (a.AnchorIndex < 0)
                {
                    averageCells += a.Cells.Count;
                    counted++;
                }
            averageCells = counted > 0 ? averageCells / counted : 1f;

            // The layout's suggestion (a den's great cavern for the boss, a plaza for an arena...) comes first.
            foreach (Area a in floor.Areas)
            {
                if (a.Hint != rule.Role || !Free(a) || (relax < 3 && !rule.Styles.Contains(a.Style)) || (relax < 4 && a.TemplateIndex < 0 && a.Cells.Count < rule.MinCells))
                    continue;
                if (rule.Placement == RolePlacement.EndOfMainPath && !a.OnMainPath && relax < 2)
                    continue;
                return a;
            }

            // End of the main path: one of the last free main-path areas before the floor's departure - the grandest of
            // them, and the later the better: a boss holds court in the hall before the exit, not in the closet beside it.
            if (rule.Placement == RolePlacement.EndOfMainPath && relax < 2)
            {
                var ends = new List<Area>();
                foreach (Area a in floor.Areas)
                {
                    if (!Free(a) || !a.OnMainPath)
                        continue;
                    if (relax < 3 && !rule.Styles.Contains(a.Style))
                        continue;
                    if (relax < 4 && a.Cells.Count < rule.MinCells)
                        continue;
                    ends.Add(a);
                }
                ends.Sort((a, b) => a.Progress != b.Progress ? b.Progress.CompareTo(a.Progress) : a.Id.CompareTo(b.Id));
                Area bestEnd = null;
                float bestEndScore = 0f;
                for (int k = 0; k < ends.Count && k < EndRooms; k++)
                {
                    if (k > 0 && ends[k].Progress < 0.5f * (1f + ends[0].Progress) - 0.25f)
                        break;   // (too far from the end)
                    float score = Mathf.Min(ends[k].Cells.Count / Mathf.Max(1f, averageCells), 4f) * Mathf.Pow(0.8f, k);
                    if (HasPlace(ctx, ends[k], rule, space))
                        score *= TemplateBonus;
                    if (bestEnd == null || score > bestEndScore)
                    {
                        bestEnd = ends[k];
                        bestEndScore = score;
                    }
                }
                if (bestEnd != null || relax < 1)
                    return bestEnd;
            }

            Area best = null;
            float bestScore = 0f;
            foreach (Area a in floor.Areas)
            {
                if (!Free(a))
                    continue;
                if (relax < 1 && !rule.Progress.Contains(a.Progress))
                    continue;
                if (relax < 2 && !PlacementFits(rule.Placement, a))
                    continue;
                if (relax < 3 && !rule.Styles.Contains(a.Style))
                    continue;
                if (relax < 4 && a.Cells.Count < rule.MinCells)
                    continue;

                float ratio = a.Cells.Count / Mathf.Max(1f, averageCells);
                float sizeScore;
                switch (rule.Size)
                {
                    case SizePreference.Large: sizeScore = ratio * ratio; break;
                    case SizePreference.Small: sizeScore = 1f / Mathf.Max(0.2f, ratio * ratio); break;
                    case SizePreference.Medium: sizeScore = 1f / (1f + Mathf.Abs(Mathf.Log(Mathf.Max(0.05f, ratio)))); break;
                    default: sizeScore = 1f; break;
                }
                // A shrine or a fountain in a closet only when there is nothing better (treasure and secrets may hide in one).
                if (rule.MinCells <= 0 && a.Cells.Count < 16 && rule.Size != SizePreference.Small && rule.Role != AreaRole.Treasure && rule.Role != AreaRole.Secret)
                    sizeScore *= 0.25f;
                float score = Mathf.Max(0.001f, rule.Weight) * sizeScore * (0.6f + 0.8f * rng.Value());
                if (HasPlace(ctx, a, rule, space))
                    score *= TemplateBonus;
                // A room with a hidden room needs a dead end beside it to hide (wine cellars).
                if (rule.HiddenRoom && HideCandidate(floor, a) != null)
                    score *= 8f;
                if (best == null || score > bestScore)
                {
                    best = a;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>
        /// A neighbouring dead end off the main path (joined by a corridor or door) becomes a hidden room: its passage gets a
        /// secret door, which a lever in <paramref name="area"/> opens (placed by the Population stage).
        /// </summary>
        private static void HideNeighbour(FloorLayout floor, Area area)
        {
            Connection best = HideCandidate(floor, area);
            if (best == null)
                return;
            best.Kind = ConnectionKind.Secret;
            Area hidden = floor.Areas[best.Other(area.Id)];
            if (hidden.Role == AreaRole.None)
            {
                // A secret room: the secret door ends up on this room's side, where the lever is.
                hidden.Role = AreaRole.Secret;
                hidden.Tag = "Hidden";
            }
        }

        /// <summary>The passage to the smallest neighbouring dead end that could be hidden behind <paramref name="area"/>, or null.</summary>
        private static Connection HideCandidate(FloorLayout floor, Area area)
        {
            Connection best = null;
            foreach (int id in area.Connections)
            {
                Connection c = floor.Connections[id];
                Area other = floor.Areas[c.Other(area.Id)];
                if (c.Failed || c.OnMainPath || other.OnMainPath || other.AnchorIndex >= 0 || other.Kind == AreaKind.Corridor)
                    continue;
                if (c.Kind != ConnectionKind.Corridor && c.Kind != ConnectionKind.Door)
                    continue;
                if (other.Style == ZoneStyle.Cavern || area.Style == ZoneStyle.Cavern)
                    continue;
                // A dead end (its only way in is this one) makes a true hidden room.
                if (floor.Degree(other.Id) > 1)
                    continue;
                if (best == null || floor.Areas[best.Other(area.Id)].Cells.Count > other.Cells.Count)
                    best = c;
            }
            return best;
        }

        /// <summary>An area that may take a role: no role yet, not an anchor, not a gallery (catacomb corridors).</summary>
        private static bool Free(Area a) => a.Role == AreaRole.None && a.AnchorIndex < 0 && a.Cells.Count > 0 && a.Kind != AreaKind.Corridor;

        private static bool PlacementFits(RolePlacement placement, Area a)
        {
            switch (placement)
            {
                case RolePlacement.Leaf: return a.IsLeaf;
                case RolePlacement.OnMainPath: return a.OnMainPath;
                case RolePlacement.OffMainPath: return !a.OnMainPath;
                case RolePlacement.Hub: return a.IsHub;
                case RolePlacement.EndOfMainPath: return a.OnMainPath;
                default: return true;
            }
        }

        private static void Give(FloorLayout floor, Area area, RoleRuleInfo rule)
        {
            area.Role = rule.Role;
            // What the layout made the place stays true with a role: the lair of the dragon is a den also when it is the
            // boss room, a plaza is a plaza with a shrine on it. Only the rule's own tag takes its place - and a "building"
            // that got a role has its use.
            if (!string.IsNullOrEmpty(rule.Tag))
                area.Tag = rule.Tag;
            else if (rule.Role == AreaRole.Custom)
                area.Tag = rule.Name;
            else if (area.Tag == RoomPurposes.Building)
                area.Tag = "";
            if (rule.CeilingHeight > 0f)
                area.CeilingHeight = rule.CeilingHeight;
            area.Vaulted |= rule.Vaulted;

            if (rule.HiddenRoom)
                HideNeighbour(floor, area);

            if (rule.SecretEntrance && !area.OnMainPath)
            {
                foreach (int id in area.Connections)
                {
                    Connection c = floor.Connections[id];
                    Area other = floor.Areas[c.Other(area.Id)];
                    bool built = area.Style != ZoneStyle.Cavern && other.Style != ZoneStyle.Cavern;
                    if (built && (c.Kind == ConnectionKind.Corridor || c.Kind == ConnectionKind.Door))
                        c.Kind = ConnectionKind.Secret;
                }
            }
        }

        // ------------------------------------------------------------------ painted rooms

        /// <summary>Has one of the rule's templates a place in this room, or around it?</summary>
        private static bool HasPlace(DungeonContext ctx, Area area, RoleRuleInfo rule, TemplateSpace space)
        {
            foreach (int t in rule.Templates)
                if (ctx.Profile.Templates[t].Weight > 0f && space.Find(area, ctx.Profile.Templates[t], null))
                    return true;
            return false;
        }

        /// <summary>
        /// One of the rule's templates for the room, among those with a place in it; the room gains the cells it needs. The Carve
        /// stage builds it (FitTemplates).
        /// </summary>
        private static bool TakeTemplate(DungeonContext ctx, FloorLayout floor, Area area, RoleRuleInfo rule, TemplateSpace space, DungeonRandom rng)
        {
            if (rule.Templates.Length == 0)
                return false;
            var fitting = new List<TemplateInfo>();
            var weights = new List<float>();
            foreach (int t in rule.Templates)
            {
                TemplateInfo info = ctx.Profile.Templates[t];
                if (space.Find(area, info, null))
                {
                    fitting.Add(info);
                    weights.Add(info.Weight);
                }
            }
            int pick = rng.WeightedIndex(weights);
            if (pick < 0)
                return false;
            var gained = new List<int>();
            space.Find(area, fitting[pick], gained);
            foreach (int c in gained)
            {
                floor.Grid.SetFloor(c, area.Id, false);
                area.Cells.Add(c);
            }
            if (gained.Count > 0)
                area.RecomputeBounds(floor.Grid);
            area.TemplateIndex = fitting[pick].Index;
            area.TemplateOrigin = space.Place;
            return true;
        }
    }
}
