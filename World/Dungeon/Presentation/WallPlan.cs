using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Where a floor's architecture goes - pure data, worked out from the grid alone, so the stage that furnishes the rooms,
    /// the mesher and every network client see the same walls.
    /// <para>Rooms are divided into bays along both sides: always an odd number, so the middle of a wall - where doors, thrones
    /// and altars are - lies in the middle of a bay, with a pilaster on either side. Corridors have theirs at regular
    /// distances. Where two pilasters face each other across the room's shorter side, an arch can span it.</para>
    /// Positions are in cell units.
    /// </summary>
    public sealed class WallPlan
    {
        /// <summary>A straight piece of wall along the grid.</summary>
        public sealed class Run
        {
            public Dir4 Side;
            /// <summary>Position of the wall's face across it, and its two ends along it (cells).</summary>
            public int Line, From, To;
            public int Area;
            /// <summary>It ends in an inner corner there (otherwise at an opening, or at a corner sticking out).</summary>
            public bool InnerFrom, InnerTo;
            public bool AlongX => Side.IsVertical();
            public Vector2 At(float u) => AlongX ? new Vector2(u, Line) : new Vector2(Line, u);
        }

        public struct Spot
        {
            /// <summary>The open cell in front of it.</summary>
            public int Cell;
            /// <summary>Towards the wall.</summary>
            public Dir4 Side;
            /// <summary>Its middle, on the wall's face.</summary>
            public Vector2 At;
            /// <summary>The arch that rests on it (index in <see cref="Arches"/>), -1 = none: it goes up to the ceiling.</summary>
            public int Arch;
        }

        public struct Arch
        {
            /// <summary>Its two ends, on the walls' faces.</summary>
            public Vector2 From, To;
            /// <summary>An open cell at its beginning.</summary>
            public int Cell;
            /// <summary>Height where it leaves the walls, and the lowest point of its crown (meters above the floor's base).</summary>
            public float Spring, Crown;
        }

        /// <summary>A beam under a level ceiling, from one wall to the other.</summary>
        public struct Beam
        {
            /// <summary>Its two ends, on the walls' faces.</summary>
            public Vector2 From, To;
            public int Cell;
            /// <summary>Of the ceiling over it (meters above the floor's base).</summary>
            public float Height;
        }

        public struct Corner
        {
            public Vector2 At;
            /// <summary>An open cell beside it.</summary>
            public int Cell;
            /// <summary>0 = the rock is to the south-west of it; 90 north-west, 180 north-east, 270 south-east.</summary>
            public float Yaw;
        }

        public readonly List<Run> Runs = new List<Run>();
        public readonly List<Spot> Pilasters = new List<Spot>();
        public readonly List<Arch> Arches = new List<Arch>();
        public readonly List<Beam> Beams = new List<Beam>();
        public readonly List<Corner> Corners = new List<Corner>();

        private const CellFlags NotBuilt = CellFlags.Organic | CellFlags.Prefab | CellFlags.Outdoor | CellFlags.Roofed | CellFlags.Chasm;

        /// <summary>The longest span an arch crosses (cells).</summary>
        private const int LongestArch = 16;

        /// <summary>A walkable cell of built space (not a cave, a prefab room, a street or a bridge).</summary>
        public static bool IsBuilt(TileGrid g, int cell) => g.IsWalkable(cell) && g.Type[cell] != CellType.Link && !g.Has(cell, NotBuilt);

        /// <summary>Does a built wall stand on this side of the cell (not a pillar that is a model of its own)?</summary>
        public static bool IsFace(TileGrid g, int cell, int side)
        {
            if (!IsBuilt(g, cell))
                return false;
            int beyond = g.Neighbor(cell, side);
            return g.IsRock(beyond) && !IsLonePillar(g, beyond);
        }

        /// <summary>A pillar standing free in a room (four sides open), rather than a block of wall made of pillar cells.</summary>
        public static bool IsLonePillar(TileGrid g, int cell)
        {
            if (cell < 0 || !g.Has(cell, CellFlags.Pillar) || g.Type[cell] != CellType.Solid)
                return false;
            for (int d = 0; d < 4; d++)
            {
                int nb = g.Neighbor(cell, d);
                if (nb < 0 || !IsBuilt(g, nb))
                    return false;
            }
            return true;
        }

        /// <summary>An odd number of bays about <paramref name="bay"/> cells wide for a wall <paramref name="length"/> cells long.</summary>
        public static int Bays(float length, float bay)
        {
            int best = 1;
            float bestOff = float.MaxValue;
            for (int n = 1; n <= 41; n += 2)
            {
                float each = length / n;
                if (n > 1 && each < Mathf.Max(1.3f, bay * 0.66f))
                    break;
                float off = Mathf.Abs(Mathf.Log(each / bay));
                if (off < bestOff)
                {
                    bestOff = off;
                    best = n;
                }
            }
            return best;
        }

        /// <param name="kit">The theme's pieces (which of them exist decides what is planned).</param>
        public static WallPlan Of(FloorLayout floor, WallKitInfo kit, float cellSize)
        {
            var plan = new WallPlan();
            TileGrid g = floor.Grid;
            if (kit == null || !kit.IsUsed || g.RoofHeight != null)
                return plan;   // (streets under an open cavern sky are façades, not rooms)
            plan.FindRuns(g);
            if (kit.Pilaster != null || kit.Arches || kit.Beam != null)
                plan.Divide(floor, kit, cellSize);
            if (kit.Corner != null)
                plan.FindCorners(g, kit.DoorFrame != null);
            return plan;
        }

        private void FindRuns(TileGrid g)
        {
            for (int side = 0; side < 4; side++)
            {
                var dir = (Dir4)side;
                bool alongX = dir.IsVertical();
                int lines = alongX ? g.Height : g.Width, length = alongX ? g.Width : g.Height, step = alongX ? 1 : 0;
                int right = alongX ? 1 : 0;   // the neighbour one further along: east or north
                for (int line = 0; line < lines; line++)
                {
                    Run run = null;
                    int before = -1;
                    for (int u = 0; u < length; u++)
                    {
                        int cell = alongX ? g.Index(u, line) : g.Index(line, u);
                        bool face = g.Type[cell] == CellType.Floor && !g.Has(cell, CellFlags.Niche) && IsFace(g, cell, side);
                        if (face && run != null && g.Area[cell] == run.Area && Mathf.Abs(g.FloorHeight[cell] - g.FloorHeight[before]) < 0.6f)
                        {
                            run.To = u + 1;
                        }
                        else if (face)
                        {
                            run = new Run
                            {
                                Side = dir, Line = line + (side == 0 || side == 1 ? 1 : 0), From = u, To = u + 1, Area = g.Area[cell],
                                InnerFrom = u == 0 || g.IsRock(alongX ? g.Index(u - 1, line) : g.Index(line, u - 1)),
                            };
                            Runs.Add(run);
                        }
                        else
                        {
                            run = null;
                        }
                        if (face)
                            run.InnerTo = u + 1 >= length || g.IsRock(alongX ? g.Index(u + 1, line) : g.Index(line, u + 1));
                        before = cell;
                    }
                }
            }
        }

        private void Divide(FloorLayout floor, WallKitInfo kit, float cs)
        {
            TileGrid g = floor.Grid;
            float half = (kit.Pilaster != null ? Mathf.Max(kit.Pilaster.Bounds.extents.x, 0.1f) : kit.ArchWidth * 0.5f) / cs;
            float inner = half + 0.1f / cs, outer = half + 0.3f / cs;
            int every = Mathf.Max(2, Mathf.RoundToInt(kit.CorridorBay / cs));
            // Each room's lines, across x and across y.
            var acrossX = new Dictionary<int, float[]>();
            var acrossY = new Dictionary<int, float[]>();
            foreach (Area a in floor.Areas)
            {
                if (a.Cells.Count == 0 || a.Style == ZoneStyle.Cavern)
                    continue;
                acrossX[a.Id] = Lines(a.Bounds.xMin, a.Bounds.xMax, kit.Bay / cs);
                acrossY[a.Id] = Lines(a.Bounds.yMin, a.Bounds.yMax, kit.Bay / cs);
            }

            var spots = new List<(Spot spot, Run run, float u)>();
            foreach (Run run in Runs)
            {
                float from = run.From + (run.InnerFrom ? inner : outer), to = run.To - (run.InnerTo ? inner : outer);
                void TryLine(float u)
                {
                    if (u < from || u > to)
                        return;
                    int cellAlong = Mathf.Clamp(Mathf.FloorToInt(u - 0.001f), run.From, run.To - 1);
                    int across = run.Side == Dir4.North || run.Side == Dir4.East ? run.Line - 1 : run.Line;
                    int cell = run.AlongX ? g.Index(cellAlong, across) : g.Index(across, cellAlong);
                    Vector2 at = run.At(u);
                    if (GridSurface.Ceiling(g, cell, at) - GridSurface.Floor(g, cell, at) < 2.8f)
                        return;
                    spots.Add((new Spot { Cell = cell, Side = run.Side, At = at, Arch = -1 }, run, u));
                }
                if (run.Area >= 0)
                {
                    if ((run.AlongX ? acrossX : acrossY).TryGetValue(run.Area, out float[] lines))
                        foreach (float u in lines)
                            TryLine(u);
                }
                else if (run.To - run.From >= 2)
                {
                    for (int u = (run.From / every) * every; u <= run.To; u += every)
                        TryLine(u);
                }
            }

            if (kit.Arches || kit.Beam != null)
                FindArches(floor, kit, cs, spots);
            if (kit.Pilaster != null)
                foreach ((Spot spot, _, _) in spots)
                    Pilasters.Add(spot);
        }

        private static float[] Lines(int from, int to, float bay)
        {
            int n = Bays(to - from, bay);
            var lines = new float[n - 1];
            for (int i = 1; i < n; i++)
                lines[i - 1] = from + (to - from) * i / (float)n;
            return lines;
        }

        /// <summary>Arches (or beams, where the room is no place for one) between two spots that face each other.</summary>
        private void FindArches(FloorLayout floor, WallKitInfo kit, float cs, List<(Spot spot, Run run, float u)> spots)
        {
            TileGrid g = floor.Grid;
            for (int i = 0; i < spots.Count; i++)
            {
                (Spot a, Run runA, float u) = spots[i];
                // From the south or west wall to the one across.
                if (a.Side != Dir4.South && a.Side != Dir4.West)
                    continue;
                bool alongX = runA.AlongX;   // the walls run along x: the arch spans along y
                if (runA.Area >= 0)
                {
                    RectInt b = floor.Areas[runA.Area].Bounds;
                    if (alongX ? b.height > b.width : b.width >= b.height)
                        continue;   // (across the room's shorter side only)
                }
                int other = -1;
                for (int k = 0; k < spots.Count; k++)
                {
                    (Spot c, Run runC, float v) = spots[k];
                    if (c.Side != a.Side.Opposite() || runC.Area != runA.Area || Mathf.Abs(v - u) > 0.01f || runC.Line <= runA.Line)
                        continue;
                    if (other < 0 || runC.Line < spots[other].run.Line)
                        other = k;
                }
                if (other < 0 || spots[other].run.Line - runA.Line > (runA.Area >= 0 ? LongestArch : 4))
                    continue;
                int line0 = runA.Line, line1 = spots[other].run.Line;
                // Nothing but this room's floor under it.
                int left = Mathf.FloorToInt(u - 0.01f), right = Mathf.FloorToInt(u + 0.01f);
                bool open = true;
                float low = float.MaxValue, high = float.MinValue, floorTop = float.MinValue, middle = 0f;
                for (int w = line0; w < line1 && open; w++)
                    for (int s = left; s <= right; s++)
                    {
                        int cell = g.InBounds(alongX ? s : w, alongX ? w : s) ? (alongX ? g.Index(s, w) : g.Index(w, s)) : -1;
                        if (cell < 0 || !IsBuilt(g, cell) || g.Area[cell] != runA.Area || g.Has(cell, CellFlags.NoCeiling | CellFlags.Pit | CellFlags.Landing))
                        {
                            open = false;
                            break;
                        }
                        for (int e = 0; e <= 1; e++)
                        {
                            Vector2 p = alongX ? new Vector2(u, w + e) : new Vector2(w + e, u);
                            float ceiling = GridSurface.Ceiling(g, cell, p);
                            low = Mathf.Min(low, ceiling);
                            high = Mathf.Max(high, ceiling);
                            floorTop = Mathf.Max(floorTop, GridSurface.Floor(g, cell, p));
                        }
                    }
                if (!open)
                    continue;
                {
                    float w = (line0 + line1) * 0.5f;
                    int at = Mathf.Clamp(Mathf.FloorToInt(w - 0.001f), line0, line1 - 1);
                    int cell = alongX ? g.Index(left, at) : g.Index(at, left);
                    middle = GridSurface.Ceiling(g, cell, alongX ? new Vector2(u, w) : new Vector2(w, u));
                }
                // The crown just under the ceiling (a vault is highest in the middle), the rest as pointed as the room allows.
                float span = (line1 - line0) * cs, crown = middle - 0.3f;
                float rise = Mathf.Min(span * 0.58f, (crown - floorTop) * 0.5f);
                float spring = Mathf.Min(crown - rise, low - 0.15f);
                if (spring < floorTop + 2.1f)
                    spring = floorTop + 2.1f;
                if (!kit.Arches || crown - spring < 0.3f || crown < floorTop + 2.6f)
                {
                    if (kit.Beam != null && high - low < 0.15f && low > floorTop + 2.6f)
                        Beams.Add(new Beam { From = a.At, To = spots[other].spot.At, Cell = a.Cell, Height = low });
                    continue;
                }
                int index = Arches.Count;
                Arches.Add(new Arch
                {
                    From = a.At, To = spots[other].spot.At, Cell = a.Cell, Spring = spring, Crown = crown,
                });
                a.Arch = index;
                spots[i] = (a, runA, u);
                Spot b2 = spots[other].spot;
                b2.Arch = index;
                spots[other] = (b2, spots[other].run, spots[other].u);
            }
        }

        private void FindCorners(TileGrid g, bool framedDoors)
        {
            for (int y = 1; y < g.Height; y++)
                for (int x = 1; x < g.Width; x++)
                {
                    // The four cells round this grid point, going round: south-west, north-west, north-east, south-east.
                    int sw = g.Index(x - 1, y - 1), nw = g.Index(x - 1, y), ne = g.Index(x, y), se = g.Index(x, y - 1);
                    int rock = -1, count = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int c = k == 0 ? sw : k == 1 ? nw : k == 2 ? ne : se;
                        if (IsBuilt(g, c))
                            continue;
                        rock = k;
                        count++;
                    }
                    if (count != 1)
                        continue;
                    int solid = rock == 0 ? sw : rock == 1 ? nw : rock == 2 ? ne : se;
                    int a = rock == 0 ? nw : rock == 1 ? ne : rock == 2 ? se : sw, b = rock == 0 ? se : rock == 1 ? sw : rock == 2 ? nw : ne;
                    if (!g.IsRock(solid) || IsLonePillar(g, solid))
                        continue;
                    if (framedDoors && (g.Type[a] == CellType.Door || g.Type[b] == CellType.Door))
                        continue;   // (the door's frame goes round it)
                    if ((g.Type[a] == CellType.Door && g.Has(a, CellFlags.Secret)) || (g.Type[b] == CellType.Door && g.Has(b, CellFlags.Secret)))
                        continue;   // (nothing gives a secret door away)
                    // Beside the lower ceiling: where a passage opens into a hall the corner ends with the passage.
                    Corners.Add(new Corner { At = new Vector2(x, y), Cell = g.CeilingHeight[a] <= g.CeilingHeight[b] ? a : b, Yaw = rock * 90f });
                }
        }
    }
}
