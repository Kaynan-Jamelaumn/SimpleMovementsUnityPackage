using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Grows the grass of the generated world (see <see cref="GroundCover"/>) around the viewer. All of it is one
/// <see cref="GrassField"/>, drawn like a painted one; only its tiles of 64 x 64 m come and go: planted on the terrain's
/// worker threads when the viewer comes near (<see cref="GroundCoverPlanter"/>), handed over one per frame, and taken away
/// behind the viewer. A tile that comes back is planted exactly as it was.
/// <para>Owned and updated by <see cref="EndlessTerrain"/>. Main thread only.</para>
/// </summary>
public sealed class GroundCoverStreamer
{
    /// <summary>Tiles are planted this much before they can be seen, and stay this much longer (world units): walking to and fro plants nothing twice.</summary>
    private const float Ahead = 16f, Behind = 48f;
    /// <summary>Tiles planted at the same time.</summary>
    private const int MostAtOnce = 4;
    /// <summary>Frames between two looks at which tiles are needed.</summary>
    private const int LookEvery = 8;
    /// <summary>Objects of chunks this far from a tile may still reach into it (world units).</summary>
    private const float ObjectReach = 12f;

    /// <summary>What a worker thread is doing for a tile, and what came of it.</summary>
    private sealed class Job
    {
        public readonly WorkToken Token = new WorkToken();
        public List<GroundCoverSource> Sources;
        public GrassCell[] Cells;
        public uint[] Tufts;
        public int Stamp;
        public volatile bool Done;
    }

    private sealed class Tile
    {
        public Vector2Int At;
        /// <summary>The loaded chunks it lies on.</summary>
        public readonly List<LoadedTerrain.Chunk> Chunks = new List<LoadedTerrain.Chunk>(4);
        /// <summary>Its tufts; null before it was planted, and where nothing grows.</summary>
        public GrassTileData Grass;
        public Job Job;
    }

    private readonly TerrainGenerator generator;
    private readonly Transform parent;
    private readonly Func<Vector2Int, bool> expected;
    private readonly Func<Vector2Int, HashSet<int>> removed;

    private readonly Dictionary<Vector2Int, Tile> tiles = new Dictionary<Vector2Int, Tile>();
    private readonly List<Tile> scratch = new List<Tile>();
    private readonly List<Vector2Int> offsets = new List<Vector2Int>();   // tiles around the viewer's, near ones first
    private int offsetsRange = -1;
    private readonly List<PlacementPlan> plans = new List<PlacementPlan>();
    private readonly Stack<GroundCoverPlanter> planters = new Stack<GroundCoverPlanter>();   // the ones at rest; locked: worker threads take them

    private GrassField grassField;
    private GrassFieldData data;
    private int untilLook, running;
    private float viewerX, viewerZ;   // read by the worker threads for the order of their work

    /// <param name="generator">Whose covers grow, and whose worker threads plant them.</param>
    /// <param name="parent">Where the grass goes in the hierarchy (it stays where it is in the world).</param>
    /// <param name="expected">Is a chunk that is not loaded yet on its way? Its neighbours' grass then waits for its objects.</param>
    /// <param name="removed">The objects the game took out of a chunk (their placement indices), null for none.</param>
    public GroundCoverStreamer(TerrainGenerator generator, Transform parent, Func<Vector2Int, bool> expected = null, Func<Vector2Int, HashSet<int>> removed = null)
    {
        this.generator = generator;
        this.parent = parent;
        this.expected = expected;
        this.removed = removed;
    }

    /// <summary>The field that draws the grass; null as long as there is none.</summary>
    public GrassField Field => grassField;
    /// <summary>Tiles around the viewer, the ones without any grass and the ones still being planted included.</summary>
    public int Tiles => tiles.Count;
    /// <summary>Tiles that are being planted.</summary>
    public int Planting => running;
    /// <summary>Tufts around the viewer.</summary>
    public int Tufts => data != null ? data.Count : 0;

    /// <summary>
    /// Once a frame: hands over what the worker threads have planted, and now and then looks which tiles are needed around
    /// the viewer at (<paramref name="viewer"/>). Nothing grows farther away than <paramref name="viewDistance"/>.
    /// </summary>
    public void Update(Vector2 viewer, float viewDistance)
    {
        if (!generator.EnableGroundCover || GameNet.NetAuthority.IsHeadless)
        {
            Clear();
            return;
        }
        viewerX = viewer.x;
        viewerZ = viewer.y;
        if (running > 0)
            TakeOver();
        if (--untilLook > 0)
            return;
        untilLook = LookEvery;
        Look(Reach(viewDistance));
    }

    /// <summary>
    /// Plants the grass around a place anew, after the game changed something there: a <see cref="WorldAreas"/> to keep
    /// clear was added, objects were removed. The old grass stays until the new one is there.
    /// </summary>
    public void Replant(Vector2 center, float radius)
    {
        scratch.Clear();
        scratch.AddRange(tiles.Values);
        foreach (Tile tile in scratch)
        {
            if (DistanceTo(tile.At, center.x, center.y) > radius)
                continue;
            Stop(tile);
            List<GroundCoverSource> sources = SourcesOf(tile);
            if (sources != null)
            {
                Start(tile, sources);
                continue;
            }
            Remove(tile);
            tiles.Remove(tile.At);
        }
        scratch.Clear();
    }

