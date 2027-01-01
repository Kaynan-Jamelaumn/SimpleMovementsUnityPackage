#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Edit Mode tests of beaches (<see cref="BiomePlacement.Beach"/>): they lie along the sea, are low and even, stay off cliffs and out of the land, and all chunks agree about them.
/// </summary>
public class BeachTests
{
    private GeneratedWorld world;
    private Biome meadow, beach, seabed;
    private WaterSettings water;
    private TerrainHeightSampler sampler;

    [SetUp]
    public void MakeWorld()
    {
        world = new GeneratedWorld(4711);
        meadow = world.AddBiome("Meadow").BiomePrefab;
        beach = world.AddBiome("Beach", 1f, 5f).BiomePrefab;
        beach.placement = BiomePlacement.Beach;
        beach.landform = LandformType.Dunes;
        beach.baseElevation = 0f;
        seabed = world.AddBiome("Seabed", 6f).BiomePrefab;
        seabed.placement = BiomePlacement.Ocean;
        seabed.landform = LandformType.SeaPlain;
        seabed.baseElevation = 0f;
        world.Set("enableWater", true).Set("enableOceans", true).Set("spawnLandRadius", 0f).Set("oceanThreshold", 0f).Set("coastCliffFrequency", 0f);
        Look();
    }

    [TearDown]
    public void RemoveWorld() => world.Dispose();

    private void Look()
    {
        water = WaterSettings.From(world.Generator);
        sampler = new TerrainHeightSampler(world.Generator, water);
    }

    private float ShareOf(Biome biome, Vector2 at)
    {
        float share = 0f;
        foreach (VoronoiBiomeGenerator.BiomeWeight b in sampler.GetTextureBlend(at.x, at.y))
            share += b.Biome == biome ? b.Weight : 0f;
        return share;
    }

    /// <summary>Places at the water's edge, and which way the land lies there.</summary>
    private List<(Vector2 at, Vector2 inland)> Shore(int count)
    {
        var found = new List<(Vector2, Vector2)>();
        for (int line = 0; line < 400 && found.Count < count; line++)
        {
            var from = new Vector2(-6000f + line * 97f % 12000f, -6000f + line * 331f % 12000f);
            float before = sampler.LandSideAt(from.x, from.y);
            for (float t = 10f; t < 1500f && found.Count < count; t += 10f)
            {
                Vector2 at = from + new Vector2(t, 0f);
                float side = sampler.LandSideAt(at.x, at.y);
                if (before < 0f != side < 0f)
                {
                    for (int k = 0; k < 20; k++)
                    {
                        float now = sampler.LandSideAt(at.x, at.y);
                        var slope = new Vector2(sampler.LandSideAt(at.x + 1f, at.y) - sampler.LandSideAt(at.x - 1f, at.y), sampler.LandSideAt(at.x, at.y + 1f) - sampler.LandSideAt(at.x, at.y - 1f)) * 0.5f;
                        if (slope.sqrMagnitude < 1e-14f)
                            break;
                        at -= slope * Mathf.Clamp(now / slope.sqrMagnitude, -40f / slope.magnitude, 40f / slope.magnitude);
                    }
                    var inland = new Vector2(sampler.LandSideAt(at.x + 2f, at.y) - sampler.LandSideAt(at.x - 2f, at.y), sampler.LandSideAt(at.x, at.y + 2f) - sampler.LandSideAt(at.x, at.y - 2f));
                    if (Mathf.Abs(sampler.LandSideAt(at.x, at.y)) < 1e-4f && inland.sqrMagnitude > 0f)
                        found.Add((at, inland.normalized));
                }
                before = side;
            }
        }
        Assert.GreaterOrEqual(found.Count, count, "this world has too little shore to test");
        return found;
    }

    // ------------------------------------------------------------------ where it is

    [Test]
    public void ABeachLiesOnBothSidesOfTheWaterline()
    {
        int sandy = 0, shallow = 0, land = 0, sea = 0;
        List<(Vector2 at, Vector2 inland)> shore = Shore(60);
        foreach ((Vector2 at, Vector2 inland) in shore)
        {
            sandy += ShareOf(beach, at + inland * 8f) > 0.5f ? 1 : 0;
            shallow += ShareOf(beach, at - inland * 8f) > 0.5f ? 1 : 0;
            land += ShareOf(meadow, at + inland * 170f) > 0.5f ? 1 : 0;
            sea += ShareOf(beach, at - inland * 170f) < 0.01f ? 1 : 0;
        }
        Assert.GreaterOrEqual(sandy, 54, "of 60 places just above the water");
        Assert.GreaterOrEqual(shallow, 54, "of 60 places just below it");
        // (170 units further on there may be another shore: a headland is narrow.)
        Assert.GreaterOrEqual(land, 40);
        Assert.GreaterOrEqual(sea, 40);
    }

