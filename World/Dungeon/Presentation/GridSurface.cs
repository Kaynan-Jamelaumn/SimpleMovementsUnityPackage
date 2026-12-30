using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The heights of a floor's generated floors and ceilings at any point: on the very triangles <see cref="DungeonMesher"/>
    /// draws. Between four open cells that are alike those are two triangles from middle to middle; anywhere else each cell
    /// has its own quarter of the square (its middle, the middles of two of its edges, a corner). Round the houses of a city
    /// the rooms' ceilings and the cavern's roof over the streets are apart. For what has to sit on those surfaces: plinths,
    /// cornices, pilasters, arches, what hangs from a ceiling. Points are in cell units.
    /// </summary>
    public static class GridSurface
    {
        private static bool Open(TileGrid g, int c) => c >= 0 && (g.Type[c] == CellType.Floor || g.Type[c] == CellType.Door) && !g.Has(c, CellFlags.Prefab);

        private static bool HasCeiling(TileGrid g, int c) =>
            Open(g, c) || (c >= 0 && ((g.Type[c] == CellType.Link && g.Has(c, CellFlags.Pit)) || (g.Type[c] == CellType.Solid && g.Has(c, CellFlags.Chasm))));

        private static int At(TileGrid g, int x, int y) => g.InBounds(x, y) ? x + y * g.Width : -1;

        /// <summary>Height of the floor at a point in (or on the edge of) an open cell.</summary>
        public static float Floor(TileGrid g, int cell, Vector2 p) => Sample(g, cell, p, false);

        /// <summary>Height of the ceiling at a point in (or on the edge of) an open cell, on that cell's side of a step.</summary>
        public static float Ceiling(TileGrid g, int cell, Vector2 p) => Sample(g, cell, p, true);

        /// <summary>
        /// Along which diagonal a ceiling between the middles of four cells (heights in order round the square) is folded:
        /// the higher one, so the ridge of a vault is a straight line whichever way it runs. True: from the second to the fourth.
        /// </summary>
        public static bool FoldsAcross(float h0, float h1, float h2, float h3) => h1 + h3 > h0 + h2 + 0.0005f;

        private static float Sample(TileGrid g, int cell, Vector2 p, bool ceiling)
        {
            int x = cell % g.Width, y = cell / g.Width;
            float fx = Mathf.Clamp01(p.x - x) - 0.5f, fy = Mathf.Clamp01(p.y - y) - 0.5f;
            int sx = fx < 0f ? -1 : 1, sy = fy < 0f ? -1 : 1;
            float own = ceiling ? g.CeilingHeight[cell] : g.FloorHeight[cell];
            int beside = At(g, x + sx, y), across = At(g, x, y + sy), diagonal = At(g, x + sx, y + sy);
            float tx = Mathf.Abs(fx), ty = Mathf.Abs(fy);
            bool city = g.RoofHeight != null && (Roofed(g, cell) || Roofed(g, beside) || Roofed(g, across) || Roofed(g, diagonal));
            if (!city && Alike(g, cell, beside, across, diagonal, ceiling))
            {
                float[] heights = ceiling ? g.CeilingHeight : g.FloorHeight;
                float hb = heights[beside], ha = heights[across], hd = heights[diagonal];
                // Folded through this cell and the one diagonally from it? (Floors: always from south-west to north-east.)
                bool through = sx == sy ? !ceiling || !FoldsAcross(own, hb, hd, ha) : ceiling && FoldsAcross(hb, own, ha, hd);
                return !through ? own * (1f - tx - ty) + hb * tx + ha * ty
                    : tx >= ty ? own * (1f - tx) + hb * (tx - ty) + hd * ty : own * (1f - ty) + ha * (ty - tx) + hd * tx;
            }
            tx *= 2f;
            ty *= 2f;
            float edgeX = Mean(g, cell, own, beside, -1, -1, ceiling, city), edgeY = Mean(g, cell, own, across, -1, -1, ceiling, city);
            float corner = Mean(g, cell, own, beside, across, diagonal, ceiling, city);
            return tx >= ty ? own * (1f - tx) + edgeX * (tx - ty) + corner * ty : own * (1f - ty) + edgeY * (ty - tx) + corner * tx;
        }

        /// <summary>Four cells round a point that the mesher joins with one surface (see DungeonMesher.BlockySquare).</summary>
        private static bool Alike(TileGrid g, int cell, int beside, int across, int diagonal, bool ceiling)
        {
            if (!Open(g, cell) || !Open(g, beside) || !Open(g, across) || !Open(g, diagonal))
                return false;
            const CellFlags same = CellFlags.Organic | CellFlags.Outdoor;
            CellFlags any = g.Flags[cell] | g.Flags[beside] | g.Flags[across] | g.Flags[diagonal], all = g.Flags[cell] & g.Flags[beside] & g.Flags[across] & g.Flags[diagonal];
            if ((any & CellFlags.Chasm) != 0 || (any & same) != (all & same) || (ceiling && (any & CellFlags.NoCeiling) != 0))
                return false;
            return !g.CeilingStep(cell, beside) && !g.CeilingStep(cell, across) && !g.CeilingStep(cell, diagonal) &&
                   !g.CeilingStep(beside, across) && !g.CeilingStep(beside, diagonal) && !g.CeilingStep(across, diagonal);
        }

        /// <summary>A cell of a city's building (its walls too).</summary>
        private static bool Roofed(TileGrid g, int c) => c >= 0 && g.Has(c, CellFlags.Roofed) && !g.Has(c, CellFlags.Prefab) && g.Type[c] != CellType.Link;

        private static float Mean(TileGrid g, int cell, float own, int a, int b, int c, bool ceiling, bool city)
        {
            float sum = own;
            int n = 1;
            Add(g, cell, a, ceiling, city, ref sum, ref n);
            Add(g, cell, b, ceiling, city, ref sum, ref n);
            Add(g, cell, c, ceiling, city, ref sum, ref n);
            return sum / n;
        }

        private static void Add(TileGrid g, int cell, int other, bool ceiling, bool city, ref float sum, ref int n)
        {
            if (ceiling && city)
            {
                // Indoors only what is indoors too; over a street the cavern's roof, which goes on over the houses.
                bool inside = Roofed(g, cell), roofed = Roofed(g, other);
                if (inside ? !roofed || !Open(g, other) : !roofed && !Open(g, other))
                    return;
                sum += !inside && roofed ? g.SkyHeight[other] : g.CeilingHeight[other];
                n++;
                return;
            }
            if (other < 0 || !(ceiling ? HasCeiling(g, other) && !g.CeilingStep(cell, other) : Open(g, other)))
                return;
            sum += ceiling ? g.CeilingHeight[other] : g.FloorHeight[other];
            n++;
        }
    }
}
