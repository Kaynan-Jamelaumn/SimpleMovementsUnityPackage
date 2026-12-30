using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Makes the water mesh of a chunk for looks of the custom water system (see <see cref="WaterLooks"/>). The surface is the one that
/// <see cref="MeshGenerator.GenerateWaterMesh"/> draws, with the same shoreline, and additionally
/// <list type="bullet">
/// <item>every square is cut into smaller ones, as many as the waves and the foam of its look need;</item>
/// <item>every point knows what the shader wants to know: depth, distance to the drawn shore, wave size, spacing and place in the
/// wave table, as the mesh of a <see cref="WaterBasin"/> does;</item>
/// <item>the waves are calm where different waters meet, because each has its own: otherwise there would be gaps between them;</item>
/// <item>and there one look goes over into the other: the one that is drawn later goes on for a few metres over the other one, and
/// covers less and less of it.</item>
/// </list>
/// All of it only depends on the world around a point, so the meshes of neighbouring chunks fit together. Runs on worker threads.
/// </summary>
internal static class WaterMeshBuilder
{
    /// <summary>Over so many cells the waves fade to nothing where another kind of water begins.</summary>
    internal const float CalmingLength = 6f;
    /// <summary>Over so many cells the look of one water goes over into that of another.</summary>
    internal const float BlendLength = 14f;

    // Where one look lies over another it is so much higher (metres), so that there is no doubt which of them is in front.
    private const float Above = 0.02f;
    // From this steepness (rise per metre) river water begins to turn white, and at this one it falls.
    private const float FallsFrom = 0.28f, FallsFully = 0.9f;

    // The surface goes on under the bank until the ground is this much higher than the water: it hides a gap when the water rises.
    private const float UnderTheBank = 0.5f;
    // The sea also rises and falls at the shore. Where the beach beside it is not this much higher (metres), its surface goes on under the next square too:
    // while the water is up, it would end on the beach in the steps of the mesh's squares otherwise.
    private const float WashedOver = 0.25f;

    /// <summary>Working memory of a thread.</summary>
    private sealed class Memory
    {
        public byte[] Look = new byte[0];
        public float[] Share = new float[0], Fall = new float[0], Cover = new float[0];
        public readonly List<Vector4> Shore = new List<Vector4>(); // pieces of the shoreline: from (x, y) to (z, w)
        public int[] Slots = new int[0];
        public float[] Nearest = new float[0];
        public float[] Heights = new float[0], Depths = new float[0], Calm = new float[0], Falling = new float[0], Covering = new float[0];
        public readonly List<Vector3> Vertices = new List<Vector3>();
        public readonly List<Vector2> Uvs = new List<Vector2>(), Flows = new List<Vector2>();
        public readonly List<Color> Colors = new List<Color>();
        public readonly List<Vector4> Basin = new List<Vector4>();
    }

    [ThreadStatic] private static Memory memory;

