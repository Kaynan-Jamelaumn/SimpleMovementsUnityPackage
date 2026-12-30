using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One placeable object type, compiled from a <see cref="BiomeObject"/> for the placement engine: resolved
/// biome sets, footprint, spacing, relationships to the types placed before it. Read-only once built.
/// </summary>
public sealed class PlacementType
{
    public int Index;
    public BiomeObject Def;
    /// <summary>The prefab (only touched on the main thread, when spawning).</summary>
    public GameObject Prefab;
    /// <summary>The kind of tree its copies are drawn as, null for prefabs (see <see cref="PlacedObjectDrawing.PaintedTree"/>).</summary>
    public TreeKind Tree;
    /// <summary>The number of <see cref="Tree"/> in the plan's <see cref="PlacementPlan.TreeKinds"/>, -1 for prefabs.</summary>
    public int TreeNumber = -1;
    /// <summary>The tag of the objects with its painted trees' colliders: the prefab's.</summary>
    public string ObjectTag = "Untagged";
    public string Tag;
    public int Seed;
    public int Salt;
    public bool Landmark;
    /// <summary>Where it may stand: slope, water, height, biomes, climate, distances, own rules.</summary>
    public SiteRules Site;
    public PrefabShape Shape;
    /// <summary>Footprint box (what rests on the ground) in the prefab root's space, before its scale; false = a circle of <see cref="Radius"/> around the pivot.</summary>
    public bool HasBox;
    public Vector3 BoxMin, BoxMax;
    /// <summary>Footprint radius on the ground at placement scale 1 (world units).</summary>
    public float Radius;
    /// <summary>Radius of the whole object seen from above at placement scale 1 (world units): for spacing.</summary>
    public float SizeRadius;
    public float CandidateCell;
    public float HardSpacing;
    public float ChancePerSquareUnit;
    /// <summary>How much relationships can raise this type's chance (its first chance roll allows for it).</summary>
    public float MaxBoost = 1f;
    /// <summary>How much the clearings and patches of its biomes can raise its chance.</summary>
    public float MaxPattern = 1f;
    public bool Clustered;
    public float ClusterCell, ClusterRadius, InsideDensity, OutsideDensity;
    public int MaxPerChunk;
    /// <summary>How far beyond a chunk this type's possible spots matter to the types checking against it (world units).</summary>
    public float Margin;

    /// <summary>
    /// The room it keeps free of other types, height by height (see <see cref="PrefabShape.Outline"/>): per slice how far it
    /// reaches from the spot it stands on, below 0 = nothing at that height. World units at placement scale 1, its Clearance
    /// included. Null = takes no part.
    /// </summary>
    public float[] Body;
    /// <summary>Bottom of the lowest slice above the point that touches the ground, and the height of a slice (scale 1).</summary>
    public float BodyBottom, BodySlice;
    /// <summary>Height of that point above the ground (world units, not scaled).</summary>
    public float BodyLift;
    /// <summary>The widest slice (scale 1).</summary>
    public float BodyReach;
    /// <summary>No slice counts for more than this (world units): copies that may stand closer than they are wide may do so with other types too.</summary>
    public float BodyCap = float.PositiveInfinity;
    /// <summary>Extra room other types keep free around it (world units).</summary>
    public float ExtraRoom;
    /// <summary>How far it reaches near the ground, up to about head height (scale 1): what its extra room starts from.</summary>
    public float LowReach;
    /// <summary>How far beyond a chunk its objects can be in the way of later types (world units); 0 = of none.</summary>
    public float BodyMargin;
    /// <summary>Largest placement scale.</summary>
    public float MaxScale = 1f;

    public readonly List<RelationCheck> Checks = new List<RelationCheck>();
    /// <summary>Hard exclusions that later types enforce against this one are recorded on those types; this lists warnings for the editor.</summary>
    public readonly List<string> Notes = new List<string>();
}

/// <summary>A relationship a type checks when it is placed, against types placed before it.</summary>
public struct RelationCheck
{
    public RelationKind Kind;
    public int[] Others;
    public float Radius;
    public float Strength;
}

