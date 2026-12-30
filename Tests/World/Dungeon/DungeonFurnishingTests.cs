#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests (Window > General > Test Runner) for what makes a generated dungeon look like a place somebody built
    /// and lived in: furniture where furniture belongs and never in the way, doors in the middle of walls, special rooms that
    /// are not bare, cave things that stand on the rock, traps that hit, and surfaces without squeezed textures.
    /// </summary>
    public class DungeonFurnishingTests
    {
        private struct Made
        {
            public DungeonLayout Layout;
            public CompiledProfile Profile;
            public string Label;
        }

        private static readonly DungeonType[] Types =
        {
            DungeonType.Classic, DungeonType.Cathedral, DungeonType.Crypt, DungeonType.DeepCaves,
            DungeonType.Prison, DungeonType.Tower, DungeonType.SunkenTemple, DungeonType.VolcanicForge,
        };

        // Made once for all tests.
        private static readonly object Making = new object();
        private static List<Made> made;

        private static List<Made> Dungeons()
        {
            lock (Making)
            {
                if (made != null)
                    return made;
                var all = new List<Made>();
                foreach (DungeonType type in Types)
                {
                    var profile = ScriptableObject.CreateInstance<DungeonProfile>();
                    DungeonTypes.Apply(profile, type);
                    CompiledProfile p = CompiledProfile.Compile(profile);
                    Object.DestroyImmediate(profile);
                    for (int s = 1; s <= 3; s++)
                    {
                        var request = new DungeonRequest { seed = s * 7907 + (int)type, size = s == 3 ? SizeClass.Large : SizeClass.Medium };
                        all.Add(new Made { Layout = DungeonPipeline.CreateDefault().Generate(request, p), Profile = p, Label = $"{type} seed {request.seed}" });
                    }
                }
                return made = all;
            }
        }

        [OneTimeTearDown]
        public void Forget() => made = null;

        // ------------------------------------------------------------------ furniture

        [Test]
        public void FurnitureIsNotInWallsDoorwaysOrOtherFurniture()
        {
            foreach (Made d in Dungeons())
                foreach (FloorLayout f in d.Layout.Floors)
                {
                    TileGrid g = f.Grid;
                    var solid = new List<Placement>();
                    foreach (Placement pl in d.Layout.Placements)
                    {
                        if (pl.Floor != f.Index || !IsSolid(d, pl))
                            continue;
                        int at = g.Index(Vector2Int.FloorToInt(pl.Cell));
                        if (g.Has(at, CellFlags.Organic))
                            continue;   // (what stands in a cave: see ThingsInCavesStandOnTheGround)
                        string what = $"{d.Label}: floor {f.Index} {d.Profile.Props[pl.Entry].Name} at {pl.Cell}";
                        foreach (Vector2 point in Points(d.Profile, pl, 0.06f))
                        {
                            Vector2Int c = Vector2Int.FloorToInt(point);
                            Assert.IsTrue(g.InBounds(c) && g.IsWalkable(g.Index(c)), what + " is in a wall");
                            Assert.AreNotEqual(CellType.Door, g.Type[g.Index(c)], what + " is in a doorway");
                        }
                        foreach (Placement other in solid)
                            Assert.IsFalse((other.Cell - pl.Cell).sqrMagnitude < 9f && Overlap(d.Profile, other, pl), what + $" is in {d.Profile.Props[other.Entry].Name} at {other.Cell}");
                        solid.Add(pl);
                    }
                }
        }

        [Test]
        public void FurnitureNeverClosesAWay()
        {
            foreach (Made d in Dungeons())
                AssertNothingClosedOff(d);
        }

        [Test]
        public void IslandsAreNeverCutOffFromTheirPlatforms()
        {
            // There is little room where a platform stops or a portal lies - also when only one person has to get through.
            foreach (DungeonType type in new[] { DungeonType.ChasmIslands, DungeonType.AstralVoid })
                foreach (bool roomy in new[] { true, false })
                {
                    var profile = ScriptableObject.CreateInstance<DungeonProfile>();
                    DungeonTypes.Apply(profile, type);
                    if (!roomy)
                        profile.population.clearWay = 0f;
                    CompiledProfile p = CompiledProfile.Compile(profile);
                    Object.DestroyImmediate(profile);
                    for (int s = 1; s <= (roomy ? 12 : 8); s++)
                    {
                        var request = new DungeonRequest { seed = s * 7907 + 131 * (int)type, size = (SizeClass)(s % 3) };
                        AssertNothingClosedOff(new Made { Layout = DungeonPipeline.CreateDefault().Generate(request, p), Profile = p, Label = $"{type} seed {request.seed}{(roomy ? "" : ", Clear Way 0")}" });
                    }
                }
        }

        /// <summary>With all that stands in a dungeon one still gets to each of its rooms, and to every chest, key and lever.</summary>
        private static void AssertNothingClosedOff(Made d)
        {
            foreach (FloorLayout f in d.Layout.Floors)
            {
                TileGrid g = f.Grid;
                var blocked = new HashSet<int>();
                foreach (Placement pl in d.Layout.Placements)
                    if (pl.Floor == f.Index && IsSolid(d, pl))
                        Cover(d.Profile, pl, g, blocked);
                blocked.Remove(f.ArrivalCell);
                int[] open = f.Flood(f.ArrivalCell), now = f.Flood(f.ArrivalCell, blocked);
                foreach (Area a in f.Areas)
                {
                    int before = 0, after = 0;
                    foreach (int c in a.Cells)
                    {
                        before += open[c] >= 0 ? 1 : 0;
                        after += now[c] >= 0 ? 1 : 0;
                    }
                    Assert.IsTrue(before == 0 || after > 0, $"{d.Label}: floor {f.Index} {a} is closed off by what stands around");
                }
                foreach (Placement pl in d.Layout.Placements)
                    if (pl.Floor == f.Index && (pl.Kind == PlacementKind.Key || pl.Kind == PlacementKind.Loot || pl.Kind == PlacementKind.Lever))
                    {
                        int c = g.Index(Vector2Int.FloorToInt(pl.Cell));
                        // (From the cell beside it, across the corner of that cell as well.)
                        bool near = now[c] >= 0;
                        for (int k = 0; k < 9 && !near; k++)
                        {
                            var beside = new Vector2Int(g.X(c) + k % 3 - 1, g.Y(c) + k / 3 - 1);
                            near = g.InBounds(beside) && now[g.Index(beside)] >= 0;
                        }
                        Assert.IsTrue(near || open[c] < 0, $"{d.Label}: floor {f.Index} {pl.Kind} at {pl.Cell} can't be got at");
                    }
            }
        }

        [Test]
        public void ThingsOnWallsHaveAWallBehindThemAndHangingThingsACeiling()
        {
            int onWalls = 0, hanging = 0;
            foreach (Made d in Dungeons())
                foreach (Placement pl in d.Layout.Placements)
                {
                    if (pl.Table != PlacementTable.Props)
                        continue;
                    PropInfo e = d.Profile.Props[pl.Entry];
                    TileGrid g = d.Layout.Floors[pl.Floor].Grid;
                    string what = $"{d.Label}: floor {pl.Floor} {e.Name} at {pl.Cell}";
                    if (e.Box.Body == PropBody.Hanging)
                    {
                        hanging++;
                        Assert.IsFalse(g.Has(g.Index(Vector2Int.FloorToInt(pl.Cell)), CellFlags.NoCeiling), what + " hangs under a shaft");
                    }
                    // (Cobwebs hang across corners, and rock walls stand at any angle.)
                    bool square = Mathf.Abs(Mathf.DeltaAngle(pl.Yaw, Mathf.Round(pl.Yaw / 90f) * 90f)) < 1f;
                    if (e.Box.Body != PropBody.Wall || !square || g.Has(g.Index(Vector2Int.FloorToInt(pl.Cell)), CellFlags.Organic))
                        continue;
                    onWalls++;
                    float rad = pl.Yaw * Mathf.Deg2Rad;
                    Vector2 behind = pl.Cell - new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * ((e.Box.Back * (pl.Scale > 0f ? pl.Scale : 1f) + 0.15f) / d.Layout.CellSize);
                    Assert.IsFalse(g.IsWalkable(g.Index(Vector2Int.FloorToInt(behind))), what + " has no wall behind it");
                }
            Assert.Greater(onWalls, 1000, "things on walls");
            Assert.Greater(hanging, 100, "hanging things");
        }

        [Test]
        public void RoomsAreNotBare()
        {
            int rooms = 0, poor = 0, special = 0, bare = 0;
            float things = 0f;
            foreach (Made d in Dungeons())
                foreach (FloorLayout f in d.Layout.Floors)
                {
                    var count = new Dictionary<int, int>();
                    foreach (Placement pl in d.Layout.Placements)
                    {
                        if (pl.Floor != f.Index || pl.Table != PlacementTable.Props || pl.Kind == PlacementKind.Light)
                            continue;
                        count.TryGetValue(pl.Area, out int n);
                        count[pl.Area] = n + 1;
                    }
                    foreach (Area a in f.Areas)
                    {
                        if (a.Cells.Count < 9 || a.TemplateIndex >= 0 || a.Style == ZoneStyle.Cavern)
                            continue;
                        count.TryGetValue(a.Id, out int n);
                        switch (a.Role)
                        {
                            case AreaRole.None when a.Kind == AreaKind.Room || a.Kind == AreaKind.Hall:
                                rooms++;
                                things += n;
                                poor += n < 2 ? 1 : 0;
                                break;
                            case AreaRole.Boss: case AreaRole.Entrance: case AreaRole.Exit: case AreaRole.StairsUp: case AreaRole.StairsDown:
                            case AreaRole.DropSource: case AreaRole.DropLanding:
                                special++;
                                bare += n == 0 ? 1 : 0;
                                break;
                        }
                    }
                }
            Assert.Greater(things / rooms, 3.5f, "things in an ordinary room");
            Assert.Less(poor / (float)rooms, 0.25f, "ordinary rooms with one thing or none");
            Assert.Less(bare / (float)special, 0.12f, "boss rooms, entrances, exits and stairs with nothing in them");
        }

        [Test]
        public void OrdinaryRoomsAreSomething()
        {
            // The one thing a room of each purpose can't do without.
            var key = new Dictionary<string, DungeonPrimitive>
            {
                { RoomPurposes.Quarters, DungeonPrimitive.Bed },
                { RoomPurposes.Study, DungeonPrimitive.Bookshelf },
                { RoomPurposes.Chapel, DungeonPrimitive.Bench },
                { RoomPurposes.Guardroom, DungeonPrimitive.WeaponRack },
            };
            int rooms = 0, named = 0, right = 0;
            foreach (Made d in Dungeons())
                foreach (FloorLayout f in d.Layout.Floors)
                    foreach (Area a in f.Areas)
                    {
                        if (a.Role != AreaRole.None || a.Kind != AreaKind.Room || a.TemplateIndex >= 0 || a.Style == ZoneStyle.Cavern)
                            continue;
                        rooms++;
                        if (string.IsNullOrEmpty(a.Tag) || !key.TryGetValue(a.Tag, out DungeonPrimitive thing))
                            continue;
                        named++;
                        foreach (Placement pl in d.Layout.Placements)
                            if (pl.Floor == f.Index && pl.Area == a.Id && pl.Table == PlacementTable.Props && d.Profile.Props[pl.Entry].Placeholder == thing)
                            {
                                right++;
                                break;
                            }
                    }
            Assert.Greater(named, rooms / 6, "rooms with a purpose");
            Assert.Greater(right / (float)named, 0.75f, "beds in quarters, shelves in studies, pews in chapels, weapons in guardrooms");
        }

        [Test]
        public void AnOlderPropTableStillFurnishesEveryRoom()
        {
            var profile = ScriptableObject.CreateInstance<DungeonProfile>();
            var table = ScriptableObject.CreateInstance<DungeonPropTable>();
            table.entries.Clear();
            table.entries.Add(new PropEntry { name = "Barrel", placeholder = DungeonPrimitive.Barrel });
            profile.population.props = table;
            CompiledProfile p = CompiledProfile.Compile(profile);
            Object.DestroyImmediate(profile);
            Object.DestroyImmediate(table);
            Assert.AreEqual("Barrel", p.Props[0].Name, "its own entries come first");
            var kinds = new HashSet<DungeonPrimitive>();
            foreach (PropInfo e in p.Props)
                kinds.Add(e.Placeholder);
            foreach (DungeonPrimitive k in new[] { DungeonPrimitive.Bed, DungeonPrimitive.Bookshelf, DungeonPrimitive.Sarcophagus, DungeonPrimitive.Throne })
                Assert.IsTrue(kinds.Contains(k), $"no {k} for the rooms that need one");
        }

        // ------------------------------------------------------------------ rooms and doors

        [Test]
        public void BossRoomsAreAmongTheBiggest()
        {
            int bosses = 0, big = 0;
            foreach (Made d in Dungeons())
                foreach (FloorLayout f in d.Layout.Floors)
                    foreach (Area boss in f.Areas)
                    {
                        if (boss.Role != AreaRole.Boss)
                            continue;
                        int bigger = 0;
                        foreach (Area a in f.Areas)
                            if (a != boss && a.Kind != AreaKind.Corridor && a.Cells.Count > boss.Cells.Count)
                                bigger++;
                        bosses++;
                        big += bigger < 3 ? 1 : 0;
                    }
            Assert.Greater(big / (float)bosses, 0.6f, "boss rooms among their floor's three biggest");
        }

        [Test]
        public void DoorsStandInTheMiddleOfWallsAndWideOnesAreWhole()
        {
            int doors = 0, middle = 0;
            foreach (Made d in Dungeons())
                foreach (FloorLayout f in d.Layout.Floors)
                {
                    TileGrid g = f.Grid;
                    foreach (Connection c in f.Connections)
                    {
                        if (c.Failed || c.Kind.IsJump())
                            continue;
                        foreach ((int door, int area) in new[] { (c.DoorA, c.A), (c.DoorB, c.B) })
                        {
                            if (door < 0 || g.Type[door] != CellType.Door)
                                continue;
                            int twin = g.DoorTwin(door);
                            if (twin >= 0)
                            {
                                Assert.AreEqual(door, g.DoorTwin(twin), $"{d.Label}: floor {f.Index} the halves of the doorway at {g.Coords(door)}");
                                Assert.AreEqual(g.FloorHeight[door], g.FloorHeight[twin], 0.001f, $"{d.Label}: floor {f.Index} a step in the doorway at {g.Coords(door)}");
                            }
                            for (int dir = 0; dir < 4; dir++)
                            {
                                int inside = g.Neighbor(door, dir);
                                if (inside < 0 || g.Area[inside] != area || !g.IsWalkable(inside) || g.Has(inside, CellFlags.Organic))
                                    continue;
                                int left = WallBeside(g, door, inside, dir, (dir + 1) % 4), right = WallBeside(g, door, inside, dir, (dir + 3) % 4);
                                if (left + right < 3)
                                    continue;
                                doors++;
                                middle += Mathf.Abs(left - right) <= 1 ? 1 : 0;
                            }
                        }
                    }
                }
            Assert.Greater(middle / (float)doors, 0.6f, "doors in the middle of their wall");
        }

        [Test]
        public void StairsAreLit()
        {
            foreach (Made d in Dungeons())
                foreach (FloorLayout f in d.Layout.Floors)
                    foreach (Area a in f.Areas)
                    {
                        if (a.Role != AreaRole.StairsUp && a.Role != AreaRole.StairsDown)
                            continue;
                        bool lit = false;
                        foreach (Placement pl in d.Layout.Placements)
                            lit |= pl.Floor == f.Index && pl.Table == PlacementTable.Props && d.Profile.Props[pl.Entry].LightRange > 0f && (pl.Area == a.Id || (pl.Cell - a.Center).magnitude < 7f);
                        Assert.IsTrue(lit, $"{d.Label}: floor {f.Index} {a} is dark");
                    }
        }

        // ------------------------------------------------------------------ caves

        [Test]
        public void ThingsInCavesStandOnTheGround()
        {
            int things = 0;
            foreach (Made d in Dungeons())
                foreach (FloorLayout f in d.Layout.Floors)
                {
                    TileGrid g = f.Grid;
                    RockFace rock = null;
                    foreach (Placement pl in d.Layout.Placements)
                    {
                        if (pl.Floor != f.Index || pl.Table != PlacementTable.Props)
                            continue;
                        PropInfo e = d.Profile.Props[pl.Entry];
                        if ((e.Box.Body != PropBody.Solid && e.Box.Body != PropBody.Flat) || e.Placement == PropPlacement.Chokepoint || e.Placement == PropPlacement.OnFurniture || !g.Has(g.Index(Vector2Int.FloorToInt(pl.Cell)), CellFlags.Organic))
                            continue;
                        if (rock == null)
                            rock = new RockFace(g, f.Index, d.Profile.Caves.wallRoughness, d.Profile.Caves.wallBulge, d.Layout.CellSize);
                        string what = $"{d.Label}: floor {f.Index} {e.Name} at {pl.Cell}";
                        // (What leans on a wall or grows out of it may have its back in the rock, but not its front.)
                        bool leans = e.Placement == PropPlacement.WallAdjacent || e.Placement == PropPlacement.Corner || e.Placement == PropPlacement.Flanking || e.Placement == PropPlacement.BackWall;
                        float rad = pl.Yaw * Mathf.Deg2Rad, front = leans ? e.Box.Max.z * (pl.Scale > 0f ? pl.Scale : 1f) + 0.05f : 0f;
                        Vector2 at = pl.Cell + new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * (front / d.Layout.CellSize);
                        Assert.IsTrue(rock.Clear(at, 0.1f, out float ground, out _), what + " is in the rock");
                        Assert.Less(Mathf.Abs(pl.Height - e.HeightOffset - ground), 0.45f, what + " does not stand on the ground");
                        things++;
                    }
                }
            Assert.Greater(things, 100, "things in caves");
        }

        [Test]
        public void NothingClosesAWayInCaves()
        {
            foreach (Made d in Dungeons())
                foreach (FloorLayout f in d.Layout.Floors)
                {
                    TileGrid g = f.Grid;
                    // Cells whose middle nobody can stand in any more, and ways to the next cell (cell * 4 + direction) too narrow to walk.
                    // (With something right at the limit it may be counted either way: such a cell needn't be reached, but may be crossed.)
                    var taken = new HashSet<int>();
                    var atLimit = new HashSet<int>();
                    var narrow = new HashSet<int>();
                    foreach (Placement pl in d.Layout.Placements)
                    {
                        if (pl.Floor != f.Index || !g.Has(g.Index(Vector2Int.FloorToInt(pl.Cell)), CellFlags.Organic))
                            continue;
                        PropBox box;
                        if (IsSolid(d, pl))
                            box = d.Profile.Props[pl.Entry].Box;
                        else if (pl.Kind == PlacementKind.Nest)
                            box = d.Profile.NestBox;
                        else if (pl.Table == PlacementTable.Loot && d.Profile.Loot[pl.Entry].Box.Body == PropBody.Solid)
                            box = d.Profile.Loot[pl.Entry].Box;
                        else
                            continue;
                        Vector2Int at = Vector2Int.FloorToInt(pl.Cell);
                        for (int dx = -4; dx <= 4; dx++)
                            for (int dy = -4; dy <= 4; dy++)
                            {
                                var c = new Vector2Int(at.x + dx, at.y + dy);
                                if (!g.InBounds(c) || !g.IsWalkable(g.Index(c)))
                                    continue;
                                int cell = g.Index(c);
                                Vector2 middle = g.Center(cell);
                                float near = Nearness(box, pl, middle, middle, d.Profile.CellSize);
                                if (near < 0.499f)
                                    taken.Add(cell);
                                else if (near < 0.501f)
                                    atLimit.Add(cell);
                                for (int dir = 0; dir < 4; dir++)
                                {
                                    int n = g.Neighbor(cell, dir);
                                    if (n >= 0 && g.IsWalkable(n) && Nearness(box, pl, middle, g.Center(n), d.Profile.CellSize) < 0.42f)
                                        narrow.Add(cell * 4 + dir);
                                }
                            }
                    }
                    HashSet<int> before = Walk(g, f.ArrivalCell, new HashSet<int>(), new HashSet<int>()), after = Walk(g, f.ArrivalCell, taken, narrow);
                    foreach (int c in before)
                        Assert.IsTrue(taken.Contains(c) || atLimit.Contains(c) || after.Contains(c), $"{d.Label}: floor {f.Index} nobody gets to {g.Coords(c)} past what stands around");
                }
        }

        [Test]
        public void NothingStandsBeforeAPortal()
        {
            // People walk right into it: the step before it is free over its whole width.
            int portals = 0;
            foreach (Made d in Dungeons())
                foreach (Placement portal in d.Layout.Placements)
                {
                    if (portal.Kind != PlacementKind.EntrancePortal && portal.Kind != PlacementKind.ExitPortal)
                        continue;
                    portals++;
                    float cs = d.Profile.CellSize, ahead = (portal.Kind == PlacementKind.EntrancePortal ? d.Profile.EntranceBox : d.Profile.ExitBox).Max.z + 0.1f;
                    float rad = portal.Yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
                    foreach (Placement pl in d.Layout.Placements)
                    {
                        if (pl.Floor != portal.Floor || !IsSolid(d, pl) || (pl.Cell - portal.Cell).sqrMagnitude > 25f)
                            continue;
                        PropBox box = d.Profile.Props[pl.Entry].Box;
                        for (float side = -0.8f; side <= 0.81f; side += 0.4f)
                        {
                            Vector2 from = portal.Cell + new Vector2(side * cos + ahead * sin, ahead * cos - side * sin) / cs;
                            Assert.Greater(Nearness(box, pl, from, from + new Vector2(sin, cos) * (1.3f / cs), cs), 0f,
                                $"{d.Label}: floor {pl.Floor} {d.Profile.Props[pl.Entry].Name} at {pl.Cell} before the {portal.Kind} at {portal.Cell}");
                        }
                    }
                }
            Assert.Greater(portals, 20);
        }

        [Test]
        public void TexturesAreNotSqueezed()
        {
            foreach (Made d in Dungeons())
            {
                if (!d.Label.StartsWith("DeepCaves") && !d.Label.StartsWith("VolcanicForge"))
                    continue;
                foreach (FloorMeshData floor in DungeonMeshing.BuildAll(d.Layout, d.Profile))
                    foreach (MeshBuffers m in floor.Chunks)
                        foreach (List<int> triangles in m.Triangles)
                            for (int i = 0; i < triangles.Count; i += 3)
                            {
                                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                                float area = Vector3.Cross(m.Vertices[b] - m.Vertices[a], m.Vertices[c] - m.Vertices[a]).magnitude;
                                if (area < 0.02f)
                                    continue;
                                Vector2 u = (m.Uvs[b] - m.Uvs[a]) * m.TextureScale, v = (m.Uvs[c] - m.Uvs[a]) * m.TextureScale;
                                float seen = Mathf.Abs(u.x * v.y - u.y * v.x) / area;
                                Assert.IsTrue(seen > 0.5f && seen < 1.05f, $"{d.Label}: floor {floor.Floor}, the texture at {m.Vertices[a]} is squeezed to {seen:0.00}");
                            }
            }
        }

        [Test]
        public void HeightsAreWhereTheMeshIs()
        {
            // What hangs from a ceiling or stands on a floor asks GridSurface: it has to know every triangle that is drawn.
            int slopes = 0;
            foreach (Made d in Dungeons())
                foreach (FloorMeshData floor in DungeonMeshing.BuildAll(d.Layout, d.Profile))
                {
                    TileGrid g = d.Layout.Floors[floor.Floor].Grid;
                    foreach (MeshBuffers m in floor.Chunks)
                        foreach (DungeonSurface surface in new[] { DungeonSurface.BuiltFloor, DungeonSurface.BuiltCeiling })
                        {
                            List<int> triangles = m.Triangles[(int)surface];
                            for (int i = 0; i < triangles.Count; i += 3)
                            {
                                Vector3 a = m.Vertices[triangles[i]], b = m.Vertices[triangles[i + 1]], c = m.Vertices[triangles[i + 2]], middle = (a + b + c) / 3f;
                                var at = new Vector2(middle.x, middle.z) / d.Layout.CellSize;
                                Vector2Int cell = Vector2Int.FloorToInt(at);
                                if (!g.InBounds(cell) || !g.IsWalkable(g.Index(cell)) || g.Has(g.Index(cell), CellFlags.Pit))
                                    continue;
                                bool ceiling = surface == DungeonSurface.BuiltCeiling;
                                float told = ceiling ? GridSurface.Ceiling(g, g.Index(cell), at) : GridSurface.Floor(g, g.Index(cell), at);
                                Assert.AreEqual(middle.y, told, 0.01f, $"{d.Label}: floor {floor.Floor} the {surface} at {at}");
                                slopes += ceiling && Mathf.Max(Mathf.Abs(a.y - b.y), Mathf.Abs(a.y - c.y)) > 0.05f ? 1 : 0;
                            }
                        }
                }
            Assert.Greater(slopes, 500, "triangles of vaulted ceilings");
        }

        // ------------------------------------------------------------------ placed by hand

        [Test]
        public void KeysPlacedByHandOpenDoorsWithTheirNumber()
        {
            // (No dungeon: null. The rings of generated dungeons are not touched.)
            const int key = 471100;
            DungeonKeyRing.Add(null, key);
            Assert.IsTrue(DungeonKeyRing.Has(null, key));
            Assert.IsFalse(DungeonKeyRing.Has(null, key + 1), "a key with another number");
        }

        // ------------------------------------------------------------------ traps

        [Test]
        public void TripwiresHitWhoeverTripsThem()
        {
            foreach (Made d in Dungeons())
                foreach (Placement wire in d.Layout.Placements)
                {
                    if (wire.Kind != PlacementKind.Tripwire)
                        continue;
                    TileGrid g = d.Layout.Floors[wire.Floor].Grid;
                    // It hangs across the whole passage, from wall to wall.
                    var across = new List<int>();
                    bool wall = g.Across(g.Index(Vector2Int.FloorToInt(wire.Cell)), 6, across, Dir4Util.FromYaw(wire.Yaw));
                    int arrows = 0, here = 0;
                    foreach (Placement pl in d.Layout.Placements)
                        if (pl.Kind == PlacementKind.ArrowLauncher && pl.Link == wire.Link && pl.Floor == wire.Floor)
                        {
                            arrows++;
                            here += across.Contains(g.Index(Vector2Int.FloorToInt(pl.Cell))) ? 1 : 0;
                        }
                    Assert.Greater(arrows, 0, $"{d.Label}: a wire at {wire.Cell} that does nothing");
                    Assert.IsTrue(wall && here > 0, $"{d.Label}: the arrows of the wire at {wire.Cell} fly past whoever trips it");
                }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Does it stand on the floor, in the way of who walks there (not on a table, not under the ceiling)?</summary>
        private static bool IsSolid(Made d, in Placement pl) =>
            pl.Table == PlacementTable.Props && pl.Entry >= 0 && d.Profile.Props[pl.Entry].Box.Body == PropBody.Solid && d.Profile.Props[pl.Entry].HeightOffset < 0.5f && !OnTopOfSomething(d, pl);

        /// <summary>Is it on a table, a plinth...? (A mine cart on its rails is not: it stands in the way like anything else.)</summary>
        private static bool OnTopOfSomething(Made d, in Placement pl)
        {
            if (d.Profile.Props[pl.Entry].Placement != PropPlacement.OnFurniture)
                return false;
            TileGrid g = d.Layout.Floors[pl.Floor].Grid;
            return pl.Height - g.FloorHeight[g.Index(Vector2Int.FloorToInt(pl.Cell))] > 0.35f;
        }

        /// <summary>Points of the ground a thing stands on (cell units), <paramref name="less"/> meters in from its edges.</summary>
        private static IEnumerable<Vector2> Points(CompiledProfile p, Placement pl, float less)
        {
            PropBox box = p.Props[pl.Entry].Box;
            float s = pl.Scale > 0f ? pl.Scale : 1f, rad = pl.Yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
            float x0 = Mathf.Min(0f, box.Min.x * s + less), x1 = Mathf.Max(0f, box.Max.x * s - less);
            float z0 = Mathf.Min(0f, box.Min.z * s + less), z1 = Mathf.Max(0f, box.Max.z * s - less);
            for (int i = 0; i <= 4; i++)
                for (int j = 0; j <= 4; j++)
                {
                    float x = Mathf.Lerp(x0, x1, i / 4f) / p.CellSize, z = Mathf.Lerp(z0, z1, j / 4f) / p.CellSize;
                    yield return pl.Cell + new Vector2(x * cos + z * sin, z * cos - x * sin);
                }
        }

        /// <summary>Does a point of the ground under one of two things lie under the other as well?</summary>
        private static bool Overlap(CompiledProfile p, Placement a, Placement b) => Under(p, a, b) || Under(p, b, a);

        private static bool Under(CompiledProfile p, Placement a, Placement b)
        {
            PropBox box = p.Props[b.Entry].Box;
            float s = b.Scale > 0f ? b.Scale : 1f, rad = b.Yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
            foreach (Vector2 point in Points(p, a, 0.05f))
            {
                Vector2 v = (point - b.Cell) * p.CellSize;
                float x = v.x * cos - v.y * sin, z = v.y * cos + v.x * sin;
                if (x > box.Min.x * s + 0.05f && x < box.Max.x * s - 0.05f && z > box.Min.z * s + 0.05f && z < box.Max.z * s - 0.05f)
                    return true;
            }
            return false;
        }

        /// <summary>The cells whose middle nobody can stand in any more.</summary>
        private static void Cover(CompiledProfile p, Placement pl, TileGrid g, HashSet<int> blocked)
        {
            PropBox box = p.Props[pl.Entry].Box;
            float s = pl.Scale > 0f ? pl.Scale : 1f, rad = pl.Yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
            Vector2Int at = Vector2Int.FloorToInt(pl.Cell);
            for (int dx = -2; dx <= 2; dx++)
                for (int dy = -2; dy <= 2; dy++)
                {
                    var c = new Vector2Int(at.x + dx, at.y + dy);
                    if (!g.InBounds(c))
                        continue;
                    Vector2 v = (g.Center(g.Index(c)) - pl.Cell) * p.CellSize;
                    float x = v.x * cos - v.y * sin, z = v.y * cos + v.x * sin;
                    if (x > box.Min.x * s && x < box.Max.x * s && z > box.Min.z * s && z < box.Max.z * s)
                        blocked.Add(g.Index(c));
                }
        }

        /// <summary>How near (meters) the straight way between two points of the ground (cell units) comes to a thing.</summary>
        private static float Nearness(in PropBox box, in Placement pl, Vector2 from, Vector2 to, float cellSize)
        {
            float s = pl.Scale > 0f ? pl.Scale : 1f, rad = pl.Yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad), least = float.MaxValue;
            int steps = from == to ? 0 : 20;
            for (int k = 0; k <= steps; k++)
            {
                Vector2 v = ((steps == 0 ? from : Vector2.Lerp(from, to, k / (float)steps)) - pl.Cell) * cellSize;
                float x = v.x * cos - v.y * sin, z = v.y * cos + v.x * sin;
                float dx = Mathf.Max(0f, Mathf.Max(box.Min.x * s - x, x - box.Max.x * s)), dz = Mathf.Max(0f, Mathf.Max(box.Min.z * s - z, z - box.Max.z * s));
                least = Mathf.Min(least, Mathf.Sqrt(dx * dx + dz * dz));
            }
            return least;
        }

        /// <summary>The cells one can walk to from a cell, not through <paramref name="taken"/> ones nor along <paramref name="narrow"/> ways.</summary>
        private static HashSet<int> Walk(TileGrid g, int from, HashSet<int> taken, HashSet<int> narrow)
        {
            var seen = new HashSet<int> { from };
            var next = new Queue<int>(seen);
            while (next.Count > 0)
            {
                int c = next.Dequeue();
                for (int dir = 0; dir < 4; dir++)
                {
                    int n = g.Neighbor(c, dir);
                    if (n >= 0 && g.IsWalkable(n) && !taken.Contains(n) && !narrow.Contains(c * 4 + dir) && seen.Add(n))
                        next.Enqueue(n);
                }
            }
            return seen;
        }

        /// <summary>Cells of straight wall beside a door, on one side of it, as seen from its room.</summary>
        private static int WallBeside(TileGrid g, int door, int inside, int into, int step)
        {
            int n = 0, back = (into + 2) % 4, area = g.Area[inside];
            for (int c = g.Neighbor(inside, step); c >= 0 && g.Area[c] == area && g.IsWalkable(c); c = g.Neighbor(c, step))
            {
                int wall = g.Neighbor(c, back);
                if (wall >= 0 && wall == g.DoorTwin(door))
                    continue;
                if (wall >= 0 && g.IsWalkable(wall))
                    break;
                n++;
            }
            return n;
        }
    }
}
#endif