    /// <summary>The mesh data, or null when no water is drawn in this chunk.</summary>
    /// <param name="lattice">Water and ground at the corners of the terrain mesh's squares, around the chunk too if known.</param>
    /// <param name="offset">World cell of the chunk's corner.</param>
    internal static WaterMeshData Build(WaterLooks looks, WaterMapData map, WaterLattice lattice, float scale, Vector2 offset)
    {
        Memory m = memory ?? (memory = new Memory());
        int step = lattice.Step, squares = lattice.Squares, ring = lattice.Ring, side = lattice.Side - 1;
        byte[] look = Room(ref m.Look, side * side);
        FindLooks(looks, lattice, offset, look, side);

        // The looks of the chunk's own squares.
        var own = new byte[squares * squares];
        var count = new int[looks.All.Count];
        bool any = false;
        for (int y = 0; y < squares; y++)
            for (int x = 0; x < squares; x++)
            {
                byte number = look[(y + ring) * side + x + ring];
                own[y * squares + x] = number;
                if (number == 0)
                    continue;
                any = true;
                count[number - 1]++;
            }
        if (!any)
            return null;

        float[] share = Room(ref m.Share, lattice.Side * lattice.Side), fall = Room(ref m.Fall, lattice.Side * lattice.Side);
        bool allMove = !FindCalm(looks, lattice, look, side, share) & !FindFalls(lattice, fall, share);
        FindShore(lattice, look, side, m.Shore);

        m.Vertices.Clear();
        m.Uvs.Clear();
        m.Flows.Clear();
        m.Colors.Clear();
        m.Basin.Clear();
        var numbers = new List<int>();
        var triangles = new List<List<int>>();
        bool finer = false;
        for (int number = 0; number < count.Length; number++)
        {
            // How far it goes on over other looks. (It may come from the chunk next door.)
            float[] cover = FindCover(m, looks, number, lattice, look, side);
            if (count[number] == 0 && cover == null)
                continue;
            WaterLooks.Look l = looks.All[number];
            int parts = step % l.Spacing == 0 ? step / l.Spacing : 1;
            List<int> added = AddLook(m, looks, number, parts, look, map, lattice, share, fall, cover, scale, offset, count[number]);
            if (added.Count == 0)
                continue;
            finer |= parts > 1;
            numbers.Add(number);
            triangles.Add(added);
        }

        var data = new WaterMeshData(m.Vertices.ToArray(), m.Uvs.ToArray(), m.Colors.ToArray(), m.Flows.ToArray(), m.Basin.ToArray(), triangles.ToArray(), numbers.ToArray(), looks, finer);
        data.SetBounds(BoundsOf(lattice, scale));
        byte[] calm = null;
        bool[] cuts = null;
        if (!allMove)
        {
            cuts = new bool[squares * squares];
            for (int y = 0; y < squares; y++)
                Array.Copy(lattice.OtherWay, lattice.Index(0, y), cuts, y * squares, squares);
            calm = new byte[(squares + 1) * (squares + 1)];
            for (int y = 0; y <= squares; y++)
                for (int x = 0; x <= squares; x++)
                    calm[y * (squares + 1) + x] = (byte)Mathf.RoundToInt(share[lattice.Index(x, y)] * 255f);
        }
        data.Drawn = new DrawnWater(looks, step, squares, own, calm, cuts);
        return data;
    }

    // ------------------------------------------------------------------------------------------------ what is where

    // The look of every square, as its number + 1; 0 = no water. The same squares, and the same kinds of water, as in GenerateWaterMesh.
    private static void FindLooks(WaterLooks looks, WaterLattice lattice, Vector2 offset, byte[] look, int side)
    {
        float waterfallRise = 1.2f * lattice.Step;
        WaterBodyType[] types = lattice.Type;
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int a = y * lattice.Side + x, b = a + 1, c = a + lattice.Side, d = c + 1;
                WaterBodyType type = MeshGenerator.QuadWaterType(types[a], types[b], types[c], types[d]);
                int number = 0;
                if (type != WaterBodyType.None)
                {
                    float low = float.MaxValue, high = float.MinValue;
                    Consider(a);
                    Consider(b);
                    Consider(c);
                    Consider(d);
                    if (high - low > waterfallRise)
                        number = looks.NumberOf(WaterBodyType.Waterfall) + 1;
                    else if (looks.HasOwn && (type == WaterBodyType.Lake || type == WaterBodyType.Pond))
                        number = looks.NumberOf(type, BiomeOf(type, x, y)) + 1;
                    else
                        number = looks.NumberOf(type) + 1;

                    void Consider(int corner)
                    {
                        if (types[corner] == WaterBodyType.None)
                            return;
                        low = Mathf.Min(low, lattice.Water[corner]);
                        high = Mathf.Max(high, lattice.Water[corner]);
                    }
                }
                look[y * side + x] = (byte)number;
            }

