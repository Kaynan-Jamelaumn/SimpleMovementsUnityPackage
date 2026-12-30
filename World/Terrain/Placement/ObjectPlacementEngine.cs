using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>One object to spawn, as decided by <see cref="ObjectPlacementEngine"/>.</summary>
public struct ObjectPlacement
{
    /// <summary>Index into <see cref="PlacementPlan.Types"/>.</summary>
    public int Type;
    public Vector3 Position;
    public Quaternion Rotation;
    /// <summary>Final local scale (the prefab's own scale times the placement scale).</summary>
    public Vector3 Scale;
    /// <summary>Radius of the whole object seen from above (world units).</summary>
    public float Radius;
    /// <summary>Where the bottom of the object's renderers should end up (world Y), for the after-spawn check; NaN = don't check.</summary>
    public float ExpectedMinY;
}

/// <summary>A chunk's placement result: the objects to spawn, in placement order, plus counts for tuning.</summary>
public sealed class PlacementResult
{
    public readonly List<ObjectPlacement> Objects = new List<ObjectPlacement>();
    /// <summary>The plan the placements were made with (their <see cref="ObjectPlacement.Type"/> indexes its types).</summary>
    public PlacementPlan Plan;
    /// <summary>Per type (plan order): candidate spots tried, and accepted.</summary>
    public int[] Tried, Accepted;
    /// <summary>Per type (plan order): time spent placing it, in stopwatch ticks.</summary>
    public long[] Ticks;
    /// <summary>Per type (plan order), per stage (see <see cref="ObjectPlacementEngine.Stage"/>): spots rejected there.</summary>
    public int[][] Rejected;
    /// <summary>Where the ground covers (grass) grow; null = none here.</summary>
    public CoverMap Cover;
    /// <summary>The painted trees among the <see cref="Objects"/>, ready to be drawn; null = none, or nothing is drawn on this machine.</summary>
    public ChunkTrees Trees;

    /// <summary>Spots rejected at a stage, over all types.</summary>
    public int RejectedAt(ObjectPlacementEngine.Stage stage)
    {
        int total = 0;
        if (Rejected != null)
            foreach (int[] perType in Rejected)
                total += perType[(int)stage];
        return total;
    }
}

/// <summary>
/// Decides where a chunk's objects go - trees, rocks, plants, landmarks - by each object's rules
/// (<see cref="BiomeObject"/>). It runs on a worker thread and only produces a list of placements; the
/// objects are created afterwards on the main thread, a few per frame (see <see cref="PlacementInstantiator"/>).
///
/// Each object type goes through a pipeline:
/// <code>
/// candidate spot (jittered world grid, one per cell)
///   -> density roll (noise patches, clusters)                              -+
///   -> biome (allowed / forbidden), its clearings and thick patches        -+ world-consistent
///   -> relationships (exclusions, requires nearby) -> room beside the types placed before it
///   -> slope and surface -> water -> altitude, land shape -> biome borders -> climate
///   -> distances to features -> own rules -> orientation -> ground contact and footprint fit
///   -> soft preferences roll -> spacing between copies -> region/cluster/chunk limits -> accepted
/// </code>
/// Every random choice is a hash of the seed, the object type and the candidate's world cell, so the result
/// for a chunk never depends on load order, thread timing or other chunks. Types are placed in dependency
/// order (see <see cref="PlacementPlan"/>), each checking only against types placed before it.
///
/// Across chunk borders, a chunk can't see its neighbours' exact results (it doesn't have their terrain). It
/// does know, exactly, which of their candidate spots pass the world-consistent first stages (position,
/// priority, density roll, biome) - and treats those as possibly occupied. So a spot is only kept if no
/// neighbouring spot could conflict with it: two chunks can never both keep conflicting spots, and every
/// chunk makes the same decision whenever it is generated. Requires Nearby is the other way round: only
/// objects certainly there (in the same chunk) satisfy it, so it is never broken either. The room between
/// objects of different types uses a closer guess instead (see <see cref="ExpectNextDoor"/>): respecting
/// every possible spot would leave a thin strip along every border of a dense forest.
/// </summary>
public static partial class ObjectPlacementEngine
{
    /// <summary>Pipeline stages, for rejection counts.</summary>
    public enum Stage
    {
        Chance,
        Biome,
        Slope,
        Water,
        Altitude,
        Climate,
        Feature,
        Relations,
        Spacing,
        Limits,
        Orientation,
        Ground,
        OwnRules,
        Clearance,
        Count,
    }

    /// <summary>The generated data of the chunk being populated.</summary>
    public sealed class ChunkInput
    {
        /// <summary>World cell of the chunk's corner.</summary>
        public int OriginX, OriginY;
        /// <summary>Cells the chunk owns per side (ChunkSize - 1); candidates at [origin, origin + Span) belong to it.</summary>
        public int Span;
        /// <summary>Final heights (ChunkSize + 1 per side).</summary>
        public float[,] HeightMap;
        /// <summary>Biome per cell (ChunkSize per side).</summary>
        public Biome[,] BiomeMap;
        public WaterMapData Water;
        /// <summary>Environment around the chunk (may be null: then only the chunk's own data is used).</summary>
        public PlacementFields Fields;
        /// <summary>Mesh vertex spacing at the chunk's base level of detail.</summary>
        public int LodFactor = 1;
        /// <summary>Leave out the ground covers: nobody looks (a server without a picture).</summary>
        public bool SkipCover;
    }