    /// <summary>Takes all the grass away. It grows again with the next updates.</summary>
    public void Clear()
    {
        foreach (Tile tile in tiles.Values)
            Drop(tile);
        tiles.Clear();
        running = 0;
        untilLook = 0;
        if (grassField != null)
            Discard(grassField.gameObject);
        if (data != null)
            Discard(data);
        grassField = null;
        data = null;
        lock (planters)
            planters.Clear();
    }

    // ------------------------------------------------------------------ which tiles

    /// <summary>How far away grass can be seen (world units), 0 = there is none.</summary>
    private float Reach(float viewDistance)
    {
        PlacementPlan plan = generator.GetPlacementPlan();
        if (!plan.HasCover)
            return 0f;
        float farthest = 0f;
        foreach (GrassType type in plan.GrassTypes)
            if (type != null && type.Ready)
                farthest = Mathf.Max(farthest, type.maxDistance);
        // (The player's graphics settings count while the game runs, as for drawing it.)
        float settings = Application.isPlaying ? SettingsMath.LodBiasFactor(GameSettings.LodDetail) * GrassView.PlayerReach : 1f;
        return Mathf.Min(viewDistance, farthest * generator.GroundCoverDistance * settings);
    }

    private void Look(float reach)
    {
        scratch.Clear();
        foreach (Tile tile in tiles.Values)
            if (reach <= 0f || DistanceTo(tile.At, viewerX, viewerZ) > reach + Behind || !Stands(tile))
                scratch.Add(tile);
        foreach (Tile tile in scratch)
        {
            Drop(tile);
            tiles.Remove(tile.At);
        }
        scratch.Clear();
        if (reach <= 0f || LoadedTerrain.ChunkSpan <= 0)
            return;
        ShowAsSet();

        int range = Mathf.CeilToInt((reach + Ahead) / GrassTile.Size);
        UpdateOffsets(range);
        var center = new Vector2Int(GrassTile.TileOf(viewerX), GrassTile.TileOf(viewerZ));
        for (int i = 0; i < offsets.Count && running < MostAtOnce; i++)
        {
            Vector2Int at = center + offsets[i];
            if (tiles.ContainsKey(at) || DistanceTo(at, viewerX, viewerZ) > reach + Ahead)
                continue;
            var tile = new Tile { At = at };
            List<GroundCoverSource> sources = SourcesOf(tile);
            if (sources == null)
                continue;
            tiles.Add(at, tile);
            Start(tile, sources);
        }
    }

    /// <summary>The chunks a tile lies on are all still there, and shown.</summary>
    private static bool Stands(Tile tile)
    {
        foreach (LoadedTerrain.Chunk chunk in tile.Chunks)
            if (!LoadedTerrain.TryGetChunk(chunk.Coord, out LoadedTerrain.Chunk now) || now != chunk || !Shown(chunk))
                return false;
        return true;
    }

    private static bool Shown(LoadedTerrain.Chunk chunk) => ReferenceEquals(chunk.Root, null) || chunk.Root != null && chunk.Root.gameObject.activeSelf;

    /// <summary>
    /// What planting a tile needs of the chunks it lies on (kept in <see cref="Tile.Chunks"/>) and of the ones next to it.
    /// Null as long as one of the former is missing, or one of the latter is still on its way.
    /// </summary>
    private List<GroundCoverSource> SourcesOf(Tile tile)
    {
        int span = LoadedTerrain.ChunkSpan;
        float minX = tile.At.x * GrassTile.Size, minZ = tile.At.y * GrassTile.Size, maxX = minX + GrassTile.Size, maxZ = minZ + GrassTile.Size;
        int x0 = Mathf.FloorToInt((minX - ObjectReach) / span), x1 = Mathf.FloorToInt((maxX + ObjectReach) / span);
        int z0 = Mathf.FloorToInt((minZ - ObjectReach) / span), z1 = Mathf.FloorToInt((maxZ + ObjectReach) / span);
        tile.Chunks.Clear();
        for (int z = z0; z <= z1; z++)
        {
            for (int x = x0; x <= x1; x++)
            {
                bool under = x * span < maxX && (x + 1) * span > minX && z * span < maxZ && (z + 1) * span > minZ;
                var coord = new Vector2Int(x, z);
                bool ready = LoadedTerrain.TryGetChunk(coord, out LoadedTerrain.Chunk chunk) && chunk.Placements != null;
                if (under ? !ready || !Shown(chunk) : !ready && expected != null && expected(coord))
                    return null;
                if (under)
                    tile.Chunks.Add(chunk);
            }
        }

        var sources = new List<GroundCoverSource>(4);
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                if (LoadedTerrain.TryGetChunk(new Vector2Int(x, z), out LoadedTerrain.Chunk chunk) && chunk.Placements != null)
                    sources.Add(new GroundCoverSource(chunk, removed?.Invoke(chunk.Coord)));
        return sources;
    }

