#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Where the terrain's objects go (<see cref="ObjectPlacementEngine"/>): always the same for the same world, never into
/// each other, never where their rules say no, and thick and thin the way the biome's clearings and patches say.
/// </summary>
public class PlacementTests
{
    private GeneratedWorld world;

    [SetUp]
    public void Begin() => world = new GeneratedWorld();

    [TearDown]
    public void End() => world.Dispose();

    private static float Apart(in ObjectPlacement a, in ObjectPlacement b) =>
        Vector2.Distance(new Vector2(a.Position.x, a.Position.z), new Vector2(b.Position.x, b.Position.z));

    private IEnumerable<ObjectPlacement> Of(IEnumerable<ObjectPlacement> all, BiomeObject def) =>
        all.Where(p => world.Generator.GetPlacementPlan().Types[p.Type].Def == def);

    /// <summary>Lets an object stand however steep and bumpy the ground is.</summary>
    private static void OnAnySlope(BiomeObject def)
    {
        def.slopeThreshold = 60f;
        def.ground.maxPenetration = 5f;
        def.ground.maxFloating = 5f;
    }

    /// <summary>A dense wood: trees with crowns above head height, bushes, boulders.</summary>
    private void Wood(out BiomeObject tree, out BiomeObject bush, out BiomeObject rock)
    {
        BiomeInstance forest = world.AddBiome("Forest");
        tree = world.Add(forest, world.Tree("Oak", 0.4f, 3f, 4f, 12f), 3f, d => { d.minSpacing = 5f; d.scaleRange = new Vector2(0.8f, 1.3f); });
        bush = world.Add(forest, world.Post("Bush", 1.2f, 1.6f), 4f, d => d.scaleRange = new Vector2(0.7f, 1.2f));
        rock = world.Add(forest, world.Post("Boulder", 1.6f, 1.4f), 2f, d => d.scaleRange = new Vector2(0.6f, 1.5f));
    }

    // ------------------------------------------------------------------ always the same

    [Test]
    public void TheSameWorldGivesTheSameObjects()
    {
        Wood(out _, out _, out _);
        world.Chunk(0, 0);
        List<ObjectPlacement> first = world.Place(0, 0).Objects;
        world.Place(1, 0);
        world.Refresh();
        List<ObjectPlacement> again = world.Place(0, 0).Objects;
        Assert.That(first.Count, Is.GreaterThan(100));
        Assert.That(again.Count, Is.EqualTo(first.Count));
        for (int i = 0; i < first.Count; i++)
        {
            Assert.That(again[i].Type, Is.EqualTo(first[i].Type));
            Assert.That(again[i].Position, Is.EqualTo(first[i].Position));
            Assert.That(again[i].Rotation, Is.EqualTo(first[i].Rotation));
            Assert.That(again[i].Scale, Is.EqualTo(first[i].Scale));
        }
    }

    // ------------------------------------------------------------------ room between objects

    /// <summary>How far the two reach into each other at any height they share (their shapes are known here), 0 = not at all.</summary>
    private static float Into(PlacementPlan plan, in ObjectPlacement a, in ObjectPlacement b)
    {
        // The shapes of Wood(): radius by height at scale 1.
        (float from, float to, float radius)[] Shape(in ObjectPlacement p)
        {
            switch (plan.Types[p.Type].Def.terrainObject.name)
            {
                case "Oak": return new[] { (0f, 4f, 0.4f), (4f, 12f, 3f) };
                case "Bush": return new[] { (0f, 1.6f, 1.2f) };
                default: return new[] { (0f, 1.4f, 1.6f) };
            }
        }

        float apart = Apart(a, b), into = 0f;
        foreach ((float from, float to, float radius) u in Shape(a))
        {
            foreach ((float from, float to, float radius) v in Shape(b))
            {
                float low = Mathf.Max(a.Position.y + u.from * a.Scale.y, b.Position.y + v.from * b.Scale.y);
                float high = Mathf.Min(a.Position.y + u.to * a.Scale.y, b.Position.y + v.to * b.Scale.y);
                if (high - low > 0.05f)
                    into = Mathf.Max(into, u.radius * a.Scale.x + v.radius * b.Scale.x - apart);
            }
        }
        return into;
    }

