using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Dresses the generated walls of built rooms and corridors with the theme's architecture (<see cref="WallKitInfo"/>):
    /// plinths along the foot of the walls, cornices under the ceiling, pilasters between the bays with arches from one to
    /// the other, quoins on corners that stick out, frames in the doorways, pillars, windows and reliefs high up on tall
    /// walls. Every piece is fitted to the wall it stands at - sloping floors, vaulted ceilings, rooms of any height - and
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
        }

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
                if (!c.OwnWalls(s.Cell))
                    Pilaster(c, s);
            foreach (WallPlan.Corner corner in plan.Corners)
                if (!c.OwnWalls(corner.Cell))
                    Column(c, kit.Corner, corner.Cell, corner.At, corner.Yaw, 1f);
            foreach (WallPlan.Arch arch in plan.Arches)
                if (!c.OwnWalls(arch.Cell))
                    Arch(c, arch);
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
        /// gives the height of a vertex from its position in the piece.
        /// </summary>
        private static void Place(MeshBuffers m, PieceMesh piece, Vector2 at, float yaw, float scale, Func<Vector3, float> height)
        {
            Turn(yaw, out float sin, out float cos);
            foreach (PieceMesh.Part part in piece.Parts)
            {
                int first = m.Vertices.Count;
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    Vector3 v = part.Vertices[i], n = part.Normals[i];
                    float x = v.x * scale, z = v.z * scale;
                    m.Vertices.Add(new Vector3(at.x + x * cos + z * sin, height(v), at.y - x * sin + z * cos));
                    m.Normals.Add(new Vector3(n.x * cos + n.z * sin, n.y, -n.x * sin + n.z * cos));
                    m.Uvs.Add(part.Uvs[i]);
                }
                List<int> triangles = m.Triangles[(int)DungeonSurface.Count + part.Material];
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
            Place(c.ChunkOf(cell), piece, at * c.Cs, yaw, scale, v => low + piece.Fit(v.y, height));
        }

        // ------------------------------------------------------------------ along the walls

        private static void Edges(Ctx c)
        {
            TileGrid g = c.G;
            PieceMesh foot = c.Kit.Base, head = c.O.Ceilings ? c.Kit.Top : null;
            if (foot == null && head == null)
                return;
            float module = c.Kit.ModuleSize, scale = c.Cs / module;
            for (int i = 0; i < g.Count; i++)
            {
                if (g.Type[i] != CellType.Floor || !WallPlan.IsBuilt(g, i) || c.OwnWalls(i))
                    continue;
                for (int d = 0; d < 4; d++)
                {
                    bool wall = WallPlan.IsFace(g, i, d);
                    int nb = wall ? -1 : g.Neighbor(i, d);
                    // Above an opening into a lower space the wall goes on up to the ceiling.
                    bool above = !wall && nb >= 0 && g.CeilingStep(i, nb) && g.CeilingHeight[i] > g.CeilingHeight[nb];
                    if (!wall && !above)
                        continue;
                    var side = (Dir4)d;
                    Vector2 middle = g.Center(i) + (Vector2)side.Delta() * 0.5f, right = (Vector2)side.Opposite().Right().Delta();
                    // (A piece's own right hand is its x axis: facing the room, that is the direction right of its yaw.)
                    float yaw = side.Opposite().Yaw();
                    if (wall && foot != null)
                        Along(c, foot, i, middle, right, yaw, scale, module, false);
                    if (head != null && !g.Has(i, CellFlags.NoCeiling))
                        Along(c, head, i, middle, right, yaw, scale, module, true);
                }
            }
        }

        /// <summary>One module along a cell's edge, following the floor's or the ceiling's slope there.</summary>
        private static void Along(Ctx c, PieceMesh piece, int cell, Vector2 middle, Vector2 right, float yaw, float scale, float module, bool ceiling)
        {
            TileGrid g = c.G;
            float Height(Vector2 p) => ceiling ? GridSurface.Ceiling(g, cell, p) : GridSurface.Floor(g, cell, p);
            float h0 = Height(middle - right * 0.5f), h1 = Height(middle), h2 = Height(middle + right * 0.5f);
            Place(c.ChunkOf(cell), piece, middle * c.Cs, yaw, scale, v =>
            {
                float u = Mathf.Clamp01(v.x / module + 0.5f);
                return v.y + (u < 0.5f ? Mathf.Lerp(h0, h1, u * 2f) : Mathf.Lerp(h1, h2, u * 2f - 1f));
            });
        }

        private static void Pilaster(Ctx c, WallPlan.Spot s) =>
            Column(c, c.Kit.Pilaster, s.Cell, s.At, s.Side.Opposite().Yaw(), 1f, s.Arch >= 0 ? c.Plan.Arches[s.Arch].Spring : float.NaN);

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
                    DungeonSurface.Trim, true, Vector3.down);
                m.Quad(P(i, -half, under[i] + bevel), P(j, -half, under[j] + bevel), P(j, -half + bevel, under[j]), P(i, -half + bevel, under[i]),
                    DungeonSurface.Trim, true, left + Vector3.down);
                m.Quad(P(i, half - bevel, under[i]), P(j, half - bevel, under[j]), P(j, half, under[j] + bevel), P(i, half, under[i] + bevel),
                    DungeonSurface.Trim, true, right + Vector3.down);
                // The wall above it, on both sides.
                m.Quad(P(i, -half, under[i] + bevel), P(j, -half, under[j] + bevel), P(j, -half, over[j] + 0.1f), P(i, -half, over[i] + 0.1f),
                    DungeonSurface.BuiltWall, false, left);
                m.Quad(P(i, half, under[i] + bevel), P(j, half, under[j] + bevel), P(j, half, over[j] + 0.1f), P(i, half, over[i] + 0.1f),
                    DungeonSurface.BuiltWall, false, right);
            }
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
                PieceMesh piece = c.Kit.Pillar;
                float height = high - low;
                Place(c.ChunkOf(i), piece, g.Center(i) * c.Cs, 0f, c.Cs / c.Kit.ModuleSize, v => low + piece.Fit(v.y, height));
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
                bool passageNS = g.IsWalkable(g.Neighbor(i, 0)) && g.IsWalkable(g.Neighbor(i, 2));
                Vector2 at = twin >= 0 ? (g.Center(i) + g.Center(twin)) * 0.5f : g.Center(i);
                float low = g.FloorHeight[i], height = g.DoorwayHeight(i, c.O.DoorHeight);
                Place(c.ChunkOf(i), piece, at * c.Cs, passageNS ? 0f : 90f, c.Cs / c.Kit.ModuleSize, v => low + piece.Fit(v.y, height));
            }
        }

        // ------------------------------------------------------------------ high up on the walls

        private static void Features(Ctx c)
        {
            TileGrid g = c.G;
            var done = new HashSet<(int area, int side, int line)>();
            foreach (WallPlan.Run run in c.Plan.Runs)
            {
                if (run.Area < 0)
                {
                    CorridorFeatures(c, run);
                    continue;
                }
                if (!done.Add((run.Area, (int)run.Side, run.Line)))
                    continue;
                Area area = c.Floor.Areas[run.Area];
                WallFeatureInfo f = Pick(c, area, area.Id);
                if (f == null)
                    continue;
                // One in the middle of every bay of this wall where the wall is whole up there (over a door too).
                int from = run.AlongX ? area.Bounds.xMin : area.Bounds.yMin, to = run.AlongX ? area.Bounds.xMax : area.Bounds.yMax;
                int bays = WallPlan.Bays(to - from, c.Kit.Bay / c.Cs);
                for (int b = 0; b < bays; b++)
                    Feature(c, f, run, from + (to - from) * (b + 0.5f) / bays);
            }
        }

        private static void CorridorFeatures(Ctx c, WallPlan.Run run)
        {
            int every = Mathf.Max(2, Mathf.RoundToInt(c.Kit.CorridorBay / c.Cs));
            for (int k = run.From / every; k * every < run.To; k++)
            {
                WallFeatureInfo f = Pick(c, null, (k * 73856093) ^ (run.Line * 19349663) ^ (int)run.Side);
                if (f != null)
                    Feature(c, f, run, k * every + every * 0.5f);
            }
        }

        private static WallFeatureInfo Pick(Ctx c, Area area, int salt)
        {
            float total = 0f;
            foreach (WallFeatureInfo f in c.Kit.Features)
                if (f.Suits(area))
                    total += f.Weight;
            if (total <= 0f)
                return null;
            float roll = PlacementRandom.Value(c.O.Seed, 0x46454154, salt, area != null ? 1 : 0, 1) * total;
            foreach (WallFeatureInfo f in c.Kit.Features)
            {
                if (!f.Suits(area))
                    continue;
                roll -= f.Weight;
                if (roll <= 0f)
                    return PlacementRandom.Value(c.O.Seed, 0x46454154, salt, area != null ? 1 : 0, 2) < f.Chance ? f : null;
            }
            return null;
        }

        private static void Feature(Ctx c, WallFeatureInfo f, WallPlan.Run wall, float u)
        {
            TileGrid g = c.G;
            float half = (f.Piece.Bounds.extents.x + 0.1f) / c.Cs;
            int across = wall.Side == Dir4.North || wall.Side == Dir4.East ? wall.Line - 1 : wall.Line;
            int CellAt(float v)
            {
                int a = Mathf.FloorToInt(v);
                int x = wall.AlongX ? a : across, y = wall.AlongX ? across : a;
                return g.InBounds(x, y) ? g.Index(x, y) : -1;
            }
            int middle = CellAt(u);
            if (middle < 0 || !WallPlan.IsBuilt(g, middle) || g.Area[middle] != wall.Area || c.OwnWalls(middle))
                return;
            float bottom = GridSurface.Floor(g, middle, wall.At(u)) + f.Bottom;
            for (int k = 0; k <= 4; k++)
            {
                float v = u + (k * 0.5f - 1f) * half;
                int cell = CellAt(v);
                if (cell < 0 || g.Area[cell] != wall.Area || !WallPlan.IsBuilt(g, cell) || g.Has(cell, CellFlags.Niche | CellFlags.NoCeiling))
                    return;
                int beyond = g.Neighbor(cell, (int)wall.Side);
                if (!g.IsRock(beyond) && !(g.CeilingStep(cell, beyond) && g.CeilingHeight[beyond] + 0.1f <= bottom + f.Piece.Bounds.min.y))
                    return;
                if (GridSurface.Ceiling(g, cell, wall.At(v)) < bottom + f.Piece.Bounds.max.y + 0.15f ||
                    GridSurface.Ceiling(g, cell, wall.At(v)) - GridSurface.Floor(g, cell, wall.At(v)) < f.MinWallHeight)
                    return;
            }
            Place(c.ChunkOf(middle), f.Piece, wall.At(u) * c.Cs, wall.Side.Opposite().Yaw(), 1f, v => bottom + v.y);
        }
    }
}
