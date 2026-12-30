using System;
using System.Collections.Generic;

/// <summary>What an edit did with a tuft (see <see cref="GrassTile.Edit"/>).</summary>
public enum GrassChange { Keep, Changed, Remove }

/// <summary>Looks at one tuft of type <paramref name="type"/> and may change it.</summary>
public delegate GrassChange GrassEdit(ref GrassTuft tuft, int type);

/// <summary>
/// A square of <see cref="Size"/> metres of a grass field, open for editing: the painting tools add, change and remove
/// tufts here, then write the tile back packed. Only the cells that changed are sorted and packed again, so a brush
/// stroke costs what it touches, not what the tile holds. Pure C#, unit-tested outside Unity (see GrassTileTests).
/// </summary>
public sealed class GrassTile
{
    public const int CellsPerSide = 8;
    /// <summary>Side of a tile, metres.</summary>
    public const float Size = CellsPerSide * GrassPacking.CellSize;

    private sealed class Block
    {
        public GrassCell Cell;          // as packed (start is into Packed)
        public uint[] Packed;           // the tile's list, or this block's own once it was packed again
        public List<GrassTuft> Tufts;   // open for editing: the truth when not null
    }

    private readonly Dictionary<(int x, int z, int type), Block> blocks = new Dictionary<(int x, int z, int type), Block>();
    private readonly List<Block> scratch = new List<Block>();
    private Stack<List<GrassTuft>> spare; // lists of closed cells, for the next ones: only once the tile was emptied for them

    /// <summary>Tufts in the tile.</summary>
    public int Count { get; private set; }

    /// <summary>The tile a cell belongs to, along one axis.</summary>
    public static int TileOf(int cell) => cell >= 0 ? cell / CellsPerSide : (cell + 1) / CellsPerSide - 1;

    /// <summary>The tile a position belongs to, along one axis.</summary>
    public static int TileOf(float position) => TileOf(GrassPacking.CellOf(position));

    /// <summary>Opens a packed tile. Bad entries (outside the list) are left out.</summary>
    public static GrassTile Read(GrassCell[] cells, uint[] packed)
    {
        var tile = new GrassTile();
        if (cells == null || packed == null) return tile;
        foreach (GrassCell c in cells)
        {
            if (c.count <= 0 || c.start < 0 || (long)(c.start + (long)c.count) * GrassPacking.Stride > packed.Length) continue;
            var key = (c.x, c.z, c.type);
            if (tile.blocks.ContainsKey(key)) continue;
            tile.blocks[key] = new Block { Cell = c, Packed = packed };
            tile.Count += c.count;
        }
        return tile;
    }

    /// <summary>Packs the tile: cells ordered by type, then row by row.</summary>
    public void Write(out GrassCell[] cells, out uint[] packed)
    {
        scratch.Clear();
        foreach (Block b in blocks.Values)
            if (CountOf(b) > 0) scratch.Add(b);
        scratch.Sort((a, b) => a.Cell.type != b.Cell.type ? a.Cell.type.CompareTo(b.Cell.type)
            : a.Cell.z != b.Cell.z ? a.Cell.z.CompareTo(b.Cell.z) : a.Cell.x.CompareTo(b.Cell.x));

        int total = 0;
        foreach (Block b in scratch) total += CountOf(b);
        cells = new GrassCell[scratch.Count];
        packed = new uint[total * GrassPacking.Stride];
        int at = 0;
        for (int i = 0; i < scratch.Count; i++)
        {
            Block b = scratch[i];
            if (b.Tufts != null) Pack(b, packed, at);
            else
            {
                Array.Copy(b.Packed, b.Cell.start * GrassPacking.Stride, packed, at * GrassPacking.Stride, b.Cell.count * GrassPacking.Stride);
                b.Cell.start = at;
            }
            b.Packed = packed;
            cells[i] = b.Cell;
            at += b.Cell.count;
        }
        Count = total;
        scratch.Clear();
    }

    /// <summary>Empties the tile. From then on it keeps its working memory: filling one after the other this way leaves no garbage.</summary>
    public void Clear()
    {
        if (spare == null) spare = new Stack<List<GrassTuft>>();
        foreach (Block b in blocks.Values)
            if (b.Tufts != null) Close(b);
        blocks.Clear();
        Count = 0;
    }

    /// <summary>A number (0 or more) that stands for the contents of a packed tile: other contents, another number.</summary>
    public static int Stamp(GrassCell[] cells, uint[] packed)
    {
        uint h = 2166136261u;
        unchecked
        {
            foreach (GrassCell c in cells)
                h = Mix(Mix(Mix(Mix(Mix(h, (uint)c.x), (uint)c.z), (uint)c.type), (uint)c.count), (uint)(c.minY.GetHashCode() * 31 + c.rangeY.GetHashCode()));
            foreach (uint v in packed) h = Mix(h, v);
            return (int)(h & 0x7fffffffu);
        }
    }

    private static uint Mix(uint h, uint v)
    {
        unchecked
        {
            h = (h ^ v) * 0x9E3779B1u;
            return h ^ (h >> 15);
        }
    }