    // Random streams per candidate.
    private const int StreamJitterX = 0, StreamJitterY = 1, StreamPriority = 2, StreamChance = 3, StreamSoft = 4,
        StreamSoftSpacing = 5, StreamGrowth = 6, StreamYaw = 10, StreamTiltAxis = 11, StreamTilt = 12,
        StreamQuatA = 13, StreamQuatB = 14, StreamQuatC = 15, StreamScale = 16, StreamClusterX = 20, StreamClusterY = 21, StreamClusterR = 22;

    private struct Candidate
    {
        public int CellX, CellY;
        public float X, Z;
        public float Priority;
        public float RawChance;
        public float Gate;
        public int Biome;
        public bool InCluster;
        public int ClusterX, ClusterZ;
        public float Scale;
        // Filled by the site evaluation:
        public bool Judged;
        public float Soft;
        public Vector3 Position;
        public Quaternion Rotation;
        public float ExpectedMinY;
    }

    /// <summary>A placed or possible object, for relationship and spacing queries.</summary>
    private struct Entry
    {
        public float X, Z;
        public int Type;
        public float Priority;
    }

    /// <summary>A uniform grid of <see cref="Entry"/> for "anything of these types within R" queries.</summary>
    private sealed class SpatialHash
    {
        private const float CellSize = 8f;
        private readonly Dictionary<long, List<Entry>> cells = new Dictionary<long, List<Entry>>();
        public int Count;

        public void Add(Entry entry)
        {
            long key = Key(Mathf.FloorToInt(entry.X / CellSize), Mathf.FloorToInt(entry.Z / CellSize));
            if (!cells.TryGetValue(key, out List<Entry> list))
                cells[key] = list = new List<Entry>(4);
            list.Add(entry);
            Count++;
        }

        /// <summary>Calls <paramref name="visit"/> for entries within <paramref name="radius"/> of (x, z); stops when it returns false.</summary>
        public void Query(float x, float z, float radius, Func<Entry, float, bool> visit)
        {
            if (Count == 0)
                return;
            int x0 = Mathf.FloorToInt((x - radius) / CellSize), x1 = Mathf.FloorToInt((x + radius) / CellSize);
            int z0 = Mathf.FloorToInt((z - radius) / CellSize), z1 = Mathf.FloorToInt((z + radius) / CellSize);
            float r2 = radius * radius;
            for (int cz = z0; cz <= z1; cz++)
            {
                for (int cx = x0; cx <= x1; cx++)
                {
                    if (!cells.TryGetValue(Key(cx, cz), out List<Entry> list))
                        continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        float dx = list[i].X - x, dz = list[i].Z - z;
                        float d2 = dx * dx + dz * dz;
                        if (d2 <= r2 && !visit(list[i], Mathf.Sqrt(d2)))
                            return;
                    }
                }
            }
        }

