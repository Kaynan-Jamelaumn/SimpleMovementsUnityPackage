#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// A room's floor plan as cells to paint on: read from the text of a <see cref="RoomTemplate"/> and written back to it. Row 0
    /// is the north side, as in the text.
    /// </summary>
    internal sealed class RoomPlan
    {
        public const char Outside = '#', Floor = '.', Pillar = 'P', Door = 'D';
        /// <summary>The fewest and the most cells of a side.</summary>
        public const int Least = 2, Most = 40;

        public readonly int Width, Height;
        private readonly char[] cells;

        public RoomPlan(int width, int height, char fill = Outside)
        {
            Width = Mathf.Clamp(width, 1, Most);
            Height = Mathf.Clamp(height, 1, Most);
            cells = new char[Width * Height];
            for (int i = 0; i < cells.Length; i++)
                cells[i] = fill;
        }

        public bool Contains(int x, int row) => x >= 0 && row >= 0 && x < Width && row < Height;

        public char this[int x, int row]
        {
            get => Contains(x, row) ? cells[row * Width + x] : Outside;
            set
            {
                if (Contains(x, row))
                    cells[row * Width + x] = value;
            }
        }

        public bool Walkable(int x, int row) => this[x, row] == Floor || this[x, row] == Door;

        public int Count(char what) => cells.Count(c => c == what);

        // ------------------------------------------------------------------ text

        public static RoomPlan Read(string text)
        {
            List<string> rows = (text ?? "").Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
            var plan = new RoomPlan(rows.Count == 0 ? 1 : rows.Max(l => l.Length), Mathf.Max(1, rows.Count));
            for (int row = 0; row < rows.Count; row++)
                for (int x = 0; x < rows[row].Length; x++)
                    plan[x, row] = rows[row][x] switch
                    {
                        '.' => Floor,
                        'P' => Pillar,
                        'p' => Pillar,
                        'D' => Door,
                        'd' => Door,
                        _ => Outside,
                    };
            return plan;
        }

        public string Write()
        {
            var text = new StringBuilder((Width + 1) * Height);
            for (int row = 0; row < Height; row++)
            {
                if (row > 0)
                    text.Append('\n');
                text.Append(cells, row * Width, Width);
            }
            return text.ToString();
        }

        // ------------------------------------------------------------------ changing its shape

        private RoomPlan Map(int width, int height, Func<int, int, char> from)
        {
            var plan = new RoomPlan(width, height);
            for (int row = 0; row < plan.Height; row++)
                for (int x = 0; x < plan.Width; x++)
                    plan[x, row] = from(x, row);
            return plan;
        }

        /// <summary>
        /// The room one cell longer at a side (or shorter): the row next to the edge is there twice, so walls and doors at the edge
        /// stay what they are.
        /// </summary>
        public RoomPlan Stretched(Dir4 side, bool longer)
        {
            bool across = side == Dir4.East || side == Dir4.West, atStart = side == Dir4.West || side == Dir4.North;
            int length = across ? Width : Height;
            if (longer ? length >= Most : length <= Least)
                return this;
            int at = atStart ? Mathf.Min(1, length - 1) : Mathf.Max(0, length - 2);   // the row next to the edge
            int by = longer ? 1 : -1;
            return Map(Width + (across ? by : 0), Height + (across ? 0 : by), (x, row) =>
            {
                int k = across ? x : row;
                bool twin = longer && k == at + 1;
                int old = longer ? (k <= at ? k : k - 1) : (k < at ? k : k + 1);
                char c = across ? this[old, row] : this[x, old];
                // (Its pillars and doors are not there twice.)
                if (!twin || (c != Pillar && c != Door))
                    return c;
                return c == Pillar ? Floor : BesideDoor(across ? old : x, across ? row : old, across);
            });
        }

        /// <summary>What stands beside a door in the row that is drawn out: the wall it is in, or the floor.</summary>
        private char BesideDoor(int x, int row, bool across)
        {
            char a = across ? this[x - 1, row] : this[x, row - 1], b = across ? this[x + 1, row] : this[x, row + 1];
            return a == Floor || b == Floor ? Floor : Outside;
        }

        /// <summary>Turned to the right by a quarter.</summary>
        public RoomPlan Turned() => Map(Height, Width, (x, row) => this[row, Height - 1 - x]);

        /// <summary>West becomes east, or north south.</summary>
        public RoomPlan Flipped(bool upDown) => Map(Width, Height, (x, row) => upDown ? this[x, Height - 1 - row] : this[Width - 1 - x, row]);

        /// <summary>Without the empty rows round it.</summary>
        public RoomPlan Trimmed()
        {
            int x0 = Width, x1 = -1, y0 = Height, y1 = -1;
            for (int row = 0; row < Height; row++)
                for (int x = 0; x < Width; x++)
                    if (this[x, row] != Outside)
                    {
                        x0 = Mathf.Min(x0, x);
                        x1 = Mathf.Max(x1, x);
                        y0 = Mathf.Min(y0, row);
                        y1 = Mathf.Max(y1, row);
                    }
            return x1 < 0 ? this : Map(x1 - x0 + 1, y1 - y0 + 1, (x, row) => this[x0 + x, y0 + row]);
        }

        // ------------------------------------------------------------------ ready-made shapes

        /// <summary>The ready-made rooms, by name (a "/" makes a submenu).</summary>
        public static readonly (string name, Func<int, int, RoomPlan> make)[] Shapes =
        {
            ("Rectangle", (w, h) => Make(w, h, (x, y, fx, fy) => true)),
            ("Round", (w, h) => Make(w, h, (x, y, fx, fy) => fx * fx + fy * fy <= 1.02f)),
            ("Octagon", (w, h) => Make(w, h, (x, y, fx, fy) => Mathf.Abs(fx) + Mathf.Abs(fy) <= 1.42f)),
            ("Cross", (w, h) => Make(w, h, (x, y, fx, fy) => Mathf.Abs(fx) <= 0.42f || Mathf.Abs(fy) <= 0.42f)),
            ("L", (w, h) => Make(w, h, (x, y, fx, fy) => fx <= 0f || fy >= 0f)),
            ("T", (w, h) => Make(w, h, (x, y, fx, fy) => fy <= -0.1f || Mathf.Abs(fx) <= 0.42f)),
            ("Horseshoe", (w, h) => Make(w, h, (x, y, fx, fy) => fy <= -0.15f || Mathf.Abs(fx) >= 0.38f)),
            ("Ring", (w, h) => Make(w, h, (x, y, fx, fy) => Mathf.Abs(fx) >= 0.45f || Mathf.Abs(fy) >= 0.45f)),
            ("Hall With Two Rows Of Pillars", (w, h) => Pillars(Make(w, h, (x, y, fx, fy) => true), false)),
            ("Hall With Pillars All Round", (w, h) => Pillars(Make(w, h, (x, y, fx, fy) => true), true)),
            ("Nave With An Apse", (w, h) => Pillars(Make(w, h, (x, y, fx, fy) => fy >= -0.45f || fx * fx + (fy + 0.45f) * (fy + 0.45f) * 3.2f <= 1.02f), false)),
        };

        /// <summary>
        /// A room of those cells <paramref name="isIn"/> says yes to (it gets the cell, and its middle from -1 to 1), with a door in
        /// the middle of each side.
        /// </summary>
        private static RoomPlan Make(int width, int height, Func<int, int, float, float, bool> isIn)
        {
            var plan = new RoomPlan(width, height);
            for (int row = 0; row < plan.Height; row++)
                for (int x = 0; x < plan.Width; x++)
                    if (isIn(x, row, (x + 0.5f) / plan.Width * 2f - 1f, (row + 0.5f) / plan.Height * 2f - 1f))
                        plan[x, row] = Floor;
            plan.DoorsInTheMiddle();
            return plan;
        }

        /// <summary>A door in the middle of each side: the first floor one comes to from there.</summary>
        private void DoorsInTheMiddle()
        {
            for (int side = 0; side < 4; side++)
            {
                bool upright = side % 2 == 0;
                int x = side == 1 ? Width - 1 : side == 3 ? 0 : (Width - 1) / 2, row = side == 2 ? Height - 1 : side == 0 ? 0 : (Height - 1) / 2;
                while (Contains(x, row) && this[x, row] != Floor)
                {
                    if (upright)
                        row += side == 0 ? 1 : -1;
                    else
                        x += side == 3 ? 1 : -1;
                }
                this[x, row] = Contains(x, row) ? Door : Outside;
            }
        }

        private static RoomPlan Pillars(RoomPlan plan, bool allRound)
        {
            // Two cells between them and to the walls: 3 m, so everybody gets round them.
            int inset = plan.Width >= 7 ? 2 : 1;
            for (int row = 2; row < plan.Height - 2; row += 3)
            {
                Stand(inset, row);
                Stand(plan.Width - 1 - inset, row);
            }
            if (allRound)
                for (int x = inset + 3; x < plan.Width - 1 - inset - 2; x += 3)
                {
                    Stand(x, 2);
                    Stand(x, 2 + (plan.Height - 5) / 3 * 3);
                }
            return plan;

            void Stand(int x, int row)
            {
                if (plan[x, row] == Floor && plan[x - 1, row] != Outside && plan[x + 1, row] != Outside && plan[x, row - 1] != Outside && plan[x, row + 1] != Outside)
                    plan[x, row] = Pillar;
            }
        }

        // ------------------------------------------------------------------ looking it over

        /// <summary>Does a corridor get to this door - is there a side of it outside the room?</summary>
        public bool Opens(int x, int row) => this[x, row] == Door && (this[x, row - 1] == Outside || this[x, row + 1] == Outside || this[x - 1, row] == Outside || this[x + 1, row] == Outside);

        /// <summary>A place so narrow that only one person at a time gets through: no two by two cells of floor here.</summary>
        public bool Narrow(int x, int row)
        {
            if (this[x, row] != Floor)
                return false;
            for (int dy = -1; dy <= 0; dy++)
                for (int dx = -1; dx <= 0; dx++)
                    if (Walkable(x + dx, row + dy) && Walkable(x + dx + 1, row + dy) && Walkable(x + dx, row + dy + 1) && Walkable(x + dx + 1, row + dy + 1))
                        return false;
            return true;
        }

        /// <summary>The cells one can walk to from the doors (index = x + row * width); while there is none, from the first cell of floor.</summary>
        public bool[] Reached()
        {
            var reached = new bool[Width * Height];
            var open = new Queue<Vector2Int>();
            for (int row = 0; row < Height; row++)
                for (int x = 0; x < Width; x++)
                    if (Opens(x, row))
                        Go(x, row);
            for (int i = 0; open.Count == 0 && i < reached.Length; i++)
                Go(i % Width, i / Width);
            while (open.Count > 0)
            {
                Vector2Int c = open.Dequeue();
                Go(c.x + 1, c.y);
                Go(c.x - 1, c.y);
                Go(c.x, c.y + 1);
                Go(c.x, c.y - 1);
            }
            return reached;

            void Go(int x, int row)
            {
                if (!Walkable(x, row) || reached[row * Width + x])
                    return;
                reached[row * Width + x] = true;
                open.Enqueue(new Vector2Int(x, row));
            }
        }

        // ------------------------------------------------------------------ pictures

        private static readonly Color32 FloorColor = new Color32(176, 168, 152, 255), PillarColor = new Color32(108, 92, 78, 255), DoorColor = new Color32(96, 168, 235, 255), NoColor = new Color32(0, 0, 0, 0);

        public static Color ColorOf(char cell) => cell == Floor ? FloorColor : cell == Pillar ? PillarColor : cell == Door ? DoorColor : (Color)NoColor;

        /// <summary>One dot for each cell. Give the last one back to have it painted over.</summary>
        public Texture2D Paint(Texture2D reuse, Color32? narrow = null, Color32? cutOff = null)
        {
            if (reuse == null || reuse.width != Width || reuse.height != Height)
            {
                if (reuse != null)
                    UnityEngine.Object.DestroyImmediate(reuse);
                reuse = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            }
            var dots = new Color32[Width * Height];
            bool[] reached = cutOff.HasValue ? Reached() : null;
            for (int row = 0; row < Height; row++)
                for (int x = 0; x < Width; x++)
                {
                    Color32 c = this[x, row] == Floor ? FloorColor : this[x, row] == Pillar ? PillarColor : this[x, row] == Door ? DoorColor : NoColor;
                    if (reached != null && Walkable(x, row) && !reached[row * Width + x])
                        c = cutOff.Value;
                    else if (narrow.HasValue && Narrow(x, row))
                        c = narrow.Value;
                    dots[(Height - 1 - row) * Width + x] = c;
                }
            reuse.SetPixels32(dots);
            reuse.Apply(false);
            return reuse;
        }

        private static readonly Dictionary<RoomTemplate, (Texture2D picture, int seen)> pictures = new Dictionary<RoomTemplate, (Texture2D, int)>();
        private static readonly Dictionary<RoomTemplate, RoomSlice> slices = new Dictionary<RoomTemplate, RoomSlice>();

        /// <summary>A small picture of a template's plan.</summary>
        public static Texture PictureOf(RoomTemplate t)
        {
            if (pictures.Count == 0 && slices.Count == 0)
                AssemblyReloadEvents.beforeAssemblyReload += ForgetPictures;
            if (t.mode == RoomTemplate.TemplateMode.Prefab)
            {
                if (t.prefab == null)
                    return null;
                if (!slices.TryGetValue(t, out RoomSlice slice))
                    slices[t] = slice = new RoomSlice();
                return slice.Of(t.prefab, Vector2Int.Min(Vector2Int.Max(Vector2Int.one, t.footprint), Vector2Int.one * 80), 1.5f, t.pivot, t.prefabOffset);
            }
            int now = EditorUtility.GetDirtyCount(t);
            if (pictures.TryGetValue(t, out (Texture2D picture, int seen) p) && p.picture != null && p.seen == now)
                return p.picture;
            p = (Read(t.shapeMask).Paint(p.picture), now);
            pictures[t] = p;
            return p.picture;
        }

        private static void ForgetPictures()
        {
            foreach ((Texture2D picture, int _) in pictures.Values)
                if (picture != null)
                    UnityEngine.Object.DestroyImmediate(picture);
            pictures.Clear();
            foreach (RoomSlice slice in slices.Values)
                slice.Dispose();
            slices.Clear();
        }

        /// <summary>"11 × 9 cells · 4 doors" (what is wrong, when it can't be used).</summary>
        public static string Describe(RoomTemplate t)
        {
            if (!t.TryGetPlan(out int w, out int h, out bool[] floor, out bool[] _, out List<Vector3Int> doors, out string error))
                return error.Replace($"Template '{t.name}' has", "Has");
            return $"{w} × {h} cells · {(doors.Count == 1 ? "1 door" : doors.Count + " doors")}";
        }
    }
}
#endif
