using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Galleries' magic paintings: each gallery gets a Portal connection to a pocket room elsewhere on its floor - the
    /// floor's secret room when there is one, else a dead end off the main path (a treasure room or vault first). Walking
    /// into the painting takes you there; its twin painting brings you back.
    /// </summary>
    public static class GalleryPortals
    {
        public static void Add(DungeonContext ctx, FloorLayout floor)
        {
            foreach (Area gallery in floor.Areas)
            {
                if (gallery.Role != AreaRole.Gallery || gallery.Cells.Count == 0)
                    continue;
                Area pocket = null;
                int bestScore = int.MinValue;
                foreach (Area a in floor.Areas)
                {
                    if (a == gallery || a.Cells.Count < 6 || a.AnchorIndex >= 0 || a.Kind == AreaKind.Corridor)
                        continue;
                    int score;
                    switch (a.Role)
                    {
                        case AreaRole.Secret: score = 100; break;
                        case AreaRole.Treasure:
                        case AreaRole.Vault: score = 50; break;
                        case AreaRole.None: score = 10; break;
                        default: continue;
                    }
                    if (a.IsLeaf)
                        score += 20;
                    if (a.OnMainPath)
                        score -= 40;
                    score += Mathf.RoundToInt((a.Center - gallery.Center).magnitude * 0.1f);   // farther is better
                    if (score > bestScore)
                    {
                        bestScore = score;
                        pocket = a;
                    }
                }
                if (pocket == null || floor.FindConnection(gallery.Id, pocket.Id) != null)
                    continue;
                int ca = WallCell(floor, gallery), cb = WallCell(floor, pocket);
                if (ca < 0 || cb < 0)
                    continue;
                Connection c = floor.AddConnection(gallery.Id, pocket.Id, ConnectionKind.Portal);
                c.Forced = true;
                c.IsLoop = true;
                c.Routed = true;
                c.DoorA = ca;
                c.DoorB = cb;
            }
        }

        /// <summary>A walkable cell against a wall, away from doors, landings and other paintings (where a painting hangs).</summary>
        private static int WallCell(FloorLayout floor, Area area)
        {
            TileGrid g = floor.Grid;
            int best = -1;
            float bestScore = float.MinValue;
            foreach (int c in area.Cells)
            {
                if (g.Type[c] != CellType.Floor || g.Has(c, CellFlags.Landing | CellFlags.Pit | CellFlags.NoCeiling) || floor.NearJump(c, 2))
                    continue;
                bool wall = false, door = false;
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (g.IsRock(nb))
                        wall = true;
                    if (nb >= 0 && (g.Type[nb] == CellType.Door || g.Type[nb] == CellType.Link))
                        door = true;
                }
                if (!wall || door)
                    continue;
                // Prefer the middle of a wall, away from the room's centre... and its corners.
                float score = -(g.Center(c) - area.Center).sqrMagnitude * 0.01f + g.WalkableNeighbors(c);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = c;
                }
            }
            return best;
        }
    }

    /// <summary>
    /// Niches in the walls of built corridors, one cell deep: statues, urns and candles stand in them (the props placed at
    /// Niche), so a long corridor is more than a bare passage. They are cut into straight stretches with solid rock all
    /// round, mostly in facing pairs, evenly spaced. Own random stream. See <see cref="ConnectionSettings.nicheChance"/>.
    /// </summary>
    public static class CorridorNiches
    {
        public static void Add(DungeonContext ctx, FloorLayout floor)
        {
            ConnectionSettings s = ctx.Profile.Connections;
            if (s.nicheChance <= 0f)
                return;
            TileGrid g = floor.Grid;
            DungeonRandom rng = ctx.Random("Niches", floor.Index);
            int spacing = Mathf.Max(3, s.nicheSpacing);
            foreach (Connection c in floor.Connections)
            {
                if (c.Failed || c.Kind != ConnectionKind.Corridor || c.Cells.Count < 7 || !rng.Chance(s.nicheChance))
                    continue;
                // The way itself: consecutive cells (its widening and second door leaves come after).
                var way = new List<int>();
                foreach (int cell in c.Cells)
                {
                    if (way.Count > 0 && !Beside(g, way[way.Count - 1], cell))
                        break;
                    way.Add(cell);
                }
                bool pairs = rng.Chance(0.7f);
                int from = rng.Range(2, 2 + spacing);
                for (int k = from; k < way.Count - 2; k++)
                {
                    int dx = g.X(way[k]) - g.X(way[k - 1]), dy = g.Y(way[k]) - g.Y(way[k - 1]);
                    if (g.X(way[k + 1]) - g.X(way[k]) != dx || g.Y(way[k + 1]) - g.Y(way[k]) != dy)
                        continue;   // a bend
                    Dir4 ahead = Dir4Util.FromDelta(dx, dy);
                    int left = Wall(g, c, way[k], ahead.Left()), right = Wall(g, c, way[k], ahead.Right());
                    if (pairs ? left < 0 || right < 0 : left < 0 && right < 0)
                        continue;
                    if (pairs || right < 0 || (left >= 0 && rng.Chance(0.5f)))
                        Cut(g, c, left);
                    if (pairs || left < 0 || !g.Has(left, CellFlags.Niche))
                        Cut(g, c, right);
                    k += spacing - 1;
                }
            }
        }

        private static bool Beside(TileGrid g, int a, int b) => Mathf.Abs(g.X(a) - g.X(b)) + Mathf.Abs(g.Y(a) - g.Y(b)) == 1;

        /// <summary>The wall cell on one side of a corridor cell (across its width) that can take a niche, or -1.</summary>
        private static int Wall(TileGrid g, Connection c, int cell, Dir4 side)
        {
            for (int across = 0; across < 3; across++)
            {
                if (cell < 0 || g.Type[cell] != CellType.Floor || g.Area[cell] >= 0 || g.Connection[cell] != c.Id ||
                    g.Has(cell, CellFlags.Organic | CellFlags.Rubble | CellFlags.Chasm | CellFlags.Landing))
                    return -1;
                int next = g.Neighbor(cell, (int)side);
                if (next < 0)
                    return -1;
                if (g.Type[next] != CellType.Solid)
                {
                    cell = next;
                    continue;
                }
                // Rock all round it, but for the corridor in front.
                if (!g.IsCarvable(next) || g.Has(next, CellFlags.Pillar | CellFlags.Chasm | CellFlags.Roofed))
                    return -1;
                Vector2Int o = side.Delta(), r = side.Right().Delta();
                for (int d = 0; d <= 1; d++)
                    for (int t = -1; t <= 1; t++)
                    {
                        if (d == 0 && t == 0)
                            continue;
                        int x = g.X(next) + o.x * d + r.x * t, y = g.Y(next) + o.y * d + r.y * t;
                        if (!g.InBounds(x, y) || !g.IsRock(g.Index(x, y)) || g.Has(g.Index(x, y), CellFlags.Pillar))
                            return -1;
                    }
                return next;
            }
            return -1;
        }

        private static void Cut(TileGrid g, Connection c, int cell)
        {
            if (cell < 0)
                return;
            g.SetFloor(cell, -1, false);
            g.Connection[cell] = c.Id;
            g.Set(cell, CellFlags.Corridor | CellFlags.Niche);
            c.Cells.Add(cell);
        }
    }

    /// <summary>
    /// How deep each chasm cell drops (stored as the cell's floor height, negative): as far as the space under it allows
    /// - above the ceiling of the floor below where that floor is open there, down to that floor's base where it is rock,
    /// and far down on the last floor. Next to a cell with a room below, or near a bridge over one, a chasm is no deeper than
    /// that room allows: its bottom slopes between neighbouring cells, and must not come through a ceiling on the way.
    /// Runs after every floor's heights are known.
    /// </summary>
    public static class ChasmDepth
    {
        public const float LastFloorDepth = 26f;

        public static void Apply(DungeonContext ctx)
        {
            List<FloorLayout> floors = ctx.Layout.Floors;
            for (int f = 0; f < floors.Count; f++)
            {
                FloorLayout floor = floors[f];
                if (!floor.Spec.Style.HasChasm())
                    continue;
                TileGrid g = floor.Grid;
                FloorLayout below = f + 1 < floors.Count ? floors[f + 1] : null;
                if (below == null)
                {
                    for (int i = 0; i < g.Count; i++)
                        if (g.IsChasm(i))
                            g.FloorHeight[i] = -LastFloorDepth;
                    continue;
                }
                float drop = floor.Spec.BaseY - below.Spec.BaseY;
                // As deep as each cell over the chasm (open, or with a bridge) may drop by itself.
                var own = new float[g.Count];
                for (int i = 0; i < g.Count; i++)
                    own[i] = g.IsChasm(i) || g.IsBridge(i) ? Mathf.Min(-1.2f, Limit(below.Grid, i, drop) - drop) : float.MinValue;
                for (int i = 0; i < g.Count; i++)
                {
                    if (!g.IsChasm(i))
                        continue;
                    int x = g.X(i), y = g.Y(i);
                    float bottom = own[i];
                    for (int dy = -BridgeReach; dy <= BridgeReach; dy++)
                        for (int dx = -BridgeReach; dx <= BridgeReach; dx++)
                        {
                            if (!g.InBounds(x + dx, y + dy))
                                continue;
                            int o = g.Index(x + dx, y + dy);
                            if ((Mathf.Abs(dx) <= 1 && Mathf.Abs(dy) <= 1) || g.IsBridge(o))
                                bottom = Mathf.Max(bottom, own[o]);
                        }
                    g.FloorHeight[i] = bottom;
                }
            }
        }

        /// <summary>How far from a bridge the mesher looks for the bottom under it (cells).</summary>
        private const int BridgeReach = 3;

        /// <summary>The lowest a chasm may reach over a cell of the floor below (meters above that floor's base).</summary>
        private static float Limit(TileGrid below, int i, float drop)
        {
            if (below.Type[i] == CellType.Link)
                return drop - 0.6f;                         // a stair well below: stay shallow
            if (below.Type[i] != CellType.Solid || below.IsChasm(i))
                return below.CeilingHeight[i] + 0.4f;       // open air below: stay above its ceiling
            return 0.3f;                                    // rock below: down to that floor's level
        }

    }
}
