#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

/// <summary>How the generated rivers, lakes and ponds lie in the land: where they run, where they meet, and how high their water stands.</summary>
public class WaterInTheLandTests
{
    private GeneratedWorld world;

    [TearDown]
    public void TearDown()
    {
        world?.Dispose();
        world = null;
    }

    /// <summary>Hills beside the sea, with far more rivers, lakes and ponds than usual.</summary>
    private void Hills(int seed)
    {
        world = new GeneratedWorld(seed);
        world.Set("enableWater", true).Set("spawnLandRadius", 0f).Set("oceanThreshold", -0.25f).Set("continentScaleMultiplier", 4f)
            .Set("riverSpacing", 350f).Set("riverChance", 1f).Set("riverMinLength", 150f).Set("riverMaxLength", 900f).Set("riverMinSpringElevation", 2f)
            .Set("lakeSpacing", 450f).Set("lakeChance", 1f).Set("pondSpacing", 200f).Set("pondChance", 1f);
        Biome hills = world.AddBiome("Hills", 14f).BiomePrefab;
        hills.landform = LandformType.Hills;
        hills.lakeLikelihood = hills.pondLikelihood = hills.riverSpringLikelihood = 3f;
    }

    private WaterSettings Settings => WaterSettings.From(world.Generator);

    private static readonly Vector2 Corner = new Vector2(1000f, 1000f);

    private List<RiverPath> Rivers()
    {
        WaterSettings s = Settings;
        var rivers = new List<RiverPath>();
        RiverGenerator.Gather(-Corner, Corner, s, new TerrainHeightSampler(world.Generator, s), rivers);
        return rivers;
    }

    /// <summary>The place on a river next to a position: how far away it is, its water level, half its width, and whether the river ends there.</summary>
    private static float Distance(RiverPath river, Vector2 p, out float level, out float halfWidth, out bool isEnd)
    {
        float best = float.MaxValue;
        level = halfWidth = 0f;
        isEnd = false;
        for (int k = 0; k + 1 < river.Points.Length; k++)
        {
            Vector2 a = river.Points[k], ab = river.Points[k + 1] - a;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f, d = Vector2.Distance(p, a + ab * t);
            if (d >= best)
                continue;
            best = d;
            level = Mathf.Lerp(river.Surface[k], river.Surface[k + 1], t);
            halfWidth = Mathf.Lerp(river.HalfWidth[k], river.HalfWidth[k + 1], t);
            isEnd = t >= 1f && k + 2 == river.Points.Length;
        }
        return best;
    }

    // ------------------------------------------------------------------ rivers that meet

    [TestCase(14)]
    [TestCase(34)]
    public void RiversThatMeetGoOnAsOne(int seed)
    {
        Hills(seed);
        List<RiverPath> rivers = Rivers();
        int meetings = 0;
        foreach (RiverPath river in rivers)
        {
            RiverPath into = river.JoinsRiver;
            if (into == null)
                continue;
            meetings++;
            Vector2 end = river.Points[river.Points.Length - 1];
            if (Mathf.Abs(end.x) < Corner.x && Mathf.Abs(end.y) < Corner.y)
                Assert.That(rivers, Does.Contain(into), "the river it flows into is really there");
            Assert.That(Distance(into, end, out float level, out _, out _), Is.LessThan(0.1f), "it ends in the middle of that river");
            Assert.That(river.Surface[river.Surface.Length - 1], Is.EqualTo(level).Within(0.05f), "at the level of its water");
            Assert.That(river.MouthType, Is.EqualTo(WaterBodyType.River));
        }
        Assert.That(meetings, Is.GreaterThan(2));

        // Nowhere a river runs through another one whose water has another height. (Beyond the end of one there is only the other.)
        foreach (RiverPath one in rivers)
            foreach (RiverPath other in rivers)
            {
                if (one == other || !one.Intersects(other.BoundsMin, other.BoundsMax))
                    continue;
                for (int i = 0; i < one.Points.Length; i++)
                    if (Distance(other, one.Points[i], out float level, out float halfWidth, out bool isEnd) < halfWidth && !isEnd)
                        Assert.That(one.Surface[i], Is.EqualTo(level).Within(1f), $"two rivers at {one.Points[i]}");
            }
    }

