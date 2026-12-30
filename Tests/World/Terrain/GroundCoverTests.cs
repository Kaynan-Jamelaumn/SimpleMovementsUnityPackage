#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The grass of the generated world: planted by the biomes' rules (<see cref="ObjectPlacementEngine.Cover"/>), on the ground
/// and nowhere else, always the same (<see cref="GroundCoverPlanter"/>), and around the viewer only
/// (<see cref="GroundCoverStreamer"/>).
/// </summary>
public class GroundCoverTests
{
    private GeneratedWorld world;

    [SetUp]
    public void Begin() => world = new GeneratedWorld();

    [TearDown]
    public void End() => world.Dispose();

    private struct Tuft
    {
        public GrassTuft At;
        public GrassType Type;
    }

    /// <summary>The chunks a tile of grass lies on and those next to it.</summary>
    private List<GroundCoverSource> Around(int tileX, int tileZ, Func<Vector2Int, HashSet<int>> removed = null)
    {
        int span = world.Generator.ChunkSize - 1;
        const float reach = 12f;
        var sources = new List<GroundCoverSource>();
        for (int z = Mathf.FloorToInt((tileZ * GrassTile.Size - reach) / span); z <= Mathf.FloorToInt(((tileZ + 1) * GrassTile.Size + reach) / span); z++)
            for (int x = Mathf.FloorToInt((tileX * GrassTile.Size - reach) / span); x <= Mathf.FloorToInt(((tileX + 1) * GrassTile.Size + reach) / span); x++)
                sources.Add(new GroundCoverSource(world.Loaded(x, z), removed?.Invoke(new Vector2Int(x, z))));
        return sources;
    }

    private List<Tuft> Plant(int tileX, int tileZ, Func<Vector2Int, HashSet<int>> removed = null)
    {
        List<GroundCoverSource> sources = Around(tileX, tileZ, removed);
        int count = new GroundCoverPlanter().Plant(tileX, tileZ, sources, out GrassCell[] cells, out uint[] packed);
        PlacementPlan plan = world.Generator.GetPlacementPlan();
        var all = new List<Tuft>();
        GrassTile tile = GrassTile.Read(cells, packed);
        Assert.That(tile.Count, Is.EqualTo(count));
        tile.Visit(float.MinValue, float.MinValue, float.MaxValue, float.MaxValue, (t, type) => all.Add(new Tuft { At = t, Type = plan.GrassTypes[type] }));
        Assert.That(all.Count, Is.EqualTo(count));
        return all;
    }

    private LoadedTerrain.Chunk ChunkAt(float x, float z)
    {
        int span = world.Generator.ChunkSize - 1;
        return world.Loaded(Mathf.FloorToInt(x / span), Mathf.FloorToInt(z / span));
    }

    // ------------------------------------------------------------------ how much, and always the same

    [Test]
    public void ItIsAsThickAsItsCoverSays()
    {
        BiomeInstance meadow = world.AddBiome("Meadow");
        world.AddCover(meadow, world.Grass("Grass"), 8f);
        world.AddCover(meadow, world.Grass("Flower"), 0.5f);
        List<Tuft> all = Plant(0, 0);
        const float area = GrassTile.Size * GrassTile.Size;
        Assert.That(all.Count(t => t.Type.name == "Grass") / area, Is.EqualTo(8f).Within(0.15f), "tufts per square metre");
        Assert.That(all.Count(t => t.Type.name == "Flower") / area, Is.EqualTo(0.5f).Within(0.05f));

        world.Set("groundCoverDensity", 0.5f);
        Assert.That(Plant(0, 0).Count(t => t.Type.name == "Grass") / area, Is.EqualTo(4f).Within(0.1f), "the generator's factor");
    }

    [Test]
    public void TheSameTileGivesTheSameGrass()
    {
        BiomeInstance meadow = world.AddBiome("Meadow");
        world.AddCover(meadow, world.Grass("Grass"), 6f, c => c.patchiness = 0.5f);
        world.Add(meadow, world.Post("Stone", 0.8f, 1f), 3f);
        var one = new GroundCoverPlanter();
        List<GroundCoverSource> sources = Around(-1, 1);
        Assert.That(one.Plant(-1, 1, sources, out GrassCell[] cells, out uint[] tufts), Is.GreaterThan(5000));

        // After other tiles, by another planter, from the same chunks in another order.
        one.Plant(0, 0, Around(0, 0), out _, out _);
        one.Plant(-1, 1, sources, out GrassCell[] cellsAgain, out uint[] again);
        Assert.That(again, Is.EqualTo(tufts));
        Assert.That(GrassTile.Stamp(cellsAgain, again), Is.EqualTo(GrassTile.Stamp(cells, tufts)));
        sources.Reverse();
        new GroundCoverPlanter().Plant(-1, 1, sources, out _, out again);
        Assert.That(again, Is.EqualTo(tufts));
    }

