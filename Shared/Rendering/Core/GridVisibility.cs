using System;
using System.Collections.Generic;

/// <summary>
/// Conservative line of sight on a 2D grid of cells, used to cull what the
/// camera cannot see in generated dungeons. Pure C# (no UnityEngine types), so
/// it is unit-tested outside Unity (see GridVisibilityTests).
///
/// A cell spans [x, x + 1] x [y, y + 1]. The eye is a point in cell units.
/// A cell counts as visible when straight lines from the eye reach the inside
/// of it without passing through the inside of a blocking cell. A line may run
/// along a blocking cell's edge, but a lone line with no neighbours that also
/// get through does not count: two blocking cells that touch at a corner seal
/// it.
///
/// Blocking cells can be shrunk by a margin on their sides that face open
/// cells, for walls that do not fill their whole cell (curved cave walls):
/// this only shows more, never less.
///
/// How: four 90-degree sweeps (north, south, east and west of the eye). Each
/// one walks rows away from the eye, and in each row walks cells outwards from
/// the eye's column, passing on the set of rays (as slope intervals) that get
/// through each cell to the cells behind and beside it. A cell is visible when
/// rays enter it; a blocking cell stops the rays that cross the inside of its
/// rectangle. The result is exact (no cell hidden that can be seen, none shown
/// that cannot), with the radius measured to each cell's nearest point.
/// </summary>
public sealed class GridVisibility
{
    /// <summary>The largest margin accepted: blocking cells keep at least a tenth of their width.</summary>
    public const double MaxMargin = 0.45;

    // Open intervals narrower than this are dropped: a single grazing ray between
    // two blocking cells that touch at a corner shows nothing.
    const double MinWidth = 1e-12;

    public int Width { get; }
    public int Height { get; }

    /// <summary>Cells marked visible by the last <see cref="Compute"/>.</summary>
    public int VisibleCount { get; private set; }

    readonly bool[] visible;
    readonly int[] prefix;
    readonly List<double> bottom = new List<double>();
    readonly List<double> next = new List<double>();
    readonly List<double> carry = new List<double>();
    readonly List<double> entering = new List<double>();
    readonly List<double> scratch = new List<double>();
    readonly List<double> clipScratch = new List<double>();
    readonly List<double> unionScratch = new List<double>();

    bool[] blocks;
    double ex, ey, radius, radius2, margin;

