using System;

/// <summary>What the culler needs to know about a grass type.</summary>
public struct GrassTypeShape
{
    /// <summary>Its levels of detail. They may be set anew for every view: nothing the culler keeps depends on the distances in it.</summary>
    public GrassLodProfile Lods;
    /// <summary>Size of the tuft as modelled, metres: its top, and its farthest point from the middle.</summary>
    public float Height, Radius;
    /// <summary>How far the wind can carry the tip, metres.</summary>
    public float Reach;
    /// <summary>How far a blade that is trodden on can lie aside: a share of its height.</summary>
    public float Lie;
}

/// <summary>A run of up to 64 tufts for the GPU to look at (16 bytes: one compute thread group each).</summary>
public struct GrassChunk
{
    /// <summary>First tuft in the field's list.</summary>
    public uint First;
    /// <summary>Number of tufts, plus <see cref="GrassCuller.InView"/> and <see cref="GrassCuller.NearShadow"/>.</summary>
    public uint Packed;
    /// <summary>Its cell in the field's list, and the cell's grass type.</summary>
    public uint Cell, Type;
}

/// <summary>
/// The first, coarse pass of the grass's culling, on the CPU: which cells a camera may see, how many of their tufts are
/// drawn at that distance, front to back. The GPU then looks at the tufts of those cells one by one (view, what hides
/// them, level of detail); without compute shaders the cells are drawn as they come out of here.
/// <para>It never leaves out a tuft that could be seen: bounds hold the tallest tuft and the wind, distances are to the
/// nearest point of a cell. Nothing is allocated while the field stays the same.</para>
/// Pure C# (no UnityEngine types), unit-tested outside Unity (see GrassCullerTests).
/// </summary>
public sealed class GrassCuller
{
    public const int ChunkSize = 64;
    /// <summary>Flags in <see cref="GrassChunk.Packed"/>: draw what is in view; draw into the shadow map.</summary>
    public const uint InView = 0x100, NearShadow = 0x200;
    /// <summary>Lists each type has: one per mesh level for the view, then one per level for the shadows.</summary>
    public const int ListsPerType = 2 * GrassMath.MaxLods;

    /// <summary>A cell found by the last <see cref="Cull"/>.</summary>
    public struct Found
    {
        public int Cell;
        /// <summary>Tufts to look at: the first ones of the cell.</summary>
        public int Count;
        /// <summary>Effective distance of the nearest and the farthest point.</summary>
        public float Near, Far;
        public uint Flags;
    }

    // ------------------------------------------------------------------ the field
    private GrassCell[] cells = Array.Empty<GrassCell>();
    private int cellCount;
    private GrassTypeShape[] types = Array.Empty<GrassTypeShape>();
    private float[] cellBounds = Array.Empty<float>();   // 6 per cell: min x, y, z, max x, y, z
    private int[] groupFirst = Array.Empty<int>();       // cells of one tile are neighbours in the list: tested together first
    private float[] groupBounds = Array.Empty<float>();
    private int groupCount;

    // ------------------------------------------------------------------ the view
    private readonly float[] planes = new float[24];
    private int planeCount;
    private float eyeX, eyeY, eyeZ;
    private GrassLens lens;

    // ------------------------------------------------------------------ results
    private Found[] found = Array.Empty<Found>();
    private Found[] sorted = Array.Empty<Found>();
    private readonly int[] buckets = new int[BucketCount + 1];
    private const int BucketCount = 256;

    /// <summary>The cells of the last <see cref="Cull"/>, by type, near ones first.</summary>
    public Found[] Cells => sorted;
    public int CellCount { get; private set; }
    /// <summary>Where each type's cells start in <see cref="Cells"/>; one more entry marks the end.</summary>
    public int[] TypeFirstCell { get; private set; } = new int[1];
    /// <summary>
    /// Room each list needs (type x <see cref="ListsPerType"/> + level; the shadow lists come second): no fewer tufts
    /// than the GPU can put there.
    /// </summary>
    public int[] ListRoom { get; private set; } = Array.Empty<int>();
    /// <summary>Tufts the GPU will look at.</summary>
    public int Candidates { get; private set; }

    public int TypeCount => types.Length;

