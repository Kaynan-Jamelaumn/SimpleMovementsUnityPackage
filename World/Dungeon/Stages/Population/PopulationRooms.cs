using System.Collections.Generic;
using ProceduralCommon;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// More of the population stage (part of <see cref="FloorPopulator"/>): teleport pads, magic paintings and moving
    /// platforms on their connections; pit fights (waves at the gates, a champion last); sleeping barracks; nests; the
    /// rewards of blood and cursed altars; the wine cellar's hidden lever and barrel stash; gas chambers and their valves;
    /// shifting walls that reshuffle a floor's loops; a roaming mini-boss; tripwires that fire arrows down corridors.
    /// Random choices use the "Features" stream (the rest of the population is unchanged by them).
    /// </summary>
    internal sealed partial class FloorPopulator
    {
        /// <summary>A placement id unique in the dungeon (pairs altars with their rewards).</summary>
        private int UniqueId(int localIndex) => floor.Index * 100000 + localIndex + 1;

        // ------------------------------------------------------------------ crossings (before anything else)

        /// <summary>Pads and paintings on portal connections, platforms on moving-platform connections.</summary>
        private void ReserveCrossings()
        {
            foreach (Connection c in floor.Connections)
            {
                if (c.Failed || !c.Kind.IsJump() || c.DoorA < 0 || c.DoorB < 0)
                    continue;
                KeepOpen(c.DoorA);
                KeepOpen(c.DoorB);
                if (c.Kind == ConnectionKind.Portal)
                {
                    // (Paintings need a wall at both ends: on an island over the void there are pads.)
                    bool painting = (floor.Areas[c.A].Role == AreaRole.Gallery || floor.Areas[c.B].Role == AreaRole.Gallery) && WallSide(c.DoorA) >= 0 && WallSide(c.DoorB) >= 0;
                    int pair = floor.Index * 10000 + c.Id + 1;
                    AddPad(c.DoorA, pair, painting);
                    AddPad(c.DoorB, pair, painting);
                }
                else if (c.Track.Count > 0)
                {
                    int first = c.Track[0];
                    int index = Add(PlacementKind.MovingPlatform, PlacementTable.None, -1, c.DoorA, CellPos(first),
                        YawTowards(CellPos(c.DoorA), CellPos(c.DoorB)), 0f, -1, 1f, 0, 0.6f);
                    Placement pl = placements[index];
                    pl.Link = c.Id;
                    pl.Area = g.Area[c.DoorA];
                    placements[index] = pl;
                    g.Set(c.DoorB, CellFlags.Occupied);
                }
            }
        }

        /// <summary>Nothing may stand in the way to a cell: one gets on a platform there, or through a portal.</summary>
        private void KeepOpen(int cell) => ways.MustReach(CellPos(cell), 0.5f, 1.2f);

        private void AddPad(int cell, int pair, bool painting)
        {
            Vector2 pos = CellPos(cell);
            float yaw = 0f, lift = 0f;
            // A painting hangs on the wall, facing into the room.
            if (painting && !ByTheWall(cell, new Piece(p.PaintingBox, 1f, 0f, DungeonPrimitive.MagicPainting), null, false, out pos, out yaw, out lift))
                OnSide(cell, WallSide(cell), p.PaintingBox, 1.5f, out pos, out yaw);
            int index = Add(PlacementKind.Teleporter, PlacementTable.None, painting ? 1 : 0, cell, pos, yaw, lift, -1, 1f, 0, 1f);
            Placement pl = placements[index];
            pl.Link = pair;
            placements[index] = pl;
        }

        // ------------------------------------------------------------------ pit fights and barracks

        /// <summary>
        /// A pit fight: the packs become waves that come out at the arena's gates, and its champion - the toughest mob
        /// allowed, bigger and stronger - comes with the last wave.
        /// </summary>
        private void PitFight(Area area, int first)
        {
            int waves = Mathf.Max(1, MakeWaves(first, M.pitFightWaves));
            List<int> gates = NearWaysIn(area, 3);

            // The champion.
            EncounterInfo champion = null;
            foreach (EncounterInfo e in p.Encounters)
                if (EncounterAllowed(e, area, false) && (champion == null || e.Cost > champion.Cost))
                    champion = e;
            if (champion != null && !Full)
            {
                int best = -1;
                foreach (int c in area.Cells)
                    if (!Blocked(c) && !NearDoor(c) && (best < 0 || wall[c] > wall[best]))
                        best = c;
                if (best >= 0)
                {
                    Vector2 pos = CellPos(best);
                    int group = nextGroup++;
                    int index = Add(PlacementKind.Mob, PlacementTable.Encounters, champion.Index, best, pos,
                        Features.Range(0f, 360f), 0f, group, M.championScale, champion.Tier + M.eliteTierBonus + 1, 1.8f);
                    Placement pl = placements[index];
                    pl.Elite = true;
                    pl.Order = MobOrder.Champion;
                    placements[index] = pl;
                    SetDormant(index, waves);
                }
            }

            // The waves step out at the gates.
            if (gates.Count == 0)
                return;
            for (int i = first; i < placements.Count; i++)
            {
                Placement pl = placements[i];
                if (pl.Kind != PlacementKind.Mob || pl.Area != area.Id || !pl.Dormant || pl.Order == MobOrder.Champion)
                    continue;
                int cell = gates[Features.Range(0, gates.Count)];
                pl.Cell = CellPos(cell) + new Vector2(Features.Range(-0.3f, 0.3f), Features.Range(-0.3f, 0.3f));
                pl.Height = g.FloorHeight[cell];
                pl.Yaw = YawTowards(pl.Cell, area.Center);
                placements[i] = pl;
            }
        }

        /// <summary>Free cells of an area within <paramref name="range"/> cells of its ways in.</summary>
        private List<int> NearWaysIn(Area area, int range)
        {
            var ways = WaysIn(area.Cells);
            var list = new List<int>();
            foreach (int c in area.Cells)
            {
                if (Blocked(c) || NearDoor(c) || wall[c] < 1f)
                    continue;
                Vector2 pc = CellPos(c);
                foreach (int w in ways)
                    if (Mathf.Max(Mathf.Abs(pc.x - CellPos(w).x), Mathf.Abs(pc.y - CellPos(w).y)) <= range)
                    {
                        list.Add(c);
                        break;
                    }
            }
            return list;
        }

        /// <summary>Most of a barracks' soldiers are asleep: sneak past them.</summary>
        private void PutToSleep(int first)
        {
            for (int i = first; i < placements.Count; i++)
            {
                Placement pl = placements[i];
                if (pl.Kind != PlacementKind.Mob || !Features.Chance(M.sleeperShare))
                    continue;
                pl.Order = MobOrder.Sleep;
                placements[i] = pl;
            }
        }

        // ------------------------------------------------------------------ special rooms

        /// <summary>Nests, the wine cellar's lever and stash, gas chambers: before the props, so the furniture fits round them.</summary>
        private void PlaceRoomFixtures()
        {
            foreach (Area area in floor.Areas)
            {
                if (area.AnchorIndex >= 0 || Full)
                    continue;
                switch (area.Role)
                {
                    case AreaRole.Nest: PlaceNests(area); break;
                    case AreaRole.WineCellar: CellarLever(area); break;
                    case AreaRole.GasChamber: GasChamber(area); break;
                }
            }
        }

        /// <summary>The rewards of blood and cursed altars (after the props: the altars are props).</summary>
        private void PlaceRoomMechanics()
        {
            // Every room that got such an altar - a full placement budget doesn't leave an altar without its reward.
            foreach (Area area in floor.Areas)
                if (area.Cells.Count > 0)
                    AltarRewards(area);
        }

        /// <summary>Nests that keep spawning the cheapest mob allowed here until destroyed.</summary>
        private void PlaceNests(Area area)
        {
            EncounterInfo spawn = null;
            foreach (EncounterInfo e in p.Encounters)
                if (EncounterAllowed(e, area, false) && (spawn == null || e.Cost < spawn.Cost))
                    spawn = e;
            if (spawn == null)
                return;
            int count = Mathf.Max(1, M.nestsPerRoom.Random(Features));
            var cells = new List<int>(area.Cells);
            Features.Shuffle(cells);
            var chosen = new List<Vector2>();
            RoomFrame frame = FrameOf(area);
            var what = new Piece(p.NestBox, 1f, 0f, DungeonPrimitive.Nest);
            // With room around them; the only one of a narrow or crowded room where it just fits (in a cave: on its wall).
            for (int pass = 0; pass < 2 && chosen.Count == 0; pass++)
                foreach (int c in cells)
                {
                    if (chosen.Count >= (pass == 0 ? count : 1) || Full)
                        break;
                    if (Blocked(c) || NearDoor(c) || wall[c] < (pass == 0 ? 1.5f : 1f))
                        continue;
                    Vector2 pos = CellPos(c);
                    bool clear = !occupied.AnyWithin(pos, pass == 0 ? 1.5f : 0.8f);
                    foreach (Vector2 o in chosen)
                        clear &= (o - pos).sqrMagnitude >= 16f;
                    if (!clear)
                        continue;
                    // Nobody has to break a nest to get past it.
                    float yaw = Features.Range(0f, 360f), lift = 0f;
                    if (frame != null)
                    {
                        if (!frame.Fits(ThingAt(what.Box, pos, Mathf.Round(yaw / 90f) * 90f, 1f, 0f)))
                            continue;
                    }
                    else if (pass == 1 && ByTheWall(c, what, null, false, out Vector2 beside, out float facing, out lift))
                    {
                        pos = beside;
                        yaw = facing;
                    }
                    else
                    {
                        if (!StandsFree(what, pos, yaw, 0f, out float ground) || !KeepsWay(what, pos, yaw))
                            continue;
                        lift = ground - g.FloorHeight[c];
                    }
                    Add(PlacementKind.Nest, PlacementTable.Encounters, spawn.Index, c, pos, yaw, lift, -1, 1f, spawn.Tier, 1.4f);
                    if (frame == null)
                        Stood(what, pos, yaw);
                    chosen.Add(pos);
                }
        }

        /// <summary>Each blood / cursed altar gets a hidden reward next to it, revealed when the altar's price is paid.</summary>
        private void AltarRewards(Area area)
        {
            int count = placements.Count;
            for (int i = 0; i < count; i++)
            {
                Placement altar = placements[i];
                if (altar.Area != area.Id || altar.Table != PlacementTable.Props || altar.Entry < 0 || altar.Entry >= p.Props.Count)
                    continue;
                DungeonPrimitive kind = p.Props[altar.Entry].Placeholder;
                if (kind != DungeonPrimitive.BloodAltar && kind != DungeonPrimitive.CursedAltar)
                    continue;
                LootInfo entry = PickLoot(area, kind == DungeonPrimitive.CursedAltar ? 2 : 1);
                if (entry == null)
                    continue;
                // Close in front of the altar where it is in nobody's way: a spot with room around it, else (a crowded room) one
                // that touches nothing, else any free cell - an altar is never left with nothing to give.
                int best = -1;
                Vector2 front = altar.Cell + new Vector2(Mathf.Sin(altar.Yaw * Mathf.Deg2Rad), Mathf.Cos(altar.Yaw * Mathf.Deg2Rad)) * 1.6f;
                for (int pass = 0; pass < 3 && best < 0; pass++)
                {
                    float clearance = pass == 0 ? 0.9f : 0.2f;
                    float bestDist = float.MaxValue;
                    foreach (int c in area.Cells)
                    {
                        if (Blocked(c) || NearDoor(c))
                            continue;
                        float d = (CellPos(c) - front).sqrMagnitude;
                        if (d < bestDist && (pass == 2 || (!occupied.AnyWithin(CellPos(c), clearance) && ChestFits(entry, c, YawTowards(CellPos(c), altar.Cell)))))
                        {
                            bestDist = d;
                            best = c;
                        }
                    }
                }
                // (No link without a reward: the altar then says it has nothing to offer and takes nothing.)
                if (best < 0)
                    continue;
                altar.Link = UniqueId(i);
                placements[i] = altar;
                int index = AddChest(entry, best, YawTowards(CellPos(best), altar.Cell));
                Placement reward = placements[index];
                reward.Link = altar.Link;
                placements[index] = reward;
            }
        }

        /// <summary>Can a chest stand in the middle of a cell: does it fit, leave every way open, and can players walk up to it?</summary>
        private bool ChestFits(LootInfo entry, int cell, float yaw)
        {
            Vector2 pos = CellPos(cell);
            if (!AtHand(entry.Box, pos, yaw, 1f))
                return false;
            RoomFrame frame = FrameOf(floor.Areas[g.Area[cell]]);
            return frame != null ? frame.Fits(ThingAt(entry.Box, pos, yaw, 1f, 0f)) : KeepsWay(new Piece(entry.Box, 1f, 0f, entry.Placeholder), pos, yaw);
        }

        /// <summary>Puts a chest there that is hidden until something reveals it. Returns its index.</summary>
        private int AddChest(LootInfo entry, int cell, float yaw)
        {
            Vector2 pos = CellPos(cell);
            int index = Add(PlacementKind.Loot, PlacementTable.Loot, entry.Index, cell, pos, yaw, 0f, -1, 1f, entry.Tier, 0.8f);
            if (FrameOf(floor.Areas[g.Area[cell]]) == null)
                Stood(new Piece(entry.Box, 1f, 0f, entry.Placeholder), pos, yaw);
            SetDormant(index, 0);
            return index;
        }

        /// <summary>The wine cellar: a hidden lever that opens the secret door to its hidden room, and a stash in a barrel.</summary>
        private void CellarLever(Area area)
        {
            foreach (int id in area.Connections)
            {
                Connection c = floor.Connections[id];
                if (c.Failed || c.Kind != ConnectionKind.Secret)
                    continue;
                int door = c.DoorA >= 0 && g.Has(c.DoorA, CellFlags.Secret) ? c.DoorA : (c.DoorB >= 0 && g.Has(c.DoorB, CellFlags.Secret) ? c.DoorB : -1);
                if (door < 0)
                    continue;
                var hash = new SpatialHash2D<int>(2f);
                hash.Add(CellPos(door), 0, 3f);   // not right next to the door it opens
                float lift = LeverHeight;
                if (!LeverSpot(area, null, CellPos(door), 4f, out int cell, out Vector2 pos, out float yaw) &&
                    !LeverSpot(area, null, CellPos(door), 1.5f, out cell, out pos, out yaw) &&
                    !FindSpot(area.Cells, PropPlacement.WallAdjacent, Lever, hash, 3f, 0f, out cell, out pos, out yaw, out lift))
                    continue;
                int index = Add(PlacementKind.Lever, PlacementTable.None, 0, cell, pos, yaw, lift, -1, 1f, 0, 0.6f);
                Placement pl = placements[index];
                pl.Link = door;
                placements[index] = pl;
                break;
            }
            // One barrel hides a stash (the barrels that are broken may find it).
            LootInfo entry = PickLoot(area, 1);
            RoomFrame frame = FrameOf(area);
            int stash = -1;
            Vector2 spos = default;
            float syaw = 0f, slift = 0f;
            if (entry != null && ((frame != null && LootSpot(entry, frame, false, null, out stash, out spos, out syaw)) ||
                                  FindSpot(area.Cells, PropPlacement.Corner, new Piece(entry.Box, 1f, 0f, entry.Placeholder, used: true), loot, 2f, 0f, out stash, out spos, out syaw, out slift)))
            {
                int index = Add(PlacementKind.Loot, PlacementTable.Loot, entry.Index, stash, spos, syaw, slift, -1, 1f, entry.Tier, 0.8f);
                SetDormant(index, 0);
                Placement pl = placements[index];
                pl.Link = PlacementLinks.BarrelStash;
                placements[index] = pl;
            }
        }

        /// <summary>A gas chamber: the room-wide poison cycle, and the valve that shuts it (at the far end).</summary>
        private void GasChamber(Area area)
        {
            placements.Add(new Placement
            {
                Kind = PlacementKind.AreaEffect,
                Table = PlacementTable.None,
                Entry = -1,
                Floor = floor.Index,
                Area = area.Id,
                Cell = area.Center,
                Height = area.CenterCell >= 0 ? g.FloorHeight[area.CenterCell] : 0f,
                Group = -1,
                Scale = 1f,
                Link = (int)AreaEffectKind.PoisonGas,
            });
            var none = new SpatialHash2D<int>(2f);
            List<int> far = FarEnd(area);
            // On a wall at the far end with room around it; in a crowded room, any free cell against a wall.
            float lift = LeverHeight;
            bool onWall = LeverSpot(area, far, default, 0f, out int cell, out Vector2 pos, out float yaw) ||
                          LeverSpot(area, null, default, 0f, out cell, out pos, out yaw) ||
                          FindSpot(far, PropPlacement.WallAdjacent, Lever, none, 0f, 0f, out cell, out pos, out yaw, out lift) ||
                          FindSpot(area.Cells, PropPlacement.WallAdjacent, Lever, none, 0f, 0f, out cell, out pos, out yaw, out lift);
            if (!onWall)
            {
                lift = LeverHeight;
                onWall = WallSpot(far, out cell, out pos, out yaw) || WallSpot(area.Cells, out cell, out pos, out yaw);
            }
            // A room without walls (an island over the void): the valve stands on a post (Tier 1 tells the builder).
            if (onWall || PostSpot(area, far, out cell, out pos, out yaw) || PostSpot(area, area.Cells, out cell, out pos, out yaw))
            {
                int index = Add(PlacementKind.Lever, PlacementTable.None, 1, cell, pos, yaw, lift, -1, 1f, onWall ? 0 : 1, 0.6f);
                Placement pl = placements[index];
                pl.Link = area.Id;
                placements[index] = pl;
            }
        }

        /// <summary>
        /// A free cell against a wall for something the room can't do without (a valve): unlike <see cref="FindSpot"/> it
        /// asks for no room around it. The first of <paramref name="cells"/> that fits.
        /// </summary>
        private bool WallSpot(List<int> cells, out int cell, out Vector2 pos, out float yaw)
        {
            cell = -1;
            pos = default;
            yaw = 0f;
            foreach (int c in cells)
            {
                if (Blocked(c) || g.Type[c] == CellType.Door)
                    continue;
                int side = WallSide(c);
                if (side < 0)
                    continue;
                cell = c;
                OnSide(c, side, LeverBox, LeverHeight, out pos, out yaw);
                return true;
            }
            return false;
        }

        /// <summary>On the wall right beside a cell's middle, whatever that wall is like (in its middle without a wall).</summary>
        private void OnSide(int cell, int side, in PropBox box, float height, out Vector2 pos, out float yaw)
        {
            pos = CellPos(cell);
            yaw = 0f;
            if (side < 0)
                return;
            float distance = Rock.At(cell, (Dir4)side, height) - (Mathf.Clamp(box.Back, 0f, 0.4f) + 0.01f) / Cs;
            pos += (Vector2)((Dir4)side).Delta() * Mathf.Clamp(distance, 0f, 0.49f);
            yaw = ((Dir4)side).Opposite().Yaw();
        }

        /// <summary>A free cell for something that stands by itself, facing the middle of the room. The first of <paramref name="cells"/> that fits.</summary>
        private bool PostSpot(Area area, List<int> cells, out int cell, out Vector2 pos, out float yaw)
        {
            cell = -1;
            pos = default;
            yaw = 0f;
            foreach (int c in cells)
            {
                if (Blocked(c) || NearDoor(c))
                    continue;
                cell = c;
                pos = CellPos(c);
                yaw = YawTowards(pos, area.Center);
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ shifting walls

        /// <summary>
        /// Some of a floor's loops get a wall that rises and sinks: every few minutes the floor reshuffles which of them
        /// are shut (at run time, always keeping every area reachable). Only clean passages (touching no third area).
        /// </summary>
        private void PlaceShiftingWalls()
        {
            if (!Features.Chance(M.shiftingChance))
                return;
            var options = new List<(Connection c, List<int> cells, Dir4 along)>();
            var row = new List<int>();
            foreach (Connection c in floor.Connections)
            {
                if (!c.IsLoop || c.OnMainPath || c.Failed || c.IsRepair || c.Cells.Count == 0)
                    continue;
                if (c.Kind != ConnectionKind.Corridor && c.Kind != ConnectionKind.Door && c.Kind != ConnectionKind.Tunnel && c.Kind != ConnectionKind.Breach)
                    continue;
                if (!CleanPassage(c))
                    continue;
                foreach (int cell in c.Cells)
                {
                    // A spot no wider than passages are, with rock on both sides: a wall for each cell across it.
                    if (!g.Across(cell, Mathf.Max(1, p.PassageCells), row, out Dir4 along))
                        continue;
                    bool free = true;
                    foreach (int across in row)
                        free &= !g.Has(across, CellFlags.Occupied | CellFlags.Locked | CellFlags.Landing | CellFlags.Secret) && g.Area[across] < 0 &&
                                g.IsWalkable(g.Neighbor(across, (int)along)) && g.IsWalkable(g.Neighbor(across, (int)along.Opposite()));
                    if (!free || !StillReachable(row, null))
                        continue;
                    options.Add((c, new List<int>(row), along));
                    break;
                }
            }
            if (options.Count == 0)
                return;
            Features.Shuffle(options);
            int count = Mathf.Max(1, Mathf.RoundToInt(options.Count * M.shiftingShare));
            for (int k = 0; k < count && k < options.Count; k++)
            {
                var o = options[k];
                foreach (int cell in o.cells)
                    AddLockPiece(PlacementKind.ShiftingWall, cell, o.along, g.Area[cell], o.c.Id);
            }
        }

        /// <summary>A passage whose cells touch only its two areas (closing it can't silently cut a third one off).</summary>
        private bool CleanPassage(Connection c)
        {
            foreach (int cell in c.Cells)
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(cell, d);
                    if (nb < 0 || !g.IsWalkable(nb))
                        continue;
                    int a = g.Area[nb];
                    if (a >= 0 && a != c.A && a != c.B)
                        return false;
                    if (a < 0 && g.Connection[nb] >= 0 && g.Connection[nb] != c.Id)
                        return false;
                }
            return true;
        }

        // ------------------------------------------------------------------ roaming mini-boss

        /// <summary>An elite that walks from room to room: it starts in a hub of the floor.</summary>
        private void PlaceRoamer()
        {
            if (p.Encounters.Count == 0 || Full || !Features.Chance(M.roamerChance))
                return;
            Area start = null;
            foreach (Area a in floor.Areas)
            {
                if (a.AnchorIndex >= 0 || a.Role != AreaRole.None || a.Kind == AreaKind.Corridor || HasEvent(a))
                    continue;
                if (start == null || (a.IsHub && !start.IsHub) || (a.IsHub == start.IsHub && a.Cells.Count > start.Cells.Count))
                    start = a;
            }
            if (start == null)
                return;
            EncounterInfo roamer = null;
            foreach (EncounterInfo e in p.Encounters)
                if (EncounterAllowed(e, start, false) && (roamer == null || e.Cost > roamer.Cost))
                    roamer = e;
            if (roamer == null)
                return;
            int best = -1;
            foreach (int c in start.Cells)
                if (!Blocked(c) && !NearDoor(c) && !InSafeZone(c) && (best < 0 || wall[c] > wall[best]))
                    best = c;
            if (best < 0)
                return;
            Vector2 pos = CellPos(best);
            int index = Add(PlacementKind.Mob, PlacementTable.Encounters, roamer.Index, best, pos, Features.Range(0f, 360f), 0f,
                nextGroup++, M.roamerScale, roamer.Tier + M.eliteTierBonus, 1.8f);
            Placement pl = placements[index];
            pl.Elite = true;
            pl.Order = MobOrder.Roam;
            placements[index] = pl;
            mobs.Add(pos, pl.Group, 2f);
        }

        private bool HasEvent(Area a) => gatesOf.ContainsKey(a.Id) || IsAmbush(a) || a.Role == AreaRole.Puzzle;

        // ------------------------------------------------------------------ tripwires

        /// <summary>
        /// Tripwires across long corridors, from wall to wall, each firing arrows from the walls: right over the wire (they hit
        /// whoever trips it) and in the next few cells (whoever comes along or runs on).
        /// </summary>
        private void PlaceTraps()
        {
            var across = new List<int>();
            foreach (Connection c in floor.Connections)
            {
                if (Full || c.Failed || c.Kind != ConnectionKind.Corridor || c.Cells.Count < 8)
                    continue;
                if (!Features.Chance(M.tripwireChance))
                    continue;
                List<int> path = RoutePart(c.Cells);
                if (path.Count < 8)
                    continue;
                // Somewhere in the middle third where the corridor runs straight, with a wall at both ends of the wire (nobody
                // can just walk round it).
                int from = path.Count / 3, count = Mathf.Max(1, path.Count * 2 / 3 - from);
                int first = Features.Range(from, from + count), t = -1;
                Dir4 along = Dir4.North;
                for (int k = 0; k < count && t < 0; k++)
                {
                    int i = from + (first - from + k) % count, at = path[i];
                    if (path[i + 1] - at != at - path[i - 1] || !g.Across(at, WidestWire, across, out Dir4 runs))
                        continue;
                    along = Dir4Util.FromDelta(g.X(at) - g.X(path[i - 1]), g.Y(at) - g.Y(path[i - 1]));
                    bool free = runs.IsVertical() == along.IsVertical();
                    foreach (int cell in across)
                        free &= !Blocked(cell) && !NearDoor(cell) && !g.Has(cell, CellFlags.Locked | CellFlags.Niche);
                    if (free)
                        t = i;
                }
                if (t < 0)
                    continue;
                int wire = path[t];
                // (It hangs in the middle, over all the cells it goes across.)
                Vector2 middle = (CellPos(across[0]) + CellPos(across[across.Count - 1])) * 0.5f;
                float half = (across.Count - 1) * 0.5f;

                // Where its arrows come from: the wall at the wire, then those of the next few cells, both ways.
                var launchers = new List<(int cell, Dir4 side)>();
                for (int k = 0; k <= 5 && launchers.Count < 3; k++)
                {
                    foreach (int idx in k == 0 ? new[] { t } : new[] { t + k, t - k })
                    {
                        if (idx < 0 || idx >= path.Count || launchers.Count >= 3)
                            continue;
                        int cell = path[idx];
                        if (Blocked(cell) || NearDoor(cell))
                            continue;
                        // Alternate the walls they shoot from.
                        Dir4[] sides = (launchers.Count & 1) == 0 ? new[] { along.Right(), along.Left() } : new[] { along.Left(), along.Right() };
                        foreach (Dir4 side in sides)
                        {
                            // (The cell beside the wall on that side of the passage.)
                            int by = cell;
                            for (int n = 1; n < WidestWire && g.IsWalkable(g.Neighbor(by, (int)side)); n++)
                                by = g.Neighbor(by, (int)side);
                            if (!g.IsRock(g.Neighbor(by, (int)side)) || Blocked(by) || NearDoor(by) || g.Has(by, CellFlags.Niche))
                                continue;
                            launchers.Add((by, side));
                            break;
                        }
                    }
                }
                // No wall to shoot from (a wide passage): a wire that does nothing is not put there.
                if (launchers.Count == 0)
                    continue;

                int group = nextGroup++;
                int index = Add(PlacementKind.Tripwire, PlacementTable.None, -1, wire, middle, along.Yaw(), 0f, group, 1f, 0, 0.4f + half);
                foreach (int cell in across)
                    g.Set(cell, CellFlags.Occupied);
                Placement pl = placements[index];
                pl.Link = group;
                placements[index] = pl;
                foreach ((int cell, Dir4 side) in launchers)
                {
                    // Its back on the wall's face.
                    OnSide(cell, (int)side, p.LauncherBox, (p.LauncherBox.Min.y + p.LauncherBox.Max.y) * 0.5f, out Vector2 pos, out float yaw);
                    int li = Add(PlacementKind.ArrowLauncher, PlacementTable.None, -1, cell, pos, yaw, 0f, group, 1f, 0, 0.3f);
                    Placement lp = placements[li];
                    lp.Link = group;
                    placements[li] = lp;
                }
            }
        }

        /// <summary>The widest corridor a tripwire is put across (cells).</summary>
        private const int WidestWire = 4;

        /// <summary>The routed part of a connection's cells: the leading run of consecutive neighbours (widening comes after).</summary>
        private List<int> RoutePart(List<int> cells)
        {
            var list = new List<int>();
            foreach (int c in cells)
            {
                if (list.Count > 0)
                {
                    int prev = list[list.Count - 1];
                    if (Mathf.Abs(g.X(prev) - g.X(c)) + Mathf.Abs(g.Y(prev) - g.Y(c)) != 1)
                        break;
                }
                list.Add(c);
            }
            return list;
        }
    }
}
