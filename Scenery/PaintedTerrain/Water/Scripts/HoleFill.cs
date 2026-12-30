using System;
using System.Collections.Generic;

/// <summary>
/// Pours water into a hole in the ground: finds how high the water can stand (<see cref="FindLevels"/>) and everything
/// that lies under it (<see cref="Fill"/>). It only needs a function that gives the ground's height, so it works on Unity
/// terrains, on meshes and in tests.
/// </summary>
public static class HoleFill
{
    /// <summary>World height of the ground at a world x, z; NaN where there is no ground.</summary>
    public delegate float Ground(float x, float z);

    /// <summary>The largest grid, in points along one side.</summary>
    public const int MaxGrid = 1025;
    /// <summary>About how many grid points a body of water gets at normal detail.</summary>
    private const float Points = 40000f;
    private const float FinestCell = 0.25f, CoarsestCell = 16f;
    /// <summary>A dip less deep than this is no hole (m).</summary>
    private const float Shallowest = 0.1f;

    /// <summary>How high the water can stand in a hole (world heights).</summary>
    public struct Levels
    {
        /// <summary>The deepest point of the hole.</summary>
        public float BottomX, Bottom, BottomZ;
        /// <summary>The lowest place of its rim: higher water spreads over the land around the hole.</summary>
        public float Rim;
        /// <summary>From here the water runs off the end of the ground.</summary>
        public float Highest;
        /// <summary>A good level: a little under the rim, so the hole keeps a bank.</summary>
        public float Suggested;
    }

    // ------------------------------------------------------------------------------------------------ levels

    /// <summary>
    /// Finds the hole around a point and how high water can stand in it. False when there is none: the point is not in a
    /// depression, or not on the ground.
    /// </summary>
    public static bool FindLevels(Ground ground, float x, float z, out Levels levels)
    {
        levels = default;
        Rim best = default;
        Flood widest = null;
        // Looks in a window around the point, then in wider and coarser ones, until it has seen the end of the ground.
        for (float cell = 0.5f; cell <= CoarsestCell; cell *= 2f)
        {
            Flood flood = Flood.From(ground, x, z, cell, 401);
            if (flood == null)
                continue;
            Rim rim = flood.FindRim();
            if (rim.Score > best.Score * 1.25f)
                best = rim;
            widest = flood;
            if (!flood.HitWindow)
                break;
        }
        if (widest == null)
            return false;
        if (best.Score <= 0f) // it never spreads suddenly: full when it runs off the end of the ground
            best = widest.WholeRim();
        if (best.Score <= 0f || best.Level - best.Bottom < Shallowest)
            return false;

        levels.Bottom = best.Bottom;
        levels.BottomX = best.BottomX;
        levels.BottomZ = best.BottomZ;
        levels.Rim = best.Level;
        levels.Highest = Math.Max(best.Level, widest.Highest);
        float depth = best.Level - best.Bottom;
        float level = best.Level - Math.Min(0.6f, Math.Max(Math.Min(0.1f, depth * 0.3f), depth * 0.12f));

        // A gap in the rim can be narrower than the points looked at so far: pour it once at full detail, and go lower while it leaks.
        float fine = Math.Max(FinestCell, Math.Min(CoarsestCell, (float)Math.Sqrt(best.Area / Points)));
        int limit = (int)(best.Area * 1.7f / (fine * fine)) + 200;
        if (Leaks(level))
        {
            float holds = best.Bottom, leaks = level;
            for (int i = 0; i < 10; i++)
            {
                float middle = (holds + leaks) * 0.5f;
                if (Leaks(middle))
                    leaks = middle;
                else
                    holds = middle;
            }
            levels.Rim = holds;
            level = holds - Math.Min(0.3f, (holds - best.Bottom) * 0.1f);
        }
        levels.Suggested = level;
        return true;

        bool Leaks(float l)
        {
            Pool pool = Pour(ground, best.BottomX, best.BottomZ, l, fine, limit);
            return pool != null && (pool.HitWindow || pool.HitEnd || pool.Wet.Count > limit);
        }
    }