        /// <summary>Is there an entry of one of these types within <paramref name="radius"/> of (x, z)?</summary>
        public bool Any(float x, float z, float radius, int[] types)
        {
            if (Count == 0)
                return false;
            int x0 = Mathf.FloorToInt((x - radius) / CellSize), x1 = Mathf.FloorToInt((x + radius) / CellSize);
            int z0 = Mathf.FloorToInt((z - radius) / CellSize), z1 = Mathf.FloorToInt((z + radius) / CellSize);
            float r2 = radius * radius;
            for (int cz = z0; cz <= z1; cz++)
            {
                for (int cx = x0; cx <= x1; cx++)
                {
                    if (!cells.TryGetValue(Key(cx, cz), out List<Entry> list))
                        continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Entry e = list[i];
                        float dx = e.X - x, dz = e.Z - z;
                        if (dx * dx + dz * dz <= r2 && Array.IndexOf(types, e.Type) >= 0)
                            return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Is there a spot with a higher priority within <paramref name="radius"/> of this one? (The spot itself doesn't count.)</summary>
        public bool Outranks(in Candidate c, float radius)
        {
            if (Count == 0)
                return false;
            int x0 = Mathf.FloorToInt((c.X - radius) / CellSize), x1 = Mathf.FloorToInt((c.X + radius) / CellSize);
            int z0 = Mathf.FloorToInt((c.Z - radius) / CellSize), z1 = Mathf.FloorToInt((c.Z + radius) / CellSize);
            float r2 = radius * radius;
            for (int cz = z0; cz <= z1; cz++)
            {
                for (int cx = x0; cx <= x1; cx++)
                {
                    if (!cells.TryGetValue(Key(cx, cz), out List<Entry> list))
                        continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Entry e = list[i];
                        float dx = e.X - c.X, dz = e.Z - c.Z;
                        if (dx * dx + dz * dz <= r2 &&
                            (e.Priority > c.Priority || (e.Priority == c.Priority && (e.X < c.X || (e.X == c.X && e.Z < c.Z)))))
                            return true;
                    }
                }
            }
            return false;
        }

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
    }

    private struct RankKey : IEquatable<RankKey>
    {
        public int Type, X, Z;
        public bool Cluster;

        public bool Equals(RankKey other) => Type == other.Type && X == other.X && Z == other.Z && Cluster == other.Cluster;
        public override bool Equals(object obj) => obj is RankKey other && Equals(other);
        public override int GetHashCode() => ((Type * 397 ^ X) * 397 ^ Z) * 2 + (Cluster ? 1 : 0);
    }

    /// <summary>Per-chunk working state shared by all types.</summary>
    private sealed class ChunkState
    {
        public PlacementPlan Plan;
        public ChunkInput Input;
        public PlacementEnvironment Env;
        public PlacementResult Result;
        /// <summary>Objects accepted in this chunk so far (all types).</summary>
        public readonly SpatialHash Accepted = new SpatialHash();
        /// <summary>Per type: its possible spots just outside this chunk (in neighbouring chunks).</summary>
        public SpatialHash[] Potential;
        /// <summary>The room taken by the objects so far, here and (as expected) just next door.</summary>
        public BodyGrid Bodies;
        public int[] AcceptedCount;
        public readonly Dictionary<RankKey, float> RankThresholds = new Dictionary<RankKey, float>();
        /// <summary>The type being placed.</summary>
        public int TypeIndex;
        /// <summary>Spots of other chunks are being looked at: not counted.</summary>
        public bool NextDoor;
        /// <summary>Working memory: the points of a footprint.</summary>
        public readonly Vector3[] Footprint = new Vector3[9];

        public void Reject(Stage stage)
        {
            if (!NextDoor)
                Result.Rejected[TypeIndex][(int)stage]++;
        }

        public bool Owns(float x, float z)
        {
            return x >= Input.OriginX && x < Input.OriginX + Input.Span && z >= Input.OriginY && z < Input.OriginY + Input.Span;
        }

        /// <summary>Distance from a point inside the chunk to the edge of the area it owns.</summary>
        public float EdgeDistance(float x, float z)
        {
            return Mathf.Min(Mathf.Min(x - Input.OriginX, Input.OriginX + Input.Span - x), Mathf.Min(z - Input.OriginY, Input.OriginY + Input.Span - z));
        }
    }

    /// <summary>
    /// Places every object type of the plan in one chunk, and works out where its ground covers grow. Returns null if
    /// <paramref name="token"/> was cancelled on the way. Safe to call for several chunks at once on different threads.
    /// </summary>
    public static PlacementResult Place(PlacementPlan plan, ChunkInput input, WorkToken token = null)
    {
        var result = new PlacementResult { Plan = plan };
        PlacementEnvironment env = null;
        if (plan != null && input != null && input.HeightMap != null && plan.HasCover && !input.SkipCover)
            result.Cover = Cover(plan, input, env = new PlacementEnvironment(plan, input), token);
        if (plan == null || plan.IsEmpty || input == null || input.HeightMap == null)
        {
            result.Tried = result.Accepted = new int[0];
            result.Ticks = new long[0];
            result.Rejected = new int[0][];
            return token != null && token.IsCancelled ? null : result;
        }

        var state = new ChunkState
        {
            Plan = plan,
            Input = input,
            Env = env ?? new PlacementEnvironment(plan, input),
            Result = result,
            Potential = new SpatialHash[plan.Types.Length],
            Bodies = new BodyGrid(input),
            AcceptedCount = new int[plan.Types.Length],
        };
        result.Tried = new int[plan.Types.Length];
        result.Accepted = new int[plan.Types.Length];
        result.Ticks = new long[plan.Types.Length];
        result.Rejected = new int[plan.Types.Length][];
        for (int t = 0; t < plan.Types.Length; t++)
            result.Rejected[t] = new int[(int)Stage.Count];

        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (PlacementType type in plan.Types)
        {
            if (token != null && token.IsCancelled)
                return null;
            long start = watch.ElapsedTicks;
            state.TypeIndex = type.Index;
            state.Potential[type.Index] = new SpatialHash();
            if (type.Landmark)
                PlaceLandmarks(state, type);
            else
                PlaceScatter(state, type);
            result.Ticks[type.Index] = watch.ElapsedTicks - start;
        }
        return result;
    }

    // ------------------------------------------------------------------ scatter

    private static void PlaceScatter(ChunkState state, PlacementType type)
    {
        ChunkInput input = state.Input;
        float cell = type.CandidateCell;
        int cx0 = Mathf.FloorToInt(input.OriginX / cell), cx1 = Mathf.FloorToInt((input.OriginX + input.Span) / cell);
        int cy0 = Mathf.FloorToInt(input.OriginY / cell), cy1 = Mathf.FloorToInt((input.OriginY + input.Span) / cell);

        // 1. This chunk's candidates through every rule that looks at one spot. One hash per cell decides most of
        //    them: a roll above the highest chance the cell could have is final.
        var valid = new List<Candidate>();
        // What the chunks next door see of this one's spots near the border (see ExpectNextDoor).
        SpatialHash rim = type.BodyMargin > 0f ? new SpatialHash() : null;
        float bound = ChanceBound(type);
        for (int cy = cy0; cy <= cy1; cy++)
        {
            for (int cx = cx0; cx <= cx1; cx++)
            {
                if (PlacementRandom.Value(type.Seed, type.Salt, cx, cy, StreamChance) >= bound)
                    continue;
                Candidate c = MakeCandidate(type, cx, cy);
                if (!state.Owns(c.X, c.Z))
                    continue;
                state.Result.Tried[type.Index]++;

                if (!WorldTest(state, type, ref c, false, out _))
                    continue;
                if (rim != null && state.EdgeDistance(c.X, c.Z) < type.HardSpacing)
                    rim.Add(new Entry { X = c.X, Z = c.Z, Type = type.Index, Priority = c.Priority });
                if (SpotTest(state, type, ref c))
                    valid.Add(c);
            }
        }

        // 2. Possible spots of this type just across the chunk's borders.
        List<Candidate> nextDoor = CollectPotential(state, type);

        // 3. Relationships, spacing and limits, in priority order.
        valid.Sort((a, b) => b.Priority.CompareTo(a.Priority));
        var validHash = new SpatialHash();
        for (int i = 0; i < valid.Count; i++)
            validHash.Add(new Entry { X = valid[i].X, Z = valid[i].Z, Type = type.Index, Priority = valid[i].Priority });

        var acceptedHere = new SpatialHash();
        var acceptedList = new List<Candidate>();
        foreach (Candidate c in valid)
        {
            if (state.AcceptedCount[type.Index] >= type.MaxPerChunk)
            {
                state.Reject(Stage.Limits);
                continue;
            }

            // Hard spacing: a higher-priority valid spot of the same type (here) or possible spot (next door) nearby wins.
            if (validHash.Outranks(c, type.HardSpacing) || state.Potential[type.Index].Outranks(c, type.HardSpacing))
            {
                state.Reject(Stage.Spacing);
                continue;
            }

            if (!SoftSpacingAllows(state, type, c, acceptedHere, StreamSoftSpacing))
            {
                state.Reject(Stage.Spacing);
                continue;
            }

            if (!WithinRankLimits(state, type, c))
            {
                state.Reject(Stage.Limits);
                continue;
            }

            Accept(state, type, c, acceptedHere);
            acceptedList.Add(c);
        }

        // 4. Growth: spots next to accepted copies that lost their chance roll get another try (not near the chunk
        //    edge, where the neighbour's growth can't be known).
        if (type.Def.clustering.growthRadius > 0f && acceptedList.Count > 0)
            Grow(state, type, acceptedList, acceptedHere);

        // 5. For the types placed after this one: what stands just across the borders.
        if (nextDoor != null)
            ExpectNextDoor(state, type, nextDoor, rim);
    }

    /// <summary>
    /// Everything about one spot that doesn't depend on the other spots of its type: relationships with the types
    /// placed before, room beside them, the site itself, and the roll against its soft preferences.
    /// </summary>
    private static bool SpotTest(ChunkState state, PlacementType type, ref Candidate c)
    {
        // Hard relationships only look at types placed before this one, so they can be checked before the
        // (more expensive) site - an object that must be near a tree skips every spot without one.
        if (type.Checks.Count > 0 && !RelationsAllow(state, type, c.X, c.Z))
        {
            state.Reject(Stage.Relations);
            return false;
        }
        c.Scale = SpotScale(type, c);
        if (!HasRoom(state, type, c, false))
        {
            state.Reject(Stage.Clearance);
            return false;
        }
        // (Next door, beyond the ground this chunk knows, a spot can't be judged: it counts as suitable.)
        if (state.NextDoor && !state.Env.Covers(c.X, c.Z, type.Radius * c.Scale + 3f))
            return true;
        if (!EvaluateSite(state, type, ref c))
            return false;
        if (!HasRoom(state, type, c, true))
        {
            state.Reject(Stage.Clearance);
            return false;
        }

        c.Soft *= RelationFactor(state, type, c.X, c.Z);
        float second = c.Gate > 0f ? Mathf.Min(1f, c.RawChance * c.Soft / c.Gate) : 0f;
        if (Rand(type, c, StreamSoft) < second)
            return true;
        state.Reject(Stage.Chance);
        return false;
    }

    /// <summary>The highest first-roll chance any cell of this type can have (noise and border fading only lower it).</summary>
    private static float ChanceBound(PlacementType type)
    {
        float cellArea = type.CandidateCell * type.CandidateCell;
        float cluster = type.Clustered ? Mathf.Max(type.InsideDensity, type.OutsideDensity) : 1f;
        return Mathf.Min(1f, type.ChancePerSquareUnit * cellArea * cluster * type.MaxPattern * type.MaxBoost);
    }

    private static Candidate MakeCandidate(PlacementType type, int cellX, int cellY)
    {
        var c = new Candidate { CellX = cellX, CellY = cellY, Biome = -1 };
        float cell = type.CandidateCell;
        c.X = (cellX + PlacementRandom.Value(type.Seed, type.Salt, cellX, cellY, StreamJitterX)) * cell;
        c.Z = (cellY + PlacementRandom.Value(type.Seed, type.Salt, cellX, cellY, StreamJitterY)) * cell;
        c.Priority = PlacementRandom.Value(type.Seed, type.Salt, cellX, cellY, StreamPriority);
        return c;
    }

    private static float Rand(PlacementType type, Candidate c, int stream)
    {
        return PlacementRandom.Value(type.Seed, type.Salt, c.CellX, c.CellY, stream);
    }

    /// <summary>
    /// The world-consistent first stages: density (noise, clusters, the biome's clearings and patches) and biome. The
    /// same answer in every chunk that asks, because it only uses world positions and the biome lookup the biome map is
    /// built from. <paramref name="eligible"/> = the biome allows it, and it isn't in the middle of a clearing the
    /// object stays out of (whatever the chance roll said); the return value = it also passed the chance roll
    /// (including headroom for attraction).
    /// </summary>
    private static bool WorldTest(ChunkState state, PlacementType type, ref Candidate c, bool needEligibility, out bool eligible)
    {
        eligible = false;
        // Kept clear (a town, the hub city's walls). World-consistent: it only depends on the position.
        if (WorldAreas.Count > 0 && WorldAreas.Has(WorldAreaRules.NoObjects, c.X, c.Z, type.Radius * type.MaxScale))
        {
            state.Reject(Stage.Ground);
            return false;
        }
        float cellArea = type.CandidateCell * type.CandidateCell;
        float p = type.ChancePerSquareUnit * cellArea * NoiseFactor(type.Def.densityNoise, type.Seed, type.Salt, c.X, c.Z) *
                  ClusterFactor(type, c.X, c.Z, out c.InCluster, out c.ClusterX, out c.ClusterZ);
        float roll = Rand(type, c, StreamChance);
        // Nothing below raises the chance beyond this, so a failed roll here is final (unless the caller needs to know
        // whether the spot was otherwise eligible, for growth).
        if (!needEligibility && roll >= Mathf.Min(1f, p * type.MaxPattern * type.MaxBoost))
            return false;

        Biome biome = state.Env.BiomeAtCell(Mathf.FloorToInt(c.X), Mathf.FloorToInt(c.Z));
        if (biome == null || !state.Plan.BiomeIndex.TryGetValue(biome, out int biomeIndex) || !type.Site.AllowedBiome[biomeIndex])
        {
            state.Reject(Stage.Biome);
            return false;
        }
        c.Biome = biomeIndex;
        // (Biome-border rules are judged with the site, see JudgeSite: they only reject or lower the chance,
        // so they don't need to be world-consistent, and there they only run for spots that passed cheaper tests.)

        p *= state.Plan.Patterns[biomeIndex].Factor(type.Def.pattern, c.X, c.Z, state.Plan.WorldSeed);
        if (p <= 0f)
        {
            state.Reject(Stage.Chance);
            return false;
        }

        eligible = true;
        c.RawChance = p;
        c.Gate = Mathf.Min(1f, p * type.MaxBoost);
        return roll < c.Gate;
    }

    /// <summary>The world-consistent test alone (for spots in neighbouring chunks): would this spot be considered at all?</summary>
    private static bool WorldTestOnly(ChunkState state, PlacementType type, ref Candidate c)
    {
        return WorldTest(state, type, ref c, false, out _);
    }

    /// <summary>Density multiplier (0-1) from an object's or a ground cover's own noise.</summary>
    internal static float NoiseFactor(DensityNoiseRules noise, int seed, int salt, float x, float z)
    {
        if (noise == null || !noise.enabled || noise.strength <= 0f)
            return 1f;
        float scale = Mathf.Max(1f, noise.scale);
        float value = PlacementRandom.Noise(x / scale, z / scale, seed, salt + 101, noise.octaves);
        float threshold = 1f - Mathf.Clamp01(noise.coverage);
        float patch = WaterGenerator.SmoothStep01((value - (threshold - 0.12f)) / 0.24f);
        return Mathf.Lerp(1f, patch, Mathf.Clamp01(noise.strength));
    }

    /// <summary>Density multiplier from world-space cluster centres (one per cluster cell), and the cell of the strongest cluster here.</summary>
    private static float ClusterFactor(PlacementType type, float x, float z, out bool inCluster, out int clusterX, out int clusterZ)
    {
        inCluster = false;
        clusterX = clusterZ = 0;
        if (!type.Clustered)
            return 1f;

        float cellSize = type.ClusterCell;
        int gx = Mathf.FloorToInt(x / cellSize), gz = Mathf.FloorToInt(z / cellSize);
        float best = 0f;
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int cx = gx + dx, cz = gz + dz;
                ClusterCentre(type, cx, cz, out float centreX, out float centreZ, out float radius);
                float ddx = x - centreX, ddz = z - centreZ;
                float t2 = (ddx * ddx + ddz * ddz) / (radius * radius);
                if (t2 >= 1f)
                    continue;
                float f = (1f - t2) * (1f - t2);
                if (f > best)
                {
                    best = f;
                    inCluster = true;
                    clusterX = cx;
                    clusterZ = cz;
                }
            }
        }
        return Mathf.Lerp(type.OutsideDensity, type.InsideDensity, best);
    }

