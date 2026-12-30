using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What planting grass needs of one loaded chunk (see <see cref="GroundCoverPlanter"/>). Read-only: worker threads read it.</summary>
public sealed class GroundCoverSource
{
    /// <summary>Its ground and its water.</summary>
    public readonly LoadedTerrain.Chunk Chunk;
    /// <summary>Its cover map, and the objects the grass leaves room for.</summary>
    public readonly PlacementResult Placements;
    /// <summary>Placement indices of objects the game took away; null = none.</summary>
    public readonly HashSet<int> Removed;

    public GroundCoverSource(LoadedTerrain.Chunk chunk, HashSet<int> removed = null)
    {
        Chunk = chunk;
        Placements = chunk.Placements;
        Removed = removed;
    }
}

/// <summary>
/// Plants the ground covers of the generated world (see <see cref="GroundCover"/>), one 64 x 64 m tile of a grass field at
/// a time: with the Grass Painter's own planter (<see cref="GrassPlanter"/>), as thick as the chunks' <see cref="CoverMap"/>s
/// say, on the terrain as its mesh is. Every tuft looks at the ground it gets: none stands under water (or on land, for
/// what grows in water), on ground steeper than its cover allows, in an area kept clear (<see cref="WorldAreas"/>) or in the
/// trunk of a tree. The same tile always gets the same grass, and tiles join without a seam.
/// <para>Works on any thread. It keeps its working memory from tile to tile, so every thread needs one of its own.</para>
/// </summary>
public sealed class GroundCoverPlanter
{
    /// <summary>How high above the ground an object still keeps the grass away (world units): under a branch or an overhang it grows.</summary>
    private const float GrassHeight = 0.4f;
    /// <summary>Objects that keep less than this free (world units, their gap included) are not worth a hole in the grass.</summary>
    private const float SmallestHole = 0.12f;
    /// <summary>Most places for tufts looked at in one go: bounds the working memory of very dense covers.</summary>
    private const float MostPlaces = 65536f;

    private const int ObstacleCell = 2, ObstacleSide = (int)GrassTile.Size / ObstacleCell;

    /// <summary>The room an object keeps free of grass: a circle, for long ones cut down to its box.</summary>
    private struct Obstacle
    {
        public float X, Z, Radius;
        public bool Boxed;
        /// <summary>Where the object stands and its own directions, seen from above; its box along them.</summary>
        public float PivotX, PivotZ, RightX, RightZ, ForwardX, ForwardZ;
        public float MinX, MaxX, MinZ, MaxZ;
    }

    private readonly GrassTile tile = new GrassTile();
    private readonly GrassPlanter planter = new GrassPlanter();
    private readonly GrassCanvas canvas;
    private readonly Func<float, float, float> share;
    private readonly GrassGround ground;
    private readonly List<PlacementPlan> plans = new List<PlacementPlan>();

    // The tile that is being planted.
    private IReadOnlyList<GroundCoverSource> sources;
    private GroundCoverSource here;             // the one that was asked for last
    private int tileX, tileZ;
    private bool keptClear;                     // an area without objects reaches into it

    // The cover that is being planted.
    private PlacementPlan plan;
    private CoverLayer cover;
    private float steepest, gap;                // the tangent of its steepest slope; the room it leaves around objects
    private bool inWater, onLand;
    private float minDepth, maxDepth;

    // The slopes of the terrain's vertices under the tile: smoothed, like the light on the ground.
    private int slopeStep, slopeX, slopeZ, slopeSide;
    private float[] heights = Array.Empty<float>(), slopesX = Array.Empty<float>(), slopesZ = Array.Empty<float>();

    // What stands in the way: lists per cell of a grid over the tile.
    private readonly List<Obstacle> obstacles = new List<Obstacle>();
    private readonly List<Vector2Int> links = new List<Vector2Int>();   // an obstacle (x) and the next link of its cell (y), below 0 = none
    private readonly int[] firstLink = new int[ObstacleSide * ObstacleSide];

