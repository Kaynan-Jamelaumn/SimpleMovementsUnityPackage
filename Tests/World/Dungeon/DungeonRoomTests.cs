#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests (Window > General > Test Runner) for rooms painted by hand (<see cref="RoomTemplate"/>) and for what is
    /// switched off in a dungeon's lists.
    /// </summary>
    public class DungeonRoomTests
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

        private T Make<T>() where T : ScriptableObject
        {
            var o = ScriptableObject.CreateInstance<T>();
            made.Add(o);
            return o;
        }

        private RoomTemplate Painted(string name, params string[] rows)
        {
            var t = Make<RoomTemplate>();
            t.name = name;
            t.shapeMask = string.Join("\n", rows);
            return t;
        }

        private RoomTemplate Hall() => Painted("Hall",
            "###..DD..###",
            "#..........#",
            "............",
            "D..P....P..D",
            "D..........D",
            "...P....P...",
            "............",
            "#..........#",
            "###..DD..###");

        private DungeonProfile Profile(FloorStyle last)
        {
            var p = Make<DungeonProfile>();
            p.roles = DungeonProfile.DefaultRoles();
            p.overrideLastFloorStyle = true;
            p.lastFloorStyle = last;
            return p;
        }

        private static DungeonLayout Generate(CompiledProfile p, int seed) =>
            DungeonPipeline.CreateDefault().Generate(new DungeonRequest { seed = seed, size = SizeClass.Medium }, p);

        [TestCase(FloorStyle.Rooms)]
        [TestCase(FloorStyle.Bsp)]
        [TestCase(FloorStyle.Caverns)]
        [TestCase(FloorStyle.Hybrid)]
        [TestCase(FloorStyle.GridMaze)]
        [TestCase(FloorStyle.Citadel)]
        [TestCase(FloorStyle.Catacombs)]
        public void TheBossWaitsInThePaintedHall(FloorStyle style)
        {
            RoomTemplate hall = Hall();
            DungeonProfile profile = Profile(style);
            profile.roles.Find(r => r.role == AreaRole.Boss).templates = new[] { hall };
            CompiledProfile p = CompiledProfile.Compile(profile);
            for (int seed = 1; seed <= 3; seed++)
            {
                DungeonLayout layout = Generate(p, seed * 4001);
                FloorLayout last = layout.Floors[layout.Floors.Count - 1];
                Area boss = last.Areas.Find(a => a.Role == AreaRole.Boss);
                Assert.IsNotNull(boss, $"{style} seed {layout.Seed}: there is no boss room");
                Assert.IsTrue(boss.TemplateApplied, $"{style} seed {layout.Seed}: the boss is not in the painted hall but in {boss}");
                Assert.IsTrue(boss.OnMainPath, $"{style} seed {layout.Seed}: one can get to the exit without the boss's hall");

                // Every cell of the plan is there: floor where floor was painted.
                Assert.IsTrue(hall.TryGetPlan(out int w, out int h, out bool[] floor, out bool[] _, out List<Vector3Int> _, out string error), error);
                for (int i = 0; i < w * h; i++)
                    if (floor[i])
                        Assert.AreEqual(boss.Id, last.Grid.Area[last.Grid.Index(boss.TemplateOrigin.x + i % w, boss.TemplateOrigin.y + i / w)], $"{style} seed {layout.Seed}: a cell of the hall is missing");
            }
        }

        [Test]
        public void SmallerRoomsGrowForWhatWasPainted()
        {
            DungeonProfile profile = Profile(FloorStyle.Rooms);
            profile.roles.RemoveAll(r => r.role != AreaRole.Boss);
            profile.roles.Add(new RoleRule
            {
                name = "Star Chamber", role = AreaRole.Custom, tag = "Star", chance = 1f, perFloor = new IntRange(1, 1), templates = new[]
                {
                    Painted("Star", "###..###", "#......#", "........", ".......D", "D.......", "........", "#......#", "###..###"),
                },
            });
            CompiledProfile p = CompiledProfile.Compile(profile);
            int rooms = 0, painted = 0;
            for (int seed = 1; seed <= 6; seed++)
                foreach (FloorLayout f in Generate(p, seed * 3571).Floors)
                    foreach (Area a in f.Areas)
                        if (a.Tag == "Star")
                        {
                            rooms++;
                            painted += a.TemplateApplied ? 1 : 0;
                        }
            Assert.Greater(rooms, 5);
            Assert.GreaterOrEqual(painted, rooms * 0.7f, $"Only {painted} of {rooms} star chambers have their painted shape");
        }

        [Test]
        public void WhatIsSwitchedOffIsLeftOut()
        {
            DungeonProfile profile = Profile(FloorStyle.Rooms);
            foreach (RoleRule r in profile.roles)
                r.enabled = r.role == AreaRole.Boss;
            profile.population.loot = Make<DungeonLootTable>();
            profile.population.loot.entries = new List<LootEntry> { new LootEntry { name = "On" }, new LootEntry { name = "Off", enabled = false } };
            profile.population.encounters = Make<DungeonEncounterTable>();
            profile.population.encounters.entries = new List<EncounterEntry> { new EncounterEntry { name = "On" }, new EncounterEntry { name = "Off", enabled = false } };

            CompiledProfile p = CompiledProfile.Compile(profile);
            Assert.AreEqual(1, p.Roles.Count);
            Assert.AreEqual(new[] { "On" }, p.Loot.ConvertAll(e => e.Name).ToArray());
            Assert.AreEqual(new[] { "On" }, p.Encounters.ConvertAll(e => e.Name).ToArray());
            foreach (FloorLayout f in Generate(p, 77).Floors)
                Assert.IsFalse(f.Areas.Exists(a => a.Role == AreaRole.Treasure || a.Role == AreaRole.Arena), "A room that is switched off is there");
        }
    }
}
#endif
