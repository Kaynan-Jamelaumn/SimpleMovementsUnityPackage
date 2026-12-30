#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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

    [TestCase(14, 350f, 26f)]
    [TestCase(34, 260f, 26f)]
    [TestCase(5, 190f, 26f)]   // as many as there is hardly room for
    [TestCase(8, 230f, 60f)]   // and wide ones
    public void RiversThatMeetGoOnAsOne(int seed, float spacing, float mouthWidth)
    {
        Hills(seed);
        world.Set("riverSpacing", spacing).Set("riverMouthWidth", mouthWidth);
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
        NoneRunsThroughAnother(rivers);
    }

    /// <summary>Whatever is switched off: there is no setting with which rivers cross at different heights, with walls of water between them.</summary>
    [TestCase("enableOceans")]
    [TestCase("enableLakes")]
    [TestCase("enablePonds")]
    [TestCase("enableWaterfalls")]
    public void NoSwitchLetsRiversRunThroughEachOther(string field)
    {
        Hills(14);
        world.Set("riverSpacing", 230f).Set(field, false);
        List<RiverPath> rivers = Rivers();
        Assert.That(rivers.Count(r => r.JoinsRiver != null), Is.GreaterThan(2));
        NoneRunsThroughAnother(rivers);
    }

    /// <summary>Nowhere a river runs through another one whose water has another height. (Beyond the end of one there is only the other.)</summary>
    private static void NoneRunsThroughAnother(List<RiverPath> rivers)
    {
        foreach (RiverPath one in rivers)
            foreach (RiverPath other in rivers)
            {
                if (one == other || !one.Intersects(other.BoundsMin, other.BoundsMax))
                    continue;
                for (int i = 0; i < one.Points.Length; i++)
                    if (Distance(other, one.Points[i], out float level, out float halfWidth, out bool isEnd) < halfWidth && !isEnd)
                        Assert.That(one.Surface[i], Is.EqualTo(level).Within(1f + 0.03f * halfWidth), $"two rivers at {one.Points[i]}");   // (they have a slope)
            }
    }

    /// <summary>Two rivers are one from where they meet, with the water of both: the squares of their widths add up, as far as rivers get that wide.</summary>
    [TestCase(14, 350f)]
    [TestCase(5, 190f)]
    public void ARiverHasTheWaterOfThoseThatFlowIntoIt(int seed, float spacing)
    {
        Hills(seed);
        world.Set("riverSpacing", spacing).Set("riverMouthWidth", 26f).Set("riverWidthVariation", 0f);
        int meetings = 0;
        var narrow = new List<string>();
        foreach (RiverPath river in Rivers())
        {
            RiverPath into = river.JoinsRiver;
            if (into == null)
                continue;
            // How wide (half of it) both are a little further up, and how wide the one is a little further down.
            Vector2 mouth = river.Points[river.Points.Length - 1];
            int at = Enumerable.Range(0, into.Points.Length).OrderBy(k => (into.Points[k] - mouth).sqrMagnitude).First();
            float its = Widest(river, 0, river.Points.Length - 1, 60f, 120f), above = Widest(into, 0, at, 40f, 90f), below = Widest(into, at + 1, into.Points.Length, 0f, 60f);
            if (below <= 0f)
                continue;   // (right at the end of the other one)
            meetings++;
            if (below < Mathf.Min(13f, Mathf.Sqrt(its * its + above * above)) - 0.6f)
                narrow.Add($"{above:0.0} and {its:0.0} make {below:0.0} at {mouth}");

            float Widest(RiverPath of, int from, int to, float nearest, float farthest)
            {
                float widest = 0f;
                for (int i = from; i < to; i++)
                    if (Vector2.Distance(of.Points[i], mouth) is float away && away >= nearest && away <= farthest)
                        widest = Mathf.Max(widest, of.HalfWidth[i]);
                return widest;
            }
        }
        Assert.That(meetings, Is.GreaterThan(2));
        Assert.That(narrow.Count, Is.LessThanOrEqualTo(meetings / 5), $"of {meetings} meetings: {string.Join(", ", narrow)}");   // (in a tight bend there is no room)
    }

    /// <summary>A river that comes along beside the other one, or even runs past the place where it flows in, turns there in a bend and not in a corner.</summary>
    [TestCase(8100)]
    [TestCase(17100)]
    public void ATributaryTurnsInABend(int seed)
    {
        Hills(seed);
        world.Set("riverSpacing", 250f);
        int tributaries = 0;
        foreach (RiverPath river in Rivers().Where(r => r.JoinsRiver != null))
        {
            tributaries++;
            int n = river.Points.Length;
            for (int i = 1; i < n - 1; i++)
            {
                Vector2 here = river.Points[i];
                if (Distance(river.JoinsRiver, here, out _, out float half, out _) < half + river.HalfWidth[i] || (river.SourceLake != null && river.SourceLake.DistanceFrom(here) < 0f))
                    continue;   // (in other water, where nobody sees it)
                int from = i, to = i;
                while (from > 0 && Vector2.Distance(river.Points[from], here) < 4f)
                    from--;
                while (to < n - 1 && Vector2.Distance(river.Points[to], here) < 4f)
                    to++;
                Assert.That(Vector2.Angle(here - river.Points[from], river.Points[to] - here), Is.LessThan(50f), $"at {here}");
            }
        }
        Assert.That(tributaries, Is.GreaterThan(5));
    }

    /// <summary>
    /// Where a small river flows into the first steps of a bigger one, it is that one's upper course: the river goes on as wide as it comes there, and gets wider from
    /// there little by little.
    /// </summary>
    [Test]
    public void ARiverGoesOnAsWideAsItsUpperCourse()
    {
        int places = 0;
        foreach (int seed in new[] { 3, 5, 8, 14, 21, 34, 5000, 12000 })
        {
            Hills(seed);
            world.Set("riverSpacing", 150f).Set("riverMouthWidth", 40f).Set("enablePonds", false);
            WaterSettings s = Settings;
            var sampler = new TerrainHeightSampler(world.Generator, s);
            foreach (RiverPath river in Rivers().Where(r => r.GoesOn))
            {
                RiverPath upper = RiverGenerator.UpperCourseOf(river, s, sampler);
                Assert.That(upper, Is.Not.Null, "its upper course is there");
                Assert.That(upper.JoinsRiver, Is.SameAs(river));
                Assert.That(Vector2.Distance(upper.Points[upper.Points.Length - 1], river.Points[0]), Is.LessThan(25f), $"seed {seed}: it begins at {river.Points[0]}, where that one ends");
                places++;
                // (Others may flow in at the same place: they are its upper course too, and it is as wide as the widest of them.)
                float comes = 0f, arc = 0f;
                foreach (RiverPath other in Rivers().Where(r => r.JoinsRiver == river && Vector2.Distance(r.Points[r.Points.Length - 1], river.Points[0]) < 60f))
                    comes = Mathf.Max(comes, other.HalfWidth[other.Points.Length - 1]);
                for (int i = 0; i < river.Points.Length && arc < 60f; i++)
                {
                    arc += i > 0 ? Vector2.Distance(river.Points[i - 1], river.Points[i]) : 0f;
                    Assert.That(river.HalfWidth[i], Is.LessThan(1.3f * comes + 1f + 0.22f * arc), $"seed {seed}: half the width {arc:0} units below {river.Points[0]}, where {comes:0.0} comes in");
                }
            }
            world.Dispose();
        }
        Assert.That(places, Is.GreaterThan(3));
    }

    /// <summary>Wide rivers in hilly land are led to each other over a long way, along slopes that lie lower: they still arrive at the level of the other one.</summary>
    [Test]
    public void WideRiversArriveAtTheSameLevel()
    {
        int meetings = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            Hills(seed * 1000);
            world.Set("riverSpacing", 230f).Set("riverMouthWidth", 58f).Set("riverMaxLength", 1500f).Set("enablePonds", false);
            foreach (RiverPath river in Rivers().Where(r => r.JoinsRiver != null))
            {
                Vector2 end = river.Points[river.Points.Length - 1];
                Distance(river.JoinsRiver, end, out float level, out _, out _);
                Assert.That(river.Surface[river.Surface.Length - 1], Is.EqualTo(level).Within(0.06f), $"seed {seed * 1000}: the river that ends at {end}");
                meetings++;
            }
            world.Dispose();
        }
        Assert.That(meetings, Is.GreaterThan(15));
    }

    /// <summary>What flows out of a lake never comes back to it, nor into one that lies higher; and no river stands higher than the lake it comes from.</summary>
    [TestCase(3)]
    [TestCase(8)]
    [TestCase(14)]
    public void WaterLeavesALakeForGood(int seed)
    {
        Hills(seed);
        world.Set("lakeSpacing", 350f).Set("lakeOutletChance", 1f).Set("riverSpacing", 260f);
        int outlets = 0;
        foreach (RiverPath river in Rivers().Where(r => r.SourceLake != null))
        {
            LakeFeature lake = river.SourceLake;
            string name = $"the outlet of the lake at {lake.Center}";
            outlets++;
            bool left = false;
            for (int i = 0; i < river.Points.Length; i++)
            {
                Vector2 from = river.Points[i] - lake.Center;
                float rho = from.magnitude / lake.ShapeRadius(Mathf.Atan2(from.y, from.x));
                left |= rho > 1.3f;
                Assert.That(left && rho < 1f, Is.False, name + " comes back to it");
                Assert.That(river.Surface[i], Is.LessThanOrEqualTo(lake.Level + 1e-3f), name + " is not higher than the lake");
            }
            var seen = new HashSet<RiverPath>();
            RiverPath end = river;
            while (end.EndsIn != null && seen.Add(end))
                end = end.EndsIn;
            Assert.That(end.EndsIn, Is.Null, name + " runs in a circle");
            Assert.That(end.TerminalLake, Is.Not.SameAs(lake));
        }
        Assert.That(outlets, Is.GreaterThan(2));
    }

    /// <summary>Water wells up in the side of a mountain or in a hollow, and not on the top of a crest or on a saddle: the land rises behind it.</summary>
    [Test]
    public void SpringsAreNotOnTopOfCrests()
    {
        int springs = 0, crests = 0;
        foreach (int seed in new[] { 3, 11, 12000, 31000, 47000 })
        {
            Mountains(seed);
            var sampler = new TerrainHeightSampler(world.Generator, Settings);
            foreach (RiverPath river in Rivers().Where(r => r.SourceLake == null && !r.GoesOn))
            {
                Vector2 spring = river.Course.Points[0], away = (spring - river.Course.Points[2]).normalized;
                springs++;
                crests += sampler.SampleBaseHeight(spring.x + 25f * away.x, spring.y + 25f * away.y) < sampler.SampleBaseHeight(spring.x, spring.y) - 2f ? 1 : 0;
            }
            world.Dispose();
        }
        Assert.That(springs, Is.GreaterThan(20));
        Assert.That(crests, Is.LessThan(0.1f * springs), $"of {springs} springs have land behind them that falls away");
    }

    /// <summary>
    /// A spring lies in the slope as the river does further down: behind it the land rises at once, and no flat place is cut out of the mountain. On level ground its
    /// water is shallow at first; on a slope such a thin film would have ragged edges.
    /// </summary>
    [Test]
    public void SpringsLieInTheSlope()
    {
        int steep = 0, level = 0;
        float cut = 0f;
        foreach (int seed in new[] { 3, 11, 12000 })
        {
            Mountains(seed);
            world.Set("enableLakes", false).Set("enablePonds", false).Set("enableOceans", false);
            Look();
            world.Dispose();
            Hills(seed);
            Look();
            world.Dispose();
        }
        Assert.That(steep, Is.GreaterThan(10));
        Assert.That(level, Is.GreaterThan(2));
        Assert.That(cut / steep, Is.LessThan(14f), "how much is cut out of the land behind the springs in steep slopes, on average");

        void Look()
        {
            WaterSettings s = Settings;
            var sampler = new TerrainHeightSampler(world.Generator, s);
            foreach (RiverPath river in Rivers().Where(r => r.SourceLake == null && !r.GoesOn))
            {
                RiverCourse course = river.Course;
                Assert.That(river.HalfWidth[0], Is.LessThan(0.2f * RiverGenerator.NarrowestHalf(s)), $"it wells up in one place, at {river.Points[0]}");
                Vector2 spring = river.Points[0], back = (spring - river.Points[1]).normalized;
                float here = sampler.SampleBaseHeight(spring.x, spring.y), slope = (course.Natural[0] - sampler.SampleBaseHeight(spring.x - 14f * back.x, spring.y - 14f * back.y)) / 14f;
                if (slope < 0.03f && slope > -0.03f)
                {
                    level++;
                    Assert.That(course.Depth[0], Is.LessThan(0.2f), $"the depth of the spring at {spring}, on level ground");
                }
                Vector2 behind = spring + back * (river.HalfWidth[0] + 14f);
                if (sampler.SampleBaseHeight(behind.x, behind.y) - here < 0.45f * 14f)
                    continue;
                steep++;
                if (slope > 0.25f)
                    Assert.That(course.Depth[0], Is.GreaterThan(0.3f), $"the depth of the spring at {spring}, on a steep slope");
                var raster = new RiverRaster(1);
                RiverGenerator.Rasterize(new List<RiverPath> { river }, s, new Vector2(Mathf.Round(behind.x), Mathf.Round(behind.y)), 1, raster);
                cut += Mathf.Max(0f, sampler.SampleBaseHeight(Mathf.Round(behind.x), Mathf.Round(behind.y)) - raster.Carve[0]);
            }
        }
    }

    /// <summary>Beside a river that runs along a steep slope or a sharp ridge the bank has to be raised - and comes down to the land behind it, instead of ending in a wall.</summary>
    [Test]
    public void RaisedBanksComeDownToTheLand()
    {
        float most = 0f;
        int beside = 0;
        foreach (int seed in new[] { 3, 21, 12000 })
        {
            Mountains(seed);
            world.Set("enableLakes", false).Set("enablePonds", false).Set("enableOceans", false);
            WaterSettings s = Settings;
            var sampler = new TerrainHeightSampler(world.Generator, s);
            float reach = RiverGenerator.BankWidth(s) + 14f;
            for (int z = -2; z <= 1; z++)
                for (int x = -2; x <= 1; x++)
                {
                    PlacementFields fields = world.Chunk(x, z).Fields;
                    float[] fromRiver = fields.FeatureDistance[(int)WaterBodyType.River], fromLake = fields.FeatureDistance[(int)WaterBodyType.Lake];
                    for (int k = 0; k < fields.Heights.Length; k++)
                    {
                        if (float.IsInfinity(fromRiver[k]) || fromLake[k] < 80f)   // (a river may end in a lake of its own)
                            continue;
                        float atX = fields.OriginX + k % fields.Size, atZ = fields.OriginY + k / fields.Size, up = fields.Heights[k] - sampler.SampleBaseHeight(atX, atZ);
                        if (fromRiver[k] < reach - 1.5f)
                        {
                            most = Mathf.Max(most, up);
                            continue;
                        }
                        beside++;
                        Assert.That(up, Is.LessThan(1.5f), $"seed {seed}: the land {fromRiver[k]:0.0} units beside the water, at ({atX}, {atZ})");
                    }
                }
            world.Dispose();
        }
        Assert.That(beside, Is.GreaterThan(3000));
        Assert.That(most, Is.GreaterThan(1.5f), "there are raised banks");
    }

    /// <summary>High, steep mountains with many streams.</summary>
    private void Mountains(int seed)
    {
        world = new GeneratedWorld(seed);
        world.Set("enableWater", true).Set("riverSpacing", 260f).Set("riverChance", 1f).Set("riverMinLength", 100f).Set("riverMaxLength", 900f).Set("riverMinSpringElevation", 2f)
            .Set("levelOfDetail", 1);
        Biome mountains = world.AddBiome("Mountains", 90f).BiomePrefab;
        mountains.landform = LandformType.Mountains;
        mountains.riverSpringLikelihood = 3f;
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

    /// <summary>
    /// Where there are very many rivers they are followed less far than River Max Length allows. That must not change what a place gets: every chunk finds the rivers that
    /// come to it, however far away their springs are.
    /// </summary>
    [Test]
    public void RiversAreFollowedAsFarAsChunksLookForThem()
    {
        Hills(8);
        world.Set("riverSpacing", 60f).Set("riverMinLength", 100f).Set("riverMaxLength", 5000f).Set("enablePonds", false).Set("oceanThreshold", -0.6f).Set("lakeChance", 0.4f);
        WaterSettings s = Settings;
        Assert.That(s.RiverFollowed, Is.EqualTo(480f), "eight times River Spacing");
        world.Set("riverMaxLength", 300f);
        Assert.That(Settings.RiverFollowed, Is.EqualTo(300f), "never more than River Max Length");
        world.Set("riverMaxLength", 5000f).Set("riverMinLength", 900f);
        Assert.That(Settings.RiverFollowed, Is.EqualTo(1800f), "and far enough for the shortest rivers wanted");
        world.Set("riverMinLength", 100f);
        s = Settings;
        var sampler = new TerrainHeightSampler(world.Generator, s);
        var all = new List<RiverPath>();
        RiverGenerator.Gather(new Vector2(-250f, -250f), new Vector2(250f, 250f), s, sampler, all);
        Assert.That(all.Count, Is.GreaterThan(5));
        foreach (RiverPath river in all)
        {
            Vector2 end = river.Points[river.Points.Length - 1];
            Assert.That(river.Course.Points.Max(p => Vector2.Distance(p, river.Course.Points[0])), Is.LessThan(s.RiverFollowed + 20f), "no further from its source than that");
            var there = new List<RiverPath>();
            RiverGenerator.Gather(end, end, s, sampler, there);
            Assert.That(there, Does.Contain(river), $"at {end}, where it ends");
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

    /// <summary>A volcano across the coast would bury the beach on the one side, and drag the land behind it down to the seafloor on the other.</summary>
    [TestCase(4)]
    [TestCase(21000)]
    public void NoVolcanoStandsAcrossACoast(int seed)
    {
        world = new GeneratedWorld(seed).Set("enableWater", true).Set("enableVolcanoes", true).Set("volcanoSpacing", 1500f).Set("volcanoChance", 1f)
            .Set("volcanoMinRadius", 200f).Set("volcanoMaxRadius", 320f).Set("spawnLandRadius", 0f).Set("continentScaleMultiplier", 8f).Set("oceanThreshold", -0.05f);
        world.AddBiome("Grassland", 6f);
        WaterSettings s = Settings;
        List<VolcanoFeature> volcanoes = VolcanoGenerator.InArea(LandformSettings.From(world.Generator), new TerrainHeightSampler(world.Generator, s), new Vector2(-9000f, -9000f), new Vector2(9000f, 9000f));
        Assert.That(volcanoes.Count(v => !v.AtSea), Is.GreaterThan(5));
        Assert.That(volcanoes.Count(v => v.AtSea), Is.GreaterThan(5));
        foreach (VolcanoFeature volcano in volcanoes)
            for (int k = 0; k < 100; k++)
            {
                float angle = k * 0.63f, r = volcano.Radius * 1.05f * (k % 10) / 9f;
                float side = OceanGenerator.LandSide(s, volcano.Center.x + Mathf.Cos(angle) * r, volcano.Center.y + Mathf.Sin(angle) * r);
                Assert.That(side < 0f, Is.EqualTo(volcano.AtSea), $"the volcano at {volcano.Center}, {r:0} units from its middle");
            }
    }

    // ------------------------------------------------------------------ seeds, and one world after the other

    /// <summary>The seed can be any number: with a large one, the coast, the climate and the borders of the biomes still change bit by bit and not in steps.</summary>
    [TestCase(3)]
    [TestCase(2000000)]
    [TestCase(1234567891)]
    [TestCase(-1987654321)]
    public void NothingComesInStepsWithALargeSeed(int seed)
    {
        world = new GeneratedWorld(seed).Set("enableWater", true).Set("spawnLandRadius", 0f);
        world.AddBiome("Grassland", 6f);
        WaterSettings s = Settings;
        const int Places = 2000;
        float[] coast = new float[Places], warmth = new float[Places], rain = new float[Places];
        for (int i = 0; i < Places; i++)
        {
            float x = -3000f + 1.5f * i, y = 700f + 0.4f * i;
            coast[i] = OceanGenerator.LandSide(s, x, y) / s.ContinentGradient;
            warmth[i] = 1000f * ClimateGenerator.GetTemperature(new Vector2(x, y), seed, 1000f);
            rain[i] = 1000f * ClimateGenerator.GetMoisture(new Vector2(x, y), seed, 1000f);
        }
        foreach (float[] line in new[] { coast, warmth, rain })
        {
            int still = 0;
            for (int i = 1; i < Places; i++)
            {
                Assert.That(Mathf.Abs(line[i] - line[i - 1]), Is.LessThan(25f), "from one place to the next, " + i);
                still += line[i] == line[i - 1] ? 1 : 0;
            }
            Assert.That(still, Is.LessThan(Places / 10), "places with exactly the value of the one before");
        }
    }

    /// <summary>What a thread of a world that has gone still works out must not become a part of the next one.</summary>
    [Test]
    public void ANewWorldWaitsForTheThreadsOfTheOneBefore()
    {
        world = new GeneratedWorld(3);
        var pool = new TerrainWorkerPool(2, "Test");
        int working = 0, finished = 0;
        using (var begun = new CountdownEvent(2))
        {
            for (int i = 0; i < 6; i++)
                pool.Enqueue(() =>
                {
                    Interlocked.Increment(ref working);
                    try
                    {
                        if (begun.CurrentCount > 0)
                            begun.Signal();
                        for (int k = 0; k < 2000; k++)
                        {
                            TerrainWorkerPool.GiveUpIfStopped();
                            Thread.Sleep(5);
                        }
                        Interlocked.Increment(ref finished);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref working);
                    }
                });
            Assert.That(begun.Wait(5000), "they work");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            pool.Dispose();
            WaterGenerator.ClearCaches();
            Assert.That(Volatile.Read(ref working), Is.EqualTo(0), "threads of the old world still at work");
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(3000), "they give up at once");
        }
        Assert.That(finished, Is.EqualTo(0));
        TerrainWorkerPool.GiveUpIfStopped(); // (nothing to a thread that belongs to nobody)
    }

    /// <summary>A server without a graphics card, a far chunk without objects and one that is walked on have the very same ground and water.</summary>
    [TestCase(1)]
    [TestCase(6)]
    public void TheGroundIsTheSameWhoeverAsks(int levelOfDetail)
    {
        Hills(3);
        world.Set("levelOfDetail", levelOfDetail).Set("oceanThreshold", -0.05f);
        foreach (string slot in new[] { "oceanMaterial", "lakeMaterial", "riverMaterial" })
            world.Set(slot, world.Water(slot));
        int span = world.Generator.ChunkSize - 1, wet = 0, sea = 0;
        for (int z = -1; z <= 1; z++)
            for (int x = -2; x <= 0; x++)
            {
                var offset = new Vector2(x * span, z * span);
                float[,] full = HeightGenerator.GenerateHeightMap(world.Generator, offset, true, out _, out WaterMapData fullWater, out _, world.Looks);
                for (int way = 0; way < 3; way++)
                {
                    float[,] other = HeightGenerator.GenerateHeightMap(world.Generator, offset, way == 1, out _, out WaterMapData water, out _, way == 2 ? world.Looks : null);
                    for (int j = 0; j <= span; j++)
                        for (int i = 0; i <= span; i++)
                        {
                            if (other[i, j] != full[i, j] || water.Type[i, j] != fullWater.Type[i, j])
                                Assert.Fail($"({i}, {j}) of chunk ({x}, {z}), {(way == 0 ? "bare" : way == 1 ? "with objects" : "with waves")}: ground {other[i, j]} and {full[i, j]}, water {water.Type[i, j]} and {fullWater.Type[i, j]}");
                            wet += fullWater.IsWet(i, j) ? 1 : 0;
                            sea += fullWater.Type[i, j] == WaterBodyType.Ocean ? 1 : 0;
                        }
                }
            }
        Assert.That(wet, Is.GreaterThan(10000));
        Assert.That(sea, Is.GreaterThan(3000));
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

    /// <summary>A dedicated server draws nothing, and in a world without objects it doesn't place any either: its ground is still that of the players, at the coast too.</summary>
    [Test]
    public void AServerHasTheSameCoastAsTheGame()
    {
        world = new GeneratedWorld(4).Set("enableWater", true).Set("spawnLandRadius", 0f).Set("oceanThreshold", 0f).Set("continentScaleMultiplier", 3f)
            .Set("coastCliffFrequency", 1f).Set("oceanMaterial", null);
        world.Set("oceanMaterial", world.Water("Sea"));
        world.AddBiome("Grassland", 6f);
        int span = world.Generator.ChunkSize - 1, coasts = 0;
        for (int z = -2; z <= 1; z++)
            for (int x = -2; x <= 1; x++)
            {
                var corner = new Vector2(x * span, z * span);
                float[,] game = HeightGenerator.GenerateHeightMap(world.Generator, corner, true, out _, out WaterMapData water, out _, world.Looks);
                float[,] server = HeightGenerator.GenerateHeightMap(world.Generator, corner, false, out _, out _, out _);
                coasts += water.WetCells > 0 && water.WetCells < game.Length ? 1 : 0;
                Assert.That(server, Is.EqualTo(game), $"chunk ({x}, {z})");
            }
        Assert.That(coasts, Is.GreaterThan(3));
    }

    /// <summary>
    /// While the swell is up the sea reaches a little way up a low beach. Its surface goes on under the ground there, in the chunk beyond the border too - but nobody
    /// swims in it and nothing takes it for water.
    /// </summary>
    [Test]
    public void TheSeaGoesOnUnderALowBeach()
    {
        world = new GeneratedWorld(4).Set("enableWater", true).Set("spawnLandRadius", 0f).Set("oceanThreshold", 0f).Set("continentScaleMultiplier", 3f)
            .Set("coastCliffFrequency", 0f).Set("levelOfDetail", 1).Set("enableRivers", false).Set("enableLakes", false).Set("enablePonds", false).Set("oceanMaterial", null);
        world.Set("oceanMaterial", world.Water("Sea"));
        world.AddBiome("Grassland", 6f);
        const float Low = 0.24f;   // (metres above the sea)
        int beach = 0, step = Settings.LodCells;
        float sea = Settings.SeaLevel;
        for (int z = -2; z <= 1; z++)
            for (int x = -2; x <= 1; x++)
            {
                ObjectPlacementEngine.ChunkInput chunk = world.Chunk(x, z);
                WaterMeshData mesh = world.WaterMesh(x, z);
                if (mesh == null)
                    continue;
                var drawn = new HashSet<(int, int)>();
                foreach (List<int> triangles in mesh.submeshTriangles)
                    for (int t = 0; t < triangles.Count; t += 3)
                    {
                        Vector3 middle = (mesh.vertices[triangles[t]] + mesh.vertices[triangles[t + 1]] + mesh.vertices[triangles[t + 2]]) / 3f;
                        drawn.Add((Mathf.FloorToInt(middle.x / step), Mathf.FloorToInt(middle.z / step)));
                    }
                int squares = chunk.Span / step;
                bool Wet(int i, int j) => i >= 0 && j >= 0 && i < squares && j < squares
                    && (chunk.Water.IsWet(i * step, j * step) || chunk.Water.IsWet((i + 1) * step, j * step) || chunk.Water.IsWet(i * step, (j + 1) * step) || chunk.Water.IsWet((i + 1) * step, (j + 1) * step));
                for (int j = 0; j < squares; j++)
                    for (int i = 0; i < squares; i++)
                    {
                        if (Wet(i, j) || !Enumerable.Range(0, 9).Any(k => Wet(i + k % 3 - 1, j + k / 3 - 1)))
                            continue;
                        float lowest = Mathf.Min(Mathf.Min(chunk.HeightMap[i * step, j * step], chunk.HeightMap[(i + 1) * step, j * step]),
                            Mathf.Min(chunk.HeightMap[i * step, (j + 1) * step], chunk.HeightMap[(i + 1) * step, (j + 1) * step])) - sea;
                        var at = new Vector2((i + 0.5f) * step, (j + 0.5f) * step);
                        Assert.That(mesh.Drawn.At(at.x, at.y, out _), Is.Null, $"no water for anybody at {at} of chunk ({x}, {z})");
                        if (lowest < 0f || lowest > Low)
                            continue;
                        beach++;
                        Assert.That(drawn.Contains((i, j)), $"the sea under the beach, {lowest:0.00} above it, at {at} of chunk ({x}, {z})");
                    }
            }
        Assert.That(beach, Is.GreaterThan(100));
    }

    /// <summary>Rocks off a cliff coast stand in the sea. In the strip along the beach the ground is kept low: there they would be pressed flat, into a jagged spit.</summary>
    [TestCase(1)]
    [TestCase(6)]
    public void RocksStandClearOfTheBeach(int levelOfDetail)
    {
        world = new GeneratedWorld(7000).Set("enableWater", true).Set("spawnLandRadius", 0f).Set("oceanThreshold", 0f).Set("continentScaleMultiplier", 3f)
            .Set("coastCliffFrequency", 1f).Set("seaStackChance", 1f).Set("levelOfDetail", levelOfDetail);
        world.AddBiome("Grassland", 6f);
        WaterSettings s = Settings;
        int rock = 0, pressed = 0;
        for (float z = -1500f; z < 1500f; z += 5f)
            for (float x = -1500f; x < 1500f; x += 5f)
            {
                float top = SeaStacks.Apply(s, x, z, s.SeaLevel - 100f);
                if (top < s.SeaLevel + 1f)
                    continue;
                rock++;
                float side = OceanGenerator.LandSide(s, x, z);
                Assert.That(side, Is.LessThan(0f), $"on land at ({x}, {z})");
                if (OceanGenerator.KeepWaterline(s, top, OceanGenerator.DistanceToCoast(s, x, z, side)) < s.SeaLevel + 0.5f * (top - s.SeaLevel))
                    pressed++;
            }
        Assert.That(rock, Is.GreaterThan(300));
        Assert.That(pressed, Is.LessThan(0.01f * rock), $"places where less than half of a rock's height is left, of {rock}");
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