    public GroundCoverPlanter()
    {
        canvas = new GrassCanvas((x, z) => x == tileX && z == tileZ ? tile : null);
        share = Share;
        ground = Ground;
    }

    /// <summary>
    /// Plants one tile. <paramref name="from"/> are the chunks it lies on and, for objects that reach over the border, the
    /// ones around it. Returns the number of tufts. The types of <paramref name="cells"/> are numbers in the lists of
    /// grass types of the plans the chunks were made with, one list after the other (see <see cref="PlansOf"/>).
    /// </summary>
    public int Plant(int x, int z, IReadOnlyList<GroundCoverSource> from, out GrassCell[] cells, out uint[] tufts, WorkToken token = null)
    {
        cells = Array.Empty<GrassCell>();
        tufts = Array.Empty<uint>();
        tileX = x;
        tileZ = z;
        sources = from;
        here = null;
        canvas.Close();
        tile.Clear();
        PlansOf(from, plans);
        try
        {
            float minX = x * GrassTile.Size, minZ = z * GrassTile.Size;
            keptClear = WorldAreas.Touches(WorldAreaRules.NoObjects, new Vector2(minX + GrassTile.Size * 0.5f, minZ + GrassTile.Size * 0.5f), GrassTile.Size);
            bool ready = false;
            int firstType = 0;
            foreach (PlacementPlan p in plans)
            {
                plan = p;
                foreach (CoverLayer layer in p.Covers)
                {
                    if (token != null && token.IsCancelled)
                        return 0;
                    if (!PartOf(layer, minX, minZ, out float x0, out float z0, out float x1, out float z1))
                        continue;
                    if (!ready)
                    {
                        ReadSlopes(minX, minZ);
                        ReadObstacles(minX, minZ);
                        ready = true;
                    }
                    Plant(layer, x0, z0, x1, z1);
                }
                if (tile.Count > 0)
                    Append(ref cells, ref tufts, firstType);
                tile.Clear();
                firstType += p.GrassTypes.Count;
            }
            return tufts.Length / GrassPacking.Stride;
        }
        finally
        {
            tile.Clear();
            canvas.Close();
            plans.Clear();
            sources = null;
            here = null;
            plan = null;
            cover = null;
        }
    }

    /// <summary>
    /// Adds what was planted for one plan. While planting, the types keep the numbers they have in their plan: the planter
    /// also draws the places from them, and the grass must not move because another plan is about.
    /// </summary>
    private void Append(ref GrassCell[] cells, ref uint[] tufts, int firstType)
    {
        tile.Write(out GrassCell[] more, out uint[] moreTufts);
        int firstCell = cells.Length, firstTuft = tufts.Length / GrassPacking.Stride;
        for (int i = 0; i < more.Length; i++)
        {
            more[i].type += firstType;
            more[i].start += firstTuft;
        }
        if (firstCell == 0)
        {
            cells = more;
            tufts = moreTufts;
            return;
        }
        Array.Resize(ref cells, firstCell + more.Length);
        Array.Copy(more, 0, cells, firstCell, more.Length);
        Array.Resize(ref tufts, firstTuft * GrassPacking.Stride + moreTufts.Length);
        Array.Copy(moreTufts, 0, tufts, firstTuft * GrassPacking.Stride, moreTufts.Length);
    }

    /// <summary>The plans the covers of these chunks were made with (normally one: another after the settings changed).</summary>
    public static void PlansOf(IReadOnlyList<GroundCoverSource> sources, List<PlacementPlan> into)
    {
        into.Clear();
        for (int i = 0; i < sources.Count; i++)
        {
            PlacementResult placed = sources[i].Placements;
            if (placed != null && placed.Cover != null && placed.Plan != null && !into.Contains(placed.Plan))
                into.Add(placed.Plan);
        }
    }

