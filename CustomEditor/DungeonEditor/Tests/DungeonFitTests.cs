#if UNITY_INCLUDE_TESTS
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests (Window > General > Test Runner) for prefabs that are fitted to their place (<see cref="DungeonFit"/>):
    /// what hangs from the ceiling, what reaches up to it and what fills a passage from wall to wall - as the prefabs do that are
    /// made from the built-in models - goes wherever the built-in models go.
    /// </summary>
    public class DungeonFitTests
    {
        private readonly List<Object> made = new List<Object>();

        [TearDown]
        public void CleanUp()
        {
            foreach (Object o in made)
                if (o != null)
                    Object.DestroyImmediate(o);
            made.Clear();
        }

        private T Mine<T>(T o) where T : Object
        {
            made.Add(o);
            return o;
        }

        /// <summary>One mesh: a box of 1 m that begins <paramref name="foot"/> meters above the floor, on a rope up to <paramref name="top"/>.</summary>
        private GameObject OnARope(float foot, float top)
        {
            var mesh = new PropMesh();
            mesh.Box(new Vector3(0f, foot + 0.5f, 0f), Vector3.one);
            mesh.Box(new Vector3(0f, (foot + 1f + top) * 0.5f, 0f), new Vector3(0.05f, top - foot - 1f, 0.05f));
            var go = Mine(new GameObject("On A Rope"));
            go.AddComponent<MeshFilter>().sharedMesh = Mine(mesh.ToMesh("On A Rope"));
            go.AddComponent<MeshRenderer>();
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, foot + 0.5f, 0f);
            box.size = Vector3.one;
            var fit = go.AddComponent<DungeonFit>();
            fit.mode = DungeonFit.FitMode.Hang;
            fit.height = top;
            fit.stretchFrom = foot + 1.1f;
            fit.stretchTo = top - 0.1f;
            fit.bodyHeight = foot;
            return go;
        }

        private static (float low, float high) Reach(GameObject go)
        {
            Vector3[] v = go.GetComponent<MeshFilter>().sharedMesh.vertices;
            return (v.Min(p => p.y), v.Max(p => p.y));
        }

        /// <summary>How high the box on the rope is (it must keep its shape).</summary>
        private static float Body(GameObject go) => go.GetComponent<MeshFilter>().sharedMesh.vertices.Where(p => Mathf.Abs(p.x) > 0.4f).Max(p => p.y) - Reach(go).low;

        [Test]
        public void WhatHangsOnARopeHangsFromAnyCeiling()
        {
            GameObject go = OnARope(1f, 4f);
            var fit = go.GetComponent<DungeonFit>();
            Mesh own = go.GetComponent<MeshFilter>().sharedMesh;
            foreach (float ceiling in new[] { 7f, 3f, 12.5f, 4f })
            {
                fit.Fit(ceiling);
                (float low, float high) = Reach(go);
                Assert.AreEqual(ceiling, high, 0.01f, $"its hook under a ceiling of {ceiling} m");
                Assert.AreEqual(1f, low, 0.01f, $"its foot under a ceiling of {ceiling} m");
                Assert.AreEqual(1f, Body(go), 0.01f, "it keeps its shape");
                Assert.AreEqual(1.5f, go.GetComponent<BoxCollider>().center.y, 0.01f, "its collider stays with it");
            }
            Assert.AreSame(own, go.GetComponent<MeshFilter>().sharedMesh, "made for this ceiling, it is itself again");
        }

        [Test]
        public void AHighCeilingLiftsWhatMayNotHangFarDown()
        {
            GameObject go = OnARope(2f, 4f);
            var fit = go.GetComponent<DungeonFit>();
            fit.longest = 3f;
            fit.Fit(10f);
            (float low, float high) = Reach(go);
            Assert.AreEqual(10f, high, 0.01f);
            Assert.AreEqual(7f, low, 0.01f, "3 m below the ceiling");
            Assert.AreEqual(1f, Body(go), 0.01f, "it keeps its shape");
            Assert.AreEqual(7.5f, go.GetComponent<BoxCollider>().center.y, 0.01f, "its collider goes with it");
            fit.Fit(4f);
            Assert.AreEqual(2f, Reach(go).low, 0.01f, "under a low ceiling it hangs as it was made");
        }

        private static CompiledProfile Compile(DungeonType type, params PropEntry[] entries)
        {
            var profile = ScriptableObject.CreateInstance<DungeonProfile>();
            var table = ScriptableObject.CreateInstance<DungeonPropTable>();
            DungeonTypes.Apply(profile, type);
            table.entries.AddRange(entries);
            profile.population.props = table;
            CompiledProfile p = CompiledProfile.Compile(profile);
            Object.DestroyImmediate(profile);
            Object.DestroyImmediate(table);
            return p;
        }

        /// <summary>A plain block as a prefab, fitted to its place in one way or another.</summary>
        private GameObject Block(string name, Vector3 size, DungeonFit.FitMode? mode)
        {
            var go = Mine(new GameObject(name));
            Transform block = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            block.SetParent(go.transform, false);
            block.localScale = size;
            block.localPosition = Vector3.up * size.y * 0.5f;
            if (mode == null)
                return go;
            var fit = go.AddComponent<DungeonFit>();
            fit.mode = mode.Value;
            fit.width = size.x;
            fit.height = size.y;
            return go;
        }

        [Test]
        public void ThePlannerKnowsWhatIsFittedToItsPlace()
        {
            PropEntry Of(string name, DungeonFit.FitMode? mode) => new PropEntry { name = name, prefab = Block(name, new Vector3(1f, 5f, 1f), mode), placeholder = DungeonPrimitive.Barrel };
            CompiledProfile p = Compile(DungeonType.Classic, Of("Plain", null), Of("Column", DungeonFit.FitMode.Stretch), Of("Lamp", DungeonFit.FitMode.Hang), Of("Portcullis", DungeonFit.FitMode.Fill),
                new PropEntry { name = "Built-In Column", placeholder = DungeonPrimitive.Pillar }, new PropEntry { name = "Built-In Timbers", placeholder = DungeonPrimitive.MineSupport }, new PropEntry { name = "Built-In Barrel", placeholder = DungeonPrimitive.Barrel });
            void Is(string name, bool ceiling, bool spans)
            {
                PropInfo e = p.Props.First(x => x.Name == name);
                Assert.AreEqual(ceiling, e.FollowsCeiling, name + " follows the ceiling");
                Assert.AreEqual(spans, e.Spans, name + " reaches from wall to wall");
            }
            Is("Plain", false, false);
            Is("Column", true, false);
            Is("Lamp", true, false);
            Is("Portcullis", false, true);
            Is("Built-In Column", true, false);
            Is("Built-In Timbers", false, true);
            Is("Built-In Barrel", false, false);
        }

        /// <summary>The timbers of a mine as a prefab: they stand where the built-in ones do and are as wide as their tunnel.</summary>
        [Test]
        public void APrefabThatFillsItsPassageIsAsWideAsThePassage()
        {
            GameObject timbers = Block("Timbers", new Vector3(3f, 2.7f, 0.4f), DungeonFit.FitMode.Fill);
            PropInfo own = DungeonThemeProps.All().First(x => x.Placeholder == DungeonPrimitive.MineSupport);
            var entry = new PropEntry { name = own.Name, prefab = timbers, placeholder = DungeonPrimitive.MineSupport, placement = own.Placement, chance = 1f, spacing = 4f, pattern = own.Pattern };
            CompiledProfile p = Compile(DungeonType.DeepCaves, entry);
            var widths = new HashSet<int>();
            int built = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                DungeonLayout layout = DungeonPipeline.CreateDefault().Generate(new DungeonRequest { seed = seed * 811, size = SizeClass.Medium, floorCount = 1 }, p);
                var builder = new DungeonBuilder(p, layout, DungeonMeshing.BuildAll(layout, p), new DungeonObjectPool());
                GameObject parent = Mine(new GameObject("Timbers Test"));
                builder.BeginReplica(parent.transform, layout.Floors.Count, "Timbers", new DungeonBuilder.Settings { Immediate = true });
                IEnumerator run = builder.BuildReplicaFloor(0);
                while (run.MoveNext()) { }
                foreach (DungeonFit fit in parent.GetComponentsInChildren<DungeonFit>(true).Where(f => f.mode == DungeonFit.FitMode.Fill && f.width == 3f))
                {
                    float width = 3f * fit.transform.localScale.x, cells = width / layout.CellSize;
                    Assert.AreEqual(Mathf.Round(cells), cells, 0.01f, "it ends at the walls of its tunnel");
                    Assert.Greater(width, layout.CellSize * 1.5f, "it stands across the tunnel, not along it");
                    widths.Add(Mathf.RoundToInt(cells));
                    built++;
                }
                builder.Teardown();
            }
            Assert.Greater(built, 5, "timbers in the tunnels");
            Assert.Greater(widths.Count, 1, "tunnels are not all of one width");
        }
    }
}
#endif
