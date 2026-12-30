#if UNITY_INCLUDE_TESTS
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests (Window > General > Test Runner) for the built-in doors: every kind of dungeon has its own, they fill their
    /// doorways, both leaves swing out of the way, and they look the same for every player.
    /// </summary>
    public class DungeonDoorTests
    {
        private readonly List<GameObject> made = new List<GameObject>();
        private readonly List<DungeonPrimitives> makers = new List<DungeonPrimitives>();

        [TearDown]
        public void CleanUp()
        {
            foreach (GameObject o in made)
                if (o != null)
                    Object.DestroyImmediate(o);
            made.Clear();
            foreach (DungeonPrimitives p in makers)
                p.Dispose();
            makers.Clear();
        }

        private static DungeonType[] Kinds => (DungeonType[])System.Enum.GetValues(typeof(DungeonType));

        private static readonly (float width, float height, bool twoLeaves)[] Doorways = { (1.26f, 3f, false), (1.5f, 2.4f, false), (2.56f, 3f, true), (3f, 4.2f, true) };

        private static PropDesign Design(PropPalette colors, DungeonType type, (float width, float height, bool twoLeaves) doorway, int version) =>
            doorway.twoLeaves
                ? PropModels.DoubleDoor(colors, type, doorway.width, doorway.height, version)
                : PropModels.Door(colors, type, doorway.width, doorway.height, version);

        /// <summary>Where a point of a part is in the whole door.</summary>
        private static Vector3 InTheDoor(PropPart part, Vector3 point)
        {
            for (PropPart p = part; p != null; p = p.On)
                point = p.Position + Quaternion.Euler(p.Euler) * point;
            return point;
        }

        [Test]
        public void EveryKindOfDungeonHasDoorsThatFillTheirDoorways()
        {
            foreach (DungeonType type in Kinds)
            {
                PropPalette colors = PropPalette.Of(type);
                foreach ((float width, float height, bool twoLeaves) doorway in Doorways)
                    for (int version = 0; version < PropModels.DoorVersions; version++)
                    {
                        PropDesign d = Design(colors, type, doorway, version);
                        string label = $"{type}, version {version}, {doorway.width} x {doorway.height} m";
                        List<PropPart> leaves = d.Parts.FindAll(p => p.Name.StartsWith("Leaf"));
                        Assert.AreEqual(doorway.twoLeaves ? 2 : 1, leaves.Count, label + ": leaves");
                        Assert.IsTrue(d.Mesh.IsEmpty, label + ": all of it swings, nothing stays in the doorway");

                        var low = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                        Vector3 high = -low;
                        foreach (PropPart part in d.Parts)
                            foreach (Vector3 point in part.Mesh.Points)
                            {
                                Vector3 at = InTheDoor(part, point);
                                low = Vector3.Min(low, at);
                                high = Vector3.Max(high, at);
                            }
                        // (Vines, coral and hinges may reach a little over the edges: into the posts and the floor.)
                        float side = doorway.width * 0.5f;
                        Assert.GreaterOrEqual(low.x, -side - 0.08f, label + ": sticks out to the left");
                        Assert.LessOrEqual(high.x, side + 0.08f, label + ": sticks out to the right");
                        Assert.LessOrEqual(low.x, -side + 0.06f, label + ": a gap at the left");
                        Assert.GreaterOrEqual(high.x, side - 0.06f, label + ": a gap at the right");
                        Assert.GreaterOrEqual(low.y, -0.08f, label + ": goes deep into the floor");
                        Assert.LessOrEqual(high.y, doorway.height + 0.03f, label + ": goes into the lintel");
                        Assert.LessOrEqual(low.y, 0.08f, label + ": a gap at the floor");
                        Assert.GreaterOrEqual(high.y, doorway.height - 0.12f, label + ": a gap under the lintel");
                        Assert.Less(high.z - low.z, 0.6f, label + ": thicker than a doorway is deep");

                        foreach (PropPart leaf in leaves)
                        {
                            Assert.AreEqual(1, leaf.Solid.Count, label + ": one box to walk against");
                            Assert.AreEqual(side, Mathf.Abs(leaf.Position.x), 0.001f, label + ": the hinges are at the edge of the doorway");
                            // From its hinges to the middle of the doorway (or to its other edge).
                            Vector3 end = InTheDoor(leaf, new Vector3(leaf.Solid[0].max.x, 0f, 0f));
                            Assert.AreEqual(doorway.twoLeaves ? 0f : side, end.x, 0.01f, label + ": the free edge");
                        }
                    }
            }
        }

        [Test]
        public void TheSameVersionIsTheSameDoorForEveryPlayer()
        {
            foreach (DungeonType type in Kinds)
            {
                PropPalette colors = PropPalette.Of(type), again = PropPalette.Of(type);
                var seen = new List<PropMesh>();
                for (int version = 0; version < PropModels.DoorVersions; version++)
                {
                    PropDesign a = Design(colors, type, Doorways[2], version), b = Design(again, type, Doorways[2], version);
                    for (int i = 0; i < a.Parts.Count; i++)
                        Assert.IsTrue(Alike(a.Parts[i].Mesh, b.Parts[i].Mesh), $"{type}, version {version}: another door the second time");
                    PropMesh leaf = a.Parts[0].Mesh;
                    Assert.IsFalse(seen.Any(other => Alike(other, leaf)), $"{type}: version {version} is not a version of its own");
                    seen.Add(leaf);
                }
            }
        }

        private static bool Alike(PropMesh a, PropMesh b) => a.Points.SequenceEqual(b.Points) && a.UVs.SequenceEqual(b.UVs);

        [TestCase(1)]
        [TestCase(-1)]
        public void BothLeavesSwingToTheSameSide(int towards)
        {
            foreach (DungeonType type in Kinds)
            {
                DungeonPrimitives maker = Maker(type);
                foreach ((float width, float height, bool twoLeaves) doorway in Doorways)
                {
                    GameObject door = maker.Door("Door", doorway.width, doorway.height, 0, doorway.twoLeaves);
                    made.Add(door);
                    door.AddComponent<DungeonDoor>().StartOpen(towards);
                    foreach (Transform leaf in door.transform)
                    {
                        BoxCollider box = leaf.GetComponentInChildren<BoxCollider>();
                        Vector3 middle = door.transform.InverseTransformPoint(leaf.TransformPoint(box.center));
                        string label = $"{type}, {leaf.name}, {doorway.width} m";
                        float half = doorway.width * (doorway.twoLeaves ? 0.25f : 0.5f);
                        Assert.AreEqual(half * towards, middle.z, half * 0.15f, label + ": stands beside the way");
                        Assert.AreEqual(doorway.width * 0.5f, Mathf.Abs(middle.x), half * 0.25f, label + ": stands at the edge of the doorway");
                    }
                }
            }
        }

        private DungeonPrimitives Maker(DungeonType type)
        {
            var maker = new DungeonPrimitives(null, type);
            makers.Add(maker);
            return maker;
        }

        [Test]
        public void ADoorMadeToFillItsOpeningDoesSoInAnyDungeon()
        {
            var door = new GameObject("Door");
            made.Add(door);
            Transform leaf = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            leaf.name = "Leaf";
            leaf.SetParent(door.transform, false);
            leaf.localPosition = Vector3.up * 1.5f;
            leaf.localScale = new Vector3(1.5f, 3f, 0.1f);
            var fit = door.AddComponent<DungeonFit>();
            fit.mode = DungeonFit.FitMode.Fill;
            fit.width = 1.5f;
            fit.height = 3f;
            // (Again and again: copies that were used before are fitted to their next doorway.)
            foreach (Vector2 opening in new[] { new Vector2(2.56f, 4.1f), new Vector2(1.1f, 2.2f), new Vector2(1.5f, 3f) })
            {
                fit.Fill(opening.x, opening.y);
                Assert.IsTrue(DungeonModelParts.TryMeasure(door.transform, null, out Bounds b));
                Assert.AreEqual(opening.x, b.size.x, 0.001f);
                Assert.AreEqual(opening.y, b.size.y, 0.001f);
                Assert.AreEqual(0f, b.min.y, 0.001f);
                Assert.AreEqual(0.1f, b.size.z, 0.001f, "it is as thick as it was made");
            }
        }

        [TestCase(DungeonType.Cathedral)]
        [TestCase(DungeonType.Prison)]
        public void TheDoorsOfADungeonHangInItsDoorways(DungeonType type)
        {
            var profile = ScriptableObject.CreateInstance<DungeonProfile>();
            DungeonTypes.Apply(profile, type);
            profile.build.doorChance = 1f;
            var hung = new List<int>();
            foreach (bool on in new[] { false, true })
            {
                profile.build.builtInDoors = on;
                CompiledProfile p = CompiledProfile.Compile(profile);
                DungeonLayout layout = DungeonPipeline.CreateDefault().Generate(new DungeonRequest { seed = 4711, size = SizeClass.Small, floorCount = 1 }, p);
                var builder = new DungeonBuilder(p, layout, DungeonMeshing.BuildAll(layout, p), new DungeonObjectPool());
                var parent = new GameObject("Doors Test");
                made.Add(parent);
                builder.BeginReplica(parent.transform, layout.Floors.Count, "Doors", new DungeonBuilder.Settings { Immediate = true });
                IEnumerator run = builder.BuildReplicaFloor(0);
                while (run.MoveNext()) { }
                DungeonDoor[] doors = parent.GetComponentsInChildren<DungeonDoor>(true);
                hung.Add(doors.Length);
                TileGrid g = layout.Floors[0].Grid;
                foreach (DungeonDoor door in doors)
                {
                    Vector3 at = door.transform.localPosition / layout.CellSize;
                    // (The middle of a wide doorway is the edge between its two cells.)
                    int cell = g.Index(Mathf.FloorToInt(at.x + 0.01f), Mathf.FloorToInt(at.z + 0.01f));
                    Assert.AreEqual(CellType.Door, g.Type[cell], $"{type}: a door where there is no doorway");
                    Assert.AreEqual(g.DoorTwin(cell) >= 0 ? 2 : 1, door.transform.childCount, $"{type}: leaves of a doorway");
                }
                builder.Teardown();
            }
            Object.DestroyImmediate(profile);
            Assert.AreEqual(0, hung[0], "doorways stay open when the built-in doors are switched off");
            Assert.Greater(hung[1], 2, "with them, there are doors");
        }
    }
}
#endif