    /// <summary>The part of the tile in which a cover grows.</summary>
    private bool PartOf(CoverLayer layer, float minX, float minZ, out float x0, out float z0, out float x1, out float z1)
    {
        x0 = z0 = float.MaxValue;
        x1 = z1 = float.MinValue;
        for (int i = 0; i < sources.Count; i++)
        {
            LoadedTerrain.Chunk chunk = sources[i].Chunk;
            CoverMap map = sources[i].Placements.Cover;
            if (map == null || sources[i].Placements.Plan != plan)
                continue;
            float a = Mathf.Max(minX, chunk.OriginX), b = Mathf.Max(minZ, chunk.OriginZ);
            float c = Mathf.Min(minX + GrassTile.Size, chunk.OriginX + chunk.Span), d = Mathf.Min(minZ + GrassTile.Size, chunk.OriginZ + chunk.Span);
            if (a >= c || b >= d || !map.Part(layer.Index, ref a, ref b, ref c, ref d))
                continue;
            x0 = Mathf.Min(x0, a);
            z0 = Mathf.Min(z0, b);
            x1 = Mathf.Max(x1, c);
            z1 = Mathf.Max(z1, d);
        }
        return x0 < x1 && z0 < z1;
    }

    private void Plant(CoverLayer layer, float x0, float z0, float x1, float z1)
    {
        cover = layer;
        layer.SetUp(planter);
        steepest = layer.Site.MaxSlope >= 89f ? float.PositiveInfinity : Mathf.Tan(layer.Site.MaxSlope * Mathf.Deg2Rad);
        gap = layer.Def.gapToObjects;
        WaterRules water = layer.Site.Water;
        inWater = water.placement == WaterPlacement.InWater;
        onLand = !inWater && water.placement != WaterPlacement.Anywhere;
        minDepth = Mathf.Max(PlacementEnvironment.Damp, water.minDepth);
        maxDepth = water.maxDepth > 0f ? water.maxDepth : float.PositiveInfinity;

        int parts = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(layer.Density * (x1 - x0) * (z1 - z0) / MostPlaces)), 1, 8);
        float stepX = (x1 - x0) / parts, stepZ = (z1 - z0) / parts;
        for (int j = 0; j < parts; j++)
            for (int i = 0; i < parts; i++)
                planter.Rectangle(canvas, x0 + i * stepX, z0 + j * stepZ, i == parts - 1 ? x1 : x0 + (i + 1) * stepX, j == parts - 1 ? z1 : z0 + (j + 1) * stepZ, share, ground);
    }

    /// <summary>The chunk a position lies on, null when it is not one of the tile's.</summary>
    private GroundCoverSource At(float x, float z)
    {
        if (here != null && here.Chunk.Contains(x, z))
            return here;
        for (int i = 0; i < sources.Count; i++)
            if (sources[i].Chunk.Contains(x, z))
                return here = sources[i];
        return null;
    }

    private float Share(float x, float z)
    {
        GroundCoverSource source = At(x, z);
        return source == null || source.Placements.Cover == null || source.Placements.Plan != plan ? 0f : source.Placements.Cover.Share(cover.Index, x, z);
    }

    /// <summary>The ground under a tuft of the cover that is being planted (see <see cref="GrassGround"/>).</summary>
    private bool Ground(float x, float z, out float y, out float normalX, out float normalZ)
    {
        y = normalX = normalZ = 0f;
        GroundCoverSource source = At(x, z);
        if (source == null)
            return false;

        // As LoadedTerrain.SurfaceHeight, and the slope of the triangle it stands on.
        LoadedTerrain.Chunk chunk = source.Chunk;
        int step = Mathf.Max(1, chunk.LodFactor);
        int x0 = Mathf.FloorToInt(x / step) * step, z0 = Mathf.FloorToInt(z / step) * step;
        float h00 = chunk.CellHeight(x0, z0), h10 = chunk.CellHeight(x0 + step, z0), h01 = chunk.CellHeight(x0, z0 + step), h11 = chunk.CellHeight(x0 + step, z0 + step);
        float u = (x - x0) / step, v = (z - z0) / step;
        bool otherWay = MeshGenerator.CutOtherWay(h00, h10, h01, h11, step > 1 ? chunk.CellHeight(x0 + step / 2, z0 + step / 2) : float.NaN);
        y = MeshGenerator.OnQuad(u, v, h00, h10, h01, h11, otherWay);
        bool nearX = otherWay ? u >= v : u + v <= 1f, nearZ = otherWay ? !nearX : nearX;
        float slopeAlongX = (nearX ? h10 - h00 : h11 - h01) / step, slopeAlongZ = (nearZ ? h01 - h00 : h11 - h10) / step;
        if (slopeAlongX * slopeAlongX + slopeAlongZ * slopeAlongZ > steepest * steepest)
            return false;

        if (inWater || onLand)
        {
            // Not a number where there is none: then it is not deep either.
            float depth = MeshGenerator.WaterHeight(chunk.Heights, chunk.Water, step, x - chunk.OriginX, z - chunk.OriginZ) - y;
            if (inWater ? !(depth >= minDepth && depth <= maxDepth) : depth > PlacementEnvironment.Damp)
                return false;
        }
        if (keptClear && WorldAreas.Has(WorldAreaRules.NoObjects, x, z))
            return false;
        if (obstacles.Count > 0 && Blocked(x, z))
            return false;

        if (step == slopeStep)
            Slope(x, z, ref slopeAlongX, ref slopeAlongZ);
        float up = 1f / Mathf.Sqrt(1f + slopeAlongX * slopeAlongX + slopeAlongZ * slopeAlongZ);
        normalX = -slopeAlongX * up;
        normalZ = -slopeAlongZ * up;
        return true;
    }

    // ------------------------------------------------------------------ the slope of the ground

    /// <summary>
    /// Works out the slope at every vertex of the terrain's mesh under the tile, from the vertices around it. Between them
    /// the grass is lit like the ground, whose light goes smoothly from vertex to vertex.
    /// </summary>
    private void ReadSlopes(float minX, float minZ)
    {
        slopeStep = Mathf.Max(1, sources[0].Chunk.LodFactor);
        slopeX = Mathf.FloorToInt(minX / slopeStep);
        slopeZ = Mathf.FloorToInt(minZ / slopeStep);
        slopeSide = Mathf.CeilToInt(GrassTile.Size / slopeStep) + 2;
        int wide = slopeSide + 2;
        if (heights.Length < wide * wide)
        {
            heights = new float[wide * wide];
            slopesX = new float[slopeSide * slopeSide];
            slopesZ = new float[slopeSide * slopeSide];
        }
        for (int j = 0; j < wide; j++)
            for (int i = 0; i < wide; i++)
                heights[j * wide + i] = VertexHeight((slopeX - 1 + i) * slopeStep, (slopeZ - 1 + j) * slopeStep);
        for (int j = 0; j < slopeSide; j++)
        {
            for (int i = 0; i < slopeSide; i++)
            {
                int at = (j + 1) * wide + i + 1;
                slopesX[j * slopeSide + i] = Slope(heights[at - 1], heights[at], heights[at + 1]);
                slopesZ[j * slopeSide + i] = Slope(heights[at - wide], heights[at], heights[at + wide]);
            }
        }
    }

    /// <summary>The slope at the middle one of three heights in a row; those beyond the loaded ground are not a number.</summary>
    private float Slope(float before, float height, float after)
    {
        float up = after - height, down = height - before;
        if (float.IsNaN(up))
            up = down;
        if (float.IsNaN(down))
            down = up;
        return float.IsNaN(up) ? 0f : (up + down) * 0.5f / slopeStep;
    }

    private float VertexHeight(int x, int z)
    {
        GroundCoverSource source = At(x, z);
        for (int i = 0; source == null && i < sources.Count; i++)
        {
            // A chunk also knows the heights on its far edge, which belong to the next one.
            LoadedTerrain.Chunk chunk = sources[i].Chunk;
            if (x >= chunk.OriginX && z >= chunk.OriginZ && x <= chunk.OriginX + chunk.Span && z <= chunk.OriginZ + chunk.Span)
                source = sources[i];
        }
        return source != null ? source.Chunk.CellHeight(x, z) : float.NaN;
    }

    private void Slope(float x, float z, ref float alongX, ref float alongZ)
    {
        float u = x / slopeStep - slopeX, v = z / slopeStep - slopeZ;
        int i = Mathf.Clamp((int)u, 0, slopeSide - 2), j = Mathf.Clamp((int)v, 0, slopeSide - 2);
        u -= i;
        v -= j;
        int at = j * slopeSide + i;
        alongX = Between(slopesX, at, u, v);
        alongZ = Between(slopesZ, at, u, v);
    }

    private float Between(float[] values, int at, float u, float v)
    {
        float low = values[at] + (values[at + 1] - values[at]) * u;
        float high = values[at + slopeSide] + (values[at + slopeSide + 1] - values[at + slopeSide]) * u;
        return low + (high - low) * v;
    }

    // ------------------------------------------------------------------ what stands in the way

    private void ReadObstacles(float minX, float minZ)
    {
        obstacles.Clear();
        links.Clear();
        for (int i = 0; i < firstLink.Length; i++)
            firstLink[i] = -1;

        // As far as the most careful of the covers keeps away.
        float widest = float.MinValue;
        foreach (PlacementPlan p in plans)
            foreach (CoverLayer layer in p.Covers)
                widest = Mathf.Max(widest, layer.Def.gapToObjects);

        float maxX = minX + GrassTile.Size, maxZ = minZ + GrassTile.Size;
        for (int s = 0; s < sources.Count; s++)
        {
            GroundCoverSource source = sources[s];
            if (source.Placements.Plan == null)
                continue;
            List<ObjectPlacement> objects = source.Placements.Objects;
            for (int i = 0; i < objects.Count; i++)
            {
                ObjectPlacement placed = objects[i];
                float reach = placed.Radius + widest;
                if (placed.Position.x + reach <= minX || placed.Position.x - reach >= maxX || placed.Position.z + reach <= minZ || placed.Position.z - reach >= maxZ)
                    continue;
                if (source.Removed != null && source.Removed.Contains(i))
                    continue;
                if (Foot(source, placed, out Obstacle foot) && foot.Radius + widest >= SmallestHole)
                    Add(foot, foot.Radius + widest, minX, minZ);
            }
        }
    }

    /// <summary>What an object covers of the ground, up to <see cref="GrassHeight"/> above it. False: nothing.</summary>
    private bool Foot(GroundCoverSource source, in ObjectPlacement placed, out Obstacle foot)
    {
        PlacementType type = source.Placements.Plan.Types[placed.Type];
        PrefabShape shape = type.Shape;
        foot = new Obstacle { X = placed.Position.x, Z = placed.Position.z, PivotX = placed.Position.x, PivotZ = placed.Position.z };
        if (shape.Outline == null || !shape.TryGetSizeBox(out Vector3 min, out Vector3 max))
        {
            foot.Radius = type.Radius;   // (nothing is known about it: its footprint as set)
            return true;
        }

        Vector3 middle = (min + max) * 0.5f, half = (max - min) * 0.5f;
        if (type.Def.orientation.mode == OrientationMode.FullyRandom)
        {
            // Lying any way it fell: about a ball, half sunk into the grass.
            Vector3 centre = placed.Position + placed.Rotation * Vector3.Scale(middle, placed.Scale);
            foot.X = centre.x;
            foot.Z = centre.z;
            foot.Radius = (Mathf.Abs(half.x * placed.Scale.x) + Mathf.Abs(half.y * placed.Scale.y) + Mathf.Abs(half.z * placed.Scale.z)) / 3f;
            return true;
        }

        // The widest it is between the ground and the tips of the grass.
        float scale = Mathf.Abs(shape.RootScale.y) > 1e-6f ? placed.Scale.y / shape.RootScale.y : 1f;
        float groundY = LoadedTerrain.SurfaceHeight(source.Chunk, placed.Position.x, placed.Position.z) - placed.Position.y;
        float slice = (shape.OutlineTop - shape.OutlineBottom) / PrefabShape.OutlineSlices * scale, bottom = shape.OutlineBottom * scale;
        float radius = -1f;
        for (int i = 0; i < PrefabShape.OutlineSlices; i++)
        {
            float from = bottom + i * slice;
            if (from <= groundY + GrassHeight && from + slice >= groundY - 0.05f)
                radius = Mathf.Max(radius, shape.Outline[i]);
        }
        if (radius < 0f)
            return false;

        Vector3 right = placed.Rotation * Vector3.right, forward = placed.Rotation * Vector3.forward;
        Vector3 axis = placed.Position + placed.Rotation * new Vector3(shape.OutlineX * placed.Scale.x, 0f, shape.OutlineZ * placed.Scale.z);
        foot.X = axis.x;
        foot.Z = axis.z;
        foot.Radius = radius * Mathf.Abs(scale);
        float long1 = Mathf.Abs(half.x * placed.Scale.x), long2 = Mathf.Abs(half.z * placed.Scale.z);
        if (Mathf.Min(long1, long2) >= foot.Radius)
            return true;   // the circle is all there is to say
        foot.Boxed = true;
        Vector2 a = new Vector2(right.x, right.z).normalized, b = new Vector2(forward.x, forward.z).normalized;
        foot.RightX = a.x;
        foot.RightZ = a.y;
        foot.ForwardX = b.x;
        foot.ForwardZ = b.y;
        foot.MinX = middle.x * placed.Scale.x - long1;
        foot.MaxX = middle.x * placed.Scale.x + long1;
        foot.MinZ = middle.z * placed.Scale.z - long2;
        foot.MaxZ = middle.z * placed.Scale.z + long2;
        return true;
    }

    private void Add(in Obstacle obstacle, float reach, float minX, float minZ)
    {
        int x0 = Mathf.FloorToInt((obstacle.X - reach - minX) / ObstacleCell), x1 = Mathf.FloorToInt((obstacle.X + reach - minX) / ObstacleCell);
        int z0 = Mathf.FloorToInt((obstacle.Z - reach - minZ) / ObstacleCell), z1 = Mathf.FloorToInt((obstacle.Z + reach - minZ) / ObstacleCell);
        if (x1 < 0 || z1 < 0 || x0 >= ObstacleSide || z0 >= ObstacleSide)
            return;
        obstacles.Add(obstacle);
        for (int j = Mathf.Max(0, z0); j <= Mathf.Min(ObstacleSide - 1, z1); j++)
        {
            for (int i = Mathf.Max(0, x0); i <= Mathf.Min(ObstacleSide - 1, x1); i++)
            {
                links.Add(new Vector2Int(obstacles.Count - 1, firstLink[j * ObstacleSide + i]));
                firstLink[j * ObstacleSide + i] = links.Count - 1;
            }
        }
    }

    /// <summary>Does something stand here, with the gap the cover keeps?</summary>
    private bool Blocked(float x, float z)
    {
        int i = Mathf.Clamp((int)((x - tileX * GrassTile.Size) / ObstacleCell), 0, ObstacleSide - 1);
        int j = Mathf.Clamp((int)((z - tileZ * GrassTile.Size) / ObstacleCell), 0, ObstacleSide - 1);
        for (int link = firstLink[j * ObstacleSide + i]; link >= 0; link = links[link].y)
        {
            Obstacle o = obstacles[links[link].x];
            float dx = x - o.X, dz = z - o.Z, reach = o.Radius + gap;
            if (reach < SmallestHole || dx * dx + dz * dz >= reach * reach)
                continue;
            if (!o.Boxed)
                return true;
            dx = x - o.PivotX;
            dz = z - o.PivotZ;
            float along = dx * o.RightX + dz * o.RightZ, across = dx * o.ForwardX + dz * o.ForwardZ;
            if (along > o.MinX - gap && along < o.MaxX + gap && across > o.MinZ - gap && across < o.MaxZ + gap)
                return true;
        }
        return false;
    }
}