    private int CountTouching(List<ObjectPlacement> all, float more, out int pairs, Func<ObjectPlacement, ObjectPlacement, bool> which = null)
    {
        PlacementPlan plan = world.Generator.GetPlacementPlan();
        int touching = 0;
        pairs = 0;
        for (int i = 0; i < all.Count; i++)
        {
            for (int j = i + 1; j < all.Count; j++)
            {
                if (all[i].Type == all[j].Type || Apart(all[i], all[j]) > 12f || (which != null && !which(all[i], all[j])))
                    continue;
                pairs++;
                if (Into(plan, all[i], all[j]) > more)
                    touching++;
            }
        }
        return touching;
    }

    [Test]
    public void ObjectsOfDifferentKindsDontGrowIntoEachOther()
    {
        Wood(out BiomeObject tree, out BiomeObject bush, out BiomeObject rock);
        foreach (BiomeObject def in new[] { tree, bush, rock })
            def.orientation.mode = OrientationMode.Upright;
        List<ObjectPlacement> all = world.Place(0, 0).Objects;
        Assert.That(Of(all, tree).Count(), Is.GreaterThan(50));
        Assert.That(Of(all, bush).Count(), Is.GreaterThan(50));
        Assert.That(Of(all, rock).Count(), Is.GreaterThan(50));
        Assert.That(CountTouching(all, 0.02f, out int pairs), Is.Zero);
        Assert.That(pairs, Is.GreaterThan(500), "neighbours to compare");

        // A bush has its place under a crown: only the trunk is in its way.
        int under = 0;
        foreach (ObjectPlacement b in Of(all, bush))
            foreach (ObjectPlacement t in Of(all, tree))
                if (Apart(b, t) < 3f * t.Scale.x)
                    under++;
        Assert.That(under, Is.GreaterThan(10), "bushes under crowns");
    }

    [Test]
    public void WithoutTheRoomTheyWouldTouch()
    {
        Wood(out BiomeObject tree, out BiomeObject bush, out BiomeObject rock);
        foreach (BiomeObject def in new[] { tree, bush, rock })
            def.orientation.mode = OrientationMode.Upright;
        world.Set("keepObjectsApart", 0f);
        Assert.That(CountTouching(world.Place(0, 0).Objects, 0.02f, out _), Is.GreaterThan(50));
        // ... which can also be chosen per object.
        world.Set("keepObjectsApart", 1f);
        foreach (BiomeObject def in new[] { tree, bush, rock })
            def.spacing.clearance = 0f;
        Assert.That(CountTouching(world.Place(0, 0).Objects, 0.02f, out _), Is.GreaterThan(50));
    }

    [Test]
    public void NeighbouringChunksLeaveRoomToo()
    {
        Wood(out BiomeObject tree, out BiomeObject bush, out BiomeObject rock);
        foreach (BiomeObject def in new[] { tree, bush, rock })
            def.orientation.mode = OrientationMode.Upright;
        List<ObjectPlacement> all = world.PlaceBlock(2);
        float edge = world.Generator.ChunkSize - 1;
        bool Across(ObjectPlacement a, ObjectPlacement b) =>
            (a.Position.x < edge) != (b.Position.x < edge) || (a.Position.z < edge) != (b.Position.z < edge);
        int touching = CountTouching(all, 0.1f, out int pairs, Across);
        Assert.That(pairs, Is.GreaterThan(150), "neighbours across the borders");
        Assert.That(touching, Is.LessThanOrEqualTo(pairs / 50), "of " + pairs);
    }