/// <summary>
/// Everything object placement needs about the world and the object types, compiled on the main thread (it
/// reads prefab names and measures prefabs) and then shared read-only by the worker threads that place each
/// chunk's objects. Types are ordered so that a type is placed after the types it has to check against.
/// </summary>
public sealed class PlacementPlan
{
    /// <summary>Largest distance (world units) a relationship or spacing can reach across a chunk border.</summary>
    public const float MaxMargin = 64f;
    // How much an "Attracted To" relationship can raise a chance, at Strength 1.
    public const float MaxAttraction = 3f;

    public int WorldSeed;
    public PlacementType[] Types;
    public List<Biome> Biomes = new List<Biome>();
    public Dictionary<Biome, int> BiomeIndex = new Dictionary<Biome, int>();
    public TerrainHeightSampler Sampler;
    public WaterSettings Water;
    public TerrainClimate Climate;
    public float ClimateNoiseScale;
    public int VoronoiSeed;
    public float SeaLevel;
    public int ChunkSpan;
    public int LodFactor;
    public float CliffAngle = 45f;
    /// <summary>The generator's Keep Objects Apart: factor on the room different types keep between them (0 = off).</summary>
    public float KeepApart = 1f;
    /// <summary>Per biome (as in <see cref="Biomes"/>): its clearings and patches.</summary>
    public BiomePattern[] Patterns = new BiomePattern[0];
    /// <summary>The ground covers of all biomes.</summary>
    public CoverLayer[] Covers = new CoverLayer[0];
    /// <summary>The kinds of grass in <see cref="Covers"/>; a cover's seeds refer to them by number.</summary>
    public List<GrassType> GrassTypes = new List<GrassType>();
    /// <summary>The kinds of trees its painted trees are, and what the worker threads need to know about them.</summary>
    public TreeKind[] TreeKinds = new TreeKind[0];
    internal TreeKindLook[] TreeLooks = new TreeKindLook[0];
    public List<string> Warnings = new List<string>();

    /// <summary>No objects to place.</summary>
    public bool IsEmpty => Types == null || Types.Length == 0;
    /// <summary>Grass grows in some biome.</summary>
    public bool HasCover => Covers.Length > 0;

    /// <summary>
    /// Compiles the placement plan for a generator's biome object lists (main thread only).
    /// <paramref name="shapes"/> measures a prefab (normally <see cref="PrefabShapeCache.Get"/>).
    /// </summary>
    public static PlacementPlan Build(TerrainGenerator tg, Func<GameObject, PrefabShape> shapes)
    {
        var plan = new PlacementPlan
        {
            WorldSeed = tg.VoronoiSeed,
            VoronoiSeed = tg.VoronoiSeed,
            Water = tg.EnableWater ? WaterSettings.From(tg) : null,
            ClimateNoiseScale = tg.ClimateNoiseScale,
            SeaLevel = tg.SeaLevel,
            ChunkSpan = tg.ChunkSize - 1,
            LodFactor = tg.LevelOfDetail > 0 ? tg.LevelOfDetail * 2 : 1,
            CliffAngle = tg.ObjectCliffAngle,
            KeepApart = tg.KeepObjectsApart,
        };
        plan.Sampler = new TerrainHeightSampler(tg, plan.Water);
        plan.Climate = tg.TerrainClimate;

        var types = new List<PlacementType>();
        var seenKeys = new Dictionary<string, int>();
        BiomeInstance[] definitions = tg.BiomeDefinitions ?? new BiomeInstance[0];
        foreach (BiomeInstance instance in definitions)
        {
            if (instance?.BiomePrefab != null && !plan.BiomeIndex.ContainsKey(instance.BiomePrefab))
            {
                plan.BiomeIndex[instance.BiomePrefab] = plan.Biomes.Count;
                plan.Biomes.Add(instance.BiomePrefab);
            }
        }
        plan.Patterns = new BiomePattern[plan.Biomes.Count];
        foreach (BiomeInstance instance in definitions)
        {
            if (instance?.BiomePrefab != null && plan.Patterns[plan.BiomeIndex[instance.BiomePrefab]] == null)
                plan.Patterns[plan.BiomeIndex[instance.BiomePrefab]] = new BiomePattern(instance.pattern, instance.BiomePrefab.name);
        }

        if (tg.EnableGroundCover)
            CompileCovers(plan, definitions, tg.GroundCoverDensity);

        if (!tg.ShouldSpawnObjects)
        {
            plan.Types = new PlacementType[0];
            return plan;
        }

        foreach (BiomeInstance instance in definitions)
        {
            if (instance?.BiomePrefab == null || instance.runtimeObjects == null)
                continue;
            foreach (BiomeObject def in instance.runtimeObjects)
            {
                if (def == null || !def.HasSource || (def.probabilityToSpawn <= 0f && !(def.limits.mode == PlacementMode.Landmark && (def.limits.guaranteed || def.limits.unique))))
                    continue;
                types.Add(Compile(plan, instance.BiomePrefab, def, shapes, seenKeys));
            }
        }

        ResolveRelationsAndOrder(plan, types);
        FindBodyMargins(plan);
        NumberTrees(plan);
        return plan;
    }