    [TestCase(3)]
    [TestCase(11)]
    public void WaterRunsDownhillIntoTheWaterItReaches(int seed)
    {
        Hills(seed);
        WaterSettings s = Settings;
        List<RiverPath> rivers = Rivers();
        Assert.That(rivers.Count, Is.GreaterThan(5));
        foreach (RiverPath river in rivers)
        {
            int n = river.Points.Length;
            string name = $"river from {river.Points[0]} to {river.Points[n - 1]}";
            for (int i = 1; i < n; i++)
                Assert.That(river.Surface[i], Is.LessThanOrEqualTo(river.Surface[i - 1] + 1e-3f), $"{name} at {river.Points[i]}");
            float end = river.Surface[n - 1];
            if (river.MouthType == WaterBodyType.Ocean)
                Assert.That(end, Is.EqualTo(s.SeaLevel).Within(1e-3f), name + ": the sea");
            else if (river.TerminalLake != null)
                Assert.That(end, Is.EqualTo(river.TerminalLake.Level).Within(1e-3f), name + ": its own lake");
            if (river.SourceLake != null)
                Assert.That(river.Surface[0], Is.EqualTo(river.SourceLake.Level).Within(1e-3f), name + ": the lake it comes from");
            foreach (RiverFall fall in river.Falls)
                Assert.That(fall.Top - fall.Bottom, Is.GreaterThan(0.4f), name + ": a waterfall");
        }
    }

    [Test]
    public void EverybodySeesTheSameRivers()
    {
        Hills(5);
        Dictionary<int, RiverPath> first = Rivers().ToDictionary(r => r.Rank);

        // The same area again, bit by bit, from many threads and in another order.
        WaterGenerator.ClearCaches();
        WaterSettings s = Settings;
        var again = new List<RiverPath>();
        const int Side = 8;
        float size = 2f * Corner.x / Side;
        Parallel.For(0, Side * Side, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
        {
            int cell = (k * 37 + 11) % (Side * Side);
            Vector2 min = -Corner + new Vector2(cell % Side, cell / Side) * size;
            var here = new List<RiverPath>();
            RiverGenerator.Gather(min, min + new Vector2(size, size), s, new TerrainHeightSampler(world.Generator, s), here);
            lock (again)
                again.AddRange(here);
        });
        Dictionary<int, RiverPath> second = again.Distinct().ToDictionary(r => r.Rank);
        Assert.That(second.Keys, Is.EquivalentTo(first.Keys));
        foreach (RiverPath river in first.Values)
        {
            RiverPath other = second[river.Rank];
            Assert.That(other.Points, Is.EqualTo(river.Points));
            Assert.That(other.Surface, Is.EqualTo(river.Surface));
            Assert.That(other.HalfWidth, Is.EqualTo(river.HalfWidth));
            Assert.That(other.JoinsRiver?.Rank, Is.EqualTo(river.JoinsRiver?.Rank));
        }
    }

    // ------------------------------------------------------------------ water in the land

    [TestCase(3, 1)]
    [TestCase(11, 1)]
    [TestCase(11, 6)]
    public void WaterLiesInTheLandAndNotAboveIt(int seed, int levelOfDetail)
    {
        Hills(seed);
        world.Set("levelOfDetail", levelOfDetail);
        int shore = 0, above = 0, steps = 0;
        for (int z = -2; z <= 1; z++)
            for (int x = -2; x <= 1; x++)
            {
                ObjectPlacementEngine.ChunkInput chunk = world.Chunk(x, z);
                WaterMapData water = chunk.Water;
                if (water.WetCells == 0)
                    continue;
                float[,] ground = chunk.HeightMap;
                int last = chunk.Span;
                for (int j = 0; j <= last; j++)
                    for (int i = 0; i <= last; i++)
                    {
                        if (!water.IsWet(i, j))
                            continue;
                        float level = water.Surface[i, j];
                        // Side by side, water is never at two heights - steep at most, where it falls.
                        if (i < last && water.IsWet(i + 1, j))
                            steps += Mathf.Abs(water.Surface[i + 1, j] - level) > 4f ? 1 : 0;
                        if (j < last && water.IsWet(i, j + 1))
                            steps += Mathf.Abs(water.Surface[i, j + 1] - level) > 4f ? 1 : 0;
                        bool atShore = (i > 0 && !water.IsWet(i - 1, j)) || (j > 0 && !water.IsWet(i, j - 1)) || (i < last && !water.IsWet(i + 1, j)) || (j < last && !water.IsWet(i, j + 1));
                        if (!atShore)
                            continue;
                        shore++;
                        above += StandsAbove(ground, water, i, j, last) ? 1 : 0;
                    }
            }
        Assert.That(shore, Is.GreaterThan(500));
        Assert.That(steps, Is.EqualTo(0), "places where water stands beside water that is much lower");
        Assert.That(above, Is.LessThan(0.01f * shore), $"of {shore} places at the shore the land beside the water is lower than the water");
    }

