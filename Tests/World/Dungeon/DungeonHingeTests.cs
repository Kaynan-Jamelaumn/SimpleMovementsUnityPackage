#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests (Window > General > Test Runner) for the moving parts of models: lids, door leaves and handles are found by
    /// their names and turn round the right edge, wherever a model has its pivots.
    /// </summary>
    public class DungeonHingeTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void CleanUp()
        {
            foreach (GameObject o in made)
                if (o != null)
                    Object.DestroyImmediate(o);
            made.Clear();
        }

        private Transform Model(string name)
        {
            var g = new GameObject(name);
            made.Add(g);
            return g.transform;
        }

        /// <summary>A box below <paramref name="model"/>, whose own pivot is at <paramref name="pivot"/> instead of in its middle.</summary>
        private static Transform Box(Transform model, string name, Vector3 middle, Vector3 size, Vector3? pivot = null)
        {
            var part = new GameObject(name).transform;
            part.SetParent(model, false);
            part.localPosition = pivot ?? middle;
            Transform seen = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            seen.SetParent(part, false);
            seen.localPosition = middle - part.localPosition;
            seen.localScale = size;
            return part;
        }

        private static Vector3 MiddleOf(Transform part, Transform model)
        {
            Assert.IsTrue(DungeonModelParts.TryMeasure(part, model, out Bounds b));
            return b.center;
        }

        private static void Same(Vector3 expected, Vector3 found, string what) =>
            Assert.Less((expected - found).magnitude, 0.01f, $"{what}: {found} instead of {expected}");

        [TestCase("Lid", true)]
        [TestCase("chest_lid", true)]
        [TestCase("Chest_Lid_01", true)]
        [TestCase("ChestLid01", true)]
        [TestCase("Lid.001", true)]
        [TestCase("Slide", false)]
        [TestCase("Solid", false)]
        [TestCase("Lidless", false)]
        public void PartsAreFoundByAWordOfTheirName(string name, bool found) =>
            Assert.AreEqual(found, DungeonModelParts.HasWord(name, "Lid"));

        [Test]
        public void TheRightPartOfAModelIsFound()
        {
            Transform chest = Model("Lid Chest");
            Transform body = Box(chest, "Solid Base", Vector3.up * 0.25f, Vector3.one * 0.5f);
            Assert.IsNull(DungeonModelParts.Find(chest, "Lid"));
            Transform lid = Box(body, "Trunk_Lid", Vector3.up * 0.3f, new Vector3(1f, 0.1f, 1f));
            Assert.AreSame(lid, DungeonModelParts.Find(chest, "Lid"));
            Transform named = Box(chest, "Lid", Vector3.up * 0.6f, new Vector3(1f, 0.1f, 1f));
            Assert.AreSame(named, DungeonModelParts.Find(chest, "Lid"), "a child with just that name comes first");
        }

        // The pivot of the lid: at its back edge, in its middle, at the foot of the chest.
        [TestCase(0f, 0.5f, -0.3f)]
        [TestCase(0f, 0.55f, 0f)]
        [TestCase(0f, 0f, 0f)]
        [TestCase(0.4f, 0.6f, 0.3f)]
        public void ALidOpensRoundItsBackEdge(float x, float y, float z)
        {
            Transform chest = Model("Chest");
            chest.SetPositionAndRotation(new Vector3(3f, 1f, -2f), Quaternion.Euler(0f, 130f, 0f));
            Box(chest, "Base", new Vector3(0f, 0.25f, 0f), new Vector3(1f, 0.5f, 0.6f));
            Transform lid = Box(chest, "Lid", new Vector3(0f, 0.55f, 0f), new Vector3(1f, 0.1f, 0.6f), new Vector3(x, y, z));
            Vector3 shut = MiddleOf(lid, chest);
            DungeonHinge hinge = DungeonHinge.Lid(lid, chest);
            hinge.Turn(90f);
            // Stood up: what was in front of its back edge is above it now, and what was its top looks back.
            Same(new Vector3(0f, 0.5f + 0.3f, -0.3f - 0.05f), MiddleOf(lid, chest), "the open lid");
            hinge.Turn(0f);
            Same(shut, MiddleOf(lid, chest), "the shut lid");
        }

        [Test]
        public void APartThatRestsTurnedStaysThatWay()
        {
            // Many models come out of their programs with every part lying on its back.
            Transform chest = Model("Chest");
            Transform lid = Box(chest, "Lid", new Vector3(0f, 0.55f, 0f), new Vector3(1f, 0.1f, 0.6f), new Vector3(0f, 0.5f, -0.3f));
            Transform seen = lid.GetChild(0);
            lid.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Quaternion back = Quaternion.Inverse(lid.localRotation);
            seen.localPosition = back * seen.localPosition;
            seen.localRotation = back;
            Vector3 shut = MiddleOf(lid, chest);
            DungeonHinge hinge = DungeonHinge.Lid(lid, chest);
            hinge.Turn(0f);
            Same(shut, MiddleOf(lid, chest), "shut");
            hinge.Turn(90f);
            Assert.Greater(MiddleOf(lid, chest).y, shut.y + 0.2f, "it opens upwards");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BothLeavesOfAWideDoorSwingOutOfTheWay(bool pivotsInTheMiddle)
        {
            Transform door = Model("Door");
            door.rotation = Quaternion.Euler(0f, 90f, 0f);
            Transform a = Box(door, "Leaf A", new Vector3(-0.8f, 1.2f, 0f), new Vector3(1.6f, 2.4f, 0.1f), pivotsInTheMiddle ? (Vector3?)null : new Vector3(-1.6f, 0f, 0f));
            Transform b = Box(door, "Leaf B", new Vector3(0.8f, 1.2f, 0f), new Vector3(1.6f, 2.4f, 0.1f), pivotsInTheMiddle ? (Vector3?)null : new Vector3(1.6f, 0f, 0f));
            var leaves = new DungeonDoorLeaves(door);
            Assert.AreEqual(2, leaves.Count);
            foreach (float way in new[] { 1f, -1f })
            {
                leaves.Set(90f * way);
                Same(new Vector3(-1.6f, 1.2f, 0.8f * way), MiddleOf(a, door), "the left leaf");
                Same(new Vector3(1.6f, 1.2f, 0.8f * way), MiddleOf(b, door), "the right leaf");
            }
            leaves.Set(0f);
            Same(new Vector3(-0.8f, 1.2f, 0f), MiddleOf(a, door), "the left leaf, shut again");
        }

        [Test]
        public void TheChosenPartsSwingAndNothingElse()
        {
            Transform door = Model("Door");
            Transform frame = Box(door, "Frame", new Vector3(0f, 2.5f, 0f), new Vector3(2f, 0.2f, 0.3f));
            Transform panel = Box(door, "Panel_03", new Vector3(0f, 1.2f, 0f), new Vector3(1.6f, 2.4f, 0.1f));
            Assert.AreEqual(0, DungeonDoorLeaves.Find(door).Count, "no part of it is called a leaf");
            var leaves = new DungeonDoorLeaves(door, new[] { panel });
            leaves.Set(90f);
            Same(new Vector3(0f, 2.5f, 0f), MiddleOf(frame, door), "the frame");
            Same(new Vector3(-0.8f, 1.2f, 0.8f), MiddleOf(panel, door), "the panel");
        }

        [Test]
        public void AHandleGoesUpWhateverWayItRests()
        {
            Transform lever = Model("Lever");
            lever.rotation = Quaternion.Euler(0f, 200f, 0f);
            Transform handle = Box(lever, "Handle", new Vector3(0f, -0.1f, 0.2f), new Vector3(0.05f, 0.05f, 0.4f), Vector3.zero);
            handle.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Transform seen = handle.GetChild(0);
            Quaternion back = Quaternion.Inverse(handle.localRotation);
            seen.localPosition = back * seen.localPosition;
            seen.localRotation = back;
            float rests = MiddleOf(handle, lever).y;
            handle.localRotation = DungeonLever.Pulled(handle, lever, 0f);
            Assert.Greater(MiddleOf(handle, lever).y, rests + 0.1f);
        }
    }
}
#endif
