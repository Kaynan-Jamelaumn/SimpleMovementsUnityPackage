#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests (Window > General > Test Runner) for the built-in props and what puts them into the rooms: models that fit
    /// the room they are said to take, props for every kind of dungeon that never disturb what was there before them, small
    /// things that stand on tables and not in the air, and entries of one's own that join in.
    /// </summary>
    public class DungeonThemePropTests
    {
        private const float Slack = 0.04f;

        private static CompiledProfile Profile(DungeonType type, bool themeProps = true, DungeonPropTable props = null)
        {
            var profile = ScriptableObject.CreateInstance<DungeonProfile>();
            DungeonTypes.Apply(profile, type);
            profile.population.themeProps = themeProps;
            profile.population.props = props;
            CompiledProfile p = CompiledProfile.Compile(profile);
            Object.DestroyImmediate(profile);
            return p;
        }

        private static DungeonLayout Generate(CompiledProfile p, int seed, SizeClass size = SizeClass.Medium) =>
            DungeonPipeline.CreateDefault().Generate(new DungeonRequest { seed = seed, size = size }, p);

        private static bool IsProp(CompiledProfile p, in Placement pl, out PropInfo e)
        {
            e = pl.Table == PlacementTable.Props && pl.Entry >= 0 ? p.Props[pl.Entry] : null;
            return e != null;
        }

        // ------------------------------------------------------------------ the models

        [Test]
        public void EveryModelFitsTheRoomItTakes()
        {
            Assert.Greater(PropModels.All.Count, 250, "built-in models");
            foreach (PropModels.Model model in PropModels.All)
            {
                PropBox box = model.Box;
                for (int v = 0; v < model.Versions; v++)
                {
                    PropDesign d = model.Design(PropPalette.Of((DungeonType)(v % 17)), v, model.Sized ? 4.5f : 0f);
                    string what = $"{model.Name} ({model.Kind}), version {v + 1}";
                    Assert.IsFalse(d.Mesh.IsEmpty && d.Parts.Count == 0 && d.Boards.Count == 0, what + " is empty");
                    Assert.Less(d.Mesh.VertexCount, 12000, what + " has far too many vertices");
                    Assert.IsTrue(model.Books || d.Boards.Count == 0, what + " has boards for books but does not say so");
                    if (model.Sized || d.Mesh.IsEmpty)
                        continue;   // (as large as its passage or its ceiling)
                    Bounds b = d.Mesh.Bounds;
                    Assert.IsTrue(b.min.x > box.Min.x - Slack && b.max.x < box.Max.x + Slack, $"{what} is {b.min.x:0.00} to {b.max.x:0.00} wide, its box {box.Min.x:0.00} to {box.Max.x:0.00}");
                    // (What hangs on a wall may reach into it.)
                    Assert.IsTrue((box.Body == PropBody.Wall || b.min.z > box.Min.z - Slack) && b.max.z < box.Max.z + Slack, $"{what} is {b.min.z:0.00} to {b.max.z:0.00} deep, its box {box.Min.z:0.00} to {box.Max.z:0.00}");
                    if (box.Body != PropBody.Cover)
                        Assert.Less(b.max.y, box.Max.y + Slack, what + " is taller than its box");
                    Assert.Less(model.Top, box.Max.y + 0.01f, what + " has its top above itself");
                }
            }
        }

        /// <summary>Players find things by the colliders they look at (and hit): a chest, a shelf or an urn without one could never be used.</summary>
        [Test]
        public void EverythingPlayersUseCanBeAimedAt()
        {
            var maker = new DungeonPrimitives(null, DungeonType.Classic);
            int things = 0;
            try
            {
                foreach (DungeonPrimitive kind in System.Enum.GetValues(typeof(DungeonPrimitive)))
                {
                    int versions = PropModels.TryGet(kind, out PropModels.Model model) ? model.Versions : 1;
                    for (int v = 0; v < versions; v++)
                    {
                        GameObject o = maker.Create(kind, kind.ToString(), Color.white, 5f, v);
                        try
                        {
                            foreach (MonoBehaviour b in o.GetComponentsInChildren<MonoBehaviour>(true))
                                if (b is IInteractable || b is Interactable || b is DungeonBreakable)
                                {
                                    things++;
                                    Assert.IsNotNull(b.GetComponentInChildren<Collider>(true), $"{kind}, version {v}: {b.GetType().Name}");
                                }
                        }
                        finally
                        {
                            Object.DestroyImmediate(o);
                        }
                    }
                }
            }
            finally
            {
                maker.Dispose();
            }
            Assert.Greater(things, 30, "things to use");
        }

        [Test]
        public void EveryModelIsSomewhere()
        {
            // Those that a rule of its own places: chests, traps, portals, keys, what closes a way...
            var mechanics = new HashSet<DungeonPrimitive>
            {
                DungeonPrimitive.Chest, DungeonPrimitive.Nest, DungeonPrimitive.Tripwire, DungeonPrimitive.EntrancePortal, DungeonPrimitive.ExitPortal, DungeonPrimitive.Teleporter,
                DungeonPrimitive.MagicPainting, DungeonPrimitive.PressurePlate, DungeonPrimitive.Key, DungeonPrimitive.Lever, DungeonPrimitive.MovingPlatform, DungeonPrimitive.Railing,
                DungeonPrimitive.PlaceholderMob, DungeonPrimitive.PlaceholderBoss,
            };
            foreach (PropInfo e in DungeonThemeProps.All())
                mechanics.Add(e.Placeholder);
            foreach (PropInfo e in DungeonDefaults.Props(null))
                mechanics.Add(e.Placeholder);
            // (What only grows in caves is placed by their mining stage, see CaveGenerationTests.)
            foreach (PropModels.Model model in PropModels.All)
                Assert.IsTrue(mechanics.Contains(model.Kind) || model.Group == PropModels.CavePlants, $"{model.Name} ({model.Kind}) is in no dungeon");
        }

        [Test]
        public void TheSameVersionIsTheSameModel()
        {
            // Every player builds the dungeon on their own computer.
            foreach (PropModels.Model model in PropModels.All)
            {
                PropDesign a = model.Design(PropPalette.Of(DungeonType.Classic), 1, 3.5f), b = model.Design(PropPalette.Of(DungeonType.Classic), 1 + model.Versions, 3.5f);
                Assert.AreEqual(a.Mesh.VertexCount, b.Mesh.VertexCount, model.Name);
                Assert.AreEqual(a.Parts.Count, b.Parts.Count, model.Name);
                if (!a.Mesh.IsEmpty)
                    Assert.Less((a.Mesh.Bounds.size - b.Mesh.Bounds.size).magnitude, 0.0001f, model.Name);
            }
        }

        // ------------------------------------------------------------------ props for every kind of dungeon

        [Test]
        public void EveryKindOfDungeonHasPropsOfItsOwn()
        {
            List<PropInfo> all = DungeonThemeProps.All();
            var names = new HashSet<string>();
            foreach (PropInfo e in all)
            {
                Assert.IsTrue(names.Add(e.Name), $"two theme props are called {e.Name}");
                Assert.IsTrue(PropModels.TryGet(e.Placeholder, out _), $"{e.Name} has no model ({e.Placeholder})");
            }
            foreach (DungeonType type in System.Enum.GetValues(typeof(DungeonType)))
            {
                int own = 0, any = 0;
                foreach (PropInfo e in all)
                {
                    any += e.Types.Allows(type) ? 1 : 0;
                    own += e.Types == (DungeonTypeMask)(1 << (int)type) ? 1 : 0;
                }
                // (Classic is a bit of everything, and most other kinds have caves too.)
                if (type != DungeonType.Classic && type != DungeonType.DeepCaves)
                    Assert.Greater(own, 5, $"theme props that only a {type} has");
                Assert.Greater(any, 25, $"theme props of a {type}");
            }
        }

        [Test]
        public void ThemePropsLeaveEverythingElseWhereItWas()
        {
            foreach (DungeonType type in new[] { DungeonType.Cathedral, DungeonType.DeepCaves, DungeonType.Undercity, DungeonType.AstralVoid })
            {
                int seed = 4711 + (int)type;
                CompiledProfile with = Profile(type), without = Profile(type, false);
                DungeonLayout a = Generate(with, seed), b = Generate(without, seed);
                int more = 0;
                for (int f = 0; f < a.Floors.Count; f++)
                {
                    var there = new List<string>();
                    foreach (Placement pl in a.Placements)
                        if (pl.Floor == f && IsProp(with, pl, out PropInfo e) && e.Dressing)
                            more++;
                        else if (pl.Floor == f)
                            there.Add(Describe(with, pl));
                    List<string> before = b.Placements.Where(pl => pl.Floor == f).Select(pl => Describe(without, pl)).ToList();
                    CollectionAssert.AreEqual(before, there, $"{type} seed {seed} floor {f}");
                }
                Assert.Greater(more, 60 * a.Floors.Count, $"theme props of a {type}");
            }
        }

        [Test]
        public void FloorsGetTheLookOfTheirLayout()
        {
            // A city below a prison, the void in a classic dungeon: what belongs to such a place comes along - and stays there.
            CompiledProfile p = Profile(DungeonType.Classic);
            var signs = new Dictionary<FloorStyle, string>
            {
                { FloorStyle.Undercity, "Goods for Sale" }, { FloorStyle.Hive, "Polyps" }, { FloorStyle.Islands, "Flags in the Wind" }, { FloorStyle.Astral, "Star Crystals" },
                { FloorStyle.Den, "Scorched Ground" }, { FloorStyle.Catacombs, "Hall Skulls" }, { FloorStyle.Citadel, "Hall Weapons" }, { FloorStyle.Tower, "Wizard's Charts" },
            };
            foreach (KeyValuePair<FloorStyle, string> sign in signs)
            {
                DungeonLayout layout = DungeonPipeline.CreateDefault().Generate(new DungeonRequest { seed = 12 + (int)sign.Key, overrideStyle = true, style = sign.Key }, p);
                var there = new HashSet<string>();
                foreach (Placement pl in layout.Placements)
                    if (IsProp(p, pl, out PropInfo e))
                    {
                        there.Add(e.Name);
                        Assert.IsTrue(e.SuitsLayout(layout.Floors[pl.Floor].Spec.Style), $"{e.Name} on a floor laid out as {layout.Floors[pl.Floor].Spec.Style}");
                    }
                Assert.IsTrue(there.Contains(sign.Value), $"no {sign.Value} where the layout is {sign.Key}");
            }
        }

        private static string Describe(CompiledProfile p, Placement pl) =>
            $"{pl.Kind} {(IsProp(p, pl, out PropInfo e) ? e.Name : pl.Table + " " + pl.Entry)} {pl.Cell.x:0.000} {pl.Cell.y:0.000} {pl.Height:0.000} {pl.Yaw:0.0} {pl.Scale:0.000}";

        [Test]
        public void NoFloorHasMoreThanItsLimits()
        {
            var profile = ScriptableObject.CreateInstance<DungeonProfile>();
            DungeonTypes.Apply(profile, DungeonType.Undercity);
            profile.population.moreForThemeProps = 90;
            CompiledProfile p = CompiledProfile.Compile(profile);
            Object.DestroyImmediate(profile);
            DungeonLayout layout = Generate(p, 77, SizeClass.Large);
            for (int f = 0; f < layout.Floors.Count; f++)
            {
                int late = layout.Placements.Count(pl => pl.Floor == f && IsProp(p, pl, out PropInfo e) && e.Dressing);
                Assert.LessOrEqual(late, 90, $"theme props on floor {f}");
                Assert.Greater(late, 40, $"theme props on floor {f}");
            }
        }

        [Test]
        public void WhatIsOnTheTablesStandsOnThem()
        {
            int things = 0;
            foreach (DungeonType type in new[] { DungeonType.Classic, DungeonType.Cathedral, DungeonType.Tower, DungeonType.DeepCaves })
            {
                CompiledProfile p = Profile(type);
                DungeonLayout layout = Generate(p, 31 + (int)type);
                foreach (Placement small in layout.Placements)
                {
                    if (!IsProp(p, small, out PropInfo e) || e.Placement != PropPlacement.OnFurniture)
                        continue;
                    things++;
                    bool stands = false;
                    foreach (Placement under in layout.Placements)
                    {
                        if (under.Floor != small.Floor || (under.Cell - small.Cell).sqrMagnitude > 9f || !IsProp(p, under, out PropInfo table) || table.Top <= 0f)
                            continue;
                        float scale = under.Scale > 0f ? under.Scale : 1f, rad = under.Yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
                        if (Mathf.Abs(under.Height + table.Top * scale + e.HeightOffset - small.Height) > 0.02f)
                            continue;
                        Vector2 v = (small.Cell - under.Cell) * layout.CellSize;
                        float x = v.x * cos - v.y * sin, z = v.y * cos + v.x * sin;
                        stands |= x > table.Box.Min.x * scale && x < table.Box.Max.x * scale && z > table.Box.Min.z * scale && z < table.Box.Max.z * scale;
                    }
                    Assert.IsTrue(stands, $"{type}: floor {small.Floor} {e.Name} at {small.Cell} stands on nothing");
                }
            }
            Assert.Greater(things, 100, "things on tables");
        }

        [Test]
        public void TheDragonSleepsOnItsHoard()
        {
            // A cave of the layout's own (its tag: Den) stays one when it becomes the boss room, and gets what belongs in it.
            CompiledProfile p = Profile(DungeonType.DragonsDen);
            int dens = 0, hoards = 0;
            for (int s = 1; s <= 4; s++)
            {
                DungeonLayout layout = Generate(p, s * 7919);
                foreach (FloorLayout f in layout.Floors)
                    foreach (Area a in f.Areas)
                    {
                        if (a.Role != AreaRole.Boss || a.Tag != "Den")
                            continue;
                        dens++;
                        hoards += layout.Placements.Any(pl => pl.Floor == f.Index && pl.Area == a.Id && IsProp(p, pl, out PropInfo e) && (e.HasTag("Den") || e.Placeholder == DungeonPrimitive.GoldPile)) ? 1 : 0;
                    }
            }
            Assert.Greater(dens, 1, "dragons' dens");
            Assert.AreEqual(dens, hoards, "dens with a hoard");
        }

        // ------------------------------------------------------------------ entries of one's own

        [Test]
        public void EntriesOfOnesOwnJoinIn()
        {
            var table = ScriptableObject.CreateInstance<DungeonPropTable>();
            table.entries.Clear();
            table.entries.Add(new PropEntry { name = "Great Table", placeholder = DungeonPrimitive.Table, placement = PropPlacement.Center, areaTag = "-", perArea = new IntRange(1, 1), chance = 1f });
            table.entries.Add(new PropEntry { name = "Vase", placeholder = DungeonPrimitive.FlowerVase, placement = PropPlacement.OnFurniture, around = "Great Table", areaTag = "-", perArea = new IntRange(1, 2), chance = 1f });
            table.entries.Add(new PropEntry { name = "Great Stool", placeholder = DungeonPrimitive.Stool, placement = PropPlacement.Around, around = "Great Table", areaTag = "-", perArea = new IntRange(2, 3), chance = 1f, placeLast = true });
            table.entries.Add(new PropEntry { name = "Only in Towers", placeholder = DungeonPrimitive.Barrel, types = DungeonTypeMask.Tower, perArea = new IntRange(1, 2), chance = 1f });
            CompiledProfile p = Profile(DungeonType.Classic, true, table), tower = Profile(DungeonType.Tower, true, table);
            Object.DestroyImmediate(table);
            Assert.IsFalse(p.Props.Any(e => e.Name == "Only in Towers"), "a prop of another kind of dungeon");
            Assert.IsTrue(tower.Props.Any(e => e.Name == "Only in Towers"), "a prop of this kind of dungeon");

            DungeonLayout layout = Generate(p, 5);
            int tables = 0, vases = 0, stools = 0;
            foreach (Placement pl in layout.Placements)
            {
                if (!IsProp(p, pl, out PropInfo e) || (e.Name != "Great Table" && e.Name != "Vase" && e.Name != "Great Stool"))
                    continue;
                tables += e.Name == "Great Table" ? 1 : 0;
                vases += e.Name == "Vase" ? 1 : 0;
                stools += e.Name == "Great Stool" ? 1 : 0;
                Area room = layout.Floors[pl.Floor].Areas[pl.Area];
                Assert.IsTrue(string.IsNullOrEmpty(room.Tag), $"{e.Name} in a room with the tag {room.Tag}");
            }
            Assert.Greater(tables, 3, "tables in plain rooms");
            Assert.GreaterOrEqual(vases, tables, "vases on them");
            Assert.GreaterOrEqual(stools, tables, "stools round them");
        }

        [Test]
        public void AnEntryWithTheSameNameTakesThePlaceOfAThemeProp()
        {
            PropInfo built = DungeonThemeProps.All().First(e => e.Types == DungeonTypeMask.Cathedral);
            var table = ScriptableObject.CreateInstance<DungeonPropTable>();
            table.entries.Clear();
            table.entries.Add(new PropEntry { name = built.Name.ToUpperInvariant(), placeholder = DungeonPrimitive.Anvil });
            CompiledProfile p = Profile(DungeonType.Cathedral, true, table);
            Object.DestroyImmediate(table);
            List<PropInfo> found = p.Props.Where(e => string.Equals(e.Name, built.Name, System.StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.AreEqual(1, found.Count);
            Assert.AreEqual(DungeonPrimitive.Anvil, found[0].Placeholder);
        }

        [Test]
        public void EveryPresetIsRecognized()
        {
            foreach (DungeonType type in System.Enum.GetValues(typeof(DungeonType)))
            {
                var profile = ScriptableObject.CreateInstance<DungeonProfile>();
                DungeonTypes.Apply(profile, type);
                Assert.AreEqual(type, DungeonTypes.Of(profile));
                // Dungeons made before profiles said what they are.
                Assert.AreEqual(type, DungeonTypes.Recognize(profile), "by its settings alone");
                Object.DestroyImmediate(profile);
            }
        }
    }
}
#endif