    /// <summary>Is there land within a few units that lies lower than the water here? (Not further down the river: there it does, of course.)</summary>
    private static bool StandsAbove(float[,] ground, WaterMapData water, int i, int j, int last)
    {
        float level = water.Surface[i, j];
        var current = new Vector2(water.FlowX[i, j], water.FlowY[i, j]);
        for (int k = 0; k < 16; k++)
        {
            var direction = new Vector2(Mathf.Cos(k * Mathf.PI / 8f), Mathf.Sin(k * Mathf.PI / 8f));
            if (current.sqrMagnitude > 1e-6f && Vector2.Dot(current.normalized, direction) > 0.25f)
                continue;
            for (int away = 3; away <= 12; away += 3)
            {
                int x = i + Mathf.RoundToInt(direction.x * away), y = j + Mathf.RoundToInt(direction.y * away);
                if (x < 0 || y < 0 || x > last || y > last || water.IsWet(x, y))
                    break;
                if (ground[x, y] < level - 0.7f)
                    return true;
            }
        }
        return false;
    }

    [TestCase(3)]
    [TestCase(8)]
    public void PondsAndLakesLieInHollows(int seed)
    {
        Hills(seed);
        WaterSettings s = Settings;
        var sampler = new TerrainHeightSampler(world.Generator, s);
        var lakes = new List<LakeFeature>();
        LakeGenerator.GatherForRect(-Corner, Corner, s, sampler, lakes);
        List<RiverPath> rivers = Rivers();
        Assert.That(lakes.Count(l => l.Type == WaterBodyType.Pond), Is.GreaterThan(10));
        foreach (LakeFeature lake in lakes)
        {
            string name = $"{lake.Type} at {lake.Center}, radius {lake.Radius}";
            var banks = new List<float>();
            for (int k = 0; k < 24; k++)
            {
                float angle = k * Mathf.PI / 12f;
                var outward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Vector2 bank = lake.Center + outward * (lake.ShapeRadius(angle) + 4f), shore = lake.Center + outward * (lake.ShapeRadius(angle) * 0.97f);
                banks.Add(lake.ApplyTo(bank.x, bank.y, sampler.SampleBaseHeight(bank.x, bank.y)) - lake.Level);
                Assert.That(lake.ApplyTo(shore.x, shore.y, sampler.SampleBaseHeight(shore.x, shore.y)), Is.GreaterThan(lake.Level), name + ": its shore is above the water all around");
            }
            Assert.That(banks.Min(), Is.GreaterThan(0.3f), name + " doesn't leak");
            Assert.That(banks.Average(), Is.LessThan(2f + 0.02f * lake.Radius), name + " is not a pit");
            Assert.That(banks.Max(), Is.LessThan(4f + 0.04f * lake.Radius), name + " has no wall beside it");
            Assert.That(lake.ApplyTo(lake.Center.x, lake.Center.y, sampler.SampleBaseHeight(lake.Center.x, lake.Center.y)), Is.LessThan(lake.Level - 0.5f), name + " is deep enough");

            if (lake.Type != WaterBodyType.Pond)
                continue;
            foreach (RiverPath river in rivers)
                for (int i = 0; i < river.Points.Length; i++)
                    Assert.That(Vector2.Distance(river.Points[i], lake.Center), Is.GreaterThan(lake.ShapeRadius(0f) * 0.5f + river.HalfWidth[i]), name + ": no river runs through it");
        }
    }

    [Test]
    public void TheLandBehindTheBeachLiesAboveTheSea()
    {
        // A plain whose hollows are far deeper than it is high.
        world = new GeneratedWorld(4).Set("enableWater", true).Set("spawnLandRadius", 0f).Set("oceanThreshold", -0.1f).Set("continentScaleMultiplier", 4f)
            .Set("coastCliffFrequency", 0f).Set("seaStackChance", 0f).Set("islandFrequency", 0f);
        Biome plain = world.AddBiome("Plain", 6f).BiomePrefab;
        plain.baseElevation = -3f;
        WaterSettings s = Settings;
        var sampler = new TerrainHeightSampler(world.Generator, s);
        int coast = 0, beach = 0;
        float lowestInland = float.MaxValue;
        for (float z = -1500f; z <= 1500f; z += 15f)
            for (float x = -1500f; x <= 1500f; x += 15f)
            {
                float distance = OceanGenerator.LandSide(s, x, z) / s.ContinentGradient, height = sampler.SampleBaseHeight(x, z);
                if (distance > 1f && distance < 450f)
                {
                    coast++;
                    Assert.That(height, Is.GreaterThan(s.SeaLevel), $"{distance:0} units from the sea, at ({x}, {z})");
                }
                else if (distance < -2f && distance > -15f)
                {
                    beach++;
                    Assert.That(height, Is.LessThan(s.SeaLevel - 0.1f), $"the beach goes on below the water, at ({x}, {z})");
                }
                else if (distance > 1200f)
                    lowestInland = Mathf.Min(lowestInland, height);
            }
        Assert.That(coast, Is.GreaterThan(100));
        Assert.That(beach, Is.GreaterThan(5));
        Assert.That(lowestInland, Is.EqualTo(float.MaxValue).Or.LessThan(20f));
    }