    private static void ClusterCentre(PlacementType type, int cx, int cz, out float x, out float z, out float radius)
    {
        x = (cx + PlacementRandom.Value(type.Seed, type.Salt, cx, cz, StreamClusterX)) * type.ClusterCell;
        z = (cz + PlacementRandom.Value(type.Seed, type.Salt, cx, cz, StreamClusterY)) * type.ClusterCell;
        radius = type.ClusterRadius * (0.8f + 0.4f * PlacementRandom.Value(type.Seed, type.Salt, cx, cz, StreamClusterR));
    }

    /// <summary>Biome-border rules: 0 = not allowed here, otherwise the density fade toward borders.</summary>
    private static float BorderFactor(PlacementPlan plan, SiteRules site, List<KeyValuePair<Biome, float>> gaps, int biomeIndex)
    {
        BiomeRules rules = site.Biomes;
        Biome own = plan.Biomes[biomeIndex];
        float nearestForeign = float.PositiveInfinity, nearestOther = float.PositiveInfinity, nearestIncompatible = float.PositiveInfinity;
        for (int i = 0; i < gaps.Count; i++)
        {
            Biome other = gaps[i].Key;
            if (other == own || other == null)
                continue;
            float distance = 0.5f * gaps[i].Value;
            nearestOther = Mathf.Min(nearestOther, distance);
            if (plan.BiomeIndex.TryGetValue(other, out int index))
            {
                if (!site.AllowedBiome[index])
                    nearestForeign = Mathf.Min(nearestForeign, distance);
                if (site.IncompatibleBiome[index])
                    nearestIncompatible = Mathf.Min(nearestIncompatible, distance);
            }
            else
            {
                nearestForeign = Mathf.Min(nearestForeign, distance);
            }
        }

        if (nearestIncompatible < rules.incompatibleDistance)
            return 0f;
        float borderDistance = Mathf.Max(0.01f, rules.borderDistance);
        if (rules.borderMode == BiomeBorderMode.AwayFromBorders && nearestOther < borderDistance)
            return 0f;
        if (rules.borderMode == BiomeBorderMode.OnlyNearBorders && nearestOther > borderDistance)
            return 0f;

        float preference = Mathf.Clamp01(site.BiomeCenterPreference);
        if (preference <= 0f || float.IsInfinity(nearestForeign))
            return 1f;
        return Mathf.Lerp(1f, WaterGenerator.SmoothStep01(nearestForeign / borderDistance), preference);
    }