    [Test]
    public void TilesAndChunksJoinWithoutASeam()
    {
        BiomeInstance meadow = world.AddBiome("Meadow");
        world.AddCover(meadow, world.Grass("Grass"), 6f);
        var all = new List<Tuft>();
        for (int z = 1; z <= 2; z++)
            for (int x = 1; x <= 2; x++)
                all.AddRange(Plant(x, z));

        float span = world.Generator.ChunkSize - 1;
        foreach (float side in new[] { GrassTile.Size, span })
        {
            // A strip along each kind of border, against the rest.
            const float band = 0.5f;
            float line = side == span ? span : GrassTile.Size * 2f;
            float near = all.Count(t => Mathf.Abs(t.At.X - line) < band) / (4f * GrassTile.Size * band);
            Assert.That(near, Is.EqualTo(6f).Within(0.6f), "tufts per square metre along x = " + line);
            near = all.Count(t => Mathf.Abs(t.At.Z - line) < band) / (4f * GrassTile.Size * band);
            Assert.That(near, Is.EqualTo(6f).Within(0.6f), "tufts per square metre along z = " + line);
        }
        // No place is planted twice.
        Assert.That(all.Select(t => (t.At.X, t.At.Z)).Distinct().Count(), Is.EqualTo(all.Count));
    }

    [Test]
    public void ClearingsAndPatchesShowInTheGrassToo()
    {
        BiomeInstance forest = world.AddBiome("Forest");
        forest.pattern.clearings = 0.35f;
        forest.pattern.clearingSize = 30f;
        world.AddCover(forest, world.Grass("Undergrowth"), 4f, c => c.pattern = new PatternRules { clearings = ClearingResponse.StaysOut, patches = 0f });
        world.AddCover(forest, world.Grass("Meadow Flower"), 1f, c => c.pattern = new PatternRules { clearings = ClearingResponse.OnlyThere, patches = 0f });
        var all = new List<Tuft>();
        for (int z = 0; z < 2; z++)
            for (int x = 0; x < 2; x++)
                all.AddRange(Plant(x, z));

        PlacementPlan plan = world.Generator.GetPlacementPlan();
        float Open(Tuft t) => plan.Patterns[0].Clearing(t.At.X, t.At.Z, plan.WorldSeed);
        List<Tuft> flowers = all.Where(t => t.Type.name == "Meadow Flower").ToList(), under = all.Where(t => t.Type.name == "Undergrowth").ToList();
        Assert.That(flowers.Count, Is.GreaterThan(500));
        Assert.That(under.Count, Is.GreaterThan(5000));
        Assert.That(flowers.Count(t => Open(t) < 0.02f), Is.LessThan(flowers.Count / 20), "flowers in the shade");
        Assert.That(under.Count(t => Open(t) > 0.98f), Is.LessThan(under.Count / 50), "undergrowth in the open");
    }

    // ------------------------------------------------------------------ only where it may

