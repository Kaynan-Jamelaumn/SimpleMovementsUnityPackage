#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Painted trees in the generated world: every one of them is drawn where object placement put it
/// (<see cref="ChunkTrees"/>, <see cref="GeneratedTrees"/>), has its colliders there (<see cref="PlacementInstantiator"/>), and
/// stays away once it was felled.
/// </summary>
public class PaintedTreeTests
{
    private GeneratedWorld world;
    private BiomeInstance forest;
    private TreeKind oak, birch, bush;

    [SetUp]
    public void Begin()
    {
        world = new GeneratedWorld();
        forest = world.AddBiome("Forest");
        oak = world.Kind("Oak", 0.4f, 3f, 9f);
        birch = world.Kind("Birch");
        bush = world.Kind("Bush", 0.1f, 1f, 2f, false);
        world.Add(forest, world.Post("Rock", 0.6f, 1f), 0.6f);
        world.Add(forest, oak, 1f);
        world.Add(forest, birch, 1.5f, o => o.orientation.terrainAlignment = 0.5f);
        world.Add(forest, bush, 1f);
    }

    [TearDown]
    public void End() => world.Dispose();

    private PlacementResult Placed(int x, int z)
    {
        PlacementResult result = world.Place(x, z);
        result.Trees = ChunkTrees.From(result);
        return result;
    }

    private static TreeKind KindOf(PlacementResult result, int index) => result.Plan.Types[result.Objects[index].Type].Tree;

    [Test]
    public void EveryPaintedTreeIsDrawnWhereItWasPlaced()
    {
        PlacementResult result = Placed(0, 0);
        ChunkTrees trees = result.Trees;
        int count = Enumerable.Range(0, result.Objects.Count).Count(i => KindOf(result, i) != null);
        Assert.That(trees.Count, Is.EqualTo(count).And.GreaterThan(100));
        Assert.That(result.Objects.Count, Is.GreaterThan(count + 20), "there are other objects, too");
        for (int i = 0; i < result.Objects.Count; i++)
        {
            int number = trees.NumberOf(i);
            Assert.That(number >= 0, Is.EqualTo(KindOf(result, i) != null), "object " + i);
            if (number < 0) continue;
            Assert.That(trees.PlacementOf(number), Is.EqualTo(i));
            PlacedTree tree = trees.Group.Trees[number];
            ObjectPlacement placed = result.Objects[i];
            Assert.That(trees.Group.Kinds[tree.kind], Is.SameAs(KindOf(result, i)));
            Matrix4x4 expected = Matrix4x4.TRS(placed.Position, placed.Rotation, placed.Scale), drawn = TreeStand.Place(tree);
            for (int k = 0; k < 16; k++) Assert.That(drawn[k], Is.EqualTo(expected[k]).Within(1e-3f), "object " + i);
        }
        Assert.That(trees.NumberOf(result.Objects.Count + 5), Is.EqualTo(-1));

        // The same trees again, down to what is random about them.
        ChunkTrees again = Placed(0, 0).Trees;
        for (int t = 0; t < trees.Count; t++) Assert.That(again.Group.Trees[t], Is.EqualTo(trees.Group.Trees[t]));
        Assert.That(Enumerable.Range(0, count).Select(t => trees.Group.Trees[t].random).Distinct().Count(), Is.GreaterThan(60));
    }

    [Test]
    public void WithoutPaintedTreesThereIsNothing()
    {
        forest.runtimeObjects.RemoveAll(o => o.IsPaintedTree);
        world.Refresh();
        Assert.That(Placed(0, 0).Trees, Is.Null);
        Assert.That(ChunkTrees.From(null), Is.Null);
    }