    private struct Rim
    {
        public float Level, Bottom, BottomX, BottomZ, Area, Score;
    }

    /// <summary>
    /// Water rising from the lowest point near a place, always over the lowest ground next: remembers at which level each
    /// further point of the ground gets wet.
    /// </summary>
    private sealed class Flood
    {
        private readonly Ground ground;
        private readonly int size;
        private readonly float cell, x0, z0;
        private readonly float[] height;
        private readonly byte[] state; // 0 = not looked at, 1 = height known, 2 = in the flood
        private readonly List<float> levels = new List<float>(4096);  // when the 1st, 2nd, 3rd... point gets wet
        private readonly List<int> lowest = new List<int>(4096);      // the deepest point up to then

        /// <summary>It ran to the edge of the window it looks at (not to the end of the ground).</summary>
        public bool HitWindow { get; private set; }
        /// <summary>The level at which it ran to that edge or to the end of the ground.</summary>
        public float Highest { get; private set; }
        private float asked; // height of the ground at the place that was asked about

        private Flood(Ground ground, float x, float z, float cell, int size)
        {
            this.ground = ground;
            this.size = size;
            this.cell = cell;
            x0 = x - size / 2 * cell;
            z0 = z - size / 2 * cell;
            height = new float[size * size];
            state = new byte[size * size];
        }

        /// <summary>Null when the ground there does not hold water.</summary>
        public static Flood From(Ground ground, float x, float z, float cell, int size)
        {
            var flood = new Flood(ground, x, z, cell, size);
            int middle = size / 2 * size + size / 2, start = flood.Downhill(middle);
            if (start < 0)
                return null;
            flood.asked = flood.Height(middle);
            return flood.Rise(start) ? flood : null;
        }

        private float Height(int i)
        {
            if (state[i] == 0)
            {
                height[i] = ground(x0 + i % size * cell, z0 + i / size * cell);
                state[i] = 1;
            }
            return height[i];
        }

        private bool OnEdge(int i)
        {
            int px = i % size, pz = i / size;
            return px == 0 || pz == 0 || px == size - 1 || pz == size - 1;
        }

        private int Downhill(int i)
        {
            if (float.IsNaN(Height(i)))
                return -1;
            while (true)
            {
                if (OnEdge(i))
                    return -1; // it only goes down and out
                int best = i;
                for (int oz = -1; oz <= 1; oz++)
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int q = i + oz * size + ox;
                        float h = Height(q);
                        if (float.IsNaN(h))
                            return -1;
                        if (h < Height(best))
                            best = q;
                    }
                if (best == i)
                    return i;
                i = best;
            }
        }

        private bool Rise(int start)
        {
            var next = new MinHeap(1024);
            next.Push(Height(start), start);
            state[start] = 2;
            Highest = float.NaN;
            float level = Height(start), stop = float.PositiveInfinity;
            int low = start;
            while (next.Count > 0)
            {
                next.Pop(out float h, out int at);
                if (h > stop)
                    break;
                level = Math.Max(level, h);
                if (h < height[low])
                    low = at;
                levels.Add(level);
                lowest.Add(low);
                bool edge = OnEdge(at), end = false;
                for (int n = 0; n < 4 && !edge; n++)
                {
                    int q = n == 0 ? at - 1 : n == 1 ? at + 1 : n == 2 ? at - size : at + size;
                    if (state[q] == 2)
                        continue;
                    float hq = Height(q);
                    if (float.IsNaN(hq))
                    {
                        end = true;
                        continue;
                    }
                    state[q] = 2;
                    next.Push(hq, q);
                }
                if ((edge || end) && float.IsNaN(Highest))
                {
                    // From here the water runs away. Goes on a little, to see how much land it covers on its way.
                    HitWindow = edge;
                    Highest = level;
                    stop = level + Spare(level - height[low]);
                }
            }
            if (float.IsNaN(Highest))
                Highest = level;
            return Highest - height[low] >= Shallowest;
        }