    [Test]
    public void ItStandsOnTheGroundWithItsRootsAlongIt()
    {
        BiomeInstance hills = world.AddBiome("Hills", 30f, 2f);
        GroundCover cover = world.AddCover(hills, world.Grass("Grass"), 3f, c => c.slopeThreshold = 25f);
        int looked = 0;
        for (int tile = 0; tile < 16 && looked < 1000; tile++)
        {
            foreach (Tuft t in Plant(tile % 4, tile / 4))
            {
                looked++;
                LoadedTerrain.Chunk chunk = ChunkAt(t.At.X, t.At.Z);
                float Height(float x, float z) => LoadedTerrain.SurfaceHeight(chunk, t.At.X + x, t.At.Z + z);
                Assert.That(t.At.Y, Is.EqualTo(Height(0f, 0f)).Within(0.03f));
                // Not steeper than it may be: the piece of the mesh it stands on. (Beside an edge of the mesh that is the gentler one.)
                const float step = 0.01f;
                float alongX = Mathf.Min(Mathf.Abs(Height(step, 0f) - Height(0f, 0f)), Mathf.Abs(Height(-step, 0f) - Height(0f, 0f))) / step;
                float alongZ = Mathf.Min(Mathf.Abs(Height(0f, step) - Height(0f, 0f)), Mathf.Abs(Height(0f, -step) - Height(0f, 0f))) / step;
                Assert.That(Mathf.Atan(new Vector2(alongX, alongZ).magnitude) * Mathf.Rad2Deg, Is.LessThan(cover.slopeThreshold + 1f), "degrees");

                // Lit like the ground, whose light goes smoothly from vertex to vertex of its mesh.
                int lod = chunk.LodFactor, x0 = Mathf.FloorToInt(t.At.X / lod) * lod, z0 = Mathf.FloorToInt(t.At.Z / lod) * lod;
                float Vertex(int x, int z) => ChunkAt(x, z).CellHeight(x, z);
                Vector2 Slope(int x, int z) => new Vector2(Vertex(x + lod, z) - Vertex(x - lod, z), Vertex(x, z + lod) - Vertex(x, z - lod)) / (2f * lod);
                float u = (t.At.X - x0) / lod, v = (t.At.Z - z0) / lod;
                Vector2 smooth = Vector2.Lerp(Vector2.Lerp(Slope(x0, z0), Slope(x0 + lod, z0), u), Vector2.Lerp(Slope(x0, z0 + lod), Slope(x0 + lod, z0 + lod), u), v);
                float up = Mathf.Sqrt(Mathf.Max(0f, 1f - t.At.NormalX * t.At.NormalX - t.At.NormalZ * t.At.NormalZ));
                Assert.That(Vector3.Angle(new Vector3(-smooth.x, 1f, -smooth.y), new Vector3(t.At.NormalX, up, t.At.NormalZ)), Is.LessThan(1.5f), "degrees");
            }
        }
        Assert.That(looked, Is.GreaterThanOrEqualTo(1000));
    }

    [Test]
    public void ItKeepsToItsBiomes()
    {
        world.Set("VoronoiScale", 60f);
        BiomeInstance forest = world.AddBiome("Forest"), desert = world.AddBiome("Desert"), steppe = world.AddBiome("Steppe");
        GrassType green = world.Grass("Green"), dry = world.Grass("Dry");
        world.AddCover(forest, green, 3f);
        world.AddCover(steppe, dry, 3f, c => c.biomes.forbiddenIn.Add(forest.BiomePrefab));
        int seen = 0;
        for (int z = 0; z < 3; z++)
        {
            for (int x = 0; x < 3; x++)
            {
                foreach (Tuft t in Plant(x, z))
                {
                    // Between two values of the map (2 m apart) it may still reach over the border.
                    Biome own = t.Type == green ? forest.BiomePrefab : steppe.BiomePrefab;
                    bool near = false;
                    LoadedTerrain.Chunk chunk = ChunkAt(t.At.X, t.At.Z);
                    int cx = Mathf.FloorToInt(t.At.X) - chunk.OriginX, cz = Mathf.FloorToInt(t.At.Z) - chunk.OriginZ;
                    for (int j = -2; j <= 3 && !near; j++)
                        for (int i = -2; i <= 3 && !near; i++)
                            near = chunk.Biomes[Mathf.Clamp(cx + i, 0, chunk.Biomes.GetLength(0) - 1), Mathf.Clamp(cz + j, 0, chunk.Biomes.GetLength(1) - 1)] == own;
                    Assert.That(near, Is.True, t.Type.name + " at " + t.At.X + ", " + t.At.Z);
                    seen++;
                }
            }
        }
        Assert.That(seen, Is.GreaterThan(2000));
    }

