using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Finds the place a painted room (<see cref="RoomTemplate"/>) needs in and around the room it is for, while rooms are
    /// only marked on the grid and no passage is carved yet: on the room's own cells or, where it is too small, in the rock
    /// around it that belongs to nobody - as long as passages still find their way round it.
    /// </summary>
    internal sealed class TemplateSpace
    {
        /// <summary>The rock a widened room should leave between itself and everything else.</summary>
        private const int Margin = 3;
        /// <summary>How far round the room passages are looked at, and how many places are tried.</summary>
        private const int Around = 8, Tries = 12;
        /// <summary>Fewer places than this for a passage are a corner nothing leads to.</summary>
        private const int Corner = 8;
        private const byte Own = 255;

        private readonly FloorLayout floor;
        private readonly TileGrid grid;
        private readonly int passage;

        // The cells around the area looked at: Own, or how much solid rock lies between a cell and the next stranger (0 = the
        // cell can't be used, Margin = plenty).
        private Area of;
        private int left, bottom, width, height, reachX, reachY;
        private byte[] cells = new byte[0];
        private bool[] taken = new bool[0];
        private int[] before = new int[0], after = new int[0];
        private bool knowBefore;
        private readonly Stack<int> stack = new Stack<int>();
        private readonly Dictionary<int, int> became = new Dictionary<int, int>();
        private readonly List<int> sizes = new List<int>();
        private readonly List<(float score, int x, int y)> places = new List<(float, int, int)>();

        public TemplateSpace(FloorLayout floor, int passage)
        {
            this.floor = floor;
            this.passage = Mathf.Max(1, passage);
            grid = floor.Grid;
        }

        /// <summary>South-west corner of the place found last (grid cells).</summary>
        public Vector2Int Place { get; private set; }

        /// <summary>A room has grown: what was read of the grid is no longer true.</summary>
        public void Forget() => of = null;

        /// <summary>
        /// Is there a place for <paramref name="t"/>? <paramref name="gained"/> gets the cells the area has to gain for it
        /// (none when it fits as it is).
        /// </summary>
        public bool Find(Area area, TemplateInfo t, List<int> gained)
        {
            gained?.Clear();
            if (area.TemplateIndex >= 0 || area.Fixed || !t.Styles.Contains(area.Style))
                return false;
            RectInt b = area.Bounds;
            if (t.Width <= b.width && t.Height <= b.height)
            {
                Read(area, 0, 0);
                if (Inside(b, t))
                    return true;
            }
            if (!CanGrow(area))
                return false;
            Read(area, t.Width + Around, t.Height + Around);

            // The room moves as little as possible: its middle stays inside, and the place that keeps most of it wins.
            int middleX = b.xMin + b.width / 2, middleY = b.yMin + b.height / 2;
            places.Clear();
            for (int y = middleY - t.Height + 1; y <= middleY; y++)
                for (int x = middleX - t.Width + 1; x <= middleX; x++)
                    if (Score(t, x, y, out float score))
                        places.Add((score, x, y));
            places.Sort((p, q) => p.score != q.score ? q.score.CompareTo(p.score) : p.y != q.y ? p.y.CompareTo(q.y) : p.x.CompareTo(q.x));
            for (int k = 0; k < places.Count && k < Tries; k++)
            {
                (float _, int x, int y) = places[k];
                if (IsInTheWay(t, x, y))
                    continue;
                for (int i = 0; gained != null && i < t.Floor.Length; i++)
                    if ((t.Floor[i] || t.Pillar[i]) && At(x + i % t.Width, y + i / t.Width) != Own)
                        gained.Add(grid.Index(x + i % t.Width, y + i / t.Width));
                Place = new Vector2Int(x, y);
                return true;
            }
            return false;
        }

        /// <summary>Does it fit on the area's own cells? In their middle if it can, else in the first place there is.</summary>
        private bool Inside(RectInt b, TemplateInfo t)
        {
            bool Fits(int x, int y)
            {
                for (int i = 0; i < t.Floor.Length; i++)
                    if ((t.Floor[i] || t.Pillar[i]) && At(x + i % t.Width, y + i / t.Width) != Own)
                        return false;
                Place = new Vector2Int(x, y);
                return true;
            }

            if (Fits(b.xMin + (b.width - t.Width) / 2, b.yMin + (b.height - t.Height) / 2))
                return true;
            for (int y = b.yMin; y <= b.yMax - t.Height; y++)
                for (int x = b.xMin; x <= b.xMax - t.Width; x++)
                    if (Fits(x, y))
                        return true;
            return false;
        }

        /// <summary>Plain built rooms only: not a cave, a pillared hall, a courtyard or an island.</summary>
        private bool CanGrow(Area area)
        {
            if (area.Style == ZoneStyle.Cavern || (area.Kind != AreaKind.Room && area.Kind != AreaKind.Hall))
                return false;
            RectInt b = area.Bounds;
            for (int y = b.yMin; y < b.yMax; y++)
                for (int x = b.xMin; x < b.xMax; x++)
                    if (grid.Has(grid.Index(x, y), CellFlags.Pillar | CellFlags.Roofed | CellFlags.Outdoor | CellFlags.Chasm | CellFlags.Organic))
                        return false;
            return true;
        }

        /// <summary>Can it stand here, and how good is that: rock around it first, then what it keeps of the room.</summary>
        private bool Score(TemplateInfo t, int x, int y, out float score)
        {
            int tight = 0, kept = 0;
            score = 0f;
            for (int i = 0; i < t.Floor.Length; i++)
            {
                if (!t.Floor[i] && !t.Pillar[i])
                    continue;
                byte c = At(x + i % t.Width, y + i / t.Width);
                if (c == 0)
                    return false;
                if (c == Own)
                    kept++;
                else
                    tight = Mathf.Max(tight, Margin - c);
            }
            score = kept - tight * 40f;
            return true;
        }

        // ------------------------------------------------------------------ passages

        /// <summary>
        /// Would the room, standing here, part places a passage could lead between until now? Then something behind it may only
        /// be reached through a gap too narrow for a passage.
        /// </summary>
        private bool IsInTheWay(TemplateInfo t, int x, int y)
        {
            int n = width * height;
            if (taken.Length < n)
            {
                taken = new bool[n];
                before = new int[n];
                after = new int[n];
                knowBefore = false;
            }
            if (!knowBefore)
            {
                for (int i = 0; i < n; i++)
                    taken[i] = cells[i] == Own;
                Label(before);
                knowBefore = true;
            }
            System.Array.Clear(taken, 0, n);
            for (int i = 0; i < t.Floor.Length; i++)
                if (t.Floor[i] || t.Pillar[i])
                    taken[x + i % t.Width - left + (y + i / t.Width - bottom) * width] = true;
            Label(after);
            became.Clear();
            for (int i = 0; i < n; i++)
            {
                if (before[i] == 0 || after[i] == 0 || sizes[after[i] - 1] < Corner)
                    continue;
                if (!became.TryGetValue(before[i], out int part))
                    became[before[i]] = after[i];
                else if (part != after[i])
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Numbers (from 1) the places a passage, with a wall on each side, can get to from one another in the rock around the
        /// cells <see cref="taken"/> by the room; 0 = there is no place for one.
        /// </summary>
        private void Label(int[] labels)
        {
            const int Unknown = -1;
            for (int j = 0; j < height; j++)
                for (int i = 0; i < width; i++)
                    labels[i + j * width] = HasRoom(i, j) ? Unknown : 0;
            sizes.Clear();
            for (int start = 0; start < width * height; start++)
            {
                if (labels[start] != Unknown)
                    continue;
                int label = sizes.Count + 1, size = 0;
                labels[start] = label;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int c = stack.Pop(), i = c % width, j = c / width;
                    size++;
                    if (i > 0) Visit(c - 1);
                    if (i < width - 1) Visit(c + 1);
                    if (j > 0) Visit(c - width);
                    if (j < height - 1) Visit(c + width);
                }
                sizes.Add(size);

                void Visit(int c)
                {
                    if (labels[c] != Unknown)
                        return;
                    labels[c] = label;
                    stack.Push(c);
                }
            }
        }

        private bool HasRoom(int i, int j)
        {
            if (i + passage > width || j + passage > height)
                return false;
            for (int y = j - 1; y <= j + passage; y++)
                for (int x = i - 1; x <= i + passage; x++)
                {
                    if (x < 0 || y < 0 || x >= width || y >= height)
                        continue;
                    int c = x + y * width;
                    if (taken[c] || (cells[c] == 0 && x >= i && y >= j && x < i + passage && y < j + passage))
                        return false;
                }
            return true;
        }

        // ------------------------------------------------------------------ the cells around

        private byte At(int x, int y) => x < left || y < bottom || x >= left + width || y >= bottom + height ? (byte)0 : cells[x - left + (y - bottom) * width];

        private void Read(Area area, int moreX, int moreY)
        {
            if (of == area && reachX >= moreX && reachY >= moreY)
                return;
            of = area;
            reachX = moreX;
            reachY = moreY;
            knowBefore = false;
            RectInt b = area.Bounds, inside = floor.Spec.Footprint;
            left = b.xMin - moreX;
            bottom = b.yMin - moreY;
            width = b.width + 2 * moreX;
            height = b.height + 2 * moreY;
            if (cells.Length < width * height)
                cells = new byte[width * height];
            for (int j = 0; j < height; j++)
                for (int i = 0; i < width; i++)
                {
                    int x = left + i, y = bottom + j;
                    byte value = 0;
                    if (grid.InBounds(x, y))
                    {
                        int n = grid.Index(x, y);
                        if (grid.Area[n] == area.Id && grid.IsWalkable(n))
                            value = Own;
                        else if (grid.IsCarvable(n) && grid.IsRock(n) && inside.Contains(new Vector2Int(x, y)))
                            value = Rock(area, x, y);
                    }
                    cells[i + j * width] = value;
                }
        }

        /// <summary>The solid cells between a cell and the next one that belongs to something else (at most <see cref="Margin"/>).</summary>
        private byte Rock(Area area, int x, int y)
        {
            for (int ring = 1; ring <= Margin; ring++)
                for (int oy = -ring; oy <= ring; oy++)
                    for (int ox = -ring; ox <= ring; ox += oy == -ring || oy == ring ? 1 : 2 * ring)
                    {
                        if (!grid.InBounds(x + ox, y + oy))
                            continue;
                        int o = grid.Index(x + ox, y + oy);
                        if (grid.Type[o] != CellType.Solid && grid.Area[o] != area.Id)
                            return (byte)(ring - 1);
                    }
            return Margin;
        }
    }
}
