using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Turns a floor's grid into floor, wall and ceiling meshes - pure data, safe on a worker thread.
    ///
    /// The mesh is built over "squares" whose corners are four neighbouring cell centres. Walls always sit between an
    /// open and a solid cell, on the cell edge:
    /// <list type="bullet">
    /// <item><b>Built</b> squares are split into four quadrants (one per cell): crisp, straight walls along cell
    /// edges and square rooms.</item>
    /// <item><b>Natural</b> squares (all open corners are cave cells) use marching squares: walls cut corners
    /// diagonally, their contour points are shifted by noise (rough rock) and their middle bulges in and out, so caves
    /// look organic while staying exactly as walkable as the grid says (diagonal-only contacts never connect).</item>
    /// </list>
    /// Vertex heights are shared across squares (edge midpoints average the cells on both sides), so floors and
    /// ceilings are continuous: slopes in caves and ramps in corridors need no extra geometry. Stair wells, drop shafts
    /// and prefab rooms are left empty for their own builders.
    /// <para>Where built spaces of different height meet - a hall and the passage into it, a doorway, a niche - the ceiling
    /// steps down with a wall above the opening (<see cref="TileGrid.CeilingStep"/>).</para>
    /// <para>Chasms (islands, the void): no floor, cliffs from each island's edge down to the chasm's dark bottom (its
    /// own mesh, which catches fallers), rock walls from the bottom up to the ceiling, thin slabs for bridges.</para>
    /// <para>Roofed cells (undercity buildings) are built in two layers: below, the rooms and walls; above, the roof and
    /// the open cavern up to its sky - so buildings stand in an outdoor space.</para>
    /// </summary>
    public static class DungeonMesher
    {
        public sealed class Options
        {
            public float CellSize = 1.5f;
            public int ChunkCells = 24;
            public bool Ceilings = true;
            /// <summary>Leave built floors / walls / ceilings / door frames to the tile-kit builder.</summary>
            public bool SkipBuiltFloors;
            public bool SkipBuiltWalls;
            public bool SkipBuiltCeilings;
            public bool SkipBuiltDoorFrames;
            /// <summary>Per cell: the room's own building pieces (null = only the flags above). Those cells skip the generated pieces they replace.</summary>
            public RoomPiecesInfo[] CellPieces;
            public bool DoorFrames = true;
            public float TextureScale = 3f;
            /// <summary>Cave wall contour jitter, fraction of a cell (0..0.45).</summary>
            public float WallRoughness = 0.3f;
            /// <summary>Cave wall bulge (meters).</summary>
            public float WallBulge = 0.3f;
            public float DoorHeight = 2.6f;
            /// <summary>Flooded floors: water height above the floor's base; NaN = no water.</summary>
            public float WaterLevel = float.NaN;
            /// <summary>The theme's architecture: where it has a pillar or a door frame, only what collides is generated (see <see cref="WallDetails"/>).</summary>
            public WallKitInfo Walls;
        }

        private const float Skirt = RockFace.Skirt;
        /// <summary>Thickness of a bridge's slab over a chasm (meters).</summary>
        private const float BridgeThickness = 0.35f;

        private enum Sample : byte
        {
            Solid,
            Open,
            /// <summary>Stair well or prefab room: no geometry, no wall.</summary>
            Hole,
            /// <summary>Drop opening on the upper floor: no floor, no wall, but ceiling.</summary>
            Pit,
            /// <summary>Open air over a drop: no floor, a dark bottom far below, the ceiling above.</summary>
            Chasm,
        }

        private sealed class Ctx
        {
            public FloorLayout Floor;
            public TileGrid G;
            public Options O;
            public float Cs;
            /// <summary>Where the walls of caves stand.</summary>
            public RockFace Rock;
            public Dictionary<Vector2Int, MeshBuffers> Chunks;
            /// <summary>Door frames, per chunk (built separately: they collide but don't narrow the NavMesh).</summary>
            public Dictionary<Vector2Int, MeshBuffers> Frames;
            /// <summary>The chasm's bottom (built separately: its collider stays out of the NavMesh).</summary>
            public MeshBuffers Void;

            // Working arrays of the square being built, reused for every square of the floor (a floor is meshed on
            // one thread, one square at a time) instead of being allocated per square.
            public readonly int[] Cx = new int[4], Cy = new int[4];
            public readonly Sample[] Samples = new Sample[4];
            public readonly bool[] Skip = new bool[4], SkipCeiling = new bool[4];
            public readonly float[] EdgeFloor = new float[4], EdgeCeiling = new float[4], EdgeBottom = new float[4];
            /// <summary>Per corner of a square: the ceiling jumps between it and the next one; the ceiling at the square's centre on its side.</summary>
            public readonly bool[] Step = new bool[4];
            public readonly float[] CornerCeiling = new float[4];
            public readonly Vector3[] FloorCorners = new Vector3[4], CeilingCorners = new Vector3[4];
            public readonly bool[] RoofOpen = new bool[4], RoofRoofed = new bool[4], RoofSky = new bool[4], RoofHole = new bool[4];
            public readonly bool[] RoofInterior = new bool[4], RoofStreet = new bool[4];
            public readonly float[] RoofF = new float[4], RoofC = new float[4], RoofR = new float[4], RoofS = new float[4];
            public readonly List<List<(Vector2 p, float f, float ce, bool free)>> Polygons = new List<List<(Vector2 p, float f, float ce, bool free)>>();
            public readonly List<List<(Vector2 p, float f, float ce, bool free)>> PolygonPool = new List<List<(Vector2 p, float f, float ce, bool free)>>();
            public readonly List<((Vector2 p, float f, float ce, bool free) from, (Vector2 p, float f, float ce, bool free) to)> Cuts =
                new List<((Vector2 p, float f, float ce, bool free) from, (Vector2 p, float f, float ce, bool free) to)>();
        }

        public static FloorMeshData Build(FloorLayout floor, Options options)
        {
            var ctx = new Ctx
            {
                Floor = floor,
                G = floor.Grid,
                O = options,
                Cs = options.CellSize,
                Rock = new RockFace(floor.Grid, floor.Index, options.WallRoughness, options.WallBulge, options.CellSize),
                Chunks = new Dictionary<Vector2Int, MeshBuffers>(),
                Frames = new Dictionary<Vector2Int, MeshBuffers>(),
            };
            TileGrid g = ctx.G;
            ctx.Void = new MeshBuffers { TextureScale = options.TextureScale };
            for (int sy = -1; sy < g.Height; sy++)
                for (int sx = -1; sx < g.Width; sx++)
                    BuildSquare(ctx, sx, sy);

            if (options.DoorFrames)
                BuildDoorFrames(ctx);
            if (HasPillarModel(ctx))
                BuildPillarCells(ctx);

            var data = new FloorMeshData { Floor = floor.Index };
            if (!float.IsNaN(options.WaterLevel))
                data.Liquid = BuildWater(ctx, options.WaterLevel);
            if (!ctx.Void.IsEmpty)
            {
                ctx.Void.FinishNormals();
                data.Void = ctx.Void;
            }
            Finish(ctx, ctx.Chunks, data.Chunks);
            Finish(ctx, ctx.Frames, data.Frames);
            return data;
        }

        /// <summary>The chunks that hold something, in a fixed order; rock goes on smoothly from one to the next.</summary>
        private static void Finish(Ctx c, Dictionary<Vector2Int, MeshBuffers> chunks, List<MeshBuffers> into)
        {
            var keys = new List<Vector2Int>(chunks.Keys);
            keys.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
            foreach (Vector2Int k in keys)
                if (!chunks[k].IsEmpty)
                    into.Add(chunks[k]);
            // Chunks meet on lines through the centres of cells (see ChunkFor).
            float size = Mathf.Max(4, c.O.ChunkCells) * c.Cs, half = 0.5f * c.Cs;
            bool OnALine(float at)
            {
                float q = (at + half) / size;
                return Mathf.Abs(q - Mathf.Round(q)) * size < 0.01f;
            }
            MeshBuffers.JoinNormals(into, v => OnALine(v.x) || OnALine(v.z));
            foreach (MeshBuffers m in into)
                m.FinishNormals();
        }

        // ------------------------------------------------------------------ samples

        private static Sample Classify(Ctx c, int x, int y)
        {
            TileGrid g = c.G;
            if (!g.InBounds(x, y))
                return Sample.Solid;
            int i = x + y * g.Width;
            switch (g.Type[i])
            {
                case CellType.Floor:
                case CellType.Door:
                    return g.Has(i, CellFlags.Prefab) ? Sample.Hole : Sample.Open;
                case CellType.Link:
                    return g.Has(i, CellFlags.Pit) ? Sample.Pit : Sample.Hole;
                default:
                    return g.Has(i, CellFlags.Chasm) ? Sample.Chasm : Sample.Solid;
            }
        }

        private static bool Flag(Ctx c, int x, int y, CellFlags flag) => c.G.InBounds(x, y) && c.G.Has(x + y * c.G.Width, flag);

        /// <summary>The room pieces of a cell (null = none, or no room pieces at all).</summary>
        private static RoomPiecesInfo PiecesAt(Ctx c, int x, int y)
        {
            if (c.O.CellPieces == null || !c.G.InBounds(x, y))
                return null;
            return c.O.CellPieces[x + y * c.G.Width];
        }

        private static bool Organic(Ctx c, int x, int y)
        {
            return c.G.InBounds(x, y) && c.G.Has(x + y * c.G.Width, CellFlags.Organic);
        }

        /// <summary>A square is natural when every open corner is a cave cell and nothing in it is a hole or roofless.</summary>
        private static bool SquareOrganic(Ctx c, int sx, int sy) => c.Rock.Natural(sx, sy);

        private static Vector3 CornerPos(Ctx c, int x, int y, float height) => new Vector3((x + 0.5f) * c.Cs, height, (y + 0.5f) * c.Cs);

        /// <summary>Corner k of a square on the ground plane (x, z): the centre of its cell.</summary>
        private static Vector2 CornerXZ(Ctx c, int[] cx, int[] cy, int k) => new Vector2((cx[k] + 0.5f) * c.Cs, (cy[k] + 0.5f) * c.Cs);

        private static float FloorH(Ctx c, int x, int y) => c.G.FloorHeight[x + y * c.G.Width];

        private static float CeilH(Ctx c, int x, int y) => c.G.CeilingHeight[x + y * c.G.Width];

        // ------------------------------------------------------------------ squares

        private static MeshBuffers ChunkFor(Ctx c, int sx, int sy) => ChunkFor(c, c.Chunks, sx, sy);

        private static MeshBuffers ChunkFor(Ctx c, Dictionary<Vector2Int, MeshBuffers> chunks, int sx, int sy)
        {
            int cs = Mathf.Max(4, c.O.ChunkCells);
            var key = new Vector2Int(Mathf.FloorToInt((sx + 1) / (float)cs), Mathf.FloorToInt((sy + 1) / (float)cs));
            if (!chunks.TryGetValue(key, out MeshBuffers m))
            {
                m = new MeshBuffers { Chunk = key, TextureScale = c.O.TextureScale };
                chunks[key] = m;
            }
            return m;
        }

        private static void BuildSquare(Ctx c, int sx, int sy)
        {
            // Corners in counter-clockwise order (seen from above): 0 (sx,sy), 1 (sx+1,sy), 2 (sx+1,sy+1), 3 (sx,sy+1).
            int[] cx = c.Cx, cy = c.Cy;
            cx[0] = sx; cx[1] = sx + 1; cx[2] = sx + 1; cx[3] = sx;
            cy[0] = sy; cy[1] = sy; cy[2] = sy + 1; cy[3] = sy + 1;
            Sample[] s = c.Samples;
            bool anyOpen = false, roofed = false;
            for (int k = 0; k < 4; k++)
            {
                s[k] = Classify(c, cx[k], cy[k]);
                anyOpen |= s[k] == Sample.Open || s[k] == Sample.Pit || s[k] == Sample.Chasm;
                roofed |= Flag(c, cx[k], cy[k], CellFlags.Roofed);
            }
            if (!anyOpen && !roofed)
                return;

            MeshBuffers m = ChunkFor(c, sx, sy);
            if (roofed && c.G.RoofHeight != null)
                RoofSquare(c, m, cx, cy, s);
            else if (!anyOpen)
                return;
            else if (SquareOrganic(c, sx, sy))
                MarchingSquare(c, m, sx, sy, cx, cy, s);
            else
                BlockySquare(c, m, cx, cy, s);
        }

        /// <summary>Height at the midpoint of the sample edge between corners a and b (average of the open ones).</summary>
        private static float EdgeHeight(Ctx c, int[] cx, int[] cy, Sample[] s, int a, int b, bool ceiling)
        {
            float sum = 0f;
            int n = 0;
            if (Counts(s[a], ceiling)) { sum += ceiling ? CeilH(c, cx[a], cy[a]) : FloorH(c, cx[a], cy[a]); n++; }
            if (Counts(s[b], ceiling)) { sum += ceiling ? CeilH(c, cx[b], cy[b]) : FloorH(c, cx[b], cy[b]); n++; }
            return n > 0 ? sum / n : 0f;
        }

        private static float CenterHeight(Ctx c, int[] cx, int[] cy, Sample[] s, bool ceiling)
        {
            float sum = 0f;
            int n = 0;
            for (int k = 0; k < 4; k++)
            {
                if (!Counts(s[k], ceiling))
                    continue;
                sum += ceiling ? CeilH(c, cx[k], cy[k]) : FloorH(c, cx[k], cy[k]);
                n++;
            }
            return n > 0 ? sum / n : 0f;
        }

        /// <summary>Samples that contribute to a vertex height: open cells, and pits and chasms for ceilings.</summary>
        private static bool Counts(Sample s, bool ceiling) => s == Sample.Open || (ceiling && (s == Sample.Pit || s == Sample.Chasm));

        /// <summary>The ceiling jumps between two corners of a square (see <see cref="TileGrid.CeilingStep"/>).</summary>
        private static bool Steps(Ctx c, int[] cx, int[] cy, int a, int b) =>
            c.G.InBounds(cx[a], cy[a]) && c.G.InBounds(cx[b], cy[b]) && c.G.CeilingStep(c.G.Index(cx[a], cy[a]), c.G.Index(cx[b], cy[b]));

        /// <summary>A corner with the chasm's bottom below it: open chasm, or a bridge over it.</summary>
        private static bool OverChasm(Ctx c, int[] cx, int[] cy, Sample[] s, int k) =>
            s[k] == Sample.Chasm || (s[k] == Sample.Open && Flag(c, cx[k], cy[k], CellFlags.Chasm));

        /// <summary>The chasm's bottom under a corner (a bridge stores its deck height, so its bottom is the nearby chasm's).</summary>
        private static float CornerBottom(Ctx c, int[] cx, int[] cy, Sample[] s, int k) =>
            s[k] == Sample.Chasm ? FloorH(c, cx[k], cy[k]) : ChasmBottomNear(c, cx[k], cy[k]);

        /// <summary>Height of a chasm's bottom at an edge midpoint / the square's centre (average of the corners over the chasm).</summary>
        private static float BottomHeight(Ctx c, int[] cx, int[] cy, Sample[] s, int a, int b)
        {
            float sum = 0f;
            int n = 0;
            for (int k = 0; k < 4; k++)
            {
                if ((a >= 0 && k != a && k != b) || !OverChasm(c, cx, cy, s, k))
                    continue;
                sum += CornerBottom(c, cx, cy, s, k);
                n++;
            }
            return n > 0 ? sum / n : 0f;
        }

        // ------------------------------------------------------------------ built squares

        private static void BlockySquare(Ctx c, MeshBuffers m, int[] cx, int[] cy, Sample[] s)
        {
            float cs = c.Cs;
            // Square-local points (x, z): corners, edge midpoints e0..e3, centre.
            Vector2 P(int k) => new Vector2((cx[k] + 0.5f) * cs, (cy[k] + 0.5f) * cs);
            Vector2 E(int k) => (P(k) + P((k + 1) & 3)) * 0.5f;
            Vector2 M = (P(0) + P(2)) * 0.5f;

            bool[] skip = c.Skip;
            bool[] skipCeiling = c.SkipCeiling;
            for (int k = 0; k < 4; k++)
            {
                bool built = s[k] == Sample.Open && !Organic(c, cx[k], cy[k]);
                RoomPiecesInfo rp = PiecesAt(c, cx[k], cy[k]);
                skip[k] = built && (c.O.SkipBuiltFloors || (rp != null && rp.Floor));
                skipCeiling[k] = built && (c.O.SkipBuiltCeilings || (rp != null && rp.Ceiling));
            }

            float mF = CenterHeight(c, cx, cy, s, false), mC = CenterHeight(c, cx, cy, s, true);
            float[] eF = c.EdgeFloor;
            float[] eC = c.EdgeCeiling;
            for (int k = 0; k < 4; k++)
            {
                eF[k] = EdgeHeight(c, cx, cy, s, k, (k + 1) & 3, false);
                eC[k] = EdgeHeight(c, cx, cy, s, k, (k + 1) & 3, true);
            }

            // Where built spaces of different height meet, each side keeps its own ceiling up to the edge.
            bool[] step = c.Step;
            float[] cC = c.CornerCeiling;
            bool steps = false;
            for (int k = 0; k < 4; k++)
            {
                step[k] = Steps(c, cx, cy, k, (k + 1) & 3);
                steps |= step[k];
                cC[k] = mC;
            }
            bool across02 = Steps(c, cx, cy, 0, 2), across13 = Steps(c, cx, cy, 1, 3);
            steps |= across02 || across13;
            if (steps)
                for (int k = 0; k < 4; k++)
                {
                    if (!Counts(s[k], true))
                        continue;
                    float sum = CeilH(c, cx[k], cy[k]);
                    int count = 1;
                    for (int o = 1; o < 4; o++)
                    {
                        int j = (k + o) & 3;
                        if (!Counts(s[j], true) || (o == 1 ? step[k] : o == 3 ? step[j] : (k & 1) == 0 ? across02 : across13))
                            continue;
                        sum += CeilH(c, cx[j], cy[j]);
                        count++;
                    }
                    cC[k] = sum / count;
                }

            // Whole square open and alike: one quad per surface.
            bool allOpen = s[0] == Sample.Open && s[1] == Sample.Open && s[2] == Sample.Open && s[3] == Sample.Open;
            bool sameStyle = allOpen && !steps && !skip[0] && !skip[1] && !skip[2] && !skip[3] &&
                             !skipCeiling[0] && !skipCeiling[1] && !skipCeiling[2] && !skipCeiling[3];
            bool organic0 = Organic(c, cx[0], cy[0]);
            bool outdoor0 = Flag(c, cx[0], cy[0], CellFlags.Outdoor);
            for (int k = 1; k < 4 && sameStyle; k++)
                sameStyle = Organic(c, cx[k], cy[k]) == organic0 && Flag(c, cx[k], cy[k], CellFlags.Outdoor) == outdoor0 &&
                            !Flag(c, cx[k], cy[k], CellFlags.Chasm);
            sameStyle &= !Flag(c, cx[0], cy[0], CellFlags.Chasm);
            bool anyNoCeiling = false;
            for (int k = 0; k < 4; k++)
                anyNoCeiling |= s[k] == Sample.Open && c.G.Has(cx[k] + cy[k] * c.G.Width, CellFlags.NoCeiling);

            if (sameStyle)
            {
                DungeonSurface fs = organic0 ? DungeonSurface.CaveFloor : DungeonSurface.BuiltFloor;
                DungeonSurface ce = organic0 || outdoor0 ? DungeonSurface.CaveCeiling : DungeonSurface.BuiltCeiling;
                Vector3[] f = c.FloorCorners;
                Vector3[] cl = c.CeilingCorners;
                for (int k = 0; k < 4; k++)
                {
                    f[k] = new Vector3(P(k).x, FloorH(c, cx[k], cy[k]), P(k).y);
                    cl[k] = new Vector3(P(k).x, CeilH(c, cx[k], cy[k]), P(k).y);
                }
                m.Quad(f[0], f[1], f[2], f[3], fs, organic0, Vector3.up);
                if (c.O.Ceilings && !anyNoCeiling)
                {
                    if (GridSurface.FoldsAcross(cl[0].y, cl[1].y, cl[2].y, cl[3].y))
                        m.Quad(cl[1], cl[2], cl[3], cl[0], ce, organic0, Vector3.down);
                    else
                        m.Quad(cl[0], cl[1], cl[2], cl[3], ce, organic0, Vector3.down);
                    return;
                }
            }

            // Chasm bottoms: per edge midpoint and at the centre (chasm corners only).
            float[] eB = c.EdgeBottom;
            for (int k = 0; k < 4; k++)
                eB[k] = BottomHeight(c, cx, cy, s, k, (k + 1) & 3);
            float mB = BottomHeight(c, cx, cy, s, -1, -1);

            // Quadrants: k owns (P(k), E(k), M, E(k-1)).
            for (int k = 0; k < 4; k++)
            {
                bool pit = s[k] == Sample.Pit, chasm = s[k] == Sample.Chasm;
                if (s[k] != Sample.Open && !pit && !chasm)
                    continue;
                bool organic = Organic(c, cx[k], cy[k]);
                bool outdoor = Flag(c, cx[k], cy[k], CellFlags.Outdoor) || chasm;
                int prev = (k + 3) & 3;
                Vector2 a = P(k), b = E(k), d = E(prev);
                if (!pit && !chasm && !sameStyle && !skip[k])
                {
                    var fa = new Vector3(a.x, FloorH(c, cx[k], cy[k]), a.y);
                    var fb = new Vector3(b.x, eF[k], b.y);
                    var fm = new Vector3(M.x, mF, M.y);
                    var fd = new Vector3(d.x, eF[prev], d.y);
                    m.Quad(fa, fb, fm, fd, organic ? DungeonSurface.CaveFloor : DungeonSurface.BuiltFloor, organic, Vector3.up);
                }
                if (s[k] == Sample.Open && Flag(c, cx[k], cy[k], CellFlags.Chasm))
                {
                    // A bridge: the underside of its slab.
                    float t = BridgeThickness;
                    m.Quad(new Vector3(a.x, FloorH(c, cx[k], cy[k]) - t, a.y), new Vector3(b.x, eF[k] - t, b.y), new Vector3(M.x, mF - t, M.y),
                        new Vector3(d.x, eF[prev] - t, d.y), DungeonSurface.Trim, false, Vector3.down);
                }
                if (OverChasm(c, cx, cy, s, k))
                {
                    // The dark bottom, far below (under bridges too).
                    c.Void.Quad(new Vector3(a.x, CornerBottom(c, cx, cy, s, k), a.y), new Vector3(b.x, eB[k], b.y), new Vector3(M.x, mB, M.y),
                        new Vector3(d.x, eB[prev], d.y), DungeonSurface.Void, false, Vector3.up);
                }

                if (c.O.Ceilings && !skipCeiling[k] && !c.G.Has(cx[k] + cy[k] * c.G.Width, CellFlags.NoCeiling))
                {
                    float own = CeilH(c, cx[k], cy[k]);
                    var ca = new Vector3(a.x, own, a.y);
                    var cb = new Vector3(b.x, step[k] ? own : eC[k], b.y);
                    var cmm = new Vector3(M.x, cC[k], M.y);
                    var cd = new Vector3(d.x, step[prev] ? own : eC[prev], d.y);
                    m.Quad(ca, cb, cmm, cd, organic || outdoor ? DungeonSurface.CaveCeiling : DungeonSurface.BuiltCeiling, organic, Vector3.down);
                }
            }

            // Walls on the half-midlines between quadrants: segment E(k)..M separates corners k and k+1.
            for (int k = 0; k < 4; k++)
            {
                int n = (k + 1) & 3;
                int open = -1;
                if (s[k] == Sample.Open && s[n] == Sample.Solid)
                    open = k;
                else if (s[n] == Sample.Open && s[k] == Sample.Solid)
                    open = n;
                BridgeFoot(c, m, cx, cy, s, k, n, E(k), M, eF[k], mF, eB[k], mB);
                if (step[k])
                {
                    // The wall above an opening: from the lower ceiling up to the higher one, seen from the higher side.
                    float ck = CeilH(c, cx[k], cy[k]), cn = CeilH(c, cx[n], cy[n]);
                    int high = ck > cn ? k : n, low = ck > cn ? n : k;
                    if (c.O.SkipBuiltWalls || (PiecesAt(c, cx[high], cy[high]) is RoomPiecesInfo hp && hp.Wall))
                        continue;   // (the tile kit's walls)
                    Vector2 at = E(k), up = P(high) - (P(k) + P(n)) * 0.5f;
                    m.Quad(new Vector3(at.x, Mathf.Min(ck, cn), at.y), new Vector3(M.x, Mathf.Min(cC[low], cC[high]), M.y),
                        new Vector3(M.x, cC[high] + Skirt, M.y), new Vector3(at.x, Mathf.Max(ck, cn) + Skirt, at.y),
                        DungeonSurface.BuiltWall, false, new Vector3(up.x, 0f, up.y));
                    continue;
                }
                if (open < 0)
                {
                    ChasmWall(c, m, cx, cy, s, k, n, E(k), M, eF[k], mF, eC[k], mC, eB[k], mB);
                    continue;
                }
                bool organic = Organic(c, cx[open], cy[open]);
                if (!organic && (c.O.SkipBuiltWalls || (PiecesAt(c, cx[open], cy[open]) is RoomPiecesInfo wp && wp.Wall)))
                    continue;
                int solid = open == k ? n : k;
                if (HasPillarModel(c) && c.G.InBounds(cx[solid], cy[solid]) && WallPlan.IsLonePillar(c.G, c.G.Index(cx[solid], cy[solid])))
                    continue;   // (the theme's pillar stands there: see BuildPillarCells)
                Vector2 e = E(k);
                Vector2 toOpen = P(open) - (P(k) + P(n)) * 0.5f;
                var facing = new Vector3(toOpen.x, 0f, toOpen.y);
                float f0 = eF[k], f1 = mF, c0 = eC[k], c1 = cC[open];
                var b0 = new Vector3(e.x, f0 - Skirt, e.y);
                var b1 = new Vector3(M.x, f1 - Skirt, M.y);
                var t1 = new Vector3(M.x, c1 + Skirt, M.y);
                var t0 = new Vector3(e.x, c0 + Skirt, e.y);
                m.Quad(b0, b1, t1, t0, organic ? DungeonSurface.CaveWall : DungeonSurface.BuiltWall, false, facing);
            }
        }

        /// <summary>
        /// The walls of a chasm on the segment E..M between corners k and n: an island's cliff (or a bridge's edge) down to
        /// the chasm's bottom, or the rock wall from the bottom up to the ceiling.
        /// </summary>
        private static void ChasmWall(Ctx c, MeshBuffers m, int[] cx, int[] cy, Sample[] s, int k, int n,
            Vector2 e, Vector2 M, float eF, float mF, float eC, float mC, float eB, float mB)
        {
            int chasm = s[k] == Sample.Chasm ? k : (s[n] == Sample.Chasm ? n : -1);
            if (chasm < 0)
                return;
            int other = chasm == k ? n : k;
            Vector2 toChasm = CornerXZ(c, cx, cy, chasm) - (CornerXZ(c, cx, cy, k) + CornerXZ(c, cx, cy, n)) * 0.5f;
            var facing = new Vector3(toChasm.x, 0f, toChasm.y);
            if (s[other] == Sample.Open)
            {
                bool bridge = Flag(c, cx[other], cy[other], CellFlags.Chasm);
                bool organic = Organic(c, cx[other], cy[other]);
                float b0 = bridge ? eF - BridgeThickness : eB, b1 = bridge ? mF - BridgeThickness : mB;
                m.Quad(new Vector3(e.x, b0, e.y), new Vector3(M.x, b1, M.y), new Vector3(M.x, mF, M.y), new Vector3(e.x, eF, e.y),
                    bridge ? DungeonSurface.Trim : (organic ? DungeonSurface.CaveWall : DungeonSurface.BuiltWall), false, facing);
            }
            else if (s[other] == Sample.Solid)
            {
                m.Quad(new Vector3(e.x, eB - Skirt, e.y), new Vector3(M.x, mB - Skirt, M.y), new Vector3(M.x, mC + Skirt, M.y), new Vector3(e.x, eC + Skirt, e.y),
                    DungeonSurface.CaveWall, false, facing);
            }
        }

        /// <summary>
        /// Where a bridge meets an island, a ledge or the rock wall on the segment E..M between corners k and n: the cliff
        /// under the bridge, from the chasm's bottom up to the bridge's deck (without it the island's rock column, or the
        /// rock, would be open under every bridge end).
        /// </summary>
        private static void BridgeFoot(Ctx c, MeshBuffers m, int[] cx, int[] cy, Sample[] s, int k, int n,
            Vector2 e, Vector2 M, float eF, float mF, float eB, float mB)
        {
            bool bk = s[k] == Sample.Open && Flag(c, cx[k], cy[k], CellFlags.Chasm);
            bool bn = s[n] == Sample.Open && Flag(c, cx[n], cy[n], CellFlags.Chasm);
            if (bk == bn)
                return;
            int bridge = bk ? k : n, other = bk ? n : k;
            bool land = (s[other] == Sample.Open && !Flag(c, cx[other], cy[other], CellFlags.Chasm)) || s[other] == Sample.Solid;
            if (!land)
                return;
            Vector2 toBridge = CornerXZ(c, cx, cy, bridge) - (CornerXZ(c, cx, cy, k) + CornerXZ(c, cx, cy, n)) * 0.5f;
            var facing = new Vector3(toBridge.x, 0f, toBridge.y);
            m.Quad(new Vector3(e.x, eB - Skirt, e.y), new Vector3(M.x, mB - Skirt, M.y), new Vector3(M.x, mF, M.y), new Vector3(e.x, eF, e.y),
                s[other] == Sample.Solid || Organic(c, cx[other], cy[other]) ? DungeonSurface.CaveWall : DungeonSurface.BuiltWall, false, facing);
        }

        /// <summary>
        /// The chasm's bottom under a bridge cell (a bridge stores its deck height): the highest one within three cells.
        /// Never the deepest: under the bridge there may be a room of the floor below, which <see cref="ChasmDepth"/> keeps
        /// the chasm round it clear of.
        /// </summary>
        private static float ChasmBottomNear(Ctx c, int x, int y)
        {
            TileGrid g = c.G;
            float bottom = float.MinValue;
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    if (!g.InBounds(x + dx, y + dy))
                        continue;
                    int i = g.Index(x + dx, y + dy);
                    if (g.IsChasm(i))
                        bottom = Mathf.Max(bottom, g.FloorHeight[i]);
                }
            return bottom == float.MinValue ? -6f : bottom;
        }

        // ------------------------------------------------------------------ roofed squares (undercity buildings)

        /// <summary>
        /// A square with roofed corners, in two layers. Below: floors, room ceilings, walls (a street's façade stops at the
        /// roof; a doorway gets a header up to the roof). Above: roof caps over the buildings and the open cavern - its sky -
        /// over everything, with rock walls from the roofs up to the sky where the city meets the cavern wall.
        /// </summary>
        private static void RoofSquare(Ctx c, MeshBuffers m, int[] cx, int[] cy, Sample[] s)
        {
            TileGrid g = c.G;
            float cs = c.Cs;
            Vector2 P(int k) => new Vector2((cx[k] + 0.5f) * cs, (cy[k] + 0.5f) * cs);
            Vector2 E(int k) => (P(k) + P((k + 1) & 3)) * 0.5f;
            Vector2 M = (P(0) + P(2)) * 0.5f;

            // Corner layers: open (walkable), roofed (a building: walls stop at its roof), sky (open cavern above).
            bool[] open = c.RoofOpen;
            bool[] roof = c.RoofRoofed;
            bool[] sky = c.RoofSky;
            bool[] hole = c.RoofHole;
            float[] F = c.RoofF;
            float[] C = c.RoofC;
            float[] R = c.RoofR;
            float[] S = c.RoofS;
            for (int k = 0; k < 4; k++)
            {
                open[k] = s[k] == Sample.Open;
                hole[k] = s[k] == Sample.Hole || s[k] == Sample.Pit;
                roof[k] = !hole[k] && Flag(c, cx[k], cy[k], CellFlags.Roofed);
                sky[k] = open[k] || roof[k];
                // (The arrays are reused: a corner outside the grid has no heights.)
                F[k] = C[k] = R[k] = S[k] = 0f;
                if (!g.InBounds(cx[k], cy[k]))
                    continue;
                int i = cx[k] + cy[k] * g.Width;
                F[k] = g.FloorHeight[i];
                C[k] = g.CeilingHeight[i];
                R[k] = roof[k] ? g.RoofHeight[i] : 0f;
                S[k] = roof[k] ? g.SkyHeight[i] : C[k];
            }

            // Averages over the corners of one layer, at an edge midpoint (a, b) or the centre (a = -1).
            float Avg(float[] v, bool[] use, int a, int b)
            {
                float sum = 0f;
                int n = 0;
                for (int k = 0; k < 4; k++)
                {
                    if ((a >= 0 && k != a && k != b) || !use[k])
                        continue;
                    sum += v[k];
                    n++;
                }
                return n > 0 ? sum / n : 0f;
            }
            bool[] interior = c.RoofInterior;
            bool[] street = c.RoofStreet;
            for (int k = 0; k < 4; k++)
            {
                interior[k] = open[k] && roof[k];
                street[k] = open[k] && !roof[k];
            }

            Vector3 V(Vector2 p, float y) => new Vector3(p.x, y, p.y);

            for (int k = 0; k < 4; k++)
            {
                int prev = (k + 3) & 3, next = (k + 1) & 3;
                Vector2 a = P(k), b = E(k), d = E(prev);
                if (open[k])
                {
                    // Floor.
                    m.Quad(V(a, F[k]), V(b, Avg(F, open, k, next)), V(M, Avg(F, open, -1, -1)), V(d, Avg(F, open, prev, k)),
                        DungeonSurface.BuiltFloor, false, Vector3.up);
                }
                if (interior[k] && c.O.Ceilings)
                {
                    // The room's ceiling.
                    m.Quad(V(a, C[k]), V(b, Avg(C, interior, k, next)), V(M, Avg(C, interior, -1, -1)), V(d, Avg(C, interior, prev, k)),
                        DungeonSurface.BuiltCeiling, false, Vector3.down);
                }
                bool roofless = g.InBounds(cx[k], cy[k]) && g.Has(cx[k] + cy[k] * g.Width, CellFlags.NoCeiling);
                if (roof[k] && !roofless)
                {
                    // The roof, seen from the street and from above (not over a drop's landing: fallers come through).
                    m.Quad(V(a, R[k]), V(b, Avg(R, roof, k, next)), V(M, Avg(R, roof, -1, -1)), V(d, Avg(R, roof, prev, k)),
                        DungeonSurface.Trim, false, Vector3.up);
                }
                if (sky[k] && c.O.Ceilings && !g.Has(cx[k] + cy[k] * g.Width, CellFlags.NoCeiling))
                {
                    // The cavern's sky over streets and buildings alike.
                    m.Quad(V(a, S[k]), V(b, Avg(S, sky, k, next)), V(M, Avg(S, sky, -1, -1)), V(d, Avg(S, sky, prev, k)),
                        DungeonSurface.CaveCeiling, false, Vector3.down);
                }
            }

            // Walls on the half-midlines: segment E(k)..M separates corners k and n.
            for (int k = 0; k < 4; k++)
            {
                int n = (k + 1) & 3;
                Vector2 e = E(k);
                void Wall(int toward, float[] lo, bool[] loUse, float[] hi, bool[] hiUse, DungeonSurface surface, int edgeA = -2)
                {
                    float b0 = Avg(lo, loUse, k, n), b1 = Avg(lo, loUse, -1, -1), t0 = Avg(hi, hiUse, k, n), t1 = Avg(hi, hiUse, -1, -1);
                    if (t0 <= b0 + 0.01f && t1 <= b1 + 0.01f)
                        return;
                    Vector2 to = P(toward) - (P(k) + P(n)) * 0.5f;
                    m.Quad(V(e, b0 - Skirt), V(M, b1 - Skirt), V(M, t1 + Skirt), V(e, t0 + Skirt), surface, false, new Vector3(to.x, 0f, to.y));
                }
                for (int side = 0; side < 2; side++)
                {
                    int x = side == 0 ? k : n, y = side == 0 ? n : k;   // x: the corner the wall faces
                    bool xRock = !sky[x] && !hole[x] && s[x] == Sample.Solid, yRock = !sky[y] && !hole[y] && s[y] == Sample.Solid;
                    if (street[x] && yRock)
                        Wall(x, F, open, S, sky, DungeonSurface.BuiltWall);                    // street against rock: up to the sky
                    else if (street[x] && roof[y] && !open[y])
                        Wall(x, F, open, R, roof, DungeonSurface.BuiltWall);                   // a façade, up to the roof
                    else if (street[x] && interior[y])
                        Wall(x, C, interior, R, roof, DungeonSurface.BuiltWall);               // above a doorway, up to the roof
                    else if (interior[x] && (yRock || (roof[y] && !open[y])))
                        Wall(x, F, open, C, interior, DungeonSurface.BuiltWall);               // an inside wall
                    if (roof[x] && (yRock || hole[y]))
                        Wall(x, R, roof, S, sky, DungeonSurface.CaveWall);                     // above the roof: the cavern wall
                }
            }
        }

        // ------------------------------------------------------------------ natural squares

        /// <summary>
        /// Contour point on the sample edge from corner a to corner b (one open, one solid), jittered for rough rock (see
        /// <see cref="RockFace"/>). Always worked out from the open cell, so both squares sharing this edge get the same point.
        /// </summary>
        private static Vector2 ContourPoint(Ctx c, int[] cx, int[] cy, Sample[] s, int a, int b)
        {
            int open = s[a] == Sample.Open ? a : b, solid = open == a ? b : a;
            return c.Rock.Foot(cx[open], cy[open], cx[solid] - cx[open], cy[solid] - cy[open]);
        }

        private static void MarchingSquare(Ctx c, MeshBuffers m, int sx, int sy, int[] cx, int[] cy, Sample[] s)
        {
            bool o0 = s[0] == Sample.Open, o1 = s[1] == Sample.Open, o2 = s[2] == Sample.Open, o3 = s[3] == Sample.Open;
            bool saddle = (o0 && o2 && !o1 && !o3) || (o1 && o3 && !o0 && !o2);

            // Polygons of open ground (counter-clockwise), and the cuts where walls go.
            // Points carry "free": whether both squares sharing the point are natural (so the wall may bulge there -
            // a point shared with a straight built wall must stay put, or a sliver would open between them) and the passage
            // is more than one cell wide.
            // (The lists are the floor's working lists, reused for every natural square.)
            List<List<(Vector2 p, float f, float ce, bool free)>> polygons = c.Polygons;
            List<((Vector2 p, float f, float ce, bool free) from, (Vector2 p, float f, float ce, bool free) to)> cuts = c.Cuts;
            polygons.Clear();
            cuts.Clear();
            int polygonsTaken = 0;
            List<(Vector2 p, float f, float ce, bool free)> NewPolygon()
            {
                if (polygonsTaken == c.PolygonPool.Count)
                    c.PolygonPool.Add(new List<(Vector2 p, float f, float ce, bool free)>(8));
                List<(Vector2 p, float f, float ce, bool free)> polygon = c.PolygonPool[polygonsTaken++];
                polygon.Clear();
                return polygon;
            }

            (Vector2, float, float, bool) Corner(int k) => (new Vector2((cx[k] + 0.5f) * c.Cs, (cy[k] + 0.5f) * c.Cs), FloorH(c, cx[k], cy[k]), CeilH(c, cx[k], cy[k]), false);
            (Vector2, float, float, bool) Edge(int k)
            {
                int n = (k + 1) & 3;
                int open = s[k] == Sample.Open ? k : n, solid = open == k ? n : k;
                return (ContourPoint(c, cx, cy, s, k, n), FloorH(c, cx[open], cy[open]), CeilH(c, cx[open], cy[open]),
                    c.Rock.Leans(cx[open], cy[open], cx[solid] - cx[open], cy[solid] - cy[open]));
            }

            if (saddle)
            {
                // Diagonal contact: two separate corners (the grid doesn't connect them either).
                for (int k = 0; k < 4; k++)
                {
                    if (s[k] != Sample.Open)
                        continue;
                    int prev = (k + 3) & 3;
                    List<(Vector2 p, float f, float ce, bool free)> poly = NewPolygon();
                    poly.Add(Corner(k));
                    poly.Add(Edge(k));
                    poly.Add(Edge(prev));
                    polygons.Add(poly);
                    cuts.Add((Edge(k), Edge(prev)));
                }
            }
            else
            {
                List<(Vector2 p, float f, float ce, bool free)> poly = NewPolygon();
                int firstEdge = -1;
                for (int k = 0; k < 4; k++)
                {
                    int n = (k + 1) & 3;
                    if (s[k] == Sample.Open)
                        poly.Add(Corner(k));
                    if ((s[k] == Sample.Open) != (s[n] == Sample.Open))
                        poly.Add(Edge(k));
                }
                polygons.Add(poly);
                // The cut runs between the two edge points, from the one entered after an open corner.
                for (int k = 0; k < 4; k++)
                {
                    int n = (k + 1) & 3;
                    if (s[k] == Sample.Open && s[n] != Sample.Open)
                        firstEdge = k;
                }
                if (firstEdge >= 0)
                {
                    int second = -1;
                    for (int k = 0; k < 4; k++)
                    {
                        int n = (k + 1) & 3;
                        if (s[k] != Sample.Open && s[n] == Sample.Open)
                            second = k;
                    }
                    if (second >= 0)
                        cuts.Add((Edge(firstEdge), Edge(second)));
                }
            }

            foreach (var poly in polygons)
            {
                if (poly.Count < 3)
                    continue;
                for (int i = 1; i < poly.Count - 1; i++)
                {
                    var a = poly[0];
                    var b = poly[i];
                    var d = poly[i + 1];
                    m.Triangle(new Vector3(a.p.x, a.f, a.p.y), new Vector3(d.p.x, d.f, d.p.y), new Vector3(b.p.x, b.f, b.p.y), DungeonSurface.CaveFloor, true, Vector3.up);
                    if (c.O.Ceilings)
                        m.Triangle(new Vector3(a.p.x, a.ce, a.p.y), new Vector3(b.p.x, b.ce, b.p.y), new Vector3(d.p.x, d.ce, d.p.y), DungeonSurface.CaveCeiling, true, Vector3.down);
                }
            }

            foreach (var cut in cuts)
                CaveWall(c, m, cut.from, cut.to);
        }

        /// <summary>
        /// A cave wall along a cut (open ground on the left of from->to), in two bands with a bulging middle row.
        /// </summary>
        private static void CaveWall(Ctx c, MeshBuffers m, (Vector2 p, float f, float ce, bool free) from, (Vector2 p, float f, float ce, bool free) to)
        {
            Vector2 dir = to.p - from.p;
            if (dir.sqrMagnitude < 1e-6f)
                return;
            var inward = new Vector3(-dir.y, 0f, dir.x);   // left of travel = towards the open ground

            Vector3 Bulge(Vector2 p, float y, bool free)
            {
                Vector2 lean = free ? c.Rock.Lean(p) : Vector2.zero;
                return new Vector3(p.x + lean.x, y, p.y + lean.y);
            }

            float midA = Mathf.Lerp(from.f, from.ce, RockFace.BulgeRow), midB = Mathf.Lerp(to.f, to.ce, RockFace.BulgeRow);
            var b0 = new Vector3(from.p.x, from.f - Skirt, from.p.y);
            var b1 = new Vector3(to.p.x, to.f - Skirt, to.p.y);
            Vector3 m0 = Bulge(from.p, midA, from.free), m1 = Bulge(to.p, midB, to.free);
            var t0 = new Vector3(from.p.x, from.ce + Skirt, from.p.y);
            var t1 = new Vector3(to.p.x, to.ce + Skirt, to.p.y);
            m.Quad(b0, b1, m1, m0, DungeonSurface.CaveWall, true, inward);
            m.Quad(m0, m1, t1, t0, DungeonSurface.CaveWall, true, inward);
        }

        // ------------------------------------------------------------------ water

        /// <summary>A flat water surface over every open cell whose floor is below the water level (caves get pools).</summary>
        private static MeshBuffers BuildWater(Ctx c, float level)
        {
            TileGrid g = c.G;
            var m = new MeshBuffers { TextureScale = c.O.TextureScale };
            float cs = c.Cs;
            for (int i = 0; i < g.Count; i++)
            {
                if (!g.IsWalkable(i) || g.Has(i, CellFlags.Prefab | CellFlags.Pit) || g.FloorHeight[i] >= level - 0.02f)
                    continue;
                int x = i % g.Width, y = i / g.Width;
                // Reach a little under the walls so no gap shows at their foot.
                float x0 = x * cs - 0.05f, x1 = (x + 1) * cs + 0.05f, z0 = y * cs - 0.05f, z1 = (y + 1) * cs + 0.05f;
                m.Quad(new Vector3(x0, level, z0), new Vector3(x1, level, z0), new Vector3(x1, level, z1), new Vector3(x0, level, z1),
                    DungeonSurface.Liquid, false, Vector3.up);
            }
            if (m.IsEmpty)
                return null;
            m.FinishNormals();
            return m;
        }

        // ------------------------------------------------------------------ pillars that are models

        private static bool HasPillarModel(Ctx c) => c.O.Walls != null && c.O.Walls.Pillar != null && c.G.RoofHeight == null;

        /// <summary>
        /// Where a pillar of the theme's stands free in a room: the floor and the ceiling go on under and over it, and a box
        /// as wide as its foot collides.
        /// </summary>
        private static void BuildPillarCells(Ctx c)
        {
            TileGrid g = c.G;
            PieceMesh pillar = c.O.Walls.Pillar;
            float scale = c.O.Walls.ScaleOf(pillar, c.Cs);
            float hx = Mathf.Min(pillar.Bounds.extents.x * scale, c.Cs * 0.5f), hz = Mathf.Min(pillar.Bounds.extents.z * scale, c.Cs * 0.5f);
            for (int i = 0; i < g.Count; i++)
            {
                if (!WallPlan.IsLonePillar(g, i))
                    continue;
                MeshBuffers m = ChunkFor(c, g.X(i), g.Y(i));
                Vector2 centre = g.Center(i);
                float low = float.MaxValue, high = float.MinValue, sumF = 0f, sumC = 0f;
                bool ceiling = c.O.Ceilings;
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(i, d);
                    Vector2 edge = centre + (Vector2)((Dir4)d).Delta() * 0.5f;
                    float f = GridSurface.Floor(g, nb, edge), ce = GridSurface.Ceiling(g, nb, edge);
                    low = Mathf.Min(low, f);
                    high = Mathf.Max(high, ce);
                    sumF += f * 0.25f;
                    sumC += ce * 0.25f;
                    ceiling &= !g.Has(nb, CellFlags.NoCeiling);
                }
                Vector3 At(Vector2 p, float y) => new Vector3(p.x * c.Cs, y, p.y * c.Cs);
                for (int d = 0; d < 4; d++)
                {
                    // The quarter between this side and the next one round.
                    var a = (Dir4)d;
                    Dir4 b = a.Right();
                    int na = g.Neighbor(i, (int)a), nb = g.Neighbor(i, (int)b);
                    Vector2 ea = centre + (Vector2)a.Delta() * 0.5f, eb = centre + (Vector2)b.Delta() * 0.5f, corner = ea + (Vector2)b.Delta() * 0.5f;
                    m.Quad(At(centre, sumF), At(ea, GridSurface.Floor(g, na, ea)), At(corner, GridSurface.Floor(g, na, corner)), At(eb, GridSurface.Floor(g, nb, eb)),
                        DungeonSurface.BuiltFloor, false, Vector3.up);
                    if (ceiling)
                        m.Quad(At(centre, sumC), At(ea, GridSurface.Ceiling(g, na, ea)), At(corner, GridSurface.Ceiling(g, na, corner)), At(eb, GridSurface.Ceiling(g, nb, eb)),
                            DungeonSurface.BuiltCeiling, false, Vector3.down);
                }
                Vector2 world = centre * c.Cs;
                m.Box(new Vector3(world.x - hx, low - Skirt, world.y - hz), new Vector3(world.x + hx, high, world.y + hz), DungeonSurface.Hidden);
            }
        }

        // ------------------------------------------------------------------ door frames

        /// <summary>How wide the posts of a doorway's generated frame are (slim ones for a single door: it is narrow enough).</summary>
        internal static float DoorPost(float cellSize, bool wide) => wide ? Mathf.Min(0.22f, cellSize * 0.15f) : Mathf.Min(0.12f, cellSize * 0.08f);

        private static void BuildDoorFrames(Ctx c)
        {
            TileGrid g = c.G;
            float cs = c.Cs;
            for (int i = 0; i < g.Count; i++)
            {
                if (g.Type[i] != CellType.Door || g.Has(i, CellFlags.Secret | CellFlags.Prefab))
                    continue;
                if ((c.O.SkipBuiltDoorFrames || (c.O.CellPieces != null && c.O.CellPieces[i] != null && c.O.CellPieces[i].DoorFrame)) && !g.Has(i, CellFlags.Organic))
                    continue;   // the tile kit's (or the room's) door frame prefab takes over
                int x = i % g.Width, y = i / g.Width;
                bool passageNS = g.IsWalkable(g.Neighbor(i, 0)) && g.IsWalkable(g.Neighbor(i, 2));
                float floor = g.FloorHeight[i];
                float ceiling = g.CeilingHeight[i];
                float doorTop = floor + g.DoorOpening(i, c.O.DoorHeight);
                float post = DoorPost(cs, g.DoorTwin(i) >= 0);
                float depth = Mathf.Min(0.35f, cs * 0.3f);
                Vector3 center = new Vector3((x + 0.5f) * cs, floor, (y + 0.5f) * cs);
                MeshBuffers m = ChunkFor(c, c.Frames, x, y);

                // Posts against the side walls, a lintel, and a header up to the ceiling. The halves of a double door share one
                // frame: no post between them.
                int twin = g.DoorTwin(i);
                // (Where the theme has a frame, this one only collides.)
                bool model = c.O.Walls != null && (twin >= 0 ? c.O.Walls.DoubleDoorFrame : c.O.Walls.DoorFrame) != null && !g.Has(i, CellFlags.Organic);
                DungeonSurface surface = model ? DungeonSurface.Hidden : DungeonSurface.Trim;
                // Above the frame in a tall building: the wall goes on up to the ceiling.
                float frameTop = floor + g.DoorwayHeight(i, c.O.DoorHeight);
                bool wallAbove = model && ceiling > frameTop + 0.05f;
                if (passageNS)
                {
                    float x0 = x * cs, x1 = (x + 1) * cs, z0 = center.z - depth * 0.5f, z1 = center.z + depth * 0.5f;
                    if (twin < 0 || twin != g.Neighbor(i, 3))
                        m.Box(new Vector3(x0, floor - 0.05f, z0), new Vector3(x0 + post, doorTop, z1), surface);
                    if (twin < 0 || twin != g.Neighbor(i, 1))
                        m.Box(new Vector3(x1 - post, floor - 0.05f, z0), new Vector3(x1, doorTop, z1), surface);
                    m.Box(new Vector3(x0, doorTop, z0), new Vector3(x1, wallAbove ? frameTop : ceiling + Skirt, z1), surface, true);
                    if (wallAbove)
                        m.Box(new Vector3(x0, frameTop - 0.02f, z0), new Vector3(x1, ceiling + Skirt, z1), DungeonSurface.BuiltWall);
                }
                else
                {
                    float z0 = y * cs, z1 = (y + 1) * cs, x0 = center.x - depth * 0.5f, x1 = center.x + depth * 0.5f;
                    if (twin < 0 || twin != g.Neighbor(i, 2))
                        m.Box(new Vector3(x0, floor - 0.05f, z0), new Vector3(x1, doorTop, z0 + post), surface);
                    if (twin < 0 || twin != g.Neighbor(i, 0))
                        m.Box(new Vector3(x0, floor - 0.05f, z1 - post), new Vector3(x1, doorTop, z1), surface);
                    m.Box(new Vector3(x0, doorTop, z0), new Vector3(x1, wallAbove ? frameTop : ceiling + Skirt, z1), surface, true);
                    if (wallAbove)
                        m.Box(new Vector3(x0, frameTop - 0.02f, z0), new Vector3(x1, ceiling + Skirt, z1), DungeonSurface.BuiltWall);
                }
            }
        }
    }
}