    /// <summary>
    /// This type's possible spots in the band around the chunk that later types (and its own spacing) have to
    /// respect: everything that passes the world-consistent stages there. Returns those of them that pass its other rules
    /// too, near enough to be in the way of a later type (see <see cref="ExpectNextDoor"/>); null when none can be.
    /// </summary>
    private static List<Candidate> CollectPotential(ChunkState state, PlacementType type)
    {
        float margin = Mathf.Max(type.Margin, type.BodyMargin);
        List<Candidate> expected = type.BodyMargin > 0f ? new List<Candidate>() : null;
        if (margin <= 0f)
            return expected;
        ChunkInput input = state.Input;
        float minX = input.OriginX, maxX = input.OriginX + input.Span, minZ = input.OriginY, maxZ = input.OriginY + input.Span;
        float cell = type.CandidateCell;
        int cx0 = Mathf.FloorToInt((minX - margin) / cell), cx1 = Mathf.FloorToInt((maxX + margin) / cell);
        int cy0 = Mathf.FloorToInt((minZ - margin) / cell), cy1 = Mathf.FloorToInt((maxZ + margin) / cell);
        // Cells wholly inside the chunk have nothing to do with it: only the band around it is walked through.
        int insideX0 = Mathf.CeilToInt(minX / cell), insideX1 = Mathf.FloorToInt(maxX / cell) - 1;
        int insideY0 = Mathf.CeilToInt(minZ / cell), insideY1 = Mathf.FloorToInt(maxZ / cell) - 1;
        SpatialHash potential = state.Potential[type.Index];
        float bound = ChanceBound(type);
        state.NextDoor = true;
        for (int cy = cy0; cy <= cy1; cy++)
        {
            bool crosses = cy >= insideY0 && cy <= insideY1 && insideX0 <= insideX1;
            for (int cx = cx0; cx <= cx1; cx++)
            {
                if (crosses && cx == insideX0)
                    cx = insideX1 + 1;
                if (PlacementRandom.Value(type.Seed, type.Salt, cx, cy, StreamChance) >= bound)
                    continue;
                Candidate c = MakeCandidate(type, cx, cy);
                if (state.Owns(c.X, c.Z))
                    continue;
                float outside = Mathf.Max(Mathf.Max(minX - c.X, c.X - maxX), Mathf.Max(minZ - c.Z, c.Z - maxZ));
                if (outside > margin || !WorldTestOnly(state, type, ref c))
                    continue;
                if (outside <= type.Margin)
                    potential.Add(new Entry { X = c.X, Z = c.Z, Type = type.Index, Priority = c.Priority });
                if (expected != null && outside <= type.BodyMargin && SpotTest(state, type, ref c))
                    expected.Add(c);
            }
        }
        state.NextDoor = false;
        return expected;
    }

