using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The ways on a floor that are as wide as somebody needs: where somebody that broad can walk (see <see cref="FreeWays"/>
    /// for how broad). Kept as a grid of points, some to a cell, each free while no wall and nothing solid is nearer to it
    /// than half that width. Furniture, chests and boulders may take what room they like as long as everywhere somebody that
    /// broad could get to - every doorway, stair and part of a cave - stays joined; only a corner may be lost. Everything is
    /// in cell units.
    /// </summary>
    internal sealed class WideWays
    {
        /// <summary>The ground something takes: a rectangle turned round its pivot (cell units).</summary>
        public readonly struct Ground
        {
            private readonly Vector2 pivot, min, max;
            private readonly float sin, cos;

            public Ground(Vector2 pivot, float yaw, Vector2 min, Vector2 max)
            {
                this.pivot = pivot;
                this.min = min;
                this.max = max;
                sin = Mathf.Sin(yaw * Mathf.Deg2Rad);
                cos = Mathf.Cos(yaw * Mathf.Deg2Rad);
            }

            public Ground(float x0, float x1, float y0, float y1) : this(Vector2.zero, 0f, new Vector2(x0, y0), new Vector2(x1, y1))
            {
            }

            /// <summary>How far a point is from it (squared).</summary>
            public float Nearness(float px, float py)
            {
                float vx = px - pivot.x, vy = py - pivot.y;
                float x = vx * cos - vy * sin, y = vy * cos + vx * sin;
                float dx = x < min.x ? min.x - x : x > max.x ? x - max.x : 0f, dy = y < min.y ? min.y - y : y > max.y ? y - max.y : 0f;
                return dx * dx + dy * dy;
            }

            public Rect Around(float margin)
            {
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                for (int k = 0; k < 4; k++)
                {
                    float x = (k & 1) == 0 ? min.x : max.x, y = (k & 2) == 0 ? min.y : max.y;
                    float px = pivot.x + x * cos + y * sin, py = pivot.y + y * cos - x * sin;
                    x0 = Mathf.Min(x0, px);
                    x1 = Mathf.Max(x1, px);
                    y0 = Mathf.Min(y0, py);
                    y1 = Mathf.Max(y1, py);
                }
                return Rect.MinMaxRect(x0 - margin, y0 - margin, x1 + margin, y1 + margin);
            }
        }

        /// <summary>Somewhere people must be able to get near to.</summary>
        private struct Place
        {
            public Vector2 At;
            /// <summary>How near (cells).</summary>
            public float Within;
            /// <summary>The free point nearest to it.</summary>
            public int Point;
        }

        /// <summary>The largest corner that may be lost behind something (cells: nobody that broad needs to get there).</summary>
        private const float Corner = 2.7f;
        /// <summary>How far round (cells looked at) another way may go to count as one.</summary>
        private const int Farthest = 1300;

        private readonly TileGrid g;
        /// <summary>Points to a cell, each way.</summary>
        private readonly int per;
        private readonly int w, h;
        private readonly float radius;
        private readonly bool[] open, gateway;
        private readonly List<Place> places = new List<Place>();

        // Working memory of Keeps: which visit marked a point, and for which beginning.
        private readonly int[] visit, owner;
        private int stamp;
        private readonly List<int> hit = new List<int>();
        private readonly List<int> roots = new List<int>(), sizes = new List<int>();
        private readonly List<bool> needed = new List<bool>();
        private readonly List<Queue<int>> fronts = new List<Queue<int>>();
        // Of Nearest: the free points round a place with how far each is, the corners among them, and the one being looked at.
        private readonly List<(float away, int point)> near = new List<(float away, int point)>();
        private readonly HashSet<int> lost = new HashSet<int>();
        private readonly List<int> corner = new List<int>();

        /// <param name="radius">Half the width that stays free (cells).</param>
        /// <param name="per">Points to a cell, each way.</param>
        public WideWays(TileGrid grid, float radius, int per = 3)
        {
            g = grid;
            this.radius = radius;
            this.per = per;
            w = g.Width * per + 1;
            h = g.Height * per + 1;
            open = new bool[w * h];
            gateway = new bool[w * h];
            visit = new int[w * h];
            owner = new int[w * h];
            for (int i = 0; i < g.Count; i++)
                if (g.IsWalkable(i))
                    Open(i);
        }

        private void Open(int cell)
        {
            int x = g.X(cell), y = g.Y(cell);
            for (int j = 0; j <= per; j++)
                for (int i = 0; i <= per; i++)
                {
                    int k = x * per + i + (y * per + j) * w;
                    if (!open[k])
                        open[k] = HasRoom(x + i / (float)per, y + j / (float)per);
                }
            // Where one goes from one place to another: what must stay joined.
            for (int d = 0; d < 4; d++)
            {
                int nb = g.Neighbor(cell, d);
                if (nb < 0 || !g.IsWalkable(nb) || g.Area[nb] == g.Area[cell])
                    continue;
                for (int i = 0; i <= per; i++)
                    gateway[d == 0 ? x * per + i + (y + 1) * per * w : d == 2 ? x * per + i + y * per * w : d == 1 ? (x + 1) * per + (y * per + i) * w : x * per + (y * per + i) * w] = true;
            }
            if (g.Has(cell, CellFlags.Landing))
                for (int j = 0; j <= per; j++)
                    for (int i = 0; i <= per; i++)
                        gateway[x * per + i + (y * per + j) * w] = true;
        }

        /// <summary>No wall and no drop nearer than half the width.</summary>
        private bool HasRoom(float x, float y)
        {
            float r = radius - 0.01f;
            for (int cy = Mathf.FloorToInt(y - r); cy <= Mathf.FloorToInt(y + r); cy++)
                for (int cx = Mathf.FloorToInt(x - r); cx <= Mathf.FloorToInt(x + r); cx++)
                {
                    if (g.InBounds(cx, cy) && g.IsWalkable(g.Index(cx, cy)))
                        continue;
                    float dx = Mathf.Max(0f, Mathf.Max(cx - x, x - cx - 1f)), dy = Mathf.Max(0f, Mathf.Max(cy - y, y - cy - 1f));
                    if (dx * dx + dy * dy < r * r)
                        return false;
                }
            return true;
        }

        /// <summary>
        /// A place somebody that broad must be able to get as near to as <paramref name="within"/> (cells), if they can now: a
        /// portal, where a moving platform stops, a boss's middle of the room, an ore seam. False when they can't.
        /// </summary>
        public bool MustReach(Vector2 at, float within = 1.2f)
        {
            int point = Nearest(at, within, false);
            if (point < 0)
                return false;
            gateway[point] = true;
            places.Add(new Place { At = at, Within = within, Point = point });
            return true;
        }

        /// <summary>
        /// Could somebody get as near to a place as <paramref name="within"/> (cells), coming by the ways - also with
        /// something solid standing there, if there is any?
        /// </summary>
        public bool Reaches(Vector2 at, float within, in Ground? what = null)
        {
            if (what == null)
                return Nearest(at, within, false) >= 0;
            Near(what.Value);
            stamp++;
            foreach (int k in hit)
                visit[k] = stamp;
            return Nearest(at, within, true) >= 0;
        }

        /// <summary>
        /// The point nearest to a place where somebody can stand and get to, -1 for none (<paramref name="left"/>: without those
        /// marked with the present <see cref="stamp"/>, which something would take).
        /// </summary>
        private int Nearest(Vector2 at, float within, bool left)
        {
            int far = Mathf.CeilToInt(within * per);
            int x = Mathf.RoundToInt(at.x * per), y = Mathf.RoundToInt(at.y * per);
            near.Clear();
            for (int j = Mathf.Max(0, y - far); j <= Mathf.Min(h - 1, y + far); j++)
                for (int i = Mathf.Max(0, x - far); i <= Mathf.Min(w - 1, x + far); i++)
                {
                    int k = i + j * w;
                    float dx = i / (float)per - at.x, dy = j / (float)per - at.y, away = dx * dx + dy * dy;
                    if (open[k] && away < within * within && !(left && visit[k] == stamp))
                        near.Add((away, k));
                }
            near.Sort();
            lost.Clear();
            foreach ((float _, int k) in near)
                if (!lost.Contains(k) && LeadsOn(k, left))
                    return k;
            return -1;
        }

        /// <summary>Is a point part of the ways, not only of a corner that is lost behind something (then all of that is <see cref="lost"/>)?</summary>
        private bool LeadsOn(int point, bool left)
        {
            corner.Clear();
            corner.Add(point);
            for (int i = 0; i < corner.Count; i++)
            {
                if (gateway[corner[i]] || corner.Count > Corner * per * per)
                    return true;
                for (int d = 0; d < 4; d++)
                {
                    int n = Step(corner[i], d);
                    if (n >= 0 && open[n] && !(left && visit[n] == stamp) && !corner.Contains(n))
                        corner.Add(n);
                }
            }
            lost.UnionWith(corner);
            return false;
        }

        /// <summary>Remembers that something solid stands there.</summary>
        public void Stand(in Ground what)
        {
            Near(what);
            foreach (int k in hit)
                open[k] = false;
            for (int i = hit.Count > 0 ? places.Count - 1 : -1; i >= 0; i--)
            {
                Place place = places[i];
                if (open[place.Point])
                    continue;
                place.Point = Nearest(place.At, place.Within, false);
                if (place.Point < 0)
                {
                    places.RemoveAt(i);   // (something took it that had to stand there)
                    continue;
                }
                gateway[place.Point] = true;
                places[i] = place;
            }
        }

        private void Near(in Ground what)
        {
            hit.Clear();
            Rect around = what.Around(radius);
            int x0 = Mathf.Max(0, Mathf.CeilToInt(around.xMin * per)), x1 = Mathf.Min(w - 1, Mathf.FloorToInt(around.xMax * per));
            int y0 = Mathf.Max(0, Mathf.CeilToInt(around.yMin * per)), y1 = Mathf.Min(h - 1, Mathf.FloorToInt(around.yMax * per));
            float r = (radius - 0.01f) * (radius - 0.01f);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    if (open[x + y * w] && what.Nearness(x / (float)per, y / (float)per) < r)
                        hit.Add(x + y * w);
        }

        /// <summary>
        /// Would all that is joined by wide ways now still be joined with this standing there (but for a corner), and could
        /// somebody still stand near every place that must be reached?
        /// </summary>
        public bool Keeps(in Ground what)
        {
            Near(what);
            if (hit.Count == 0)
                return true;
            stamp++;
            bool strict = false;
            foreach (int k in hit)
            {
                visit[k] = stamp;
                owner[k] = -1;
                strict |= gateway[k];
            }
            foreach (Place place in places)
                if (visit[place.Point] == stamp && Nearest(place.At, place.Within, true) < 0)
                    return false;

            // From every free point right beside it at once, until they have all met - or one of them can't get any farther.
            int groups = 0;
            foreach (int k in hit)
                for (int d = 0; d < 4; d++)
                {
                    int n = Step(k, d);
                    if (n < 0 || visit[n] == stamp || !open[n])
                        continue;
                    Begin(groups++, n);
                }
            if (groups < 2)
                return groups > 0 || !strict;
            int distinct = groups, looked = 0;
            while (true)
            {
                for (int i = 0; i < groups; i++)
                {
                    Queue<int> front = fronts[i];
                    if (front.Count == 0)
                        continue;
                    int k = front.Dequeue();
                    for (int d = 0; d < 4; d++)
                    {
                        int n = Step(k, d);
                        if (n < 0 || !open[n])
                            continue;
                        if (visit[n] != stamp)
                        {
                            visit[n] = stamp;
                            owner[n] = i;
                            front.Enqueue(n);
                            int root = Root(i);
                            sizes[root]++;
                            needed[root] = needed[root] || gateway[n];
                            looked++;
                        }
                        else if (owner[n] >= 0)
                        {
                            int a = Root(i), b = Root(owner[n]);
                            if (a == b)
                                continue;
                            roots[b] = a;
                            sizes[a] += sizes[b];
                            needed[a] = needed[a] || needed[b];
                            distinct--;
                        }
                    }
                }
                if (distinct == 1)
                    return true;
                // Which of them are at an end?
                int known = 0, going = 0, ended = 0;
                for (int i = 0; i < groups; i++)
                {
                    if (Root(i) != i || sizes[i] == 0)
                        continue;
                    bool matters = strict || needed[i] || sizes[i] > Corner * per * per, ends = true;
                    for (int j = 0; j < groups && ends; j++)
                        ends = fronts[j].Count == 0 || Root(j) != i;
                    if (ends && !matters)
                    {
                        sizes[i] = 0;   // only a corner
                        distinct--;
                        continue;
                    }
                    known += matters ? 1 : 0;
                    ended += ends ? 1 : 0;
                    going += ends ? 0 : 1;
                }
                if (distinct <= 1)
                    return true;
                if ((ended > 0 && known > 1) || going == 0 || looked > Farthest * per * per)
                    return false;
            }
        }

        private void Begin(int group, int at)
        {
            if (group == fronts.Count)
            {
                fronts.Add(new Queue<int>());
                roots.Add(0);
                sizes.Add(0);
                needed.Add(false);
            }
            fronts[group].Clear();
            fronts[group].Enqueue(at);
            roots[group] = group;
            sizes[group] = 1;
            needed[group] = gateway[at];
            visit[at] = stamp;
            owner[at] = group;
        }

        private int Root(int i)
        {
            while (roots[i] != i)
                i = roots[i] = roots[roots[i]];
            return i;
        }

        private int Step(int k, int d)
        {
            int x = k % w, y = k / w;
            switch (d)
            {
                case 0: return y + 1 < h ? k + w : -1;
                case 1: return x + 1 < w ? k + 1 : -1;
                case 2: return y > 0 ? k - w : -1;
                default: return x > 0 ? k - 1 : -1;
            }
        }
    }
}