    public GridVisibility(int width, int height)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        Width = width;
        Height = height;
        visible = new bool[width * height];
        prefix = new int[(width + 1) * (height + 1)];
    }

    public int Index(int x, int y) => x + y * Width;

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    /// <summary>
    /// Works out which cells the eye can see.
    /// </summary>
    /// <param name="blocking">One entry per cell, index x + y * Width: true where the cell blocks sight.</param>
    /// <param name="eyeX">Eye position in cell units.</param>
    /// <param name="eyeY">Eye position in cell units.</param>
    /// <param name="viewRadius">Cells whose nearest point is farther than this (in cells) are not visible.</param>
    /// <param name="blockerMargin">How much blocking cells are shrunk on sides that face open cells (0 to 0.45).</param>
    /// <returns>
    /// False when the eye is outside the grid, inside a blocking cell or not a
    /// number: then every cell is marked visible (nothing gets culled).
    /// </returns>
    public bool Compute(bool[] blocking, double eyeX, double eyeY, double viewRadius, double blockerMargin)
    {
        if (blocking == null) throw new ArgumentNullException(nameof(blocking));
        if (blocking.Length != Width * Height)
            throw new ArgumentException("Expected " + (Width * Height) + " cells, got " + blocking.Length + ".", nameof(blocking));

        int cx = (int)Math.Floor(eyeX), cy = (int)Math.Floor(eyeY);
        if (double.IsNaN(eyeX) || double.IsNaN(eyeY) || double.IsInfinity(eyeX) || double.IsInfinity(eyeY)
            || !InBounds(cx, cy) || blocking[Index(cx, cy)])
        {
            SetAllVisible();
            return false;
        }

        blocks = blocking;
        ex = eyeX;
        ey = eyeY;
        radius = double.IsNaN(viewRadius) || viewRadius < 0 ? 0 : viewRadius;
        radius2 = radius * radius;
        margin = double.IsNaN(blockerMargin) ? 0 : Math.Max(0, Math.Min(MaxMargin, blockerMargin));

        Array.Clear(visible, 0, visible.Length);
        visible[Index(cx, cy)] = true;
        for (int quadrant = 0; quadrant < 4; quadrant++) Sweep(quadrant, cx, cy);
        BuildPrefix();
        blocks = null;
        return true;
    }

    /// <summary>Marks every cell visible (used when visibility cannot be worked out).</summary>
    public void SetAllVisible()
    {
        for (int i = 0; i < visible.Length; i++) visible[i] = true;
        BuildPrefix();
    }

    public bool IsVisible(int x, int y) => InBounds(x, y) && visible[Index(x, y)];

    /// <summary>
    /// True when any cell in the inclusive rectangle is visible. A rectangle
    /// wholly outside the grid counts as visible: what the grid does not cover
    /// is never culled.
    /// </summary>
    public bool AnyVisible(int minX, int minY, int maxX, int maxY)
    {
        if (minX > maxX || minY > maxY) return false;
        int x0 = Math.Max(0, minX), y0 = Math.Max(0, minY);
        int x1 = Math.Min(Width - 1, maxX), y1 = Math.Min(Height - 1, maxY);
        if (x0 > x1 || y0 > y1) return true;
        int row = Width + 1;
        int count = prefix[(y1 + 1) * row + (x1 + 1)] - prefix[y0 * row + (x1 + 1)]
                  - prefix[(y1 + 1) * row + x0] + prefix[y0 * row + x0];
        return count > 0;
    }

    void BuildPrefix()
    {
        int row = Width + 1;
        int total = 0;
        for (int y = 0; y < Height; y++)
        {
            int run = 0;
            for (int x = 0; x < Width; x++)
            {
                if (visible[Index(x, y)]) { run++; total++; }
                prefix[(y + 1) * row + (x + 1)] = prefix[y * row + (x + 1)] + run;
            }
        }
        VisibleCount = total;
    }

    bool Blocks(int x, int y) => !InBounds(x, y) || blocks[Index(x, y)];

    // Quadrants: 0 north (+y), 1 south (-y), 2 east (+x), 3 west (-x).
    // In each, v is the distance from the eye along the sweep direction and u the
    // sideways offset, so rays are u = s * v with slope s in [-1, 1].
    //
    // Each row is walked twice from the eye's column: outwards to the right for
    // rays with s >= 0 and to the left for s <= 0. A ray moving right enters a
    // cell through its bottom edge (from the row in front) or its left edge (from
    // the cell before it in the same row), and leaves through its top edge (to
    // the row behind) or its right edge (to the next cell). A blocking cell stops
    // the rays that cross the inside of its (shrunk) rectangle. Sets of rays are
    // sorted lists of closed slope intervals.

    void Sweep(int quadrant, int cx, int cy)
    {
        bool vertical = quadrant < 2;
        int rowStart = vertical ? cy : cx;
        int rowStep = quadrant == 0 || quadrant == 2 ? 1 : -1;
        double eyeSide = vertical ? ex : ey;
        int sideStart = (int)Math.Floor(eyeSide);
        int sideCount = vertical ? Width : Height;
        bottom.Clear();
        // The first row is the one the eye is in (or, with the eye exactly on a
        // row boundary, the one in front of it): rays start there.
        bool first = true;

        for (int j = 0; ; j++)
        {
            int rowCell = rowStart + rowStep * j;
            if (rowCell < 0 || rowCell >= (vertical ? Height : Width)) break;

            CellToUv(quadrant, vertical ? 0 : rowCell, vertical ? rowCell : 0, out _, out _, out double rowNear, out double rowFar);
            if (rowFar <= 0) continue;
            if (Math.Max(0, rowNear) > radius) break;
            if (!first && bottom.Count == 0) break;
            double bottomMin = first ? 0 : bottom[0];
            double bottomMax = first ? 0 : bottom[bottom.Count - 1];

            next.Clear();
            for (int dir = 1; dir >= -1; dir -= 2)
            {
                carry.Clear();
                for (int side = sideStart; side >= 0 && side < sideCount; side += dir)
                {
                    int x = vertical ? side : rowCell, y = vertical ? rowCell : side;
                    CellToUv(quadrant, x, y, out double ulo, out double uhi, out double vlo, out double vhi);
                    vlo = Math.Max(0, vlo);
                    // Past the 45-degree edge of this quadrant: nothing further can be reached.
                    if (dir > 0 ? ulo > vhi : uhi < -vhi) break;
                    // No ray from the row in front reaches this cell or any beyond it.
                    if (!first && carry.Count == 0 && (dir > 0 ? ulo / vlo > bottomMax : uhi / vlo < bottomMin)) break;

                    entering.Clear();
                    if (first)
                    {
                        if (side == sideStart)
                        {
                            entering.Add(dir > 0 ? 0 : -1);
                            entering.Add(dir > 0 ? 1 : 0);
                        }
                    }
                    else
                    {
                        Intersect(bottom, ulo / vlo, uhi / vlo, entering);
                        if (dir > 0) ClipTo(entering, 0, 1);
                        else ClipTo(entering, -1, 0);
                    }
                    if (carry.Count > 0)
                    {
                        // Rays that left the previous cell through the shared side.
                        double edge = dir > 0 ? ulo : uhi;
                        EdgeRange(edge, vlo, vhi, out double a, out double b);
                        Intersect(carry, a, b, scratch);
                        UnionInto(entering, scratch);
                    }
                    if (entering.Count == 0)
                    {
                        carry.Clear();
                        if (first) break;
                        continue;
                    }

                    int index = Index(x, y);
                    if (!visible[index] && Distance2(x, y) <= radius2) visible[index] = true;

                    if (blocks[index])
                    {
                        double x0 = x, x1 = x + 1, y0 = y, y1 = y + 1;
                        if (margin > 0)
                        {
                            if (!Blocks(x - 1, y)) x0 += margin;
                            if (!Blocks(x + 1, y)) x1 -= margin;
                            if (!Blocks(x, y - 1)) y0 += margin;
                            if (!Blocks(x, y + 1)) y1 -= margin;
                        }
                        RectToUv(quadrant, x0, x1, y0, y1, out double bulo, out double buhi, out double bvlo, out double bvhi);
                        if (bvhi > 0)
                        {
                            SlopeRange(bulo, buhi, Math.Max(0, bvlo), bvhi, out double smin, out double smax);
                            RemoveOpen(entering, smin, smax);
                        }
                    }

                    // Out through the top edge to the row behind, and through the far side to the next cell.
                    Intersect(entering, ulo / vhi, uhi / vhi, scratch);
                    UnionInto(next, scratch);
                    if (dir > 0) Intersect(entering, uhi / vhi, double.PositiveInfinity, carry);
                    else Intersect(entering, double.NegativeInfinity, ulo / vhi, carry);
                }
            }
            bottom.Clear();
            bottom.AddRange(next);
            first = false;
        }
    }

    /// <summary>Slopes of the rays that cross a side edge at u = edge, v in [vlo, vhi] (vlo &gt;= 0).</summary>
    static void EdgeRange(double edge, double vlo, double vhi, out double a, out double b)
    {
        if (edge > 0)
        {
            a = edge / vhi;
            b = vlo > 0 ? edge / vlo : double.PositiveInfinity;
        }
        else if (edge < 0)
        {
            a = vlo > 0 ? edge / vlo : double.NegativeInfinity;
            b = edge / vhi;
        }
        else if (vlo > 0)
        {
            a = b = 0;
        }
        else
        {
            // The edge runs through the eye: every ray crosses it there.
            a = double.NegativeInfinity;
            b = double.PositiveInfinity;
        }
    }

    // Interval sets: sorted, disjoint [lo, hi] pairs. Pieces narrower than
    // MinWidth are dropped, so a single grazing ray never counts.

    static void Intersect(List<double> set, double a, double b, List<double> result)
    {
        result.Clear();
        if (!(a <= b)) return;
        for (int i = 0; i < set.Count; i += 2)
        {
            double lo = Math.Max(set[i], a), hi = Math.Min(set[i + 1], b);
            if (hi - lo >= MinWidth)
            {
                result.Add(lo);
                result.Add(hi);
            }
        }
    }

    void ClipTo(List<double> set, double a, double b)
    {
        Intersect(set, a, b, clipScratch);
        set.Clear();
        set.AddRange(clipScratch);
    }

    void UnionInto(List<double> set, List<double> add)
    {
        if (add.Count == 0) return;
        if (set.Count == 0)
        {
            set.AddRange(add);
            return;
        }
        unionScratch.Clear();
        int i = 0, k = 0;
        while (i < set.Count || k < add.Count)
        {
            double lo, hi;
            if (k >= add.Count || (i < set.Count && set[i] <= add[k])) { lo = set[i]; hi = set[i + 1]; i += 2; }
            else { lo = add[k]; hi = add[k + 1]; k += 2; }
            int n = unionScratch.Count;
            if (n > 0 && lo <= unionScratch[n - 1])
            {
                if (hi > unionScratch[n - 1]) unionScratch[n - 1] = hi;
            }
            else
            {
                unionScratch.Add(lo);
                unionScratch.Add(hi);
            }
        }
        set.Clear();
        set.AddRange(unionScratch);
    }

    /// <summary>Removes the open interval (smin, smax).</summary>
    void RemoveOpen(List<double> set, double smin, double smax)
    {
        if (!(smin < smax)) return;
        unionScratch.Clear();
        for (int i = 0; i < set.Count; i += 2)
        {
            double lo = set[i], hi = set[i + 1];
            if (smax <= lo || smin >= hi)
            {
                unionScratch.Add(lo);
                unionScratch.Add(hi);
                continue;
            }
            if (smin - lo >= MinWidth)
            {
                unionScratch.Add(lo);
                unionScratch.Add(smin);
            }
            if (hi - smax >= MinWidth)
            {
                unionScratch.Add(smax);
                unionScratch.Add(hi);
            }
        }
        set.Clear();
        set.AddRange(unionScratch);
    }

    void CellToUv(int quadrant, int x, int y, out double ulo, out double uhi, out double vlo, out double vhi)
    {
        RectToUv(quadrant, x, x + 1, y, y + 1, out ulo, out uhi, out vlo, out vhi);
    }

    void RectToUv(int quadrant, double x0, double x1, double y0, double y1, out double ulo, out double uhi, out double vlo, out double vhi)
    {
        switch (quadrant)
        {
            case 0: ulo = x0 - ex; uhi = x1 - ex; vlo = y0 - ey; vhi = y1 - ey; break;
            case 1: ulo = x0 - ex; uhi = x1 - ex; vlo = ey - y1; vhi = ey - y0; break;
            case 2: ulo = y0 - ey; uhi = y1 - ey; vlo = x0 - ex; vhi = x1 - ex; break;
            default: ulo = y0 - ey; uhi = y1 - ey; vlo = ex - x1; vhi = ex - x0; break;
        }
    }

    /// <summary>Slopes u / v of the points of a rectangle with 0 &lt;= vlo &lt; vhi.</summary>
    static void SlopeRange(double ulo, double uhi, double vlo, double vhi, out double smin, out double smax)
    {
        smin = ulo >= 0 ? ulo / vhi : vlo > 0 ? ulo / vlo : double.NegativeInfinity;
        smax = uhi <= 0 ? uhi / vhi : vlo > 0 ? uhi / vlo : double.PositiveInfinity;
    }

    double Distance2(int x, int y)
    {
        double dx = ex < x ? x - ex : ex > x + 1 ? ex - (x + 1) : 0;
        double dy = ey < y ? y - ey : ey > y + 1 ? ey - (y + 1) : 0;
        return dx * dx + dy * dy;
    }
}