    /// <summary>
    /// Takes in a field: <paramref name="allCells"/> are the cells of all tiles one tile after the other, their starts
    /// counted over the whole field; <paramref name="tileFirst"/> says where each tile's cells start.
    /// </summary>
    public void SetField(GrassCell[] allCells, int count, int[] tileFirst, int tileCount, GrassTypeShape[] shapes)
    {
        cells = allCells ?? Array.Empty<GrassCell>();
        cellCount = Math.Min(count, cells.Length);
        types = shapes ?? Array.Empty<GrassTypeShape>();
        if (found.Length < cellCount)
        {
            // Room to grow in once it grew: the tiles of a field around the player come and go.
            int room = found.Length == 0 ? cellCount : cellCount + cellCount / 4;
            found = new Found[room];
            sorted = new Found[room];
            cellBounds = new float[room * 6];
        }
        if (groupFirst.Length < tileCount + 1) groupFirst = new int[tileCount + 1];
        if (groupBounds.Length < tileCount * 6) groupBounds = new float[tileCount * 6];
        groupCount = tileCount;
        for (int g = 0; g < tileCount; g++) groupFirst[g] = tileFirst[g];
        groupFirst[tileCount] = cellCount;
        if (ListRoom.Length != types.Length * ListsPerType) ListRoom = new int[types.Length * ListsPerType];
        if (TypeFirstCell.Length != types.Length + 1) TypeFirstCell = new int[types.Length + 1];

        for (int g = 0; g < tileCount; g++)
        {
            Reset(groupBounds, g * 6);
            for (int c = groupFirst[g]; c < groupFirst[g + 1]; c++)
            {
                Bounds(c, cellBounds, c * 6);
                Grow(groupBounds, g * 6, cellBounds, c * 6);
            }
        }
    }

    private void Bounds(int c, float[] to, int at)
    {
        GrassCell cell = cells[c];
        if (cell.type < 0 || cell.type >= types.Length || types[cell.type].Lods == null) { Reset(to, at); return; }
        GrassTypeShape shape = types[cell.type];
        float radius = shape.Radius * cell.wide * GrassLodProfile.MaxSpread, lie = shape.Lie * shape.Height * cell.top, side = radius + shape.Reach + lie;
        float x = cell.x * GrassPacking.CellSize, z = cell.z * GrassPacking.CellSize;
        // On a slope the far side of a tuft hangs below its root: this much on 45 degrees.
        float under = radius + 0.05f + lie;
        to[at] = x - side;
        to[at + 1] = cell.minY - under;
        to[at + 2] = z - side;
        to[at + 3] = x + GrassPacking.CellSize + side;
        to[at + 4] = cell.minY + cell.rangeY + shape.Height * cell.top + shape.Reach + lie;
        to[at + 5] = z + GrassPacking.CellSize + side;
    }

    private static void Reset(float[] b, int at)
    {
        b[at] = b[at + 1] = b[at + 2] = float.MaxValue;
        b[at + 3] = b[at + 4] = b[at + 5] = float.MinValue;
    }

    private static void Grow(float[] b, int at, float[] by, int from)
    {
        for (int k = 0; k < 3; k++)
        {
            if (by[from + k] < b[at + k]) b[at + k] = by[from + k];
            if (by[from + 3 + k] > b[at + 3 + k]) b[at + 3 + k] = by[from + 3 + k];
        }
    }

    /// <summary>The bounds of the whole field in its own space: smallest x, y, z, then largest. False when it is empty.</summary>
    public bool FieldBounds(float[] to)
    {
        Reset(to, 0);
        for (int g = 0; g < groupCount; g++) Grow(to, 0, groupBounds, g * 6);
        return to[3] >= to[0];
    }

    /// <summary>The bounds of one cell of the field, wind included, in the same order.</summary>
    public void CellBounds(int cell, float[] to) => Array.Copy(cellBounds, cell * 6, to, 0, 6);

    /// <summary>One side of the view, in the field's space: x, y, z, w with x·px + y·py + z·pz + w >= 0 inside, (x, y, z) of length 1.</summary>
    public void SetPlane(int index, float x, float y, float z, float w)
    {
        int at = index * 4;
        planes[at] = x; planes[at + 1] = y; planes[at + 2] = z; planes[at + 3] = w;
        planeCount = Math.Max(planeCount, index + 1);
    }

    /// <summary>The eye in the field's space, and how its distances (in the field's metres) become effective ones.</summary>
    public void SetEye(float x, float y, float z, GrassLens viewLens)
    {
        eyeX = x; eyeY = y; eyeZ = z;
        lens = viewLens;
    }

    /// <summary>Distance outside a side of the view: how deep the box is past it (0 or more: at least partly inside).</summary>
    private float Inside(float[] b, int at)
    {
        float least = float.MaxValue;
        for (int p = 0; p < planeCount * 4; p += 4)
        {
            float d = planes[p] * (planes[p] > 0f ? b[at + 3] : b[at])
                + planes[p + 1] * (planes[p + 1] > 0f ? b[at + 4] : b[at + 1])
                + planes[p + 2] * (planes[p + 2] > 0f ? b[at + 5] : b[at + 2]) + planes[p + 3];
            if (d < least) least = d;
        }
        return least;
    }

    private void Range(float[] b, int at, out float near, out float far)
    {
        float x0 = b[at] - eyeX, x1 = b[at + 3] - eyeX, y0 = b[at + 1] - eyeY, y1 = b[at + 4] - eyeY, z0 = b[at + 2] - eyeZ, z1 = b[at + 5] - eyeZ;
        float nx = x0 > 0f ? x0 : x1 < 0f ? -x1 : 0f, ny = y0 > 0f ? y0 : y1 < 0f ? -y1 : 0f, nz = z0 > 0f ? z0 : z1 < 0f ? -z1 : 0f;
        float fx = Math.Max(-x0, x1), fy = Math.Max(-y0, y1), fz = Math.Max(-z0, z1);
        near = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
        far = (float)Math.Sqrt(fx * fx + fy * fy + fz * fz);
    }