    /// <summary>Adds a tuft to the cell it stands on. False when that cell is full.</summary>
    public bool Add(in GrassTuft tuft, int type)
    {
        var key = (GrassPacking.CellOf(tuft.X), GrassPacking.CellOf(tuft.Z), type);
        if (!blocks.TryGetValue(key, out Block b))
        {
            b = new Block { Cell = new GrassCell { x = key.Item1, z = key.Item2, type = type }, Tufts = spare != null && spare.Count > 0 ? spare.Pop() : new List<GrassTuft>() };
            blocks[key] = b;
        }
        Open(b);
        if (b.Tufts.Count >= GrassPacking.MaxPerCell) return false;
        b.Tufts.Add(tuft);
        Count++;
        return true;
    }

    /// <summary>
    /// Shows every tuft in the rectangle to <paramref name="edit"/> (every type, or only <paramref name="type"/> when it
    /// is not negative). Returns how many were changed or removed.
    /// </summary>
    public int Edit(float minX, float minZ, float maxX, float maxZ, int type, GrassEdit edit)
    {
        if (edit == null) return 0;
        scratch.Clear();
        foreach (Block b in blocks.Values)
            if ((type < 0 || b.Cell.type == type) && Touches(b.Cell, minX, minZ, maxX, maxZ)) scratch.Add(b);
        int changed = 0;
        foreach (Block b in scratch)
        {
            List<GrassTuft> tufts = b.Tufts;
            bool open = tufts != null;
            if (!open) tufts = Unpack(b);
            int kept = 0, before = changed;
            for (int i = 0; i < tufts.Count; i++)
            {
                GrassTuft t = tufts[i];
                if (t.X >= minX && t.X <= maxX && t.Z >= minZ && t.Z <= maxZ)
                {
                    float x = t.X, z = t.Z;
                    GrassChange done = edit(ref t, b.Cell.type);
                    if (done != GrassChange.Keep) changed++;
                    if (done == GrassChange.Remove) continue;
                    if (done == GrassChange.Changed)
                    {
                        // An edit works on the tuft where it stands: moving it to another cell is adding a new one.
                        t.X = x;
                        t.Z = z;
                    }
                }
                tufts[kept++] = t;
            }
            Count -= tufts.Count - kept;
            tufts.RemoveRange(kept, tufts.Count - kept);
            if (changed != before) b.Tufts = tufts; // untouched cells stay packed as they were
        }
        scratch.Clear();
        return changed;
    }

    /// <summary>Calls <paramref name="visit"/> for every tuft in the rectangle.</summary>
    public void Visit(float minX, float minZ, float maxX, float maxZ, Action<GrassTuft, int> visit)
    {
        foreach (Block b in blocks.Values)
        {
            if (!Touches(b.Cell, minX, minZ, maxX, maxZ)) continue;
            int n = CountOf(b);
            for (int i = 0; i < n; i++)
            {
                GrassTuft t = b.Tufts != null ? b.Tufts[i] : GrassPacking.Unpack(b.Packed, (b.Cell.start + i) * GrassPacking.Stride, b.Cell);
                if (t.X >= minX && t.X <= maxX && t.Z >= minZ && t.Z <= maxZ) visit(t, b.Cell.type);
            }
        }
    }

    private static int CountOf(Block b) => b.Tufts != null ? b.Tufts.Count : b.Cell.count;

    private static bool Touches(in GrassCell c, float minX, float minZ, float maxX, float maxZ)
    {
        float x = c.x * GrassPacking.CellSize, z = c.z * GrassPacking.CellSize;
        return x <= maxX && x + GrassPacking.CellSize >= minX && z <= maxZ && z + GrassPacking.CellSize >= minZ;
    }

    private static List<GrassTuft> Unpack(Block b)
    {
        var tufts = new List<GrassTuft>(b.Cell.count);
        for (int i = 0; i < b.Cell.count; i++)
            tufts.Add(GrassPacking.Unpack(b.Packed, (b.Cell.start + i) * GrassPacking.Stride, b.Cell));
        return tufts;
    }

    private static void Open(Block b)
    {
        if (b.Tufts == null) b.Tufts = Unpack(b);
    }

    /// <summary>Packs an open cell into <paramref name="to"/>, its first tuft at <paramref name="start"/>, and closes it.</summary>
    private void Pack(Block b, uint[] to, int start)
    {
        List<GrassTuft> tufts = b.Tufts;
        GrassOrder.Sort(tufts, b.Cell.x, b.Cell.z);
        float low = float.MaxValue, high = float.MinValue, top = 0f, wide = 0f;
        foreach (GrassTuft t in tufts)
        {
            low = Math.Min(low, t.Y);
            high = Math.Max(high, t.Y);
            top = Math.Max(top, t.Height);
            wide = Math.Max(wide, t.Width);
        }
        GrassPacking.HeightRange(low, high, out b.Cell.minY, out b.Cell.rangeY);
        // Rounded up to what packing can store, so the bounds always hold the tufts.
        b.Cell.top = Math.Min(GrassPacking.MaxScale, top + 1f / 64f);
        b.Cell.wide = Math.Min(GrassPacking.MaxScale, wide + 1f / 64f);
        b.Cell.start = start;
        b.Cell.count = tufts.Count;
        for (int i = 0; i < tufts.Count; i++) GrassPacking.Pack(tufts[i], b.Cell, to, (start + i) * GrassPacking.Stride);
        Close(b);
    }

    private void Close(Block b)
    {
        if (spare != null)
        {
            b.Tufts.Clear();
            spare.Push(b.Tufts);
        }
        b.Tufts = null;
    }
}
