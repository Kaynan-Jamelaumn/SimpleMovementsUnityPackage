using System.Collections.Generic;
using ProceduralCommon;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The furnishing half of the population stage (part of <see cref="FloorPopulator"/>): built rooms are arranged the way
    /// people would arrange them. The centrepiece stands in the middle or at the focal wall and faces the way in; torches
    /// and banners hang evenly round the room, the left side mirroring the right; shelves, racks and beds stand in rows with
    /// their backs exactly to the wall; benches go beside tables, sarcophagi in rows along an aisle, crates in a heap in a
    /// corner. Nothing overlaps, nothing stands in a doorway, and every way in stays joined to every other. Caves keep the
    /// random scatter. Turn it off with Population > Arrange Furniture.
    /// </summary>
    internal sealed partial class FloorPopulator
    {
        private readonly Dictionary<int, RoomFrame> frames = new Dictionary<int, RoomFrame>();
        // Lights already in the rooms (torches keep off them), and the lamps hanging from ceilings.
        private readonly SpatialHash2D<int> lamps = new SpatialHash2D<int>(4f);
        private readonly SpatialHash2D<int> hangingLamps = new SpatialHash2D<int>(4f);
        private const float LampSpacing = 1.4f, HangingLampSpacing = 3.2f;

        /// <summary>The area's plan for furnishing, or null when it isn't a built room (or furniture isn't arranged).</summary>
        private RoomFrame FrameOf(Area area)
        {
            if (!pop.arrangeFurniture || area == null)
                return null;
            if (frames.TryGetValue(area.Id, out RoomFrame frame))
                return frame;
            frames[area.Id] = frame = RoomFrame.Suits(g, area) ? new RoomFrame(g, area, reach) : null;
            if (frame != null)
            {
                frame.Ways = ways;
                frame.Plinth = PlinthDepth / Cs;
                foreach (WallPlan.Spot s in Pilasters)
                    if (g.Area[s.Cell] == area.Id)
                        frame.AddPilaster(s.At, s.Side, p.Walls.Pilaster.Foot.extents.x / Cs, p.Walls.Pilaster.Foot.max.z / Cs);
                for (int i = 0; i < placements.Count; i++)
                    if (placements[i].Area == area.Id)
                        Tell(i);
            }
            return frame;
        }

        /// <summary>Where the theme's pilasters will stand on this floor (none without a pilaster in the theme).</summary>
        private List<WallPlan.Spot> Pilasters => pilasters ?? (pilasters = p.Walls.HasPilasters ? WallPlan.Of(floor, p.Walls, Cs).Pilasters : new List<WallPlan.Spot>());

        private List<WallPlan.Spot> pilasters;

        /// <summary>
        /// Tells the plan of a room about something other rules placed in it (portals, chests, pads, mobs, levers): nothing
        /// goes on top of it, and what must be walked up to stays reachable.
        /// </summary>
        private void Tell(int index)
        {
            Placement q = placements[index];
            Vector2 front = Rotate(Vector2.up, q.Yaw);
            // (What hangs on a wall is right on the edge of its cell: look a little in front of it.)
            int here = CellOf(q.Cell + front * 0.1f);
            if (here < 0 || q.Area < 0 || !frames.TryGetValue(q.Area, out RoomFrame f) || f == null)
                return;
            if (!BoxOf(q, out PropBox box, out float reachable))
                return;
            RoomFrame.Thing thing = ThingAt(box, q.Cell, Mathf.Round(q.Yaw / 90f) * 90f, 1f, q.Height - g.FloorHeight[here]);
            List<int> cells = f.Put(thing);
            if (q.Kind == PlacementKind.EntrancePortal || q.Kind == PlacementKind.ExitPortal)
            {
                // The step before a portal stays free over its whole width: people walk right into it.
                f.Put(ThingAt(new PropBox(-0.9f, 0.9f, 0f, 2.2f, box.Max.z, box.Max.z + 1.5f, PropBody.Flat), q.Cell, Mathf.Round(q.Yaw / 90f) * 90f, 1f, q.Height - g.FloorHeight[here]));
                if (f.Focal == null && Mathf.Abs(q.Yaw - Mathf.Round(q.Yaw / 90f) * 90f) < 1f)
                {
                    // It is what its room is about: braziers go left and right of it.
                    f.Focal = thing;
                    f.FocalFacing = (Dir4)(Mathf.RoundToInt(q.Yaw / 90f) & 3);
                }
            }
            if (box.Body == PropBody.Solid)
                foreach (int c in cells)
                    g.Set(c, CellFlags.Occupied);
            if (reachable >= 0f)
                f.KeepReachable(q.Cell + front * reachable, reachable > 0f ? front : default);
        }

        /// <summary>
        /// What something other rules placed (a portal, a chest, a mob - not a prop) keeps other things off, and how far in front
        /// of it one must be able to stand (cells; below 0: nobody has to get there). False when there is nothing to see of it.
        /// Solid = nobody walks through it; what moves or is walked over is Flat.
        /// </summary>
        private bool BoxOf(in Placement q, out PropBox box, out float reachable)
        {
            box = default;
            reachable = -1f;
            switch (q.Kind)
            {
                case PlacementKind.EntrancePortal:
                    box = p.EntranceBox;
                    reachable = box.Max.z / Cs + 0.6f;
                    return true;
                case PlacementKind.ExitPortal:
                    box = p.ExitBox;
                    reachable = box.Max.z / Cs + 0.6f;
                    return true;
                case PlacementKind.PlayerSpawn:
                    box = Spot(1.6f, 2f);
                    reachable = 0f;
                    return true;
                case PlacementKind.Mob:
                    box = Spot(1f * q.Scale, 2f * q.Scale);
                    return true;
                case PlacementKind.Boss:
                    box = Spot(3f, 4f);
                    return true;
                case PlacementKind.Loot:
                    if (q.Entry < 0 || q.Entry >= p.Loot.Count)
                        return false;
                    box = p.Loot[q.Entry].Box;
                    reachable = box.Max.z / Cs + 0.5f;
                    return true;
                case PlacementKind.Nest:
                    box = p.NestBox;
                    return true;
                case PlacementKind.Teleporter:
                    box = q.Entry == 1 ? new PropBox(-0.9f, 0.9f, 0f, 2.6f, -0.1f, 0.9f, PropBody.Flat) : Spot(1.8f, 2f);
                    reachable = q.Entry == 1 ? 0.4f : 0f;
                    return true;
                case PlacementKind.Lever:
                    box = new PropBox(-0.35f, 0.35f, -1f, 0.6f, -0.1f, 0.6f, PropBody.Flat);
                    reachable = 0.5f;
                    return true;
                case PlacementKind.Key:
                case PlacementKind.Switch:
                    box = Spot(1.2f, 1.2f);
                    reachable = 0f;
                    return true;
                case PlacementKind.MovingPlatform:
                case PlacementKind.RoomController:
                case PlacementKind.AreaEffect:
                    return false;
                default:
                    box = Spot(1f, 1.5f);
                    return true;
            }
        }

        /// <summary>A square place on the floor that nothing else may take (but that people walk over).</summary>
        private static PropBox Spot(float width, float height) => new PropBox(-width * 0.5f, width * 0.5f, 0f, height, -width * 0.5f, width * 0.5f, PropBody.Flat);

        /// <summary>
        /// Where a portal stands: in a built room with its back to the middle of the wall people face when they come in; in
        /// caves, round rooms and others without a wall long enough, clear of the walls at the far side, facing the room.
        /// False when there is no room for it at all (then the wall cell farthest from the ways in).
        /// </summary>
        private bool PortalSpot(Area area, in PropBox box, out int cell, out Vector2 pos, out float yaw)
        {
            cell = -1;
            pos = default;
            yaw = 0f;
            RoomFrame f = FrameOf(area);
            if (f == null)
                return OpenPortalSpot(area, box, out cell, out pos, out yaw);
            float w = box.Width / Cs;
            foreach (Dir4 side in new[] { f.Focus, f.Focus.Left(), f.Focus.Right(), f.Focus.Opposite() })
            {
                WallRun run = f.CentralRun(side, w + 0.1f, out _);
                if (run == null)
                    continue;
                float u = Nearest(f, box, run, run.Project(f.Middle), 1f, 0f);
                if (u < 0f)
                    continue;
                Vector2 pivot = AgainstWall(box, run, u, 1f, out float facing, 0.1f);
                RoomFrame.Thing t = ThingAt(box, pivot, facing, 1f, 0f);
                int at = CellOf(pivot);
                if (at < 0 || g.Area[at] != area.Id || Blocked(at) || !f.Fits(t))
                    continue;
                cell = at;
                pos = pivot;
                yaw = facing;
                return true;
            }
            return OpenPortalSpot(area, box, out cell, out pos, out yaw);
        }

        /// <summary>
        /// A portal without a straight wall behind it: the clear place farthest from the ways in, as near to the rock as it
        /// goes, facing the middle (square to the walls in a built room).
        /// </summary>
        private bool OpenPortalSpot(Area area, in PropBox box, out int cell, out Vector2 pos, out float yaw)
        {
            cell = -1;
            pos = default;
            yaw = 0f;
            bool cave = g.Has(area.CenterCell, CellFlags.Organic);
            List<int> openings = Openings(area);
            float best = float.MinValue;
            foreach (int c in area.Cells)
            {
                if (Blocked(c) || NearDoor(c))
                    continue;
                Vector2 at = CellPos(c);
                float nearest = 100f;
                foreach (int o in openings)
                    nearest = Mathf.Min(nearest, (CellPos(o) - at).sqrMagnitude);
                Vector2 toMiddle = area.Center - at;
                float facing = toMiddle.sqrMagnitude < 0.3f ? floor.Anchors[area.AnchorIndex].Facing.Yaw() : YawTowards(at, area.Center);
                if (!cave)
                    facing = Mathf.Round(facing / 90f) * 90f;
                float score = nearest - 0.15f * toMiddle.sqrMagnitude - 0.8f * wall[c];
                if (score <= best || !Clear(area, box, at, facing, cave ? 0.05f : 0.12f))
                    continue;
                best = score;
                cell = c;
                pos = at;
                yaw = Mathf.Repeat(facing, 360f);
            }
            return cell >= 0;
        }

        /// <summary>Is there level floor of this area, and nothing on it (nor rock over it), all under a box (and <paramref name="margin"/> meters round it)?</summary>
        private bool Clear(Area area, in PropBox box, Vector2 pivot, float yaw, float margin)
        {
            int here = CellOf(pivot);
            if (here < 0)
                return false;
            float x0 = box.Min.x - margin, x1 = box.Max.x + margin, z0 = box.Min.z - margin, z1 = box.Max.z + margin;
            int nx = Mathf.Max(1, Mathf.CeilToInt((x1 - x0) / 0.4f)), nz = Mathf.Max(1, Mathf.CeilToInt((z1 - z0) / 0.4f));
            for (int i = 0; i <= nx; i++)
                for (int j = 0; j <= nz; j++)
                {
                    Vector2 at = pivot + Rotate(new Vector2(Mathf.Lerp(x0, x1, i / (float)nx), Mathf.Lerp(z0, z1, j / (float)nz)) / Cs, yaw);
                    int c = CellOf(at);
                    if (c < 0 || g.Area[c] != area.Id || Blocked(c) || Mathf.Abs(g.FloorHeight[c] - g.FloorHeight[here]) > 0.3f)
                        return false;
                    if (g.Has(c, CellFlags.Organic) && (!Rock.Clear(at, 0.2f, out _, out _) || !Rock.Clear(at, box.Max.y * 0.5f, out _, out _) || !Rock.Clear(at, box.Max.y, out _, out _)))
                        return false;
                }
            return true;
        }

        private float Cs => p.CellSize;

        // ------------------------------------------------------------------ putting things down

        /// <summary>The place (cells) a prop takes with its pivot at <paramref name="pivot"/>.</summary>
        private RoomFrame.Thing ThingAt(in PropBox box, Vector2 pivot, float yaw, float scale, float height)
        {
            float rad = yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            for (int k = 0; k < 4; k++)
            {
                float x = (k & 1) == 0 ? box.Min.x : box.Max.x, z = (k & 2) == 0 ? box.Min.z : box.Max.z;
                float wx = (x * cos + z * sin) * scale / Cs, wz = (z * cos - x * sin) * scale / Cs;
                x0 = Mathf.Min(x0, wx);
                x1 = Mathf.Max(x1, wx);
                y0 = Mathf.Min(y0, wz);
                y1 = Mathf.Max(y1, wz);
            }
            return new RoomFrame.Thing
            {
                X0 = pivot.x + x0,
                X1 = pivot.x + x1,
                Y0 = pivot.y + y0,
                Y1 = pivot.y + y1,
                Low = height + box.Min.y * scale,
                High = height + box.Max.y * scale,
                Body = box.Body,
            };
        }

        /// <summary>Places a prop if it fits there; false when it doesn't.</summary>
        private bool Put(PropInfo e, RoomFrame f, int cell, Vector2 pivot, float yaw, float scale, float gap = 0.02f, int group = -1)
        {
            if (Full || cell < 0)
                return false;
            RoomFrame.Thing t = ThingAt(e.Box, pivot, yaw, scale, e.HeightOffset);
            if (!f.Fits(t, gap) || (IsUsed(e) && !AtHand(e.Box, pivot, yaw, scale)))
                return false;
            if (dressing && InTheWay(ThingAt(e.Box, pivot, yaw, scale, g.FloorHeight[cell] + e.HeightOffset)))
                return false;
            if (e.Box.Body == PropBody.Wall && g.RoofHeight != null)
            {
                // A ruined wall may end below it.
                float top = g.WallTop(cell, Mathf.RoundToInt(yaw / 90f) + 2 & 3);
                if (top > 0f && g.FloorHeight[cell] + t.High > top - 0.05f)
                    return false;
            }
            if (M.timeUnavoidableTraps && AlwaysDangerous(e) && Pinch(cell))
                return false;
            if (e.Box.Body == PropBody.Hanging ? !UnderCeiling(pivot, 0.2f) || !HasCeilingFor(e.Placeholder, cell) : !UnderTheCeiling(e, cell, t))
                return false;
            if (e.Kind == PlacementKind.Light)
            {
                // No torch right beside a brazier or a hearth, no two chandeliers side by side.
                if (e.Box.Body == PropBody.Wall && lamps.AnyWithin(pivot, LampSpacing))
                    return false;
                if (e.Box.Body == PropBody.Hanging && hangingLamps.AnyWithin(pivot, HangingLampSpacing))
                    return false;
                (e.Box.Body == PropBody.Hanging ? hangingLamps : lamps).Add(pivot, e.Index, 0.1f);
            }
            yaw = Mathf.Repeat(yaw, 360f);
            placements.Add(new Placement
            {
                Kind = e.Kind,
                Table = PlacementTable.Props,
                Entry = e.Index,
                Floor = floor.Index,
                Area = f.Area.Id,
                Cell = pivot,
                Height = g.FloorHeight[cell] + e.HeightOffset,
                Yaw = yaw,
                Group = group,
                Scale = scale,
            });
            foreach (int c in f.Put(t))
                g.Set(c, CellFlags.Occupied);
            if (e.Kind == PlacementKind.Interactable || e.Kind == PlacementKind.PointOfInterest || e.Books)
            {
                // What people use stays free in front.
                Vector2 front = Rotate(Vector2.up, yaw);
                f.KeepReachable(pivot + front * (e.Box.Max.z * scale / Cs + 0.45f), front);
                KeepAtHand(e.Kind, PlacementTable.Props, e.Index, pivot);
            }
            if (t.Body == PropBody.Solid || t.Body == PropBody.Flat)
                occupied.Add(new Vector2((t.X0 + t.X1) * 0.5f, (t.Y0 + t.Y1) * 0.5f), placements.Count - 1, Mathf.Min(t.X1 - t.X0, t.Y1 - t.Y0) * 0.5f);
            Hash(e).Add(pivot, e.Index, 0.5f);
            Placed(placements.Count - 1, e);
            return true;
        }

        /// <summary>
        /// Is there a ceiling to hang this from: for lamps and cages on chains one of a room, neither too low nor lost in the dark;
        /// for whatever grows or hangs from the rock any but the open sky of a city. (What floats needs none.)
        /// </summary>
        private bool HasCeilingFor(DungeonPrimitive kind, int cell)
        {
            if (!PropModels.TryGet(kind, out PropModels.Model model) || !model.Sized || model.Spans)
                return true;
            if (g.Has(cell, CellFlags.Outdoor))
                return false;
            float ceiling = g.CeilingHeight[cell] - g.FloorHeight[cell];
            bool chained = kind == DungeonPrimitive.Chandelier || kind == DungeonPrimitive.HangingCenser || kind == DungeonPrimitive.HangingCage || kind == DungeonPrimitive.HangingHooks;
            return !chained || (ceiling >= 3.6f && ceiling <= 16f);
        }

        /// <summary>Is it lower than the ceiling is there? (What makes itself as tall as the room is.)</summary>
        private bool UnderTheCeiling(PropInfo e, int cell, in RoomFrame.Thing t)
        {
            if (e.Box.Body == PropBody.Cover || t.High < 2f || e.FollowsCeiling || e.Spans)
                return true;
            var at = new Vector2((t.X0 + t.X1) * 0.5f, (t.Y0 + t.Y1) * 0.5f);
            int middle = CellOf(at);
            if (middle < 0 || !g.IsWalkable(middle))
                middle = cell;
            return t.High <= GridSurface.Ceiling(g, middle, at) - GridSurface.Floor(g, middle, at) - 0.04f;
        }

        private SpatialHash2D<int> Hash(PropInfo e)
        {
            if (!propHashes.TryGetValue(e.Index, out SpatialHash2D<int> hash))
                propHashes[e.Index] = hash = new SpatialHash2D<int>(Mathf.Max(2f, e.Spacing));
            return hash;
        }

        /// <summary>
        /// The pivot of something with its back against a wall, its middle <paramref name="u"/> cells along it, facing the
        /// room (<paramref name="yaw"/>).
        /// </summary>
        private Vector2 AgainstWall(in PropBox box, WallRun run, float u, float scale, out float yaw, float gap = 0.01f)
        {
            yaw = run.Side.Opposite().Yaw();
            float middle = (box.Min.x + box.Max.x) * 0.5f;
            gap += Plinth(box);
            return run.At(u) - run.Out * ((box.Back * scale + gap) / Cs) + run.Along * (middle * scale / Cs);
        }

        /// <summary>What stands on the floor stands before the wall's plinth (meters it sticks out).</summary>
        private float Plinth(in PropBox box) => box.Body == PropBody.Solid ? PlinthDepth : 0f;

        private float PlinthDepth => p.Walls.Base != null ? Mathf.Clamp(p.Walls.Base.Bounds.max.z, 0f, 0.15f) : 0f;

        private bool PutOnWall(PropInfo e, RoomFrame f, WallRun run, float u, float scale)
        {
            Vector2 pivot = AgainstWall(e.Box, run, u, scale, out float yaw);
            return Put(e, f, run.CellAt(u), pivot, yaw, scale);
        }

        // ------------------------------------------------------------------ which arrangement

        private static PropPattern PatternOf(PropInfo e) => e.Pattern != PropPattern.Auto ? e.Pattern : UsualPattern(e.Placeholder);

        /// <summary>How several of a built-in prop are arranged when its entry doesn't say.</summary>
        internal static PropPattern UsualPattern(DungeonPrimitive kind)
        {
            switch (kind)
            {
                case DungeonPrimitive.Bookshelf:
                case DungeonPrimitive.WineRack:
                case DungeonPrimitive.WineBarrel:
                case DungeonPrimitive.WeaponRack:
                case DungeonPrimitive.StorageShelf:
                case DungeonPrimitive.Workbench:
                case DungeonPrimitive.Bed:
                case DungeonPrimitive.Cage:
                case DungeonPrimitive.AlchemyTable:
                case DungeonPrimitive.Table:
                case DungeonPrimitive.LongTable:
                case DungeonPrimitive.Bench:
                case DungeonPrimitive.Stove:
                case DungeonPrimitive.Hearth:
                case DungeonPrimitive.Pots:
                case DungeonPrimitive.Sarcophagus:
                case DungeonPrimitive.ScrollRack:
                case DungeonPrimitive.SpearRack:
                case DungeonPrimitive.ChoirStalls:
                case DungeonPrimitive.StrawBed:
                case DungeonPrimitive.Bedroll:
                case DungeonPrimitive.Coffin:
                case DungeonPrimitive.UprightCoffin:
                case DungeonPrimitive.Headstone:
                case DungeonPrimitive.GraveMound:
                case DungeonPrimitive.Counter:
                    return PropPattern.Row;
                case DungeonPrimitive.Barrel:
                case DungeonPrimitive.Crate:
                case DungeonPrimitive.Sacks:
                case DungeonPrimitive.Urn:
                case DungeonPrimitive.Baskets:
                case DungeonPrimitive.HayBale:
                case DungeonPrimitive.ClothBales:
                case DungeonPrimitive.IngotStack:
                case DungeonPrimitive.WeaponBarrel:
                    return PropPattern.Heap;
                case DungeonPrimitive.Vines:
                case DungeonPrimitive.Mushroom:
                case DungeonPrimitive.Crystal:
                case DungeonPrimitive.IceSpikes:
                case DungeonPrimitive.Fungus:
                case DungeonPrimitive.EggSac:
                case DungeonPrimitive.Bones:
                case DungeonPrimitive.Rubble:
                case DungeonPrimitive.Debris:
                case DungeonPrimitive.HerbPatch:
                case DungeonPrimitive.RareHerb:
                case DungeonPrimitive.PoisonPlant:
                case DungeonPrimitive.GiantRoot:
                case DungeonPrimitive.Cart:
                case DungeonPrimitive.Boulder:
                case DungeonPrimitive.Stalagmite:
                case DungeonPrimitive.CrystalCluster:
                case DungeonPrimitive.OrePile:
                case DungeonPrimitive.CoralReef:
                case DungeonPrimitive.Seaweed:
                case DungeonPrimitive.GiantClam:
                case DungeonPrimitive.ShelfFungus:
                case DungeonPrimitive.SporePod:
                case DungeonPrimitive.Cocoon:
                case DungeonPrimitive.Polyps:
                case DungeonPrimitive.Bush:
                case DungeonPrimitive.YoungTree:
                case DungeonPrimitive.TreeStump:
                case DungeonPrimitive.WallMoss:
                case DungeonPrimitive.BareBricks:
                case DungeonPrimitive.ClawMarks:
                case DungeonPrimitive.CaveDrawing:
                case DungeonPrimitive.Bucket:
                case DungeonPrimitive.Broom:
                case DungeonPrimitive.Ladder:
                case DungeonPrimitive.Obsidian:
                case DungeonPrimitive.CoalHeap:
                    return PropPattern.Scattered;
                default:
                    return PropPattern.Spread;
            }
        }

        /// <summary>Air between two of them side by side (meters).</summary>
        private static float GapOf(PropInfo e)
        {
            switch (e.Placeholder)
            {
                case DungeonPrimitive.Bookshelf:
                case DungeonPrimitive.WineRack:
                case DungeonPrimitive.StorageShelf:
                case DungeonPrimitive.ScrollRack:
                case DungeonPrimitive.ChoirStalls:
                case DungeonPrimitive.Counter:
                    return 0.03f;
                case DungeonPrimitive.WineBarrel:
                case DungeonPrimitive.Barrel:
                case DungeonPrimitive.Crate:
                case DungeonPrimitive.Sacks:
                case DungeonPrimitive.Urn:
                case DungeonPrimitive.Baskets:
                case DungeonPrimitive.HayBale:
                case DungeonPrimitive.ClothBales:
                case DungeonPrimitive.IngotStack:
                case DungeonPrimitive.WeaponBarrel:
                    return 0.08f;
                case DungeonPrimitive.Bed:
                    return 0.7f;
                case DungeonPrimitive.Headstone:
                case DungeonPrimitive.GraveMound:
                    return 0.55f;
                case DungeonPrimitive.Sarcophagus:
                    return 0.9f;
                default:
                    return 0.35f;
            }
        }

        /// <summary>Rooms of state and quiet: no storage standing about, unless the entry names the room.</summary>
        private static bool KeepsTidy(Area area)
        {
            switch (area.Role)
            {
                case AreaRole.Throne:
                case AreaRole.Shrine:
                case AreaRole.Gallery:
                case AreaRole.Crypt:
                case AreaRole.Library:
                case AreaRole.Vault:
                case AreaRole.Boss:
                case AreaRole.Rest:
                case AreaRole.Gambling:
                case AreaRole.Puzzle:
                case AreaRole.Colosseum:
                case AreaRole.Arena:
                case AreaRole.MapRoom:
                case AreaRole.TrapRoom:
                case AreaRole.GasChamber:
                    return true;
                default:
                    return area.Tag == RoomPurposes.Chapel || area.Tag == RoomPurposes.Burial || area.Tag == RoomPurposes.Study;
            }
        }

        private static bool IsStorage(DungeonPrimitive kind)
        {
            switch (kind)
            {
                case DungeonPrimitive.Barrel:
                case DungeonPrimitive.Crate:
                case DungeonPrimitive.Sacks:
                case DungeonPrimitive.Baskets:
                case DungeonPrimitive.HayBale:
                case DungeonPrimitive.ClothBales:
                case DungeonPrimitive.FruitCrates:
                case DungeonPrimitive.Firewood:
                case DungeonPrimitive.Bucket:
                case DungeonPrimitive.Broom:
                case DungeonPrimitive.Ladder:
                case DungeonPrimitive.Washtub:
                case DungeonPrimitive.RopeCoil:
                case DungeonPrimitive.BrokenCrate:
                case DungeonPrimitive.BrokenBarrel:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// When it is its turn: first what the room is about, what goes beside that, the corners, then lights, the room's own
        /// furniture along the walls, what hangs over it, and last whatever may stand anywhere.
        /// </summary>
        private static int TurnOf(PropInfo e)
        {
            if (e.Box.Body == PropBody.Cover)
                return 1;
            switch (e.Placement)
            {
                case PropPlacement.BackWall: return 0;
                case PropPlacement.Center: return e.Box.Body == PropBody.Solid ? 1 : 3;
                case PropPlacement.Flanking: return 2;
                case PropPlacement.BesideTables: return 2;
                case PropPlacement.Around: return 2;
                case PropPlacement.Rows: return 3;
            }
            if (e.Placeholder == DungeonPrimitive.Sarcophagus)
                return 3;
            PropPattern pattern = PatternOf(e);
            if (e.Placement == PropPlacement.Corner && pattern != PropPattern.Heap)
                return 4;
            if (e.Box.Body == PropBody.Wall && e.Kind == PlacementKind.Light)
                return 5;
            if (e.Box.Body == PropBody.Solid && e.Dedicated)
                return pattern == PropPattern.Heap ? 8 : 6;
            if (e.Box.Body == PropBody.Wall)
                return 7;
            return 9;
        }

        /// <summary>
        /// Where little room is left, large things look for their place first (0 = the largest): a small one finds one beside them,
        /// not the other way round.
        /// </summary>
        private static int BulkOf(PropInfo e)
        {
            float ground = e.Box.Body == PropBody.Solid ? e.Box.Width * e.Box.Depth : 0f;
            return ground > 2f ? 0 : ground > 1.2f ? 1 : 2;
        }

        /// <summary>Lies or grows about the room, or must keep away from mobs: after the mobs have their places.</summary>
        private static bool IsLoose(PropInfo e)
        {
            if (e.AwayFromMobs > 0f)
                return true;
            if (e.Kind == PlacementKind.Hazard)
                return e.Box.Body != PropBody.Wall;
            return e.Box.Body == PropBody.Flat && e.Placement != PropPlacement.Flanking && e.Placement != PropPlacement.Center && e.Placement != PropPlacement.BackWall &&
                   e.Placement != PropPlacement.Around;
        }

        // ------------------------------------------------------------------ the rooms

        /// <summary>The rounds of furnishing a floor. Each goes through all its rooms before the next begins.</summary>
        private enum Round
        {
            /// <summary>What the room is about: a throne, an altar, its tables, and the rug under them.</summary>
            Centre,
            /// <summary>What goes with that, corners, lights, the room's own furniture and what hangs on the walls.</summary>
            Furniture,
            /// <summary>What may stand anywhere (crates, barrels). A floor near its limit has less of this, not empty rooms.</summary>
            Clutter,
            /// <summary>After the mobs: what lies or grows about, floor traps.</summary>
            Loose,
        }

        private static Round RoundOf(PropInfo e)
        {
            if (IsLoose(e))
                return Round.Loose;
            int turn = TurnOf(e);
            return turn <= 1 ? Round.Centre : turn >= 8 ? Round.Clutter : Round.Furniture;
        }

        // Shares of the furniture, and of the things that may stand or lie anywhere, that fit under the floor's limit.
        private float furnitureShare = 1f, clutterShare = 1f;

        /// <summary>
        /// A floor whose rooms would hold more than Max Placements Per Floor allows gets a little less of everything - first
        /// fewer crates and bones, then fewer shelves - instead of empty rooms at the end of the list. Mobs, chests, keys and
        /// traps have a quarter of the limit to themselves.
        /// </summary>
        private void PlanShares()
        {
            float centre = 0f, furniture = 0f, clutter = 0f;
            furnitureShare = clutterShare = 1f;
            var many = new Dictionary<int, float>();   // of each entry
            foreach (PropInfo e in p.Props)
            {
                if (!OnThisFloor(e) || !InRooms(e))
                    continue;
                if (IsCorridorUnit(e))
                {
                    if (e.Placement != PropPlacement.CorridorWall && !dressing)
                        continue;
                    foreach (Connection c in floor.Connections)
                    {
                        if (c.Failed || c.Cells.Count < 4 || e.Placement == PropPlacement.Niche || !CorridorSuits(e, c))
                            continue;
                        float n = e.Chance * DarkLightFactor(e, null);
                        if (e.Placement == PropPlacement.CorridorWall || e.Pattern == PropPattern.Spread)
                            n *= Mathf.Max(1f, c.Cells.Count / Mathf.Max(2f, e.Spacing));
                        else if (e.Pattern == PropPattern.Row)
                            n *= c.Cells.Count / Mathf.Max(1f, e.Box.Depth / Cs);
                        else
                            n *= (e.PerArea.min + e.PerArea.max) * 0.5f + e.PerHundredCells * c.Cells.Count / 100f;
                        furniture += n;
                        Count(e, n);
                    }
                    continue;
                }
                Round round = RoundOf(e);
                foreach (Area area in floor.Areas)
                {
                    if (!TemplateAllowsPopulation(area) || !InThisArea(e, area) || (IsStorage(e.Placeholder) && !e.Dedicated && KeepsTidy(area)))
                        continue;
                    float n = e.Chance * DarkLightFactor(e, area) * ((e.PerArea.min + e.PerArea.max) * 0.5f + e.PerHundredCells * area.Cells.Count / 100f);
                    Count(e, n);
                    if (FrameOf(area) == null)
                        clutter += n;
                    else if (round == Round.Centre && !dressing)
                        centre += n;
                    else if (round <= Round.Furniture)
                        furniture += n;
                    else
                        clutter += n;
                }
            }
            // What goes round other things: so many for each of those.
            foreach (PropInfo e in p.Props)
            {
                if (e.Placement != PropPlacement.Around || e.Targets == null || !Follows(e))
                    continue;
                float hubs = 0f;
                foreach (int target in e.Targets)
                    hubs += many.TryGetValue(target, out float n) ? n : 0f;
                foreach (Placement q in placements)
                    if (q.Table == PlacementTable.Props && e.Targets.Contains(q.Entry))
                        hubs++;
                furniture += hubs * e.Chance * (e.PerArea.min + e.PerArea.max) * 0.5f;
            }
            // (The last part of the finishing touches' limit is for what stands on tables.)
            float room = dressing ? pop.moreForThemeProps * 0.86f : pop.maxPlacementsPerFloor * 0.75f - placements.Count - centre;
            // (They are wishes: in rooms that are furnished already, two of three come true.)
            float comeTrue = dressing ? 0.7f : 1f;
            while (furnitureShare > (dressing ? 0.02f : 0.15f) && (furniture * furnitureShare + clutter * clutterShare) * comeTrue > room)
            {
                furnitureShare -= 0.02f;
                clutterShare = furnitureShare * furnitureShare;
            }

            void Count(PropInfo e, float n) => many[e.Index] = many.TryGetValue(e.Index, out float before) ? before + n : n;
        }

        /// <summary>How many of them, when the floor can't hold all it would like to (a room keeps at least one of its own things).</summary>
        private int Share(PropInfo e, int count, float share)
        {
            if (share >= 1f || count <= 0)
                return count;
            float n = count * share;
            int less = Mathf.FloorToInt(n) + (rng.Value() < n - Mathf.Floor(n) ? 1 : 0);
            return e.Dedicated && !dressing ? Mathf.Max(1, less) : less;
        }

        /// <summary>One round of furnishing in every built room.</summary>
        private void Furnish(Round round)
        {
            float share = round == Round.Centre && !dressing ? 1f : round <= Round.Furniture ? furnitureShare : clutterShare;
            var entries = new List<PropInfo>();
            foreach (PropInfo e in p.Props)
                if (OnThisFloor(e) && InRooms(e) && !IsCorridorUnit(e) && RoundOf(e) == round)
                    entries.Add(e);
            // (In turn; entries of the same turn keep the table's order.)
            var turns = new List<PropInfo>();
            for (int turn = 0; turn <= 9; turn++)
                for (int bulk = 0; bulk <= (dressing ? 2 : 0); bulk++)
                    foreach (PropInfo e in entries)
                        if (TurnOf(e) == turn && (!dressing || BulkOf(e) == bulk))
                            turns.Add(e);
            foreach (Area area in floor.Areas)
            {
                RoomFrame f = TemplateAllowsPopulation(area) ? FrameOf(area) : null;
                if (f == null)
                    continue;
                foreach (PropInfo e in turns)
                {
                    // (The last tenth of the limit is for keys, chests and what else a floor can't do without.)
                    if (Full || (!dressing && round >= Round.Clutter && placements.Count >= pop.maxPlacementsPerFloor * 0.88f))
                        return;
                    if (!InThisArea(e, area) || (IsStorage(e.Placeholder) && !e.Dedicated && KeepsTidy(area)))
                        continue;
                    if (!rng.Chance(e.Chance * DarkLightFactor(e, area)))
                        continue;
                    int count = Share(e, CountOf(e, area.Cells.Count), share);
                    if (count <= 0)
                        continue;
                    Arrange(e, area, f, count);
                    Surround();
                }
            }
        }

        private int CountOf(PropInfo e, int cells)
        {
            float extra = e.PerHundredCells * cells / 100f;
            return e.PerArea.Random(rng) + Mathf.FloorToInt(extra) + (rng.Value() < extra - Mathf.Floor(extra) ? 1 : 0);
        }

        private bool BelongsHere(PropInfo e) =>
            floor.Index >= e.MinFloor && (e.MaxFloor < 0 || floor.Index <= e.MaxFloor) && e.Modifiers.Allows(floor.Spec.Modifier) && e.SuitsLayout(floor.Spec.Style);

        /// <summary>Does it belong on this floor, and is it its turn (some props come last, see <see cref="Dress"/>)?</summary>
        private bool OnThisFloor(PropInfo e) => e.Dressing == dressing && BelongsHere(e);

        /// <summary>Goes by rooms and corridors - not into a doorway, onto a table, or round what another entry places.</summary>
        private static bool InRooms(PropInfo e) =>
            e.Placement != PropPlacement.Doorway && e.Placement != PropPlacement.OnFurniture && !(e.Placement == PropPlacement.Around && e.Targets != null);

        private static bool IsCorridorUnit(PropInfo e) =>
            e.Placement == PropPlacement.Corridor || e.Placement == PropPlacement.Transition || e.Placement == PropPlacement.Chokepoint ||
            e.Placement == PropPlacement.CorridorWall || e.Placement == PropPlacement.Niche;

        private static bool InThisArea(PropInfo e, Area area)
        {
            if (!e.Suits(area.Role, area.Tag))
                return false;
            if (!e.Styles.Contains(area.Style) || !e.Progress.Contains(area.Progress) || !MainPathOk(e.MainPath, area.OnMainPath))
                return false;
            return e.Placement != PropPlacement.DeadEnd || area.IsLeaf;
        }

        private void Arrange(PropInfo e, Area area, RoomFrame f, int count)
        {
            int already = placements.Count;
            ArrangeAsItGoes(e, f, count);
            // The finishing touches take the room that is left: what finds none where it looks best stands somewhere by the walls.
            int missing = count - (placements.Count - already);
            if (!dressing || missing <= 0 || e.Box.Body == PropBody.Cover || e.Box.Body == PropBody.Hanging)
                return;
            if ((e.Placement == PropPlacement.Corner && e.Box.Body != PropBody.Wall) || e.Placement == PropPlacement.BackWall ||
                (e.Placement == PropPlacement.WallAdjacent && PatternOf(e) != PropPattern.Scattered))
                AlongWallsAnywhere(e, f, missing);
        }

        private void ArrangeAsItGoes(PropInfo e, RoomFrame f, int count)
        {
            float scale = e.Scale.Random(rng);   // one size for a set
            PropPattern pattern = PatternOf(e);
            bool wallThing = e.Box.Body == PropBody.Wall;
            switch (e.Placement)
            {
                case PropPlacement.Center:
                    InTheMiddle(e, f, count, scale);
                    return;
                case PropPlacement.BackWall:
                    AtFocalWall(e, f, count, scale);
                    return;
                case PropPlacement.Rows:
                    if (e.Box.Body == PropBody.Cover)
                        CarpetRun(e, f, count, scale);
                    else
                        AlongAisle(e, f, count, scale);
                    return;
                case PropPlacement.BesideTables:
                    BesideTables(e, f, count, scale);
                    return;
                case PropPlacement.Flanking:
                    Flanking(e, f, count, scale);
                    return;
                case PropPlacement.Around:
                    if (f.Focal.HasValue)
                        GoRound(e, HubOf(f), count, scale);
                    return;
                case PropPlacement.Corner:
                    if (pattern == PropPattern.Heap)
                        Heap(e, f, count, scale);
                    else
                        InCorners(e, f, count, scale);
                    return;
                case PropPlacement.WallAdjacent:
                    if (e.Box.Body == PropBody.Hanging || (e.Box.Body == PropBody.Flat && pattern != PropPattern.Row))
                        pattern = PropPattern.Scattered;
                    if (pattern == PropPattern.Row)
                        InRow(e, f, count, scale);
                    else if (pattern == PropPattern.Heap)
                        Heap(e, f, count, scale);
                    else if (pattern == PropPattern.Spread)
                        SpreadOut(e, f, count, scale);
                    else
                        AlongWallsAnywhere(e, f, count);
                    return;
                default:
                    if (e.Placeholder == DungeonPrimitive.Sarcophagus && f.Compact)
                        AlongAisle(e, f, count, scale);
                    else if (e.Placeholder == DungeonPrimitive.Bench && f.Tables.Count > 0)
                        BesideTables(e, f, count, scale);
                    else if (wallThing)
                        AlongWallsAnywhere(e, f, count);
                    else
                        Scatter(e, f, count);
                    return;
            }
        }

        // ------------------------------------------------------------------ arrangements

        /// <summary>In the middle of the room, facing the way in; several in a line along the room (tables), the rest nowhere.</summary>
        private void InTheMiddle(PropInfo e, RoomFrame f, int count, float scale)
        {
            if (!f.Compact)
            {
                // Streets and long galleries have no middle.
                Scatter(e, f, count);
                return;
            }
            float w = e.Box.Width * scale / Cs, d = e.Box.Depth * scale / Cs;
            bool table = IsTable(e.Placeholder);
            bool northSouth = f.Inner.height > f.Inner.width || (f.Inner.height == f.Inner.width && f.Focus.IsVertical());
            // Tables lie along the room; altars, wells and pedestals face whoever comes in.
            Dir4 facing = f.Focus.Opposite();
            if (table && w > d * 1.15f)
                facing = northSouth ? Dir4.East : Dir4.South;
            Vector2 line = northSouth ? Vector2.up : Vector2.right;
            bool across = facing.IsVertical() == northSouth;   // its depth lies along the line
            float length = across ? d : w;
            float room = (northSouth ? f.Inner.height : f.Inner.width) - 1.4f;
            float gap = Mathf.Max((table ? 1.1f : 1.6f) / Cs, e.Spacing - length > 0f && !table ? Mathf.Min(e.Spacing - length, 2.5f) : 0f);
            while (count > 1 && count * length + (count - 1) * gap > room)
                count--;
            Vector2 offset = CentreOffset(e.Box, facing, scale);
            // Off the middle only where the middle is taken (a pillar, a core) - a mosaic lies in the middle or nowhere.
            float[] shifts = { 0f, 1f, -1f, 2f, -2f, 3f, -3f };
            float farthest = dressing && e.Box.Body == PropBody.Cover ? 0.1f : 3.1f;
            Vector2 side = northSouth ? Vector2.right : Vector2.up;
            for (int k = 0; k < count; k++)
            {
                float at = (k - (count - 1) * 0.5f) * (length + gap);
                bool done = false;
                for (int a = 0; a < shifts.Length && !done; a++)
                    for (int b = 0; b < shifts.Length && !done; b++)
                    {
                        if (Mathf.Abs(shifts[a]) + Mathf.Abs(shifts[b]) > farthest || (count > 1 && a > 0))
                            continue;
                        Vector2 centre = f.Middle + line * (at + shifts[a]) + side * shifts[b];
                        Vector2 pivot = centre - offset;
                        if (!Put(e, f, CellOf(centre), pivot, facing.Yaw(), scale, 0.1f))
                            continue;
                        done = true;
                        Remember(e, f, facing, scale, centre);
                    }
            }
        }

        private static bool IsTable(DungeonPrimitive kind) =>
            kind == DungeonPrimitive.Table || kind == DungeonPrimitive.LongTable || kind == DungeonPrimitive.MapTable || kind == DungeonPrimitive.Workbench;

        /// <summary>From the pivot to the middle of the box, for something facing <paramref name="facing"/> (cells).</summary>
        private Vector2 CentreOffset(in PropBox box, Dir4 facing, float scale)
        {
            float x = (box.Min.x + box.Max.x) * 0.5f * scale / Cs, z = (box.Min.z + box.Max.z) * 0.5f * scale / Cs;
            return (Vector2)facing.Right().Delta() * x + (Vector2)facing.Delta() * z;
        }

        /// <summary>The room's centrepiece and its tables, for what goes beside them.</summary>
        private void Remember(PropInfo e, RoomFrame f, Dir4 facing, float scale, Vector2 centre)
        {
            RoomFrame.Thing last = f.Things[f.Things.Count - 1];
            if (IsTable(e.Placeholder))
            {
                bool wide = last.X1 - last.X0 >= last.Y1 - last.Y0;
                f.Tables.Add(new RoomFrame.Table
                {
                    Centre = new Vector2((last.X0 + last.X1) * 0.5f, (last.Y0 + last.Y1) * 0.5f),
                    Along = wide ? Vector2.right : Vector2.up,
                    HalfLength = (wide ? last.X1 - last.X0 : last.Y1 - last.Y0) * 0.5f,
                    HalfWidth = (wide ? last.Y1 - last.Y0 : last.X1 - last.X0) * 0.5f,
                });
            }
            else if (f.Focal == null && last.Body == PropBody.Solid)
            {
                f.Focal = last;
                f.FocalFacing = facing;
                f.KeepReachable(centre + (Vector2)facing.Delta() * (Mathf.Max(last.X1 - last.X0, last.Y1 - last.Y0) * 0.5f + 0.6f), facing.Delta());
            }
        }

        private int CellOf(Vector2 at)
        {
            int x = Mathf.FloorToInt(at.x), y = Mathf.FloorToInt(at.y);
            return g.InBounds(x, y) ? g.Index(x, y) : -1;
        }

        /// <summary>Against the wall people look at when they come in, in its middle; more of them evenly beside it.</summary>
        private void AtFocalWall(PropInfo e, RoomFrame f, int count, float scale)
        {
            float w = e.Box.Width * scale / Cs;
            foreach (Dir4 side in new[] { f.Focus, f.Focus.Left(), f.Focus.Right(), f.Focus.Opposite() })
            {
                WallRun run = f.CentralRun(side, w + 0.1f, out _);
                if (run == null)
                    continue;
                float u = Nearest(f, e.Box, run, run.Project(f.Middle), scale, e.HeightOffset);
                if (u < 0f || !PutOnWall(e, f, run, u, scale))
                    continue;
                Remember(e, f, side.Opposite(), scale, run.At(u));
                for (int k = 1; k < count; k++)
                {
                    float beside = ((k + 1) / 2) * (w + GapOf(e) / Cs + 0.6f) * ((k & 1) == 0 ? -1f : 1f);
                    if (u + beside > w * 0.5f && u + beside < run.Length - w * 0.5f)
                        PutOnWall(e, f, run, u + beside, scale);
                }
                return;
            }
            // No wall long enough (a round room): anywhere against a wall, else in the middle (not what hangs on walls).
            int before = placements.Count;
            AlongWallsAnywhere(e, f, 1);
            if (placements.Count == before && e.Box.Body != PropBody.Wall)
                InTheMiddle(e, f, 1, scale);
        }

        /// <summary>The free position on a wall nearest to <paramref name="wanted"/> (cells along it), or -1.</summary>
        private float Nearest(RoomFrame f, in PropBox box, WallRun run, float wanted, float scale, float height, float gap = 0.05f)
        {
            float w = box.Width * scale / Cs, depth = box.Depth * scale / Cs;
            bool stands = box.Body != PropBody.Wall && box.Body != PropBody.Hanging;
            float best = -1f, bestDistance = float.MaxValue;
            foreach (Vector2 span in f.Spans(run, depth, height + box.Min.y * scale, height + box.Max.y * scale, stands, gap / Cs))
            {
                if (span.y - span.x < w)
                    continue;
                float u = Mathf.Clamp(wanted, span.x + w * 0.5f, span.y - w * 0.5f);
                float distance = Mathf.Abs(u - wanted);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = u;
                }
            }
            return best;
        }

        /// <summary>
        /// Evenly round the room, counted from the middle of the focal wall both ways - so a plain room's left side mirrors
        /// its right - and evenly spaced on each wall.
        /// </summary>
        private void SpreadOut(PropInfo e, RoomFrame f, int count, float scale)
        {
            float w = e.Box.Width * scale / Cs;
            List<WallRun> all = f.Runs;
            if (!f.Compact || (e.Box.Body == PropBody.Solid && f.CoreRuns.Count > 0 && f.Area.Cells.Count > 200))
            {
                all = new List<WallRun>(f.Runs);
                all.AddRange(f.CoreRuns);
            }
            var runs = new List<WallRun>();
            float total = 0f;
            foreach (WallRun run in all)
                if (run.Length >= w + 0.2f)
                {
                    runs.Add(run);
                    total += run.Length;
                }
            if (runs.Count == 0)
                return;
            float step = Mathf.Max(w + 0.3f, e.Spacing);
            var share = new int[runs.Count];
            if (!f.Compact)
            {
                // Streets, long galleries: one every so many cells along their walls.
                float each = Mathf.Max(step, total / count), at = each * 0.5f;
                for (int i = 0; i < runs.Count; i++)
                    for (; at < runs[i].Length; at += each)
                        share[i]++;
                float rest = 0f;
                for (int i = 0; i < runs.Count; i++)
                {
                    rest += runs[i].Length;
                    share[i] = Mathf.Min(Mathf.FloorToInt(rest / each), Mathf.CeilToInt(runs[i].Length / each));
                    rest -= share[i] * each;
                }
            }
            else
            {
                for (int k = 0; k < count; k++)
                {
                    // 0, then left and right of it... (or half a step to each side, for an even number).
                    float at = (count & 1) == 1 ? ((k + 1) / 2) * ((k & 1) == 0 ? 1f : -1f) : (k / 2 + 0.5f) * ((k & 1) == 0 ? 1f : -1f);
                    at *= f.Around / count;
                    int best = -1;
                    float bestScore = float.MaxValue;
                    for (int i = 0; i < runs.Count; i++)
                    {
                        WallRun run = runs[i];
                        if (share[i] + 1 > Mathf.Max(1, Mathf.FloorToInt((run.Length - w) / step + 1.01f)))
                            continue;   // no room for another
                        float into = Mathf.Repeat(at - run.Start + f.Around * 0.5f, f.Around) - f.Around * 0.5f;
                        float off = into < 0f ? -into : Mathf.Max(0f, into - run.Length);
                        // (Rounded, and of equally near walls the longer one: the same choice on the left and the right.)
                        float score = Mathf.Round(off * 4f) * 0.25f - Mathf.Min(run.Length, 20) * 0.004f + share[i] * 0.3f * step / Mathf.Max(1f, run.Length);
                        if (score < bestScore - 1e-4f)
                        {
                            bestScore = score;
                            best = i;
                        }
                    }
                    if (best >= 0)
                        share[best]++;
                }
            }
            for (int i = 0; i < runs.Count; i++)
            {
                WallRun run = runs[i];
                for (int k = 0; k < share[i]; k++)
                {
                    float wanted = (k + 0.5f) / share[i] * run.Length;
                    if (run.Pilasters.Count > 0 && share[i] <= run.Pilasters.Count + 1)
                        wanted = run.BayMiddle(wanted);
                    float u = Nearest(f, e.Box, run, wanted, scale, e.HeightOffset);
                    if (u >= 0f && Mathf.Abs(u - wanted) <= Mathf.Max(1.5f, run.Length * 0.35f / share[i]))
                        PutOnWall(e, f, run, u, scale);
                }
            }
        }

        /// <summary>Side by side along a wall - or, for more of them, half on each of the two walls beside the focal wall.</summary>
        private void InRow(PropInfo e, RoomFrame f, int count, float scale)
        {
            float w = e.Box.Width * scale / Cs, depth = e.Box.Depth * scale / Cs, gap = GapOf(e) / Cs;
            bool stands = e.Box.Body != PropBody.Wall;
            float low = e.HeightOffset + e.Box.Min.y * scale, high = e.HeightOffset + e.Box.Max.y * scale;
            var places = new List<(WallRun run, Vector2 span, int fits)>();
            foreach (WallRun run in f.Runs)
                foreach (Vector2 span in f.Spans(run, depth, low, high, stands, 0.06f / Cs))
                {
                    int fits = Mathf.FloorToInt((span.y - span.x + gap) / (w + gap));
                    if (fits > 0)
                        places.Add((run, span, fits));
                }
            if (places.Count == 0)
                return;

            int Fill((WallRun run, Vector2 span, int fits) place, int n)
            {
                n = Mathf.Min(n, place.fits);
                float length = n * w + (n - 1) * gap, from = (place.span.x + place.span.y - length) * 0.5f;
                int done = 0;
                for (int k = 0; k < n; k++)
                    if (PutOnWall(e, f, place.run, from + w * 0.5f + k * (w + gap), scale))
                    {
                        done++;
                        if (IsTable(e.Placeholder))
                            Remember(e, f, place.run.Side.Opposite(), scale, place.run.At(from + w * 0.5f + k * (w + gap)));
                    }
                return done;
            }

            if (count >= 4)
            {
                // Two facing walls, as alike as can be.
                int half = (count + 1) / 2, a = -1, b = -1;
                float best = float.MinValue;
                for (int i = 0; i < places.Count; i++)
                    for (int j = 0; j < places.Count; j++)
                    {
                        if (places[i].run.Side != f.Focus.Left() || places[j].run.Side != f.Focus.Right())
                            continue;
                        float li = places[i].span.y - places[i].span.x, lj = places[j].span.y - places[j].span.x;
                        float score = Mathf.Min(half, Mathf.Min(places[i].fits, places[j].fits)) * 4f - Mathf.Abs(li - lj);
                        if (score > best)
                        {
                            best = score;
                            a = i;
                            b = j;
                        }
                    }
                if (a >= 0 && Mathf.Min(places[a].fits, places[b].fits) >= Mathf.Max(2, half - 1))
                {
                    int n = Mathf.Min(half, Mathf.Min(places[a].fits, places[b].fits));
                    count -= Fill(places[a], n) + Fill(places[b], n);
                    if (count <= 0)
                        return;
                    places.RemoveAt(Mathf.Max(a, b));
                    places.RemoveAt(Mathf.Min(a, b));
                }
            }
            // The longest free walls, rather not the one with the door.
            var order = new List<(float score, int index)>();
            for (int i = 0; i < places.Count; i++)
            {
                Dir4 side = places[i].run.Side;
                float score = Mathf.Min(places[i].fits, count) + (side == f.Focus ? 0.45f : side == f.Front ? -0.8f : 0f) + rng.Range(0f, 0.4f);
                order.Add((score, i));
            }
            order.Sort((x, y) => y.score.CompareTo(x.score));
            foreach ((float _, int index) in order)
            {
                if (count <= 0 || Full)
                    return;
                count -= Fill(places[index], count);
            }
        }

        /// <summary>Inner corners of the room: the two beside the focal wall first, then the two beside the way in.</summary>
        private List<(Vector2 at, Dir4 wall, Dir4 other, int cell)> Corners(RoomFrame f)
        {
            Vector2 back = f.Focus.Delta(), right = f.Focus.Right().Delta();
            var best = new (float score, Vector2 at, Dir4 wall, Dir4 other, int cell)[4];
            for (int q = 0; q < 4; q++)
                best[q].score = float.MinValue;
            foreach (WallRun run in f.Runs)
            {
                if (!run.CornerAfter)
                    continue;
                Vector2 at = run.At(run.Length), off = at - f.Middle;
                float b = Vector2.Dot(off, back), r = Vector2.Dot(off, right);
                int q = (b >= 0f ? 0 : 2) + (r >= 0f ? 1 : 0);
                float score = Mathf.Abs(b) + Mathf.Abs(r) - Mathf.Abs(Mathf.Abs(b) - Mathf.Abs(r)) * 0.2f;
                if (score > best[q].score)
                    best[q] = (score, at, run.Side, run.Side.Right(), run.Cells[run.Length - 1]);
            }
            var list = new List<(Vector2, Dir4, Dir4, int)>();
            foreach (var c in best)
                if (c.score > float.MinValue)
                    list.Add((c.at, c.wall, c.other, c.cell));
            return list;
        }

        /// <summary>In the room's corners, in pairs: beside the focal wall first.</summary>
        private void InCorners(PropInfo e, RoomFrame f, int count, float scale)
        {
            var corners = Corners(f);
            if (corners.Count == 0)
            {
                // A round room: evenly along its wall.
                if (e.Box.Body == PropBody.Solid)
                    SpreadOut(e, f, count, scale);
                return;
            }
            if (count == 1)
                corners.Reverse(0, Mathf.Min(corners.Count, rng.Chance(0.5f) ? 2 : 1));
            foreach (var corner in corners)
            {
                if (count <= 0)
                    return;
                Vector2 into = -((Vector2)corner.wall.Delta() + (Vector2)corner.other.Delta());
                if (e.Box.Body == PropBody.Wall)
                {
                    // Across the corner (cobwebs): its pivot on the diagonal, as far out as it is deep.
                    float yaw = Mathf.Atan2(into.x, into.y) * Mathf.Rad2Deg;
                    Vector2 pivot = corner.at + into.normalized * (e.Box.Back * scale / Cs);
                    if (Hung(e, f, corner.cell, pivot, yaw, scale))
                        count--;
                    continue;
                }
                // Against both walls, facing the way in (or the room, beside the way in).
                Dir4 facing = corner.wall.IsVertical() == f.Focus.IsVertical() ? corner.wall.Opposite() : corner.other.Opposite();
                Vector2 centre = CornerSpot(e.Box, corner.at, corner.wall, corner.other, facing, scale, 0.05f);
                if (Put(e, f, corner.cell, centre - CentreOffset(e.Box, facing, scale), facing.Yaw(), scale))
                    count--;
            }
            // More than corners: beside doors and along the walls.
            if (count > 0 && e.Box.Body == PropBody.Solid && e.PerHundredCells > 0f)
                SpreadOut(e, f, count, scale);
        }

        /// <summary>Hangs something that may touch what is there (a cobweb over a shelf).</summary>
        private bool Hung(PropInfo e, RoomFrame f, int cell, Vector2 pivot, float yaw, float scale)
        {
            if (Full || Hash(e).AnyWithin(pivot, 0.5f))
                return false;
            placements.Add(new Placement
            {
                Kind = e.Kind, Table = PlacementTable.Props, Entry = e.Index, Floor = floor.Index, Area = f.Area.Id, Cell = pivot,
                Height = g.FloorHeight[cell] + e.HeightOffset, Yaw = Mathf.Repeat(yaw, 360f), Group = -1, Scale = scale,
            });
            Hash(e).Add(pivot, e.Index, 0.2f);
            return true;
        }

        /// <summary>The middle of a box pushed into a corner.</summary>
        private Vector2 CornerSpot(in PropBox box, Vector2 corner, Dir4 wallA, Dir4 wallB, Dir4 facing, float scale, float gap)
        {
            gap += Plinth(box);
            float w = (box.Width * scale * 0.5f + gap) / Cs, d = (box.Depth * scale * 0.5f + gap) / Cs;
            float a = wallA.IsVertical() == facing.IsVertical() ? d : w, b = wallB.IsVertical() == facing.IsVertical() ? d : w;
            return corner - (Vector2)wallA.Delta() * a - (Vector2)wallB.Delta() * b;
        }

        /// <summary>Close together in a corner: one in it, the next beside it along both walls, then in front, a little askew.</summary>
        private void Heap(PropInfo e, RoomFrame f, int count, float scale)
        {
            float size = Mathf.Max(e.Box.Width, e.Box.Depth) * scale;
            float step = (size + GapOf(e)) / Cs;
            var corners = new List<(Vector2 at, Dir4 a, Dir4 b)>();
            foreach (WallRun run in f.Runs)
                if (run.CornerAfter)
                    corners.Add((run.At(run.Length), run.Side, run.Side.Right()));
            rng.Shuffle(corners);
            // Where things are heaped already, and otherwise well away from the ways in.
            corners.Sort((x, y) => CornerScore(f, y.at).CompareTo(CornerScore(f, x.at)));
            foreach (var corner in corners)
            {
                int placed = 0;
                Vector2 da = -(Vector2)corner.a.Delta(), db = -(Vector2)corner.b.Delta();
                Dir4 facing = corner.a.Opposite();
                Vector2 first = CornerSpot(e.Box, corner.at, corner.a, corner.b, facing, scale, 0.04f);
                // Rows out from the corner: (0,0) (1,0) (0,1) (1,1) (2,0) (0,2)...
                for (int ring = 0; ring <= 4 && placed < count; ring++)
                    for (int i = ring; i >= 0 && placed < count; i--)
                    {
                        int j = ring - i;
                        if (i > 3 || j > 2 || (i > 1 && j > 1))
                            continue;
                        // Along the longer way first on every second heap, so heaps differ.
                        Vector2 centre = first + (da * j + db * i) * step;
                        float turn = i == 0 && j == 0 ? 0f : rng.Range(-14f, 14f);
                        bool round = e.Placeholder == DungeonPrimitive.Barrel || e.Placeholder == DungeonPrimitive.Urn;
                        float yaw = facing.Yaw() + (round ? 90f * rng.Range(0, 4) : turn);
                        Vector2 nudge = i + j > 0 ? (da * rng.Range(0f, 0.05f) + db * rng.Range(0f, 0.05f)) * (Mathf.Abs(turn) * 0.1f) : Vector2.zero;
                        // Turned a little it needs a little more room: its corners stay out of the walls.
                        if (!round)
                            nudge += (da + db) * (size * 0.5f * (Mathf.Sin(Mathf.Abs(turn) * Mathf.Deg2Rad) + Mathf.Cos(turn * Mathf.Deg2Rad) - 1f) / Cs);
                        Vector2 pivot = centre + nudge - Rotate(new Vector2((e.Box.Min.x + e.Box.Max.x) * 0.5f, (e.Box.Min.z + e.Box.Max.z) * 0.5f) * (scale / Cs), yaw);
                        if (Put(e, f, CellOf(centre), pivot, yaw, scale, 0f))
                            placed++;
                    }
                if (placed == 0)
                    continue;
                if (f.HeapCorner == null)
                    f.HeapCorner = corner.at;
                return;
            }
        }

        private float CornerScore(RoomFrame f, Vector2 corner)
        {
            float score = 0f;
            if (f.HeapCorner.HasValue)
                score += (f.HeapCorner.Value - corner).sqrMagnitude < 0.01f ? 50f : 0f;
            float door = 6f;
            foreach (int c in f.Doorsteps)
                door = Mathf.Min(door, (CellPos(c) - corner).magnitude);
            return score + Mathf.Round(door);
        }

        /// <summary>A vector given for yaw 0 (x right, y forward), turned.</summary>
        private static Vector2 Rotate(Vector2 v, float yaw)
        {
            float rad = yaw * Mathf.Deg2Rad, sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
            return new Vector2(v.x * cos + v.y * sin, v.y * cos - v.x * sin);
        }

        /// <summary>
        /// In rows on both sides of an aisle that runs from the way in to the focal wall: pews face that wall, sarcophagi and
        /// beds lie with their feet to the aisle.
        /// </summary>
        private void AlongAisle(PropInfo e, RoomFrame f, int count, float scale)
        {
            bool pews = e.Placeholder == DungeonPrimitive.Bench || e.Placeholder == DungeonPrimitive.Chair || e.Placeholder == DungeonPrimitive.LongTable;
            float w = e.Box.Width * scale / Cs, d = e.Box.Depth * scale / Cs;
            float across = pews ? w : d, along = pews ? d : w;
            float gap = (pews ? 0.85f : GapOf(e)) / Cs, aisle = (pews ? 1.7f : 1.5f) / Cs;
            Vector2 back = f.Focus.Delta(), right = f.Focus.Right().Delta();
            bool vertical = f.Focus.IsVertical();
            float depth = vertical ? f.Inner.height : f.Inner.width, width = vertical ? f.Inner.width : f.Inner.height;
            Vector2 middle = f.Middle;
            if (f.Focal.HasValue && f.FocalFacing == f.Focus.Opposite())
            {
                // The aisle leads straight to the altar (and to the carpet before it), also when that isn't in the middle of its wall.
                RoomFrame.Thing focal = f.Focal.Value;
                float beside = Vector2.Dot(new Vector2((focal.X0 + focal.X1) * 0.5f, (focal.Y0 + focal.Y1) * 0.5f) - middle, right);
                if (Mathf.Abs(beside) < width * 0.25f)
                {
                    middle += right * beside;
                    width += Mathf.Abs(beside) * 2f;   // (more room on one side; on the other what finds none stays away)
                }
            }
            // Leave room before the focal wall (its altar, its throne) and inside the door.
            float from = -depth * 0.5f + 1.2f, to = depth * 0.5f - (f.Focal.HasValue || pews ? 2.1f : 0.6f);
            int columns = Mathf.Max(1, Mathf.FloorToInt((width * 0.5f - aisle * 0.5f + gap) / (across + gap)));
            int rows = Mathf.FloorToInt((to - from + gap) / (along + gap));
            if (rows < 1)
                return;
            int wanted = Mathf.CeilToInt(count * 0.5f);
            if (rows > wanted)
            {
                // Fewer rows than would fit: farther apart, nearer the focal wall.
                float spare = (to - from) - (wanted * along + (wanted - 1) * gap);
                rows = wanted;
                gap += Mathf.Min(0.5f, spare / (rows + 1f));
            }
            float used = rows * along + (rows - 1) * gap, start = pews ? to - used : (from + to - used) * 0.5f;
            int placed = 0;
            for (int column = 0; column < columns && placed < count; column++)
                for (int row = rows - 1; row >= 0 && placed < count; row--)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector2 centre = middle + back * (start + along * 0.5f + row * (along + gap)) + right * (side * (aisle * 0.5f + across * 0.5f + column * (across + gap)));
                        Dir4 facing = pews ? f.Focus : (side < 0 ? f.Focus.Right() : f.Focus.Left());
                        if (Put(e, f, CellOf(centre), centre - CentreOffset(e.Box, facing, scale), facing.Yaw(), scale, 0.05f))
                            placed++;
                    }
            if (placed == 0)
                InRow(e, f, count, scale);
        }

        /// <summary>
        /// A carpet from the foot of the room's centrepiece (a throne, a chapel's statue) towards the way in: pieces laid end to
        /// end, up to <paramref name="count"/>, never into the door.
        /// </summary>
        private void CarpetRun(PropInfo e, RoomFrame f, int count, float scale)
        {
            if (!f.Compact || !f.Focal.HasValue)
                return;
            RoomFrame.Thing focal = f.Focal.Value;
            Vector2 ahead = f.FocalFacing.Delta();
            float deep = (f.FocalFacing.IsVertical() ? focal.Y1 - focal.Y0 : focal.X1 - focal.X0) * 0.5f;
            Vector2 foot = new Vector2((focal.X0 + focal.X1) * 0.5f, (focal.Y0 + focal.Y1) * 0.5f) + ahead * (deep + 0.02f);
            float length = e.Box.Depth * scale / Cs;
            Vector2 offset = CentreOffset(e.Box, f.FocalFacing, scale);
            for (int k = 0; k < count; k++)
            {
                int end = CellOf(foot + ahead * (length * (k + 1) + 0.35f));
                Vector2 centre = foot + ahead * (length * (k + 0.5f));
                if (end < 0 || g.Area[end] != f.Area.Id || !Put(e, f, CellOf(centre), centre - offset, f.FocalFacing.Yaw(), scale, -0.01f))
                    return;
            }
        }

        /// <summary>Along both long sides of the room's tables, facing them.</summary>
        private void BesideTables(PropInfo e, RoomFrame f, int count, float scale)
        {
            float w = e.Box.Width * scale / Cs, d = e.Box.Depth * scale / Cs;
            bool any = false;
            for (int t = 0; t < f.Tables.Count && count > 0; t++)
            {
                RoomFrame.Table table = f.Tables[t];
                int each = Mathf.Max(1, Mathf.FloorToInt((table.HalfLength * 2f + 0.15f) / (w + 0.1f / Cs)));
                // (Shared among the tables that are left, so none stands without a seat.)
                each = Mathf.Min(each, Mathf.Max(1, Mathf.CeilToInt(count / (2f * (f.Tables.Count - t)))));
                Vector2 out1 = new Vector2(table.Along.y, -table.Along.x);
                for (int side = 0; side < 2 && count > 0; side++)
                {
                    Vector2 outward = side == 0 ? out1 : -out1;
                    Dir4 facing = Dir4Util.FromDelta(Mathf.RoundToInt(-outward.x), Mathf.RoundToInt(-outward.y));
                    for (int k = 0; k < each && count > 0; k++)
                    {
                        float at = ((k + 0.5f) / each * 2f - 1f) * table.HalfLength;
                        Vector2 centre = table.Centre + table.Along * at + outward * (table.HalfWidth + 0.06f / Cs + d * 0.5f);
                        if (!Put(e, f, CellOf(centre), centre - CentreOffset(e.Box, facing, scale), facing.Yaw(), scale, 0f))
                            continue;
                        any = true;
                        count--;
                        table.Seats++;
                    }
                }
                f.Tables[t] = table;
            }
            // No table: benches stand along a wall.
            if (!any && f.Tables.Count == 0 && e.Placeholder == DungeonPrimitive.Bench)
                InRow(e, f, Mathf.Min(count, 2), scale);
        }

        /// <summary>In pairs left and right of the centrepiece, or of the middle of the focal wall.</summary>
        private void Flanking(PropInfo e, RoomFrame f, int count, float scale)
        {
            float w = e.Box.Width * scale / Cs;
            Dir4 behind = f.Focal.HasValue ? f.FocalFacing.Opposite() : f.Focus;
            WallRun run = f.CentralRun(behind, 1f, out _);
            float u0 = run != null ? run.Project(f.Middle) : 0f;
            float half = 0.6f / Cs;
            Vector2 right = behind.Right().Delta();
            bool free = false;
            Vector2 centre = f.Middle;
            if (f.Focal.HasValue)
            {
                RoomFrame.Thing focal = f.Focal.Value;
                centre = new Vector2((focal.X0 + focal.X1) * 0.5f, (focal.Y0 + focal.Y1) * 0.5f);
                half = (behind.IsVertical() ? focal.X1 - focal.X0 : focal.Y1 - focal.Y0) * 0.5f;
                // It stands free in the room: things go beside it there, unless they hang on walls.
                free = run == null || Mathf.Abs(Vector2.Dot(centre - run.From, run.Out)) > 1.6f;
                if (run != null)
                    u0 = run.Project(centre);
            }
            // (The finishing touches come after the candles and statues that stand there already: farther out, then.)
            int farther = dressing ? 3 : 1;
            for (int k = 0; k < count; k++)
            {
                int sign = (k & 1) == 0 ? -1 : 1;
                for (int step = k / 2; step < k / 2 + farther; step++)
                {
                    float off = half + 0.25f / Cs + w * 0.5f + step * (w + 0.5f / Cs);
                    if (free && e.Box.Body != PropBody.Wall)
                    {
                        Vector2 at = centre + right * (sign * off);
                        Dir4 facing = behind.Opposite();
                        if (Put(e, f, CellOf(at), at - CentreOffset(e.Box, facing, scale), facing.Yaw(), scale))
                            break;
                    }
                    else if (run != null)
                    {
                        float wanted = u0 + sign * off, u = Nearest(f, e.Box, run, wanted, scale, e.HeightOffset);
                        if (u >= 0f && Mathf.Abs(u - wanted) < 1f && PutOnWall(e, f, run, u, scale))
                            break;
                    }
                }
            }
        }

        /// <summary>Against (or on) the walls, anywhere.</summary>
        private void AlongWallsAnywhere(PropInfo e, RoomFrame f, int count)
        {
            var runs = new List<WallRun>(f.Runs);
            runs.AddRange(f.CoreRuns);
            for (int k = 0; k < count && !Full; k++)
            {
                float scale = e.Scale.Random(rng), w = e.Box.Width * scale / Cs;
                float total = 0f;
                foreach (WallRun run in runs)
                    total += run.Length >= w + 0.2f ? run.Length : 0f;
                if (total <= 0f)
                    return;
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    float at = rng.Range(0f, total);
                    foreach (WallRun run in runs)
                    {
                        if (run.Length < w + 0.2f)
                            continue;
                        if (at >= run.Length)
                        {
                            at -= run.Length;
                            continue;
                        }
                        float u = Nearest(f, e.Box, run, at, scale, e.HeightOffset);
                        bool ok = u >= 0f && Mathf.Abs(u - at) < 1.5f;
                        if (ok)
                        {
                            Vector2 pivot = AgainstWall(e.Box, run, u, scale, out _);
                            ok = !(e.Spacing > 0f && Hash(e).AnyWithin(pivot, e.Spacing * (attempt < 5 ? 1f : 0.6f))) &&
                                 !(e.AwayFromMobs > 0f && mobs.AnyWithin(pivot, e.AwayFromMobs)) && PutOnWall(e, f, run, u, scale);
                        }
                        if (ok)
                            attempt = 100;
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Here and there on the floor. Square things lie square with the room, plates on its tiles; candles, bones and the like
        /// lie as they fell, mostly beside a wall or a piece of furniture.
        /// </summary>
        private void Scatter(PropInfo e, RoomFrame f, int count)
        {
            var cells = new List<int>(f.Area.Cells);
            bool plate = e.Placeholder == DungeonPrimitive.SpikeTrap || e.Placeholder == DungeonPrimitive.FireTrap ||
                         e.Placeholder == DungeonPrimitive.GasVent || e.Placeholder == DungeonPrimitive.PressurePlate;
            bool small = e.Box.Body == PropBody.Flat && !plate && e.Box.Width < 1.2f && e.Kind != PlacementKind.Hazard;
            for (int k = 0; k < count && !Full; k++)
            {
                rng.Shuffle(cells);
                float scale = e.Scale.Random(rng);
                int tries = 0;
                foreach (int c in cells)
                {
                    if (++tries > 40)
                        break;
                    if (Blocked(c) || NearDoor(c) || (e.Placement == PropPlacement.OffPath && g.Has(c, CellFlags.MainPath | CellFlags.Chokepoint)))
                        continue;
                    Vector2 pos = CellPos(c);
                    float yaw = 0f;
                    if (e.Box.Body == PropBody.Solid && !(e.Placeholder == DungeonPrimitive.EggSac))
                    {
                        // Square with the room, its back to the nearest wall.
                        Vector2 off = pos - f.Middle;
                        Dir4 facing = Mathf.Abs(off.x) * f.Inner.height > Mathf.Abs(off.y) * f.Inner.width ? (off.x > 0f ? Dir4.West : Dir4.East) : (off.y > 0f ? Dir4.South : Dir4.North);
                        yaw = facing.Yaw() + rng.Range(-6f, 6f);
                        pos += new Vector2(rng.Range(-0.2f, 0.2f), rng.Range(-0.2f, 0.2f));
                    }
                    else if (!plate)
                    {
                        yaw = rng.Range(0f, 360f);
                        pos += new Vector2(rng.Range(-0.2f, 0.2f), rng.Range(-0.2f, 0.2f));
                        // Beside something, for most of the tries.
                        if (small && tries < 25 && wall[c] >= 1.6f && !BesideFurniture(c))
                            continue;
                    }
                    if (e.Spacing > 0f && Hash(e).AnyWithin(pos, e.Spacing * (tries < 25 ? 1f : 0.7f)))
                        continue;
                    if (e.AwayFromMobs > 0f && mobs.AnyWithin(pos, e.AwayFromMobs))
                        continue;
                    if (Put(e, f, c, pos, yaw, scale, 0.06f))
                        break;
                }
            }
        }

        private bool BesideFurniture(int cell)
        {
            for (int d = 0; d < 4; d++)
            {
                int nb = g.Neighbor(cell, d);
                if (nb >= 0 && g.Has(nb, CellFlags.Occupied))
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ loot

        /// <summary>
        /// A place for a chest in a built room: against the focal wall, the first in its middle and the others beside it; a
        /// lone chest of an ordinary room somewhere along the walls people see when they come in. Urns stand in corners.
        /// </summary>
        private bool LootSpot(LootInfo entry, RoomFrame f, bool treasure, List<int> only, out int cell, out Vector2 pos, out float yaw)
        {
            cell = -1;
            pos = default;
            yaw = 0f;
            float w = entry.Box.Width / Cs;
            if (entry.Placement == PropPlacement.Corner)
            {
                var corners = new List<(Vector2 at, Dir4 a, Dir4 b, int cell)>();
                foreach (WallRun run in f.Runs)
                    if (run.CornerAfter)
                        corners.Add((run.At(run.Length), run.Side, run.Side.Right(), run.Cells[run.Length - 1]));
                rng.Shuffle(corners);
                corners.Sort((x, y) => CornerScore(f, y.at).CompareTo(CornerScore(f, x.at)));
                foreach (var c in corners)
                {
                    if (only != null && !only.Contains(c.cell))
                        continue;
                    Dir4 facing = c.a.Opposite();
                    Vector2 centre = CornerSpot(entry.Box, c.at, c.a, c.b, facing, 1f, 0.05f);
                    Vector2 pivot = centre - CentreOffset(entry.Box, facing, 1f);
                    if (!f.Fits(ThingAt(entry.Box, pivot, facing.Yaw(), 1f, 0f), 0.05f) || !AtHand(entry.Box, pivot, facing.Yaw(), 1f))
                        continue;
                    cell = c.cell;
                    pos = pivot;
                    yaw = facing.Yaw();
                    return true;
                }
            }
            var choices = new List<(float score, WallRun run, float at)>();
            foreach (WallRun run in f.Runs)
            {
                if (run.Length < w + 0.1f)
                    continue;
                float u0 = run.Project(f.Middle);
                bool central = u0 > w * 0.5f && u0 < run.Length - w * 0.5f;
                if (treasure)
                    choices.Add(((run.Side == f.Focus ? 6f : run.Side == f.Front ? 0f : 3f) + (central ? 1f : 0f) + run.Length * 0.02f, run, central ? u0 : run.Length * 0.5f));
                else
                    choices.Add(((run.Side == f.Focus ? 2f : run.Side == f.Front ? 0f : 1.2f) + rng.Range(0f, 1.6f), run, central && rng.Chance(0.5f) ? u0 : rng.Range(0.15f, 0.85f) * run.Length));
            }
            choices.Sort((x, y) => y.score.CompareTo(x.score));
            for (int pass = 0; pass < 2; pass++)
                foreach (var choice in choices)
                {
                    // A little air between chests, less when the room is full.
                    float u = Nearest(f, entry.Box, choice.run, choice.at, 1f, 0f, pass == 0 ? 0.7f : 0.15f);
                    if (u < 0f || (only != null && !only.Contains(choice.run.CellAt(u))))
                        continue;
                    Vector2 pivot = AgainstWall(entry.Box, choice.run, u, 1f, out float facing, 0.03f);
                    if (!f.Fits(ThingAt(entry.Box, pivot, facing, 1f, 0f)) || !AtHand(entry.Box, pivot, facing, 1f))
                        continue;
                    cell = choice.run.CellAt(u);
                    pos = pivot;
                    yaw = facing;
                    return true;
                }
            return false;
        }

        /// <summary>
        /// A place for a lever or a valve in a built room: on a wall, someone can stand in front of it, and at least
        /// <paramref name="apart"/> cells from <paramref name="awayFrom"/>. <paramref name="only"/>: the cells it may be in.
        /// </summary>
        private bool LeverSpot(Area area, List<int> only, Vector2 awayFrom, float apart, out int cell, out Vector2 pos, out float yaw)
        {
            cell = -1;
            pos = default;
            yaw = 0f;
            RoomFrame f = FrameOf(area);
            if (f == null)
                return false;
            PropBox box = LeverBox;
            var allowed = only != null ? new HashSet<int>(only) : null;
            var places = new List<(WallRun run, float u)>();
            var runs = new List<WallRun>(f.Runs);
            runs.AddRange(f.CoreRuns);
            foreach (WallRun run in runs)
                for (int k = 0; k < run.Length; k++)
                    if ((allowed == null || allowed.Contains(run.Cells[k])) && !NearDoor(run.Cells[k]) && (apart <= 0f || (run.At(k + 0.5f) - awayFrom).sqrMagnitude >= apart * apart))
                        places.Add((run, k + 0.5f));
            rng.Shuffle(places);
            foreach ((WallRun run, float u) in places)
            {
                Vector2 pivot = AgainstWall(box, run, u, 1f, out float facing);
                if (!f.IsFree(pivot - run.Out * 0.75f) || !f.Fits(ThingAt(box, pivot, facing, 1f, LeverHeight), 0.05f) || !AtHand(box, pivot, facing, 1f))
                    continue;
                cell = run.CellAt(u);
                pos = pivot;
                yaw = facing;
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ corridors

        /// <summary>
        /// Along corridors: on their walls (torches, shields) or standing before them (barrels, coffins), one every Spacing cells of
        /// the way, on alternating sides, clear of doors; never two within half that distance (corridors that run into each other).
        /// </summary>
        private void AlongCorridors(PropInfo e)
        {
            SpatialHash2D<int> hash = Hash(e);
            float step = Mathf.Max(2f, e.Spacing) / Mathf.Max(0.4f, furnitureShare);
            foreach (Connection c in floor.Connections)
            {
                if (c.Failed || c.Cells.Count < 3 || !CorridorSuits(e, c))
                    continue;
                List<int> path = RoutePart(c.Cells);
                if (path.Count < 4)
                    continue;
                int lamps = Mathf.Max(1, Mathf.RoundToInt(path.Count / step));
                float darkness = DarkLightFactor(e, null);
                bool right = rng.Chance(0.5f);
                for (int k = 0; k < lamps && !Crowded; k++, right = !right)
                {
                    if (!rng.Chance(e.Chance * darkness))
                        continue;
                    int middle = Mathf.FloorToInt((k + 0.5f) / lamps * path.Count);
                    // The nearest cell of the way that has a plain wall there, on the side whose turn it is or the other.
                    for (int off = 0; off <= 4; off++)
                    {
                        int at = middle + ((off & 1) == 0 ? off / 2 : -(off + 1) / 2);
                        if (at >= 1 && at < path.Count - 1 && (HangInCorridor(e, path, at, right, hash, step * 0.5f) || HangInCorridor(e, path, at, !right, hash, step * 0.5f)))
                        {
                            Surround();
                            break;
                        }
                    }
                }
            }
        }

        private bool CorridorSuits(PropInfo e, Connection c)
        {
            ZoneStyle style = c.Kind == ConnectionKind.Tunnel ? ZoneStyle.Cavern : (c.Kind == ConnectionKind.Breach ? ZoneStyle.Ruins : ZoneStyle.Built);
            if (c.Kind.IsJump() || c.Kind == ConnectionKind.Bridge || !e.Styles.Contains(style))
                return false;
            float progress = (floor.Areas[c.A].Progress + floor.Areas[c.B].Progress) * 0.5f;
            return e.Progress.Contains(progress) && MainPathOk(e.MainPath, c.OnMainPath);
        }

        /// <summary>Something that hangs on a corridor's side wall and faces across it, anywhere along the way (dart launchers).</summary>
        private void OnCorridorWall(PropInfo e, Connection c, SpatialHash2D<int> hash)
        {
            List<int> path = RoutePart(c.Cells);
            if (path.Count < 4 || !rng.Chance(e.Chance * DarkLightFactor(e, null)))
                return;
            int count = CountOf(e, path.Count);
            for (int k = 0; k < count && !Full; k++)
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    int at = rng.Range(1, path.Count - 1);
                    bool right = rng.Chance(0.5f);
                    if (HangInCorridor(e, path, at, right, hash, e.Spacing) || HangInCorridor(e, path, at, !right, hash, e.Spacing))
                        break;
                }
        }

        /// <summary>Hangs it on (or stands it against) a corridor's wall beside cell <paramref name="at"/> of its way, across the whole width of the corridor.</summary>
        private bool HangInCorridor(PropInfo e, List<int> path, int at, bool right, SpatialHash2D<int> hash, float apart)
        {
            int cell = path[at];
            Dir4 ahead = Dir4Util.FromDelta(g.X(path[at + 1]) - g.X(path[at - 1]), g.Y(path[at + 1]) - g.Y(path[at - 1]));
            Dir4 side = right ? ahead.Right() : ahead.Left();
            // (Natural walls only for what goes into caves at all.)
            CellFlags not = CellFlags.Niche | CellFlags.Locked | CellFlags.Prefab | (e.Styles.Contains(ZoneStyle.Cavern) ? 0 : CellFlags.Organic | CellFlags.Rubble);
            for (int across = 0; across < 3; across++)
            {
                if (cell < 0 || g.Type[cell] != CellType.Floor || g.Area[cell] >= 0 || g.Has(cell, not) || NearDoor(cell))
                    return false;
                int beyond = g.Neighbor(cell, (int)side);
                if (g.IsRock(beyond))
                    break;
                cell = beyond;
                if (across == 2)
                    return false;
            }
            bool stands = e.Box.Body == PropBody.Solid || e.Box.Body == PropBody.Flat;
            if (stands && Blocked(cell))
                return false;
            float scale = e.Scale.Random(rng), yaw = side.Opposite().Yaw(), lift = e.HeightOffset;
            var what = new Piece(e.Box, scale, e.HeightOffset, e.Placeholder);
            Vector2 pivot = CellPos(cell) + (Vector2)side.Delta() * (0.5f - (e.Box.Back * scale + 0.01f + Plinth(e.Box)) / Cs);
            if (g.Has(cell, CellFlags.Organic))
            {
                if (!ByTheWall(cell, what, side, false, out pivot, out yaw, out lift))
                    return false;
            }
            else if (Low(what, pivot, cell) || !(stands || e.Box.Body == PropBody.Cover ? LiesLevel(e, pivot, yaw, scale, out _) : WallBehind(what, pivot, yaw)))
                return false;
            if (hash.AnyWithin(pivot, apart) || !KeepsWay(what, pivot, yaw))
                return false;
            return Lay(e, cell, pivot, yaw, scale, lift);
        }

        /// <summary>Is there wall behind all of something that hangs in a corridor, and floor before it (it may be wider than a cell)?</summary>
        private bool WallBehind(in Piece what, Vector2 pivot, float yaw)
        {
            for (int end = -1; end <= 1; end++)
            {
                float x = (end < 0 ? what.Box.Min.x + 0.05f : end > 0 ? what.Box.Max.x - 0.05f : 0f) * what.Scale / Cs;
                int behind = CellOf(pivot + Rotate(new Vector2(x, -(what.Box.Back * what.Scale + 0.2f) / Cs), yaw)), before = CellOf(pivot + Rotate(new Vector2(x, 0.1f / Cs), yaw));
                if (before < 0 || !g.IsWalkable(before) || (behind >= 0 && g.IsWalkable(behind)))
                    return false;
            }
            return true;
        }

        /// <summary>The ceiling is too low there for something that tall.</summary>
        private bool Low(in Piece what, Vector2 pivot, int cell) =>
            what.High > 2f && what.High > GridSurface.Ceiling(g, cell, pivot) - GridSurface.Floor(g, cell, pivot) - 0.04f;

        /// <summary>
        /// Torches along the stairs down to this floor, which are its longest walks between two rooms: on both sides in
        /// turn, each at its height above the step it hangs over (straight stairs), or round the wall (spirals). The lamp
        /// is the one of the corridors.
        /// </summary>
        private void LightStairs()
        {
            PropInfo lamp = null;
            foreach (PropInfo e in p.Props)
                if (e.Placement == PropPlacement.CorridorWall && e.Kind == PlacementKind.Light && e.Trap == null && e.Styles.Contains(ZoneStyle.Built) && OnThisFloor(e))
                {
                    lamp = e;
                    break;
                }
            if (lamp == null)
                return;
            foreach (VerticalLink link in ctx.Layout.Links)
            {
                if (link == null || link.LowerFloor != floor.Index || (link.Kind != LinkKind.Stairs && link.Kind != LinkKind.Spiral))
                    continue;
                float rise = ctx.Layout.Floors[link.UpperFloor].Spec.BaseY - floor.Spec.BaseY;
                RectInt f = link.Footprint;
                float inset = (lamp.Box.Back + 0.01f) / Cs;
                bool right = rng.Chance(0.5f);
                if (link.Kind == LinkKind.Stairs)
                {
                    bool alongY = link.Descend.IsVertical();
                    int run = alongY ? f.height : f.width;
                    Vector2 up = -(Vector2)link.Descend.Delta(), across = link.Descend.Right().Delta();
                    // The lower end, in the middle of the stairs.
                    Vector2 low = new Vector2(f.x + f.width * 0.5f, f.y + f.height * 0.5f) - up * (run * 0.5f);
                    float half = (alongY ? f.width : f.height) * 0.5f;
                    int count = Mathf.Max(1, Mathf.RoundToInt(run / StairLampSpacing));
                    for (int k = 0; k < count && !Crowded; k++, right = !right)
                    {
                        float u = (k + 0.5f) / count * run;
                        Vector2 side = right ? across : -across;
                        AddLamp(lamp, low + up * u + side * (half - inset), rise * u / run + lamp.HeightOffset, YawTowards(side, Vector2.zero));
                    }
                }
                else
                {
                    // Between the two doorways of its shaft, by the way it winds down.
                    float radius = LinkMesher.SpiralRadius(f.width, Cs), landing = LinkMesher.SpiralLanding(radius, Cs);
                    float bottom = link.StartAngle - link.Turns * Mathf.PI * 2f + landing * 0.5f, span = link.Turns * Mathf.PI * 2f - landing;
                    int count = Mathf.Max(1, Mathf.RoundToInt(span * radius / (StairLampSpacing * Cs)));
                    var center = new Vector2(f.x + f.width * 0.5f, f.y + f.height * 0.5f);
                    for (int k = 0; k < count && !Crowded; k++)
                    {
                        float t = (k + 0.5f) / count, angle = bottom + span * t;
                        var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                        AddLamp(lamp, center + dir * (radius / Cs - inset), rise * t + lamp.HeightOffset, YawTowards(dir, Vector2.zero));
                    }
                }
            }
        }

        /// <summary>Cells between two torches of a staircase.</summary>
        private const float StairLampSpacing = 5f;

        private void AddLamp(PropInfo e, Vector2 at, float height, float yaw) => placements.Add(new Placement
        {
            Kind = e.Kind, Table = PlacementTable.Props, Entry = e.Index, Floor = floor.Index, Area = -1, Cell = at, Height = height,
            Yaw = Mathf.Repeat(yaw, 360f), Group = -1, Scale = 1f,
        });

        /// <summary>What stands in the niches of corridors: every niche gets at most one thing, picked among the entries by their chance.</summary>
        private void FillNiches()
        {
            var entries = new List<PropInfo>();
            foreach (PropInfo e in p.Props)
                if (e.Placement == PropPlacement.Niche && OnThisFloor(e))
                    entries.Add(e);
            if (entries.Count == 0)
                return;
            foreach (Connection c in floor.Connections)
            {
                PropInfo kind = null;   // both niches facing each other, and mostly a whole corridor, hold the same
                foreach (int cell in c.Cells)
                {
                    if (Crowded || !g.Has(cell, CellFlags.Niche) || g.Has(cell, CellFlags.Occupied))
                        continue;
                    int open = -1;
                    for (int d = 0; d < 4; d++)
                        if (g.IsWalkable(g.Neighbor(cell, d)))
                            open = d;
                    if (open < 0)
                        continue;
                    if (kind == null || rng.Chance(0.2f))
                        kind = PickNiche(entries, c);
                    if (kind == null)
                        continue;
                    float scale = kind.Scale.Random(rng);
                    // (A niche is as low as its corridor.)
                    float room = g.CeilingHeight[cell] - g.FloorHeight[cell] - kind.HeightOffset - 0.1f;
                    if (kind.Box.Max.y * scale > room)
                        scale = room / kind.Box.Max.y;
                    if (scale < 0.75f)
                        continue;
                    var facing = (Dir4)open;
                    Vector2 pivot = CellPos(cell) - (Vector2)facing.Delta() * Mathf.Max(0f, 0.5f - (kind.Box.Back * scale + 0.12f) / Cs);
                    Add(kind.Kind, PlacementTable.Props, kind.Index, cell, pivot, facing.Yaw(), kind.HeightOffset, -1, scale, 0, 0.5f);
                }
            }
        }

        private PropInfo PickNiche(List<PropInfo> entries, Connection c)
        {
            var weights = new List<float>();
            foreach (PropInfo e in entries)
                weights.Add(CorridorSuits(e, c) ? e.Chance * DarkLightFactor(e, null) : 0f);
            weights.Add(0.25f);   // some stay empty
            int pick = rng.WeightedIndex(weights);
            return pick >= 0 && pick < entries.Count ? entries[pick] : null;
        }
    }
}