    [Test]
    public void TheBordersAreAsThickAsTheRest()
    {
        Wood(out _, out _, out _);
        List<ObjectPlacement> all = world.PlaceBlock(3);
        float span = world.Generator.ChunkSize - 1;
        int near = 0, middle = 0;
        const float band = 6f;
        foreach (ObjectPlacement p in all)
        {
            float x = p.Position.x / span, z = p.Position.z / span;
            float toBorder = Mathf.Min(Mathf.Abs(x - Mathf.Round(x)), Mathf.Abs(z - Mathf.Round(z))) * span;
            if (toBorder < band) near++;
            else middle++;
        }
        float nearArea = 1f - Mathf.Pow(1f - 2f * band / span, 2f);
        float ratio = near / nearArea / (middle / (1f - nearArea));
        Assert.That(ratio, Is.InRange(0.85f, 1.15f), "objects per area near the borders, against the middle");
    }

    [Test]
    public void CopiesKeepTheirMinimumSpacing()
    {
        Wood(out BiomeObject tree, out _, out _);
        List<ObjectPlacement> trees = Of(world.PlaceBlock(2), tree).ToList();
        for (int i = 0; i < trees.Count; i++)
            for (int j = i + 1; j < trees.Count; j++)
                Assert.That(Apart(trees[i], trees[j]), Is.GreaterThanOrEqualTo(4.99f));
    }

    [Test]
    public void WhatNeedsATreeStandsAtOne()
    {
        BiomeInstance forest = world.AddBiome("Forest");
        BiomeObject tree = world.Add(forest, world.Tree("Oak", 0.4f, 3f, 4f, 12f), 2f, d => { d.minSpacing = 6f; d.groupTag = "Tree"; d.orientation.mode = OrientationMode.Upright; });
        BiomeObject mushroom = world.Add(forest, world.Post("Mushroom", 0.15f, 0.2f), 30f, d =>
        {
            d.minSpacing = 0.5f;
            d.orientation.mode = OrientationMode.Upright;
            d.relations.Add(new ObjectRelation { otherTag = "Tree", kind = RelationKind.RequiresNearby, radius = 2f });
        });
        List<ObjectPlacement> all = world.Place(0, 0).Objects;
        List<ObjectPlacement> trees = Of(all, tree).ToList(), mushrooms = Of(all, mushroom).ToList();
        Assert.That(mushrooms.Count, Is.GreaterThan(20));
        foreach (ObjectPlacement m in mushrooms)
        {
            float nearest = trees.Min(t => Apart(m, t));
            Assert.That(nearest, Is.LessThanOrEqualTo(2f));
            Assert.That(nearest, Is.GreaterThan(0.53f), "beside the trunk, not in it");
        }
    }

    [Test]
    public void OnlyRulesThatCannotBeAppliedAreReported()
    {
        // Two kinds of tree that both stay away from "Tree": a loop, but each of the rules works.
        BiomeInstance forest = world.AddBiome("Forest");
        BiomeObject Kind(string name) => world.Add(forest, world.Tree(name, 0.3f, 1f, 3f, 8f), 3f, d =>
        {
            d.groupTag = "Tree";
            d.relations.Add(new ObjectRelation { otherTag = "Tree", kind = RelationKind.CannotSpawnNear, radius = 6f });
        });
        BiomeObject oak = Kind("Oak"), birch = Kind("Birch");
        List<ObjectPlacement> all = world.Place(0, 0).Objects;
        List<ObjectPlacement> oaks = Of(all, oak).ToList(), birches = Of(all, birch).ToList();
        Assert.That(world.Generator.GetPlacementPlan().Warnings, Is.Empty);
        Assert.That(oaks.Count, Is.GreaterThan(5));
        Assert.That(birches.Count, Is.GreaterThan(5));
        foreach (ObjectPlacement o in oaks)
            Assert.That(birches.Min(other => Apart(o, other)), Is.GreaterThanOrEqualTo(5.99f));

        // Moss that needs a stone, and a stone that needs moss: one of the two can't have it.
        world.Add(forest, world.Post("Moss", 0.2f, 0.2f), 3f, d => { d.groupTag = "Moss"; d.relations.Add(new ObjectRelation { otherTag = "Stone", kind = RelationKind.RequiresNearby, radius = 3f }); });
        world.Add(forest, world.Post("Stone", 0.6f, 0.6f), 3f, d => { d.groupTag = "Stone"; d.relations.Add(new ObjectRelation { otherTag = "Moss", kind = RelationKind.RequiresNearby, radius = 3f }); });
        List<string> warnings = world.Refresh().Warnings;
        Assert.That(warnings.Count, Is.EqualTo(1));
        Assert.That(warnings[0], Does.Contain("form a loop").And.Contain("RequiresNearby"));
    }

