#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The world that the Terrain Generator shows in the Scene view without Play mode (<see cref="WorldInScene"/>): it is the one of the
/// game, nothing of it can be saved, and nothing is left when it goes.
/// </summary>
public class WorldInSceneTests
{
    private GeneratedWorld world;
    private BiomeInstance forest;
    private float viewDistance, objectDistance;
    private bool follows, moves, rebuilds;

    [SetUp]
    public void Begin()
    {
        (viewDistance, objectDistance) = (WorldInScene.ViewDistance, WorldInScene.ObjectDistance);
        (follows, moves, rebuilds) = (WorldInScene.FollowCamera, WorldInScene.Moves, WorldInScene.RebuildsItself);
        WorldInScene.FollowCamera = WorldInScene.Moves = WorldInScene.RebuildsItself = false;
        WorldInScene.ViewDistance = 100f;
        WorldInScene.ObjectDistance = 100f;

        world = new GeneratedWorld(3, TerrainSize.Small).WithPonds();
        forest = world.AddBiome("Forest");
        forest.BiomePrefab.pondLikelihood = 3f;
        world.Add(forest, world.Post("Rock", 0.6f, 1f), 1f);
        world.Add(forest, world.Kind("Oak"), 1f);
        world.AddCover(forest, world.Grass("Grass"), 2f);
    }

    [TearDown]
    public void End()
    {
        WorldInScene.Remove();
        (WorldInScene.ViewDistance, WorldInScene.ObjectDistance) = (viewDistance, objectDistance);
        (WorldInScene.FollowCamera, WorldInScene.Moves, WorldInScene.RebuildsItself) = (follows, moves, rebuilds);
        world.Dispose();
    }

