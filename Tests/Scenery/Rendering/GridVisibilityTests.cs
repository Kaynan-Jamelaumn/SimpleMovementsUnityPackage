#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using NUnit.Framework;

/// <summary>
/// GridVisibility (pure C#): agrees with a brute-force ray test on random
/// grids (with and without a margin, eye anywhere including exactly on cell
/// edges and corners): it never hides a cell that can be seen and shows almost
/// none that cannot. Also: closed walls hide what is behind them, doors show
/// only their cone, and rectangle queries match cell-by-cell answers.
/// </summary>
public class GridVisibilityTests
{
    static bool[] Parse(string[] rows, out int width, out int height, out double eyeX, out double eyeY)
    {
        // Rows are listed top (largest y) first. '#' blocks, '.' is open, 'E' is the eye's cell.
        height = rows.Length;
        width = rows[0].Length;
        var cells = new bool[width * height];
        eyeX = eyeY = -1;
        for (int r = 0; r < height; r++)
        {
            int y = height - 1 - r;
            for (int x = 0; x < width; x++)
            {
                char c = rows[r][x];
                cells[x + y * width] = c == '#';
                if (c == 'E') { eyeX = x + 0.5; eyeY = y + 0.5; }
            }
        }
        return cells;
    }

    /// <summary>The same erosion rule GridVisibility uses: shrink only the sides that face open cells.</summary>
    static void Eroded(bool[] cells, int width, int height, int x, int y, double margin, out double x0, out double x1, out double y0, out double y1)
    {
        bool Blocks(int cx, int cy) => cx < 0 || cy < 0 || cx >= width || cy >= height || cells[cx + cy * width];
        x0 = x; x1 = x + 1; y0 = y; y1 = y + 1;
        if (!Blocks(x - 1, y)) x0 += margin;
        if (!Blocks(x + 1, y)) x1 -= margin;
        if (!Blocks(x, y - 1)) y0 += margin;
        if (!Blocks(x, y + 1)) y1 -= margin;
    }

    /// <summary>True when the segment passes through the inside of the rectangle.</summary>
    static bool SegmentEntersRect(double ax, double ay, double bx, double by, double x0, double x1, double y0, double y1)
    {
        double t0 = 0, t1 = 1, dx = bx - ax, dy = by - ay;
        if (!Clip(-dx, ax - x0, ref t0, ref t1)) return false;
        if (!Clip(dx, x1 - ax, ref t0, ref t1)) return false;
        if (!Clip(-dy, ay - y0, ref t0, ref t1)) return false;
        if (!Clip(dy, y1 - ay, ref t0, ref t1)) return false;
        if (t1 <= t0) return false;
        double tm = (t0 + t1) / 2, mx = ax + dx * tm, my = ay + dy * tm;
        return mx > x0 && mx < x1 && my > y0 && my < y1;
    }

    static bool Clip(double p, double q, ref double t0, ref double t1)
    {
        if (p == 0) return q >= 0;
        double r = q / p;
        if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
        else { if (r < t0) return false; if (r < t1) t1 = r; }
        return true;
    }

    /// <summary>
    /// Brute force: some sample point of the cell can be joined to the eye
    /// without entering a blocker, and so can a point just beside it (a lone
    /// line, such as one through the point where two blocking cells touch at a
    /// corner, does not count).
    /// </summary>
    static bool BruteVisible(bool[] cells, int width, int height, double eyeX, double eyeY, int cx, int cy, double radius, double margin)
    {
        const int k = 6;
        const double side = 1e-7;
        for (int sy = 0; sy <= k; sy++)
            for (int sx = 0; sx <= k; sx++)
            {
                double px = cx + Math.Min(1 - 1e-4, Math.Max(1e-4, sx / (double)k));
                double py = cy + Math.Min(1 - 1e-4, Math.Max(1e-4, sy / (double)k));
                double dx = px - eyeX, dy = py - eyeY;
                double length2 = dx * dx + dy * dy;
                if (length2 > radius * radius || length2 == 0) continue;
                double length = Math.Sqrt(length2), nx = -dy / length * side, ny = dx / length * side;
                if (Clear(cells, width, height, eyeX, eyeY, px, py, cx, cy, margin)
                    && (Clear(cells, width, height, eyeX, eyeY, px + nx, py + ny, cx, cy, margin)
                        || Clear(cells, width, height, eyeX, eyeY, px - nx, py - ny, cx, cy, margin)))
                    return true;
            }
        return false;
    }