    [Test]
    public void OneFieldDrawsAllChunks()
    {
        PlacementResult west = Placed(0, 0), east = Placed(1, 0);
        var trees = new GeneratedTrees(world.Generator, world.Generator.transform);
        try
        {
            Assert.That(trees.Field, Is.Null);
            trees.Show(west.Trees, null, _ => { });
            trees.Show(east.Trees, null, _ => { });
            TreeField field = trees.Field;
            Assert.That(field.Data.Kinds, Is.EquivalentTo(new[] { oak, birch, bush }));
            Assert.That(trees.Count, Is.EqualTo(west.Trees.Count + east.Trees.Count));
            Assert.That(field.ColliderRoot, Is.Null, "colliders are objects of the chunks");
            Assert.That(field.Stand.Sync(false), Is.True);
            foreach (PlacementResult chunk in new[] { west, east })
                for (int t = 0; t < chunk.Trees.Count; t++)
                {
                    TreeStand.Placed drawn = field.Stand.Trees[field.Stand.SpotOf(chunk.Trees.Group.First + t)];
                    Vector3 at = chunk.Objects[chunk.Trees.PlacementOf(t)].Position;
                    Assert.That((new Vector3(drawn.X.w, drawn.Y.w, drawn.Z.w) - at).magnitude, Is.LessThan(1e-3f));
                }

            // A chunk goes: the others' trees stay, with their numbers.
            int first = east.Trees.Group.First;
            trees.Hide(west.Trees);
            Assert.That(field.Stand.Sync(false), Is.True);
            Assert.That(trees.Count, Is.EqualTo(east.Trees.Count));
            Assert.That(east.Trees.Group.First, Is.EqualTo(first));
            trees.Hide(east.Trees);
            Assert.That(field.Stand.Sync(false), Is.False, "nothing to draw");

            // The generator's settings.
            world.Set("paintedTreeDistance", 0.5f).Set("paintedTreeDetail", 2f).Set("paintedTreeShadows", false).Set("vegetationFollowsWeather", false);
            trees.Update();
            Assert.That(new[] { field.Distance, field.Detail }, Is.EqualTo(new[] { 0.5f, 2f }));
            Assert.That(field.Shadows || field.FollowWeather, Is.False);
        }
        finally
        {
            trees.Clear();
        }
        Assert.That(trees.Field, Is.Null);
        Assert.That(trees.Count, Is.Zero);
    }

    [Test]
    public void AFelledTreeStaysAway()
    {
        PlacementResult result = Placed(0, 0);
        var trees = new GeneratedTrees(world.Generator, world.Generator.transform);
        try
        {
            int placement = result.Trees.PlacementOf(7), other = result.Trees.PlacementOf(9);
            var felled = new List<int>();
            trees.Show(result.Trees, new HashSet<int> { placement }, felled.Add);
            int first = result.Trees.Group.First;
            Assert.That(trees.Field.IsStanding(first + 7), Is.False, "it was removed before");
            Assert.That(trees.Field.IsStanding(first + 9), Is.True);

            // A script fells one: whoever knows about removed objects is asked, and takes it away.
            trees.Field.SetStanding(first + 9, false);
            Assert.That(felled, Is.EqualTo(new[] { other }));
            trees.TakeAway(result.Trees, other);
            Assert.That(trees.Field.IsStanding(first + 9), Is.False);
            trees.Field.Stand.Sync(false);
            Assert.That(trees.Field.Stand.Culler.Spots[trees.Field.Stand.SpotOf(first + 9)].Size, Is.Zero);
            // Something else was removed: no tree.
            trees.TakeAway(result.Trees, Enumerable.Range(0, result.Objects.Count).First(i => KindOf(result, i) == null));

            // Its chunk comes back from the cache; in the meantime the game started anew, and only one is removed.
            trees.Hide(result.Trees);
            trees.TakeAway(result.Trees, result.Trees.PlacementOf(3));
            trees.Show(result.Trees, new HashSet<int> { other }, felled.Add);
            first = result.Trees.Group.First;
            Assert.That(Enumerable.Range(0, result.Trees.Count).Where(t => !trees.Field.IsStanding(first + t)), Is.EqualTo(new[] { 9 }));
        }
        finally
        {
            trees.Clear();
        }
    }

