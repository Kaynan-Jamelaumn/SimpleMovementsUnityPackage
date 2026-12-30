#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// A small world for the Edit Mode tests of the terrain generator: a generator with the biomes and settings a test asks
/// for, simple prefabs of a known size, and chunks made and populated the way the game does it, without a scene.
/// </summary>
internal sealed class GeneratedWorld : IDisposable
{
    public readonly TerrainGenerator Generator;
    private readonly List<Object> made = new List<Object>();
    private readonly List<BiomeInstance> biomes = new List<BiomeInstance>();
    private readonly Dictionary<Vector2Int, ObjectPlacementEngine.ChunkInput> chunks = new Dictionary<Vector2Int, ObjectPlacementEngine.ChunkInput>();
    private readonly Dictionary<Vector2Int, LoadedTerrain.Chunk> loaded = new Dictionary<Vector2Int, LoadedTerrain.Chunk>();
    private bool workers;
    private WaterLooks looks;

    /// <summary>A world of dry, gently rolling land (no water, erosion or volcanoes until a test switches them on).</summary>
    public GeneratedWorld(int seed = 7, TerrainSize size = TerrainSize.Medium)
    {
        Forget();
        var holder = Keep(new GameObject("Generated World (test)"));
        Generator = holder.AddComponent<TerrainGenerator>();
        Generator.VoronoiSeed = seed;
        Set("terrainSize", size);
        Set("levelOfDetail", 1);
        Set("enableWater", false);
        foreach (string slot in new[] { "waterMaterial", "oceanMaterial", "lakeMaterial", "pondMaterial", "riverMaterial", "waterfallMaterial" })
            Set(slot, null);
        Set("enableErosion", false);
        Set("enableVolcanoes", false);
    }

    public void Dispose()
    {
        // (A generator that never woke up is not told that it goes away either.)
        if (workers)
            Generator.WorkerPool.Dispose();
        foreach (Object item in made)
            if (item != null)
                Object.DestroyImmediate(item);
        PrefabShapeCache.Clear();
        PlacementFeatures.Clear();
        LoadedTerrain.Clear();
        WorldAreas.Clear();
        Forget();
    }

    /// <summary>Starts over with the next chunk. (The layout of a world is kept until then: the game forgets it when a generator wakes up.)</summary>
    private void Forget()
    {
        chunks.Clear();
        loaded.Clear();
        looks?.Release();
        looks = null;
        VoronoiBiomeGenerator.ClearCache();
        WaterGenerator.ClearCaches();
    }

    /// <summary>An object the test made; destroyed with the world.</summary>
    public T Keep<T>(T item) where T : Object
    {
        made.Add(item);
        return item;
    }

    /// <summary>Sets one of the generator's settings, as the inspector would.</summary>
    public GeneratedWorld Set(string field, object value)
    {
        FieldInfo info = typeof(TerrainGenerator).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (info == null)
            throw new ArgumentException("TerrainGenerator has no field " + field);
        info.SetValue(Generator, value);
        Forget();
        return this;
    }

    /// <summary>Many ponds, and no other water. (Biomes need a <see cref="Biome.pondLikelihood"/> of 3 for one in nearly every cell.)</summary>
    public GeneratedWorld WithPonds() =>
        Set("enableWater", true).Set("enableOceans", false).Set("enableRivers", false).Set("enableLakes", false)
            .Set("pondSpacing", 60f).Set("pondChance", 1f).Set("pondMinRadius", 10f).Set("pondMaxRadius", 16f).Set("pondMaxSiteSlope", 0.9f);