    private static void NumberTrees(PlacementPlan plan)
    {
        var kinds = new List<TreeKind>();
        foreach (PlacementType type in plan.Types)
        {
            if (type.Tree == null)
                continue;
            type.TreeNumber = kinds.IndexOf(type.Tree);
            if (type.TreeNumber < 0)
            {
                type.TreeNumber = kinds.Count;
                kinds.Add(type.Tree);
            }
            if (type.Prefab != null)
                type.ObjectTag = type.Prefab.tag;
        }
        plan.TreeKinds = kinds.ToArray();
        plan.TreeLooks = TreeKindLook.Of(plan.TreeKinds);
    }

    private static void CompileCovers(PlacementPlan plan, BiomeInstance[] definitions, float density)
    {
        var covers = new List<CoverLayer>();
        var seenKeys = new Dictionary<string, int>();
        foreach (BiomeInstance instance in definitions)
        {
            if (instance?.BiomePrefab == null || instance.groundCover == null)
                continue;
            foreach (GroundCover def in instance.groundCover)
            {
                if (def == null || !def.HasGrass)
                    continue;
                string key = (instance.BiomePrefab.name ?? "") + "/" + def.name;
                seenKeys.TryGetValue(key, out int copies);
                seenKeys[key] = copies + 1;
                covers.Add(new CoverLayer(plan, instance.BiomePrefab, def, key + "#" + copies, covers.Count, density));
            }
        }
        plan.Covers = covers.ToArray();
    }