    [Test]
    public void ItStaysOutOfTheWaterAndReedsStandInIt()
    {
        world.WithPonds();
        BiomeInstance land = world.AddBiome("Wetland");
        land.BiomePrefab.pondLikelihood = 3f;
        GrassType grass = world.Grass("Grass"), reeds = world.Grass("Reeds");
        world.AddCover(land, grass, 6f);
        world.AddCover(land, reeds, 3f, c => c.water = new WaterRules { placement = WaterPlacement.InWater, minDepth = 0.1f, maxDepth = 0.8f });
        int dry = 0, wet = 0;
        // Nine tiles, and more where these have next to no shallow water.
        for (int i = 0; i < 9 || (i < 36 && wet <= 100); i++)
        {
            foreach (Tuft t in Plant(i % 3, i / 3))
            {
                LoadedTerrain.Chunk chunk = ChunkAt(t.At.X, t.At.Z);
                float water = MeshGenerator.WaterHeight(chunk.Heights, chunk.Water, chunk.LodFactor, t.At.X - chunk.OriginX, t.At.Z - chunk.OriginZ);
                float depth = float.IsNaN(water) ? -1f : water - LoadedTerrain.SurfaceHeight(chunk, t.At.X, t.At.Z);
                if (t.Type == grass)
                {
                    Assert.That(depth, Is.LessThan(0.02f), "grass under water");
                    dry++;
                }
                else
                {
                    Assert.That(depth, Is.InRange(0.09f, 0.81f), "reeds");
                    wet++;
                }
            }
        }
        Assert.That(dry, Is.GreaterThan(10000));
        Assert.That(wet, Is.GreaterThan(100));
    }

    [Test]
    public void TrunksAndStonesStandFreeAndItGrowsUnderCrowns()
    {
        BiomeInstance forest = world.AddBiome("Forest");
        BiomeObject tree = world.Add(forest, world.Tree("Oak", 0.5f, 3f, 3f, 9f), 2f, d => { d.orientation.mode = OrientationMode.Upright; d.minSpacing = 6f; });
        BiomeObject stone = world.Add(forest, world.Post("Stone", 1.2f, 1f), 2f, d => { d.orientation.mode = OrientationMode.Upright; d.scaleRange = new Vector2(0.5f, 2f); });
        GroundCover cover = world.AddCover(forest, world.Grass("Grass"), 8f, c => c.gapToObjects = 0.1f);

        int Inside(out int under)
        {
            PlacementPlan plan = world.Generator.GetPlacementPlan();
            // Those on the tile and next to it: where they stand, how thick their foot is and how wide their crown.
            (Vector2 at, float foot, float crown)[] objects = Around(0, 0).SelectMany(s => s.Placements.Objects)
                .Where(o => o.Position.x > -4f && o.Position.x < GrassTile.Size + 4f && o.Position.z > -4f && o.Position.z < GrassTile.Size + 4f)
                .Select(o => (new Vector2(o.Position.x, o.Position.z), o.Scale.x * (plan.Types[o.Type].Def == tree ? 0.5f : 1.2f), o.Scale.x * (plan.Types[o.Type].Def == tree ? 3f : 0f))).ToArray();
            int inside = 0;
            under = 0;
            foreach (Tuft t in Plant(0, 0))
            {
                foreach ((Vector2 at, float foot, float crown) in objects)
                {
                    float apart = Vector2.Distance(new Vector2(t.At.X, t.At.Z), at);
                    if (apart < foot * 0.97f)
                        inside++;
                    else if (apart < crown)
                        under++;
                }
            }
            return inside;
        }

        Assert.That(world.Loaded(0, 0).Placements.Objects.Count, Is.GreaterThan(50));
        Assert.That(Inside(out int underCrowns), Is.Zero, "tufts inside trunks and stones");
        Assert.That(underCrowns, Is.GreaterThan(1000), "tufts under crowns");
        cover.gapToObjects = -5f;
        world.Refresh();
        Assert.That(Inside(out _), Is.GreaterThan(100), "a cover may be allowed to grow into them");
        Assert.That(stone, Is.Not.Null);
    }

    [Test]
    public void ObjectsThatWereTakenAwayLeaveNoHole()
    {
        BiomeInstance forest = world.AddBiome("Forest");
        world.Add(forest, world.Post("Boulder", 2f, 1.5f), 2f, d => d.orientation.mode = OrientationMode.Upright);
        world.AddCover(forest, world.Grass("Grass"), 4f);
        List<ObjectPlacement> objects = world.Loaded(0, 0).Placements.Objects;
        int gone = objects.FindIndex(o => o.Position.x > 5f && o.Position.x < 59f && o.Position.z > 5f && o.Position.z < 59f);
        Assert.That(gone, Is.GreaterThanOrEqualTo(0));
        int In(List<Tuft> all) => all.Count(t => Vector2.Distance(new Vector2(t.At.X, t.At.Z), new Vector2(objects[gone].Position.x, objects[gone].Position.z)) < 1.5f * objects[gone].Scale.x);
        Assert.That(In(Plant(0, 0)), Is.Zero);
        Assert.That(In(Plant(0, 0, coord => coord == Vector2Int.zero ? new HashSet<int> { gone } : null)), Is.GreaterThan(5));
    }