    /// <summary>A look of the custom water system: waves of this height and length, and foam this wide at the shore (metres).</summary>
    public Material Water(string name, float waves = 0.5f, float length = 16f, float foam = 2f)
    {
        var look = Keep(new Material(Shader.Find("SimpleMovements/Anime Water")));
        look.name = name;
        look.SetFloat("_WaveHeight", waves);
        look.SetFloat("_WaveLength", length);
        look.SetFloat("_WaveSpeed", 1f);
        look.SetFloat("_WaveSharpness", 0.8f);
        look.SetFloat("_WaveDirection", 20f);
        look.SetFloat("_WaveFade", 1f);
        look.SetFloat("_WaveChaos", 1f);
        look.SetFloat("_Swell", 0.03f);
        look.SetFloat("_FoamWidth", foam);
        for (int i = 0; i < WaveVariation.Count; i++)
        {
            WaveVariation.Pack(WaveVariation.Default((WaveKind)i), out Vector4 a, out Vector4 b);
            look.SetVector("_Wave" + (i + 1) + "A", a);
            look.SetVector("_Wave" + (i + 1) + "B", b);
        }
        return look;
    }

    /// <summary>How the water of this world looks: with the materials and settings it has now.</summary>
    public WaterLooks Looks => looks ?? (looks = new WaterLooks(Generator));

    // ------------------------------------------------------------------ biomes and what grows in them

    /// <summary>Adds a biome of low, wide hills.</summary>
    public BiomeInstance AddBiome(string name, float amplitude = 6f, float frequency = 1f)
    {
        var biome = Keep(ScriptableObject.CreateInstance<Biome>());
        biome.name = name;
        biome.minHeight = 0f;
        biome.maxHeight = 40f;
        biome.amplitude = amplitude;
        biome.frequency = frequency;
        biome.persistence = 0.3f;
        biome.baseElevation = 10f;
        var instance = new BiomeInstance { BiomePrefab = biome };
        instance.pattern.clearings = 0f;
        instance.pattern.patchiness = 0f;
        biomes.Add(instance);
        Set("biomeDefinitions", biomes.ToArray());
        return instance;
    }

    /// <summary>Lists an object in a biome: spread evenly (no clusters, no noise) unless <paramref name="with"/> says otherwise.</summary>
    public BiomeObject Add(BiomeInstance biome, GameObject prefab, float chance, Action<BiomeObject> with = null)
    {
        var def = new BiomeObject { terrainObject = prefab, probabilityToSpawn = chance, isClusterable = false, biomeCenterPreference = 0f };
        def.densityNoise.enabled = false;
        with?.Invoke(def);
        biome.runtimeObjects.Add(def);
        Forget();
        return def;
    }

    /// <summary>Lets a kind of grass grow in a biome: evenly, up to its borders, unless <paramref name="with"/> says otherwise.</summary>
    public GroundCover AddCover(BiomeInstance biome, GrassType type, float density = 8f, Action<GroundCover> with = null)
    {
        var cover = new GroundCover { name = type.name, density = density, patchiness = 0f };
        cover.kinds.Add(new GroundCoverKind { type = type });
        with?.Invoke(cover);
        biome.groundCover.Add(cover);
        Forget();
        return cover;
    }

    /// <summary>A kind of grass: a tuft of one blade.</summary>
    public GrassType Grass(string name, float height = 0.4f)
    {
        var type = Keep(ScriptableObject.CreateInstance<GrassType>());
        type.name = name;
        type.material = Keep(new Material(Shader.Find("SimpleMovements/Grass")));
        type.SetShape(new[] { new Vector3(-0.05f, 0f, 0f), new Vector3(0.05f, 0f, 0f), new Vector3(0f, height, 0f) }, null, new[] { 0, 2, 1 }, "", 1f);
        return type;
    }

    // ------------------------------------------------------------------ prefabs of a known shape

    /// <summary>A round post: a rock, a bush, a barrel - <paramref name="radius"/> wide all the way up.</summary>
    public GameObject Post(string name, float radius, float height) => Lathe(name, (0f, radius), (height, radius));

    /// <summary>A tree: a thin trunk, and a crown that starts above it.</summary>
    public GameObject Tree(string name, float trunk, float crown, float crownFrom, float height) =>
        Lathe(name, (0f, trunk), (crownFrom, trunk), (crownFrom, crown), (height, crown));