    /// <summary>Hard relationships against the types placed before this one (accepted here, or possible next door).</summary>
    private static bool RelationsAllow(ChunkState state, PlacementType type, float x, float z)
    {
        foreach (RelationCheck check in type.Checks)
        {
            if (check.Kind == RelationKind.CannotSpawnNear)
            {
                if (AnyNear(state, check.Others, x, z, check.Radius, true))
                    return false;
            }
            else if (check.Kind == RelationKind.RequiresNearby)
            {
                // Only what is certainly there counts: objects accepted in this chunk (a possible spot next door may
                // turn out empty). Near a chunk edge the required object must be on the same side. (A guess about a
                // spot next door has only the possible spots there to go by.)
                if (!AnyNear(state, check.Others, x, z, check.Radius, state.NextDoor))
                    return false;
            }
        }
        return true;
    }

    private static bool AnyNear(ChunkState state, int[] types, float x, float z, float radius, bool includePotential)
    {
        if (state.Accepted.Any(x, z, radius, types))
            return true;
        if (includePotential)
            foreach (int t in types)
                if (state.Potential[t] != null && state.Potential[t].Any(x, z, radius, types))
                    return true;
        return false;
    }

    /// <summary>
    /// Soft relationships (Avoids / Attracted To): a chance multiplier from the types placed before this one
    /// (0..<see cref="PlacementType.MaxBoost"/>), by proximity.
    /// </summary>
    private static float RelationFactor(ChunkState state, PlacementType type, float x, float z)
    {
        float factor = 1f;
        foreach (RelationCheck check in type.Checks)
        {
            if (check.Kind != RelationKind.Avoids && check.Kind != RelationKind.AttractedTo)
                continue;
            float closeness = 0f;
            int[] others = check.Others;
            float radius = check.Radius;
            Func<Entry, float, bool> visit = (e, d) =>
            {
                if (Array.IndexOf(others, e.Type) >= 0)
                    closeness = Mathf.Max(closeness, 1f - d / radius);
                return true;
            };
            state.Accepted.Query(x, z, radius, visit);
            foreach (int t in others)
                state.Potential[t]?.Query(x, z, radius, visit);

            if (check.Kind == RelationKind.Avoids)
                factor *= 1f - Mathf.Clamp01(check.Strength) * closeness;
            else
                factor *= 1f + PlacementPlan.MaxAttraction * Mathf.Clamp01(check.Strength) * closeness;
        }
        return factor;
    }