        /// <summary>How much higher "a little more water" is, in a hole of this depth.</summary>
        private static float Spare(float depth) => Math.Max(0.15f, depth * 0.1f);

        private int CountUpTo(float level)
        {
            int lo = 0, hi = levels.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (levels[mid] <= level)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            return lo;
        }

        private Rim At(int count, float level)
        {
            int low = lowest[Math.Max(0, Math.Min(lowest.Count, count) - 1)];
            return new Rim
            {
                Level = level,
                Bottom = height[low],
                BottomX = x0 + low % size * cell,
                BottomZ = z0 + low / size * cell,
                Area = count * cell * cell,
            };
        }

        /// <summary>The level where the flood ran off the ground. Score 0 = the place that was asked about lies higher.</summary>
        public Rim WholeRim()
        {
            Rim rim = At(CountUpTo(Highest - 0.02f), Highest);
            rim.Score = Holds(Highest) ? 1f : 0f;
            return rim;
        }

        /// <summary>Is the place that was asked about in the hole when its rim is at this level (or on the rim)?</summary>
        private bool Holds(float rim) => asked < rim + 0.5f;

        /// <summary>
        /// The rim: where a little more water would suddenly cover several times more land. The deeper the hole, the steeper its
        /// sides and the larger the land around it, the better it scores: a dug hole beats the small dips in its bed as well
        /// as the wide valley it lies in. Score 0 = there is no such place.
        /// </summary>
        public Rim FindRim()
        {
            Rim best = default;
            float step;
            for (float level = levels[0]; level < Highest; level += step)
            {
                int now = CountUpTo(level);
                float depth = level - height[lowest[now - 1]];
                step = Math.Max(0.04f, depth * 0.02f);
                if (now < 12 || depth < 0.25f)
                    continue;
                float more = Spare(depth);
                int then = CountUpTo(level + more);
                float spread = then / (float)now;
                bool runsOff = level + more >= Highest; // what it would cover past the end cannot be seen
                if (spread < (runsOff ? 1.8f : 3f))
                    continue;
                spread = Math.Min(50f, runsOff ? spread * 5f : spread);
                float wide = (float)Math.Sqrt(now / Math.PI) * cell;
                float narrow = (float)Math.Sqrt(CountUpTo(level - depth * 0.8f) / Math.PI) * cell;
                float steep = Math.Max(0.05f, Math.Min(0.6f, 0.8f * depth / Math.Max(cell, wide - narrow)));
                float score = (float)(Math.Log(spread) * Math.Pow(depth, 0.35) * Math.Sqrt(steep / (1f + wide * 0.01f)));
                float rim = levels[Math.Min(levels.Count - 1, now + now / 4)];
                if (score > best.Score && Holds(rim))
                {
                    best = At(now, rim);
                    best.Score = score;
                }
            }
            return best;
        }
    }

    // ------------------------------------------------------------------------------------------------ filling

    /// <summary>
    /// Everything connected to the point that lies lower than <paramref name="level"/>. Null when nothing does. Positions
    /// in the result are measured from (x, z). <paramref name="reachesEnd"/>: the water got to the end of the ground, or
    /// further than the largest grid: it probably ran over the rim.
    /// </summary>
    /// <param name="detail">1 = normal; 2 = grid points twice as close, 0.5 = half as close.</param>
    public static WaterShape Fill(Ground ground, float x, float z, float level, float detail, out bool reachesEnd)
    {
        reachesEnd = false;
        // How big is it? Looked at coarser and coarser until it fits.
        Pool pool = null;
        for (float cell = 1f; cell <= CoarsestCell; cell *= 2f)
        {
            Pool wider = Pour(ground, x, z, level, cell, int.MaxValue);
            if (wider == null)
                break;
            pool = wider;
            if (!pool.HitWindow)
                break;
        }
        if (pool == null)
        {
            // Nothing at this spacing: it may be a puddle.
            pool = Pour(ground, x, z, level, FinestCell, int.MaxValue);
            if (pool == null)
                return null;
        }
        float widest = Math.Max(pool.MaxX - pool.MinX, pool.MaxZ - pool.MinZ) * pool.Cell;
        float area = pool.Wet.Count * pool.Cell * pool.Cell;
        float want = (float)Math.Sqrt(area / Points) / Math.Max(0.25f, Math.Min(4f, detail));
        want = Math.Max(want, (widest + 6f * pool.Cell) / (MaxGrid - 16));
        want = Math.Max(FinestCell, Math.Min(CoarsestCell, want));
        if (Math.Abs(want - pool.Cell) > 1e-4f)
            pool = Pour(ground, x, z, level, want, int.MaxValue) ?? pool;
        reachesEnd = pool.HitWindow || pool.HitEnd;
        pool.AddBank(Math.Min(6, Math.Max(1, (int)Math.Ceiling(1f / pool.Cell))));

        // The grid around it, one more point wide.
        int left = Math.Max(0, pool.MinX - 1), right = Math.Min(MaxGrid - 1, pool.MaxX + 1);
        int near = Math.Max(0, pool.MinZ - 1), far = Math.Min(MaxGrid - 1, pool.MaxZ + 1);
        int w = right - left + 1, l = far - near + 1;
        var depth = new short[w * l];
        for (int i = 0; i < depth.Length; i++)
        {
            int at = (near + i / w) * MaxGrid + left + i % w;
            float d = (level - pool.HeightAt(at)) * 100f; // centimetres
            switch (pool.State[at])
            {
                case Pool.IsWet:
                    d = Math.Max(1f, d);
                    break;
                case Pool.IsBank:
                    d = Math.Max(1f - WaterShape.Bank, Math.Min(0f, d));
                    break;
                default: // higher ground; or no ground, or another hole that this water does not reach
                    d = d <= 0f ? Math.Min(-WaterShape.Bank, d) : -500f;
                    break;
            }
            depth[i] = (short)Math.Max(-32000f, Math.Min(32000f, (float)Math.Round(d)));
        }
        int middle = MaxGrid / 2;
        return new WaterShape(w, l, pool.Cell, (left - middle) * pool.Cell, (near - middle) * pool.Cell, depth);
    }

    /// <summary>The points under water, on a grid of <see cref="MaxGrid"/> points a side with the starting point in the middle.</summary>
    private sealed class Pool
    {
        public const byte IsKnown = 1, IsWet = 2, IsBank = 3, IsSearched = 4;
        public readonly float Cell;
        public readonly byte[] State = new byte[MaxGrid * MaxGrid];
        public readonly List<int> Wet = new List<int>(4096);
        public int MinX = MaxGrid, MaxX = -1, MinZ = MaxGrid, MaxZ = -1;
        public bool HitWindow, HitEnd;
        private readonly float[] height = new float[MaxGrid * MaxGrid];
        private readonly Ground ground;
        private readonly float x0, z0, level;

        public Pool(Ground ground, float x, float z, float level, float cell)
        {
            this.ground = ground;
            this.level = level;
            Cell = cell;
            x0 = x - MaxGrid / 2 * cell;
            z0 = z - MaxGrid / 2 * cell;
        }

        public float HeightAt(int i)
        {
            if (State[i] == 0)
            {
                height[i] = ground(x0 + i % MaxGrid * Cell, z0 + i / MaxGrid * Cell);
                State[i] = IsKnown;
            }
            return height[i];
        }

        public static bool OnEdge(int i)
        {
            int px = i % MaxGrid, pz = i / MaxGrid;
            return px == 0 || pz == 0 || px == MaxGrid - 1 || pz == MaxGrid - 1;
        }

        private void Include(int i)
        {
            int px = i % MaxGrid, pz = i / MaxGrid;
            MinX = Math.Min(MinX, px);
            MaxX = Math.Max(MaxX, px);
            MinZ = Math.Min(MinZ, pz);
            MaxZ = Math.Max(MaxZ, pz);
        }

        /// <summary>A place under water near the middle: down the slope from there, over bumps up to half a metre. -1 = none.</summary>
        public int FindStart()
        {
            int start = MaxGrid / 2 * MaxGrid + MaxGrid / 2, found = -1;
            if (float.IsNaN(HeightAt(start)))
                return -1;
            float most = HeightAt(start) + 0.5f;
            var next = new MinHeap(256);
            var searched = new List<int> { start };
            next.Push(HeightAt(start), start);
            State[start] = IsSearched;
            while (next.Count > 0 && searched.Count < 12000)
            {
                next.Pop(out float h, out int at);
                if (h < level)
                {
                    found = at;
                    break;
                }
                if (h > most || OnEdge(at))
                    break;
                for (int oz = -1; oz <= 1; oz++)
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int q = at + oz * MaxGrid + ox;
                        if (State[q] == IsSearched)
                            continue;
                        float hq = HeightAt(q);
                        State[q] = IsSearched;
                        searched.Add(q);
                        if (!float.IsNaN(hq))
                            next.Push(hq, q);
                    }
            }
            foreach (int i in searched)
                State[i] = IsKnown;
            return found;
        }

        public void Spread(int start, int limit)
        {
            Wet.Add(start);
            State[start] = IsWet;
            for (int k = 0; k < Wet.Count && Wet.Count <= limit; k++)
            {
                int at = Wet[k];
                Include(at);
                if (OnEdge(at))
                {
                    HitWindow = true;
                    continue;
                }
                for (int n = 0; n < 4; n++)
                {
                    int q = n == 0 ? at - 1 : n == 1 ? at + 1 : n == 2 ? at - MaxGrid : at + MaxGrid;
                    if (State[q] == IsWet)
                        continue;
                    float h = HeightAt(q);
                    if (float.IsNaN(h))
                        HitEnd = true;
                    else if (h < level)
                    {
                        State[q] = IsWet;
                        Wet.Add(q);
                    }
                }
            }
        }

        /// <summary>Adds the points next to the water whose ground is only a hand higher: the surface goes on under the bank there.</summary>
        public void AddBank(int rings)
        {
            List<int> from = Wet;
            for (int r = 0; r < rings; r++)
            {
                var next = new List<int>();
                foreach (int at in from)
                {
                    if (OnEdge(at))
                        continue;
                    for (int oz = -1; oz <= 1; oz++)
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            int q = at + oz * MaxGrid + ox;
                            float h = HeightAt(q);
                            if (State[q] != IsKnown || !(h >= level) || h >= level + WaterShape.Bank * 0.01f)
                                continue;
                            State[q] = IsBank;
                            Include(q);
                            next.Add(q);
                        }
                }
                from = next;
            }
        }
    }

    private static Pool Pour(Ground ground, float x, float z, float level, float cell, int limit)
    {
        var pool = new Pool(ground, x, z, level, cell);
        int start = pool.FindStart();
        if (start < 0)
            return null;
        pool.Spread(start, limit);
        return pool;
    }

    /// <summary>A small binary heap: the lowest first.</summary>
    private sealed class MinHeap
    {
        private float[] keys;
        private int[] values;
        public int Count { get; private set; }

        public MinHeap(int capacity)
        {
            keys = new float[capacity];
            values = new int[capacity];
        }

        public void Push(float key, int value)
        {
            if (Count == keys.Length)
            {
                Array.Resize(ref keys, Count * 2);
                Array.Resize(ref values, Count * 2);
            }
            int i = Count++;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (keys[p] <= key)
                    break;
                keys[i] = keys[p];
                values[i] = values[p];
                i = p;
            }
            keys[i] = key;
            values[i] = value;
        }

        public void Pop(out float key, out int value)
        {
            key = keys[0];
            value = values[0];
            float k = keys[--Count];
            int v = values[Count], i = 0;
            while (true)
            {
                int c = i * 2 + 1;
                if (c >= Count)
                    break;
                if (c + 1 < Count && keys[c + 1] < keys[c])
                    c++;
                if (k <= keys[c])
                    break;
                keys[i] = keys[c];
                values[i] = values[c];
                i = c;
            }
            keys[i] = k;
            values[i] = v;
        }
    }
}
