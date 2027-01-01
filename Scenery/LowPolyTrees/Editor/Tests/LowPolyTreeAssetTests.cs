#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Low poly tree objects and assets: the colliders are exactly the drawn wood and (where leaves collide: by default only
/// mushroom caps) the drawn leaves - non-convex, triangle for triangle, 32-bit indices when an Ultra tree needs them;
/// physics raycasts against them land exactly where rays meet the drawn triangles and tell wood from leaves (every
/// species, at every detail); the generator writes prefabs, meshes and their collision meshes, the palette, the emission
/// map and the material - and updates them in place when run again (GUIDs and hand-made additions kept, an old palette
/// replaced and the trees made for it rebuilt, the detail switched, leaves made to collide or not, a tree with one
/// collider on its drawn mesh given the exact ones, Convex ticked by hand unticked); fruit trees and berry bushes hold every season, their fruit spots, a
/// mesh of ripe comic fruit; trees get copies in a comic and an anime look, which follow their tree; small plants (herbs, flowers, mushrooms, vegetables) get a
/// trigger box to aim at instead of solid colliders - round their produce too, all there is of a mushroom - in their
/// group's folder; and the showcase lays the trees out without overlaps.
/// </summary>
public class LowPolyTreeAssetTests
{
    private const string Folder = "Assets/__LowPolyTreeTests";
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created)
            if (o != null)
                Object.DestroyImmediate(o);
        created.Clear();
        if (AssetDatabase.IsValidFolder(Folder))
            AssetDatabase.DeleteAsset(Folder);
    }

    private GameObject MakeTree(TreeSpecies species, int seed, out LowPolyTreeMeshData data, TreeDetail detail = TreeDetail.High,
        TreeLeavesCollision leaves = TreeLeavesCollision.All)
    {
        data = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, seed, detail);
        Mesh mesh = LowPolyTreeFactory.CreateMesh(data, "Test Tree");
        var material = new Material(LowPolyTreeFactory.LitShader());
        GameObject tree = LowPolyTreeFactory.CreateTree("Test Tree", mesh, material, data, species, TreeFoliage.Green, seed, leaves);
        created.Add(tree);
        created.Add(mesh);
        created.Add(material);
        var info = tree.GetComponent<LowPolyTree>();
        if (info.WoodCollider != null)
            created.Add(info.WoodCollider.sharedMesh);
        if (info.LeavesCollider != null)
            created.Add(info.LeavesCollider.sharedMesh);
        return tree;
    }

    /// <summary>A collision mesh is one part of the drawn mesh exactly: the same triangles, corners and winding, in order.</summary>
    private static void IsExactly(Mesh collision, LowPolyTreeMeshData data, TreePart part)
    {
        Assert.That(collision, Is.Not.Null, part + ": a collision mesh");
        Vector3[] vertices = collision.vertices;
        int[] triangles = collision.triangles;
        int first = part == TreePart.Wood ? 0 : data.WoodTriangleCount;
        Assert.That(triangles.Length, Is.EqualTo(data.TriangleCountOf(part) * 3), part + ": every drawn triangle of the part, no other");
        for (int k = 0; k < triangles.Length; k++)
        {
            Vector3 a = vertices[triangles[k]], b = data.Vertices[data.Triangles[first * 3 + k]];
            if (a.x != b.x || a.y != b.y || a.z != b.z)
                Assert.Fail($"{part}: corner {k % 3} of triangle {k / 3} is at {a}, the drawn one at {b}");
        }
        Assert.That(vertices.Length, Is.LessThan(triangles.Length / 2), part + ": corners shared, not repeated for each triangle");
    }

    [Test]
    public void SmallPlantsHaveATriggerBoxToAimAt()
    {
        // A herb, flower, mushroom or vegetable is walked through: one trigger box round it, no solid collider, whatever
        // the leaves collision (a fern has no wood at all; a mushroom or a row of carrots nothing but its produce).
        foreach (TreeSpecies species in new[] { TreeSpecies.Lavender, TreeSpecies.Rose, TreeSpecies.Chanterelle, TreeSpecies.ChanterelleSingle, TreeSpecies.Carrot, TreeSpecies.Fern })
        {
            GameObject plant = MakeTree(species, 5, out LowPolyTreeMeshData data, leaves: TreeLeavesCollision.All);
            var info = plant.GetComponent<LowPolyTree>();
            Assert.That(plant.GetComponent<MeshCollider>(), Is.Null, $"{species}: no solid collider");
            Assert.That(plant.transform.Find(LowPolyTreeFactory.LeavesColliderName), Is.Null, $"{species}: no leaves collider, even with All");
            Assert.That(info.WoodCollider, Is.Null);
            Assert.That(info.LeavesCollider, Is.Null);
            var box = plant.GetComponent<BoxCollider>();
            Assert.That(box, Is.Not.Null, $"{species}: a box round it");
            Assert.That(info.PlantCollider, Is.SameAs(box));
            Assert.That(box.isTrigger, Is.True, $"{species}: walked through");
            Vector3 size = data.Max - data.Min;
            for (int axis = 0; axis < 3; axis++)
                Assert.That(box.size[axis], Is.GreaterThanOrEqualTo(Mathf.Max(size[axis], LowPolyTreeFactory.PlantBoxMinimum) - 1e-4f),
                    $"{species}: round the whole plant, and big enough to aim at");
            Assert.That(box.center.y - box.size.y * 0.5f, Is.EqualTo(0f).Within(1e-4f), $"{species}: standing on the ground");
            // Round its produce where it grows too (above the ground): all there is of a mushroom.
            foreach (TreeFruitPoint point in data.FruitPoints)
            {
                Vector3 at = point.Position;
                at.y = Mathf.Max(at.y, 0f);
                for (int axis = 0; axis < 3; axis++)
                    Assert.That(Mathf.Abs(at[axis] - box.center[axis]), Is.LessThanOrEqualTo(box.size[axis] * 0.5f + 1e-4f), $"{species}: round its produce");
            }
            Assert.That(info.PartOf(0), Is.EqualTo(data.WoodTriangleCount > 0 ? TreePart.Wood : TreePart.Leaves));

            // Aimed at (a trigger is hit by rays that ask for triggers, as the player's aim does), it is the plant, soft all through.
            Physics.SyncTransforms();
            var down = new Ray(box.bounds.center + Vector3.up * 5f, Vector3.down);
            Assert.That(box.Raycast(down, out RaycastHit hit, 20f), Is.True, $"{species}: aimed at, the box is hit");
            Assert.That(LowPolyTree.TryGetPart(hit, out LowPolyTree hitTree, out TreePart part), Is.True, $"{species}: the hit is on the plant");
            Assert.That(hitTree, Is.SameAs(info));
            Assert.That(part, Is.EqualTo(TreePart.Leaves), $"{species}: soft all through");
        }

        // Made a tree again (the same object), its box goes and the exact colliders come; a collider added by hand stays.
        GameObject swapped = MakeTree(TreeSpecies.Daisy, 3, out _);
        var extra = swapped.AddComponent<SphereCollider>();
        LowPolyTreeMeshData oak = LowPolyTreeBuilder.Build(TreeSpecies.Oak, TreeFoliage.Green, 3, TreeDetail.Low);
        var mesh = LowPolyTreeFactory.CreateMesh(oak, "Swapped Oak");
        Mesh wood = LowPolyTreeFactory.CreateColliderMesh(oak, TreePart.Wood, "Swapped Oak Wood");
        created.Add(mesh);
        created.Add(wood);
        LowPolyTreeFactory.Configure(swapped, mesh, wood, null, swapped.GetComponent<MeshRenderer>().sharedMaterial, oak, TreeSpecies.Oak, TreeFoliage.Green, 3);
        Assert.That(swapped.GetComponent<BoxCollider>(), Is.Null, "the plant's box is gone");
        Assert.That(swapped.GetComponent<LowPolyTree>().PlantCollider, Is.Null);
        Assert.That(swapped.GetComponent<MeshCollider>(), Is.Not.Null, "the wood collides");
        Assert.That(swapped.GetComponent<SphereCollider>(), Is.SameAs(extra), "a collider added by hand stays");
    }

    [Test]
    public void TheCollidersAreExactlyTheDrawnWoodAndLeaves()
    {
        GameObject tree = MakeTree(TreeSpecies.Oak, 5, out LowPolyTreeMeshData data);
        var filter = tree.GetComponent<MeshFilter>();
        var info = tree.GetComponent<LowPolyTree>();
        var wood = tree.GetComponent<MeshCollider>();
        Transform child = tree.transform.Find(LowPolyTreeFactory.LeavesColliderName);
        Assert.That(tree.GetComponent<MeshRenderer>().sharedMaterial, Is.Not.Null);
        Assert.That(wood, Is.Not.Null, "the wood's collider is on the tree");
        Assert.That(child, Is.Not.Null, "the leaves' collider is on a child");
        var leaves = child.GetComponent<MeshCollider>();
        Assert.That(info.WoodCollider, Is.SameAs(wood));
        Assert.That(info.LeavesCollider, Is.SameAs(leaves));
        Assert.That(child.gameObject.layer, Is.EqualTo(tree.layer));
        foreach (MeshCollider collider in new[] { wood, leaves })
        {
            Assert.That(collider.convex, Is.False, "non-convex: follows the branches and leaf clusters, not a hull around them");
            Assert.That(collider.isTrigger, Is.False);
            Assert.That(collider.sharedMesh, Is.Not.SameAs(filter.sharedMesh));
        }
        IsExactly(wood.sharedMesh, data, TreePart.Wood);
        IsExactly(leaves.sharedMesh, data, TreePart.Leaves);

        Mesh mesh = filter.sharedMesh;
        Assert.That(mesh.isReadable, Is.True, "readable, so object placement can measure the trunk's foot");
        Assert.That(mesh.vertexCount, Is.EqualTo(data.Vertices.Length));
        Assert.That(mesh.triangles.Length, Is.EqualTo(data.Triangles.Length));
        Assert.That(mesh.bounds.min.y, Is.EqualTo(0f).Within(1e-4f), "the pivot is on the ground");

        Assert.That(info.Species, Is.EqualTo(TreeSpecies.Oak));
        Assert.That(info.Seed, Is.EqualTo(5));
        Assert.That(info.Detail, Is.EqualTo(TreeDetail.High), "built at High detail unless asked otherwise");
        Assert.That(info.Triangles, Is.EqualTo(data.TriangleCount));
        Assert.That(info.PartOf(0), Is.EqualTo(TreePart.Wood));
        Assert.That(info.PartOf(data.TriangleCount - 1), Is.EqualTo(TreePart.Leaves));

        // By default foliage does not collide (characters walk through it up to the trunk), mushroom caps do.
        GameObject open = MakeTree(TreeSpecies.Bush, 5, out LowPolyTreeMeshData bush, leaves: TreeLeavesCollision.SolidOnly);
        Assert.That(open.transform.Find(LowPolyTreeFactory.LeavesColliderName), Is.Null, "foliage does not collide by default");
        Assert.That(open.GetComponent<LowPolyTree>().LeavesCollider, Is.Null);
        IsExactly(open.GetComponent<MeshCollider>().sharedMesh, bush, TreePart.Wood);
        GameObject mushroom = MakeTree(TreeSpecies.GiantMushroom, 5, out LowPolyTreeMeshData giant, leaves: TreeLeavesCollision.SolidOnly);
        Assert.That(mushroom.GetComponent<LowPolyTree>().LeavesCollider, Is.Not.Null, "a mushroom's cap collides by default");
        IsExactly(mushroom.GetComponent<LowPolyTree>().LeavesCollider.sharedMesh, giant, TreePart.Leaves);
        GameObject bare = MakeTree(TreeSpecies.GiantMushroom, 5, out _, leaves: TreeLeavesCollision.None);
        Assert.That(bare.GetComponent<LowPolyTree>().LeavesCollider, Is.Null, "nothing but the wood collides");
        Assert.That(bare.transform.Find(LowPolyTreeFactory.LeavesColliderName), Is.Null);

        // A tree without leaves has nothing for a leaves collider.
        GameObject dead = MakeTree(TreeSpecies.DeadTree, 5, out LowPolyTreeMeshData deadData);
        Assert.That(deadData.TriangleCountOf(TreePart.Leaves), Is.EqualTo(0));
        Assert.That(dead.transform.Find(LowPolyTreeFactory.LeavesColliderName), Is.Null);
        IsExactly(dead.GetComponent<MeshCollider>().sharedMesh, deadData, TreePart.Wood);
    }

    [Test]
    public void ConvexTickedByHandIsUntickedWhenTheTreeIsMadeAgain()
    {
        // Ticked to see the collider, say: a convex collider is one hull round the whole tree, cap and all, that keeps
        // characters from the stem. (Without a mesh while ticked, so no hull is cooked.)
        GameObject tree = MakeTree(TreeSpecies.GiantMushroom, 5, out LowPolyTreeMeshData data, leaves: TreeLeavesCollision.SolidOnly);
        var info = tree.GetComponent<LowPolyTree>();
        MeshCollider wood = info.WoodCollider, leaves = info.LeavesCollider;
        Assert.That(leaves, Is.Not.Null, "a mushroom's cap collides");
        Mesh woodMesh = wood.sharedMesh, leavesMesh = leaves.sharedMesh;
        foreach (MeshCollider collider in new[] { wood, leaves })
        {
            collider.sharedMesh = null;
            collider.convex = true;
        }

        LowPolyTreeFactory.Configure(tree, tree.GetComponent<MeshFilter>().sharedMesh, woodMesh, leavesMesh,
            tree.GetComponent<MeshRenderer>().sharedMaterial, data, TreeSpecies.GiantMushroom, TreeFoliage.Green, 5);
        Assert.That(tree.GetComponent<MeshCollider>(), Is.SameAs(wood), "the same collider, reused");
        Assert.That(wood.convex, Is.False, "the stem's collider is exact again");
        Assert.That(leaves.convex, Is.False, "and the cap's");
        Assert.That(wood.sharedMesh, Is.SameAs(woodMesh));
        Assert.That(leaves.sharedMesh, Is.SameAs(leavesMesh));
    }

    [Test]
    public void ABigUltraTreeGets32BitIndices()
    {
        GameObject tree = MakeTree(TreeSpecies.WorldTree, 5, out LowPolyTreeMeshData data, TreeDetail.Ultra);
        Mesh mesh = tree.GetComponent<MeshFilter>().sharedMesh;
        Assert.That(data.Vertices.Length, Is.GreaterThan(65535), "too many vertices for 16-bit indices");
        Assert.That(mesh.indexFormat, Is.EqualTo(UnityEngine.Rendering.IndexFormat.UInt32));
        Assert.That(mesh.vertexCount, Is.EqualTo(data.Vertices.Length), "every vertex kept");
        Assert.That(mesh.triangles.Length, Is.EqualTo(data.Triangles.Length));
        var info = tree.GetComponent<LowPolyTree>();
        Assert.That(info.WoodCollider.sharedMesh.triangles.Length + info.LeavesCollider.sharedMesh.triangles.Length, Is.EqualTo(data.Triangles.Length),
            "the colliders hold every triangle");

        GameObject small = MakeTree(TreeSpecies.Pine, 5, out _, TreeDetail.High);
        Assert.That(small.GetComponent<MeshFilter>().sharedMesh.indexFormat, Is.EqualTo(UnityEngine.Rendering.IndexFormat.UInt16), "16-bit when they fit");
    }

    /// <summary>Every tree at every detail (not the small plants: they have a trigger box, see <see cref="SmallPlantsHaveATriggerBoxToAimAt"/>).</summary>
    private static IEnumerable<TestCaseData> AllSpecies()
    {
        foreach (TreeDetail detail in new[] { TreeDetail.High, TreeDetail.Low, TreeDetail.Ultra })
            foreach (TreeSpecies species in LowPolyTreeCatalog.Species)
                if (!LowPolyTreeCatalog.IsSmallPlant(species))
                    yield return new TestCaseData(species, detail).SetName($"RaycastsHitTheColliderExactlyWhereTheTreeIsDrawn({species}, {detail})");
    }

    [TestCaseSource(nameof(AllSpecies))]
    public void RaycastsHitTheColliderExactlyWhereTheTreeIsDrawn(TreeSpecies species, TreeDetail detail)
    {
        GameObject tree = MakeTree(species, 11, out LowPolyTreeMeshData data, detail);
        var info = tree.GetComponent<LowPolyTree>();
        Physics.SyncTransforms();

        // Rays from all round the tree, towards the middle of a random triangle or a random point of its box: the
        // nearer physics hit of the two colliders must be the first drawn triangle on the ray (an exact ray / triangle
        // test on the mesh data), and a ray that meets no triangle must hit nothing.
        var rng = new TreeRandom(97);
        Vector3 centre = (data.Min + data.Max) * 0.5f;
        float reach = (data.Max - data.Min).magnitude + 10f;
        int hits = 0, misses = 0, disagreements = 0, partsAgree = 0, woodHits = 0, woodDisagreements = 0;
        for (int i = 0; i < 400; i++)
        {
            Vector3 from = centre + RandomDirection(rng) * reach;
            Vector3 target;
            if (i % 2 == 0)
            {
                int t = rng.Range(0, data.TriangleCount);
                target = (data.Vertices[data.Triangles[t * 3]] + data.Vertices[data.Triangles[t * 3 + 1]] + data.Vertices[data.Triangles[t * 3 + 2]]) / 3f;
            }
            else
            {
                target = new Vector3(rng.Range(data.Min.x, data.Max.x), rng.Range(data.Min.y, data.Max.y), rng.Range(data.Min.z, data.Max.z));
            }
            var ray = new Ray(from, (target - from).normalized);
            // The wood's collider alone (what characters bump into by default) is the drawn wood alone.
            bool woodExpected = FirstHit(data, ray, 0, data.WoodTriangleCount, out float woodDistance, out _);
            bool woodActual = info.WoodCollider.Raycast(ray, out RaycastHit woodHit, reach * 2f);
            if (woodExpected != woodActual || (woodExpected && Mathf.Abs(woodHit.distance - woodDistance) > 2e-3f))
                woodDisagreements++;
            bool expected = FirstHit(data, ray, 0, data.TriangleCount, out float distance, out int triangle);
            bool actual = Raycast(info, ray, reach * 2f, out RaycastHit hit);
            if (expected != actual || (expected && Mathf.Abs(hit.distance - distance) > 2e-3f))
            {
                disagreements++;
                continue;
            }
            if (!expected)
            {
                misses++;
                continue;
            }
            hits++;
            Assert.That(LowPolyTree.TryGetPart(hit, out LowPolyTree hitTree, out TreePart part), Is.True);
            Assert.That(hitTree, Is.SameAs(info));
            if (part == data.PartOf(triangle))
                partsAgree++;
            if (part == TreePart.Wood)
                woodHits++;
        }
        Assert.That(hits, Is.GreaterThan(50), "enough rays hit the tree");
        Assert.That(misses, Is.GreaterThan(10), "enough rays pass through the gaps and around it");
        // Only a ray grazing an edge exactly can come out differently in float maths.
        Assert.That(disagreements, Is.LessThanOrEqualTo(2), "the colliders match the drawn shape");
        Assert.That(woodDisagreements, Is.LessThanOrEqualTo(2), "the wood's collider matches the drawn wood");
        Assert.That(partsAgree, Is.GreaterThanOrEqualTo(hits - 2), "the collider hit tells wood from leaves");
        Assert.That(woodHits, Is.GreaterThan(0), "some rays hit the wood");
        if (species != TreeSpecies.DeadTree)
            Assert.That(woodHits, Is.LessThan(hits), "some rays hit the leaves");
    }

    /// <summary>The nearer hit of a tree's two colliders.</summary>
    private static bool Raycast(LowPolyTree tree, Ray ray, float length, out RaycastHit hit)
    {
        bool any = tree.WoodCollider.Raycast(ray, out hit, length);
        if (tree.LeavesCollider != null && tree.LeavesCollider.Raycast(ray, out RaycastHit leaves, length) && (!any || leaves.distance < hit.distance))
        {
            hit = leaves;
            any = true;
        }
        return any;
    }

    [Test]
    public void TheDefaultsAreTheCatalogsDefaults()
    {
        int total = 0;
        foreach (LowPolyTreeGenerator.Request request in LowPolyTreeGenerator.Defaults)
        {
            Assert.That(LowPolyTreeCatalog.Supports(request.Species, request.Foliage), Is.True);
            total += request.Variants;
        }
        Assert.That(total, Is.EqualTo(LowPolyTreeCatalog.DefaultCount));
        Assert.That(new LowPolyTreeGenerator.Options().Requests.Count, Is.EqualTo(LowPolyTreeCatalog.Defaults.Length));
    }

    [Test]
    public void AnOldPaletteIsReplacedAndTheTreesMadeForItAreRebuilt()
    {
        // A bush generated earlier at Low detail; then its mesh given other UVs and the palette swapped for one of another
        // size, as an older version left them.
        var bushOptions = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Detail = TreeDetail.Low,
            Requests = new List<LowPolyTreeGenerator.Request> { new LowPolyTreeGenerator.Request(TreeSpecies.Bush, TreeFoliage.Green, 1) },
        };
        LowPolyTreeGenerator.Generate(bushOptions);
        string bushPath = Folder + "/Bush_01.prefab";
        string meshPath = Folder + "/" + LowPolyTreeGenerator.MeshFolder + "/Bush_01.asset";
        string meshGuid = AssetDatabase.AssetPathToGUID(meshPath);
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        mesh.uv = new Vector2[mesh.vertexCount];
        EditorUtility.SetDirty(mesh);
        AssetDatabase.SaveAssets();
        string palettePath = Folder + "/" + LowPolyTreeGenerator.PaletteFile;
        var old = new Texture2D(32, 64, TextureFormat.RGBA32, false);
        System.IO.File.WriteAllBytes(palettePath, old.EncodeToPNG());
        Object.DestroyImmediate(old);
        AssetDatabase.ImportAsset(palettePath, ImportAssetOptions.ForceUpdate);

        // Generating another tree there writes the palette again, and rebuilds the bush (at its own detail) to match.
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Requests = new List<LowPolyTreeGenerator.Request> { new LowPolyTreeGenerator.Request(TreeSpecies.Stump, TreeFoliage.Green, 1) },
        };
        LowPolyTreeGenerator.Result result = LowPolyTreeGenerator.Generate(options);
        var palette = AssetDatabase.LoadAssetAtPath<Texture2D>(palettePath);
        Assert.That(palette.width, Is.EqualTo(LowPolyTreePalette.Width));
        Assert.That(palette.height, Is.EqualTo(LowPolyTreePalette.Height));
        Assert.That(result.Report, Does.Contain("palette and emission map were written again"));
        Assert.That(result.Report, Does.Contain("1 other tree(s)"));
        LowPolyTree bush = AssetDatabase.LoadAssetAtPath<GameObject>(bushPath).GetComponent<LowPolyTree>();
        Assert.That(bush.Detail, Is.EqualTo(TreeDetail.Low), "rebuilt at the detail it was made at");
        LowPolyTreeMeshData expected = LowPolyTreeBuilder.Build(TreeSpecies.Bush, TreeFoliage.Green, bush.Seed, TreeDetail.Low);
        mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        Assert.That(AssetDatabase.AssetPathToGUID(meshPath), Is.EqualTo(meshGuid), "the same mesh asset, updated in place");
        Assert.That(mesh.uv, Is.EqualTo(expected.Uvs), "UVs on the new palette");
        Assert.That(bush.Triangles, Is.EqualTo(expected.TriangleCount));

        // Generating again keeps the palette (and says nothing about it).
        result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Report, Does.Not.Contain("written again"));
    }

    [Test]
    public void TheShowcaseLaysTheTreesOutInRowsWithoutOverlaps()
    {
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Requests = new List<LowPolyTreeGenerator.Request>
            {
                new LowPolyTreeGenerator.Request(TreeSpecies.Oak, TreeFoliage.Green, 2),
                new LowPolyTreeGenerator.Request(TreeSpecies.Bush, TreeFoliage.Autumn, 2),
                new LowPolyTreeGenerator.Request(TreeSpecies.FallenLog, TreeFoliage.Green, 1),
            },
        };
        LowPolyTreeGenerator.Generate(options);
        List<GameObject> prefabs = LowPolyTreeShowcaseScene.FindTrees(Folder);
        Assert.That(prefabs.Count, Is.EqualTo(5));
        Assert.That(prefabs[0].GetComponent<LowPolyTree>().Species, Is.EqualTo(TreeSpecies.Oak), "sorted by species");

        var parent = new GameObject("Showcase Test");
        created.Add(parent);
        Bounds area = LowPolyTreeShowcaseScene.Place(prefabs, parent.transform);
        Assert.That(parent.transform.childCount, Is.EqualTo(5));
        var boxes = new List<Bounds>();
        float oakZ = 0f, bushZ = 0f;
        foreach (Transform child in parent.transform)
        {
            Assert.That(PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject), Is.Not.Null, "instances keep their prefab link");
            Bounds mesh = child.GetComponent<MeshFilter>().sharedMesh.bounds;
            var box = new Bounds(child.position + mesh.center, mesh.size);
            Assert.That(box.min.y, Is.EqualTo(0f).Within(1e-3f), "on the ground");
            Assert.That(area.Contains(box.center), Is.True);
            foreach (Bounds other in boxes)
                Assert.That(box.Intersects(other), Is.False, child.name + " overlaps another tree");
            boxes.Add(box);
            LowPolyTree info = child.GetComponent<LowPolyTree>();
            if (info.Species == TreeSpecies.Oak)
                oakZ = box.center.z;
            if (info.Species == TreeSpecies.Bush)
                bushZ = box.center.z;
        }
        Assert.That(bushZ, Is.LessThan(oakZ), "the small trees stand in front");
    }

    [Test]
    public void GeneratesPrefabsAndUpdatesThemInPlace()
    {
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Seed = 1,
            Requests = new List<LowPolyTreeGenerator.Request>
            {
                new LowPolyTreeGenerator.Request(TreeSpecies.Pine, TreeFoliage.Snowy, 2),
                new LowPolyTreeGenerator.Request(TreeSpecies.Palm, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.GiantMushroom, TreeFoliage.Glowing, 1),
            },
        };
        LowPolyTreeGenerator.Result result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Prefabs.Count, Is.EqualTo(4));

        string palettePath = Folder + "/" + LowPolyTreeGenerator.PaletteFile;
        var palette = AssetDatabase.LoadAssetAtPath<Texture2D>(palettePath);
        Assert.That(palette, Is.Not.Null);
        Assert.That(palette.filterMode, Is.EqualTo(FilterMode.Point));
        Assert.That(palette.mipmapCount, Is.EqualTo(1));
        var emission = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + LowPolyTreeGenerator.EmissionFile);
        Assert.That(emission, Is.Not.Null);
        Assert.That(emission.width, Is.EqualTo(palette.width), "the emission map has the palette's layout");
        Assert.That(emission.height, Is.EqualTo(palette.height));
        Assert.That(emission.filterMode, Is.EqualTo(FilterMode.Point));
        var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeGenerator.MaterialFile);
        Assert.That(material, Is.Not.Null);
        foreach (string slot in new[] { "_EmissionMap", "_EmissiveColorMap" })
            if (material.HasProperty(slot))
                Assert.That(material.GetTexture(slot), Is.SameAs(emission), "glowing trees glow: the emission map is in " + slot);
        if (material.HasProperty("_EmissionMap"))
        {
            Assert.That(material.IsKeywordEnabled("_EMISSION"), Is.True, "emission on");
            Assert.That(material.GetColor("_EmissionColor").maxColorComponent, Is.GreaterThan(1f), "bright enough for bloom");
        }

        string prefabPath = Folder + "/Pine_Snowy_01.prefab";
        string meshPath = Folder + "/" + LowPolyTreeGenerator.MeshFolder + "/Pine_Snowy_01.asset";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        Assert.That(prefab, Is.Not.Null);
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Palm_01.prefab"), Is.Not.Null);
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/GiantMushroom_Glowing_01.prefab"), Is.Not.Null);
        foreach (GameObject p in result.Prefabs)
            CheckPrefab(p, material);
        Assert.That(AssetDatabase.GetAssetPath(prefab.GetComponent<MeshFilter>().sharedMesh), Is.EqualTo(meshPath));
        Assert.That(prefab.GetComponent<LowPolyTree>().Foliage, Is.EqualTo(TreeFoliage.Snowy));

        // Something added by hand, then generating again with another seed: same assets, new shape, addition kept.
        string prefabGuid = AssetDatabase.AssetPathToGUID(prefabPath);
        string meshGuid = AssetDatabase.AssetPathToGUID(meshPath);
        Vector3[] before = prefab.GetComponent<MeshFilter>().sharedMesh.vertices;
        long woodId = LocalId(prefab.GetComponent<LowPolyTree>().WoodCollider.sharedMesh);
        string capPath = Folder + "/GiantMushroom_Glowing_01.prefab";
        long capId = LocalId(AssetDatabase.LoadAssetAtPath<GameObject>(capPath).GetComponent<LowPolyTree>().LeavesCollider.sharedMesh);
        GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
        new GameObject("Added By Hand").transform.SetParent(contents.transform, false);
        PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
        PrefabUtility.UnloadPrefabContents(contents);

        options.Seed = 2;
        LowPolyTreeGenerator.Generate(options);
        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        Assert.That(AssetDatabase.AssetPathToGUID(prefabPath), Is.EqualTo(prefabGuid), "the prefab keeps its GUID");
        Assert.That(AssetDatabase.AssetPathToGUID(meshPath), Is.EqualTo(meshGuid), "the mesh keeps its GUID");
        Assert.That(prefab.transform.Find("Added By Hand"), Is.Not.Null, "what was added by hand stays");
        Assert.That(prefab.GetComponent<MeshFilter>().sharedMesh.vertices, Is.Not.EqualTo(before), "the new seed gives a new shape");
        CheckPrefab(prefab, material);
        Assert.That(LocalId(prefab.GetComponent<LowPolyTree>().WoodCollider.sharedMesh), Is.EqualTo(woodId), "the collision meshes are updated in place");
        Assert.That(LocalId(AssetDatabase.LoadAssetAtPath<GameObject>(capPath).GetComponent<LowPolyTree>().LeavesCollider.sharedMesh), Is.EqualTo(capId));

        // Every tree's leaves made to collide: the pine's needles get their collider; then none: every leaves collider
        // and its mesh go (the cap's too); then the default again.
        options.LeavesCollision = TreeLeavesCollision.All;
        result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Report, Does.Contain("exact wood and leaves colliders"));
        foreach (GameObject p in result.Prefabs)
            CheckPrefab(p, material, TreeLeavesCollision.All);
        options.LeavesCollision = TreeLeavesCollision.None;
        result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Report, Does.Contain("leaves do not collide"));
        foreach (GameObject p in result.Prefabs)
            CheckPrefab(p, material, TreeLeavesCollision.None);
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath).transform.Find("Added By Hand"), Is.Not.Null);
        foreach (GameObject p in result.Prefabs)
        {
            string path = AssetDatabase.GetAssetPath(p.GetComponent<MeshFilter>().sharedMesh);
            Assert.That(Array.Exists(AssetDatabase.LoadAllAssetRepresentationsAtPath(path), o => o.name.EndsWith("Leaves Collider", StringComparison.Ordinal)),
                Is.False, p.name + ": no leaves collision mesh left behind");
        }
        options.LeavesCollision = TreeLeavesCollision.SolidOnly;
        result = LowPolyTreeGenerator.Generate(options);
        foreach (GameObject p in result.Prefabs)
            CheckPrefab(p, material);
    }

    [Test]
    public void SmallPlantsGoInFoldersOfTheirOwnWithATriggerBox()
    {
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Seed = 1,
            Detail = TreeDetail.Low,
            LeavesCollision = TreeLeavesCollision.All,
            Requests = new List<LowPolyTreeGenerator.Request>
            {
                new LowPolyTreeGenerator.Request(TreeSpecies.Lavender, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.Chanterelle, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.Carrot, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.Fern, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.Oak, TreeFoliage.Green, 1),
            },
        };
        LowPolyTreeGenerator.Result result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Prefabs.Count, Is.EqualTo(5));
        var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeGenerator.MaterialFile);
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Herbs/Lavender_01.prefab"), Is.Not.Null, "herbs in Herbs");
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Mushrooms/Chanterelle_01.prefab"), Is.Not.Null, "mushrooms in Mushrooms");
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Vegetables/Carrot_01.prefab"), Is.Not.Null, "vegetables in Vegetables");
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Wild Plants/Fern_01.prefab"), Is.Not.Null, "ferns in Wild Plants");
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Oak_01.prefab"), Is.Not.Null, "trees where they always were");
        foreach (GameObject prefab in result.Prefabs)
            CheckPrefab(prefab, material, TreeLeavesCollision.All);

        // A herb holds its flowers to pick; a fern has nothing to pick.
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Herbs/Lavender_01.prefab").GetComponent<LowPolyTreeFruit>(), Is.Not.Null, "lavender holds its flowers");
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Wild Plants/Fern_01.prefab").GetComponent<LowPolyTreeFruit>(), Is.Null, "nothing to pick on a fern");

        // The showcase finds them in their folders; generating again keeps them where they are.
        Assert.That(LowPolyTreeShowcaseScene.FindTrees(Folder).Count, Is.EqualTo(5));
        string guid = AssetDatabase.AssetPathToGUID(Folder + "/Herbs/Lavender_01.prefab");
        result = LowPolyTreeGenerator.Generate(options);
        Assert.That(AssetDatabase.AssetPathToGUID(Folder + "/Herbs/Lavender_01.prefab"), Is.EqualTo(guid), "updated in place");
        foreach (GameObject prefab in result.Prefabs)
            CheckPrefab(prefab, material, TreeLeavesCollision.All);
    }

    [Test]
    public void FruitTreesHoldEverySeasonAndTheirFruit()
    {
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Seed = 1,
            Detail = TreeDetail.Low,
            Requests = new List<LowPolyTreeGenerator.Request>
            {
                new LowPolyTreeGenerator.Request(TreeSpecies.AppleTree, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.OrangeTree, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.BlueberryBush, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.Oak, TreeFoliage.Green, 1),
            },
        };
        LowPolyTreeGenerator.Result result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Prefabs.Count, Is.EqualTo(4));
        Assert.That(result.Report, Does.Contain("3 of them are fruit trees"));
        var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeGenerator.MaterialFile);
        // Comic fruit: a material of their own with a smooth palette, and one for the line round them.
        var fruitMaterial = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeLookMaker.FruitMaterialFile);
        var fruitInk = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeLookMaker.FruitInkFile);
        var fruitPalette = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + LowPolyTreeLookMaker.FruitPaletteFile);
        Assert.That(fruitMaterial, Is.Not.Null, "the fruit's material");
        Assert.That(fruitInk, Is.Not.Null, "the line round the fruit");
        Assert.That(fruitPalette, Is.Not.Null, "the fruit's palette");
        Assert.That(fruitPalette.width, Is.EqualTo(LowPolyFruitPalette.Width));
        Assert.That(fruitPalette.height, Is.EqualTo(LowPolyFruitPalette.Height));
        Assert.That(fruitPalette.filterMode, Is.EqualTo(FilterMode.Bilinear));
        Assert.That(fruitMaterial.GetTexture("_BaseMap"), Is.SameAs(fruitPalette));

        foreach (GameObject prefab in result.Prefabs)
        {
            CheckPrefab(prefab, material);
            LowPolyTree info = prefab.GetComponent<LowPolyTree>();
            LowPolyTreeFruit fruit = prefab.GetComponent<LowPolyTreeFruit>();
            if (!LowPolyTreeCatalog.BearsFruit(info.Species))
            {
                Assert.That(fruit, Is.Null, prefab.name + ": no fruit");
                Assert.That(prefab.transform.Find(LowPolyTreeFruit.FruitChildName), Is.Null, prefab.name);
                continue;
            }
            TreeFruit kind = LowPolyTreeCatalog.Fruit(info.Species);
            LowPolyTreeMeshData data = LowPolyTreeBuilder.Build(info.Species, info.Foliage, info.Seed, info.Detail);
            Assert.That(fruit, Is.Not.Null, prefab.name + ": its fruit");
            Assert.That(fruit.Kind, Is.EqualTo(kind));
            Assert.That(fruit.Detail, Is.EqualTo(TreeDetail.Low));
            Assert.That(fruit.FruitMaterial, Is.SameAs(fruitMaterial));
            Assert.That(fruit.FruitInk, Is.SameAs(fruitInk));
            Assert.That(fruit.Points, Is.EqualTo(data.FruitPoints), prefab.name + ": the spots its fruit hang from");

            // Every season, kept in the tree's mesh asset; the wood (and so its collider) the same in each.
            TreeFoliage[] foliages = LowPolyTreeCatalog.Foliages(info.Species);
            Assert.That(fruit.Foliages.Count, Is.EqualTo(foliages.Length), prefab.name + ": every season it goes through");
            Mesh worn = prefab.GetComponent<MeshFilter>().sharedMesh;
            string meshPath = AssetDatabase.GetAssetPath(worn);
            Assert.That(fruit.MeshOf(info.Foliage), Is.SameAs(worn), prefab.name + ": it wears its own mesh");
            foreach (TreeFoliage foliage in foliages)
            {
                Mesh mesh = fruit.MeshOf(foliage);
                Assert.That(mesh, Is.Not.Null, $"{prefab.name} {foliage}");
                Assert.That(AssetDatabase.GetAssetPath(mesh), Is.EqualTo(meshPath), $"{prefab.name} {foliage}: kept in the tree's mesh asset");
                LowPolyTreeMeshData season = LowPolyTreeBuilder.Build(info.Species, foliage, info.Seed, info.Detail);
                Assert.That(mesh.triangles.Length, Is.EqualTo(season.TriangleCount * 3), $"{prefab.name} {foliage}");
                Assert.That(season.WoodTriangleCount, Is.EqualTo(info.WoodTriangles), $"{prefab.name} {foliage}: the same wood");
            }

            // The fruit shows in the editor: every fruit ripe, on the fruit's material.
            Transform child = prefab.transform.Find(LowPolyTreeFruit.FruitChildName);
            Assert.That(child, Is.Not.Null, prefab.name + ": the fruit's child");
            Mesh ripe = child.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(ripe, Is.Not.Null, prefab.name + ": ripe fruit in the editor");
            Assert.That(AssetDatabase.GetAssetPath(ripe), Is.EqualTo(Folder + "/" + LowPolyTreeGenerator.MeshFolder + "/" + LowPolyTreeLookMaker.FruitFolder + "/" + prefab.name + " Fruit.asset"),
                prefab.name + ": an asset of its own");
            var expected = new LowPolyFruitMesh();
            LowPolyTreeFruit.BuildAll(expected, kind, fruit.Variety, info.Detail, data.FruitPoints, info.Seed, i => LowPolyTreeFruit.RipeLook(info.Seed, i));
            Assert.That(ripe.triangles.Length, Is.EqualTo(expected.TriangleCount * 3), prefab.name + ": every fruit");
            Assert.That(child.GetComponent<MeshRenderer>().sharedMaterials, Is.EqualTo(new[] { fruitMaterial, fruitInk }), prefab.name + ": comic fruit with a line round them");
        }

        // Generating again updates the seasons in place, with the new seed's spots.
        string applePath = Folder + "/AppleTree_01.prefab";
        long blossomId = LocalId(AssetDatabase.LoadAssetAtPath<GameObject>(applePath).GetComponent<LowPolyTreeFruit>().MeshOf(TreeFoliage.Blossom));
        options.Seed = 2;
        LowPolyTreeGenerator.Generate(options);
        GameObject apple = AssetDatabase.LoadAssetAtPath<GameObject>(applePath);
        Assert.That(LocalId(apple.GetComponent<LowPolyTreeFruit>().MeshOf(TreeFoliage.Blossom)), Is.EqualTo(blossomId), "the seasons are updated in place");
        Assert.That(apple.GetComponent<LowPolyTreeFruit>().Points,
            Is.EqualTo(LowPolyTreeBuilder.Build(TreeSpecies.AppleTree, TreeFoliage.Green, apple.GetComponent<LowPolyTree>().Seed, TreeDetail.Low).FruitPoints),
            "the new seed's spots");
    }

    [Test]
    public void TreesGetCopiesInAComicAndAnAnimeLook()
    {
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Seed = 1,
            Detail = TreeDetail.Low,
            Requests = new List<LowPolyTreeGenerator.Request>
            {
                new LowPolyTreeGenerator.Request(TreeSpecies.Oak, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.AppleTree, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.Lavender, TreeFoliage.Green, 1),
            },
        };
        List<GameObject> trees = LowPolyTreeGenerator.Generate(options).Prefabs;
        foreach (TreeLook look in LowPolyTreeLooks.Drawn)
        {
            Assert.That(LowPolyTreeLookMaker.MakeCopies(trees, look).Count, Is.EqualTo(3), look.ToString());
            Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{look}/Oak_01 {look}.prefab"), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/{look}/Herbs/Lavender_01 {look}.prefab"), Is.Not.Null, "small plants in their group's folder");
            var palette = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + LowPolyTreeLookMaker.PaletteFile(look));
            Assert.That(palette.width, Is.EqualTo(LowPolyTreePalette.Width));
            Assert.That(palette.height, Is.EqualTo(LowPolyTreePalette.Height));
            Assert.That(palette.filterMode, Is.EqualTo(FilterMode.Point));
            foreach (GameObject tree in trees)
                IsCopyOf(LowPolyTreeLookMaker.CopyOf(tree, look), tree, look);
        }
        Assert.That(LowPolyTreeLookMaker.CanCopy(LowPolyTreeLookMaker.CopyOf(trees[0], TreeLook.Comic)), Is.False, "no copies of copies");
        Assert.That(LowPolyTreeLookMaker.MakeCopy(trees[0], TreeLook.Classic), Is.Null, "the classic look is the tree itself");

        // The showcase shows one look at a time.
        Assert.That(LowPolyTreeShowcaseScene.FindTrees(Folder).Count, Is.EqualTo(3));
        Assert.That(LowPolyTreeShowcaseScene.FindTrees(Folder, TreeLook.Comic).Count, Is.EqualTo(3));

        // Something added to a copy by hand; then the trees made again, of another shape: the copies follow them.
        string path = $"{Folder}/Comic/AppleTree_01 Comic.prefab", guid = AssetDatabase.AssetPathToGUID(path);
        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        new GameObject("Added By Hand").transform.SetParent(contents.transform, false);
        PrefabUtility.SaveAsPrefabAsset(contents, path);
        PrefabUtility.UnloadPrefabContents(contents);
        options.Seed = 2;
        LowPolyTreeGenerator.Result result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Copies, Is.EqualTo(6), "every copy there is");
        foreach (GameObject tree in result.Prefabs)
            foreach (TreeLook look in LowPolyTreeLooks.Drawn)
                IsCopyOf(LowPolyTreeLookMaker.CopyOf(tree, look), tree, look);
        Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid), "updated in place");
        Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(path).transform.Find("Added By Hand"), Is.Not.Null, "what was added by hand stays");

        // Copies only of what has some, unless they are asked for.
        options.Requests = new List<LowPolyTreeGenerator.Request> { new LowPolyTreeGenerator.Request(TreeSpecies.Pine, TreeFoliage.Green, 1) };
        Assert.That(LowPolyTreeGenerator.Generate(options).Copies, Is.Zero);
        options.AlsoIn.Add(TreeLook.Anime);
        result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Copies, Is.EqualTo(1));
        IsCopyOf(LowPolyTreeLookMaker.CopyOf(result.Prefabs[0], TreeLook.Anime), result.Prefabs[0], TreeLook.Anime);
    }

    [Test]
    public void TreesOfOneShapeShareTheirLinesUntilOneChanges()
    {
        // An oak in leaf and one in blossom from the same seed: one shape. Lines that fit are kept, whoever's they are.
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Seed = 1,
            Detail = TreeDetail.Low,
            Requests = new List<LowPolyTreeGenerator.Request>
            {
                new LowPolyTreeGenerator.Request(TreeSpecies.Oak, TreeFoliage.Green, 1),
                new LowPolyTreeGenerator.Request(TreeSpecies.Oak, TreeFoliage.Blossom, 1),
            },
            AlsoIn = new List<TreeLook> { TreeLook.Comic },
        };
        List<GameObject> trees = LowPolyTreeGenerator.Generate(options).Prefabs;
        string blossom = LowPolyTreeLookMaker.CopyPath(trees[1], TreeLook.Comic);
        Mesh lines = LinesOf(LowPolyTreeLookMaker.CopyOf(trees[0], TreeLook.Comic));
        GameObject contents = PrefabUtility.LoadPrefabContents(blossom);
        contents.GetComponent<LowPolyTreeInk>().Lines.GetComponent<MeshFilter>().sharedMesh = lines;
        PrefabUtility.SaveAsPrefabAsset(contents, blossom);
        PrefabUtility.UnloadPrefabContents(contents);
        LowPolyTreeLookMaker.MakeCopies(trees, TreeLook.Comic);
        Assert.That(LinesOf(LowPolyTreeLookMaker.CopyOf(trees[1], TreeLook.Comic)), Is.SameAs(lines), "still the green oak's: they fit");

        // The green oak alone grows another way: the oak in blossom keeps its lines.
        Vector3[] before = lines.vertices;
        options.Seed = 5;
        options.Requests.RemoveAt(1);
        GameObject green = LowPolyTreeGenerator.Generate(options).Prefabs[0];
        Assert.That(lines.vertices, Is.EqualTo(before), "the shared lines are left alone");
        Assert.That(LinesOf(LowPolyTreeLookMaker.CopyOf(green, TreeLook.Comic)), Is.Not.SameAs(lines), "the green oak has lines of its own now");
        IsCopyOf(LowPolyTreeLookMaker.CopyOf(green, TreeLook.Comic), green, TreeLook.Comic);
        IsCopyOf(LowPolyTreeLookMaker.CopyOf(trees[1], TreeLook.Comic), trees[1], TreeLook.Comic);
    }

    private static Mesh LinesOf(GameObject copy) => copy.GetComponent<LowPolyTreeInk>().Lines.GetComponent<MeshFilter>().sharedMesh;

    /// <summary>A copy in another look is the same tree - shape, colliders, seasons, fruit - with the look's material and lines round it.</summary>
    private static void IsCopyOf(GameObject copy, GameObject tree, TreeLook look)
    {
        Assert.That(copy, Is.Not.Null, tree.name + " " + look);
        string name = tree.name + " " + look;
        Assert.That(copy.name, Is.EqualTo(name));
        Mesh shape = tree.GetComponent<MeshFilter>().sharedMesh;
        Assert.That(copy.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(shape), name + ": the tree's own mesh");
        Assert.That(copy.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeLookMaker.MaterialFile(look))), name);
        LowPolyTree info = copy.GetComponent<LowPolyTree>(), of = tree.GetComponent<LowPolyTree>();
        Assert.That((info.Species, info.Foliage, info.Seed, info.Detail, info.Triangles, info.WoodTriangles),
            Is.EqualTo((of.Species, of.Foliage, of.Seed, of.Detail, of.Triangles, of.WoodTriangles)), name);
        if (of.WoodCollider != null)
            Assert.That(info.WoodCollider.sharedMesh, Is.SameAs(of.WoodCollider.sharedMesh), name + ": the same collider");
        else
            Assert.That(info.PlantCollider.size, Is.EqualTo(of.PlantCollider.size), name + ": the same box");

        // The lines: a mesh of the same shape, its corners shared, in two parts - the wood and the leaves.
        LowPolyTreeInk ink = copy.GetComponent<LowPolyTreeInk>();
        Assert.That(ink.Look, Is.EqualTo(look));
        Assert.That(ink.Ink, Is.SameAs(AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeLookMaker.InkFile(look))));
        Assert.That(ink.Lines.gameObject.name, Is.EqualTo(LowPolyTreeInk.ChildName));
        Assert.That(ink.Lines.sharedMaterials, Is.EqualTo(new[] { ink.Ink, ink.Ink }), name + ": round the wood and round the leaves");
        Assert.That(ink.Lines.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off));
        Mesh lines = LinesOf(copy);
        Assert.That(AssetDatabase.Contains(lines), Is.True, name);
        Assert.That(lines.subMeshCount, Is.EqualTo(2));
        Assert.That(lines.vertexCount, Is.LessThan(shape.vertexCount), name + ": corners shared");
        Assert.That((lines.bounds.center - shape.bounds.center).magnitude + (lines.bounds.size - shape.bounds.size).magnitude, Is.LessThan(0.02f), name + ": the tree's shape");

        LowPolyTreeFruit fruit = tree.GetComponent<LowPolyTreeFruit>();
        if (fruit == null)
        {
            Assert.That(copy.GetComponent<LowPolyTreeFruit>(), Is.Null);
            return;
        }
        LowPolyTreeFruit own = copy.GetComponent<LowPolyTreeFruit>();
        Assert.That(own.Kind, Is.EqualTo(fruit.Kind));
        Assert.That(own.Points, Is.EqualTo(fruit.Points), name + ": the same spots");
        foreach (TreeFoliage foliage in LowPolyTreeCatalog.Foliages(of.Species))
            Assert.That(own.MeshOf(foliage), Is.SameAs(fruit.MeshOf(foliage)), $"{name}: the same tree in {foliage}");
        Assert.That(own.FruitMaterial, Is.SameAs(AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeLookMaker.FruitMaterialFile)), name + ": comic fruit");
        Assert.That(own.FruitInk, Is.SameAs(AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeLookMaker.FruitInkFile)));
        Transform child = copy.transform.Find(LowPolyTreeFruit.FruitChildName);
        Assert.That(child.GetComponent<MeshRenderer>().sharedMaterials, Is.EqualTo(new[] { own.FruitMaterial, own.FruitInk }), name);
        Assert.That(child.GetComponent<MeshFilter>().sharedMesh, Is.Not.Null, name + ": ripe fruit in the editor");
    }

    [Test]
    public void ATreeWithOneColliderOnItsDrawnMeshGetsTheExactColliders()
    {
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Requests = new List<LowPolyTreeGenerator.Request> { new LowPolyTreeGenerator.Request(TreeSpecies.Oak, TreeFoliage.Green, 1) },
        };
        LowPolyTreeGenerator.Generate(options);
        string prefabPath = Folder + "/Oak_01.prefab";

        // Made as an older version made it: one collider, on the whole drawn mesh (leaves and all).
        GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
        Transform leavesChild = contents.transform.Find(LowPolyTreeFactory.LeavesColliderName);
        if (leavesChild != null)
            Object.DestroyImmediate(leavesChild.gameObject);
        contents.GetComponent<MeshCollider>().sharedMesh = contents.GetComponent<MeshFilter>().sharedMesh;
        LowPolyTree old = contents.GetComponent<LowPolyTree>();
        old.Set(old.Species, old.Foliage, old.Seed, old.Detail, old.WoodTriangles, old.Triangles, null, null);
        PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
        PrefabUtility.UnloadPrefabContents(contents);

        // Its hits still tell wood from leaves, by the triangle: the trunk low down, and the top of the crown from above.
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
        created.Add(instance);
        Physics.SyncTransforms();
        var whole = instance.GetComponent<MeshCollider>();
        Mesh drawn = instance.GetComponent<MeshFilter>().sharedMesh;
        Assert.That(whole.Raycast(new Ray(new Vector3(0f, 0.4f, -20f), Vector3.forward), out RaycastHit trunk, 40f), Is.True);
        Assert.That(LowPolyTree.TryGetPart(trunk, out LowPolyTree hitTree, out TreePart part), Is.True);
        Assert.That(hitTree, Is.SameAs(instance.GetComponent<LowPolyTree>()));
        Assert.That(part, Is.EqualTo(TreePart.Wood), "the trunk");
        Vector3 top = drawn.bounds.center + Vector3.up * (drawn.bounds.extents.y + 5f);
        Assert.That(whole.Raycast(new Ray(top, Vector3.down), out RaycastHit crown, 100f), Is.True);
        Assert.That(LowPolyTree.TryGetPart(crown, out _, out part), Is.True);
        Assert.That(part, Is.EqualTo(TreePart.Leaves), "the top of the crown");

        // Generating again gives it the exact wood collider (and the leaves, foliage, none by default).
        LowPolyTreeGenerator.Generate(options);
        var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + LowPolyTreeGenerator.MaterialFile);
        GameObject updated = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        CheckPrefab(updated, material);
        Assert.That(updated.GetComponent<MeshCollider>().sharedMesh, Is.Not.SameAs(updated.GetComponent<MeshFilter>().sharedMesh),
            "no collider on the whole tree: the wood's alone");
    }

    private static long LocalId(Object asset)
    {
        Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string _, out long id), Is.True, asset + " is an asset");
        return id;
    }

    [Test]
    public void TheDetailSwitchesTheTreesInPlace()
    {
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = Folder,
            Detail = TreeDetail.Low,
            LeavesCollision = TreeLeavesCollision.All,
            Requests = new List<LowPolyTreeGenerator.Request> { new LowPolyTreeGenerator.Request(TreeSpecies.Oak, TreeFoliage.Green, 1) },
        };
        LowPolyTreeGenerator.Result result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Report, Does.Contain("Low detail"));
        string prefabPath = Folder + "/Oak_01.prefab";
        string prefabGuid = AssetDatabase.AssetPathToGUID(prefabPath);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        LowPolyTree low = prefab.GetComponent<LowPolyTree>();
        Assert.That(low.Detail, Is.EqualTo(TreeDetail.Low));
        int lowTriangles = low.Triangles, lowSeed = low.Seed;
        Bounds lowBounds = prefab.GetComponent<MeshFilter>().sharedMesh.bounds;
        Assert.That(prefab.GetComponent<MeshFilter>().sharedMesh.triangles.Length, Is.EqualTo(lowTriangles * 3));

        options.Detail = TreeDetail.High;
        result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Report, Does.Contain("High detail"));
        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        Assert.That(AssetDatabase.AssetPathToGUID(prefabPath), Is.EqualTo(prefabGuid), "the same prefab, updated in place");
        LowPolyTree high = prefab.GetComponent<LowPolyTree>();
        Mesh mesh = prefab.GetComponent<MeshFilter>().sharedMesh;
        Assert.That(high.Detail, Is.EqualTo(TreeDetail.High));
        Assert.That(high.Seed, Is.EqualTo(lowSeed), "the same tree");
        Assert.That(high.Triangles, Is.GreaterThan(lowTriangles * 2), "more, smaller facets");
        Assert.That(mesh.triangles.Length, Is.EqualTo(high.Triangles * 3));
        Assert.That(mesh.bounds.size.y, Is.EqualTo(lowBounds.size.y).Within(lowBounds.size.y * 0.1f), "about the same height");
        Assert.That(prefab.GetComponent<MeshCollider>().sharedMesh.triangles.Length, Is.EqualTo(high.WoodTriangles * 3), "the colliders follow");
        Assert.That(high.LeavesCollider.sharedMesh.triangles.Length, Is.EqualTo((high.Triangles - high.WoodTriangles) * 3));

        options.Detail = TreeDetail.Ultra;
        result = LowPolyTreeGenerator.Generate(options);
        Assert.That(result.Report, Does.Contain("Ultra detail"));
        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        LowPolyTree ultra = prefab.GetComponent<LowPolyTree>();
        mesh = prefab.GetComponent<MeshFilter>().sharedMesh;
        Assert.That(ultra.Detail, Is.EqualTo(TreeDetail.Ultra));
        Assert.That(ultra.Triangles, Is.GreaterThan(high.Triangles), "smaller facets still");
        Assert.That(mesh.triangles.Length, Is.EqualTo(ultra.Triangles * 3));
        Assert.That(mesh.bounds.size.y, Is.EqualTo(lowBounds.size.y).Within(lowBounds.size.y * 0.1f), "about the same height");
        Assert.That(prefab.GetComponent<MeshCollider>().sharedMesh.triangles.Length, Is.EqualTo(ultra.WoodTriangles * 3), "the colliders follow");
        Assert.That(ultra.LeavesCollider.sharedMesh.triangles.Length, Is.EqualTo((ultra.Triangles - ultra.WoodTriangles) * 3));
    }

    private static void CheckPrefab(GameObject prefab, Material material, TreeLeavesCollision collision = TreeLeavesCollision.SolidOnly)
    {
        var filter = prefab.GetComponent<MeshFilter>();
        var info = prefab.GetComponent<LowPolyTree>();
        var wood = prefab.GetComponent<MeshCollider>();
        Assert.That(filter.sharedMesh, Is.Not.Null, prefab.name);
        Assert.That(AssetDatabase.Contains(filter.sharedMesh), Is.True, "the mesh is an asset");
        Assert.That(info, Is.Not.Null);
        string meshPath = AssetDatabase.GetAssetPath(filter.sharedMesh);
        string subfolder = LowPolyTreeCatalog.Subfolder(info.Species);
        string folder = subfolder.Length > 0 ? Folder + "/" + subfolder : Folder;
        Assert.That(AssetDatabase.GetAssetPath(prefab), Is.EqualTo(folder + "/" + prefab.name + ".prefab"), prefab.name + ": in its group's folder");
        Assert.That(meshPath, Is.EqualTo(Folder + "/" + LowPolyTreeGenerator.MeshFolder + (subfolder.Length > 0 ? "/" + subfolder : "") + "/" + prefab.name + ".asset"),
            prefab.name + ": its mesh likewise");
        if (LowPolyTreeCatalog.IsSmallPlant(info.Species))
        {
            // A small plant: a trigger box round it, no solid collider and no collision meshes, whatever the leaves collision.
            Assert.That(wood, Is.Null, prefab.name + ": no solid collider");
            Assert.That(info.WoodCollider, Is.Null);
            Assert.That(info.LeavesCollider, Is.Null);
            Assert.That(prefab.transform.Find(LowPolyTreeFactory.LeavesColliderName), Is.Null, prefab.name + ": no leaves collider");
            var box = prefab.GetComponent<BoxCollider>();
            Assert.That(box, Is.Not.Null, prefab.name + ": a box to aim at");
            Assert.That(info.PlantCollider, Is.SameAs(box));
            Assert.That(box.isTrigger, Is.True, prefab.name + ": walked through");
            Assert.That(Array.Exists(AssetDatabase.LoadAllAssetRepresentationsAtPath(meshPath), o => o.name.EndsWith("Collider", StringComparison.Ordinal)),
                Is.False, prefab.name + ": no collision meshes");
            Assert.That(prefab.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(material));
            return;
        }
        Assert.That(info.PlantCollider, Is.Null, prefab.name + ": a tree has no trigger box");
        Assert.That(info.WoodCollider, Is.SameAs(wood), prefab.name + ": the wood's collider is on the tree");
        Assert.That(wood.sharedMesh, Is.Not.Null);
        Assert.That(AssetDatabase.GetAssetPath(wood.sharedMesh), Is.EqualTo(meshPath), prefab.name + ": the collision mesh is kept in the tree's mesh asset");
        Assert.That(wood.sharedMesh.triangles.Length, Is.EqualTo(info.WoodTriangles * 3), prefab.name + ": the wood's collider is the drawn wood");
        Assert.That(wood.convex, Is.False);
        Transform child = prefab.transform.Find(LowPolyTreeFactory.LeavesColliderName);
        if (LowPolyTreeCatalog.LeavesCollide(info.Species, collision) && info.Triangles > info.WoodTriangles)
        {
            Assert.That(child, Is.Not.Null, prefab.name + ": a leaves collider");
            var leaves = child.GetComponent<MeshCollider>();
            Assert.That(info.LeavesCollider, Is.SameAs(leaves));
            Assert.That(AssetDatabase.GetAssetPath(leaves.sharedMesh), Is.EqualTo(meshPath));
            Assert.That(leaves.sharedMesh.triangles.Length, Is.EqualTo((info.Triangles - info.WoodTriangles) * 3),
                prefab.name + ": the leaves' collider is the drawn leaves");
            Assert.That(leaves.convex, Is.False);
        }
        else
        {
            Assert.That(child, Is.Null, prefab.name + ": no leaves collider");
            Assert.That(info.LeavesCollider, Is.Null);
        }
        Assert.That(prefab.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(material));
    }

    // ------------------------------------------------------------------ exact reference

    private static Vector3 RandomDirection(TreeRandom rng)
    {
        float y = rng.Range(-0.3f, 1f);
        float r = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
        float a = rng.Range(0f, Mathf.PI * 2f);
        return new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
    }

    /// <summary>
    /// The nearest triangle of the mesh data, from <paramref name="first"/> up to <paramref name="end"/>, a ray meets
    /// (Möller-Trumbore, in double precision).
    /// </summary>
    private static bool FirstHit(LowPolyTreeMeshData data, Ray ray, int first, int end, out float distance, out int triangle)
    {
        double best = double.MaxValue;
        triangle = -1;
        double ox = ray.origin.x, oy = ray.origin.y, oz = ray.origin.z;
        double dx = ray.direction.x, dy = ray.direction.y, dz = ray.direction.z;
        for (int t = first; t < end; t++)
        {
            Vector3 a = data.Vertices[data.Triangles[t * 3]], b = data.Vertices[data.Triangles[t * 3 + 1]], c = data.Vertices[data.Triangles[t * 3 + 2]];
            double e1x = b.x - a.x, e1y = b.y - a.y, e1z = b.z - a.z;
            double e2x = c.x - a.x, e2y = c.y - a.y, e2z = c.z - a.z;
            double px = dy * e2z - dz * e2y, py = dz * e2x - dx * e2z, pz = dx * e2y - dy * e2x;
            double det = e1x * px + e1y * py + e1z * pz;
            if (Math.Abs(det) < 1e-12)
                continue;
            double inv = 1.0 / det;
            double sx = ox - a.x, sy = oy - a.y, sz = oz - a.z;
            double u = (sx * px + sy * py + sz * pz) * inv;
            if (u < 0 || u > 1)
                continue;
            double qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
            double v = (dx * qx + dy * qy + dz * qz) * inv;
            if (v < 0 || u + v > 1)
                continue;
            double d = (e2x * qx + e2y * qy + e2z * qz) * inv;
            if (d > 0 && d < best)
            {
                best = d;
                triangle = t;
            }
        }
        distance = (float)best;
        return triangle >= 0;
    }
}
#endif