    private static PlacementType Compile(PlacementPlan plan, Biome owner, BiomeObject def, Func<GameObject, PrefabShape> shapes, Dictionary<string, int> seenKeys)
    {
        string prefabName = def.SourceName;
        var type = new PlacementType
        {
            Def = def,
            Prefab = def.terrainObject,
            Tree = def.IsPaintedTree ? def.treeKind : null,
            Tag = !string.IsNullOrEmpty(def.groupTag) ? def.groupTag : prefabName,
            Landmark = def.limits.mode == PlacementMode.Landmark,
        };

        // A stable identity for this entry's random numbers: its biome and prefab (and which copy, when the
        // same prefab is listed twice in one biome) - not its position in the lists, so reordering keeps the world.
        string key = (owner.name ?? "") + "/" + prefabName;
        seenKeys.TryGetValue(key, out int copies);
        seenKeys[key] = copies + 1;
        type.Salt = PlacementRandom.StableHash(key + "#" + copies) ^ def.seed.seedOffset * 0x3C6EF372;
        type.Seed = def.seed.useWorldSeed ? plan.WorldSeed : def.seed.fixedSeed;

        type.Site = SiteRules.From(plan, owner, def);
        for (int b = 0; b < plan.Biomes.Count; b++)
            if (type.Site.AllowedBiome[b])
                type.MaxPattern = Mathf.Max(type.MaxPattern, plan.Patterns[b].HighestFactor(def.pattern));

        // Footprint (what rests on the ground) and size (the whole object, for spacing).
        type.Shape = type.Tree != null ? PrefabShapeCache.Get(type.Tree) : shapes != null ? shapes(def.terrainObject) : PrefabShape.Unknown();
        GroundContactRules ground = def.ground;
        Vector3 rootScale = type.Shape.RootScale;
        if (ground.footprint != FootprintSource.CustomRadius && type.Shape.TryGetBox(ground.footprint, out Vector3 min, out Vector3 max))
        {
            // Footprint Scale shrinks the box around its centre (not its height).
            float k = Mathf.Clamp(ground.footprintScale, 0.05f, 1f);
            Vector3 mid = (min + max) * 0.5f, half = (max - min) * 0.5f;
            type.HasBox = true;
            type.BoxMin = new Vector3(mid.x - half.x * k, min.y, mid.z - half.z * k);
            type.BoxMax = new Vector3(mid.x + half.x * k, max.y, mid.z + half.z * k);
            type.Radius = BoxRadius(type.BoxMin, type.BoxMax, rootScale);
        }
        else
        {
            type.Radius = ground.footprint == FootprintSource.CustomRadius ? Mathf.Max(0.05f, ground.customRadius) : 0.5f;
        }
        type.SizeRadius = type.Shape.TryGetSizeBox(out Vector3 sizeMin, out Vector3 sizeMax) ? Mathf.Max(type.Radius, BoxRadius(sizeMin, sizeMax, rootScale)) : type.Radius;
        float maxScale = Mathf.Max(0.01f, Mathf.Max(def.scaleRange.x, def.scaleRange.y));
        type.MaxScale = maxScale;

        // Spacing and candidate density.
        type.HardSpacing = def.minSpacing > 0f ? def.minSpacing : Mathf.Max(0.5f, 1.8f * type.SizeRadius * maxScale);
        type.CandidateCell = Mathf.Max(0.5f, type.HardSpacing * 0.7f);
        type.ChancePerSquareUnit = Mathf.Max(0f, def.probabilityToSpawn) * 0.01f;
        type.MaxPerChunk = def.hasMaxNumberOfObjects ? Mathf.Max(0, def.maxNumberOfThisObject) : int.MaxValue;

        // Clusters: about clusterCount per chunk area.
        type.Clustered = def.isClusterable && def.clusterCount > 0 && def.clusterRadius > 0f;
        if (type.Clustered)
        {
            type.ClusterCell = Mathf.Max(def.clusterRadius, plan.ChunkSpan / Mathf.Sqrt(def.clusterCount));
            type.ClusterRadius = def.clusterRadius;
            type.InsideDensity = Mathf.Max(0f, def.clustering.insideDensity);
            if (def.clustering.desiredClusterSize > 0 && type.ChancePerSquareUnit > 0f)
            {
                // Expected objects in a cluster ~ chance x inside density x (area x 1/3: the falloff's average).
                float area = Mathf.PI * def.clusterRadius * def.clusterRadius / 3f;
                type.InsideDensity = def.clustering.desiredClusterSize / Mathf.Max(1e-6f, type.ChancePerSquareUnit * area);
            }
            type.OutsideDensity = Mathf.Clamp01(def.clustering.outsideDensity);
        }

        // Relationship reach of this type's own rules (for the margin of its possible spots across borders).
        type.Margin = Mathf.Min(MaxMargin, Mathf.Max(type.HardSpacing, Mathf.Max(def.spacing.softSpacing, def.clustering.growthRadius)));
        CompileBody(plan, type);
        return type;
    }