    [Test]
    public void ExtraRoomKeepsOthersFurtherAway()
    {
        // On hills, where a bush often stands lower than the foot of the shrine beside it.
        BiomeInstance hills = world.AddBiome("Hills", 24f, 2f);
        BiomeObject shrine = world.Add(hills, world.Post("Shrine", 1f, 3f), 0.2f, d => { OnAnySlope(d); d.minSpacing = 20f; d.spacing.extraRoom = 4f; d.orientation.mode = OrientationMode.Upright; });
        BiomeObject bush = world.Add(hills, world.Post("Bush", 0.5f, 0.5f), 20f, d => { OnAnySlope(d); d.orientation.mode = OrientationMode.Upright; });
        List<ObjectPlacement> all = world.Place(0, 0).Objects;
        List<ObjectPlacement> shrines = Of(all, shrine).ToList(), bushes = Of(all, bush).ToList();
        Assert.That(shrines.Count, Is.GreaterThan(3));
        Assert.That(bushes.Count(b => shrines.Any(s => Vector3.Distance(s.Position, b.Position) < 8f)), Is.GreaterThan(20), "neighbours to compare");
        foreach (ObjectPlacement b in bushes)
            Assert.That(shrines.Min(s => Vector3.Distance(s.Position, b.Position)), Is.GreaterThan(5.4f), "1 m, 4 m of room and half a metre");
    }

    [Test]
    public void LeaningObjectsKeepClearOfEachOtherAtEveryHeight()
    {
        // Tall posts at right angles to hilly ground: what is well apart at the feet may cross further up.
        BiomeInstance hills = world.AddBiome("Hills", 24f, 2f);
        BiomeObject pole = world.Add(hills, world.Post("Pole", 0.3f, 9f), 15f, OnAnySlope), mast = world.Add(hills, world.Post("Mast", 0.5f, 6f), 15f, OnAnySlope);

        // The least distance between the middles of a pole and a mast, at any height both reach.
        float Least(out int pairs)
        {
            float least = float.PositiveInfinity;
            pairs = 0;
            List<ObjectPlacement> all = world.Place(0, 0).Objects;
            foreach (ObjectPlacement a in Of(all, pole))
            {
                foreach (ObjectPlacement b in Of(all, mast))
                {
                    if (Apart(a, b) > 12f)
                        continue;
                    Vector3 upA = a.Rotation * Vector3.up, upB = b.Rotation * Vector3.up;
                    float low = Mathf.Max(a.Position.y, b.Position.y), high = Mathf.Min(a.Position.y + 9f * upA.y, b.Position.y + 6f * upB.y);
                    if (low >= high)
                        continue;
                    pairs++;
                    for (float y = low; y < high; y += 0.25f)
                    {
                        Vector3 between = a.Position + upA * ((y - a.Position.y) / upA.y) - b.Position - upB * ((y - b.Position.y) / upB.y);
                        least = Mathf.Min(least, new Vector2(between.x, between.z).magnitude);
                    }
                }
            }
            return least;
        }

        Assert.That(Least(out int close), Is.GreaterThan(0.75f), "they need 0.8 m");
        Assert.That(close, Is.GreaterThan(200), "neighbours to compare");
        world.Set("keepObjectsApart", 0f);
        Assert.That(Least(out _), Is.LessThan(0.3f), "without the room they cross");
    }

