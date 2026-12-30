using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// One floor's cells: what each cell is, which area or connection owns it, and its floor and ceiling heights
    /// (2.5D: caves have uneven floors and domed ceilings, but nothing overhangs within a floor). Index = x + y * Width;
    /// +y is north (+z in the world). Plain data: generated on worker threads, read by every later stage.
    /// </summary>
    public sealed class TileGrid
    {
        public readonly int Width;
        public readonly int Height;
        public readonly CellType[] Type;
        public readonly CellFlags[] Flags;
        /// <summary>Owning area id, -1 for none (walls, corridors).</summary>
        public readonly int[] Area;
        /// <summary>Connection id of corridor / tunnel cells, -1 for none.</summary>
        public readonly int[] Connection;
        /// <summary>Floor height relative to the floor's base (world units).</summary>
        public readonly float[] FloorHeight;
        /// <summary>Ceiling height relative to the floor's base (world units). Chasm cells: the ceiling above the drop.</summary>
        public readonly float[] CeilingHeight;
        /// <summary>
        /// Roofed cells (undercity buildings): the top of the roof, relative to the floor's base. Null until a layout uses
        /// roofs (see <see cref="EnsureRoofs"/>).
        /// </summary>
        public float[] RoofHeight;
        /// <summary>Roofed cells: the open cavern's ceiling above the roof. Null until a layout uses roofs.</summary>
        public float[] SkyHeight;

        public TileGrid(int width, int height)
        {
            Width = width;
            Height = height;
            int n = width * height;
            Type = new CellType[n];
            Flags = new CellFlags[n];
            Area = new int[n];
            Connection = new int[n];
            FloorHeight = new float[n];
            CeilingHeight = new float[n];
            for (int i = 0; i < n; i++)
            {
                Area[i] = -1;
                Connection[i] = -1;
            }
        }

        public int Count => Width * Height;

        public int Index(int x, int y) => x + y * Width;

        public int Index(Vector2Int c) => c.x + c.y * Width;

        public int X(int index) => index % Width;

        public int Y(int index) => index / Width;

        public Vector2Int Coords(int index) => new Vector2Int(index % Width, index / Width);

        /// <summary>Cell centre in cell units.</summary>
        public Vector2 Center(int index) => new Vector2(index % Width + 0.5f, index / Width + 0.5f);

        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public bool InBounds(Vector2Int c) => InBounds(c.x, c.y);

        /// <summary>The neighbour in a direction (0 N, 1 E, 2 S, 3 W), or -1 outside the grid.</summary>
        public int Neighbor(int index, int dir)
        {
            int x = index % Width + Dir4Util.DX[dir], y = index / Width + Dir4Util.DY[dir];
            return InBounds(x, y) ? x + y * Width : -1;
        }

        public bool IsWalkable(int index) => index >= 0 && (Type[index] == CellType.Floor || Type[index] == CellType.Door);

        public bool IsSolid(int index) => index < 0 || Type[index] == CellType.Solid;

        /// <summary>Open air over a drop (no floor): a solid cell with the Chasm flag.</summary>
        public bool IsChasm(int index) => index >= 0 && Type[index] == CellType.Solid && (Flags[index] & CellFlags.Chasm) != 0;

        /// <summary>Real rock (solid and not a chasm).</summary>
        public bool IsRock(int index) => index < 0 || (Type[index] == CellType.Solid && (Flags[index] & CellFlags.Chasm) == 0);

        /// <summary>A walkway over a chasm.</summary>
        public bool IsBridge(int index) => IsWalkable(index) && (Flags[index] & CellFlags.Chasm) != 0;

        /// <summary>
        /// The top of the wall on one side of an open cell (above the floor's base) where it ends below the ceiling - a ruined
        /// wall, the façade of a building in a street; 0 where it goes all the way up.
        /// </summary>
        public float WallTop(int cell, int side)
        {
            int beyond = Neighbor(cell, side);
            if (RoofHeight == null || beyond < 0 || !Has(beyond, CellFlags.Roofed) || Has(cell, CellFlags.Roofed))
                return 0f;
            // (Roofs slope from one cell to the next.)
            float top = RoofHeight[beyond];
            for (int d = 1; d <= 3; d += 2)
            {
                int beside = Neighbor(beyond, (side + d) & 3);
                if (beside >= 0 && Has(beside, CellFlags.Roofed))
                    top = Mathf.Min(top, RoofHeight[beside]);
            }
            return top;
        }

        /// <summary>
        /// How high the doorway in a cell is, to the top of its frame (meters): up to the ceiling of the passage through the
        /// wall, but in a tall building no higher than doors are; there the wall goes on above it.
        /// </summary>
        public float DoorwayHeight(int cell, float doorHeight) => Mathf.Min(CeilingHeight[cell] - FloorHeight[cell], doorHeight + 0.4f);

        /// <summary>How high one can walk through the doorway in a cell (meters): to the lintel of its generated frame.</summary>
        public float DoorOpening(int cell, float doorHeight) => Mathf.Min(doorHeight, CeilingHeight[cell] - FloorHeight[cell] - 0.15f);

        /// <summary>Allocates the roof and sky heights (undercity buildings).</summary>
        public void EnsureRoofs()
        {
            if (RoofHeight == null)
                RoofHeight = new float[Count];
            if (SkyHeight == null)
                SkyHeight = new float[Count];
        }

        public bool Has(int index, CellFlags flag) => (Flags[index] & flag) != 0;

        public void Set(int index, CellFlags flag) => Flags[index] |= flag;

        public void Clear(int index, CellFlags flag) => Flags[index] &= ~flag;

        /// <summary>True if the cell may be carved into (not reserved, not a shaft, inside the grid border).</summary>
        public bool IsCarvable(int index)
        {
            if (index < 0 || Has(index, CellFlags.Reserved) || Type[index] == CellType.Link)
                return false;
            int x = index % Width, y = index / Width;
            return x > 0 && y > 0 && x < Width - 1 && y < Height - 1;
        }

        /// <summary>Makes a cell walkable floor owned by an area (or none).</summary>
        public void SetFloor(int index, int area, bool organic)
        {
            Type[index] = CellType.Floor;
            Area[index] = area;
            if (organic)
                Flags[index] |= CellFlags.Organic;
            else
                Flags[index] &= ~CellFlags.Organic;
        }

        /// <summary>Turns a cell back into rock (a chasm stays a chasm, a building wall keeps its roof).</summary>
        public void SetSolid(int index)
        {
            Type[index] = CellType.Solid;
            Area[index] = -1;
            Connection[index] = -1;
            Flags[index] &= CellFlags.Reserved | CellFlags.Chasm | CellFlags.Roofed;
        }

        /// <summary>Counts walkable 4-neighbours.</summary>
        public int WalkableNeighbors(int index)
        {
            int count = 0;
            for (int d = 0; d < 4; d++)
                if (IsWalkable(Neighbor(index, d)))
                    count++;
            return count;
        }

        /// <summary>
        /// The other half of a double door: the door cell right beside this one across the same passage, or -1 for a single
        /// door (two doors one behind the other are two single doors).
        /// </summary>
        public int DoorTwin(int index)
        {
            if (index < 0 || Type[index] != CellType.Door)
                return -1;
            for (int d = 0; d < 4; d++)
            {
                int other = Neighbor(index, d);
                if (other < 0 || Type[other] != CellType.Door)
                    continue;
                int a = (d + 1) & 3, b = (d + 3) & 3;
                if (IsWalkable(Neighbor(index, a)) && IsWalkable(Neighbor(index, b)) && IsWalkable(Neighbor(other, a)) && IsWalkable(Neighbor(other, b)))
                    return other;
            }
            return -1;
        }

        /// <summary>
        /// The cells side by side across a passage at one of its cells, from wall to wall, and which way the passage runs there
        /// (north or east: the way it is narrower across). False where it has no wall on both sides, or is more than
        /// <paramref name="widest"/> cells wide.
        /// </summary>
        public bool Across(int cell, int widest, List<int> row, out Dir4 along)
        {
            along = Dir4.North;
            int wide = Across(cell, widest, row, Dir4.North) ? row.Count : 0;
            if (Across(cell, wide > 0 ? wide - 1 : widest, row, Dir4.East))
            {
                along = Dir4.East;
                return true;
            }
            return wide > 0 && Across(cell, widest, row, Dir4.North);
        }

        /// <summary>The cells side by side across a passage that runs <paramref name="along"/> this way (see above).</summary>
        public bool Across(int cell, int widest, List<int> row, Dir4 along)
        {
            row.Clear();
            if (widest < 1 || !IsWalkable(cell) || (!IsWalkable(Neighbor(cell, (int)along)) && !IsWalkable(Neighbor(cell, (int)along.Opposite()))))
                return false;
            int left = (int)along.Left(), right = (int)along.Right(), first = cell;
            for (int k = 1; k < widest && IsWalkable(Neighbor(first, left)); k++)
                first = Neighbor(first, left);
            if (!IsRock(Neighbor(first, left)))
                return false;
            for (int c = first; row.Count <= widest && IsWalkable(c); c = Neighbor(c, right))
                row.Add(c);
            if (row.Count <= widest && IsRock(Neighbor(row[row.Count - 1], right)))
                return true;
            row.Clear();
            return false;
        }

        /// <summary>
        /// The ceiling jumps between these two neighbouring open cells - a wall above the lower one - instead of sloping from
        /// one height to the other: where two built spaces of different height meet (a hall and the passage into it, a
        /// doorway, a niche). Within one room, in caves and under an open sky it never does.
        /// </summary>
        public bool CeilingStep(int a, int b)
        {
            if (!IsWalkable(a) || !IsWalkable(b))
                return false;
            const CellFlags soft = CellFlags.Organic | CellFlags.Outdoor | CellFlags.Roofed | CellFlags.Prefab | CellFlags.Chasm;
            if (((Flags[a] | Flags[b]) & soft) != 0 || Mathf.Abs(CeilingHeight[a] - CeilingHeight[b]) < 0.2f)
                return false;
            return Area[a] != Area[b] || Type[a] != Type[b] || ((Flags[a] ^ Flags[b]) & CellFlags.Niche) != 0;
        }

        /// <summary>Solid cells among the 8 neighbours (outside the grid counts as solid).</summary>
        public int SolidNeighbors8(int index)
        {
            int x = index % Width, y = index / Width, count = 0;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0)
                        continue;
                    int nx = x + dx, ny = y + dy;
                    if (!InBounds(nx, ny) || Type[nx + ny * Width] == CellType.Solid)
                        count++;
                }
            }
            return count;
        }

        public TileGrid Clone()
        {
            var copy = new TileGrid(Width, Height);
            Array.Copy(Type, copy.Type, Type.Length);
            Array.Copy(Flags, copy.Flags, Flags.Length);
            Array.Copy(Area, copy.Area, Area.Length);
            Array.Copy(Connection, copy.Connection, Connection.Length);
            Array.Copy(FloorHeight, copy.FloorHeight, FloorHeight.Length);
            Array.Copy(CeilingHeight, copy.CeilingHeight, CeilingHeight.Length);
            if (RoofHeight != null)
                copy.RoofHeight = (float[])RoofHeight.Clone();
            if (SkyHeight != null)
                copy.SkyHeight = (float[])SkyHeight.Clone();
            return copy;
        }
    }
}