    /// <summary>The room the type keeps free of other types (see <see cref="PlacementType.Body"/>).</summary>
    private static void CompileBody(PlacementPlan plan, PlacementType type)
    {
        BiomeObject def = type.Def;
        float clearance = Mathf.Max(0f, def.spacing.clearance);
        type.ExtraRoom = Mathf.Max(0f, def.spacing.extraRoom);
        if (plan.KeepApart <= 0f || (clearance <= 0f && type.ExtraRoom <= 0f))
            return;

        PrefabShape shape = type.Shape;
        var body = new float[PrefabShape.OutlineSlices];
        float bottom, height;
        if (def.orientation.mode == OrientationMode.FullyRandom && shape.TryGetSizeBox(out Vector3 min, out Vector3 max))
        {
            // Turned any way it likes: a ball of about its size.
            Vector3 half = Vector3.Scale((max - min) * 0.5f, shape.RootScale);
            float widest = Mathf.Max(Mathf.Abs(half.x), Mathf.Max(Mathf.Abs(half.y), Mathf.Abs(half.z)));
            float reach = 0.5f * (widest + half.magnitude);
            for (int i = 0; i < body.Length; i++)
                body[i] = reach;
            bottom = 0f;
            height = Mathf.Max(0.02f, 2f * reach);
        }
        else if (shape.Outline != null)
        {
            // The outline is measured around the middle of the object's base; what is put on the spot is the middle of its footprint.
            Vector2 axis = new Vector2(shape.OutlineX * shape.RootScale.x, shape.OutlineZ * shape.RootScale.z);
            Vector2 middle = type.HasBox
                ? new Vector2((type.BoxMin.x + type.BoxMax.x) * 0.5f * shape.RootScale.x, (type.BoxMin.z + type.BoxMax.z) * 0.5f * shape.RootScale.z)
                : Vector2.zero;
            float aside = Vector2.Distance(axis, middle);
            for (int i = 0; i < body.Length; i++)
                body[i] = shape.Outline[i] < 0f ? -1f : shape.Outline[i] + aside;
            bottom = shape.OutlineBottom - AnchorHeight(type) * shape.RootScale.y;
            height = shape.OutlineTop - shape.OutlineBottom;
        }
        else
        {
            for (int i = 0; i < body.Length; i++)
                body[i] = type.Radius;
            bottom = 0f;
            height = Mathf.Max(0.02f, 2f * type.Radius);
        }
        // A footprint given by hand is meant to be free ground.
        if (def.ground.footprint == FootprintSource.CustomRadius)
            body[0] = Mathf.Max(body[0], type.Radius);

        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] < 0f)
                continue;
            body[i] *= clearance;
            type.BodyReach = Mathf.Max(type.BodyReach, body[i]);
        }
        type.Body = body;
        type.BodyBottom = bottom;
        type.BodySlice = height / body.Length;
        const float headHeight = 2f;
        for (int i = 0; i < body.Length && (i == 0 || i * type.BodySlice < headHeight); i++)
            type.LowReach = Mathf.Max(type.LowReach, body[i]);
        bool floats = def.water.placement == WaterPlacement.InWater && def.water.heightInWater == WaterHeightMode.OnSurface;
        type.BodyLift = def.ground.verticalOffset - (floats ? 0f : Mathf.Max(0f, def.ground.sinkDepth));
        if (def.minSpacing > 0f)
            type.BodyCap = Mathf.Max(def.minSpacing * 0.5f, type.Radius * type.MaxScale);
    }

    /// <summary>The height that touches the ground, in the object's own space (before its scale).</summary>
    internal static float AnchorHeight(PlacementType type)
    {
        switch (type.Def.ground.anchor)
        {
            case GroundAnchor.Pivot: return 0f;
            case GroundAnchor.CustomHeight: return type.Def.ground.anchorHeight;
            default: return type.HasBox ? type.BoxMin.y : 0f;
        }
    }

    /// <summary>
    /// How far beyond a chunk each type's objects can be in the way of the types placed after it: as far as the two reach
    /// together.
    /// </summary>
    private static void FindBodyMargins(PlacementPlan plan)
    {
        float laterReach = -1f, laterRoom = 0f;
        for (int k = plan.Types.Length - 1; k >= 0; k--)
        {
            PlacementType type = plan.Types[k];
            if (type.Body == null)
                continue;
            float reach = Mathf.Min(type.BodyCap, type.BodyReach * type.MaxScale);
            if (laterReach >= 0f)
                type.BodyMargin = Mathf.Min(MaxMargin, plan.KeepApart * (reach + laterReach) + Mathf.Max(type.ExtraRoom, laterRoom));
            laterReach = Mathf.Max(laterReach, reach);
            laterRoom = Mathf.Max(laterRoom, type.ExtraRoom);
        }
    }

    /// <summary>Distance from the pivot to the farthest corner of a box seen from above (world units at scale 1).</summary>
    private static float BoxRadius(Vector3 min, Vector3 max, Vector3 rootScale)
    {
        float halfX = Mathf.Max(Mathf.Abs(min.x), Mathf.Abs(max.x)) * Mathf.Abs(rootScale.x);
        float halfZ = Mathf.Max(Mathf.Abs(min.z), Mathf.Abs(max.z)) * Mathf.Abs(rootScale.z);
        return Mathf.Sqrt(halfX * halfX + halfZ * halfZ);
    }

    /// <summary>
    /// Orders the types so each is placed after the types its relationships check (and before the types it
    /// prevents), then records each relationship on the type that enforces it.
    /// </summary>
    private static void ResolveRelationsAndOrder(PlacementPlan plan, List<PlacementType> types)
    {
        var byTag = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < types.Count; i++)
        {
            if (!byTag.TryGetValue(types[i].Tag, out var list))
                byTag[types[i].Tag] = list = new List<int>();
            list.Add(i);
        }

        // Edges: "before -> after".
        var after = new List<int>[types.Count];
        var incoming = new int[types.Count];
        for (int i = 0; i < types.Count; i++)
            after[i] = new List<int>();
        for (int i = 0; i < types.Count; i++)
        {
            foreach (ObjectRelation rule in types[i].Def.relations)
            {
                if (rule == null || string.IsNullOrEmpty(rule.otherTag) || rule.radius <= 0f)
                    continue;
                if (!byTag.TryGetValue(rule.otherTag, out var others))
                {
                    plan.Warnings.Add($"{types[i].Tag}: no object has the tag '{rule.otherTag}' - that relationship does nothing.");
                    continue;
                }
                foreach (int o in others)
                {
                    if (o == i)
                        continue;
                    int before = rule.kind == RelationKind.PreventsNearby ? i : o;
                    int later = rule.kind == RelationKind.PreventsNearby ? o : i;
                    if (!after[before].Contains(later))
                    {
                        after[before].Add(later);
                        incoming[later]++;
                    }
                }
            }
        }

        // Kahn's topological order; among the ready types (and to break cycles): landmarks first, then higher
        // Placement Priority, then larger footprints, then list order.
        var order = new List<int>(types.Count);
        var done = new bool[types.Count];
        Comparison<int> better = (a, b) =>
        {
            if (types[a].Landmark != types[b].Landmark) return types[a].Landmark ? -1 : 1;
            int p = types[b].Def.placementPriority.CompareTo(types[a].Def.placementPriority);
            if (p != 0) return p;
            int r = types[b].SizeRadius.CompareTo(types[a].SizeRadius);
            return r != 0 ? r : a.CompareTo(b);
        };
        while (order.Count < types.Count)
        {
            int pick = -1;
            for (int i = 0; i < types.Count; i++)
                if (!done[i] && incoming[i] == 0 && (pick < 0 || better(i, pick) < 0))
                    pick = i;
            if (pick < 0)
            {
                // A cycle: take the best remaining type anyway. Rules that keep things apart (trees that stay away from each
                // other, for example) work in either order; one that does not is reported below.
                for (int i = 0; i < types.Count; i++)
                    if (!done[i] && (pick < 0 || better(i, pick) < 0))
                        pick = i;
            }
            done[pick] = true;
            order.Add(pick);
            foreach (int next in after[pick])
                incoming[next]--;
        }

        var position = new int[types.Count];
        for (int k = 0; k < order.Count; k++)
            position[order[k]] = k;

        // Record each rule on the type placed later (which checks against the earlier one).
        for (int i = 0; i < types.Count; i++)
        {
            foreach (ObjectRelation rule in types[i].Def.relations)
            {
                if (rule == null || string.IsNullOrEmpty(rule.otherTag) || rule.radius <= 0f || !byTag.TryGetValue(rule.otherTag, out var others))
                    continue;
                float radius = Mathf.Min(rule.radius, MaxMargin);
                foreach (int o in others)
                {
                    if (o == i)
                    {
                        // A rule against its own tag is spacing between copies.
                        if (rule.kind == RelationKind.CannotSpawnNear || rule.kind == RelationKind.PreventsNearby)
                            types[i].HardSpacing = Mathf.Max(types[i].HardSpacing, radius);
                        continue;
                    }

                    bool subjectLater = position[i] > position[o];
                    switch (rule.kind)
                    {
                        case RelationKind.CannotSpawnNear:
                        case RelationKind.PreventsNearby:
                            // Symmetric in effect: whichever is placed later stays out of the other's radius.
                            AddCheck(types, subjectLater ? i : o, subjectLater ? o : i, RelationKind.CannotSpawnNear, radius, 1f);
                            break;
                        case RelationKind.Avoids:
                            if (subjectLater) AddCheck(types, i, o, RelationKind.Avoids, radius, rule.strength);
                            else AddCheck(types, o, i, RelationKind.Avoids, radius, rule.strength);
                            break;
                        case RelationKind.AttractedTo:
                        case RelationKind.RequiresNearby:
                            if (subjectLater)
                            {
                                AddCheck(types, i, o, rule.kind, radius, rule.strength);
                            }
                            else
                            {
                                string note = $"Relationships around '{types[i].Tag}' form a loop: '{rule.otherTag}' is placed after it, so its '{rule.kind}' can't be applied.";
                                types[i].Notes.Add(note);
                                if (!plan.Warnings.Contains(note))
                                    plan.Warnings.Add(note);
                            }
                            break;
                    }
                }
            }
        }

        foreach (PlacementType t in types)
        {
            foreach (RelationCheck check in t.Checks)
            {
                if (check.Kind == RelationKind.AttractedTo)
                    t.MaxBoost += MaxAttraction * check.Strength;
                foreach (int o in check.Others)
                    types[o].Margin = Mathf.Min(MaxMargin, Mathf.Max(types[o].Margin, check.Radius));
            }
            t.Margin = Mathf.Min(MaxMargin, Mathf.Max(t.Margin, t.HardSpacing));
        }

        plan.Types = new PlacementType[types.Count];
        for (int k = 0; k < order.Count; k++)
        {
            plan.Types[k] = types[order[k]];
            plan.Types[k].Index = k;
        }
        // Checks refer to list indices; remap them to plan order.
        foreach (PlacementType t in plan.Types)
        {
            for (int c = 0; c < t.Checks.Count; c++)
            {
                RelationCheck check = t.Checks[c];
                var remapped = new int[check.Others.Length];
                for (int k = 0; k < remapped.Length; k++)
                    remapped[k] = position[check.Others[k]];
                check.Others = remapped;
                t.Checks[c] = check;
            }
        }
    }

    private static void AddCheck(List<PlacementType> types, int checker, int other, RelationKind kind, float radius, float strength)
    {
        List<RelationCheck> checks = types[checker].Checks;
        for (int c = 0; c < checks.Count; c++)
        {
            if (checks[c].Kind == kind && Mathf.Approximately(checks[c].Radius, radius) && Mathf.Approximately(checks[c].Strength, strength))
            {
                var merged = new int[checks[c].Others.Length + 1];
                Array.Copy(checks[c].Others, merged, checks[c].Others.Length);
                merged[merged.Length - 1] = other;
                RelationCheck updated = checks[c];
                updated.Others = merged;
                checks[c] = updated;
                return;
            }
        }
        checks.Add(new RelationCheck { Kind = kind, Others = new[] { other }, Radius = radius, Strength = strength });
    }
}