    [Test]
    public void ClassicGroundIsTheSameAtEveryStart()
    {
        // From Unity 7 on string.GetHashCode is another number each time the program starts.
        Assert.That(HeightGenerator.ClassicPhaseOffset(world.AddBiome("Forest").BiomePrefab), Is.EqualTo(-115.08f).Within(0.001f));
        Assert.That(HeightGenerator.ClassicPhaseOffset(world.AddBiome("Desert").BiomePrefab), Is.EqualTo(23.564f).Within(0.001f));
    }

    // ------------------------------------------------------------------ clearings and patches

    [Test]
    public void ClearingsStayOpen()
    {
        BiomeInstance forest = world.AddBiome("Forest");
        forest.pattern.clearings = 0.3f;
        forest.pattern.clearingSize = 30f;
        forest.pattern.patchiness = 0.6f;
        BiomeObject tree = world.Add(forest, world.Tree("Oak", 0.3f, 1.5f, 3f, 8f), 6f);
        BiomeObject flower = world.Add(forest, world.Post("Flower", 0.2f, 0.4f), 6f, d => d.pattern.clearings = ClearingResponse.OnlyThere);
        BiomeObject rock = world.Add(forest, world.Post("Rock", 0.4f, 0.4f), 6f, d => { d.pattern.clearings = ClearingResponse.Ignores; d.pattern.patches = 0f; });
        List<ObjectPlacement> all = world.PlaceBlock(3);
        BiomePattern pattern = world.Generator.GetPlacementPlan().Patterns[0];
        int seed = world.Generator.VoronoiSeed;
        float Open(ObjectPlacement p) => pattern.Clearing(p.Position.x, p.Position.z, seed);

        Assert.That(Of(all, tree).Max(Open), Is.LessThan(1f), "no tree in a clearing");
        Assert.That(Of(all, flower).Min(Open), Is.GreaterThan(0f), "flowers nowhere else");
        float side = 3f * (world.Generator.ChunkSize - 1);
        int open = 0;
        const int steps = 200;
        for (int j = 0; j < steps; j++)
            for (int i = 0; i < steps; i++)
                if (pattern.Clearing((i + 0.5f) * side / steps, (j + 0.5f) * side / steps, seed) >= 0.5f)
                    open++;
        float share = open / (float)(steps * steps);
        Assert.That(share, Is.InRange(0.2f, 0.4f), "about the share of the ground that was asked for");
        float rocksOpen = Of(all, rock).Count(p => Open(p) >= 0.5f) / (float)Of(all, rock).Count();
        Assert.That(rocksOpen, Is.EqualTo(share).Within(0.08f), "rocks lie everywhere alike");
    }

    [Test]
    public void ThickPatchesAreThickerThanThinOnes()
    {
        BiomeInstance forest = world.AddBiome("Forest");
        forest.pattern.patchiness = 0.8f;
        BiomeObject bush = world.Add(forest, world.Post("Bush", 0.3f, 1f), 10f);
        BiomeObject filler = world.Add(forest, world.Post("Fern", 0.3f, 0.5f), 10f, d => d.pattern.patches = -1f);
        List<ObjectPlacement> all = world.PlaceBlock(3);
        BiomePattern pattern = world.Generator.GetPlacementPlan().Patterns[0];
        float Thick(ObjectPlacement p) => pattern.Thickness(p.Position.x, p.Position.z, world.Generator.VoronoiSeed);
        int thick = Of(all, bush).Count(p => Thick(p) > 0.75f), thin = Of(all, bush).Count(p => Thick(p) < 0.25f);
        Assert.That(thick, Is.GreaterThan(2 * thin), "thick " + thick + ", thin " + thin);
        thick = Of(all, filler).Count(p => Thick(p) > 0.75f);
        thin = Of(all, filler).Count(p => Thick(p) < 0.25f);
        Assert.That(thin, Is.GreaterThan(2 * thick), "the other way round: thick " + thick + ", thin " + thin);
    }

    // ------------------------------------------------------------------ where they may be