    [Test]
    public void AreasKeptClearStayBare()
    {
        BiomeInstance meadow = world.AddBiome("Meadow");
        world.AddCover(meadow, world.Grass("Grass"), 5f);
        int before = Plant(0, 0).Count;
        WorldAreas.Add(new WorldArea(new Vector2(40f, 30f), 11f, 5f, 0f, WorldAreaRules.NoObjects));
        // The chunk was made before the area: the grass sees it all the same.
        List<Tuft> all = Plant(0, 0);
        Assert.That(all.Count(t => Vector2.Distance(new Vector2(t.At.X, t.At.Z), new Vector2(40f, 30f)) < 11f), Is.Zero);
        Assert.That(before - all.Count, Is.EqualTo(Mathf.PI * 11f * 11f * 5f).Within(200f));
    }

    [Test]
    public void AChunkWithOlderRulesKeepsItsGrass()
    {
        BiomeInstance meadow = world.AddBiome("Meadow");
        GrassType green = world.Grass("Green"), dry = world.Grass("Dry");
        GroundCover cover = world.AddCover(meadow, green, 4f);
        // The tile between two chunks: one was made before the rules changed, the other after.
        int tile = Mathf.FloorToInt((world.Generator.ChunkSize - 1) / GrassTile.Size);
        LoadedTerrain.Chunk old = world.Loaded(0, 0);
        world.Loaded(1, 0);
        var sources = new List<GroundCoverSource>();
        var before = new GroundCoverPlanter();
        before.Plant(tile, 0, new List<GroundCoverSource> { new GroundCoverSource(old), new GroundCoverSource(world.Loaded(1, 0)) }, out GrassCell[] cells, out uint[] packed);
        cover.kinds.Insert(0, new GroundCoverKind { type = dry });
        world.Refresh();
        LoadedTerrain.Chunk now = Fresh(1, 0);
        Assert.That(now.Plan, Is.Not.SameAs(old.Plan));
        sources.Add(new GroundCoverSource(old));
        sources.Add(new GroundCoverSource(now));
        before.Plant(tile, 0, sources, out GrassCell[] mixed, out uint[] both);

        float edge = world.Generator.ChunkSize - 1;
        var plans = new List<PlacementPlan>();
        GroundCoverPlanter.PlansOf(sources, plans);
        Assert.That(plans.Count, Is.EqualTo(2));
        List<GrassType> types = plans.SelectMany(p => p.GrassTypes).ToList();
        var left = new List<Vector2>();
        var right = new HashSet<string>();
        GrassTile.Read(mixed, both).Visit(float.MinValue, float.MinValue, float.MaxValue, float.MaxValue, (t, type) =>
        {
            if (t.X < edge) left.Add(new Vector2(t.X, t.Z));
            else right.Add(types[type].name);
            if (t.X < edge) Assert.That(types[type], Is.SameAs(green));
        });
        var leftBefore = new List<Vector2>();
        GrassTile.Read(cells, packed).Visit(float.MinValue, float.MinValue, float.MaxValue, float.MaxValue, (t, type) =>
        {
            if (t.X < edge) leftBefore.Add(new Vector2(t.X, t.Z));
        });
        Assert.That(left.Count, Is.GreaterThan(1000));
        Assert.That(left.OrderBy(p => p.x).ThenBy(p => p.y), Is.EqualTo(leftBefore.OrderBy(p => p.x).ThenBy(p => p.y)), "the old chunk's grass stays where it was");
        Assert.That(right, Is.EquivalentTo(new[] { "Green", "Dry" }));
    }

    /// <summary>A chunk as it is generated now, beside the one that is loaded.</summary>
    private LoadedTerrain.Chunk Fresh(int x, int z)
    {
        LoadedTerrain.Chunk was = world.Loaded(x, z);
        PlacementResult placed = world.Place(x, z);
        return new LoadedTerrain.Chunk
        {
            Coord = was.Coord, OriginX = was.OriginX, OriginZ = was.OriginZ, Span = was.Span, LodFactor = was.LodFactor,
            Heights = was.Heights, Water = was.Water, Biomes = was.Biomes, Placements = placed, Plan = placed.Plan,
        };
    }

