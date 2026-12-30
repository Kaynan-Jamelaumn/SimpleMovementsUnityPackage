#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>Oceans, lakes, ponds and rivers of the generated terrain with looks of the custom water system.</summary>
public class GeneratedWaterTests
{
    private const float Level = 5f;

    private GeneratedWorld world;
    private int free;

    [SetUp]
    public void SetUp()
    {
        free = WaterWaveTable.Free;
        world = null;
    }

    [TearDown]
    public void TearDown()
    {
        world?.Dispose();
        Assert.That(WaterWaveTable.Free, Is.EqualTo(free), "the world gives its places in the wave table back");
    }

    // ------------------------------------------------------------------ worlds and maps

    /// <summary>A world with every kind of water, each with its own look of the custom water system.</summary>
    private GeneratedWorld Coast(int levelOfDetail)
    {
        world = new GeneratedWorld(11);
        world.Set("levelOfDetail", levelOfDetail).Set("enableWater", true).Set("spawnLandRadius", 0f).Set("oceanThreshold", -0.25f).Set("continentScaleMultiplier", 4f)
            .Set("lakeSpacing", 420f).Set("lakeChance", 1f).Set("riverSpacing", 500f).Set("riverChance", 1f).Set("riverMinLength", 150f).Set("riverMaxLength", 700f).Set("riverMinSpringElevation", 2f)
            .Set("pondSpacing", 200f).Set("pondChance", 1f);
        world.Set("oceanMaterial", world.Water("Ocean", 1.3f, 34f, 7f)).Set("lakeMaterial", world.Water("Lake", 0.4f, 13f, 1.6f)).Set("riverMaterial", world.Water("River", 0.08f, 3.2f, 0.55f));
        Biome hills = world.AddBiome("Hills", 14f).BiomePrefab;
        hills.landform = LandformType.Hills;   // (the same hills on every machine and in every version of Unity)
        hills.lakeLikelihood = hills.pondLikelihood = hills.riverSpringLikelihood = 3f;
        return world;
    }

    /// <summary>A generator for chunks of 60 x 60 cells whose ground and water a test makes itself; the looks have waves of 16 m and 2 m of foam.</summary>
    private GeneratedWorld ByHand(int levelOfDetail = 6)
    {
        world = new GeneratedWorld(1, TerrainSize.Small);
        world.Set("levelOfDetail", levelOfDetail).Set("enableWater", true);
        world.Set("oceanMaterial", world.Water("Ocean")).Set("lakeMaterial", world.Water("Lake")).Set("riverMaterial", world.Water("River"));
        return world;
    }