    [Test]
    public void NothingGrowsUnderWaterOrOnSteepSlopes()
    {
        world.WithPonds();
        BiomeInstance hills = world.AddBiome("Hills", 12f, 1.5f);
        hills.BiomePrefab.pondLikelihood = 3f;
        BiomeObject bush = world.Add(hills, world.Post("Bush", 0.6f, 1f), 10f, d => { d.slopeThreshold = 15f; d.ground.maxPenetration = 5f; d.ground.maxFloating = 5f; });
        BiomeObject reed = world.Add(hills, world.Post("Reed", 0.1f, 1.5f), 40f, d => { d.water.placement = WaterPlacement.InWater; d.water.maxDepth = 0.8f; });
        int bushes = 0, reeds = 0, wet = 0;
        // Four chunks, and more where these have next to no ponds.
        for (int i = 0; i < 4 || (i < 16 && (wet <= 300 || reeds <= 5)); i++)
        {
            ObjectPlacementEngine.ChunkInput chunk = world.Chunk(i % 2, i / 2);
            var ground = new PlacementEnvironment(world.Generator.GetPlacementPlan(), chunk);
            foreach (WaterBodyType type in chunk.Water.Type)
                if (type != WaterBodyType.None)
                    wet++;
            List<ObjectPlacement> all = world.Place(i % 2, i / 2).Objects;
            foreach (ObjectPlacement p in Of(all, bush))
            {
                bushes++;
                Assert.That(ground.WaterAt(p.Position.x, p.Position.z), Is.EqualTo(WaterBodyType.None));
                Assert.That(ground.WaterHeight(p.Position.x, p.Position.z) - ground.SurfaceHeight(p.Position.x, p.Position.z), Is.Not.GreaterThan(0.02f), "nor under the edge of the water one sees");
                Assert.That(ground.SlopeDegrees(ground.SurfaceNormal(p.Position.x, p.Position.z, 0f)), Is.LessThanOrEqualTo(15.01f));
            }
            foreach (ObjectPlacement p in Of(all, reed))
            {
                reeds++;
                float depth = ground.WaterHeight(p.Position.x, p.Position.z) - ground.SurfaceHeight(p.Position.x, p.Position.z);
                Assert.That(depth, Is.InRange(0f, 0.81f), "in the water one sees, and not too deep");
            }
        }
        Assert.That(wet, Is.GreaterThan(300), "there are ponds");
        Assert.That(bushes, Is.GreaterThan(100));
        Assert.That(reeds, Is.GreaterThan(5));
    }

    [Test]
    public void ABiomeWithoutItsAssetIsLeftOut()
    {
        // An entry just added in the inspector, between two that are set up.
        BiomeInstance forest = world.AddBiome("Forest"), desert = world.AddBiome("Desert", 2f);
        BiomeObject tree = world.Add(forest, world.Post("Tree", 0.5f, 4f), 3f);
        BiomeObject cactus = world.Add(desert, world.Post("Cactus", 0.4f, 2f), 2f);
        List<ObjectPlacement> before = world.PlaceBlock(2);
        float[,] heights = world.Chunk(1, 1).HeightMap;
        Assert.That(Of(before, tree).Count(), Is.GreaterThan(20));
        Assert.That(Of(before, cactus).Count(), Is.GreaterThan(20));

        world.Set("biomeDefinitions", new[] { forest, new BiomeInstance(), desert });
        List<ObjectPlacement> after = world.PlaceBlock(2);
        Assert.That(world.Chunk(1, 1).HeightMap, Is.EqualTo(heights));
        Assert.That(after.Select(o => o.Position), Is.EqualTo(before.Select(o => o.Position)));
        Assert.That(Of(after, tree).Count(), Is.EqualTo(Of(before, tree).Count()));
    }

