#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests (Window > General > Test Runner) for the ways through a dungeon: wide enough for broad mobs in every
    /// kind of dungeon, with everything that stands about in them, free for players up to whatever they use, and closed over
    /// their whole width by what closes them.
    /// </summary>
    public class DungeonPassageTests
    {
        private struct Made
        {
            public DungeonLayout Layout;
            public CompiledProfile Profile;
            public DungeonType Type;
            public string Label;
        }

        private static readonly object Making = new object();
        private static List<Made> made;

        private static List<Made> Dungeons()
        {
            lock (Making)
            {
                if (made != null)
                    return made;
                var all = new List<Made>();
                foreach (DungeonType type in System.Enum.GetValues(typeof(DungeonType)))
                {
                    CompiledProfile p = Compiled(type);
                    for (int s = 1; s <= 2; s++)
                        all.Add(Make(type, p, s * 6101 + (int)type, s == 2 ? SizeClass.Large : SizeClass.Medium));
                }
                return made = all;
            }
        }

        private static CompiledProfile Compiled(DungeonType type)
        {
            var profile = ScriptableObject.CreateInstance<DungeonProfile>();
            DungeonTypes.Apply(profile, type);
            CompiledProfile p = CompiledProfile.Compile(profile);
            Object.DestroyImmediate(profile);
            return p;
        }

        private static Made Make(DungeonType type, CompiledProfile p, int seed, SizeClass size) => new Made
        {
            Layout = DungeonPipeline.CreateDefault().Generate(new DungeonRequest { seed = seed, size = size }, p), Profile = p, Type = type, Label = $"{type} seed {seed}",
        };

        [OneTimeTearDown]
        public void Forget() => made = null;

        [Test]
        public void BroadMobsGetToEveryRoom()
        {
            // Half the width of what must get through (meters): a mob as broad as a wardrobe.
            const float half = 0.75f;
            int rooms = 0, reached = 0;
            foreach (Made d in Dungeons())
            {
                int here = 0, got = 0;
                foreach (FloorLayout f in d.Layout.Floors)
                {
                    int all = f.Areas.FindAll(a => a.Cells.Count > 0).Count, seen = RoomsReached(d, f, half, 3);
                    if (seen < all)
                        seen = RoomsReached(d, f, half, 6);   // (a gap can lie between two points that are far apart)
                    here += all;
                    got += seen;
                }
                Assert.GreaterOrEqual(got, here * 0.95f, $"{d.Label}: a mob {half * 2f} m wide only gets to {got} of {here} rooms");
                rooms += here;
                reached += got;
            }
            Assert.GreaterOrEqual(reached, rooms * 0.99f, $"a mob {half * 2f} m wide only gets to {reached} of {rooms} rooms");
        }

        [Test]
        public void PlayersGetToEveryRoomAndAllTheyUse()
        {
            // Half the width of the package's player with the skin of its Character Controller, and how near one must be able to
            // get to things: a shelf's range is the shortest (meters).
            const float half = 0.58f, arm = 2f;
            const int per = 5;
            int things = 0, shelves = 0;
            // (Towns and ruins have the narrowest lanes and nooks.)
            var all = new List<Made>(Dungeons());
            foreach (DungeonType type in new[] { DungeonType.OvergrownRuins, DungeonType.Undercity })
            {
                CompiledProfile p = Compiled(type);
                for (int s = 1; s <= 10; s++)
                    all.Add(Make(type, p, s * 7907 + 131 * (int)type, (SizeClass)(s % 3)));
            }
            foreach (Made d in all)
                foreach (FloorLayout f in d.Layout.Floors)
                {
                    bool[] walked = Walk(d.Layout, d.Profile, f, half, per, out int w);
                    int[] open = f.Flood(f.ArrivalCell);
                    foreach (Area a in f.Areas)
                        Assert.IsTrue(!a.Cells.Exists(c => open[c] >= 0) || a.Cells.Exists(c => Reached(f.Grid, walked, w, per, c)), $"{d.Label}: floor {f.Index}: no player gets to {a}");
                    foreach (Placement pl in d.Layout.Placements)
                    {
                        bool prop = pl.Table == PlacementTable.Props && pl.Entry >= 0, books = prop && d.Profile.Props[pl.Entry].Books;
                        if (pl.Floor != f.Index || open[f.Grid.Index(Vector2Int.FloorToInt(pl.Cell))] < 0 || !(books || pl.Kind == PlacementKind.Loot ||
                            pl.Kind == PlacementKind.Key || pl.Kind == PlacementKind.Lever || pl.Kind == PlacementKind.Switch || pl.Kind == PlacementKind.Teleporter ||
                            pl.Kind == PlacementKind.Interactable || pl.Kind == PlacementKind.PointOfInterest || pl.Kind == PlacementKind.ExitPortal))
                            continue;
                        PropBox box = prop ? d.Profile.Props[pl.Entry].Box : pl.Table == PlacementTable.Loot ? d.Profile.Loot[pl.Entry].Box : new PropBox(0f, 0f, 0f, 1f, 0f, 0f, PropBody.Flat);
                        Assert.IsTrue(Near(box, pl, d.Layout.CellSize, arm, walked, w, per), $"{d.Label}: floor {f.Index}: {(prop ? d.Profile.Props[pl.Entry].Name : pl.Kind.ToString())} at {pl.Cell} is out of reach");
                        things++;
                        shelves += books ? 1 : 0;
                    }
                }
            Assert.Greater(things, 1000, "things players use");
            Assert.Greater(shelves, 200, "shelves with books");
        }

        [Test]
        public void DoorwaysAreTwoCellsWide()
        {
            int wide = 0, single = 0;
            foreach (Made d in Dungeons())
                foreach (FloorLayout f in d.Layout.Floors)
                    for (int i = 0; i < f.Grid.Count; i++)
                        if (f.Grid.Type[i] == CellType.Door && !f.Grid.Has(i, CellFlags.Prefab))
                        {
                            if (f.Grid.DoorTwin(i) >= 0)
                                wide++;
                            else
                                single++;
                        }
            Assert.LessOrEqual(single, wide * 0.01f, $"{single} doorways of one cell, {wide / 2} of two");
        }

        [Test]
        public void PassagesAsNarrowAsAskedForStillWork()
        {
            var profile = ScriptableObject.CreateInstance<DungeonProfile>();
            profile.connections.minPassageWidth = 1f;
            profile.connections.corridorWidth = new IntRange(1, 2);
            profile.population.clearWay = 0f;
            CompiledProfile p = CompiledProfile.Compile(profile);
            Object.DestroyImmediate(profile);
            int single = 0;
            for (int s = 1; s <= 4; s++)
            {
                DungeonLayout layout = DungeonPipeline.CreateDefault().Generate(new DungeonRequest { seed = s * 311 }, p);
                foreach (FloorLayout f in layout.Floors)
                {
                    int[] steps = f.Flood(f.ArrivalCell);
                    foreach (Area a in f.Areas)
                        if (a.Cells.Count > 0)
                            Assert.GreaterOrEqual(steps[a.CenterCell], 0, $"seed {s * 311}: room {a.Id} is cut off");
                    for (int i = 0; i < f.Grid.Count; i++)
                        single += f.Grid.Type[i] == CellType.Door && f.Grid.DoorTwin(i) < 0 ? 1 : 0;
                }
            }
            Assert.Greater(single, 0, "no single doors although narrow passages were asked for");
        }

        [Test]
        public void WhatClosesAPassageClosesAllOfIt()
        {
            int shortcuts = 0, walls = 0, gates = 0;
            foreach (Made d in Dungeons())
            {
                var closed = new Dictionary<(int floor, int cell), (PlacementKind kind, int link)>();
                foreach (Placement pl in d.Layout.Placements)
                    if (pl.Kind == PlacementKind.Gate || pl.Kind == PlacementKind.LockedDoor || pl.Kind == PlacementKind.Shortcut || pl.Kind == PlacementKind.ShiftingWall)
                        closed[(pl.Floor, d.Layout.Floors[pl.Floor].Grid.Index(Vector2Int.FloorToInt(pl.Cell)))] = (pl.Kind, pl.Link);
                var across = new List<int>();
                var gated = new HashSet<(int floor, int area)>();
                foreach (Placement pl in d.Layout.Placements)
                {
                    if (!closed.TryGetValue((pl.Floor, d.Layout.Floors[pl.Floor].Grid.Index(Vector2Int.FloorToInt(pl.Cell))), out var mine) || mine.kind != pl.Kind)
                        continue;
                    TileGrid g = d.Layout.Floors[pl.Floor].Grid;
                    int cell = g.Index(Vector2Int.FloorToInt(pl.Cell));
                    shortcuts += pl.Kind == PlacementKind.Shortcut ? 1 : 0;
                    walls += pl.Kind == PlacementKind.ShiftingWall ? 1 : 0;
                    if (pl.Kind == PlacementKind.Gate)
                    {
                        gates++;
                        if (gated.Add((pl.Floor, pl.Link)))
                            AssertShut(d, pl.Floor, pl.Link, closed);
                        continue;
                    }
                    int twin = g.DoorTwin(cell);
                    if (twin >= 0)
                        Assert.IsTrue(closed.TryGetValue((pl.Floor, twin), out var other) && other == mine, $"{d.Label}: the other half of the {pl.Kind} at {pl.Cell} stays open");
                    if (pl.Kind != PlacementKind.ShiftingWall)
                        continue;
                    Assert.IsTrue(g.Across(cell, 6, across, Dir4Util.FromYaw(pl.Yaw)), $"{d.Label}: the shifting wall at {pl.Cell} doesn't stand between walls");
                    foreach (int c in across)
                        Assert.IsTrue(closed.TryGetValue((pl.Floor, c), out var beside) && beside == mine, $"{d.Label}: one can walk round the shifting wall at {pl.Cell}");
                }
            }
            Assert.Greater(gates, 0, "no gates at all");
            Assert.Greater(shortcuts, 0, "no shortcuts at all");
            Assert.Greater(walls, 0, "no shifting walls at all");
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Has somebody walked (see <see cref="Walk"/>) nearer to a thing than <paramref name="arm"/> meters?</summary>
        private static bool Near(in PropBox box, in Placement pl, float cs, float arm, bool[] walked, int w, int per)
        {
            float s = pl.Scale > 0f ? pl.Scale : 1f, rad = pl.Yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
            float far = arm / cs + new Vector2(Mathf.Max(-box.Min.x, box.Max.x), Mathf.Max(-box.Min.z, box.Max.z)).magnitude * s / cs;
            int h = walked.Length / w;
            for (int y = Mathf.Max(0, Mathf.CeilToInt((pl.Cell.y - far) * per)); y <= Mathf.Min(h - 1, (pl.Cell.y + far) * per); y++)
                for (int x = Mathf.Max(0, Mathf.CeilToInt((pl.Cell.x - far) * per)); x <= Mathf.Min(w - 1, (pl.Cell.x + far) * per); x++)
                {
                    if (!walked[x + y * w])
                        continue;
                    Vector2 v = (new Vector2(x, y) / per - pl.Cell) * cs;
                    float ax = v.x * cos - v.y * sin, az = v.y * cos + v.x * sin;
                    float dx = Mathf.Max(0f, Mathf.Max(box.Min.x * s - ax, ax - box.Max.x * s)), dz = Mathf.Max(0f, Mathf.Max(box.Min.z * s - az, az - box.Max.z * s));
                    if (dx * dx + dz * dz < arm * arm)
                        return true;
                }
            return false;
        }

        /// <summary>With its gates closed, nobody gets out of a room (or into it).</summary>
        private static void AssertShut(Made d, int floor, int area, Dictionary<(int floor, int cell), (PlacementKind kind, int link)> closed)
        {
            FloorLayout f = d.Layout.Floors[floor];
            TileGrid g = f.Grid;
            bool Gate(int c) => closed.TryGetValue((floor, c), out var there) && there.kind == PlacementKind.Gate && there.link == area;
            foreach (int c in f.Areas[area].Cells)
            {
                if (Gate(c))
                    continue;
                for (int side = 0; side < 4; side++)
                {
                    int nb = g.Neighbor(c, side);
                    if (nb >= 0 && g.IsWalkable(nb) && g.Area[nb] != area)
                        Assert.IsTrue(Gate(nb), $"{d.Label}: floor {floor}: one can leave the locked {f.Areas[area].Role} room {area} at {g.Center(c)}");
                }
            }
        }

        /// <summary>The rooms of a floor a body gets to (see <see cref="Walk"/>).</summary>
        private static int RoomsReached(Made d, FloorLayout f, float half, int per)
        {
            bool[] walked = Walk(d.Layout, d.Profile, f, half, per, out int w);
            return f.Areas.FindAll(a => a.Cells.Exists(c => Reached(f.Grid, walked, w, per, c))).Count;
        }

        internal static bool Reached(TileGrid g, bool[] walked, int w, int per, int cell)
        {
            for (int j = 0; j <= per; j++)
                for (int i = 0; i <= per; i++)
                    if (walked[g.X(cell) * per + i + (g.Y(cell) * per + j) * w])
                        return true;
            return false;
        }

        /// <summary>
        /// Everywhere the middle of a body can be that keeps half its width from every wall and everything solid, beginning
        /// in the room players arrive in and using jumps. Looked at are <paramref name="per"/> points to a cell, each way.
        /// </summary>
        internal static bool[] Walk(DungeonLayout layout, CompiledProfile profile, FloorLayout f, float half, int per, out int width)
        {
            TileGrid g = f.Grid;
            float cs = layout.CellSize, r = half / cs - 0.01f;
            int w = g.Width * per + 1, h = g.Height * per + 1;
            width = w;
            var free = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    free[x + y * w] = Room(g, x / (float)per, y / (float)per, r);
            foreach (Placement pl in layout.Placements)
            {
                bool chest = pl.Table == PlacementTable.Loot;
                if (pl.Floor != f.Index || pl.Entry < 0 || (!chest && pl.Table != PlacementTable.Props))
                    continue;
                PropBox box = chest ? profile.Loot[pl.Entry].Box : profile.Props[pl.Entry].Box;
                float s = pl.Scale > 0f ? pl.Scale : 1f, rad = pl.Yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
                if (box.Body != PropBody.Solid || box.Max.y * s < 0.3f || (!chest && profile.Props[pl.Entry].HeightOffset >= 0.5f))
                    continue;
                float far = new Vector2(Mathf.Max(-box.Min.x, box.Max.x), Mathf.Max(-box.Min.z, box.Max.z)).magnitude * s / cs + r;
                for (int y = Mathf.Max(0, Mathf.FloorToInt((pl.Cell.y - far) * per)); y <= Mathf.Min(h - 1, (pl.Cell.y + far) * per); y++)
                    for (int x = Mathf.Max(0, Mathf.FloorToInt((pl.Cell.x - far) * per)); x <= Mathf.Min(w - 1, (pl.Cell.x + far) * per); x++)
                    {
                        Vector2 v = (new Vector2(x / (float)per, y / (float)per) - pl.Cell) * cs;
                        float ax = v.x * cos - v.y * sin, az = v.y * cos + v.x * sin;
                        float dx = Mathf.Max(0f, Mathf.Max(box.Min.x * s - ax, ax - box.Max.x * s)), dz = Mathf.Max(0f, Mathf.Max(box.Min.z * s - az, az - box.Max.z * s));
                        if (dx * dx + dz * dz < r * r * cs * cs)
                            free[x + y * w] = false;
                    }
            }

            var walked = new bool[w * h];
            var queue = new Queue<int>();
            void From(int area)
            {
                foreach (int c in f.Areas[area].Cells)
                    for (int j = 0; j <= per; j++)
                        for (int i = 0; i <= per; i++)
                            Go(g.X(c) * per + i, g.Y(c) * per + j);
            }
            void Go(int x, int y)
            {
                if (x < 0 || y < 0 || x >= w || y >= h || !free[x + y * w] || walked[x + y * w])
                    return;
                walked[x + y * w] = true;
                queue.Enqueue(x + y * w);
            }
            if (g.Area[f.ArrivalCell] >= 0)
                From(g.Area[f.ArrivalCell]);
            else
                Go(g.X(f.ArrivalCell) * per + 1, g.Y(f.ArrivalCell) * per + 1);
            var used = new HashSet<int>();
            for (bool more = true; more;)
            {
                while (queue.Count > 0)
                {
                    int k = queue.Dequeue(), x = k % w, y = k / w;
                    Go(x + 1, y);
                    Go(x - 1, y);
                    Go(x, y + 1);
                    Go(x, y - 1);
                }
                more = false;
                foreach (Connection c in f.Connections)
                {
                    if (!c.Kind.IsJump() || c.Failed || c.A < 0 || c.B < 0 || used.Contains(c.Id) || (!Been(c.A) && !Been(c.B)))
                        continue;
                    used.Add(c.Id);
                    From(c.A);
                    From(c.B);
                    more = true;
                }
            }
            return walked;

            bool Been(int area)
            {
                foreach (int c in f.Areas[area].Cells)
                    if (Reached(g, walked, w, per, c))
                        return true;
                return false;
            }
        }

        private static bool Room(TileGrid g, float x, float y, float r)
        {
            for (int cy = Mathf.FloorToInt(y - r); cy <= Mathf.FloorToInt(y + r); cy++)
                for (int cx = Mathf.FloorToInt(x - r); cx <= Mathf.FloorToInt(x + r); cx++)
                {
                    if (g.InBounds(cx, cy) && g.IsWalkable(g.Index(cx, cy)))
                        continue;
                    float dx = Mathf.Max(0f, Mathf.Max(cx - x, x - cx - 1f)), dy = Mathf.Max(0f, Mathf.Max(cy - y, y - cy - 1f));
                    if (dx * dx + dy * dy < r * r)
                        return false;
                }
            return true;
        }
    }
}
#endif