    /// <summary>A kind of painted tree: a trunk with a capsule as its collider, and a ball of leaves on top.</summary>
    public TreeKind Kind(string name, float trunk = 0.25f, float crown = 1.5f, float height = 5f, bool collider = true)
    {
        var kind = Keep(ScriptableObject.CreateInstance<TreeKind>());
        kind.name = name;
        kind.materials = new[] { Keep(new Material(Shader.Find("SimpleMovements/Tree"))), Keep(new Material(Shader.Find("SimpleMovements/Tree"))) };
        Model(kind, trunk, crown, height, collider);
        return kind;
    }

    /// <summary>Gives a kind of painted tree another shape.</summary>
    public static void Model(TreeKind kind, float trunk, float crown, float height, bool collider = true)
    {
        var points = new List<Vector3>();
        var wood = new List<int>();
        var leaves = new List<int>();
        Turn(points, wood, (0f, trunk), (height - crown, trunk));
        var ball = new (float, float)[9];
        for (int i = 0; i < ball.Length; i++)
        {
            float a = Mathf.Lerp(0.1f, Mathf.PI - 0.1f, i / (ball.Length - 1f));
            ball[i] = (height - crown - Mathf.Cos(a) * crown, Mathf.Sin(a) * crown);
        }
        Turn(points, leaves, ball);
        var source = new TreeSource
        {
            Positions = new float[points.Count * 3],
            Parts = new[]
            {
                new TreeSource.Part { Triangles = wood.ToArray(), Role = TreeRole.Wood, Opaque = true },
                new TreeSource.Part { Triangles = leaves.ToArray(), Role = TreeRole.Leaves, Opaque = true },
            },
        };
        for (int i = 0; i < points.Count; i++)
            for (int k = 0; k < 3; k++)
                source.Positions[i * 3 + k] = points[i][k];

        var shape = new TreeShape { form = TreeShape.Form.Capsule, centre = new Vector3(0f, height * 0.4f, 0f), radius = trunk, height = height * 0.8f, direction = 1 };
        kind.SetShape(TreeModel.Build(source), new TreeKind.Extras
        {
            Shapes = collider ? new[] { shape } : new TreeShape[0],
            Turn = Quaternion.identity,
            Scale = Vector3.one,
            WoodTriangles = 200,
        });
    }

    /// <summary>Lets a kind of painted tree grow in a biome, like <see cref="Add(BiomeInstance, GameObject, float, Action{BiomeObject})"/>.</summary>
    public BiomeObject Add(BiomeInstance biome, TreeKind kind, float chance, Action<BiomeObject> with = null) =>
        Add(biome, (GameObject)null, chance, def =>
        {
            def.drawnAs = PlacedObjectDrawing.PaintedTree;
            def.treeKind = kind;
            with?.Invoke(def);
        });

    /// <summary>A round shape with the given radius at each height, closed at both ends.</summary>
    public GameObject Lathe(string name, params (float y, float radius)[] rings)
    {
        var points = new List<Vector3>();
        var triangles = new List<int>();
        Turn(points, triangles, rings);
        return FromMesh(name, points, triangles);
    }

