using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Dresses the generated walls of built rooms and corridors with the architecture of the theme, or the built-in one of
    /// the kind of dungeon (<see cref="WallKitInfo"/>): plinths along the foot of the walls, a band above the doors, cornices
    /// under the ceiling, pilasters between the bays with arches or beams from one to the other, quoins on corners that
    /// stick out, frames in the doorways, pillars, windows and reliefs high up on tall walls, cracks and stains here and
    /// there. Every piece is fitted to the wall it stands at - sloping floors, vaulted ceilings, rooms of any height - and
    /// copied into one mesh per chunk, so a dressed floor costs a few objects more, not thousands.
    /// <para>Pure data, safe on a worker thread. The result has no collider: the plain walls behind it collide.</para>
    /// </summary>
    public static class WallDetails
    {
        public sealed class Options
        {
            public float CellSize = 1.5f;
            public int ChunkCells = 24;
            public float TextureScale = 3f;
            public bool Ceilings = true;
            public bool DoorFrames = true;
            public float DoorHeight = 2.6f;
            public int Seed;
            /// <summary>Per cell: the room's own building pieces (null = none). Walls made of those are left alone.</summary>
            public RoomPiecesInfo[] CellPieces;
            /// <summary>Hears of every piece that is placed: its name, where (meters) and which way it faces (tests, tools).</summary>
            public Action<string, Vector3, float> Placed;
        }

        private sealed class Ctx
        {
            public FloorLayout Floor;
            public TileGrid G;
            public WallPlan Plan;
            public WallKitInfo Kit;
            public Options O;
            public float Cs;
            public readonly Dictionary<Vector2Int, MeshBuffers> Chunks = new Dictionary<Vector2Int, MeshBuffers>();

            public MeshBuffers ChunkOf(int cell)
            {
                int size = Mathf.Max(4, O.ChunkCells);
                var key = new Vector2Int((G.X(cell) + 1) / size, (G.Y(cell) + 1) / size);
                if (!Chunks.TryGetValue(key, out MeshBuffers m))
                    Chunks[key] = m = new MeshBuffers(Kit.Materials.Count) { Chunk = key, TextureScale = O.TextureScale };
                return m;
            }

            public bool OwnWalls(int cell) => O.CellPieces != null && O.CellPieces[cell] is RoomPiecesInfo rp && rp.Wall;

            // ------------------------------------------------------------------ whole walls of rooms

            private readonly Dictionary<(int area, int side, int line), (float floor, float top)> walls = new Dictionary<(int, int, int), (float, float)>();

            /// <summary>Where a room's wall begins and ends (heights of its floor and of its lowest ceiling), from corner to corner, over its doorways too.</summary>
            public (float floor, float top) WallOf(int area, Dir4 side, int line)
            {
                var key = (area, (int)side, line);
                if (walls.TryGetValue(key, out var wall))
                    return wall;
                float floor = float.MaxValue, top = float.MaxValue;
                bool alongX = side.IsVertical();
                RectInt b = Floor.Areas[area].Bounds;
                int across = side == Dir4.North || side == Dir4.East ? line - 1 : line;
                for (int a = alongX ? b.xMin : b.yMin; a < (alongX ? b.xMax : b.yMax); a++)
                {
                    int x = alongX ? a : across, y = alongX ? across : a, cell = G.InBounds(x, y) ? G.Index(x, y) : -1;
                    if (cell < 0 || G.Area[cell] != area || !WallPlan.IsBuilt(G, cell) || G.Has(cell, CellFlags.Niche) || !WallAt(cell, side, out _))
                        continue;
                    for (int e = 0; e <= 1; e++)
                    {
                        Vector2 at = alongX ? new Vector2(a + e, line) : new Vector2(line, a + e);
                        floor = Mathf.Min(floor, GridSurface.Floor(G, cell, at));
                        top = Mathf.Min(top, GridSurface.Ceiling(G, cell, at));
                    }
                }
                return walls[key] = floor < top ? (floor, top) : (0f, 0f);
            }

            /// <summary>Is there wall on this side of a cell - all the way down, or above an opening into a lower space (<paramref name="from"/> = where it begins)?</summary>
            public bool WallAt(int cell, Dir4 side, out float from)
            {
                from = float.MinValue;
                if (WallPlan.IsFace(G, cell, (int)side))
                    return true;
                int beyond = G.Neighbor(cell, (int)side);
                if (beyond < 0 || !G.CeilingStep(cell, beyond) || G.CeilingHeight[cell] <= G.CeilingHeight[beyond])
                    return false;
                from = G.CeilingHeight[beyond];
                return true;
            }

            /// <summary>The bands of a room's wall, from the lowest up: how many, <see cref="LevelOf"/> says where.</summary>
            public int Levels(float floor, float top)
            {
                int n = 0;
                while (n < MostStoreys && (n == 0 || Kit.Storey > 0f) && floor + LevelOf(n) + WallKitInfo.AboveBand <= top)
                    n++;
                return n;
            }

            /// <summary>Height of a band above the floor.</summary>
            public float LevelOf(int storey) => Kit.BandHeight + storey * Kit.Storey;

            // ------------------------------------------------------------------ places that are taken

            private readonly Dictionary<(int side, int line), List<Rect>> taken = new Dictionary<(int, int), List<Rect>>();

            /// <summary>The place of a pilaster, from top to bottom.</summary>
            public void Take(WallPlan.Spot s, float half)
            {
                bool alongX = s.Side.IsVertical();
                On(s.Side, Mathf.RoundToInt(alongX ? s.At.y : s.At.x)).Add(new Rect((alongX ? s.At.x : s.At.y) - half, -1000f, half * 2f, 2000f));
            }

            private List<Rect> On(Dir4 side, int line)
            {
                if (!taken.TryGetValue(((int)side, line), out List<Rect> here))
                    taken[((int)side, line)] = here = new List<Rect>();
                return here;
            }

            /// <summary>Takes a place on a wall (cells along it, meters up); false when something is there already.</summary>
            public bool Take(WallPlan.Run wall, float u, float half, float bottom, float top)
            {
                List<Rect> here = On(wall.Side, wall.Line);
                var place = new Rect(u - half, bottom, half * 2f, top - bottom);
                foreach (Rect other in here)
                    if (other.Overlaps(place))
                        return false;
                here.Add(place);
                return true;
            }
        }

        /// <summary>The most rows of windows one above the other.</summary>
        private const int MostStoreys = 4;

        public static List<MeshBuffers> Build(FloorLayout floor, WallPlan plan, WallKitInfo kit, Options options)
        {
            var result = new List<MeshBuffers>();
            if (kit == null || !kit.IsUsed)
                return result;
            var c = new Ctx { Floor = floor, G = floor.Grid, Plan = plan, Kit = kit, O = options, Cs = options.CellSize };
            // (A city under an open cavern sky: its façades are plain, only the doorways are dressed.)
            if (floor.Grid.RoofHeight == null)
                Edges(c);
            foreach (WallPlan.Spot s in plan.Pilasters)
                if (!c.OwnWalls(s.Cell) && kit.Pilaster != null)
                    Pilaster(c, s);
            foreach (WallPlan.Corner corner in plan.Corners)
                if (!c.OwnWalls(corner.Cell) && kit.Corner != null)
                    Column(c, kit.Corner.For(options.Seed, corner.Cell, 5), corner.Cell, corner.At, corner.Yaw, 1f);
            foreach (WallPlan.Arch arch in plan.Arches)
                if (!c.OwnWalls(arch.Cell))
                    Arch(c, arch);
            foreach (WallPlan.Beam beam in plan.Beams)
                if (!c.OwnWalls(beam.Cell))
                    Beam(c, beam);
            if (kit.Pillar != null && floor.Grid.RoofHeight == null)
                Pillars(c);
            if (options.DoorFrames && (kit.DoorFrame != null || kit.DoubleDoorFrame != null))
                Doors(c);
            if (kit.Features.Count > 0)
                Features(c);

            var keys = new List<Vector2Int>(c.Chunks.Keys);
            keys.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
            foreach (Vector2Int k in keys)
                if (!c.Chunks[k].IsEmpty)
                {
                    c.Chunks[k].FinishNormals();
                    result.Add(c.Chunks[k]);
                }
            return result;
        }

        // ------------------------------------------------------------------ copying pieces

        /// <summary>Sine and cosine of a direction's yaw, exact.</summary>
        private static void Turn(float yaw, out float sin, out float cos)
        {
            switch (Mathf.RoundToInt(Mathf.Repeat(yaw, 360f) / 90f) & 3)
            {
                case 1: sin = 1f; cos = 0f; break;
                case 2: sin = 0f; cos = -1f; break;
                case 3: sin = -1f; cos = 0f; break;
                default: sin = 0f; cos = 1f; break;
            }
        }

        /// <summary>
        /// Copies a piece to <paramref name="at"/> (meters), turned by a multiple of 90 degrees; <paramref name="height"/>
        /// gives the height of a vertex from its position in the piece. Parts made of the dungeon's own surfaces get the
        /// texture that runs over the wall there. <paramref name="longer"/> stretches it along its x axis.
        /// </summary>
        private static void Place(Ctx c, int cell, PieceMesh piece, Vector2 at, float yaw, float scale, Func<Vector3, float> height, float longer = 1f)
        {
            Place(c.ChunkOf(cell), piece, at, yaw, scale, height, longer);
            c.O.Placed?.Invoke(piece.Name, new Vector3(at.x, height(Vector3.zero), at.y), yaw);
        }

        internal static void Place(MeshBuffers m, PieceMesh piece, Vector2 at, float yaw, float scale, Func<Vector3, float> height, float longer = 1f)
        {
            Turn(yaw, out float sin, out float cos);
            foreach (PieceMesh.Part part in piece.Parts)
            {
                int first = m.Vertices.Count;
                bool own = part.Material < 0;
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    Vector3 v = part.Vertices[i], n = part.Normals[i];
                    float x = v.x * scale * longer, z = v.z * scale;
                    var p = new Vector3(at.x + x * cos + z * sin, height(v), at.y - x * sin + z * cos);
                    n = new Vector3(n.x * cos + n.z * sin, n.y, -n.x * sin + n.z * cos);
                    m.Vertices.Add(p);
                    m.Normals.Add(n);
                    m.Uvs.Add(own ? m.UvAt(p, n) : part.Uvs[i]);
                }
                List<int> triangles = m.Triangles[own ? -1 - part.Material : (int)DungeonSurface.Count + part.Material];
                foreach (int t in part.Triangles)
                    triangles.Add(first + t);
            }
        }

        /// <summary>A piece from the floor to the ceiling (or to <paramref name="top"/>), stretched to fit.</summary>
        private static void Column(Ctx c, PieceMesh piece, int cell, Vector2 at, float yaw, float scale, float top = float.NaN)
        {
            float low = GridSurface.Floor(c.G, cell, at), high = float.IsNaN(top) ? GridSurface.Ceiling(c.G, cell, at) : top;
            float height = high - low;
            if (height < 0.5f)
                return;
            Place(c, cell, piece, at * c.Cs, yaw, scale, v => low + piece.Fit(v.y, height));
        }

        // ------------------------------------------------------------------ along the walls

        private static void Edges(Ctx c)
        {
            TileGrid g = c.G;
            WallKitInfo kit = c.Kit;
            PieceMesh head = c.O.Ceilings ? kit.Top : null;
            if (kit.Base == null && kit.Band == null && head == null)
                return;
            for (int i = 0; i < g.Count; i++)
            {
                if (g.Type[i] != CellType.Floor || !WallPlan.IsBuilt(g, i) || c.OwnWalls(i))
                    continue;
                for (int d = 0; d < 4; d++)
                {
                    var side = (Dir4)d;
                    // (Above an opening into a lower space the wall goes on up to the ceiling.)
                    if (!c.WallAt(i, side, out float from))
                        continue;
                    bool wall = from == float.MinValue;
                    if (wall && kit.Base != null)
                        Along(c, kit.Base.For(c.O.Seed, i, d), i, side, false, 0f);
                    if (head != null && !g.Has(i, CellFlags.NoCeiling))
                        Along(c, head.For(c.O.Seed, i, d + 4), i, side, true, 0f);
                    if (kit.Band != null)
                        Bands(c, i, side, from);
                }
            }
        }

        /// <summary>
        /// Does a wall's moulding end at the edge of a cell towards <paramref name="along"/>, for everybody to see (at an opening,
        /// a corner that sticks out, a step)? Not in an inner corner, where the other wall hides it.
        /// </summary>
        private static bool EndsAt(Ctx c, int cell, Dir4 side, Dir4 along, bool ceiling, float bottom)
        {
            TileGrid g = c.G;
            int next = g.Neighbor(cell, (int)along);
            if (next < 0 || (g.IsRock(next) && !WallPlan.IsLonePillar(g, next)))
                return false;
            if (g.Type[next] != CellType.Floor || !WallPlan.IsBuilt(g, next) || c.OwnWalls(next) || !c.WallAt(next, side, out float from) || from > bottom)
                return true;
            Vector2 at = g.Center(cell) + ((Vector2)side.Delta() + (Vector2)along.Delta()) * 0.5f;
            return ceiling
                ? g.Has(next, CellFlags.NoCeiling) || Mathf.Abs(GridSurface.Ceiling(g, cell, at) - GridSurface.Ceiling(g, next, at)) > 0.02f
                : Mathf.Abs(GridSurface.Floor(g, cell, at) - GridSurface.Floor(g, next, at)) > 0.02f;
        }

        /// <summary>The bands along a cell's edge: level in a room, sloping with the floor in a corridor.</summary>
        private static void Bands(Ctx c, int cell, Dir4 side, float from)
        {
            TileGrid g = c.G;
            if (g.Has(cell, CellFlags.Niche | CellFlags.NoCeiling))
                return;
            Vector2 middle = g.Center(cell) + (Vector2)side.Delta() * 0.5f;
            if (g.Area[cell] < 0)
            {
                float floor = GridSurface.Floor(g, cell, middle);
                if (c.Kit.BandInCorridors && GridSurface.Ceiling(g, cell, middle) - floor >= c.Kit.BandHeight + 0.4f && from <= floor + c.Kit.BandHeight + 0.03f)
                    Along(c, c.Kit.Band.For(c.O.Seed, cell, (int)side + 8), cell, side, false, c.Kit.BandHeight);
                return;
            }
            int line = side.IsVertical() ? Mathf.RoundToInt(middle.y) : Mathf.RoundToInt(middle.x);
            (float low, float top) = c.WallOf(g.Area[cell], side, line);
            int levels = c.Levels(low, top);
            for (int k = 0; k < levels; k++)
            {
                float y = low + c.LevelOf(k);
                if (from > y + 0.03f)
                    continue;   // an opening is higher than that
                PieceMesh band = c.Kit.Band.For(c.O.Seed, cell, (int)side + 8 + k * 4);
                void Put(PieceMesh piece) => Place(c, cell, piece, middle * c.Cs, side.Opposite().Yaw(), c.Kit.ScaleOf(band, c.Cs), v => y + v.y);
                Put(band);
                if (band.Left == null)
                    continue;
                Dir4 right = side.Opposite().Right();
                if (BandEndsAt(c, cell, side, right.Opposite(), y))
                    Put(band.Left);
                if (BandEndsAt(c, cell, side, right, y))
                    Put(band.Right);
            }
        }

        private static bool BandEndsAt(Ctx c, int cell, Dir4 side, Dir4 along, float height)
        {
            int next = c.G.Neighbor(cell, (int)along);
            return EndsAt(c, cell, side, along, false, height + 0.03f) || (next >= 0 && !c.G.IsRock(next) && (c.G.Area[next] != c.G.Area[cell] || c.G.Has(next, CellFlags.Niche | CellFlags.NoCeiling)));
        }

        /// <summary>One module along a cell's edge, following the floor's or the ceiling's slope there (<paramref name="lift"/> meters above it).</summary>
        private static void Along(Ctx c, PieceMesh piece, int cell, Dir4 side, bool ceiling, float lift)
        {
            TileGrid g = c.G;
            // (A piece's own right hand is its x axis: facing the room, that is the direction right of its yaw.)
            Dir4 along = side.Opposite().Right();
            Vector2 middle = g.Center(cell) + (Vector2)side.Delta() * 0.5f, right = (Vector2)along.Delta();
            float Height(Vector2 p) => (ceiling ? GridSurface.Ceiling(g, cell, p) : GridSurface.Floor(g, cell, p)) + lift;
            float h0 = Height(middle - right * 0.5f), h1 = Height(middle), h2 = Height(middle + right * 0.5f);
            float scale = c.Kit.ScaleOf(piece, c.Cs), module = c.Cs / scale;
            void Put(PieceMesh p) => Place(c, cell, p, middle * c.Cs, side.Opposite().Yaw(), scale, v =>
            {
                float u = Mathf.Clamp01(v.x / module + 0.5f);
                return v.y + (u < 0.5f ? Mathf.Lerp(h0, h1, u * 2f) : Mathf.Lerp(h1, h2, u * 2f - 1f));
            });
            Put(piece);
            if (piece.Left == null)
                return;
            float bottom = ceiling ? Mathf.Min(h0, h2) - 0.3f : lift > 0f ? Mathf.Min(h0, h2) + 0.03f : float.MinValue;
            if (EndsAt(c, cell, side, along.Opposite(), ceiling, bottom))
                Put(piece.Left);
            if (EndsAt(c, cell, side, along, ceiling, bottom))
                Put(piece.Right);
        }

        private static void Pilaster(Ctx c, WallPlan.Spot s) =>
            Column(c, c.Kit.Pilaster.For(c.O.Seed, s.Cell, (int)s.Side), s.Cell, s.At, s.Side.Opposite().Yaw(), 1f, s.Arch >= 0 ? c.Plan.Arches[s.Arch].Spring : float.NaN);

        // ------------------------------------------------------------------ arches

        /// <summary>Height of an arch's underside above its spring, <paramref name="s"/> meters along a span.</summary>
        internal static float ArchCurve(float s, float span, float rise)
        {
            float x = Mathf.Clamp(Mathf.Min(s, span - s), 0f, span * 0.5f);
            if (rise >= span * 0.5f)
            {
                // Two arcs meeting in a point.
                float r = (rise * rise + span * span * 0.25f) / span;
                return Mathf.Sqrt(Mathf.Max(0f, r * r - (x - r) * (x - r)));
            }
            float t = 1f - 2f * x / span;
            return rise * Mathf.Sqrt(Mathf.Max(0f, 1f - t * t));
        }

        /// <summary>An arch across the room: its moulded underside, and the wall it carries up to the ceiling.</summary>
        private static void Arch(Ctx c, WallPlan.Arch arch)
        {
            TileGrid g = c.G;
            Vector2 a = arch.From * c.Cs, b = arch.To * c.Cs;
            float span = (b - a).magnitude;
            Vector2 along = (b - a) / span;
            var across = new Vector2(along.y, -along.x);
            float half = c.Kit.ArchWidth * 0.5f, bevel = Mathf.Min(0.07f, half * 0.4f);
            int segments = Mathf.Clamp(Mathf.CeilToInt(span * 1.6f) * 2, 8, 24);
            MeshBuffers m = c.ChunkOf(arch.Cell);

            var at = new Vector2[segments + 1];
            var under = new float[segments + 1];
            var over = new float[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                float s = span * (1f - Mathf.Cos(Mathf.PI * i / segments)) * 0.5f;
                at[i] = a + along * s;
                Vector2 p = Vector2.Lerp(arch.From, arch.To, s / span);
                // The cell under this point (on a line between two cells: either).
                Vector2 inside = p + (Vector2)(-across) * 0.01f + (s < span * 0.5f ? along : -along) * 0.01f;
                int cell = g.Index(Mathf.Clamp(Mathf.FloorToInt(inside.x), 0, g.Width - 1), Mathf.Clamp(Mathf.FloorToInt(inside.y), 0, g.Height - 1));
                over[i] = GridSurface.Ceiling(g, cell, p);
                under[i] = Mathf.Min(arch.Spring + ArchCurve(s, span, arch.Crown - arch.Spring), over[i] - 0.12f);
            }
            Vector3 P(int i, float side, float y)
            {
                Vector2 q = at[i] + across * side;
                return new Vector3(q.x, y, q.y);
            }
            var left = new Vector3(-across.x, 0f, -across.y);
            Vector3 right = -left;
            for (int i = 0; i < segments; i++)
            {
                int j = i + 1;
                if (at[i] == at[j])
                    continue;
                // The underside: a flat middle and a bevel to either side.
                m.Quad(P(i, -half + bevel, under[i]), P(j, -half + bevel, under[j]), P(j, half - bevel, under[j]), P(i, half - bevel, under[i]),
                    c.Kit.ArchSurface, true, Vector3.down);
                m.Quad(P(i, -half, under[i] + bevel), P(j, -half, under[j] + bevel), P(j, -half + bevel, under[j]), P(i, -half + bevel, under[i]),
                    c.Kit.ArchSurface, true, left + Vector3.down);
                m.Quad(P(i, half - bevel, under[i]), P(j, half - bevel, under[j]), P(j, half, under[j] + bevel), P(i, half, under[i] + bevel),
                    c.Kit.ArchSurface, true, right + Vector3.down);
                // The wall above it, on both sides.
                m.Quad(P(i, -half, under[i] + bevel), P(j, -half, under[j] + bevel), P(j, -half, over[j] + 0.1f), P(i, -half, over[i] + 0.1f),
                    DungeonSurface.BuiltWall, false, left);
                m.Quad(P(i, half, under[i] + bevel), P(j, half, under[j] + bevel), P(j, half, over[j] + 0.1f), P(i, half, over[i] + 0.1f),
                    DungeonSurface.BuiltWall, false, right);
            }
        }

        /// <summary>A beam under the ceiling, as long as its span.</summary>
        private static void Beam(Ctx c, WallPlan.Beam beam)
        {
            Vector2 along = (beam.To - beam.From) * c.Cs;
            Place(c, beam.Cell, c.Kit.Beam.For(c.O.Seed, beam.Cell, 6), (beam.From + beam.To) * (0.5f * c.Cs), Mathf.Abs(along.x) > Mathf.Abs(along.y) ? 0f : 90f, 1f,
                v => beam.Height + v.y, along.magnitude);
        }

        // ------------------------------------------------------------------ pillars and doorways

        private static void Pillars(Ctx c)
        {
            TileGrid g = c.G;
            for (int i = 0; i < g.Count; i++)
            {
                if (!WallPlan.IsLonePillar(g, i))
                    continue;
                float low = float.MaxValue, high = float.MinValue;
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(i, d);
                    Vector2 edge = g.Center(i) + (Vector2)((Dir4)d).Delta() * 0.5f;
                    low = Mathf.Min(low, GridSurface.Floor(g, nb, edge));
                    high = Mathf.Max(high, GridSurface.Ceiling(g, nb, edge));
                }
                PieceMesh piece = c.Kit.Pillar.For(c.O.Seed, i, 7);
                float height = high - low;
                Place(c, i, piece, g.Center(i) * c.Cs, 0f, c.Kit.ScaleOf(piece, c.Cs), v => low + piece.Fit(v.y, height));
            }
        }

        private static void Doors(Ctx c)
        {
            TileGrid g = c.G;
            for (int i = 0; i < g.Count; i++)
            {
                if (g.Type[i] != CellType.Door || g.Has(i, CellFlags.Secret | CellFlags.Prefab | CellFlags.Organic) || (c.O.CellPieces != null && c.O.CellPieces[i] is RoomPiecesInfo rp && rp.DoorFrame))
                    continue;
                int twin = g.DoorTwin(i);
                PieceMesh piece = twin >= 0 ? c.Kit.DoubleDoorFrame : c.Kit.DoorFrame;
                if (piece == null || (twin >= 0 && twin < i))
                    continue;   // (the pair's frame stands once; without a piece the generated frame is there)
                piece = piece.For(c.O.Seed, i, 9);
                bool passageNS = g.IsWalkable(g.Neighbor(i, 0)) && g.IsWalkable(g.Neighbor(i, 2));
                Vector2 at = twin >= 0 ? (g.Center(i) + g.Center(twin)) * 0.5f : g.Center(i);
                float low = g.FloorHeight[i], height = g.DoorwayHeight(i, c.O.DoorHeight);
                Place(c, i, piece, at * c.Cs, passageNS ? 0f : 90f, c.Kit.ScaleOf(piece, c.Cs), v => low + piece.Fit(v.y, height));
            }
        }

        // ------------------------------------------------------------------ on the walls, here and there

        private static void Features(Ctx c)
        {
            // They keep clear of the pilasters, and of each other: what has only one place comes first.
            if (c.Kit.Pilaster != null)
                foreach (WallPlan.Spot s in c.Plan.Pilasters)
                    c.Take(s, (c.Kit.Pilaster.Bounds.extents.x + 0.02f) / c.Cs);
            if (Has(c, WallSpot.OverDoors))
                OverDoors(c);
            bool bays = Has(c, WallSpot.Bays), gables = Has(c, WallSpot.Gables);
            var walls = new List<WallPlan.Run>();
            var done = new HashSet<(int area, int side, int line)>();
            var heights = new Dictionary<int, (float low, float high)>();   // of the walls of a room: where they are lowest, and the highest point of a gable
            foreach (WallPlan.Run run in c.Plan.Runs)
                if (run.Area >= 0 && done.Add((run.Area, (int)run.Side, run.Line)))
                {
                    walls.Add(run);
                    (float floor, float top) = c.WallOf(run.Area, run.Side, run.Line);
                    float u = MiddleOf(c, run), high = top - floor;
                    int cell = CellAt(c.G, run, u);
                    if (cell >= 0 && c.G.Area[cell] == run.Area)
                        high = Mathf.Max(high, GridSurface.Ceiling(c.G, cell, run.At(u)) - floor);
                    heights[run.Area] = heights.TryGetValue(run.Area, out var h) ? (Mathf.Max(h.low, top - floor), Mathf.Max(h.high, high)) : (top - floor, high);
                }
            if (gables)
                foreach (WallPlan.Run wall in walls)
                    Gable(c, wall);
            if (bays)
            {
                foreach (WallPlan.Run wall in walls)
                    BayFeatures(c, wall, heights[wall.Area]);
                foreach (WallPlan.Run run in c.Plan.Runs)
                    if (run.Area < 0)
                        CorridorFeatures(c, run);
            }
            if (Has(c, WallSpot.Anywhere))
                Anywhere(c);
        }

        private static bool Has(Ctx c, WallSpot spot)
        {
            foreach (WallFeatureInfo f in c.Kit.Features)
                if (f.Spot == spot)
                    return true;
            return false;
        }

        /// <summary>The middle of a room's wall, from corner to corner.</summary>
        private static float MiddleOf(Ctx c, WallPlan.Run wall)
        {
            RectInt b = c.Floor.Areas[wall.Area].Bounds;
            return wall.AlongX ? (b.xMin + b.xMax) * 0.5f : (b.yMin + b.yMax) * 0.5f;
        }

        /// <summary>
        /// One kind for the whole room (of the built-in ones often two that take turns, the same from the middle of a wall to both
        /// sides): in the middle of every bay of a wall where the wall is whole up there (over a door too), and in the middle of a
        /// short piece of wall that has no bay of its own (an apse, a room with eight sides). On every storey.
        /// </summary>
        private static void BayFeatures(Ctx c, WallPlan.Run wall, (float low, float high) heights)
        {
            Area area = c.Floor.Areas[wall.Area];
            // (What fits on all its walls, or else only under the vault.)
            float high = heights.low;
            WallFeatureInfo main = Pick(c, WallSpot.Bays, area, area.Id, high, out bool some);
            if (!some)
                main = Pick(c, WallSpot.Bays, area, area.Id, high = heights.high, out _);
            if (main == null)
                return;
            WallFeatureInfo turn = null;
            if (c.Kit.TakingTurns && PlacementRandom.Value(c.O.Seed, 0x5455524E, area.Id, 0, 0) < 0.75f)
                turn = Pick(c, WallSpot.Bays, area, ~area.Id, high, out _, main);
            (float floor, float top) = c.WallOf(wall.Area, wall.Side, wall.Line);
            int levels = Mathf.Max(1, c.Levels(floor, top));
            void At(float u, int fromMiddle = 0)
            {
                int cell = CellAt(c.G, wall, u);
                if (cell < 0)
                    return;
                float here = GridSurface.Ceiling(c.G, cell, wall.At(u));
                WallFeatureInfo first = turn != null && fromMiddle % 2 == 1 ? turn : main;
                for (int k = 0; k < levels; k++)
                {
                    // (Above something that is not for every storey the other one goes on.)
                    WallFeatureInfo f = k == 0 || first.EveryStorey ? first : main;
                    if (k > 0 && !f.EveryStorey)
                        return;
                    if (here - floor < f.MinWallHeight - 0.01f)
                        continue;
                    bool last = k + 1 >= levels || !(first.EveryStorey || main.EveryStorey);
                    Feature(c, f, wall, u, floor + f.Bottom + k * c.Kit.Storey, !last ? floor + c.LevelOf(k + 1) : f.Tallest > 0f ? Mathf.Max(top, floor + f.MinWallHeight) : here);
                }
            }
            int from = wall.AlongX ? area.Bounds.xMin : area.Bounds.yMin, to = wall.AlongX ? area.Bounds.xMax : area.Bounds.yMax;
            int bays = WallPlan.Bays(to - from, c.Kit.Bay / c.Cs);
            float Middle(int bay) => from + (to - from) * (bay + 0.5f) / bays;
            for (int b = 0; b < bays; b++)
                At(Middle(b), Mathf.Abs(2 * b - bays + 1) / 2);
            foreach (WallPlan.Run run in c.Plan.Runs)
            {
                if (run.Area != wall.Area || run.Side != wall.Side || run.Line != wall.Line)
                    continue;
                bool bay = false;
                for (int b = 0; b < bays && !bay; b++)
                    bay = Middle(b) > run.From && Middle(b) < run.To;
                if (!bay)
                    At((run.From + run.To) * 0.5f);
            }
        }

        private static void CorridorFeatures(Ctx c, WallPlan.Run run)
        {
            TileGrid g = c.G;
            int every = Mathf.Max(2, Mathf.RoundToInt(c.Kit.CorridorBay / c.Cs));
            for (int k = run.From / every; k * every < run.To; k++)
            {
                float u = k * every + every * 0.5f;
                int cell = CellAt(g, run, u);
                if (cell < 0)
                    continue;
                float floor = GridSurface.Floor(g, cell, run.At(u)), top = GridSurface.Ceiling(g, cell, run.At(u));
                WallFeatureInfo f = Pick(c, WallSpot.Bays, null, (k * 73856093) ^ (run.Line * 19349663) ^ (int)run.Side, top - floor, out _);
                if (f != null)
                    Feature(c, f, run, u, floor + f.Bottom, top);
            }
        }

        /// <summary>On the wall above every doorway, on both sides of it (one kind for all the doors of a room).</summary>
        private static void OverDoors(Ctx c)
        {
            TileGrid g = c.G;
            for (int i = 0; i < g.Count; i++)
            {
                if (g.Type[i] != CellType.Door || g.Has(i, CellFlags.Secret | CellFlags.Prefab | CellFlags.Organic))
                    continue;
                int twin = g.DoorTwin(i);
                if (twin >= 0 && twin < i)
                    continue;
                bool passageNS = g.IsWalkable(g.Neighbor(i, 0)) && g.IsWalkable(g.Neighbor(i, 2));
                Vector2 at = twin >= 0 ? (g.Center(i) + g.Center(twin)) * 0.5f : g.Center(i);
                for (int d = passageNS ? 0 : 1; d < 4; d += 2)
                {
                    int front = g.Neighbor(i, d);
                    if (front < 0 || g.Type[front] != CellType.Floor || !WallPlan.IsBuilt(g, front))
                        continue;
                    Dir4 side = ((Dir4)d).Opposite();
                    Vector2 edge = at + (Vector2)((Dir4)d).Delta() * 0.5f;
                    int area = g.Area[front];
                    var wall = new WallPlan.Run { Side = side, Area = area, Line = Mathf.RoundToInt(passageNS ? edge.y : edge.x) };
                    float u = passageNS ? at.x : at.y, floor = GridSurface.Floor(g, front, edge), top = GridSurface.Ceiling(g, front, edge);
                    WallFeatureInfo f = area >= 0 ? Pick(c, WallSpot.OverDoors, c.Floor.Areas[area], area, top - floor, out _) : Pick(c, WallSpot.OverDoors, null, i, top - floor, out _);
                    if (f != null)
                        Feature(c, f, wall, u, floor + f.Bottom, top);
                }
            }
        }

        /// <summary>High up in the middle of an end wall, where a vault leaves room above the side walls. The piece grows as far as it fits; its pivot is its middle.</summary>
        private static void Gable(Ctx c, WallPlan.Run wall)
        {
            TileGrid g = c.G;
            Area area = c.Floor.Areas[wall.Area];
            (float floor, float top) = c.WallOf(wall.Area, wall.Side, wall.Line);
            float u = MiddleOf(c, wall);
            int middle = CellAt(g, wall, u);
            if (middle < 0 || g.Area[middle] != wall.Area || c.OwnWalls(middle))
                return;
            float peak = GridSurface.Ceiling(g, middle, wall.At(u));
            if (peak - top < 1.5f)
                return;
            WallFeatureInfo f = Pick(c, WallSpot.Gables, area, area.Id, float.MaxValue, out _);
            if (f == null)
                return;
            float radius = Mathf.Max(f.Piece.Bounds.extents.x, f.Piece.Bounds.extents.y), centre = top + (peak - top) * 0.36f;
            for (float size = 1.6f; size > 0.75f; size -= 0.1f)
            {
                float r = radius * size;
                bool under = centre - r > floor + c.Kit.BandHeight + 0.2f;
                for (int k = -3; k <= 3 && under; k++)
                {
                    float x = k / 3f, v = u + x * r / c.Cs;
                    int cell = CellAt(g, wall, v);
                    under = cell >= 0 && g.Area[cell] == wall.Area && GridSurface.Ceiling(g, cell, wall.At(v)) > centre + r * Mathf.Sqrt(1f - x * x) + 0.2f;
                }
                if (!under || !Whole(c, wall, u, r / c.Cs, centre - r, float.MinValue) || !c.Take(wall, u, r / c.Cs, centre - r, centre + r))
                    continue;
                float s = size;
                Place(c, middle, f.Piece, wall.At(u) * c.Cs, wall.Side.Opposite().Yaw(), s, v => centre + v.y * s);
                return;
            }
        }

        /// <summary>Cracks, stains, moss: by chance on any cell's edge that is wall.</summary>
        private static void Anywhere(Ctx c)
        {
            TileGrid g = c.G;
            for (int i = 0; i < g.Count; i++)
            {
                if (g.Type[i] != CellType.Floor || !WallPlan.IsBuilt(g, i) || g.Has(i, CellFlags.Niche | CellFlags.NoCeiling))
                    continue;
                for (int d = 0; d < 4; d++)
                {
                    if (!WallPlan.IsFace(g, i, d))
                        continue;
                    int area = g.Area[i];
                    var side = (Dir4)d;
                    Vector2 middle = g.Center(i) + (Vector2)side.Delta() * 0.5f;
                    float floor = GridSurface.Floor(g, i, middle), top = GridSurface.Ceiling(g, i, middle);
                    WallFeatureInfo f = Pick(c, WallSpot.Anywhere, area >= 0 ? c.Floor.Areas[area] : null, i * 4 + d, top - floor, out _);
                    if (f == null)
                        continue;
                    var wall = new WallPlan.Run { Side = side, Area = area, Line = Mathf.RoundToInt(side.IsVertical() ? middle.y : middle.x) };
                    float u = (side.IsVertical() ? middle.x : middle.y) + (PlacementRandom.Value(c.O.Seed, 0x4D41524B, i, d, 1) - 0.5f) * 0.6f;
                    float bottom = floor + Mathf.Lerp(f.Bottom, f.Highest, PlacementRandom.Value(c.O.Seed, 0x4D41524B, i, d, 2));
                    Feature(c, f, wall, u, Mathf.Min(bottom, top - f.Piece.Bounds.max.y - 0.3f), top);
                }
            }
        }

        /// <summary>
        /// One of the kinds that suit the place and a wall this high (or none: every kind has its chance), not <paramref name="but"/>.
        /// The same salt gives the same one. <paramref name="some"/>: there are kinds that do.
        /// </summary>
        private static WallFeatureInfo Pick(Ctx c, WallSpot spot, Area area, int salt, float height, out bool some, WallFeatureInfo but = null)
        {
            bool Suits(WallFeatureInfo f) => f != but && f.Spot == spot && f.Suits(area) && f.MinWallHeight <= height + 0.01f;
            float total = 0f;
            foreach (WallFeatureInfo f in c.Kit.Features)
                if (Suits(f))
                    total += f.Weight;
            some = total > 0f;
            if (!some)
                return null;
            int kind = (area != null ? 1 : 0) + (int)spot * 2;
            float roll = PlacementRandom.Value(c.O.Seed, 0x46454154, salt, kind, 1) * total;
            foreach (WallFeatureInfo f in c.Kit.Features)
            {
                if (!Suits(f))
                    continue;
                roll -= f.Weight;
                if (roll <= 0f)
                    return PlacementRandom.Value(c.O.Seed, 0x46454154, salt, kind, 2) < f.Chance ? f : null;
            }
            return null;
        }

        /// <summary>The cell in front of a wall, <paramref name="u"/> cells along it (-1 = off the grid).</summary>
        private static int CellAt(TileGrid g, WallPlan.Run wall, float u)
        {
            int along = Mathf.FloorToInt(u), across = wall.Side == Dir4.North || wall.Side == Dir4.East ? wall.Line - 1 : wall.Line;
            int x = wall.AlongX ? along : across, y = wall.AlongX ? across : along;
            return g.InBounds(x, y) ? g.Index(x, y) : -1;
        }

        /// <summary>Is a wall whole from <paramref name="bottom"/> to <paramref name="top"/>, half a width to both sides?</summary>
        private static bool Whole(Ctx c, WallPlan.Run wall, float u, float half, float bottom, float top)
        {
            TileGrid g = c.G;
            for (int k = 0; k <= 4; k++)
            {
                float v = u + (k * 0.5f - 1f) * half;
                int cell = CellAt(g, wall, v);
                if (cell < 0 || g.Area[cell] != wall.Area || !WallPlan.IsBuilt(g, cell) || g.Has(cell, CellFlags.Niche | CellFlags.NoCeiling))
                    return false;
                if (!c.WallAt(cell, wall.Side, out float from) || from + 0.02f > bottom || GridSurface.Ceiling(g, cell, wall.At(v)) < top)
                    return false;
            }
            return true;
        }

        /// <summary>Hangs a piece on a wall with its pivot at <paramref name="bottom"/>, as tall as it may be below <paramref name="limit"/>. Nothing where it does not fit.</summary>
        private static void Feature(Ctx c, WallFeatureInfo f, WallPlan.Run wall, float u, float bottom, float limit)
        {
            TileGrid g = c.G;
            PieceMesh piece = f.Piece;
            int middle = CellAt(g, wall, u);
            if (middle < 0 || c.OwnWalls(middle))
                return;
            // The highest one that fits below the limit, stretched if it may be.
            float above = Mathf.Max(0.15f, f.MinWallHeight - f.Bottom - piece.Bounds.max.y), room = limit - bottom - above, height = 0f;
            if (f.Taller != null)
                foreach (PieceMesh taller in f.Taller)
                    if (taller.Bounds.max.y <= room)
                        piece = taller;
            if (f.Tallest > 0f)
                height = Mathf.Clamp(room, piece.Height, Mathf.Max(piece.Height, f.Tallest));
            piece = piece.For(c.O.Seed, middle, (int)wall.Side + 12);
            float top = bottom + (height > 0f ? piece.Fit(piece.Bounds.max.y, height) : piece.Bounds.max.y), low = bottom + piece.Bounds.min.y;
            bool mark = f.Spot == WallSpot.Anywhere;
            float half = (piece.Bounds.extents.x + (mark ? 0.03f : 0.1f)) / c.Cs;
            if (top > limit - 0.1f || !Whole(c, wall, u, half, low, top + (mark ? 0.02f : 0.15f)) || !c.Take(wall, u, half, low, top))
                return;
            Place(c, middle, piece, wall.At(u) * c.Cs, wall.Side.Opposite().Yaw(), 1f, v => bottom + (height > 0f ? piece.Fit(v.y, height) : v.y));
        }
    }
}