    // ------------------------------------------------------------------ the waterline

    /// <summary>
    /// How far apart two lines are where they cross the squares of a chunk's mesh, in squares: where the ground comes out of the water, and where the
    /// waterline should run. Large differences that change from square to square are a zigzag.
    /// </summary>
    /// <param name="inland">For a place in the world: below 0 on the one side of the waterline and above on the other.</param>
    private static void CompareLines(ObjectPlacementEngine.ChunkInput chunk, int step, float level, Func<float, float, float> inland, List<float> apart)
    {
        for (int j = 0; j < chunk.Span; j += step)
            for (int i = 0; i < chunk.Span; i += step)
            {
                float side = inland(chunk.OriginX + i, chunk.OriginY + j), ground = chunk.HeightMap[i, j] - level;
                for (int k = 0; k < 2; k++)
                {
                    int x = i + (k == 0 ? step : 0), y = j + (k == 0 ? 0 : step);
                    float nextSide = inland(chunk.OriginX + x, chunk.OriginY + y), nextGround = chunk.HeightMap[x, y] - level;
                    if (side * nextSide < 0f && ground * nextGround < 0f)
                        apart.Add(Mathf.Abs(side / (side - nextSide) - ground / (ground - nextGround)));
                }
            }
    }

    [TestCase(0f, 1, 0f)]
    [TestCase(1f, 1, 0f)]
    [TestCase(1f, 3, 0f)]
    [TestCase(1f, 1, 160f)]   // around a small island at the spawn point the coast is far steeper than usual
    public void TheEdgeOfTheSeaIsALineAndNotAZigzag(float cliffs, int levelOfDetail, float spawnLand)
    {
        world = new GeneratedWorld(4).Set("enableWater", true).Set("spawnLandRadius", spawnLand).Set("oceanThreshold", spawnLand > 0f ? 0.35f : 0f)
            .Set("continentScaleMultiplier", spawnLand > 0f ? 30f : 3f).Set("coastCliffFrequency", cliffs).Set("coastCliffHeight", 25f)
            .Set("seaStackChance", 0f).Set("islandFrequency", 0f).Set("levelOfDetail", levelOfDetail)
            .Set("enableRivers", false).Set("enableLakes", false).Set("enablePonds", false);
        world.AddBiome("Grassland", 6f);
        WaterSettings s = Settings;
        int span = world.Generator.ChunkSize - 1;
        var apart = new List<float>();
        for (int z = -4; z <= 3; z++)
            for (int x = -4; x <= 3; x++)
            {
                int inland = 0;
                for (int k = 0; k < 25; k++)
                    inland += OceanGenerator.LandSide(s, (x + k % 5 * 0.25f) * span, (z + k / 5 * 0.25f) * span) > 0f ? 1 : 0;
                if (inland > 3 && inland < 22 && apart.Count < 300)   // (chunks with a coast)
                    CompareLines(world.Chunk(x, z), s.LodCells, s.SeaLevel, (px, py) => OceanGenerator.LandSide(s, px, py), apart);
            }
        Assert.That(apart.Count, Is.GreaterThan(100));
        Assert.That(apart.Average(), Is.LessThan(0.07f));
        Assert.That(apart.Count(a => a > 0.4f), Is.LessThan(0.02f * apart.Count));
    }

    [TestCase(3, 1)]
    [TestCase(8, 1)]
    [TestCase(8, 3)]
    public void TheShoresOfLakesAndPondsAreLinesAndNotStaircases(int seed, int levelOfDetail)
    {
        Hills(seed);
        world.Set("levelOfDetail", levelOfDetail).Set("enableRivers", false);
        WaterSettings s = Settings;
        var sampler = new TerrainHeightSampler(world.Generator, s);
        int span = world.Generator.ChunkSize - 1;
        var apart = new List<float>();
        var all = new List<LakeFeature>();
        LakeGenerator.GatherForRect(-Corner, Corner, s, sampler, all);
        foreach (LakeFeature lake in all)
            if (apart.Count < 300)
                CompareLines(world.Chunk(Mathf.FloorToInt(lake.Center.x / span), Mathf.FloorToInt(lake.Center.y / span)), s.LodCells, lake.WaterLevel,
                    (x, y) => lake.TryGetLocal(x, y, out float rho, out _) ? rho - LakeFeature.InnerFraction : 1f, apart);
        Assert.That(apart.Count, Is.GreaterThan(100));
        Assert.That(apart.Average(), Is.LessThan(0.07f));
        Assert.That(apart.Count(a => a > 0.4f), Is.LessThan(0.02f * apart.Count));
    }
}
#endif