        // The biome of the lake or pond that has a wet corner here.
        Biome BiomeOf(WaterBodyType type, int x, int y)
        {
            for (int corner = 0; corner < 4; corner++)
            {
                int cx = x + (corner & 1), cy = y + (corner >> 1);
                if (types[cy * lattice.Side + cx] != type)
                    continue;
                float worldX = offset.x + (cx - lattice.Ring) * lattice.Step, worldY = offset.y + (cy - lattice.Ring) * lattice.Step;
                foreach (LakeFeature lake in lattice.Lakes)
                    if (lake.Type == type && lake.TryGetLocal(worldX, worldY, out float rho, out _) && lake.IsInWaterZone(rho))
                        return lake.Biome;
            }
            return null;
        }
    }

    // Do two looks move differently? Then they are different waters, not the same one under two names.
    private static bool Differ(WaterLooks looks, int a, int b) => !ReferenceEquals(looks.All[a].Waves, looks.All[b].Waves);

    // How far one look goes on over another, in cells.
    private static float BlendOver(WaterLattice lattice) => Mathf.Max(BlendLength, 1.2f * lattice.Step);

    // How much of the waves there is at every corner: nothing where squares that move differently meet, and more and more away from there;
    // on the side of the look that is covered by the other one, only from where that ends. False when nothing meets.
    private static bool FindCalm(WaterLooks looks, WaterLattice lattice, byte[] look, int side, float[] share)
    {
        for (int i = lattice.Side * lattice.Side - 1; i >= 0; i--)
            share[i] = 1f;
        float over = BlendOver(lattice), calming = Mathf.Max(CalmingLength, lattice.Step);
        int reach = Mathf.CeilToInt((over + calming) / lattice.Step);
        bool any = false;
        for (int y = 0; y <= side; y++)
            for (int x = 0; x <= side; x++)
            {
                byte first = 0, last = 0;
                bool meet = false;
                for (int s = 0; s < 4; s++)
                {
                    byte number = LookAt(x - (s & 1), y - (s >> 1));
                    if (number == 0)
                        continue;
                    meet |= first > 0 && number != first && Differ(looks, number - 1, first - 1);
                    if (first == 0)
                        first = number;
                    if (number > last)
                        last = number;
                }
                if (!meet)
                    continue;
                any = true;
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        int cx = x + dx, cy = y + dy;
                        if (cx < 0 || cy < 0 || cx > side || cy > side)
                            continue;
                        byte lowest = 0;
                        for (int s = 0; s < 4; s++)
                        {
                            byte number = LookAt(cx - (s & 1), cy - (s >> 1));
                            if (number > 0 && (lowest == 0 || number < lowest))
                                lowest = number;
                        }
                        float away = Mathf.Sqrt(dx * dx + dy * dy) * lattice.Step - (lowest > 0 && lowest < last ? over : 0f);
                        if (away < calming)
                            share[cy * lattice.Side + cx] = Mathf.Min(share[cy * lattice.Side + cx], WaterGenerator.SmoothStep01(away / calming));
                    }
            }
        return any;

        byte LookAt(int sx, int sy) => sx < 0 || sy < 0 || sx >= side || sy >= side ? (byte)0 : look[sy * side + sx];
    }

    // How steep the water is at every corner: 0 = it flows, 1 = it falls. Falling water has no waves. False when nothing falls.
    private static bool FindFalls(WaterLattice lattice, float[] fall, float[] share)
    {
        int side = lattice.Side;
        bool any = false;
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int i = y * side + x;
                fall[i] = 0f;
                if (lattice.Type[i] != WaterBodyType.River)
                    continue;
                float steepest = 0f;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= side || ny >= side || lattice.Type[ny * side + nx] == WaterBodyType.None)
                            continue;
                        float rise = Mathf.Abs(lattice.Water[ny * side + nx] - lattice.Water[i]);
                        steepest = Mathf.Max(steepest, dx != 0 && dy != 0 ? rise * 0.70710678f : rise);
                    }
                steepest /= lattice.Step;
                if (steepest <= FallsFrom)
                    continue;
                any = true;
                fall[i] = WaterGenerator.SmoothStep01((steepest - FallsFrom) / (FallsFully - FallsFrom));
                share[i] *= 1f - fall[i];
            }
        return any;
    }

    // How much a look covers of those drawn before it, at every corner around its own squares: 1 beside them, 0 where it ends.
    // null when it meets none of them.
    private static float[] FindCover(Memory m, WaterLooks looks, int number, WaterLattice lattice, byte[] look, int side)
    {
        if (looks.All[number].Waves == null)
            return null;
        float[] cover = null;
        float over = BlendOver(lattice);
        int reach = Mathf.CeilToInt(over / lattice.Step);
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                if (look[y * side + x] != number + 1 || !IsBorder(x, y))
                    continue;
                if (cover == null)
                {
                    cover = Room(ref m.Cover, lattice.Side * lattice.Side);
                    Array.Clear(cover, 0, lattice.Side * lattice.Side);
                }
                for (int cy = Mathf.Max(0, y - reach); cy <= Mathf.Min(side, y + 1 + reach); cy++)
                    for (int cx = Mathf.Max(0, x - reach); cx <= Mathf.Min(side, x + 1 + reach); cx++)
                    {
                        int dx = cx < x ? x - cx : cx > x + 1 ? cx - x - 1 : 0, dy = cy < y ? y - cy : cy > y + 1 ? cy - y - 1 : 0;
                        float here = 1f - WaterGenerator.SmoothStep01(Mathf.Sqrt(dx * dx + dy * dy) * lattice.Step / over);
                        int i = cy * lattice.Side + cx;
                        if (here > cover[i])
                            cover[i] = here;
                    }
            }
        return cover;

        // Is a look next to this square that is drawn before this one, and moves differently?
        bool IsBorder(int x, int y)
        {
            for (int ny = Mathf.Max(0, y - 1); ny <= Mathf.Min(side - 1, y + 1); ny++)
                for (int nx = Mathf.Max(0, x - 1); nx <= Mathf.Min(side - 1, x + 1); nx++)
                    if (IsCovered(looks, number, look[ny * side + nx]))
                        return true;
            return false;
        }
    }

    // Does this look go on over a square of that one (number + 1; 0 = no water)?
    private static bool IsCovered(WaterLooks looks, int number, byte other) =>
        other > 0 && other - 1 < number && looks.All[other - 1].Waves != null && Differ(looks, number, other - 1);

    // The shoreline: where the water's surface cuts the ground, in every triangle of the drawn squares (cells from the chunk's corner).
    private static void FindShore(WaterLattice lattice, byte[] look, int side, List<Vector4> shore)
    {
        shore.Clear();
        float[] depth = lattice.Depth;
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                if (look[y * side + x] == 0)
                    continue;
                int a = y * lattice.Side + x, b = a + 1, c = a + lattice.Side, d = c + 1;
                float da = depth[a], db = depth[b], dc = depth[c], dd = depth[d];
                bool wet = da > 0f;
                if (wet == db > 0f && wet == dc > 0f && wet == dd > 0f)
                    continue;
                float x0 = (x - lattice.Ring) * lattice.Step, y0 = (y - lattice.Ring) * lattice.Step, x1 = x0 + lattice.Step, y1 = y0 + lattice.Step;
                if (lattice.OtherWay[a])
                {
                    Triangle(x0, y0, da, x0, y1, dc, x1, y1, dd);
                    Triangle(x0, y0, da, x1, y1, dd, x1, y0, db);
                    continue;
                }
                Triangle(x0, y0, da, x0, y1, dc, x1, y0, db);
                Triangle(x1, y0, db, x0, y1, dc, x1, y1, dd);
            }

        void Triangle(float ax, float ay, float da, float bx, float by, float db, float cx, float cy, float dc)
        {
            bool wa = da > 0f, wb = db > 0f, wc = dc > 0f;
            if (wa == wb && wa == wc)
                return;
            // The corner that is alone on its side of the shore: the line crosses the two edges at it.
            Vector2 one, two;
            if (wb == wc)
            {
                one = Cut(ax, ay, da, bx, by, db);
                two = Cut(ax, ay, da, cx, cy, dc);
            }
            else if (wa == wc)
            {
                one = Cut(bx, by, db, ax, ay, da);
                two = Cut(bx, by, db, cx, cy, dc);
            }
            else
            {
                one = Cut(cx, cy, dc, ax, ay, da);
                two = Cut(cx, cy, dc, bx, by, db);
            }
            shore.Add(new Vector4(one.x, one.y, two.x, two.y));
        }

        Vector2 Cut(float ax, float ay, float da, float bx, float by, float db)
        {
            float t = da / (da - db);
            return new Vector2(ax + (bx - ax) * t, ay + (by - ay) * t);
        }
    }

    // ------------------------------------------------------------------------------------------------ surface

    // The squares of one look, each cut into parts x parts smaller ones, and those it covers beside them. Points are only shared within a look.
    private static List<int> AddLook(Memory m, WaterLooks looks, int number, int parts, byte[] numbers, WaterMapData map, WaterLattice lattice, float[] share,
        float[] fall, float[] cover, float scale, Vector2 offset, int count)
    {
        WaterLooks.Look look = looks.All[number];
        int squares = lattice.Squares, ring = lattice.Ring, side = lattice.Side - 1, spacing = lattice.Step / parts, row = squares * parts + 1, corners = parts + 1;
        int[] slots = Room(ref m.Slots, row * row);
        Array.Clear(slots, 0, row * row);
        float[] heights = Room(ref m.Heights, corners * corners), depths = Room(ref m.Depths, corners * corners), calm = Room(ref m.Calm, corners * corners);
        float[] falling = Room(ref m.Falling, corners * corners), covering = Room(ref m.Covering, corners * corners);
        bool moves = look.Waves != null, falls = look.Type == WaterBodyType.River || look.Type == WaterBodyType.Waterfall;
        // The shader takes a point with a wave size of 0 for one of a mesh that knows nothing.
        float size = moves ? Mathf.Max(1e-4f, look.WaveSize) : 0f;
        float place = moves ? Mathf.Min(63f, spacing * scale) + 64f * look.Waves.Slot : 0f;
        const float uvScale = 1f / 20f;
        int firstVertex = m.Vertices.Count;
        var triangles = new List<int>(count * parts * parts * 6);

        for (int y = 0; y < squares; y++)
            for (int x = 0; x < squares; x++)
            {
                byte here = numbers[(y + ring) * side + x + ring];
                int a = lattice.Index(x, y), b = a + 1, c = a + lattice.Side, d = c + 1;
                float level = 0f;
                bool washed = here == 0 && moves && look.Type == WaterBodyType.Ocean && IsWashedOver(lattice, numbers, side, x + ring, y + ring, number, out level);
                if (washed)
                    here = (byte)(number + 1);
                bool over = here != number + 1, otherWay = lattice.OtherWay[a];
                if (over && (cover == null || !IsCovered(looks, number, here) || (cover[a] <= 0f && cover[b] <= 0f && cover[c] <= 0f && cover[d] <= 0f)))
                    continue;
                OnSquare(lattice.Water, heights);
                OnSquare(lattice.Depth, depths);
                if (washed)
                    for (int k = corners * corners - 1; k >= 0; k--)
                    {
                        // The sea's level, whatever water the corners further up the beach belong to.
                        depths[k] = level - (heights[k] - depths[k]);
                        heights[k] = level;
                    }
                OnSquare(share, calm);
                if (falls)
                    OnSquare(fall, falling);
                if (cover != null)
                    OnSquare(cover, covering);
                for (int j = 0; j < parts; j++)
                    for (int i = 0; i < parts; i++)
                    {
                        int k = j * corners + i;
                        if (parts > 1 && depths[k] < -UnderTheBank && depths[k + 1] < -UnderTheBank && depths[k + corners] < -UnderTheBank && depths[k + corners + 1] < -UnderTheBank)
                            continue; // deep in the bank
                        int topLeft = Point(i, j), topRight = Point(i + 1, j), bottomLeft = Point(i, j + 1), bottomRight = Point(i + 1, j + 1);
                        // Cut like the squares of the terrain, so the surface stays what it was.
                        triangles.Add(topLeft);
                        triangles.Add(bottomLeft);
                        triangles.Add(otherWay ? bottomRight : topRight);
                        triangles.Add(otherWay ? topLeft : topRight);
                        triangles.Add(otherWay ? bottomRight : bottomLeft);
                        triangles.Add(otherWay ? topRight : bottomRight);
                    }

                // Values of the square's corners at the points in it. Along an edge both squares there must get exactly the same.
                void OnSquare(float[] from, float[] into)
                {
                    float h00 = from[a], h10 = from[b], h01 = from[c], h11 = from[d];
                    for (int j = 0; j <= parts; j++)
                    {
                        float v = (float)j / parts;
                        for (int i = 0; i <= parts; i++)
                        {
                            float u = (float)i / parts;
                            into[j * corners + i] = i == 0 ? h00 + v * (h01 - h00) : i == parts ? h10 + v * (h11 - h10)
                                : j == 0 ? h00 + u * (h10 - h00) : j == parts ? h01 + u * (h11 - h01) : MeshGenerator.OnQuad(u, v, h00, h10, h01, h11, otherWay);
                        }
                    }
                }

                int Point(int i, int j)
                {
                    int slot = (y * parts + j) * row + x * parts + i;
                    if (slots[slot] > 0)
                        return slots[slot] - 1;
                    int k = j * corners + i, cellX = x * lattice.Step + i * spacing, cellY = y * lattice.Step + j * spacing;
                    float depth = depths[k], covers = over ? covering[k] : 1f;
                    // (Its own squares beside the other look are up there as well, and the next ones lead down to its usual height.)
                    float above = cover == null ? 0f : over ? Above : Above * Mathf.Clamp01(10f * covering[k] - 9f);
                    m.Vertices.Add(new Vector3(cellX * scale, heights[k] + above, cellY * scale));
                    m.Uvs.Add(new Vector2((offset.x + cellX) * uvScale, (offset.y + cellY) * uvScale));
                    // As in GenerateWaterMesh; and for the water system also how much the water falls (above the 1 of a river), how much is
                    // missing of this look (another one shows below it), and how much of its waves there is.
                    float type = !moves ? (int)map.Type[cellX, cellY] / 4f : falls ? 1f + 0.25f * falling[k] : (int)look.Type / 4f;
                    m.Colors.Add(new Color(Mathf.Clamp01(depth / 10f), type, moves ? 0.99f * (1f - covers) : 0f, moves ? calm[k] : 1f));
                    m.Flows.Add(Flow(cellX, cellY));
                    m.Basin.Add(moves ? new Vector4(Mathf.Max(0f, depth), depth > 0f ? 1f : -1f, size, place) : Vector4.zero);
                    slots[slot] = m.Vertices.Count;
                    return m.Vertices.Count - 1;
                }

                // The current: that of the cell, or between the square's corners where the map has none but water is drawn.
                Vector2 Flow(int cellX, int cellY)
                {
                    if (parts == 1 || map.IsWet(cellX, cellY))
                        return new Vector2(map.FlowX[cellX, cellY], map.FlowY[cellX, cellY]);
                    int x0 = x * lattice.Step, y0 = y * lattice.Step, x1 = x0 + lattice.Step, y1 = y0 + lattice.Step;
                    float u = (cellX - x0) / (float)lattice.Step, v = (cellY - y0) / (float)lattice.Step;
                    return new Vector2(MeshGenerator.OnQuad(u, v, map.FlowX[x0, y0], map.FlowX[x1, y0], map.FlowX[x0, y1], map.FlowX[x1, y1], otherWay),
                        MeshGenerator.OnQuad(u, v, map.FlowY[x0, y0], map.FlowY[x1, y0], map.FlowY[x0, y1], map.FlowY[x1, y1], otherWay));
                }
            }

        if (moves)
            MeasureShore(m, look.Reach, spacing, scale * look.ShoreScale, row, slots, firstVertex);
        return triangles;
    }

    // Is this a dry square of the beach right beside this look's own ones, so low that the water gets there when it rises? level: that of the water.
    private static bool IsWashedOver(WaterLattice lattice, byte[] numbers, int side, int x, int y, int number, out float level)
    {
        level = float.NaN;
        for (int ny = Mathf.Max(0, y - 1); ny <= Mathf.Min(side - 1, y + 1); ny++)
            for (int nx = Mathf.Max(0, x - 1); nx <= Mathf.Min(side - 1, x + 1); nx++)
                for (int corner = 0; corner < 4 && numbers[ny * side + nx] == number + 1; corner++)
                {
                    int i = (ny + (corner >> 1)) * lattice.Side + nx + (corner & 1);
                    if (lattice.Type[i] == WaterBodyType.Ocean)
                        level = lattice.Water[i];
                }
        if (float.IsNaN(level))
            return false;
        float lowest = float.MaxValue; // of the ground
        for (int corner = 0; corner < 4; corner++)
        {
            int i = (y + (corner >> 1)) * lattice.Side + x + (corner & 1);
            lowest = Mathf.Min(lowest, lattice.Water[i] - lattice.Depth[i]);
        }
        return lowest >= level && lowest < level + WashedOver;
    }

    // Distance of every point to the nearest piece of the shoreline (metres); below 0 on the land side of it. Further away than anybody
    // cares it stays the same: with a much higher number there, the distance would shoot up from one point to the next, and at the
    // edges of the triangles in between the graphics card would guess wrong ones (dots along a line in the water).
    private static void MeasureShore(Memory m, float reach, int spacing, float scale, int row, int[] slots, int firstVertex)
    {
        int points = m.Vertices.Count - firstVertex;
        float[] nearest = Room(ref m.Nearest, points);
        float far = reach * reach;
        for (int i = 0; i < points; i++)
            nearest[i] = far;
        foreach (Vector4 piece in m.Shore)
        {
            int x0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(piece.x, piece.z) - reach) / spacing)), x1 = Mathf.Min(row - 1, Mathf.FloorToInt((Mathf.Max(piece.x, piece.z) + reach) / spacing));
            int y0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(piece.y, piece.w) - reach) / spacing)), y1 = Mathf.Min(row - 1, Mathf.FloorToInt((Mathf.Max(piece.y, piece.w) + reach) / spacing));
            float alongX = piece.z - piece.x, alongY = piece.w - piece.y, length = alongX * alongX + alongY * alongY;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int slot = slots[y * row + x];
                    if (slot == 0)
                        continue;
                    float px = x * spacing - piece.x, py = y * spacing - piece.y;
                    float t = length > 1e-12f ? Mathf.Clamp01((px * alongX + py * alongY) / length) : 0f;
                    px -= alongX * t;
                    py -= alongY * t;
                    float d = px * px + py * py;
                    if (d < nearest[slot - 1 - firstVertex])
                        nearest[slot - 1 - firstVertex] = d;
                }
        }
        for (int i = 0; i < points; i++)
        {
            Vector4 basin = m.Basin[firstVertex + i];
            float d = nearest[i];
            basin.y *= (d < far ? Mathf.Sqrt(d) : reach) * scale;
            m.Basin[firstVertex + i] = basin;
        }
    }

    // The mesh's box is that of the whole chunk, as always, with room for the waves.
    private static Bounds BoundsOf(WaterLattice lattice, float scale)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int y = 0; y <= lattice.Squares; y++)
            for (int x = 0; x <= lattice.Squares; x++)
            {
                float h = lattice.Water[lattice.Index(x, y)];
                low = Mathf.Min(low, h);
                high = Mathf.Max(high, h);
            }
        float size = lattice.Squares * lattice.Step * scale;
        return new Bounds(new Vector3(size * 0.5f, (low + high) * 0.5f, size * 0.5f), new Vector3(size + 6f, high - low + 8f, size + 6f));
    }

    private static T[] Room<T>(ref T[] array, int length)
    {
        if (array.Length < length)
            array = new T[Mathf.Max(length, array.Length * 2)];
        return array;
    }
}
