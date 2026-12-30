using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Stage 6. Checks that the carved dungeon is really traversable and repairs what it can: flood fill from each
    /// floor's arrival; any unreachable area gets a passage carved to the reachable part (up to a limit); doors that
    /// ended up without walls on both sides become open archways; every stair and drop must have walkable, reachable
    /// landings; the entrance, exit and main path must exist. Anything it can't fix fails the attempt (the pipeline
    /// retries with another seed).
    /// </summary>
    public sealed class ValidateStage : IDungeonStage
    {
        public string Name => "Validate and repair";

        public void Run(DungeonContext ctx)
        {
            DungeonLayout layout = ctx.Layout;
            ctx.ForEachFloor(floor => ValidateFloor(ctx, floor));

            foreach (VerticalLink link in layout.Links)
            {
                FloorLayout up = layout.Floors[link.UpperFloor], down = layout.Floors[link.LowerFloor];
                int upCell = up.Grid.Index(link.UpperLanding), downCell = down.Grid.Index(link.LowerLanding);
                if (!up.Grid.IsWalkable(upCell) || !down.Grid.IsWalkable(downCell))
                    ctx.Fail($"{link} has a blocked landing.");
            }

            if (layout.MainPath.Count < 2)
                ctx.Fail("No main path.");
            Area entrance = layout.EntranceArea, exit = layout.ExitArea;
            if (entrance == null || entrance.Cells.Count < 9)
                ctx.Fail("The entrance room is too small.");
            if (exit == null || exit.Cells.Count < 9)
                ctx.Fail("The exit room is too small.");
        }

        private static void ValidateFloor(DungeonContext ctx, FloorLayout floor)
        {
            TileGrid g = floor.Grid;
            ValidationSettings vs = ctx.Profile.Validation;
            if (floor.ArrivalCell < 0 || !g.IsWalkable(floor.ArrivalCell))
                ctx.Fail($"Floor {floor.Index}: the arrival cell isn't walkable.");

            FixDoors(g);

            CorridorRouter router = null;
            int repairs = 0;
            while (true)
            {
                int[] reach = floor.Flood(floor.ArrivalCell);
                Area unreachable = null;
                foreach (Area a in floor.Areas)
                {
                    if (a.Cells.Count == 0)
                        continue;
                    bool reached = false;
                    foreach (int c in a.Cells)
                        if (reach[c] >= 0)
                        {
                            reached = true;
                            break;
                        }
                    if (!reached)
                    {
                        unreachable = a;
                        break;
                    }
                }
                if (unreachable == null)
                    break;

                if (!vs.repairUnreachable || repairs >= vs.maxRepairsPerFloor)
                    ctx.Fail($"Floor {floor.Index}: {unreachable} can't be reached.");

                router = router ?? new CorridorRouter(ctx, floor);
                Connection fix = router.RouteToReached(unreachable, cell => reach[cell] >= 0);
                if (fix == null)
                    ctx.Fail($"Floor {floor.Index}: {unreachable} can't be reached and no passage could be carved.");
                repairs++;
                ctx.Warn($"Floor {floor.Index}: repaired access to {unreachable} ({fix.Cells.Count} cells carved).");
            }

            if (JoinCutOffParts(floor, out bool filled))
                repairs++;
            if (filled && repairs == 0)
                LayoutUtil.RebuildAreaCells(floor);
            if (repairs > 0)
            {
                LayoutUtil.RebuildAreaCells(floor);
                new TightSpots(ctx, floor).Run();
                CarveStage.RecordIncidentalOpenings(floor);
                FixDoors(g);
                LayoutUtil.RebuildAreaCells(floor);
                HeightPass.Apply(ctx, floor, ctx.Random("Carve", floor.Index));
                if (floor.Spec.Style.HasChasm())
                    ChasmDepth.Apply(ctx);
            }

            if (floor.DepartureCell >= 0 && !g.IsWalkable(floor.DepartureCell))
                ctx.Fail($"Floor {floor.Index}: the departure cell isn't walkable.");
        }

        /// <summary>The largest part of a room that is filled up when it is cut off (cells, or as a share of the room).</summary>
        private const int SmallPart = 11;
        private const float SmallShare = 0.35f;

        /// <summary>
        /// A stair shaft that goes through a room can cut a part of it off. A small part becomes rock again; a big one is
        /// joined to the rest by a way round the shaft. Returns whether anything was carved.
        /// </summary>
        private static bool JoinCutOffParts(FloorLayout floor, out bool filled)
        {
            TileGrid g = floor.Grid;
            filled = false;
            bool carved = false;
            int[] reach = floor.Flood(floor.ArrivalCell);
            for (int i = 0; i < g.Count; i++)
            {
                if (reach[i] >= 0 || !g.IsWalkable(i) || g.Area[i] < 0)
                    continue;
                Area area = floor.Areas[g.Area[i]];
                bool keep = area.Fixed;
                var part = new List<int>();
                int[] own = Flood(g, i);
                for (int c = 0; c < own.Length; c++)
                {
                    if (own[c] < 0)
                        continue;
                    part.Add(c);
                    reach[c] = int.MaxValue;   // looked at
                    keep |= g.Has(c, CellFlags.Landing | CellFlags.Prefab | CellFlags.Locked | CellFlags.Secret) || (g.Area[c] >= 0 && g.Area[c] != area.Id);
                }
                bool small = part.Count <= SmallPart || part.Count < area.Cells.Count * SmallShare;
                List<int> way = small && !keep ? null : WayRound(g, part, reach);
                if (way != null)
                {
                    bool natural = g.Has(i, CellFlags.Organic);
                    foreach (int c in way)
                        g.SetFloor(c, area.Id, natural);
                    carved = true;
                }
                else if (!keep)
                {
                    foreach (int c in part)
                        g.SetSolid(c);
                    filled = true;
                }
            }
            return carved;
        }

        /// <summary>The rock cells of the shortest way from a cut-off part to what can be reached, or null.</summary>
        private static List<int> WayRound(TileGrid g, List<int> part, int[] reach)
        {
            var from = new Dictionary<int, int>();
            var queue = new Queue<int>();
            foreach (int c in part)
            {
                from[c] = -1;
                queue.Enqueue(c);
            }
            while (queue.Count > 0)
            {
                int c = queue.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (nb < 0 || from.ContainsKey(nb))
                        continue;
                    if (g.IsWalkable(nb))
                    {
                        if (reach[nb] < 0 || reach[nb] == int.MaxValue)
                            continue;
                        var way = new List<int>();
                        for (int k = c; from[k] >= 0; k = from[k])
                            way.Add(k);
                        return way;
                    }
                    if (!g.IsRock(nb) || !g.IsCarvable(nb) || g.Has(nb, CellFlags.Pillar | CellFlags.Roofed))
                        continue;
                    from[nb] = c;
                    queue.Enqueue(nb);
                }
            }
            return null;
        }

        /// <summary>
        /// Doors need a wall on each side (or the other half of a double door, itself framed) and a way through; a door beside
        /// which the wall was opened gets a second half there, or else becomes open floor. Outdoors (undercity streets) and
        /// over a chasm there are no doors.
        /// </summary>
        public static void FixDoors(TileGrid g)
        {
            for (int i = 0; i < g.Count; i++)
                if (g.Type[i] == CellType.Door && g.DoorTwin(i) < 0)
                    for (int side = 0; side < 4; side++)
                        if (g.IsRock(g.Neighbor(i, (side + 2) & 3)) && TakesHalf(g, i, g.Neighbor(i, side), side))
                        {
                            g.Type[g.Neighbor(i, side)] = CellType.Door;
                            if (g.Has(i, CellFlags.Secret))
                                g.Set(g.Neighbor(i, side), CellFlags.Secret);
                            break;
                        }
            for (int i = 0; i < g.Count; i++)
            {
                if (g.Type[i] != CellType.Door)
                    continue;
                bool n = g.IsWalkable(g.Neighbor(i, 0)), e = g.IsWalkable(g.Neighbor(i, 1));
                bool s = g.IsWalkable(g.Neighbor(i, 2)), w = g.IsWalkable(g.Neighbor(i, 3));
                bool framedNS = n && s && Framed(g, i, 1) && Framed(g, i, 3);
                bool framedEW = e && w && Framed(g, i, 0) && Framed(g, i, 2);
                if (g.Has(i, CellFlags.Outdoor | CellFlags.Chasm))
                    framedNS = framedEW = false;
                if (!framedNS && !framedEW)
                {
                    g.Type[i] = CellType.Floor;
                    g.Clear(i, CellFlags.Secret);
                }
            }
        }

        /// <summary>Can the cell on that side of a door take the other half of it: passage floor, with wall beyond and a way through both?</summary>
        private static bool TakesHalf(TileGrid g, int door, int cell, int side)
        {
            const CellFlags without = CellFlags.Organic | CellFlags.Outdoor | CellFlags.Chasm | CellFlags.Prefab | CellFlags.Niche;
            if (cell < 0 || g.Type[cell] != CellType.Floor || g.Area[cell] >= 0 || g.Has(cell, without) || !g.IsRock(g.Neighbor(cell, side)))
                return false;
            for (int d = 1; d <= 3; d += 2)
                if (!g.IsWalkable(g.Neighbor(door, (side + d) & 3)) || !g.IsWalkable(g.Neighbor(cell, (side + d) & 3)))
                    return false;
            return true;
        }

        /// <summary>Is there wall on that side of a door - at once, or behind the other half of a double door?</summary>
        private static bool Framed(TileGrid g, int door, int side)
        {
            int nb = g.Neighbor(door, side);
            if (g.IsRock(nb))
                return true;
            return nb >= 0 && g.Type[nb] == CellType.Door && g.DoorTwin(door) == nb && g.IsRock(g.Neighbor(nb, side)) && g.IsRock(g.Neighbor(door, (side + 2) & 3));
        }

        /// <summary>
        /// Walking distance (cells, 4-connected) from a cell over the grid alone; -1 where unreachable. Floors with teleport
        /// pads or moving platforms: use <see cref="FloorLayout.Flood"/>.
        /// </summary>
        public static int[] Flood(TileGrid g, int start)
        {
            var dist = new int[g.Count];
            for (int i = 0; i < dist.Length; i++)
                dist[i] = -1;
            if (start < 0 || !g.IsWalkable(start))
                return dist;
            var queue = new Queue<int>();
            dist[start] = 0;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int c = queue.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (nb < 0 || dist[nb] >= 0 || !g.IsWalkable(nb))
                        continue;
                    dist[nb] = dist[c] + 1;
                    queue.Enqueue(nb);
                }
            }
            return dist;
        }
    }
}