    private static bool SoftSpacingAllows(ChunkState state, PlacementType type, Candidate c, SpatialHash acceptedHere, int stream)
    {
        SpacingRules spacing = type.Def.spacing;
        if (spacing.softSpacing <= type.HardSpacing || spacing.softSpacingStrength <= 0f)
            return true;
        float keep = 1f;
        float range = spacing.softSpacing;
        Func<Entry, float, bool> visit = (e, d) =>
        {
            float t = Mathf.Clamp01((range - d) / Mathf.Max(0.01f, range - type.HardSpacing));
            keep *= 1f - spacing.softSpacingStrength * t;
            return true;
        };
        acceptedHere.Query(c.X, c.Z, range, visit);
        state.Potential[type.Index].Query(c.X, c.Z, range, visit);
        return Rand(type, c, stream) < keep;
    }

    /// <summary>Max Cluster Size and Max Per Region (scatter): only the highest-priority possible spots of a cluster/region are eligible.</summary>
    private static bool WithinRankLimits(ChunkState state, PlacementType type, Candidate c)
    {
        int maxCluster = type.Def.clustering.maxClusterSize;
        if (type.Clustered && maxCluster > 0 && c.InCluster)
        {
            if (c.Priority < RankThreshold(state, type, true, c.ClusterX, c.ClusterZ, maxCluster))
                return false;
        }

        int maxRegion = type.Def.limits.maxPerRegion;
        if (maxRegion > 0)
        {
            float size = Mathf.Max(type.CandidateCell, type.Def.limits.regionSize);
            if (c.Priority < RankThreshold(state, type, false, Mathf.FloorToInt(c.X / size), Mathf.FloorToInt(c.Z / size), maxRegion))
                return false;
        }
        return true;
    }