    [Test]
    public void EveryTreeHasItsCollidersAndOneFindsItByThem()
    {
        PlacementResult result = Placed(0, 0);
        var trees = new GeneratedTrees(world.Generator, world.Generator.transform);
        PlacementInstantiator instantiator = world.Generator.ObjectInstantiator;
        try
        {
            trees.Show(result.Trees, null, _ => { });
            GameObject chunk = world.Keep(new GameObject("Chunk"));
            PlacementInstantiator.Batch batch = instantiator.Enqueue(chunk.transform, result.Plan, result, null, null, null, null);
            instantiator.Update(1e6f, int.MaxValue);
            Assert.That(batch.IsDone, Is.True);
            int colliders = 0;
            for (int i = 0; i < result.Objects.Count; i++)
            {
                TreeKind kind = KindOf(result, i);
                GameObject made = batch.Created[i];
                Assert.That(made != null, Is.EqualTo(kind != bush), "object " + i + ": bushes have no colliders");
                if (kind == null || made == null) continue;
                colliders++;
                Assert.That(made.activeInHierarchy, Is.True);
                Assert.That(made.GetComponentsInChildren<Renderer>(true), Is.Empty, "the field draws it");
                var capsule = made.GetComponent<CapsuleCollider>();
                Assert.That(capsule.radius, Is.EqualTo(kind == oak ? 0.4f : 0.25f));
                Assert.That((made.transform.position - result.Objects[i].Position).magnitude, Is.LessThan(1e-3f));
                Assert.That((made.transform.lossyScale - result.Objects[i].Scale).magnitude, Is.LessThan(1e-3f));
                Assert.That(TreeField.TryFind(capsule, out TreeField field, out int tree), Is.True);
                Assert.That(field, Is.SameAs(trees.Field));
                Assert.That(tree - result.Trees.Group.First, Is.EqualTo(result.Trees.NumberOf(i)));
                Assert.That(((Vector3)field.PlaceOf(tree).GetColumn(3) - made.transform.position).magnitude, Is.LessThan(1e-3f));
            }
            Assert.That(colliders, Is.GreaterThan(80));
            GameObject rock = batch.Created[Enumerable.Range(0, result.Objects.Count).First(i => KindOf(result, i) == null)];
            Assert.That(TreeField.TryFind(rock.transform, out _, out _), Is.False);

            // They are used again for the next chunk, and stand for its trees then.
            PlacementResult next = Placed(1, 0);
            trees.Show(next.Trees, null, _ => { });
            for (int i = 0; i < result.Objects.Count; i++) instantiator.Release(result.Plan.Types[result.Objects[i].Type], batch.Created[i]);
            int pooled = instantiator.PooledObjects;
            Assert.That(pooled, Is.EqualTo(batch.Created.Count(o => o != null)));
            PlacementInstantiator.Batch after = instantiator.Enqueue(chunk.transform, next.Plan, next, null, null, null, null);
            instantiator.Update(1e6f, int.MaxValue);
            Assert.That(instantiator.PooledObjects, Is.LessThan(pooled / 2));
            for (int i = 0; i < next.Objects.Count; i++)
            {
                if (KindOf(next, i) == null || after.Created[i] == null) continue;
                Assert.That(TreeField.TryFind(after.Created[i].GetComponent<Collider>(), out _, out int tree), Is.True);
                Assert.That(tree - next.Trees.Group.First, Is.EqualTo(next.Trees.NumberOf(i)));
                Assert.That((after.Created[i].transform.position - next.Objects[i].Position).magnitude, Is.LessThan(1e-3f));
                Assert.That((after.Created[i].transform.lossyScale - next.Objects[i].Scale).magnitude, Is.LessThan(1e-3f));
            }
        }
        finally
        {
            trees.Clear();
        }
    }

    [Test]
    public void OnAMachineThatDrawsNothingTreesHaveTheirCollidersToo()
    {
        PlacementResult result = world.Place(0, 0);
        PlacementInstantiator instantiator = world.Generator.ObjectInstantiator;
        GameObject chunk = world.Keep(new GameObject("Chunk"));
        PlacementInstantiator.Batch batch = instantiator.Enqueue(chunk.transform, result.Plan, result, null, null, null, null);
        instantiator.Update(1e6f, int.MaxValue);
        int tree = Enumerable.Range(0, result.Objects.Count).First(i => KindOf(result, i) == oak);
        Assert.That(batch.Created[tree].GetComponent<CapsuleCollider>(), Is.Not.Null);
        Assert.That(TreeField.TryFind(batch.Created[tree].transform, out _, out _), Is.False);
    }

    [Test]
    public void TheCollidersHaveTheTagOfThePrefab()
    {
        GameObject prefab = world.Tree("Oak", 0.4f, 3f, 4f, 9f);
        prefab.tag = "Respawn";
        BiomeObject both = forest.runtimeObjects.First(o => o.treeKind == oak);
        both.terrainObject = prefab;
        world.Refresh();
        PlacementResult result = Placed(0, 0);
        PlacementInstantiator instantiator = world.Generator.ObjectInstantiator;
        GameObject chunk = world.Keep(new GameObject("Chunk"));
        PlacementInstantiator.Batch batch = instantiator.Enqueue(chunk.transform, result.Plan, result, null, null, null, null);
        instantiator.Update(1e6f, int.MaxValue);
        for (int i = 0; i < result.Objects.Count; i++)
            if (batch.Created[i] != null && KindOf(result, i) != null)
            {
                Assert.That(batch.Created[i].tag, Is.EqualTo(KindOf(result, i) == oak ? "Respawn" : "Untagged"));
                Assert.That(batch.Created[i].GetComponent<TreeStandIn>(), Is.Not.Null, "the colliders of the kind, not the prefab");
            }
    }