    private void Start(Tile tile, List<GroundCoverSource> sources)
    {
        // Nothing grows on most tiles of a desert: there is nothing to plant either.
        GroundCoverPlanter.PlansOf(sources, plans);
        if (plans.Count == 0)
        {
            plans.Clear();
            SetGrass(tile, null);
            return;
        }
        plans.Clear();

        var job = new Job { Sources = sources };
        tile.Job = job;
        running++;
        Vector2Int at = tile.At;
        generator.WorkerPool.Enqueue(() => Plant(at, job), () => DistanceTo(at, viewerX, viewerZ), job.Token);
    }

    /// <summary>On a worker thread.</summary>
    private void Plant(Vector2Int at, Job job)
    {
        long start = GenerationStats.Start();
        GroundCoverPlanter planter = null;
        try
        {
            lock (planters)
                planter = planters.Count > 0 ? planters.Pop() : null;
            planter ??= new GroundCoverPlanter();
            planter.Plant(at.x, at.y, job.Sources, out job.Cells, out job.Tufts, job.Token);
            job.Stamp = GrassTile.Stamp(job.Cells, job.Tufts);
        }
        finally
        {
            // Also after an error (which the worker threads report): the tile then stays bare, and the others go on.
            job.Done = true;
            if (planter != null)
                lock (planters)
                    planters.Push(planter);
            GenerationStats.Record(GenerationStats.GroundCover, start);
        }
    }

    /// <summary>Hands the first finished tile to the field: one per frame, each is up to a megabyte for the graphics card.</summary>
    private void TakeOver()
    {
        foreach (Tile tile in tiles.Values)
        {
            Job job = tile.Job;
            if (job == null || !job.Done)
                continue;
            tile.Job = null;
            running--;
            SetGrass(tile, job);
            return;
        }
    }

    private void SetGrass(Tile tile, Job job)
    {
        if (job == null || job.Tufts == null || job.Tufts.Length == 0)
        {
            Remove(tile);
            return;
        }
        MakeField();
        // The field has a list of kinds of its own, which only grows: another one than a plan's after the settings changed.
        GroundCoverPlanter.PlansOf(job.Sources, plans);
        for (int i = 0; i < job.Cells.Length; i++)
        {
            int type = job.Cells[i].type, plan = 0;
            while (type >= plans[plan].GrassTypes.Count)
                type -= plans[plan++].GrassTypes.Count;
            job.Cells[i].type = data.Add(plans[plan].GrassTypes[type]);
        }
        plans.Clear();
        if (tile.Grass == null)
            tile.Grass = data.FindOrCreate(tile.At.x, tile.At.y, out _);
        tile.Grass.Put(job.Cells, job.Tufts, job.Stamp);
    }

    private void Drop(Tile tile)
    {
        Stop(tile);
        Remove(tile);
    }

    private void Stop(Tile tile)
    {
        if (tile.Job == null)
            return;
        tile.Job.Token.Cancel();
        tile.Job = null;
        running--;
    }

    private void Remove(Tile tile)
    {
        if (tile.Grass == null)
            return;
        if (data != null)
            data.Remove(tile.Grass);
        Discard(tile.Grass);
        tile.Grass = null;
    }

    // ------------------------------------------------------------------ the field

    private void MakeField()
    {
        if (grassField != null)
            return;
        if (data == null)
        {
            data = ScriptableObject.CreateInstance<GrassFieldData>();
            data.name = "Ground Cover";
            data.hideFlags = HideFlags.DontSave;
        }
        var holder = new GameObject("Ground Cover") { hideFlags = parent != null ? parent.gameObject.hideFlags : HideFlags.None };
        holder.transform.SetParent(parent, true);
        grassField = holder.AddComponent<GrassField>();
        ShowAsSet();
        grassField.Data = data;
    }

    private void ShowAsSet()
    {
        if (grassField == null)
            return;
        grassField.Distance = generator.GroundCoverDistance;
        grassField.Detail = generator.GroundCoverDetail;
        grassField.Shadows = generator.GroundCoverShadows;
        grassField.FollowWeather = generator.VegetationFollowsWeather;
    }

    private static void Discard(Object o)
    {
        if (Application.isPlaying)
            Object.Destroy(o);
        else
            Object.DestroyImmediate(o);
    }

    private void UpdateOffsets(int range)
    {
        if (range == offsetsRange)
            return;
        offsetsRange = range;
        offsets.Clear();
        for (int z = -range; z <= range; z++)
            for (int x = -range; x <= range; x++)
                offsets.Add(new Vector2Int(x, z));
        offsets.Sort((a, b) => (a.x * a.x + a.y * a.y).CompareTo(b.x * b.x + b.y * b.y));
    }

    /// <summary>Distance from a position to the nearest point of a tile. Safe on any thread.</summary>
    private static float DistanceTo(Vector2Int tile, float x, float z)
    {
        Vector2 min = new Vector2(tile.x * GrassTile.Size, tile.y * GrassTile.Size);
        return GameNet.WorldChunkMath.DistanceToRect(new Vector2(x, z), min, min + new Vector2(GrassTile.Size, GrassTile.Size));
    }
}