    // ------------------------------------------------------------------ around the viewer

    /// <summary>Loads a block of chunks around the origin.</summary>
    private void Load(int from, int to)
    {
        for (int z = from; z <= to; z++)
            for (int x = from; x <= to; x++)
                LoadedTerrain.Register(world.Loaded(x, z));
    }

    /// <summary>Frames until nothing is left to plant.</summary>
    private static void Settle(GroundCoverStreamer grass, Vector2 viewer, float view)
    {
        var watch = Stopwatch.StartNew();
        for (int idle = 0; idle < 20;)
        {
            int tiles = grass.Tiles;
            grass.Update(viewer, view);
            if (grass.Planting > 0 || grass.Tiles != tiles) idle = 0;
            else idle++;
            if (grass.Planting > 0) Thread.Sleep(1);
            Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(30), "still planting");
        }
    }

    private static Dictionary<(int, int), int> Stamps(GroundCoverStreamer grass)
    {
        var stamps = new Dictionary<(int, int), int>();
        foreach (GrassTileData tile in grass.Field.Data.Tiles)
            stamps.Add((tile.X, tile.Z), tile.Version);
        return stamps;
    }

    [Test]
    public void ItGrowsAroundTheViewerAndGoesWithThem()
    {
        world.WithWorkers();
        BiomeInstance meadow = world.AddBiome("Meadow");
        GrassType type = world.Grass("Grass");
        type.maxDistance = 70f;
        world.AddCover(meadow, type, 1f);
        Load(-2, 2);
        var grass = new GroundCoverStreamer(world.Generator, world.Generator.transform);
        float reach = Mathf.Min(200f, 70f * SettingsMath.LodBiasFactor(GameSettings.LodDetail) * GrassView.PlayerReach);
        var here = new Vector2(5f, 5f);
        Settle(grass, here, 200f);
        try
        {
            Dictionary<(int, int), int> first = Stamps(grass);
            float Away((int x, int z) t, Vector2 from) => GameNet.WorldChunkMath.DistanceToRect(from,
                new Vector2(t.x, t.z) * GrassTile.Size, new Vector2(t.x + 1, t.z + 1) * GrassTile.Size);
            for (int z = -4; z <= 4; z++)
                for (int x = -4; x <= 4; x++)
                    if (Away((x, z), here) <= reach)
                        Assert.That(first.ContainsKey((x, z)), Is.True, "tile " + x + ", " + z);
            Assert.That(first.Keys.All(t => Away(t, here) <= reach + 17f), Is.True);
            Assert.That(grass.Tufts, Is.GreaterThan(3000));
            Assert.That(grass.Field.Data.Types, Is.EqualTo(new[] { type }));

            var there = new Vector2(165f, 5f);
            Settle(grass, there, 200f);
            Assert.That(Stamps(grass).Keys.All(t => Away(t, there) <= reach + 49f), Is.True, "the old ones are gone");
            Settle(grass, here, 200f);
            Dictionary<(int, int), int> back = Stamps(grass);
            foreach (KeyValuePair<(int, int), int> tile in first)
                Assert.That(back[tile.Key], Is.EqualTo(tile.Value), "the same grass again");
        }
        finally
        {
            grass.Clear();
        }
        Assert.That(grass.Field, Is.Null);
        Assert.That(grass.Tiles, Is.Zero);
    }

    [Test]
    public void ItWaitsForItsChunksAndLeavesWithThem()
    {
        world.WithWorkers();
        BiomeInstance meadow = world.AddBiome("Meadow");
        GrassType type = world.Grass("Grass");
        world.AddCover(meadow, type, 1f);
        LoadedTerrain.Register(world.Loaded(0, 0));
        var coming = new HashSet<Vector2Int> { new Vector2Int(1, 0) };
        var grass = new GroundCoverStreamer(world.Generator, world.Generator.transform, coming.Contains);
        try
        {
            // The chunk is 120 m wide: only the tile in its corner lies on it alone; its neighbour lies on two.
            Settle(grass, new Vector2(60f, 30f), 100f);
            Assert.That(Stamps(grass).Keys, Is.EquivalentTo(new[] { (0, 0) }));
            LoadedTerrain.Register(world.Loaded(1, 0));
            coming.Clear();
            Settle(grass, new Vector2(60f, 30f), 100f);
            Assert.That(Stamps(grass).Keys, Is.EquivalentTo(new[] { (0, 0), (1, 0), (2, 0) }));
            LoadedTerrain.Unregister(new Vector2Int(1, 0));
            Settle(grass, new Vector2(60f, 30f), 100f);
            Assert.That(Stamps(grass).Keys, Is.EquivalentTo(new[] { (0, 0) }));

            // Switched off, it goes.
            world.Generator.GetType().GetField("enableGroundCover", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(world.Generator, false);
            grass.Update(new Vector2(60f, 30f), 100f);
            Assert.That(grass.Field, Is.Null);
        }
        finally
        {
            grass.Clear();
        }
    }

    [Test]
    public void ChangedGroundIsPlantedAnew()
    {
        world.WithWorkers();
        BiomeInstance meadow = world.AddBiome("Meadow");
        world.AddCover(meadow, world.Grass("Grass"), 2f);
        Load(-1, 1);
        var grass = new GroundCoverStreamer(world.Generator, world.Generator.transform);
        try
        {
            var here = new Vector2(30f, 30f);
            Settle(grass, here, 60f);
            Dictionary<(int, int), int> before = Stamps(grass);
            WorldAreas.Add(new WorldArea(new Vector2(20f, 20f), 8f, 0f, 0f, WorldAreaRules.NoObjects));
            grass.Replant(new Vector2(20f, 20f), 8f);
            Assert.That(Stamps(grass), Is.EqualTo(before), "the old grass stays until the new one is there");
            Settle(grass, here, 60f);
            Dictionary<(int, int), int> after = Stamps(grass);
            Assert.That(after.Keys, Is.EquivalentTo(before.Keys));
            foreach ((int, int) tile in before.Keys)
                Assert.That(after[tile] == before[tile], Is.EqualTo(tile != (0, 0)), "tile " + tile);
        }
        finally
        {
            grass.Clear();
        }
    }

    // ------------------------------------------------------------------ the field it is drawn from

    [Test]
    public void TilesThatStayKeepTheirPlaceInTheField()
    {
        var data = world.Keep(ScriptableObject.CreateInstance<GrassFieldData>());
        data.Add(world.Grass("Grass"));
        void Fill(int x, int count)
        {
            var tile = new GrassTile();
            for (int i = 0; i < count; i++)
                tile.Add(GrassTuft.At(x * GrassTile.Size + (i % 60) + 0.5f, 0f, i / 60 + 0.5f), 0);
            world.Keep(data.FindOrCreate(x, 0, out _)).Write(tile);
        }

        var buffers = new GrassFieldBuffers(false);
        try
        {
            for (int x = 0; x < 6; x++)
                Fill(x, 700 + x * 40);
            Assert.That(buffers.Sync(data, 1f), Is.True);
            int version = buffers.Version;
            buffers.Sync(data, 1f);
            Assert.That(buffers.Version, Is.EqualTo(version), "nothing changed");
            Dictionary<int, int> StartOf()
            {
                // Where each tile is; and every cell must still find its own tufts.
                var starts = new Dictionary<int, int>();
                var taken = new HashSet<int>();
                for (int c = 0; c < buffers.CellCount; c++)
                {
                    uint[] packed = buffers.PackedOf(c, out int first);
                    GrassCell cell = buffers.CellList[c];
                    int tile = GrassTile.TileOf(cell.x);
                    Assert.That(packed, Is.SameAs(data.Find(tile, 0).Packed));
                    for (int i = 0; i < cell.count; i++)
                        Assert.That(taken.Add(cell.start + i), Is.True, "two cells in one place");
                    starts[tile] = cell.start - first;
                }
                Assert.That(taken.Count, Is.EqualTo(data.Count));
                return starts;
            }

            Dictionary<int, int> before = StartOf();
            data.Remove(data.Find(1, 0));
            data.Remove(data.Find(3, 0));
            Fill(7, 400);
            Fill(0, 650);
            Assert.That(buffers.Sync(data, 1f), Is.True);
            Assert.That(buffers.Version, Is.GreaterThan(version));
            Dictionary<int, int> after = StartOf();
            Assert.That(after.Keys, Is.EquivalentTo(new[] { 0, 2, 4, 5, 7 }));
            foreach (int stays in new[] { 0, 2, 4, 5 })
                Assert.That(after[stays], Is.EqualTo(before[stays]), "tile " + stays);
        }
        finally
        {
            buffers.Dispose();
        }
    }
}
#endif