    [Test]
    public void ObjectsStayInTheirBiomes()
    {
        world.Set("useNaturalClimatePlacement", false);
        world.Generator.VoronoiScale = 60f;
        BiomeInstance forest = world.AddBiome("Forest"), desert = world.AddBiome("Desert"), swamp = world.AddBiome("Swamp");
        BiomeObject tree = world.Add(forest, world.Post("Pine", 0.4f, 5f), 6f, d => d.biomes.alsoAllowedIn.Add(swamp.BiomePrefab));
        BiomeObject cactus = world.Add(desert, world.Post("Cactus", 0.4f, 3f), 6f);
        var seen = new HashSet<Biome>();
        for (int x = 0; x < 3; x++)
        {
            ObjectPlacementEngine.ChunkInput chunk = world.Chunk(x, 0);
            List<ObjectPlacement> all = world.Place(x, 0).Objects;
            Biome At(ObjectPlacement p) => chunk.BiomeMap[Mathf.FloorToInt(p.Position.x) - chunk.OriginX, Mathf.FloorToInt(p.Position.z) - chunk.OriginY];
            foreach (ObjectPlacement p in Of(all, tree))
            {
                Assert.That(At(p), Is.EqualTo(forest.BiomePrefab).Or.EqualTo(swamp.BiomePrefab));
                seen.Add(At(p));
            }
            foreach (ObjectPlacement p in Of(all, cactus))
            {
                Assert.That(At(p), Is.EqualTo(desert.BiomePrefab));
                seen.Add(At(p));
            }
        }
        Assert.That(seen.Count, Is.EqualTo(3), "all three biomes were there");
    }

    private sealed class EastOnly : PlacementRule
    {
        public float From;
        public override float Evaluate(in PlacementSpot spot) => spot.X > From ? 1f : 0f;
    }

    private sealed class Broken : PlacementRule
    {
        public static int Asked;
        public override float Evaluate(in PlacementSpot spot)
        {
            Asked++;
            throw new InvalidOperationException("a mistake in a rule");
        }
    }

    [Test]
    public void RulesOfYourOwnDecideToo()
    {
        BiomeInstance forest = world.AddBiome("Forest");
        var east = world.Keep(ScriptableObject.CreateInstance<EastOnly>());
        east.From = 60f;
        BiomeObject bush = world.Add(forest, world.Post("Bush", 0.5f, 1f), 10f, d => d.ownRules.Add(east));
        List<ObjectPlacement> all = world.Place(0, 0).Objects;
        Assert.That(all.Count, Is.GreaterThan(50));
        Assert.That(all.Min(p => p.Position.x), Is.GreaterThan(60f));
        Assert.That(world.Place(0, 0).RejectedAt(ObjectPlacementEngine.Stage.OwnRules), Is.GreaterThan(50));

        var curve = world.Keep(ScriptableObject.CreateInstance<PlacementCurveRule>());
        curve.over = PlacementCurveRule.Input.Height;
        curve.chance = AnimationCurve.Linear(8f, 0f, 8.01f, 0f);
        bush.ownRules[0] = curve;
        world.Refresh();
        Assert.That(world.Place(0, 0).Objects, Is.Empty, "a chance of 0 at every height");
    }

    [Test]
    public void ARuleWithAMistakeIsLeftOut()
    {
        BiomeInstance forest = world.AddBiome("Forest");
        world.Add(forest, world.Post("Bush", 0.5f, 1f), 10f, d => d.ownRules.Add(world.Keep(ScriptableObject.CreateInstance<Broken>())));
        world.Chunk(0, 0);
        Broken.Asked = 0;
        bool logs = Debug.unityLogger.logEnabled;
        Debug.unityLogger.logEnabled = false;   // the report of it would fail the test
        try
        {
            Assert.That(world.Place(0, 0).Objects.Count, Is.GreaterThan(50), "the chunk still gets its objects");
        }
        finally
        {
            Debug.unityLogger.logEnabled = logs;
        }
        Assert.That(Broken.Asked, Is.EqualTo(1), "and the rule isn't asked again");
    }

    // ------------------------------------------------------------------ on the ground