    /// <summary>
    /// The lowest priority still among the <paramref name="limit"/> highest of all possible spots (world-consistent
    /// stages only) in a cluster or region - so every chunk ranks a cluster or region the same way.
    /// </summary>
    private static float RankThreshold(ChunkState state, PlacementType type, bool cluster, int keyX, int keyZ, int limit)
    {
        var key = new RankKey { Type = type.Index, X = keyX, Z = keyZ, Cluster = cluster };
        if (state.RankThresholds.TryGetValue(key, out float cached))
            return cached;

        float minX, minZ, maxX, maxZ;
        if (cluster)
        {
            ClusterCentre(type, keyX, keyZ, out float centreX, out float centreZ, out float radius);
            minX = centreX - radius; maxX = centreX + radius;
            minZ = centreZ - radius; maxZ = centreZ + radius;
        }
        else
        {
            float size = Mathf.Max(type.CandidateCell, type.Def.limits.regionSize);
            minX = keyX * size; maxX = minX + size;
            minZ = keyZ * size; maxZ = minZ + size;
        }

        var priorities = new List<float>();
        float cell = type.CandidateCell;
        float bound = ChanceBound(type);
        bool nextDoor = state.NextDoor;
        state.NextDoor = true;   // whatever this looks at is not being tried here
        int x0 = Mathf.FloorToInt(minX / cell), x1 = Mathf.FloorToInt(maxX / cell);
        int z0 = Mathf.FloorToInt(minZ / cell), z1 = Mathf.FloorToInt(maxZ / cell);
        for (int cz = z0; cz <= z1; cz++)
        {
            for (int cx = x0; cx <= x1; cx++)
            {
                if (PlacementRandom.Value(type.Seed, type.Salt, cx, cz, StreamChance) >= bound)
                    continue;
                Candidate c = MakeCandidate(type, cx, cz);
                if (c.X < minX || c.X >= maxX || c.Z < minZ || c.Z >= maxZ)
                    continue;
                if (!WorldTestOnly(state, type, ref c))
                    continue;
                if (cluster && (!c.InCluster || c.ClusterX != keyX || c.ClusterZ != keyZ))
                    continue;
                priorities.Add(c.Priority);
            }
        }

        state.NextDoor = nextDoor;

        float threshold = 0f;
        if (priorities.Count > limit)
        {
            priorities.Sort((a, b) => b.CompareTo(a));
            threshold = priorities[limit - 1];
        }
        state.RankThresholds[key] = threshold;
        return threshold;
    }

    private static void Accept(ChunkState state, PlacementType type, Candidate c, SpatialHash acceptedHere)
    {
        var entry = new Entry { X = c.X, Z = c.Z, Type = type.Index, Priority = c.Priority };
        state.Accepted.Add(entry);
        acceptedHere?.Add(entry);
        state.AcceptedCount[type.Index]++;
        state.Result.Accepted[type.Index]++;
        AddBody(state, type, c, true);

        Vector3 rootScale = type.Shape.RootScale;
        state.Result.Objects.Add(new ObjectPlacement
        {
            Type = type.Index,
            Position = c.Position,
            Rotation = c.Rotation,
            Scale = rootScale * c.Scale,
            Radius = type.SizeRadius * c.Scale,
            ExpectedMinY = c.ExpectedMinY,
        });
    }

    /// <summary>
    /// Growth: around each accepted copy (in priority order), the spots that failed their chance rolls get another
    /// chance, raised by Growth Per Neighbour for each accepted copy within Growth Radius - forests fill in and
    /// rock fields spread. Still subject to every rule, spacing and limit; skipped near the chunk edge.
    /// </summary>
    private static void Grow(ChunkState state, PlacementType type, List<Candidate> seeds, SpatialHash acceptedHere)
    {
        ClusterRules rules = type.Def.clustering;
        float radius = Mathf.Min(PlacementPlan.MaxMargin, rules.growthRadius);
        float cell = type.CandidateCell;
        float edgeBand = Mathf.Max(type.HardSpacing, type.Def.spacing.softSpacing);
        var visited = new HashSet<long>();
        foreach (Candidate seed in seeds)
            visited.Add(((long)seed.CellX << 32) ^ (uint)seed.CellY);

        for (int s = 0; s < seeds.Count; s++)
        {
            Candidate seed = seeds[s];
            int cx0 = Mathf.FloorToInt((seed.X - radius) / cell), cx1 = Mathf.FloorToInt((seed.X + radius) / cell);
            int cz0 = Mathf.FloorToInt((seed.Z - radius) / cell), cz1 = Mathf.FloorToInt((seed.Z + radius) / cell);
            for (int cz = cz0; cz <= cz1; cz++)
            {
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (state.AcceptedCount[type.Index] >= type.MaxPerChunk)
                        return;
                    if (!visited.Add(((long)cx << 32) ^ (uint)cz))
                        continue;
                    Candidate c = MakeCandidate(type, cx, cz);
                    if (!state.Owns(c.X, c.Z) || state.EdgeDistance(c.X, c.Z) < edgeBand)
                        continue;

                    int neighbours = 0;
                    acceptedHere.Query(c.X, c.Z, radius, (e, d) => { neighbours++; return true; });
                    if (neighbours == 0)
                        continue;
                    WorldTest(state, type, ref c, true, out bool eligible);
                    if (!eligible)
                        continue;
                    float upper = Mathf.Min(1f, c.RawChance * rules.growthPerNeighbour * neighbours);
                    if (Rand(type, c, StreamGrowth) >= upper)
                        continue;
                    c.Scale = SpotScale(type, c);
                    if (!HasRoom(state, type, c, false) || !EvaluateSite(state, type, ref c) || !HasRoom(state, type, c, true))
                        continue;
                    // The roll above assumed ideal ground; scale it by the spot's actual preferences.
                    if (Rand(type, c, StreamSoft) >= c.Soft * RelationFactor(state, type, c.X, c.Z))
                        continue;

                    bool tooClose = false;
                    acceptedHere.Query(c.X, c.Z, type.HardSpacing, (e, d) => { tooClose = true; return false; });
                    if (tooClose || !RelationsAllow(state, type, c.X, c.Z) || !WithinRankLimits(state, type, c))
                        continue;
                    Accept(state, type, c, acceptedHere);
                }
            }
        }
    }
}
