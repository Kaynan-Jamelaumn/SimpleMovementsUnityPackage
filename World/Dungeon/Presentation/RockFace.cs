using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Where the rock of natural walls stands. <see cref="DungeonMesher"/> puts the walls of caves at these points, and the
    /// population stage hangs torches on them and stands chests against them: both work it out from the grid alone, so a
    /// wall is where the thing on it expects it - also on a network client, which gets the grid and the placements but
    /// never the dungeon's seed. Points are in cell units, heights in meters. Not for several threads at once.
    /// </summary>
    public sealed class RockFace
    {
        /// <summary>In a passage one cell wide the rock comes no nearer to its middle than this (cells).</summary>
        private const float Narrowest = 0.4f;
        /// <summary>The height of the row where walls bulge, as a share of the room's height.</summary>
        public const float BulgeRow = 0.45f;
        /// <summary>How far walls reach below the floor and above the ceiling (meters).</summary>
        public const float Skirt = 0.25f;

        /// <summary>A flat piece of wall round an open cell: rock between two of its points, or the side of a built wall.</summary>
        public struct Face
        {
            /// <summary>Its ends at the foot, left to right for someone looking at it.</summary>
            public Vector2 From, To;
            /// <summary>How far the rock leans at each end in the row where it bulges.</summary>
            public Vector2 LeanFrom, LeanTo;
            public bool Natural;
            /// <summary>It cuts off a corner of the cell: both its ends belong to it.</summary>
            public bool Corner;
            /// <summary>The height of its top above the floor's base where it doesn't go up to the ceiling (a ruined wall, a façade), else 0.</summary>
            public float Top;

            public Vector2 Middle => (From + To) * 0.5f;
            public float Length => (To - From).magnitude;

            /// <summary>Straight out of the wall, where it leans by <paramref name="share"/> (0 = at its foot, 1 = where it bulges).</summary>
            public Vector2 Out(float share)
            {
                Vector2 along = To + LeanTo * share - From - LeanFrom * share;
                return new Vector2(along.y, -along.x).normalized;
            }

            /// <summary>The middle of the wall where it leans by <paramref name="share"/>.</summary>
            public Vector2 At(float share) => Middle + (LeanFrom + LeanTo) * (0.5f * share);
        }

        private struct Vertex
        {
            public Vector2 P, Lean;
            public float Floor, Ceiling;
        }

        private readonly TileGrid g;
        private readonly int seed;
        private readonly float roughness, bulge, cs;
        // The square looked at last: its corners (0-3) and the points on its sides (4-7) where rock and floor meet.
        private readonly Vertex[] vertices = new Vertex[8];
        private readonly int[] polygon = new int[8];
        private int squareX = int.MinValue, squareY, openCorners;

        /// <param name="floor">The floor's number in the dungeon.</param>
        /// <param name="roughness">How far the contour moves in and out (share of a cell).</param>
        /// <param name="bulge">How far the middle of a wall leans in or out (meters).</param>
        public RockFace(TileGrid grid, int floor, float roughness, float bulge, float cellSize)
        {
            g = grid;
            // (The floor's number, not the dungeon's seed: see above. Nobody can tell from walls that lie elsewhere anyway.)
            seed = 7919 * (floor + 1);
            this.roughness = Mathf.Clamp(roughness, 0f, 0.45f);
            this.bulge = Mathf.Max(0f, bulge);
            cs = cellSize;
        }

        private float Hash(int a, int b, int stream) => PlacementRandom.Value(seed, 0x6D657368, a, b, stream);

        /// <summary>Open floor (or a doorway) that is not part of a prefab room.</summary>
        private bool Open(int x, int y)
        {
            if (!g.InBounds(x, y))
                return false;
            int i = x + y * g.Width;
            return g.IsWalkable(i) && !g.Has(i, CellFlags.Prefab);
        }

        // ------------------------------------------------------------------ the contour

        /// <summary>
        /// The square between the centres of the cells (x, y) and (x + 1, y + 1) is natural: every open corner is a cave
        /// cell, and nothing in it is a hole, a chasm or roofless.
        /// </summary>
        public bool Natural(int x, int y)
        {
            bool any = false;
            for (int k = 0; k < 4; k++)
            {
                int cx = x + (k & 1), cy = y + (k >> 1);
                if (!g.InBounds(cx, cy))
                    continue;
                int i = cx + cy * g.Width;
                if (g.Has(i, CellFlags.Roofed) || g.Type[i] == CellType.Link || g.IsChasm(i) || (g.IsWalkable(i) && g.Has(i, CellFlags.Prefab)))
                    return false;
                if (!g.IsWalkable(i))
                    continue;
                any = true;
                if (!g.Has(i, CellFlags.Organic) || g.Has(i, CellFlags.NoCeiling) || g.Type[i] == CellType.Door)
                    return false;
            }
            return any;
        }

        /// <summary>The rock between an open cell and its solid neighbour is natural on both sides: it may stand anywhere, and lean.</summary>
        private bool Free(int x, int y, int dx, int dy)
        {
            if (dy == 0)
            {
                int left = Mathf.Min(x, x + dx);
                return Natural(left, y - 1) && Natural(left, y);
            }
            int low = Mathf.Min(y, y + dy);
            return Natural(x - 1, low) && Natural(x, low);
        }

        /// <summary>The passage is one cell wide here: rock on the other side too. There it neither closes in nor leans.</summary>
        private bool Narrow(int x, int y, int dx, int dy) => !Open(x - dx, y - dy);

        /// <summary>May the wall lean in or out at the point between an open cell and its solid neighbour?</summary>
        public bool Leans(int x, int y, int dx, int dy) => bulge > 0f && Free(x, y, dx, dy) && !Narrow(x, y, dx, dy);

        /// <summary>From an open cell's centre to the rock towards its solid neighbour (cells): 0.5 where the wall was built.</summary>
        public float Distance(int x, int y, int dx, int dy)
        {
            if (roughness <= 0f || !Free(x, y, dx, dy))
                return 0.5f;
            float shift = (Hash(2 * x + dx, 2 * y + dy, 3) - 0.5f) * 2f * roughness;
            float distance = dx + dy > 0 ? 0.5f + shift : 0.5f - shift;
            return Narrow(x, y, dx, dy) ? Mathf.Max(Narrowest, distance) : distance;
        }

        /// <summary>The wall's foot between an open cell and its solid neighbour (meters).</summary>
        public Vector2 Foot(int x, int y, int dx, int dy)
        {
            float distance = Distance(x, y, dx, dy);
            return new Vector2((x + 0.5f + dx * distance) * cs, (y + 0.5f + dy * distance) * cs);
        }

        /// <summary>How far the middle row of a natural wall leans at a point of its foot (both in meters).</summary>
        public Vector2 Lean(Vector2 foot)
        {
            int kx = Mathf.RoundToInt(foot.x * 8f), ky = Mathf.RoundToInt(foot.y * 8f);
            return new Vector2((Hash(kx, ky, 7) - 0.5f) * 2f * bulge, (Hash(kx, ky, 8) - 0.5f) * 2f * bulge);
        }

        /// <summary>How much of its lean a wall between two heights has at height <paramref name="y"/>: 0 at its foot and top, 1 in the row where it bulges.</summary>
        public static float LeanAt(float y, float floor, float ceiling)
        {
            float row = Mathf.Lerp(floor, ceiling, BulgeRow);
            return Mathf.Clamp01(y <= row ? (y - floor + Skirt) / Mathf.Max(0.01f, row - floor + Skirt) : (ceiling + Skirt - y) / Mathf.Max(0.01f, ceiling + Skirt - row));
        }

        // ------------------------------------------------------------------ for what stands or hangs there

        /// <summary>Every piece of wall round an open cell (a piece between two cells belongs to both).</summary>
        public void Faces(int cell, List<Face> into)
        {
            into.Clear();
            int x = g.X(cell), y = g.Y(cell);
            for (int s = 0; s < 4; s++)
            {
                int sx = x - 1 + (s & 1), sy = y - 1 + (s >> 1);
                if (!Natural(sx, sy))
                    continue;
                int own = Corner(x - sx, y - sy), mask = Look(sx, sy);
                if (mask == 15)
                    continue;
                if (mask == 5 || mask == 10)
                {
                    Add(own, (own + 3) & 3);   // rock beside and ahead, open again across: a corner by itself
                    continue;
                }
                int first = -1, second = -1;
                for (int k = 0; k < 4; k++)
                {
                    bool here = (mask >> k & 1) != 0, next = (mask >> ((k + 1) & 3) & 1) != 0;
                    if (here && !next)
                        first = k;
                    if (!here && next)
                        second = k;
                }
                if (Touches(first) || Touches(second))
                    Add(first, second);

                bool Touches(int edge) => edge == own || ((edge + 1) & 3) == own;
                // (The mesher's cut has the open ground on its left; seen from there it goes from right to left.)
                void Add(int from, int to) => into.Add(new Face
                {
                    From = vertices[4 + to].P, To = vertices[4 + from].P, LeanFrom = vertices[4 + to].Lean, LeanTo = vertices[4 + from].Lean,
                    Natural = true, Corner = Touches(from) && Touches(to),
                });
            }
            for (int d = 0; d < 4; d++)
            {
                if (!g.IsRock(g.Neighbor(cell, d)))
                    continue;
                // The left and the right half of the cell's side, where it is a built wall.
                Vector2 ahead = ((Dir4)d).Delta(), right = ((Dir4)d).Right().Delta(), at = g.Center(cell) + ahead * 0.5f;
                bool leftBuilt = Built(ahead - right), rightBuilt = Built(ahead + right);
                if (leftBuilt || rightBuilt)
                    into.Add(new Face { From = at - right * (leftBuilt ? 0.5f : 0f), To = at + right * (rightBuilt ? 0.5f : 0f), Top = g.WallTop(cell, d) });
            }

            // The square towards a corner of the cell is not natural.
            bool Built(Vector2 towards) => !Natural(towards.x > 0f ? x : x - 1, towards.y > 0f ? y : y - 1);
        }

        /// <summary>From a cell's middle straight to the wall on one side, <paramref name="height"/> meters above the floor (cells).</summary>
        public float At(int cell, Dir4 side, float height)
        {
            Vector2Int d = side.Delta();
            int x = g.X(cell), y = g.Y(cell);
            float distance = Distance(x, y, d.x, d.y);
            if (Leans(x, y, d.x, d.y))
                distance += Vector2.Dot(Lean(Foot(x, y, d.x, d.y)), d) / cs * LeanAt(g.FloorHeight[cell] + height, g.FloorHeight[cell], g.CeilingHeight[cell]);
            return distance;
        }

        /// <summary>
        /// Is there open air at a point, <paramref name="up"/> meters above the ground there (not rock, a hole or a chasm)?
        /// Gives the height of the ground and of the ceiling there.
        /// </summary>
        public bool Clear(Vector2 at, float up, out float floor, out float ceiling)
        {
            floor = ceiling = 0f;
            int sx = Mathf.FloorToInt(at.x - 0.5f), sy = Mathf.FloorToInt(at.y - 0.5f);
            if (!Natural(sx, sy))
            {
                int x = Mathf.FloorToInt(at.x), y = Mathf.FloorToInt(at.y);
                if (!Open(x, y))
                    return false;
                int cell = g.Index(x, y);
                floor = GridSurface.Floor(g, cell, at);
                ceiling = GridSurface.Ceiling(g, cell, at);
                return up < ceiling - floor;
            }
            int mask = Look(sx, sy);
            if (mask == 5 || mask == 10)
            {
                for (int k = 0; k < 4; k++)
                    if ((mask >> k & 1) != 0)
                    {
                        polygon[0] = k;
                        polygon[1] = 4 + k;
                        polygon[2] = 4 + ((k + 3) & 3);
                        if (Inside(3, at, up, out floor, out ceiling))
                            return up < ceiling - floor;
                    }
                return false;
            }
            int n = 0;
            for (int k = 0; k < 4; k++)
            {
                bool here = (mask >> k & 1) != 0;
                if (here)
                    polygon[n++] = k;
                if (here != ((mask >> ((k + 1) & 3) & 1) != 0))
                    polygon[n++] = 4 + k;
            }
            return Inside(n, at, up, out floor, out ceiling) && up < ceiling - floor;
        }

        /// <summary>The square's corner (counter-clockwise from the south-west) at an offset of 0 or 1.</summary>
        private static int Corner(int dx, int dy) => dy == 0 ? dx : 3 - dx;

        /// <summary>Works out the corners of a natural square and where rock meets floor on its sides; returns which corners are open.</summary>
        private int Look(int sx, int sy)
        {
            if (sx == squareX && sy == squareY)
                return openCorners;
            squareX = sx;
            squareY = sy;
            openCorners = 0;
            for (int k = 0; k < 4; k++)
            {
                int x = sx + (k == 1 || k == 2 ? 1 : 0), y = sy + (k >= 2 ? 1 : 0);
                if (!Open(x, y))
                    continue;
                openCorners |= 1 << k;
                int i = x + y * g.Width;
                vertices[k] = new Vertex { P = new Vector2(x + 0.5f, y + 0.5f), Floor = g.FloorHeight[i], Ceiling = g.CeilingHeight[i] };
            }
            for (int k = 0; k < 4; k++)
            {
                int n = (k + 1) & 3;
                bool here = (openCorners >> k & 1) != 0;
                if (here == ((openCorners >> n & 1) != 0))
                    continue;
                int open = here ? k : n, solid = here ? n : k;
                int x = sx + (open == 1 || open == 2 ? 1 : 0), y = sy + (open >= 2 ? 1 : 0);
                int dx = sx + (solid == 1 || solid == 2 ? 1 : 0) - x, dy = sy + (solid >= 2 ? 1 : 0) - y;
                Vector2 foot = Foot(x, y, dx, dy);
                vertices[4 + k] = new Vertex
                {
                    P = foot / cs, Lean = Leans(x, y, dx, dy) ? Lean(foot) / cs : Vector2.zero,
                    Floor = vertices[open].Floor, Ceiling = vertices[open].Ceiling,
                };
            }
            return openCorners;
        }

        /// <summary>Is a point inside the first <paramref name="n"/> corners of <see cref="polygon"/> (as the mesher cuts it into triangles)?</summary>
        private bool Inside(int n, Vector2 at, float up, out float floor, out float ceiling)
        {
            Vertex a = vertices[polygon[0]];
            for (int i = 1; i < n - 1; i++)
            {
                Vertex b = vertices[polygon[i]], c = vertices[polygon[i + 1]];
                Vector2 pb = b.P + b.Lean * LeanAt(b.Floor + up, b.Floor, b.Ceiling), pc = c.P + c.Lean * LeanAt(c.Floor + up, c.Floor, c.Ceiling);
                Vector2 ab = pb - a.P, ac = pc - a.P, ap = at - a.P;
                float area = ab.x * ac.y - ab.y * ac.x;
                if (Mathf.Abs(area) < 1e-6f)
                    continue;
                float v = (ap.x * ac.y - ap.y * ac.x) / area, w = (ab.x * ap.y - ab.y * ap.x) / area;
                if (v < -1e-4f || w < -1e-4f || v + w > 1.0001f)
                    continue;
                floor = a.Floor + (b.Floor - a.Floor) * v + (c.Floor - a.Floor) * w;
                ceiling = a.Ceiling + (b.Ceiling - a.Ceiling) * v + (c.Ceiling - a.Ceiling) * w;
                return true;
            }
            floor = ceiling = 0f;
            return false;
        }
    }
}