    static bool Clear(bool[] cells, int width, int height, double eyeX, double eyeY, double px, double py, int cx, int cy, double margin)
    {
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (!cells[x + y * width] || (x == cx && y == cy)) continue;
                Eroded(cells, width, height, x, y, margin, out double x0, out double x1, out double y0, out double y1);
                if (SegmentEntersRect(eyeX, eyeY, px, py, x0, x1, y0, y1)) return false;
            }
        return true;
    }

    public enum EyeSpot { InsideACell, OnCellEdges }

    [Test]
    public void MatchesBruteForce_OnRandomGrids([Values(0.0, 0.3, 0.45)] double margin, [Values] EyeSpot spot)
    {
        var rng = new Random(20261218 + (int)(margin * 100) + (int)spot * 7);
        int checkedCells = 0, extra = 0, brute = 0;
        for (int trial = 0; trial < 40; trial++)
        {
            int width = 9 + rng.Next(6), height = 9 + rng.Next(6);
            var cells = new bool[width * height];
            double density = 0.15 + rng.NextDouble() * 0.3;
            for (int i = 0; i < cells.Length; i++) cells[i] = rng.NextDouble() < density;
            int ex = rng.Next(width), ey = rng.Next(height);
            cells[ex + ey * width] = false;
            double eyeX = ex + 0.05 + rng.NextDouble() * 0.9, eyeY = ey + 0.05 + rng.NextDouble() * 0.9;
            if (spot == EyeSpot.OnCellEdges)
            {
                // On the cell's left edge, bottom edge or bottom-left corner (the
                // neighbours there may be rock: the eye then touches a wall).
                int pick = trial % 3;
                if (pick != 1) eyeX = ex;
                if (pick != 0) eyeY = ey;
            }
            double radius = 4 + rng.NextDouble() * 10;

            var vis = new GridVisibility(width, height);
            Assert.That(vis.Compute(cells, eyeX, eyeY, radius, margin), Is.True);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    bool b = BruteVisible(cells, width, height, eyeX, eyeY, x, y, radius, margin);
                    checkedCells++;
                    if (b) brute++;
                    if (b) Assert.That(vis.IsVisible(x, y), "trial " + trial + ": cell " + x + "," + y + " is visible but was hidden");
                    else if (vis.IsVisible(x, y)) extra++;
                }
        }
        // The brute force only samples points, so it can miss a sliver that is
        // seen; beyond that the two must agree.
        Assert.That(extra, Is.LessThan(Math.Max(3, (checkedCells - brute) / 50)), "shows cells that cannot be seen");
    }

    [Test]
    public void OpenGrid_EyeOnACorner_SeesEverything()
    {
        var cells = new bool[8 * 6];
        var vis = new GridVisibility(8, 6);
        Assert.That(vis.Compute(cells, 3, 2, 100, 0), Is.True);
        Assert.That(vis.VisibleCount, Is.EqualTo(48));
    }

    [Test]
    public void EyeAgainstAWall_SeesNothingThroughIt()
    {
        var cells = Parse(new[]
        {
            "...#...",
            "...#...",
            "...#E..",
            "...#...",
            "...#...",
        }, out int w, out int h, out _, out double ey);
        var vis = new GridVisibility(w, h);
        // The eye stands on the wall's face (x = 4).
        Assert.That(vis.Compute(cells, 4, ey, 50, 0), Is.True);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < 3; x++)
                Assert.That(vis.IsVisible(x, y), Is.False, "cell " + x + "," + y);
        Assert.That(vis.IsVisible(3, 2), Is.True, "the wall itself");
        Assert.That(vis.IsVisible(6, 0), Is.True);
    }

    [Test]
    public void ClosedRoom_HidesEverythingOutside()
    {
        var cells = Parse(new[]
        {
            "............",
            ".######.....",
            ".#....#.....",
            ".#..E.#.....",
            ".#....#.....",
            ".######.....",
            "............",
        }, out int w, out int h, out double ex, out double ey);
        foreach (double margin in new[] { 0.0, 0.3 })
        {
            var vis = new GridVisibility(w, h);
            Assert.That(vis.Compute(cells, ex, ey, 50, margin), Is.True);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool insideOrWall = x >= 1 && x <= 6 && y >= 1 && y <= 5;
                    bool corner = (x == 1 || x == 6) && (y == 1 || y == 5);
                    // The room's corner cells touch the inside only at a point:
                    // hidden when walls fill their cells, seen once they are shrunk.
                    bool expected = insideOrWall && (!corner || margin > 0);
                    Assert.That(vis.IsVisible(x, y), Is.EqualTo(expected), "margin " + margin + ", cell " + x + "," + y);
                }
        }
    }

    [Test]
    public void Door_ShowsOnlyTheConeThroughIt()
    {
        var cells = Parse(new[]
        {
            "...........",
            "...........",
            "...........",
            "#####.#####",
            "...........",
            ".....E.....",
        }, out int w, out int h, out double ex, out double ey);
        var vis = new GridVisibility(w, h);
        vis.Compute(cells, ex, ey, 50, 0);
        Assert.That(vis.IsVisible(5, 5), "straight through the door");
        Assert.That(vis.IsVisible(5, 4));
        Assert.That(vis.IsVisible(0, 5), Is.False, "behind the wall, far to the side");
        Assert.That(vis.IsVisible(10, 5), Is.False);
        Assert.That(vis.IsVisible(0, 1), Is.True, "same side as the eye");
        Assert.That(vis.AnyVisible(0, 4, 2, 5), Is.False);
        Assert.That(vis.AnyVisible(0, 4, 5, 5), Is.True);
    }

    [Test]
    public void DiagonalCornerContact_SealsWithoutMargin_OpensWithMargin()
    {
        // Two rock cells touch only at a corner on the eye's 45-degree line.
        var cells = Parse(new[]
        {
            ".....",
            "..#..",
            "...#.",
            ".E...",
            ".....",
        }, out int w, out int h, out double ex, out double ey);
        // Put the eye exactly on the diagonal through the touching corner (3, 3).
        ex = 1.5; ey = 1.5;
        var sealedRoom = new GridVisibility(w, h);
        sealedRoom.Compute(cells, ex, ey, 50, 0);
        Assert.That(sealedRoom.IsVisible(4, 4), Is.False, "seen only through a corner point");
        var withMargin = new GridVisibility(w, h);
        withMargin.Compute(cells, ex, ey, 50, 0.3);
        Assert.That(withMargin.IsVisible(4, 4), Is.True, "with a margin the corner is a real gap");
    }

    [Test]
    public void Radius_LimitsWhatIsSeen()
    {
        var cells = new bool[30 * 3];
        var vis = new GridVisibility(30, 3);
        vis.Compute(cells, 0.5, 1.5, 10, 0);
        Assert.That(vis.IsVisible(10, 1), Is.True, "nearest point 9.5 cells away");
        Assert.That(vis.IsVisible(11, 1), Is.False, "nearest point 10.5 cells away");
        Assert.That(vis.VisibleCount, Is.EqualTo(33));
    }

    [Test]
    public void EyeInRockOrOutside_ShowsEverything()
    {
        var cells = new bool[25];
        cells[12] = true;
        var vis = new GridVisibility(5, 5);
        Assert.That(vis.Compute(cells, 2.5, 2.5, 10, 0), Is.False);
        Assert.That(vis.VisibleCount, Is.EqualTo(25));
        Assert.That(vis.Compute(cells, -3, 2, 10, 0), Is.False);
        Assert.That(vis.Compute(cells, double.NaN, 2, 10, 0), Is.False);
        Assert.That(vis.VisibleCount, Is.EqualTo(25));
    }

    [Test]
    public void AnyVisible_MatchesCellByCell()
    {
        var rng = new Random(7);
        var cells = new bool[16 * 12];
        for (int i = 0; i < cells.Length; i++) cells[i] = rng.NextDouble() < 0.3;
        cells[5 + 5 * 16] = false;
        var vis = new GridVisibility(16, 12);
        vis.Compute(cells, 5.5, 5.5, 20, 0.2);
        for (int trial = 0; trial < 500; trial++)
        {
            int x0 = rng.Next(16), y0 = rng.Next(12), x1 = x0 + rng.Next(5), y1 = y0 + rng.Next(5);
            bool any = false;
            for (int y = y0; y <= Math.Min(11, y1); y++)
                for (int x = x0; x <= Math.Min(15, x1); x++)
                    any |= vis.IsVisible(x, y);
            Assert.That(vis.AnyVisible(x0, y0, x1, y1), Is.EqualTo(any));
        }
        Assert.That(vis.AnyVisible(-10, -10, -5, -5), Is.True, "outside the grid is never culled");
        Assert.That(vis.AnyVisible(3, 3, 2, 2), Is.False, "empty rectangle");
    }

    [Test]
    public void BadInput_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GridVisibility(0, 4));
        var vis = new GridVisibility(4, 4);
        Assert.Throws<ArgumentNullException>(() => vis.Compute(null, 1, 1, 5, 0));
        Assert.Throws<ArgumentException>(() => vis.Compute(new bool[15], 1, 1, 5, 0));
    }
}
#endif