    /// <summary>A chunk of 60 x 60 cells.</summary>
    /// <param name="ground">Height of the ground at a cell.</param>
    /// <param name="water">Kind of water at a cell; it lies at <paramref name="level"/>.</param>
    private static WaterMapData Map(float[,] heights, Func<int, int, float> ground, Func<int, int, WaterBodyType> water, Func<int, int, float> level = null)
    {
        int size = heights.GetLength(0);
        WaterMapData map = WaterMapData.CreateDry(size);
        int wet = 0;
        float bed = float.MaxValue, highest = float.MinValue;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                heights[x, y] = ground(x, y);
                map.Type[x, y] = water(x, y);
                float surface = level != null ? level(x, y) : Level;
                map.ShoreLevel[x, y] = surface;
                if (map.Type[x, y] == WaterBodyType.None)
                    continue;
                map.Surface[x, y] = surface;
                wet++;
                bed = Mathf.Min(bed, heights[x, y]);
                highest = Mathf.Max(highest, surface);
            }
        map.SetSummary(wet, bed, highest, false);
        return map;
    }

    private WaterMeshData Mesh(float[,] heights, WaterMapData map, bool plain = false) =>
        MeshGenerator.GenerateWaterMesh(world.Generator, heights, map, world.Generator.LevelOfDetail, Vector2.zero, plain ? null : world.Looks);

    /// <summary>The points of one look of a mesh.</summary>
    private static List<int> PointsOf(WaterMeshData mesh, WaterBodyType type)
    {
        int submesh = Array.FindIndex(mesh.LookNumbers, n => mesh.Looks.All[n].Type == type);
        return submesh < 0 ? new List<int>() : mesh.submeshTriangles[submesh].Distinct().ToList();
    }

    // ------------------------------------------------------------------ the surface

    [TestCase(1)]
    [TestCase(6)]
    public void NeighbouringChunksFitTogether(int levelOfDetail)
    {
        Coast(levelOfDetail);
        int span = world.Generator.ChunkSize - 1, compared = 0;
        var kinds = new HashSet<WaterBodyType>();
        // Nine chunks and those next to them; more where little water, or only one kind of it, crosses the borders of these.
        for (int ring = 0; ring <= 1 || (ring <= 4 && (kinds.Count < 2 || compared <= 200)); ring++)
            for (int z = -ring; z <= ring; z++)
                for (int x = -ring; x <= ring; x++)
                {
                    if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) < ring)
                        continue;
                    foreach (Vector2Int step in new[] { new Vector2Int(1, 0), new Vector2Int(0, 1) })
                    {
                        WaterMeshData one = world.WaterMesh(x, z), other = world.WaterMesh(x + step.x, z + step.y);
                        if (one == null || other == null)
                            continue;
                        Dictionary<(float, int), int> mine = OnBorder(one, step.x == 1, span), theirs = OnBorder(other, step.x == 1, 0f);
                        foreach (KeyValuePair<(float, int), int> point in mine)
                        {
                            if (!theirs.TryGetValue(point.Key, out int j))
                                continue;
                            int i = point.Value;
                            string where = $"chunk ({x}, {z}) towards {step}, {point.Key.Item1} along the border";
                            Assert.That(other.vertices[j].y, Is.EqualTo(one.vertices[i].y), "height, " + where);
                            Assert.That(((Vector4)other.colors[j] - (Vector4)one.colors[i]).magnitude, Is.LessThan(1e-4f), $"how much it falls, how much of it is missing, share of the waves: {one.colors[i]} and {other.colors[j]}, " + where);
                            Assert.That((other.basin[j] - one.basin[i]).magnitude, Is.LessThan(1e-3f), $"depth, shore, size, spacing: {one.basin[i]} and {other.basin[j]}, " + where);
                            kinds.Add(one.Looks.All[point.Key.Item2].Type);
                            compared++;
                        }
                    }
                }
        Assert.That(compared, Is.GreaterThan(200), "enough water crosses the borders");
        Assert.That(kinds.Count, Is.GreaterThanOrEqualTo(2), "of more than one kind");
    }

    /// <summary>The points on a border, by their place along it and the number of their look.</summary>
    private static Dictionary<(float, int), int> OnBorder(WaterMeshData mesh, bool alongZ, float at)
    {
        var found = new Dictionary<(float, int), int>();
        for (int s = 0; s < mesh.LookNumbers.Length; s++)
            foreach (int i in mesh.submeshTriangles[s])
                if ((alongZ ? mesh.vertices[i].x : mesh.vertices[i].z) == at)
                    found[(alongZ ? mesh.vertices[i].z : mesh.vertices[i].x, mesh.LookNumbers[s])] = i;
        return found;
    }

    [TestCase(1)]
    [TestCase(6)]
    public void TheSurfaceStaysWhatItWas(int levelOfDetail)
    {
        Coast(levelOfDetail);
        int places = 0;
        for (int z = -1; z <= 0; z++)
            for (int x = -1; x <= 0; x++)
            {
                ObjectPlacementEngine.ChunkInput chunk = world.Chunk(x, z);
                WaterMeshData mesh = world.WaterMesh(x, z), plain = world.WaterMesh(x, z, true);
                Assert.That(mesh == null, Is.EqualTo(plain == null));
                if (mesh == null)
                    continue;

                var covered = new bool[chunk.Span, chunk.Span];
                for (int s = 0; s < mesh.LookNumbers.Length; s++)
                {
                    int spacing = mesh.Looks.All[mesh.LookNumbers[s]].Spacing;
                    List<int> triangles = mesh.submeshTriangles[s];
                    for (int t = 0; t < triangles.Count; t += 3)
                    {
                        Vector3 v = (mesh.vertices[triangles[t]] + mesh.vertices[triangles[t + 1]] + mesh.vertices[triangles[t + 2]]) / 3f;
                        float still = MeshGenerator.WaterHeight(chunk.HeightMap, chunk.Water, chunk.LodFactor, v.x, v.z);
                        if (float.IsNaN(still))   // (the sea goes on a little way under the beach, for when it rises)
                            Assert.That(v.y, Is.LessThan(GroundAt(chunk, v.x, v.z) + 1e-3f), $"height at {v}: hidden in the ground");
                        else
                            Assert.That(v.y - still, Is.InRange(-2e-3f, 0.021f), $"height at {v}: as it was, or a hair above another water");
                    }
                    // One look only goes on over another where it lets it show through: in whole squares of the terrain.
                    var ending = new HashSet<(int, int)>();
                    for (int t = 0; t < triangles.Count; t += 6) // two for every square
                        if (Enumerable.Range(t, 6).Any(k => mesh.colors[triangles[k]].b > 0f))
                            ending.Add(OfTerrain(mesh.vertices[triangles[t]]));
                    for (int t = 0; t < triangles.Count; t += 6)
                    {
                        Vector3 corner = mesh.vertices[triangles[t]];
                        bool ends = ending.Contains(OfTerrain(corner));
                        for (int j = 0; j < spacing; j++)
                            for (int i = 0; i < spacing; i++)
                            {
                                Assert.That(covered[(int)corner.x + i, (int)corner.z + j], Is.EqualTo(ends), $"square at {corner} is drawn once, or over another water where it ends");
                                covered[(int)corner.x + i, (int)corner.z + j] = true;
                            }
                    }
                }
                for (int j = 0; j < chunk.Span; j++)
                    for (int i = 0; i < chunk.Span; i++)
                    {
                        float water = MeshGenerator.WaterHeight(chunk.HeightMap, chunk.Water, chunk.LodFactor, i + 0.4f, j + 0.4f);
                        if (float.IsNaN(water) || water <= GroundAt(chunk, i + 0.4f, j + 0.4f))
                            continue;
                        Assert.That(covered[i, j], $"water at ({i}, {j}) of chunk ({x}, {z})");
                        places++;
                    }

                (int, int) OfTerrain(Vector3 v) => ((int)v.x / chunk.LodFactor, (int)v.z / chunk.LodFactor);
            }
        Assert.That(places, Is.GreaterThan(1000));
    }

    private static float GroundAt(ObjectPlacementEngine.ChunkInput chunk, float x, float y)
    {
        int lod = chunk.LodFactor, last = chunk.Span / lod - 1, x0 = Mathf.Min((int)(x / lod), last) * lod, y0 = Mathf.Min((int)(y / lod), last) * lod;
        float[,] h = chunk.HeightMap;
        return MeshGenerator.OnQuad((x - x0) / lod, (y - y0) / lod, h[x0, y0], h[x0 + lod, y0], h[x0, y0 + lod], h[x0 + lod, y0 + lod],
            MeshGenerator.CutOtherWay(h, x0, y0, lod));
    }

    [Test]
    public void EveryPointKnowsItsWater()
    {
        ByHand();
        world.Set("lakeWaves", 0.5f);
        // The bank rises from left to right and meets the water 30 cells into the chunk: between two corners of the terrain's squares.
        var heights = new float[62, 62];
        WaterMapData map = Map(heights, (x, y) => Level + (x - 30f) * 0.2f, (x, y) => x < 30 ? WaterBodyType.Lake : WaterBodyType.None);
        WaterMeshData mesh = Mesh(heights, map);
        WaterLooks.Look look = world.Looks.All[world.Looks.NumberOf(WaterBodyType.Lake)];
        Assert.That(look.Spacing, Is.EqualTo(2), "points 2 m apart for foam 2 m wide and waves 12 m long");
        Assert.That(mesh.IsFiner && mesh.LookNumbers.Length == 1);
        Assert.That(mesh.vertices.Max(v => v.x), Is.InRange(32f, 36f), "the surface ends inside the bank");
        for (int i = 0; i < mesh.vertices.Length; i++)
        {
            Vector3 v = mesh.vertices[i];
            Vector4 basin = mesh.basin[i];
            float toShore = 30f - v.x;
            Assert.That(v.y, Is.EqualTo(Level).Within(1e-4f));
            Assert.That(basin.x, Is.EqualTo(Mathf.Max(0f, toShore * 0.2f)).Within(1e-3f), $"depth at {v}");
            if (Mathf.Abs(toShore) < look.Reach)
                Assert.That(basin.y, Is.EqualTo(toShore).Within(1e-3f), $"distance to the shore at {v}");
            else
                Assert.That(basin.y, Is.GreaterThanOrEqualTo(look.Reach), $"far from the shore at {v}");
            Assert.That(basin.z, Is.EqualTo(0.5f), "wave size");
            Assert.That(basin.w, Is.EqualTo(2f + 64f * look.Waves.Slot), "spacing and place in the wave table");
            Assert.That(mesh.colors[i].r, Is.EqualTo(Mathf.Clamp01(toShore * 0.02f)).Within(1e-4f), "depth for other shaders, as before");
            Assert.That(mesh.colors[i].g, Is.EqualTo(0.5f), "a lake");
            Assert.That(mesh.colors[i].a, Is.EqualTo(1f), "all of its waves");
            Assert.That(mesh.uvs[i].x, Is.EqualTo(v.x / 20f).Within(1e-5f));
        }
    }

    [Test]
    public void OneWaterGoesOverIntoTheOther()
    {
        ByHand();
        // An ocean, and a river that flows into it half way.
        var heights = new float[62, 62];
        WaterMapData map = Map(heights, (x, y) => 0f, (x, y) => x <= 24 ? WaterBodyType.Ocean : WaterBodyType.River);
        WaterMeshData mesh = Mesh(heights, map);
        List<int> ocean = PointsOf(mesh, WaterBodyType.Ocean), river = PointsOf(mesh, WaterBodyType.River);
        // The square between the two kinds belongs to the ocean, so they meet at its far side; and from there the river goes on over the ocean.
        Assert.That(ocean.Max(i => mesh.vertices[i].x), Is.EqualTo(36f));
        Assert.That(river.Min(i => mesh.vertices[i].x), Is.EqualTo(12f));
        Assert.That(ocean.All(i => mesh.colors[i].b == 0f), "the ocean covers all below it");
        float before = 1f;
        foreach (int i in river.OrderBy(i => mesh.vertices[i].x))
        {
            Vector3 v = mesh.vertices[i];
            float missing = mesh.colors[i].b;
            Assert.That(missing, Is.InRange(0f, 0.99f), "(1 is for meshes without colours)");
            Assert.That(missing, Is.LessThanOrEqualTo(before + 1e-5f), "less and less of the river towards the sea");
            if (v.x >= 36f)
                Assert.That(missing, Is.EqualTo(0f), "all of it in its own channel");
            else
                Assert.That(v.y, Is.EqualTo(Level + 0.02f).Within(1e-4f), "in front of the ocean");
            before = missing;
        }
        Assert.That(river.Where(i => mesh.vertices[i].x == 12f).All(i => mesh.colors[i].b > 0.98f), "nothing of it where it ends");

        // Each has waves of its own, so there are none where one lies over the other.
        foreach (int i in ocean.Concat(river))
        {
            float x = mesh.vertices[i].x, share = mesh.colors[i].a;
            if (x >= 24f && x <= 36f)
                Assert.That(share, Is.EqualTo(0f), $"no waves where they meet, at {x}");
            else if (x >= 48f)
                Assert.That(share, Is.EqualTo(1f), $"all of them one square further up the river, at {x}");
        }
        Assert.That(ocean.Where(i => mesh.vertices[i].x == 0f).All(i => mesh.colors[i].a > 0.5f), "and out at sea");
        Assert.That(mesh.Drawn.At(35f, 10f, out float near).Type, Is.EqualTo(WaterBodyType.Ocean));
        Assert.That(mesh.Drawn.At(37f, 10f, out float beyond).Type, Is.EqualTo(WaterBodyType.River));
        Assert.That(near, Is.EqualTo(0f));
        Assert.That(beyond, Is.InRange(0.001f, 0.1f));

        // Water that moves the same way goes on without a break.
        Material same = world.Water("Same");
        world.Set("oceanMaterial", same).Set("riverMaterial", same).Set("oceanWaves", 0.5f).Set("riverWaves", 0.5f);
        mesh = Mesh(heights, map);
        Assert.That(mesh.colors.All(c => c.a == 1f && c.b == 0f));
        Assert.That(PointsOf(mesh, WaterBodyType.River).Min(i => mesh.vertices[i].x), Is.EqualTo(36f));
    }

    /// <summary>What floats on the water moves with the surface that is drawn: with as much of the waves as the mesh has there, on the triangles it has.</summary>
    [Test]
    public void ItTellsTheWavesThatAreDrawn()
    {
        ByHand();
        // Two waters that meet across the squares, over an uneven bed: the squares are cut in both ways.
        var heights = new float[62, 62];
        WaterMapData map = Map(heights, (x, y) => -2f + Mathf.Sin(1.3f * x) * Mathf.Cos(0.9f * y), (x, y) => x + y <= 40 ? WaterBodyType.Ocean : WaterBodyType.River);
        WaterMeshData mesh = Mesh(heights, map);
        int places = 0;
        for (int s = 0; s < mesh.submeshTriangles.Length; s++)
        {
            List<int> triangles = mesh.submeshTriangles[s];
            for (int t = 0; t < triangles.Count; t += 3)
            {
                Vector3 a = mesh.vertices[triangles[t]], b = mesh.vertices[triangles[t + 1]], c = mesh.vertices[triangles[t + 2]], middle = (a + b + c) / 3f;
                if (!ReferenceEquals(mesh.Drawn.At(middle.x, middle.z, out float told), mesh.Looks.All[mesh.LookNumbers[s]]))
                    continue;   // (one that goes on over another one)
                float drawn = (mesh.colors[triangles[t]].a + mesh.colors[triangles[t + 1]].a + mesh.colors[triangles[t + 2]].a) / 3f;
                Assert.That(told, Is.EqualTo(drawn).Within(0.01f), "at " + middle);
                places++;
            }
        }
        Assert.That(places, Is.GreaterThan(50));
    }

    [Test]
    public void SteepWaterTurnsWhite()
    {
        ByHand();
        // A river that falls 15 m between two corners of the terrain's squares.
        var heights = new float[62, 62];
        Func<int, int, float> level = (x, y) => x <= 24 ? 20f : 5f;
        WaterMapData map = Map(heights, (x, y) => level(x, y) - 1f, (x, y) => WaterBodyType.River, level);
        WaterMeshData mesh = Mesh(heights, map);
        Assert.That(mesh.LookNumbers, Is.EqualTo(new[] { world.Looks.NumberOf(WaterBodyType.River) }), "a fall that looks like the river is part of its surface");
        for (int i = 0; i < mesh.vertices.Length; i++)
        {
            float x = mesh.vertices[i].x, falls = (mesh.colors[i].g - 1f) * 4f;
            if (x >= 24f && x <= 36f)
                Assert.That(falls, Is.EqualTo(1f).Within(1e-4f), $"white water at {x}");
            else if (x == 0f || x == 60f)
                Assert.That(falls, Is.EqualTo(0f), $"and none at {x}");
            else
                Assert.That(falls, Is.InRange(0f, 1f), "it begins and ends softly");
            Assert.That(mesh.colors[i].a, Is.EqualTo(1f - Mathf.Clamp01(falls)).Within(1e-4f), "no waves where it falls");
        }

        // With a material of its own the steep sheet is a surface of its own, which goes over into the river.
        world.Set("waterfallMaterial", world.Water("Falls"));
        mesh = Mesh(heights, map);
        List<int> fall = PointsOf(mesh, WaterBodyType.Waterfall);
        Assert.That(fall.Where(i => mesh.colors[i].b == 0f).Select(i => mesh.vertices[i].x).Distinct().OrderBy(x => x).First(), Is.EqualTo(24f));
        Assert.That(fall.Where(i => mesh.colors[i].b == 0f).Max(i => mesh.vertices[i].x), Is.EqualTo(36f));
        Assert.That(fall.Any(i => mesh.colors[i].b > 0.5f), "it ends softly");
    }

    [Test]
    public void TheDistanceToTheShoreDoesNotJump()
    {
        ByHand(1);
        // A lake that is much wider than its foam: far from the shore the distance stays the same, instead of shooting up between two points.
        var heights = new float[62, 62];
        WaterMapData map = Map(heights, (x, y) => Level + (x - 50f) * 0.2f, (x, y) => x < 50 ? WaterBodyType.Lake : WaterBodyType.None);
        WaterMeshData mesh = Mesh(heights, map);
        WaterLooks.Look look = world.Looks.All[world.Looks.NumberOf(WaterBodyType.Lake)];
        List<int> triangles = mesh.submeshTriangles[0];
        for (int t = 0; t < triangles.Count; t += 3)
            for (int k = 0; k < 3; k++)
            {
                int i = triangles[t + k], j = triangles[t + (k + 1) % 3];
                float apart = Vector3.Distance(mesh.vertices[i], mesh.vertices[j]);
                Assert.That(Mathf.Abs(mesh.basin[i].y - mesh.basin[j].y), Is.LessThanOrEqualTo(apart + 1e-3f), $"between {mesh.vertices[i]} and {mesh.vertices[j]}");
            }
        Assert.That(mesh.basin.Max(b => b.y), Is.EqualTo(look.Reach).Within(1e-3f));

        // The foam at the shore of a pond is half as wide as a lake's: for the shader the shore is twice as far away.
        map = Map(heights, (x, y) => Level + (x - 50f) * 0.2f, (x, y) => x < 50 ? WaterBodyType.Pond : WaterBodyType.None);
        mesh = Mesh(heights, map);
        int nearShore = Enumerable.Range(0, mesh.vertices.Length).First(i => mesh.vertices[i].x == 49f);
        Assert.That(mesh.basin[nearShore].y, Is.EqualTo(2f).Within(1e-3f));
    }

    // ------------------------------------------------------------------ looks

    [Test]
    public void SimpleLooksKeepTheSimpleMesh()
    {
        ByHand();
        var heights = new float[62, 62];
        WaterMapData map = Map(heights, (x, y) => Level + (x - 30f) * 0.2f, (x, y) => x < 30 ? WaterBodyType.Lake : WaterBodyType.None);
        WaterMeshData before = Mesh(heights, map, plain: true);
        Assert.That(before.submeshTriangles.Length, Is.EqualTo(WaterMeshData.SubmeshCount));

        Material simple = world.Keep(new Material(Shader.Find("SimpleMovements/Water")));
        world.Set("oceanMaterial", simple).Set("lakeMaterial", null).Set("riverMaterial", simple);
        Assert.That(world.Looks.IsDetailed, Is.False);
        Assert.That(world.Looks.Margin, Is.EqualTo(0));
        WaterMeshData mesh = Mesh(heights, map);
        Assert.That(mesh.LookNumbers, Is.Null);
        Assert.That(mesh.Drawn, Is.Null);
        Assert.That(mesh.vertices, Is.EqualTo(before.vertices));
        Assert.That(mesh.colors, Is.EqualTo(before.colors));
        for (int i = 0; i < before.submeshTriangles.Length; i++)
            Assert.That(mesh.submeshTriangles[i], Is.EqualTo(before.submeshTriangles[i]));

        // One kind with a look of the water system, the others simple: only that one gets a finer surface.
        world.Set("riverMaterial", world.Water("River"));
        mesh = Mesh(heights, map);
        Assert.That(mesh.LookNumbers, Is.EqualTo(new[] { world.Looks.NumberOf(WaterBodyType.Lake) }));
        Assert.That(mesh.IsFiner, Is.False);
        Assert.That(mesh.vertices.Length, Is.EqualTo(before.vertices.Length));
        Assert.That(mesh.vertices.OrderBy(v => v.z * 100f + v.x), Is.EqualTo(before.vertices.OrderBy(v => v.z * 100f + v.x)));
        Assert.That(mesh.basin.All(b => b == Vector4.zero));
    }

    [TestCase(12, 34f, 7f, 1f, false, 4)]    // the open sea
    [TestCase(12, 10.4f, 1.6f, 1f, false, 1)] // a lake
    [TestCase(12, 34f, 7f, 2f, false, 2)]    // twice as fine
    [TestCase(12, 34f, 7f, 0.5f, false, 12)] // half as fine
    [TestCase(12, 34f, 7f, 0f, false, 12)]   // the terrain's own
    [TestCase(12, 0f, 0f, 1f, false, 12)]    // nothing to show
    [TestCase(12, 0f, 7f, 1f, true, 6)]      // the graphics card makes the waves
    [TestCase(10, 10.4f, 1.6f, 1f, false, 1)]
    [TestCase(8, 34f, 7f, 1f, false, 4)]
    [TestCase(1, 34f, 7f, 1f, false, 1)]     // never finer than 1 m
    public void PointsAreCloseEnoughForWavesAndFoam(int lodFactor, float waveLength, float foamWidth, float detail, bool tessellated, int spacing)
    {
        Assert.That(WaterLooks.SpacingFor(lodFactor, waveLength, foamWidth, detail, tessellated), Is.EqualTo(spacing));
    }

    [Test]
    public void ABiomeCanHaveItsOwnLakes()
    {
        world = new GeneratedWorld(3).WithPonds();
        Material usual = world.Water("Usual"), swampy = world.Water("Swampy", 0.2f, 8f);
        world.Set("lakeMaterial", usual);
        Biome swamp = world.AddBiome("Swamp").BiomePrefab;
        swamp.pondLikelihood = 3f;
        WaterMeshData mesh = Enumerable.Range(0, 16).Select(i => world.WaterMesh(i % 2, i / 2)).First(m => m != null);
        Assert.That(mesh.Looks.All[mesh.LookNumbers[0]].Material, Is.SameAs(usual), "ponds look like lakes unless they have a material");

        swamp.pondWater.look = swampy;
        swamp.pondWater.waves = 0.5f;
        world.Set("pondWaves", 0.4f); // (and starts over)
        WaterLooks looks = world.Looks;
        Assert.That(looks.HasOwn);
        WaterLooks.Look own = looks.All[looks.NumberOf(WaterBodyType.Pond, swamp)];
        Assert.That(own.Material, Is.SameAs(swampy));
        Assert.That(own.WaveSize, Is.EqualTo(0.2f).Within(1e-5f), "half of the usual waves");
        Assert.That(looks.All[looks.NumberOf(WaterBodyType.Pond)].Material, Is.SameAs(usual), "other biomes keep the usual look");
        Assert.That(looks.All[looks.NumberOf(WaterBodyType.Lake, swamp)].Material, Is.SameAs(usual), "and so do its lakes");
        int ponds = 0;
        for (int i = 0; i < 4 || (i < 16 && ponds == 0); i++)
            if (world.WaterMesh(i % 2, i / 2) is WaterMeshData wet)
            {
                Assert.That(wet.LookNumbers, Is.EqualTo(new[] { looks.NumberOf(WaterBodyType.Pond, swamp) }), "every pond here is in the swamp");
                ponds++;
            }
        Assert.That(ponds, Is.GreaterThan(0));
    }

    [Test]
    public void ABiomeCanHaveBiggerAndDeeperLakes()
    {
        world = new GeneratedWorld(3).WithPonds();
        world.Set("lakeMaterial", world.Water("Water"));
        Biome biome = world.AddBiome("Lakeland").BiomePrefab;
        biome.pondLikelihood = 3f;
        Dictionary<Vector2, LakeFeature> usual = Ponds();
        biome.pondWater.size = 0.6f;
        biome.pondWater.depth = 2f;
        world.Set("pondWaves", 0.3f);
        Dictionary<Vector2, LakeFeature> other = Ponds();
        int compared = 0;
        foreach (LakeFeature before in usual.Values)
            if (other.TryGetValue(before.Center, out LakeFeature now))
            {
                Assert.That(now.Biome, Is.SameAs(biome));
                Assert.That(now.Radius, Is.EqualTo(before.Radius * 0.6f).Within(1e-3f), "smaller, around the same centre");
                Assert.That(now.BoundRadius, Is.LessThan(before.BoundRadius));
                compared++;
            }
        Assert.That(compared, Is.GreaterThan(2));

        // Bigger ones stay in their cell of the grid, which is how everybody finds them.
        biome.pondWater.size = 2f;
        world.Set("pondWaves", 0.3f);
        float bigger = 0f, spacing = LakeGenerator.EffectiveSpacing(WaterSettings.From(world.Generator), true);
        foreach (LakeFeature now in Ponds().Values)
        {
            Vector2 cell = new Vector2(Mathf.Floor(now.Center.x / spacing), Mathf.Floor(now.Center.y / spacing)) * spacing, inCell = now.Center - cell;
            float room = Mathf.Min(Mathf.Min(inCell.x, inCell.y), Mathf.Min(spacing - inCell.x, spacing - inCell.y));
            if (usual.TryGetValue(now.Center, out LakeFeature before))
            {
                Assert.That(now.Radius, Is.GreaterThanOrEqualTo(before.Radius));
                bigger = Mathf.Max(bigger, now.Radius / before.Radius);
                if (now.Radius > before.Radius)
                    Assert.That(now.BoundRadius, Is.LessThanOrEqualTo(room));
            }
        }
        Assert.That(bigger, Is.GreaterThan(1.01f));
    }

    /// <summary>The ponds around the first four chunks, by their centre.</summary>
    private Dictionary<Vector2, LakeFeature> Ponds()
    {
        var found = new Dictionary<Vector2, LakeFeature>();
        for (int i = 0; i < 4; i++)
            if (world.Chunk(i % 2, i / 2).Water.Around is WaterLattice around)
                foreach (LakeFeature lake in around.Lakes)
                    found[lake.Center] = lake;
        return found;
    }

    [Test]
    public void ChangedLooksKeepThePlacesOfTheOthers()
    {
        ByHand();
        WaterLooks before = world.Looks;
        int ocean = before.All[0].Waves.Slot, lake = before.All[1].Waves.Slot;
        Assert.That(ocean > 0 && lake > 0 && ocean != lake, "each has its place in the wave table");
        Assert.That(before.Fit(world.Generator));
        world.Generator.GetType().GetField("lakeWaves", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(world.Generator, 0.9f);
        Assert.That(before.Fit(world.Generator), Is.False, "a changed setting is noticed");
        var after = new WaterLooks(world.Generator, before);
        try
        {
            Assert.That(after.All[0].Waves.Slot, Is.EqualTo(ocean), "chunks that are there have it in their meshes");
            Assert.That(after.All[1].Waves, Is.Not.SameAs(before.All[1].Waves));
            Assert.That(after.All[1].Waves.Slot, Is.GreaterThan(0));
            Assert.That(before.All[1].Waves.Slot, Is.EqualTo(0), "given back");
        }
        finally
        {
            after.Release();
        }
    }

    // ------------------------------------------------------------------ what floats, and what looks from below

    [Test]
    public void ThingsFloatOnTheWaves()
    {
        ByHand();
        var heights = new float[62, 62];
        WaterMapData map = Map(heights, (x, y) => x < 48 ? Level - 10f : Level + 3f, (x, y) => x < 48 ? WaterBodyType.Ocean : WaterBodyType.None);
        WaterMeshData mesh = Mesh(heights, map);
        LoadedTerrain.Register(new LoadedTerrain.Chunk { Span = 60, LodFactor = 12, Heights = heights, Water = map, Drawn = mesh.Drawn });
        try
        {
            var at = new Vector3(21f, Level - 1f, 33f);
            Assert.That(GeneratedWater.TryGetSurface(at.x, at.z, out float surface));
            WaterLooks.Look look = world.Looks.All[0];
            Assert.That(look.Waves.Read(out WaterWaves.Settings waves, out float near));
            Assert.That(surface, Is.EqualTo(Level + WaterWaves.HeightAt(waves, 1f, 10f, near, at.x, at.z, Time.time)).Within(0.02f));
            Assert.That(GeneratedWater.TryGetSurface(55f, 33f, out _), Is.False, "dry land");

            Assert.That(GeneratedWater.TryGetView(at, out WaterView view));
            Assert.That(view.Look, Is.SameAs(look.Material));
            Assert.That(view.Level, Is.EqualTo(Level).Within(1e-4f));
            Assert.That(view.Depth, Is.EqualTo(10f).Within(1e-3f));
            Assert.That(view.Deepest, Is.EqualTo(Level - 10f).Within(1e-3f));
            Assert.That(view.Slot, Is.EqualTo(look.Waves.Slot));
            Assert.That(view.Share, Is.EqualTo(1f));
            Assert.That(GeneratedWater.TryGetView(at + Vector3.up * 50f, out _), Is.False, "far above the water nothing has to be done");
            Assert.That(GeneratedWater.TryGetView(new Vector3(55f, Level, 33f), out _), Is.False, "nor over land");
        }
        finally
        {
            LoadedTerrain.Clear();
        }
    }
}
#endif