    /// <summary>
    /// Finds the cells to draw. <paramref name="shadowMargin"/>: how far outside the view (metres) a tuft's shadow may
    /// still fall into it; negative turns the shadows off.
    /// </summary>
    public void Cull(float shadowMargin)
    {
        Array.Clear(ListRoom, 0, ListRoom.Length);
        Array.Clear(TypeFirstCell, 0, TypeFirstCell.Length);
        Candidates = 0;
        int n = 0;
        float end = 0f;
        for (int t = 0; t < types.Length; t++)
            if (types[t].Lods != null) end = Math.Max(end, types[t].Lods.FadeEnd);

        for (int g = 0; g < groupCount; g++)
        {
            int at = g * 6;
            if (groupBounds[at + 3] < groupBounds[at]) continue;
            Range(groupBounds, at, out float near, out _);
            if (lens.Effective(near) > end || Inside(groupBounds, at) < -Math.Max(0f, shadowMargin)) continue;
            for (int c = groupFirst[g]; c < groupFirst[g + 1]; c++)
                if (Look(c, shadowMargin, out found[n])) n++;
        }

        // By type, then near to far: grass in front hides grass behind it before that is shaded.
        for (int i = 0; i < n; i++) TypeFirstCell[cells[found[i].Cell].type + 1]++;
        for (int t = 0; t < types.Length; t++) TypeFirstCell[t + 1] += TypeFirstCell[t];
        for (int t = 0; t < types.Length; t++) SortType(t, n);
        CellCount = n;
    }

    private bool Look(int c, float shadowMargin, out Found f)
    {
        f = default;
        int at = c * 6;
        if (cellBounds[at + 3] < cellBounds[at]) return false;
        GrassLodProfile lods = types[cells[c].type].Lods;
        Range(cellBounds, at, out float near, out float far);
        // A little more on both sides: the GPU works out the distance of each tuft with its own rounding.
        near = Math.Max(0f, lens.Effective(near) * 0.999f - 0.02f);
        far = lens.Effective(far) * 1.001f + 0.02f;
        if (near > lods.FadeEnd) return false;
        float inside = Inside(cellBounds, at);
        bool view = inside >= 0f, shadow = shadowMargin >= 0f && inside >= -shadowMargin && near < lods.ShadowEnd;
        if (!view && !shadow) return false;
        int count = GrassMath.Kept(cells[c].count, lods.Cut(near));
        if (count == 0) return false;

        f.Cell = c;
        f.Count = count;
        f.Near = near;
        f.Far = far;
        f.Flags = (view ? InView : 0u) | (shadow ? NearShadow : 0u);
        Candidates += count;
        int lists = cells[c].type * ListsPerType, first = lods.Lod(near, out _);
        if (view)
            for (int l = first, last = lods.Lod(far, out _); l <= last; l++) ListRoom[lists + l] += count;
        if (shadow)
            for (int l = ShadowLod(first, lods.LodCount), last = ShadowLod(lods.Lod(Math.Min(far, lods.ShadowEnd), out _), lods.LodCount); l <= last; l++)
                ListRoom[lists + GrassMath.MaxLods + l] += count;
        return true;
    }

    /// <summary>The mesh a tuft casts its shadow with: never the most detailed one, whose extra shape no shadow map shows.</summary>
    public static int ShadowLod(int lod, int lodCount) => Math.Min(Math.Max(1, lod), lodCount - 1);

    /// <summary>Counting sort into rings of distance: exact order inside a ring does not matter.</summary>
    private void SortType(int type, int n)
    {
        int first = TypeFirstCell[type], count = TypeFirstCell[type + 1] - first;
        if (count == 0) return;
        float ring = BucketCount / Math.Max(1f, types[type].Lods.FadeEnd);
        Array.Clear(buckets, 0, buckets.Length);
        for (int i = 0; i < n; i++)
            if (cells[found[i].Cell].type == type) buckets[Ring(found[i].Near, ring) + 1]++;
        for (int b = 0; b < BucketCount; b++) buckets[b + 1] += buckets[b];
        for (int i = 0; i < n; i++)
            if (cells[found[i].Cell].type == type) sorted[first + buckets[Ring(found[i].Near, ring)]++] = found[i];
    }

    private static int Ring(float near, float ring) => Math.Min(BucketCount - 1, (int)(near * ring));

    /// <summary>How many chunks a type's cells make.</summary>
    public int ChunkCount(int type)
    {
        int chunks = 0;
        for (int i = TypeFirstCell[type]; i < TypeFirstCell[type + 1]; i++) chunks += (sorted[i].Count + ChunkSize - 1) / ChunkSize;
        return chunks;
    }

    /// <summary>The cell at <paramref name="index"/> of the field.</summary>
    public GrassCell CellAt(int index) => cells[index];
}