    [Test]
    public void ObjectsStandOnTheGround()
    {
        BiomeInstance hills = world.AddBiome("Hills", 20f, 2f);
        BiomeObject post = world.Add(hills, world.Post("Post", 0.3f, 2f), 8f, d => { d.orientation.mode = OrientationMode.Upright; d.ground.sinkDepth = 0f; });
        var ground = new PlacementEnvironment(world.Generator.GetPlacementPlan(), world.Chunk(0, 0));
        List<ObjectPlacement> all = world.Place(0, 0).Objects;
        Assert.That(all.Count, Is.GreaterThan(50));
        foreach (ObjectPlacement p in all)
            Assert.That(p.Position.y, Is.EqualTo(ground.SurfaceHeight(p.Position.x, p.Position.z)).Within(0.41f));
        Assert.That(post, Is.Not.Null);
    }

    [Test]
    public void TumbledRocksLieOnTheGround()
    {
        // An egg-shaped rock, twice as long as it is wide, turned any way.
        var rings = new List<(float, float)>();
        for (int i = 0; i <= 12; i++)
        {
            float angle = Mathf.PI * i / 12f;
            rings.Add((2f - 2f * Mathf.Cos(angle), Mathf.Max(0.001f, Mathf.Sin(angle))));
        }
        BiomeInstance hills = world.AddBiome("Hills", 12f, 1.5f);
        GameObject prefab = world.Lathe("Egg", rings.ToArray());
        world.Add(hills, prefab, 3f, d => { d.orientation.mode = OrientationMode.FullyRandom; d.scaleRange = new Vector2(0.5f, 2f); d.ground.sinkDepth = 0f; });
        var ground = new PlacementEnvironment(world.Generator.GetPlacementPlan(), world.Chunk(0, 0));
        Vector3[] points = prefab.GetComponent<MeshFilter>().sharedMesh.vertices;
        List<ObjectPlacement> all = world.Place(0, 0).Objects;
        Assert.That(all.Count, Is.GreaterThan(30));
        float worst = 0f, sum = 0f;
        foreach (ObjectPlacement p in all)
        {
            float lowest = float.PositiveInfinity;
            foreach (Vector3 point in points)
            {
                Vector3 at = p.Position + p.Rotation * Vector3.Scale(p.Scale, point);
                lowest = Mathf.Min(lowest, at.y - ground.SurfaceHeight(at.x, at.z));
            }
            worst = Mathf.Max(worst, Mathf.Abs(lowest) / p.Scale.x);
            sum += Mathf.Abs(lowest) / p.Scale.x;
        }
        Assert.That(sum / all.Count, Is.LessThan(0.08f), "gap or depth against their size, on average");
        Assert.That(worst, Is.LessThan(0.5f), "... and at worst");
    }

    // ------------------------------------------------------------------ landmarks

    [Test]
    public void LandmarksKeepTheirRoomAndTheirNumber()
    {
        BiomeInstance forest = world.AddBiome("Forest");
        BiomeObject tower = world.Add(forest, world.Post("Tower", 4f, 15f), 100f, d =>
        {
            d.limits.mode = PlacementMode.Landmark;
            d.limits.regionSize = 100f;
            d.limits.maxPerRegion = 1;
            d.limits.guaranteed = true;
            d.limits.minDistanceBetween = 40f;
            d.ground.maxPenetration = 5f;
            d.ground.maxFloating = 5f;
            d.slopeThreshold = 60f;
            d.orientation.mode = OrientationMode.Upright;
        });
        BiomeObject bush = world.Add(forest, world.Post("Bush", 0.5f, 1f), 20f, d => d.orientation.mode = OrientationMode.Upright);
        List<ObjectPlacement> all = world.PlaceBlock(3);
        List<ObjectPlacement> towers = Of(all, tower).ToList();
        Assert.That(towers.Count, Is.InRange(5, 16));
        foreach (ObjectPlacement a in towers)
            foreach (ObjectPlacement b in towers)
                Assert.That(a.Position == b.Position || Apart(a, b) >= 39.9f);
        foreach (ObjectPlacement b in Of(all, bush))
            Assert.That(towers.Min(t => Apart(t, b)), Is.GreaterThan(4.4f), "no bush in a tower, across chunk borders too");
    }
}
#endif