    private static void Turn(List<Vector3> points, List<int> triangles, params (float y, float radius)[] rings)
    {
        const int sides = 16;
        int first = points.Count;
        foreach ((float y, float radius) in rings)
            for (int i = 0; i < sides; i++)
                points.Add(new Vector3(Mathf.Cos(i * 2f * Mathf.PI / sides) * radius, y, Mathf.Sin(i * 2f * Mathf.PI / sides) * radius));
        for (int r = 0; r + 1 < rings.Length; r++)
        {
            for (int i = 0; i < sides; i++)
            {
                int a = first + r * sides + i, b = first + r * sides + (i + 1) % sides;
                triangles.AddRange(new[] { a, a + sides, b, b, a + sides, b + sides });
            }
        }
        int bottom = points.Count;
        points.Add(new Vector3(0f, rings[0].y, 0f));
        points.Add(new Vector3(0f, rings[rings.Length - 1].y, 0f));
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides, top = first + (rings.Length - 1) * sides;
            triangles.AddRange(new[] { bottom, first + i, first + j, bottom + 1, top + j, top + i });
        }
    }

    public GameObject FromMesh(string name, List<Vector3> points, List<int> triangles)
    {
        var mesh = Keep(new Mesh { name = name });
        mesh.SetVertices(points);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        var prefab = Keep(new GameObject(name));
        prefab.AddComponent<MeshFilter>().sharedMesh = mesh;
        prefab.AddComponent<MeshRenderer>();
        return prefab;
    }

    // ------------------------------------------------------------------ chunks

    /// <summary>A chunk's terrain, water and biomes, made once by the generator's own code.</summary>
    public ObjectPlacementEngine.ChunkInput Chunk(int x, int z)
    {
        var key = new Vector2Int(x, z);
        if (chunks.TryGetValue(key, out ObjectPlacementEngine.ChunkInput input))
            return input;
        if (chunks.Count == 0)
            Refresh();
        int span = Generator.ChunkSize - 1;
        var offset = new Vector2(x * span, z * span);
        float[,] heights = HeightGenerator.GenerateHeightMap(Generator, offset, true, out _, out WaterMapData water, out PlacementFields fields, Generator.EnableWater ? Looks : null);
        return chunks[key] = new ObjectPlacementEngine.ChunkInput
        {
            OriginX = x * span,
            OriginY = z * span,
            Span = span,
            HeightMap = heights,
            BiomeMap = Generator.GenerateBiomeMap(offset, heights),
            Water = water,
            Fields = fields,
            LodFactor = Generator.LevelOfDetail > 0 ? Generator.LevelOfDetail * 2 : 1,
        };
    }

    /// <summary>A chunk's water mesh, null where it has no water. <paramref name="plain"/>: without what the custom water system wants to have.</summary>
    public WaterMeshData WaterMesh(int x, int z, bool plain = false)
    {
        ObjectPlacementEngine.ChunkInput chunk = Chunk(x, z);
        return MeshGenerator.GenerateWaterMesh(Generator, chunk.HeightMap, chunk.Water, Generator.LevelOfDetail, new Vector2(chunk.OriginX, chunk.OriginY), plain ? null : Looks);
    }

    /// <summary>Applies changed rules (chunks stay as they are).</summary>
    public PlacementPlan Refresh()
    {
        Generator.RefreshGenerationCaches();
        return Generator.GetPlacementPlan();
    }

    public PlacementResult Place(int x, int z)
    {
        ObjectPlacementEngine.ChunkInput chunk = Chunk(x, z);   // (the first chunk refreshes the plan)
        return ObjectPlacementEngine.Place(Generator.GetPlacementPlan(), chunk);
    }

    /// <summary>A chunk with its objects decided, as the game keeps it while it is loaded (see <see cref="LoadedTerrain"/>).</summary>
    public LoadedTerrain.Chunk Loaded(int x, int z)
    {
        var key = new Vector2Int(x, z);
        if (loaded.TryGetValue(key, out LoadedTerrain.Chunk chunk))
            return chunk;
        ObjectPlacementEngine.ChunkInput input = Chunk(x, z);
        PlacementResult placed = Place(x, z);
        return loaded[key] = new LoadedTerrain.Chunk
        {
            Coord = key,
            OriginX = input.OriginX,
            OriginZ = input.OriginY,
            Span = input.Span,
            LodFactor = input.LodFactor,
            Heights = input.HeightMap,
            Water = input.Water,
            Drawn = Generator.EnableWater && Looks.IsDetailed ? WaterMesh(x, z)?.Drawn : null,
            Biomes = input.BiomeMap,
            Placements = placed,
            Plan = placed.Plan,
        };
    }

    /// <summary>The generator will use its worker threads: they stop with the world.</summary>
    public GeneratedWorld WithWorkers()
    {
        workers = true;
        return this;
    }

    /// <summary>The objects of a block of chunks, from (0, 0) up to (<paramref name="side"/> - 1, side - 1).</summary>
    public List<ObjectPlacement> PlaceBlock(int side)
    {
        var all = new List<ObjectPlacement>();
        for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
                all.AddRange(Place(x, z).Objects);
        return all;
    }
}
#endif