    [Test]
    public void LeavesArePaintedAsTheRulesSay()
    {
        BiomeObject oaks = forest.runtimeObjects.First(o => o.treeKind == oak), birches = forest.runtimeObjects.First(o => o.treeKind == birch);
        oaks.leafPaint = new LeafPaintRules { amount = 0.5f, from = Color.red, to = Color.green };
        birches.leafPaint = new LeafPaintRules { amount = 1f, from = Color.black, to = Color.white, groupSize = 30f };
        world.Refresh();
        var alone = new List<float>();
        var near = new List<float>();
        var white = new List<(Vector3 at, float mix)>();
        foreach (PlacementResult chunk in new[] { Placed(0, 0), Placed(1, 0) })
            for (int t = 0; t < chunk.Trees.Count; t++)
            {
                PlacedTree tree = chunk.Trees.Group.Trees[t];
                TreeKind kind = chunk.Trees.Group.Kinds[tree.kind];
                float red = (tree.tint & 255) / 255f, green = (tree.tint >> 8 & 255) / 255f, much = (tree.tint >> 24) / 255f;
                if (kind == bush) Assert.That(tree.tint, Is.Zero);
                else if (kind == oak)
                {
                    Assert.That(much, Is.EqualTo(0.5f).Within(0.01f));
                    Assert.That(red + green, Is.EqualTo(1f).Within(0.01f), "between the two colours");
                    alone.Add(green);
                }
                else white.Add((new Vector3(tree.x, 0f, tree.z), red));
            }
        Assert.That(alone.Average(), Is.EqualTo(0.5f).Within(0.06f));
        Assert.That(alone.Count(g => g < 0.2f) / (float)alone.Count, Is.EqualTo(0.2f).Within(0.08f), "all mixes come up as often");
        // In groups: neighbours have colours alike, and still both colours come up.
        Assert.That(white.Min(w => w.mix), Is.LessThan(0.2f));
        Assert.That(white.Max(w => w.mix), Is.GreaterThan(0.8f));
        foreach ((Vector3 at, float mix) in white)
            foreach ((Vector3 other, float its) in white)
                if (at != other && (at - other).magnitude < 5f) near.Add(Mathf.Abs(mix - its));
        Assert.That(near.Average(), Is.LessThan(0.16f));
    }

    [Test]
    public void ANavMeshIsBakedAroundTheirTrunks()
    {
        PlacementResult result = Placed(0, 0);
        var removed = new HashSet<int> { result.Trees.PlacementOf(0), result.Trees.PlacementOf(1) };
        var origin = new Vector3(10f, 2f, 5f);
        Mesh mesh = world.Keep(TreeTrunks.Make(result, removed.Contains, origin));
        var expected = Enumerable.Range(0, result.Objects.Count).Where(i => !removed.Contains(i) && KindOf(result, i) != null && KindOf(result, i) != bush).ToList();
        Vector3[] points = mesh.vertices;
        int[] triangles = mesh.triangles;
        Assert.That(points.Length % expected.Count, Is.Zero);
        int each = points.Length / expected.Count;
        for (int n = 0; n < expected.Count; n++)
        {
            ObjectPlacement placed = result.Objects[expected[n]];
            float radius = (KindOf(result, expected[n]) == oak ? 0.4f : 0.25f) * placed.Scale.x, height = (KindOf(result, expected[n]) == oak ? 9f : 5f) * 0.8f * placed.Scale.y;
            var own = new List<Vector3>();
            for (int i = n * each; i < (n + 1) * each; i++) own.Add(Quaternion.Inverse(placed.Rotation) * (points[i] + origin - placed.Position));
            Assert.That(own.Max(p => new Vector2(p.x, p.z).magnitude), Is.InRange(radius * 0.999f, radius * 1.1f), "as thick as the trunk");
            Assert.That(own.Min(p => p.y), Is.LessThan(0f), "down into the ground");
            Assert.That(own.Max(p => p.y), Is.InRange(height, height + radius * 3f));
        }
        // Closed, and seen from outside: the volume below its triangles is that of the trunks.
        double volume = 0.0;
        for (int t = 0; t < triangles.Length; t += 3)
            volume += Vector3.Dot(points[triangles[t]], Vector3.Cross(points[triangles[t + 1]], points[triangles[t + 2]])) / 6.0;
        double trunks = expected.Sum(i => (KindOf(result, i) == oak ? Math.PI * 0.16 * 7.2 : Math.PI * 0.0625 * 4.0) * Math.Pow(result.Objects[i].Scale.x, 3));
        Assert.That(volume, Is.InRange(trunks, trunks * 1.35));
        Assert.That(TreeTrunks.Make(result, _ => true, origin), Is.Null);
        Assert.That(TreeTrunks.Make(null, null, origin), Is.Null);
    }
}
#endif