    /// <summary>It is measured as the whole coast is: where the land rises faster from the sea, all of it is narrower.</summary>
    [Test]
    public void ItIsAsWideAsItIsSet()
    {
        beach.beach.widthVariation = 0f;
        beach.beach.width = 60f;
        Look();
        int near = 0, far = 0, count = 0;
        foreach ((Vector2 at, Vector2 inland) in Shore(40))
        {
            // Inland to where the coast is so far.
            float Share(float distance)
            {
                for (float t = 0f; t < 400f; t += 1f)
                    if (sampler.LandSideAt(at.x + inland.x * t, at.y + inland.y * t) / water.ContinentGradient >= distance)
                        return ShareOf(beach, at + inland * t);
                return -1f;
            }
            float inside = Share(42f), behind = Share(80f);
            if (inside < 0f || behind < 0f)
                continue;
            count++;
            near += inside > 0.5f ? 1 : 0;
            far += behind > 0.5f ? 1 : 0;
        }
        Assert.Greater(count, 25);
        Assert.GreaterOrEqual(near, count - 2);
        Assert.LessOrEqual(far, 2);
    }

    [Test]
    public void ThereIsNoneBelowCliffs()
    {
        world.Set("coastCliffFrequency", 1f);
        beach.beach.rockyShores = 0f;
        Look();
        float sum = 0f;
        foreach ((Vector2 at, Vector2 inland) in Shore(60))
            sum += ShareOf(beach, at + inland * 8f);
        Assert.Less(sum / 60f, 0.1f);
    }

    [Test]
    public void WithoutASeaThereIsNoBeach()
    {
        world.Set("enableOceans", false);
        Look();
        for (int i = 0; i < 400; i++)
            Assert.AreEqual(0f, ShareOf(beach, new Vector2(i % 20 * 300f - 3000f, i / 20 * 300f - 3000f)), "a beach is not to be a biome of the land");
    }

    [Test]
    public void TheFinderFindsIt()
    {
        Assert.IsTrue(BiomeFinder.Nearest(world.Generator, beach, Vector2.zero, out Vector2 place, 15000f, 20.0));
        Assert.Greater(ShareOf(beach, place), 0.5f);
        world.Set("enableOceans", false);
        Assert.IsFalse(BiomeFinder.Nearest(world.Generator, beach, Vector2.zero, out _, 1500f, 20.0));
    }

    // ------------------------------------------------------------------ what it is like

    [Test]
    public void ItIsLowAndEven()
    {
        int steep = 0, count = 0;
        foreach ((Vector2 at, Vector2 inland) in Shore(40))
            for (float t = 2f; t <= 22f; t += 4f)
            {
                Vector2 p = at + inland * t;
                if (ShareOf(beach, p) < 0.9f)
                    continue;
                float h = sampler.SampleBaseHeight(p.x, p.y) - water.SeaLevel;
                Assert.Less(h, 9f, "a beach is no hill");
                float dx = sampler.SampleBaseHeight(p.x + 1f, p.y) - sampler.SampleBaseHeight(p.x - 1f, p.y), dz = sampler.SampleBaseHeight(p.x, p.y + 1f) - sampler.SampleBaseHeight(p.x, p.y - 1f);
                steep += Mathf.Atan(0.5f * Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg > 24f ? 1 : 0;
                count++;
            }
        Assert.Greater(count, 100);
        Assert.Less(steep, count / 20 + 1);
    }

    [Test]
    public void NeighbouringChunksAgreeAboutIt()
    {
        int span = world.Generator.ChunkSize - 1, compared = 0;
        foreach ((Vector2 at, Vector2 _) in Shore(4))
        {
            int x = Mathf.FloorToInt(at.x / span), z = Mathf.FloorToInt(at.y / span);
            float[,] here = world.Loaded(x, z).Heights, right = world.Loaded(x + 1, z).Heights, above = world.Loaded(x, z + 1).Heights;
            for (int i = 0; i <= span; i++)
            {
                Assert.AreEqual(here[span, i], right[0, i], 2e-3f);
                Assert.AreEqual(here[i, span], above[i, 0], 2e-3f);
                compared++;
            }
        }
        Assert.Greater(compared, 0);
    }

    [Test]
    public void WhatIsListedInItGrowsOnlyThere()
    {
        BiomeInstance entry = System.Array.Find(world.Generator.BiomeDefinitions, b => b.BiomePrefab == beach);
        world.Add(entry, world.Post("Shell", 0.2f, 0.2f), 4f, o => o.water.placement = WaterPlacement.DryLand);
        int count = 0, span = world.Generator.ChunkSize - 1;
        foreach ((Vector2 at, Vector2 _) in Shore(3))
            foreach (ObjectPlacement placed in world.Place(Mathf.FloorToInt(at.x / span), Mathf.FloorToInt(at.y / span)).Objects)
            {
                Assert.Greater(ShareOf(beach, new Vector2(placed.Position.x, placed.Position.z)), 0.2f);
                Assert.Greater(placed.Position.y, water.SeaLevel - 0.5f);
                count++;
            }
        Assert.Greater(count, 20);
    }
}
#endif
