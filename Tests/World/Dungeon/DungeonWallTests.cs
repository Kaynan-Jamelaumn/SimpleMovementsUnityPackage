#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests (Window > General > Test Runner) for the built-in architecture on the walls: every kind of dungeon has its
    /// own, every piece keeps to its place, doorways stay open, a theme's own pieces come first, and it looks the same for every
    /// player.
    /// </summary>
    public class DungeonWallTests
    {
        private const float Cell = 1.5f, Door = 3f;

        private readonly List<Object> made = new List<Object>();

        [TearDown]
        public void CleanUp()
        {
            foreach (Object o in made)
                if (o != null)
                    Object.DestroyImmediate(o);
            made.Clear();
        }

        private static DungeonType[] Kinds => (DungeonType[])System.Enum.GetValues(typeof(DungeonType));

        private static WallSet Set(DungeonType type, float cell = Cell, float door = Door) => PropModels.Walls(PropPalette.Of(type), type, cell, door);

        private static string Label(DungeonType type, WallPiece w) => $"{type}, {w.Name} {w.Design.Variant + 1} ({w.Height} m)";

        /// <summary>Points all over the faces of a model.</summary>
        private static IEnumerable<Vector3> Faces(PropMesh model)
        {
            foreach (PaintFinish finish in model.UsedFinishes())
            {
                IReadOnlyList<int> t = model.Triangles(finish);
                for (int i = 0; i < t.Count; i += 3)
                {
                    Vector3 a = model.Points[t[i]], b = model.Points[t[i + 1]], c = model.Points[t[i + 2]];
                    int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max((b - a).magnitude, (c - a).magnitude, (c - b).magnitude) / 0.1f), 1, 60);
                    for (int u = 0; u <= steps; u++)
                        for (int v = 0; v <= steps - u; v++)
                            yield return a + (b - a) * ((float)u / steps) + (c - a) * ((float)v / steps);
                }
            }
        }

        [Test]
        public void EveryKindOfDungeonHasArchitectureOfItsOwn()
        {
            var seen = new Dictionary<string, DungeonType>();
            foreach (DungeonType type in Kinds)
            {
                WallSet set = Set(type);
                foreach (WallPart part in new[] { WallPart.Foot, WallPart.Band, WallPart.Top, WallPart.HalfColumn, WallPart.Corner, WallPart.Pillar, WallPart.DoorFrame, WallPart.WideDoorFrame })
                    Assert.IsTrue(set.Pieces.Exists(w => w.Part == part), $"{type} has nothing for {part}");
                List<string> features = set.Pieces.Where(w => w.Part == WallPart.Feature).Select(w => w.Name).Distinct().ToList();
                Assert.GreaterOrEqual(features.Count, 3, $"{type} has only {string.Join(", ", features)} on its walls");

                string all = string.Join(", ", set.Pieces.Select(w => w.Name).Distinct());
                Assert.IsFalse(seen.ContainsKey(all), $"{type} has the same pieces as {(seen.TryGetValue(all, out DungeonType other) ? other.ToString() : "")}");
                seen[all] = type;
                foreach (WallPiece w in set.Pieces)
                    Assert.IsFalse(w.Design.Mesh.IsEmpty, Label(type, w) + ": there is nothing to see");
            }
        }

        [Test]
        public void EveryPieceKeepsToItsPlace()
        {
            foreach (DungeonType type in Kinds)
                foreach (WallPiece w in Set(type).Pieces)
                {
                    Bounds b = w.Design.Mesh.Bounds;
                    string label = Label(type, w);
                    switch (w.Part)
                    {
                        case WallPart.Foot:
                        case WallPart.Band:
                        case WallPart.Top:
                            Assert.AreEqual(-Cell * 0.5f, b.min.x, 0.06f, label + ": it has to reach the next one on the right");
                            Assert.AreEqual(Cell * 0.5f, b.max.x, 0.06f, label + ": it has to reach the next one on the left");
                            Assert.GreaterOrEqual(b.min.z, -0.05f, label + " is in the wall");
                            Assert.LessOrEqual(b.max.z, w.Part == WallPart.Top ? 0.3f : 0.16f, label + " is in the way");
                            if (w.Part == WallPart.Foot)
                                Assert.AreEqual(0f, b.min.y, 0.06f, label + " does not stand on the floor");
                            if (w.Part == WallPart.Top)
                                Assert.LessOrEqual(b.max.y, 0.02f, label + " is in the ceiling");
                            break;
                        case WallPart.HalfColumn:
                            // (Its head may be as wide as it likes: nobody walks up there.)
                            foreach (Vector3 p in w.Design.Mesh.Points)
                                if (p.y < 2.2f)
                                {
                                    Assert.LessOrEqual(Mathf.Abs(p.x), 0.5f, label + " is wider than what the furniture leaves free");
                                    Assert.LessOrEqual(p.z, 0.45f, label + " is in the way");
                                }
                            break;
                        case WallPart.Pillar:
                            Assert.LessOrEqual(Mathf.Max(b.max.x, -b.min.x, b.max.z, -b.min.z), Cell * 0.5f + 0.05f, label + " is wider than its cell");
                            break;
                        case WallPart.Beam:
                            Assert.AreEqual(1f, b.size.x, 0.02f, label + " is not one meter long");
                            Assert.LessOrEqual(b.max.y, 0.02f, label + " is in the ceiling");
                            break;
                        case WallPart.Feature when w.Spot == WallSpot.Bays:
                            Assert.GreaterOrEqual(w.Bottom + b.min.y, 3.2f, label + " is behind the furniture");
                            Assert.LessOrEqual(b.max.z, 0.6f, label + " is in the way");
                            break;
                        case WallPart.Feature when w.Spot == WallSpot.OverDoors:
                            Assert.GreaterOrEqual(w.Bottom + b.min.y, Door + 0.35f, label + " hangs into the doorway");
                            break;
                        case WallPart.Feature when w.Spot == WallSpot.Anywhere:
                            Assert.LessOrEqual(b.max.z, 0.15f, label + " is in the way: it can be right behind a cupboard");
                            Assert.GreaterOrEqual(w.Bottom + b.min.y, -0.1f, label + " is in the floor");
                            break;
                    }
                    if (w.Part != WallPart.Feature && w.Height > 0f)
                    {
                        Assert.Greater(w.StretchTo, w.StretchFrom, label + ": nothing of it can be stretched");
                        Assert.LessOrEqual(w.StretchTo, w.Height, label);
                    }
                }
        }

        [Test]
        public void DoorFramesLeaveTheirDoorwayFree()
        {
            foreach (DungeonType type in Kinds)
                foreach ((float cell, float door) size in new[] { (1.5f, 3f), (1.5f, 4f), (2f, 2.6f) })
                    foreach (WallPiece w in Set(type, size.cell, size.door).Pieces)
                    {
                        if (w.Part != WallPart.DoorFrame && w.Part != WallPart.WideDoorFrame)
                            continue;
                        // (The posts stand 12 and 22 cm into it; the foot of a shaft may stick out by a finger.)
                        float half = w.Part == WallPart.WideDoorFrame ? size.cell - 0.26f : size.cell * 0.5f - 0.16f;
                        foreach (Vector3 p in Faces(w.Design.Mesh))
                            if (Mathf.Abs(p.x) < half && p.y > 0.03f && p.y < size.door - 0.03f)
                                Assert.Fail($"{Label(type, w)} for doors of {size.door} m and cells of {size.cell} m is in its own doorway, at {p}");
                    }
        }

        [Test]
        public void ItLooksTheSameForEveryPlayer()
        {
            foreach (DungeonType type in Kinds)
            {
                WallSet a = Set(type), b = Set(type);
                Assert.AreEqual(a.Pieces.Count, b.Pieces.Count, type.ToString());
                for (int i = 0; i < a.Pieces.Count; i++)
                {
                    IReadOnlyList<Vector3> p = a.Pieces[i].Design.Mesh.Points, q = b.Pieces[i].Design.Mesh.Points;
                    Assert.AreEqual(p.Count, q.Count, Label(type, a.Pieces[i]));
                    for (int k = 0; k < p.Count; k++)
                        Assert.AreEqual(p[k], q[k], Label(type, a.Pieces[i]));
                }
            }
        }

        private DungeonProfile Dungeon(DungeonType type, BuiltInWalls walls, DungeonTheme theme = null)
        {
            var profile = ScriptableObject.CreateInstance<DungeonProfile>();
            made.Add(profile);
            DungeonTypes.Apply(profile, type);
            profile.build.architecture = true;
            profile.build.builtInWalls = walls;
            profile.theme = theme;
            return profile;
        }

        /// <summary>Something to hang on a wall, as one makes it by hand.</summary>
        private GameObject Relief()
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            made.Add(cube);
            return cube;
        }

        [Test]
        public void ItIsThereWhereTheThemeHasNoPieces()
        {
            var bare = ScriptableObject.CreateInstance<DungeonTheme>();
            var own = ScriptableObject.CreateInstance<DungeonTheme>();
            made.Add(bare);
            made.Add(own);
            own.wallFeatures.Add(new DungeonTheme.WallFeature { prefab = Relief(), spot = WallSpot.Bays });

            Assert.IsTrue(CompiledProfile.Compile(Dungeon(DungeonType.Crypt, BuiltInWalls.WhenTheThemeHasNone)).Walls.IsUsed, "without a theme it is all built in");
            WallKitInfo all = CompiledProfile.Compile(Dungeon(DungeonType.Crypt, BuiltInWalls.WhenTheThemeHasNone, bare)).Walls;
            Assert.IsNotNull(all.Base, "a theme that says nothing about the walls leaves it to the built-in pieces");
            Assert.IsNotNull(all.Pilaster);
            Assert.IsFalse(CompiledProfile.Compile(Dungeon(DungeonType.Crypt, BuiltInWalls.Never, bare)).Walls.IsUsed, "never is never");

            WallKitInfo mine = CompiledProfile.Compile(Dungeon(DungeonType.Crypt, BuiltInWalls.WhenTheThemeHasNone, own)).Walls;
            Assert.AreEqual(1, mine.Features.Count, "the theme's own relief");
            Assert.IsNull(mine.Base, "and nothing beside it");

            WallKitInfo both = CompiledProfile.Compile(Dungeon(DungeonType.Crypt, BuiltInWalls.InEveryGap, own)).Walls;
            Assert.IsNotNull(both.Base, "in every gap: also beside the theme's own");
            Assert.AreEqual(1, both.Features.Count(f => f.Spot == WallSpot.Bays), "the theme's relief has the bays to itself");
            Assert.IsTrue(both.Features.Exists(f => f.Spot == WallSpot.Anywhere), "cracks are still there");
        }

        [Test]
        public void TheRoomsStayAsTheyWere()
        {
            foreach (DungeonType type in new[] { DungeonType.Cathedral, DungeonType.Prison, DungeonType.Classic })
            {
                var request = new DungeonRequest { seed = 4711, size = SizeClass.Medium };
                DungeonLayout with = DungeonPipeline.CreateDefault().Generate(request, CompiledProfile.Compile(Dungeon(type, BuiltInWalls.InEveryGap)));
                DungeonLayout without = DungeonPipeline.CreateDefault().Generate(request, CompiledProfile.Compile(Dungeon(type, BuiltInWalls.Never)));
                Assert.AreEqual(without.Floors.Count, with.Floors.Count, type.ToString());
                for (int f = 0; f < with.Floors.Count; f++)
                {
                    TileGrid a = with.Floors[f].Grid, b = without.Floors[f].Grid;
                    Assert.AreEqual(b.Count, a.Count, type.ToString());
                    for (int i = 0; i < a.Count; i++)
                        if (a.Type[i] != b.Type[i] || a.FloorHeight[i] != b.FloorHeight[i] || a.CeilingHeight[i] != b.CeilingHeight[i])
                            Assert.Fail($"{type}, floor {f}: cell {i} is another one with the architecture on the walls");
                }
            }
        }

        [Test]
        public void TheWallsOfEveryKindAreDressed()
        {
            foreach (DungeonType type in Kinds)
            {
                CompiledProfile profile = CompiledProfile.Compile(Dungeon(type, BuiltInWalls.WhenTheThemeHasNone));
                DungeonLayout layout = DungeonPipeline.CreateDefault().Generate(new DungeonRequest { seed = 1234 + (int)type, size = SizeClass.Medium }, profile);
                int points = 0;
                List<FloorMeshData> floors = DungeonMeshing.BuildAll(layout, profile);
                for (int f = 0; f < floors.Count; f++)
                {
                    TileGrid g = layout.Floors[f].Grid;
                    float wide = g.Width * layout.CellSize + 0.5f, deep = g.Height * layout.CellSize + 0.5f;
                    foreach (MeshBuffers m in floors[f].Details)
                        foreach (Vector3 v in m.Vertices)
                        {
                            points++;
                            if (!(v.x > -0.5f && v.x < wide && v.z > -0.5f && v.z < deep && Mathf.Abs(v.y) < 200f))
                                Assert.Fail($"{type}, floor {f}: a point of what is on the walls is at {v}, outside of the floor");
                        }
                }
                // (Bare rock is not dressed, and that is nearly all there is in caves, hives and on islands in the wind.)
                if (type != DungeonType.DeepCaves && type != DungeonType.FungalHive && type != DungeonType.ChasmIslands)
                    Assert.Greater(points, 1000, $"{type}: the walls are bare");
            }
        }
    }
}
#endif