    private static void Finish()
    {
        double end = EditorApplication.timeSinceStartup + 60.0;
        // (Grass is looked for every few steps only.)
        for (int calm = 0; calm < 40; calm = WorldInScene.IsBuilding ? 0 : calm + 1)
        {
            Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(end), "it is never finished: " + WorldInScene.Status);
            WorldInScene.Step(EditorApplication.timeSinceStartup);
            Thread.Sleep(1);
        }
    }

    private void Show(float x = 30f, float z = 30f)
    {
        WorldInScene.Show(world.Generator, new Vector2(x, z));
        Assert.That(WorldInScene.IsShown);
        Finish();
    }

    private static Transform Root => WorldInScene.World.transform;

    [Test]
    public void ItIsTheWorldOfTheGame()
    {
        Show();
        Assert.That(LoadedTerrain.Count, Is.GreaterThan(4));
        List<LoadedTerrain.Chunk> shown = LoadedTerrain.All.ToList();
        int objects = 0, wet = 0;
        foreach (LoadedTerrain.Chunk chunk in shown)
        {
            var mesh = chunk.Root.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh, Is.Not.Null);
            Assert.That(mesh.vertexCount, Is.GreaterThan(100));
            Assert.That(chunk.Root.gameObject.activeSelf);
            Assert.That(chunk.Placements, Is.Not.Null);
            Assert.That(chunk.Root.GetComponent<MeshRenderer>().sharedMaterial, Is.Not.Null);
            objects += chunk.Placements.Objects.Count;
            wet += chunk.Water != null && chunk.Water.WetCells > 0 && chunk.Root.Find("Water") != null ? 1 : 0;
        }
        Assert.That(objects, Is.GreaterThan(50));
        Assert.That(wet, Is.GreaterThan(0), "chunks with water");
        Assert.That(WorldInScene.World.PaintedTrees.Count, Is.GreaterThan(20));
        Assert.That(WorldInScene.World.GroundCover.Tufts, Is.GreaterThan(1000));

        // The same chunks, as the tests of the game's world make them.
        WorldInScene.Remove();
        foreach (LoadedTerrain.Chunk chunk in shown.Take(3))
        {
            LoadedTerrain.Chunk same = world.Loaded(chunk.Coord.x, chunk.Coord.y);
            Assert.That(chunk.Heights, Is.EqualTo(same.Heights));
            Assert.That(chunk.Placements.Objects.Select(o => (o.Type, o.Position, o.Rotation, o.Scale)), Is.EqualTo(same.Placements.Objects.Select(o => (o.Type, o.Position, o.Rotation, o.Scale))));
        }
    }

    [Test]
    public void NothingOfItCanBeSaved()
    {
        (float low, float high) = (world.Generator.MinHeight, world.Generator.MaxHeight);
        Show();
        Transform[] all = Root.GetComponentsInChildren<Transform>(true);
        Assert.That(all.Length, Is.GreaterThan(50));
        foreach (Transform part in all)
            Assert.That((part.gameObject.hideFlags & HideFlags.DontSave) == HideFlags.DontSave, part.name + " under " + (part.parent != null ? part.parent.name : "nothing"));
        Assert.That(world.Generator.transform.childCount, Is.EqualTo(0), "it belongs to nothing of the scene");
        WorldInScene.Remove();
        Assert.That((world.Generator.MinHeight, world.Generator.MaxHeight), Is.EqualTo((low, high)));
    }

    [Test]
    public void ItLeavesNothingBehind()
    {
        Show();
        GameObject root = Root.gameObject;
        var chunk = LoadedTerrain.All.First();
        Mesh mesh = chunk.Root.GetComponent<MeshFilter>().sharedMesh;
        Material material = chunk.Root.GetComponent<MeshRenderer>().sharedMaterial;
        GameObject trees = WorldInScene.World.PaintedTrees.Field.gameObject, grass = WorldInScene.World.GroundCover.Field.gameObject;
        WorldInScene.Remove();
        Assert.That(WorldInScene.IsShown, Is.False);
        foreach (Object made in new Object[] { root, mesh, material, trees, grass })
            Assert.That(made == null);
        Assert.That(LoadedTerrain.Count, Is.EqualTo(0));
        Assert.That(world.Generator.PendingWorkerJobs + world.Generator.PendingMainThreadWork, Is.EqualTo(0));

        // In the middle of everything, too, and when the generator itself is deleted.
        WorldInScene.Show(world.Generator, new Vector2(500f, 0f));
        for (int i = 0; i < 30; i++)
        {
            WorldInScene.Step(EditorApplication.timeSinceStartup);
            Thread.Sleep(2);
        }
        root = Root.gameObject;
        Object.DestroyImmediate(world.Generator.gameObject);
        WorldInScene.Step(EditorApplication.timeSinceStartup);
        Assert.That(WorldInScene.IsShown, Is.False);
        Assert.That(root == null);
        Assert.That(LoadedTerrain.Count, Is.EqualTo(0));
    }

    [Test]
    public void ObjectsOnlyStandNearTheCamera()
    {
        WorldInScene.ViewDistance = 200f;
        WorldInScene.ObjectDistance = 20f;
        Show();
        float Distance(LoadedTerrain.Chunk chunk)
        {
            var corner = new Vector2(chunk.OriginX, chunk.OriginZ);
            return GameNet.WorldChunkMath.DistanceToRect(new Vector2(30f, 30f), corner, corner + Vector2.one * chunk.Span);
        }
        int near = 0, far = 0;
        foreach (LoadedTerrain.Chunk chunk in LoadedTerrain.All)
        {
            float distance = Distance(chunk);
            Assert.That(chunk.Placements != null, Is.EqualTo(distance <= 20f), "objects at " + distance);
            if (distance <= 20f)
                near++;
            else
                far++;
        }
        Assert.That(near, Is.GreaterThan(0));
        Assert.That(far, Is.GreaterThan(near));

        // They come as soon as they are asked for.
        WorldInScene.ObjectDistance = 200f;
        WorldInScene.Step(EditorApplication.timeSinceStartup);
        Finish();
        Assert.That(LoadedTerrain.All.All(chunk => chunk.Placements != null || Distance(chunk) > 200f));
    }

    [Test]
    public void RebuildingShowsWhatIsSetNow()
    {
        Show();
        int trees = WorldInScene.World.PaintedTrees.Count;
        float before = LoadedTerrain.All.First(c => c.Coord == Vector2Int.zero).Heights[5, 5];
        forest.runtimeObjects[1].probabilityToSpawn = 0f;
        forest.BiomePrefab.baseElevation += 15f;
        WorldInScene.SettingsChanged(world.Generator);
        Assert.That(WorldInScene.IsOutdated);
        WorldInScene.Rebuild();
        Finish();
        Assert.That(WorldInScene.IsOutdated, Is.False);
        Assert.That(trees, Is.GreaterThan(0));
        Assert.That(WorldInScene.World.PaintedTrees == null || WorldInScene.World.PaintedTrees.Count == 0);
        Assert.That(LoadedTerrain.All.First(c => c.Coord == Vector2Int.zero).Heights[5, 5], Is.GreaterThan(before + 5f));

        // By itself, a moment after the last change.
        WorldInScene.RebuildsItself = true;
        EndlessTerrain old = WorldInScene.World;
        WorldInScene.SettingsChanged(world.Generator);
        double now = EditorApplication.timeSinceStartup;
        WorldInScene.Step(now + 0.2);
        Assert.That(ReferenceEquals(WorldInScene.World, old));
        WorldInScene.Step(now + 5.0);
        Assert.That(ReferenceEquals(WorldInScene.World, old), Is.False);
        Assert.That(WorldInScene.IsShown);
    }
}
#endif
