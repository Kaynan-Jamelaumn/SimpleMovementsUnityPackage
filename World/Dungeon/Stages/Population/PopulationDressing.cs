using System.Collections.Generic;
using ProceduralCommon;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The finishing touches of the population stage (part of <see cref="FloorPopulator"/>), when portals, mobs, chests, keys and
    /// traps have their places: the props that say Place Last - first of all those of the dungeon's kind, see
    /// <see cref="DungeonThemeProps"/> - go into the room that is left. They have random numbers and a limit of their own, so
    /// everything else on a floor is the same with them and without them, and they never take a place from it. Also what goes
    /// round other things (bedrolls round a campfire, a table beside a bed), what is laid along a passage (rails, a carpet), and
    /// what stands on furniture (plates, candlesticks, books).
    /// </summary>
    internal sealed partial class FloorPopulator
    {
        // It is the turn of what comes last; how many placements there were before it.
        private bool dressing;
        private int before;

        /// <summary>Everything that comes last, room by room as before, then along the corridors and in the caves.</summary>
        private void Dress()
        {
            bool any = false;
            foreach (PropInfo e in p.Props)
                any |= e.Dressing && BelongsHere(e);
            if (!any || pop.moreForThemeProps <= 0)
                return;
            dressing = true;
            before = placements.Count;
            rng = ctx.Random("Dressing", floor.Index);
            // Where nobody should walk is no way round: past lava there stays one that is wide.
            foreach (Placement q in placements)
                if (q.Table == PlacementTable.Props && AlwaysDangerous(p.Props[q.Entry]))
                    ways.Stand(GroundOf(p.Props[q.Entry].Box, q.Cell, q.Yaw, q.Scale));
            PlanShares();
            for (int i = 0; i < before; i++)
                if (placements[i].Table == PlacementTable.Props && HasFollowers(placements[i].Entry))
                    hubs.Enqueue((i, 0, true));
            Surround();
            if (pop.arrangeFurniture)
            {
                Furnish(Round.Centre);
                Furnish(Round.Furniture);
                Furnish(Round.Clutter);
                Furnish(Round.Loose);
            }
            PlaceProps();
            dressing = false;
            before = placements.Count - before;   // (from here on: how many of them there are)
        }

        /// <summary>What goes along the ways in the table's order, then what goes into caves, the large things before the small ones.</summary>
        private static List<PropInfo> PassagesThenLargeFirst(List<PropInfo> entries)
        {
            var sorted = new List<PropInfo>(entries.Count);
            for (int turn = -1; turn <= 2; turn++)
                foreach (PropInfo e in entries)
                    if ((IsCorridorUnit(e) ? -1 : BulkOf(e)) == turn)
                        sorted.Add(e);
            return sorted;
        }

        // ------------------------------------------------------------------ where no room is furnished

        // What stands, lies and hangs in caves, tunnels and corridors (in cells and at the heights it was placed), by the cells it
        // touches; where nothing may stand although it is empty: before a chest, beside a trap; how many placements are in there.
        private readonly List<RoomFrame.Thing> outside = new List<RoomFrame.Thing>(), keepClear = new List<RoomFrame.Thing>();
        private readonly Dictionary<int, List<int>> outsideAt = new Dictionary<int, List<int>>();
        private int noted;

        /// <summary>Would it touch anything there? (Furnished rooms have their own plan, see <see cref="RoomFrame.Fits"/>.)</summary>
        private bool Clashes(in RoomFrame.Thing t, float gap)
        {
            NoteNew();
            int x0 = Mathf.FloorToInt(t.X0 - gap), x1 = Mathf.FloorToInt(t.X1 + gap), y0 = Mathf.FloorToInt(t.Y0 - gap), y1 = Mathf.FloorToInt(t.Y1 + gap);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (!g.InBounds(x, y) || !outsideAt.TryGetValue(g.Index(x, y), out List<int> here))
                        continue;
                    foreach (int i in here)
                    {
                        RoomFrame.Thing o = outside[i];
                        // (A carpet lies under things.)
                        if ((t.Body == PropBody.Cover) == (o.Body == PropBody.Cover) && t.Overlaps(o, gap))
                            return true;
                    }
                }
            return InTheWay(t);
        }

        /// <summary>
        /// Would something that comes last stand where nothing may although it is empty - before a chest, beside a trap? (Its
        /// heights as in the dungeon, not above its own floor.)
        /// </summary>
        private bool InTheWay(in RoomFrame.Thing t)
        {
            if (!dressing || (t.Body != PropBody.Solid && t.Body != PropBody.Flat))
                return false;
            NoteNew();
            foreach (RoomFrame.Thing o in keepClear)
                if (t.Overlaps(o, 0f))
                    return true;
            return false;
        }

        /// <summary>Takes note of what has been placed since.</summary>
        private void NoteNew()
        {
            for (; noted < placements.Count; noted++)
            {
                Placement q = placements[noted];
                bool furnished = q.Area >= 0 && frames.TryGetValue(q.Area, out RoomFrame f) && f != null;
                PropInfo e = q.Table == PlacementTable.Props ? p.Props[q.Entry] : null;
                float reachable = -1f;
                PropBox box = e != null ? e.Box : default;
                if (e == null && !BoxOf(q, out box, out reachable))
                    continue;
                if (!furnished)
                {
                    if (e != null && Spans(e, q.Cell, q.Yaw, out float width))
                        for (int part = 0; part < 3; part++)
                            Note(ThingAt(PartOf(e, part, width, q.Scale), q.Cell, q.Yaw, q.Scale, q.Height));
                    else
                        Note(ThingAt(box, q.Cell, q.Yaw, e != null ? q.Scale : 1f, q.Height));
                }
                RoomFrame.Thing t = ThingAt(box, q.Cell, q.Yaw, e != null ? q.Scale : 1f, q.Height);
                // Nothing in the way of whoever goes round a trap, nor of what swings; and a step free before what people use.
                if (q.Kind == PlacementKind.Tripwire || (q.Kind == PlacementKind.Hazard && t.Body != PropBody.Wall && t.Body != PropBody.Cover))
                {
                    float more = (t.Body == PropBody.Hanging ? 1.6f : 0.9f) / Cs;
                    keepClear.Add(new RoomFrame.Thing { X0 = t.X0 - more, X1 = t.X1 + more, Y0 = t.Y0 - more, Y1 = t.Y1 + more, Low = q.Height, High = q.Height + 1.5f, Body = PropBody.Flat });
                }
                else if (reachable >= 0f || q.Kind == PlacementKind.Interactable || q.Kind == PlacementKind.PointOfInterest)
                {   // (People walk right into a portal, several at a time.)
                    bool portal = q.Kind == PlacementKind.EntrancePortal || q.Kind == PlacementKind.ExitPortal;
                    float half = portal ? 0.95f : 0.5f, far = portal ? 1.6f : 1f;
                    keepClear.Add(ThingAt(new PropBox(-half, half, 0f, 1.5f, box.Max.z, box.Max.z + far, PropBody.Flat), q.Cell, q.Yaw, 1f, q.Height));
                }
            }
        }

        private void Note(in RoomFrame.Thing t)
        {
            int index = outside.Count;
            outside.Add(t);
            for (int y = Mathf.FloorToInt(t.Y0); y <= Mathf.FloorToInt(t.Y1); y++)
                for (int x = Mathf.FloorToInt(t.X0); x <= Mathf.FloorToInt(t.X1); x++)
                {
                    if (!g.InBounds(x, y))
                        continue;
                    int c = g.Index(x, y);
                    if (!outsideAt.TryGetValue(c, out List<int> here))
                        outsideAt[c] = here = new List<int>(2);
                    here.Add(index);
                }
        }

        /// <summary>Does it reach from one wall of its passage to the other (the timbers of a mine)? How wide that is (meters).</summary>
        private bool Spans(PropInfo e, Vector2 pivot, float yaw, out float width)
        {
            width = 0f;
            int cell = CellOf(pivot);
            if (cell < 0 || !e.Spans || !g.Across(cell, 6, across, Dir4Util.FromYaw(yaw)))
                return false;
            width = across.Count * Cs;
            return true;
        }

        /// <summary>What such a thing takes: a post at either wall, and the beam above everybody's head.</summary>
        private static PropBox PartOf(PropInfo e, int part, float width, float scale)
        {
            float half = width * 0.5f / Mathf.Max(0.1f, scale);
            PropBox box = e.Box;
            box.Min.x = part == 1 ? half - 0.42f : -half;
            box.Max.x = part == 0 ? 0.42f - half : half;
            if (part == 2)
                box.Min.y = Mathf.Lerp(box.Min.y, box.Max.y, 0.85f);
            return box;
        }

        /// <summary>
        /// Puts a prop into a corridor, a tunnel or a cave, its pivot <paramref name="lift"/> meters above that cell's floor, unless
        /// something is in its way. (That it stands free of the rock and leaves the way open has been looked at.)
        /// </summary>
        private bool Lay(PropInfo e, int cell, Vector2 pos, float yaw, float scale, float lift, float gap = 0.03f, bool marks = true)
        {
            if (Full || (IsUsed(e) && !AtHand(e.Box, pos, yaw, scale)))
                return false;
            float height = g.FloorHeight[cell] + lift;
            if (Spans(e, pos, yaw, out float width))
            {
                for (int part = 0; part < 3; part++)
                    if (Clashes(ThingAt(PartOf(e, part, width, scale), pos, yaw, scale, height), gap))
                        return false;
            }
            else if (Clashes(ThingAt(e.Box, pos, yaw, scale, height), gap))
                return false;
            placements.Add(new Placement
            {
                Kind = e.Kind, Table = PlacementTable.Props, Entry = e.Index, Floor = floor.Index, Area = g.Area[cell], Cell = pos,
                Height = height, Yaw = Mathf.Repeat(yaw, 360f), Group = -1, Scale = scale,
            });
            Hash(e).Add(pos, e.Index, 0.1f);
            KeepAtHand(e.Kind, PlacementTable.Props, e.Index, pos);
            if (e.Box.Body == PropBody.Solid || e.Box.Body == PropBody.Flat)
            {
                Stood(new Piece(e.Box, scale, lift, e.Placeholder), pos, yaw);
                if (marks)
                    g.Set(cell, CellFlags.Occupied);
                occupied.Add(pos, placements.Count - 1, 0.5f);
            }
            Placed(placements.Count - 1, e);
            return true;
        }

        // ------------------------------------------------------------------ along the way

        /// <summary>
        /// In the middle of a passage, not here and there: with the pattern Row laid end to end on every straight, level piece of the
        /// way (rails, a carpet), with Spread one every Spacing cells (the timbers of a mine).
        /// </summary>
        private void AlongTheWay(PropInfo e, Connection c, SpatialHash2D<int> hash)
        {
            List<int> path = RoutePart(c.Cells);
            if (path.Count < 3 || c.Kind.IsJump() || c.Kind == ConnectionKind.Bridge || !rng.Chance(e.Chance * DarkLightFactor(e, null)))
                return;
            float scale = e.Scale.Random(rng);
            if (e.Pattern == PropPattern.Row)
            {
                EndToEnd(e, path, scale);
                return;
            }
            float step = Mathf.Max(1f, e.Spacing);
            for (float next = rng.Range(1f, 1f + step); next < path.Count - 1 && !Full; next += step)
                for (int off = 0; off <= 2; off++)   // here, or a cell farther on, or one back
                {
                    int at = Mathf.FloorToInt(next) + (off == 2 ? -1 : off);
                    if (at < 1 || at >= path.Count - 1)
                        continue;
                    int cell = path[at];
                    Dir4 ahead = Dir4Util.FromDelta(g.X(path[at + 1]) - g.X(path[at - 1]), g.Y(path[at + 1]) - g.Y(path[at - 1]));
                    if (Blocked(cell) || NearDoor(cell) || g.Area[cell] >= 0 || g.Has(cell, CellFlags.Niche | CellFlags.Locked) || !g.Across(cell, 4, across, ahead))
                        continue;
                    Vector2 pos = (CellPos(across[0]) + CellPos(across[across.Count - 1])) * 0.5f;
                    if (hash.AnyWithin(pos, step * 0.6f) || !Rock.Clear(pos, 0.1f, out float ground, out float ceiling))
                        continue;
                    var what = new Piece(e.Box, scale, e.HeightOffset, e.Placeholder);
                    if (e.Box.Body == PropBody.Hanging ? !UnderCeiling(pos, 0.3f) || !e.FollowsCeiling && what.High > ceiling - ground + 0.35f : Low(what, pos, cell) || !KeepsWay(what, pos, ahead.Yaw()))
                        continue;
                    if (!Lay(e, cell, pos, ahead.Yaw(), scale, ground - g.FloorHeight[cell] + e.HeightOffset))
                        continue;
                    Surround();
                    break;
                }
        }

        private static bool SizedByCeiling(DungeonPrimitive kind) => PropModels.TryGet(kind, out PropModels.Model model) && model.Sized && !model.Spans;

        /// <summary>A straight piece of a way (cells).</summary>
        private struct Stretch
        {
            public Dir4 Ahead;
            /// <summary>The line down its middle: x of one that runs north or south, y of one that runs east or west.</summary>
            public float Line;
            /// <summary>How wide the passage is there.</summary>
            public float Width;
            /// <summary>Where it begins and ends on the other axis, in the order of walking.</summary>
            public float From, To;
            public float Forward => Ahead == Dir4.North || Ahead == Dir4.East ? 1f : -1f;
            public Vector2 At(float along) => Ahead.IsVertical() ? new Vector2(Line, along) : new Vector2(along, Line);
        }

        /// <summary>A piece of what is laid end to end.</summary>
        private struct Laid
        {
            public int Cell;
            public Vector2 Pivot;
            public float Yaw, Scale, Lift;
        }

        private static readonly float[] InTheMiddleOfTheWay = { 0f }, Aside = { 1f, 0.8f, 0.55f, 0.3f, 0.1f };
        // Pieces laid end to end touch.
        private const float Touching = -0.03f;

        /// <summary>
        /// Lays pieces end to end along the way, round its corners, leaving out where there is no room or no level ground - and
        /// where fewer than three would follow one another. A carpet lies in the middle of the passage; rails run along one side
        /// of it, as near to the rock as most of them fit, so that a cart on them leaves the way open.
        /// </summary>
        private void EndToEnd(PropInfo e, List<int> path, float scale)
        {
            List<Stretch> stretches = StretchesOf(path);
            float side = rng.Chance(0.5f) ? 1f : -1f;
            List<Laid> best = null;
            foreach (float aside in e.Box.Body == PropBody.Cover ? InTheMiddleOfTheWay : Aside)
            {
                List<Laid> pieces = PiecesAlong(e, stretches, side * aside, scale);
                if (best == null || pieces.Count > best.Count * 1.25f)
                    best = pieces;
            }
            foreach (Laid piece in best)
                if (Lay(e, piece.Cell, piece.Pivot, piece.Yaw, piece.Scale, piece.Lift, Touching, false))
                    Surround();
        }

        /// <summary>The straight pieces of a way, each along the middle of the passage where most of it has it.</summary>
        private List<Stretch> StretchesOf(List<int> path)
        {
            var stretches = new List<Stretch>();
            var middles = new List<float>();
            var widths = new List<int>();
            for (int i = 0; i + 1 < path.Count;)
            {
                Dir4 ahead = Dir4Util.FromDelta(g.X(path[i + 1]) - g.X(path[i]), g.Y(path[i + 1]) - g.Y(path[i]));
                int j = i + 1;
                while (j + 1 < path.Count && path[j + 1] == g.Neighbor(path[j], (int)ahead))
                    j++;
                middles.Clear();
                widths.Clear();
                for (int k = i; k <= j; k++)
                    if (g.Across(path[k], 6, across, ahead))
                    {
                        middles.Add(ahead.IsVertical() ? (g.X(across[0]) + g.X(across[across.Count - 1]) + 1) * 0.5f : (g.Y(across[0]) + g.Y(across[across.Count - 1]) + 1) * 0.5f);
                        widths.Add(across.Count);
                    }
                middles.Sort();
                widths.Sort();
                Vector2 first = CellPos(path[i]), last = CellPos(path[j]);
                var s = new Stretch
                {
                    Ahead = ahead,
                    Line = middles.Count > 0 ? middles[middles.Count / 2] : ahead.IsVertical() ? first.x : first.y,
                    Width = widths.Count > 0 ? widths[widths.Count / 2] : 1f,
                };
                s.From = (ahead.IsVertical() ? first.y : first.x) - s.Forward * 0.5f;
                s.To = (ahead.IsVertical() ? last.y : last.x) + s.Forward * 0.5f;
                stretches.Add(s);
                i = j;
            }
            return stretches;
        }

        /// <summary>Where the pieces would lie, <paramref name="aside"/> of the way from the middle of the passage to its right wall.</summary>
        private List<Laid> PiecesAlong(PropInfo e, List<Stretch> way, float aside, float scale)
        {
            float half = e.Box.Width * scale * 0.5f / Cs, length = e.Box.Depth * scale / Cs;
            var stretches = new List<Stretch>(way);
            for (int i = 0; i < stretches.Count; i++)
            {
                Stretch s = stretches[i];
                Vector2Int right = s.Ahead.Right().Delta();
                s.Line += aside * (right.x + right.y) * Mathf.Max(0f, s.Width * 0.5f - half - 0.1f / Cs);
                stretches[i] = s;
            }
            // Where the way turns, one goes on to the far side of the corner and the next begins beside it.
            for (int i = 0; i + 1 < stretches.Count; i++)
            {
                Stretch a = stretches[i], b = stretches[i + 1];
                a.To = b.Line + a.Forward * half;
                b.From = a.Line + b.Forward * half;
                stretches[i] = a;
                stretches[i + 1] = b;
            }
            Vector2 offset = new Vector2((e.Box.Min.x + e.Box.Max.x) * 0.5f, (e.Box.Min.z + e.Box.Max.z) * 0.5f) / Cs;
            var all = new List<Laid>();
            var run = new List<Laid>();
            foreach (Stretch s in stretches)
            {
                float far = (s.To - s.From) * s.Forward;
                int n = Mathf.RoundToInt(far / length);
                if (n < 1)
                {
                    End();
                    continue;
                }
                // A little longer or shorter each, so that they reach from corner to corner.
                float stretched = Mathf.Clamp(far / (n * length), 0.88f, 1.12f), each = length * stretched, start = (far - n * each) * 0.5f;
                for (int k = 0; k < n; k++)
                {
                    Vector2 centre = s.At(s.From + s.Forward * (start + (k + 0.5f) * each));
                    float yaw = s.Ahead.Yaw(), size = scale * stretched;
                    Vector2 pos = centre - Rotate(offset * size, yaw);
                    int cell = CellOf(pos);
                    if (cell >= 0 && LiesLevel(e, pos, yaw, size, out float height) && !Clashes(ThingAt(e.Box, pos, yaw, size, height + e.HeightOffset), Touching))
                        run.Add(new Laid { Cell = cell, Pivot = pos, Yaw = yaw, Scale = size, Lift = height - g.FloorHeight[cell] + e.HeightOffset });
                    else
                        End();
                }
            }
            End();
            return all;

            void End()
            {
                if (run.Count >= 3)
                    all.AddRange(run);
                run.Clear();
            }
        }

        /// <summary>Is there level ground of the passage under all of it (not a doorway, a stair, a room)?</summary>
        private bool LiesLevel(PropInfo e, Vector2 pivot, float yaw, float scale, out float height)
        {
            height = 0f;
            float lowest = float.MaxValue, highest = float.MinValue;
            int nx = Mathf.Max(2, Mathf.CeilToInt(e.Box.Width * scale / 0.6f)), nz = Mathf.Max(2, Mathf.CeilToInt(e.Box.Depth * scale / 0.6f));
            for (int i = 0; i <= nx; i++)
                for (int j = 0; j <= nz; j++)
                {
                    var at = new Vector2(Mathf.Lerp(e.Box.Min.x, e.Box.Max.x, i / (float)nx), Mathf.Lerp(e.Box.Min.z, e.Box.Max.z, j / (float)nz)) * (scale * 0.97f / Cs);
                    Vector2 point = pivot + Rotate(at, yaw);
                    int c = CellOf(point);
                    if (c < 0 || g.Type[c] != CellType.Floor || g.Area[c] >= 0 || g.Has(c, CellFlags.Landing | CellFlags.Pit | CellFlags.Locked | CellFlags.NoCeiling | CellFlags.Chasm | CellFlags.Prefab) ||
                        !Rock.Clear(point, 0.1f, out float ground, out _))
                        return false;
                    lowest = Mathf.Min(lowest, ground);
                    highest = Mathf.Max(highest, ground);
                }
            bool cover = e.Box.Body == PropBody.Cover;
            height = cover ? highest : (lowest + highest) * 0.5f;
            return highest - lowest <= (cover ? 0.04f : 0.2f);
        }

        // ------------------------------------------------------------------ round other things

        /// <summary>Something others go round: its box as it stands there.</summary>
        private struct Hub
        {
            public Vector2 Pivot;
            public float Yaw, Scale;
            public PropBox Box;
            public DungeonPrimitive Kind;
            /// <summary>The room it stands in (null in caves), and the cell area.</summary>
            public RoomFrame Frame;
            public int Area;
        }

        // What was put down and has something that goes round it: its placement, how many steps it is from the first of the chain,
        // and whether only what comes last still has to find its place there.
        private readonly Queue<(int index, int step, bool lateOnly)> hubs = new Queue<(int, int, bool)>();
        private Dictionary<int, List<PropInfo>> followers;
        private int chain;

        /// <summary>Does it go round something now (what comes last waits for its turn)?</summary>
        private bool Follows(PropInfo e) => (!e.Dressing || dressing) && BelongsHere(e);

        private bool HasFollowers(int entry)
        {
            if (followers == null)
            {
                followers = new Dictionary<int, List<PropInfo>>();
                foreach (PropInfo e in p.Props)
                    if (e.Placement == PropPlacement.Around && e.Targets != null)
                        foreach (int target in e.Targets)
                        {
                            if (!followers.TryGetValue(target, out List<PropInfo> list))
                                followers[target] = list = new List<PropInfo>();
                            list.Add(e);
                        }
            }
            return followers.ContainsKey(entry);
        }

        /// <summary>A prop has its place: small things may go on it, others round it.</summary>
        private void Placed(int index, PropInfo e)
        {
            if (e.Top > 0f)
                tops.Add(index);
            if (chain < 4 && HasFollowers(e.Index))
                hubs.Enqueue((index, chain, false));
        }

        /// <summary>Puts round what was just placed whatever goes round it.</summary>
        private void Surround()
        {
            while (hubs.Count > 0)
            {
                (int index, int step, bool lateOnly) = hubs.Dequeue();
                Placement q = placements[index];
                PropInfo target = p.Props[q.Entry];
                var hub = new Hub { Pivot = q.Cell, Yaw = q.Yaw, Scale = q.Scale, Box = target.Box, Kind = target.Placeholder, Area = q.Area };
                Area area = q.Area >= 0 ? floor.Areas[q.Area] : null;
                if (area != null)
                    hub.Frame = FrameOf(area);
                chain = step + 1;
                foreach (PropInfo e in followers[q.Entry])
                {
                    if (!Follows(e) || (lateOnly && !e.Dressing) || (area == null ? e.Dedicated : !InThisArea(e, area)) || !rng.Chance(e.Chance * DarkLightFactor(e, area)))
                        continue;
                    GoRound(e, hub, e.PerArea.Random(rng), e.Scale.Random(rng));
                }
                chain = 0;
            }
        }

        /// <summary>The room's centrepiece as something others go round.</summary>
        private Hub HubOf(RoomFrame f)
        {
            RoomFrame.Thing focal = f.Focal.Value;
            bool vertical = f.FocalFacing.IsVertical();
            float x = (vertical ? focal.X1 - focal.X0 : focal.Y1 - focal.Y0) * Cs * 0.5f, z = (vertical ? focal.Y1 - focal.Y0 : focal.X1 - focal.X0) * Cs * 0.5f;
            return new Hub
            {
                Pivot = new Vector2((focal.X0 + focal.X1) * 0.5f, (focal.Y0 + focal.Y1) * 0.5f), Yaw = f.FocalFacing.Yaw(), Scale = 1f,
                Box = new PropBox(-x, x, 0f, focal.High, -z, z, PropBody.Solid), Frame = f, Area = f.Area.Id,
            };
        }

        /// <summary>
        /// Round something: evenly and facing it (Spread: bedrolls round a fire); left and right of it, in line with it (Row: a small
        /// table beside a bed); or near it, as they fell (Scattered, Heap: packs, stones). Of something with its back to a wall only
        /// round its front half.
        /// </summary>
        private void GoRound(PropInfo e, in Hub hub, int count, float scale)
        {
            PropPattern how = e.Pattern == PropPattern.Auto ? (e.Box.Body == PropBody.Cover ? PropPattern.Scattered : PropPattern.Spread) : e.Pattern;
            float hx = hub.Box.Width * hub.Scale * 0.5f, hz = hub.Box.Depth * hub.Scale * 0.5f;
            Vector2 middle = hub.Pivot + Rotate(new Vector2((hub.Box.Min.x + hub.Box.Max.x) * 0.5f, (hub.Box.Min.z + hub.Box.Max.z) * 0.5f) * (hub.Scale / Cs), hub.Yaw);
            float fx = e.Box.Width * scale * 0.5f, fz = e.Box.Depth * scale * 0.5f;
            Vector2 own = new Vector2((e.Box.Min.x + e.Box.Max.x) * 0.5f, (e.Box.Min.z + e.Box.Max.z) * 0.5f) * (scale / Cs);
            // (Nobody sleeps in the embers.)
            float air = hub.Kind == DungeonPrimitive.Campfire ? 0.5f : e.Box.Body == PropBody.Solid ? 0.12f : 0.05f;
            bool atWall = BackToWall(middle, hub.Yaw, hz);

            if (how == PropPattern.Row)
            {
                int first = rng.Chance(0.5f) ? 1 : -1;
                for (int side = 0, done = 0; side < 2 && done < count; side++)
                {
                    float away = hx + air;
                    for (int k = 0; k < 3 && done < count; k++)
                    {
                        // Its back in line with the other's, when that stands against a wall.
                        var at = new Vector2((side == 0 ? first : -first) * (away + fx), atWall ? fz - hz : 0f);
                        if (!Beside(e, hub, middle + Rotate(at / Cs, hub.Yaw), hub.Yaw, own, scale))
                            break;
                        done++;
                        away += fx * 2f + 0.06f;
                        if (count - done <= 1 && side == 0)
                            break;   // (the last one on the other side)
                    }
                }
                return;
            }

            float start = atWall ? -82f : rng.Range(0f, 360f), span = atWall ? 164f : 360f;
            for (int k = 0; k < count; k++)
                for (int attempt = 0; attempt < 9; attempt++)
                {
                    float angle, yaw;
                    if (how == PropPattern.Spread)
                    {
                        // 0, a little to one side, to the other...
                        float nudge = (attempt + 1) / 2 * ((attempt & 1) == 0 ? 1f : -1f) * Mathf.Min(14f, span / count * 0.12f);
                        angle = start + (k + 0.5f) * span / count + nudge;
                        yaw = hub.Yaw + angle + 180f;
                    }
                    else
                    {
                        angle = start + rng.Range(0f, span);
                        yaw = rng.Range(0f, 360f);
                    }
                    float rad = angle * Mathf.Deg2Rad, turn = (yaw - hub.Yaw - angle) * Mathf.Deg2Rad;
                    float edge = hx * Mathf.Abs(Mathf.Sin(rad)) + hz * Mathf.Abs(Mathf.Cos(rad)), reach = fx * Mathf.Abs(Mathf.Sin(turn)) + fz * Mathf.Abs(Mathf.Cos(turn));
                    float away = edge + air + reach + (how == PropPattern.Spread ? 0f : rng.Range(0f, 0.6f));
                    if (Beside(e, hub, middle + Rotate(new Vector2(0f, away / Cs), hub.Yaw + angle), yaw, own, scale))
                        break;
                }
        }

        /// <summary>Puts one of them with its middle at a point, if it fits there.</summary>
        private bool Beside(PropInfo e, in Hub hub, Vector2 centre, float yaw, Vector2 own, float scale)
        {
            Vector2 pivot = centre - Rotate(own, yaw);
            int cell = CellOf(pivot);
            if (cell < 0 || !g.IsWalkable(cell) || g.Area[cell] != hub.Area)
                return false;
            if (hub.Frame != null)
                return Put(e, hub.Frame, cell, pivot, yaw, scale);
            var what = new Piece(e.Box, scale, e.HeightOffset, e.Placeholder);
            if (g.Has(cell, CellFlags.Landing) || g.Type[cell] != CellType.Floor || NearDoor(cell) || !StandsFree(what, pivot, yaw, 0f, out float height) || !KeepsWay(what, pivot, yaw))
                return false;
            return Lay(e, cell, pivot, yaw, scale, height - g.FloorHeight[cell] + e.HeightOffset);
        }

        /// <summary>Is there a wall right behind something?</summary>
        private bool BackToWall(Vector2 middle, float yaw, float halfDepth)
        {
            int behind = CellOf(middle + Rotate(new Vector2(0f, -(halfDepth + 0.35f) / Cs), yaw));
            return behind < 0 || !g.IsWalkable(behind);
        }

        // ------------------------------------------------------------------ on tables

        // Placements with a free top.
        private readonly List<int> tops = new List<int>();

        /// <summary>
        /// What stands on tables, sideboards and plinths. A small top holds one thing, in its middle; on a larger one things stand
        /// here and there, facing its nearer edge - or, with the pattern Row, evenly along both its long edges (plates).
        /// </summary>
        private void SetTables()
        {
            var entries = new List<PropInfo>();
            foreach (PropInfo e in p.Props)
                if (e.Placement == PropPlacement.OnFurniture && BelongsHere(e))
                    entries.Add(e);
            if (entries.Count == 0 || tops.Count == 0)
                return;
            rng = ctx.Random("Tables", floor.Index);
            int early = pop.maxPlacementsPerFloor - (placements.Count - before), late = pop.moreForThemeProps - before;
            var options = new List<PropInfo>();
            var taken = new List<Rect>();
            foreach (int index in tops)
            {
                Placement q = placements[index];
                PropInfo table = p.Props[q.Entry];
                Area area = q.Area >= 0 ? floor.Areas[q.Area] : null;
                bool low = table.Box.Body == PropBody.Flat || table.Box.Body == PropBody.Cover || table.Top < 0.3f;
                options.Clear();
                int rows = 0;
                foreach (PropInfo e in entries)
                {
                    // (Onto rails and the like only what says so.)
                    if (e.Targets != null ? !e.Targets.Contains(q.Entry) : low)
                        continue;
                    if (area != null ? !InThisArea(e, area) : e.Dedicated)
                        continue;
                    options.Add(e);
                    if (e.Pattern == PropPattern.Row)
                    {
                        // What is laid along the edges comes first.
                        options[options.Count - 1] = options[rows];
                        options[rows++] = e;
                    }
                }
                for (int i = options.Count - 1; i > rows; i--)
                {
                    int j = rng.Range(rows, i + 1);
                    (options[i], options[j]) = (options[j], options[i]);
                }
                taken.Clear();
                const float Edge = 0.03f;
                Rect top = Rect.MinMaxRect(table.Box.Min.x * q.Scale + Edge, table.Box.Min.z * q.Scale + Edge, table.Box.Max.x * q.Scale - Edge, table.Box.Max.z * q.Scale - Edge);
                Vector2 middle = q.Cell + Rotate(top.center / Cs, q.Yaw);
                bool atWall = BackToWall(middle, q.Yaw, top.height * 0.5f), small = Mathf.Max(top.width, top.height) < 0.85f;
                foreach (PropInfo e in options)
                {
                    if (small && taken.Count > 0)
                        break;
                    if (!rng.Chance(e.Chance * DarkLightFactor(e, area)))
                        continue;
                    int count = small ? 1 : e.PerArea.Random(rng);
                    for (int k = 0; k < count && (e.Dressing ? late : early) > 0; k++)
                    {
                        if (low ? !OnRails(e, top, taken, out Vector2 at, out float yaw, out float scale) : !OnTop(e, k, count, top, small, atWall, taken, out at, out yaw, out scale))
                            continue;
                        Vector2 pivot = q.Cell + Rotate(at / Cs, q.Yaw);
                        int cell = CellOf(pivot);
                        if (cell < 0 || !g.IsWalkable(cell))
                            cell = CellOf(q.Cell);
                        if (IsUsed(e) && !ways.Reaches(pivot, ArmsLength / Cs))
                            continue;
                        float height = q.Height + table.Top * q.Scale + e.HeightOffset;
                        if (low && e.Box.Body == PropBody.Solid)
                        {
                            // A cart on its rails stands in the way like anything else.
                            RoomFrame.Thing t = ThingAt(e.Box, pivot, q.Yaw + yaw, scale, height);
                            t.Low = Mathf.Max(t.Low, q.Height + table.Box.Max.y * q.Scale + 0.01f);
                            var what = new Piece(e.Box, scale, height - g.FloorHeight[cell], e.Placeholder);
                            if (area != null || Clashes(t, 0.03f) || !StandsFree(what, pivot, q.Yaw + yaw, 0f, out _) || !KeepsWay(what, pivot, q.Yaw + yaw))
                                continue;
                            Stood(what, pivot, q.Yaw + yaw);
                        }
                        placements.Add(new Placement
                        {
                            Kind = e.Kind, Table = PlacementTable.Props, Entry = e.Index, Floor = floor.Index, Area = q.Area, Cell = pivot,
                            Height = height, Yaw = Mathf.Repeat(q.Yaw + yaw, 360f), Group = -1, Scale = scale,
                        });
                        if (e.Dressing)
                            late--;
                        else
                            early--;
                    }
                }
            }
        }

        /// <summary>On rails or a carpet: in line with them, somewhere along their length.</summary>
        private bool OnRails(PropInfo e, Rect top, List<Rect> taken, out Vector2 at, out float yaw, out float scale)
        {
            scale = e.Scale.Random(rng);
            yaw = rng.Chance(0.5f) ? 0f : 180f;
            float spare = Mathf.Max(0f, top.height - e.Box.Depth * scale) * 0.5f;
            var own = new Vector2((e.Box.Min.x + e.Box.Max.x) * 0.5f, (e.Box.Min.z + e.Box.Max.z) * 0.5f);
            at = top.center + new Vector2(0f, rng.Range(-spare, spare)) - Rotate(own * scale, yaw);
            if (taken.Count > 0)
                return false;
            taken.Add(top);
            return true;
        }

        /// <summary>
        /// A place on a table top (meters, seen by the table itself: x along it, y towards its front): the thing's pivot and which way
        /// it is turned.
        /// </summary>
        private bool OnTop(PropInfo e, int k, int count, Rect top, bool small, bool atWall, List<Rect> taken, out Vector2 at, out float yaw, out float scale)
        {
            at = default;
            yaw = 0f;
            scale = e.Scale.Random(rng);
            var own = new Vector2((e.Box.Min.x + e.Box.Max.x) * 0.5f, (e.Box.Min.z + e.Box.Max.z) * 0.5f);
            bool alongX = top.width >= top.height - 0.05f;
            float length = alongX ? top.width : top.height, deep = alongX ? top.height : top.width;
            for (int attempt = 0; attempt < (small || e.Pattern == PropPattern.Row ? 1 : 12); attempt++)
            {
                Vector2 centre;
                if (small)
                {
                    centre = top.center;
                    yaw = rng.Range(-14f, 14f);
                }
                else if (e.Pattern == PropPattern.Row)
                {
                    // Along the front, then along the other side.
                    int sides = atWall ? 1 : 2, each = Mathf.Max(1, Mathf.FloorToInt((length + 0.06f) / (e.Box.Width * scale + 0.1f)));
                    each = Mathf.Min(each, Mathf.CeilToInt(count / (float)sides));
                    if (k >= each * sides)
                        return false;
                    bool front = k < each;
                    float u = ((k % each + 0.5f) / each - 0.5f) * length, v = deep * 0.5f - e.Box.Depth * scale * 0.5f - 0.01f;
                    centre = top.center + (alongX ? new Vector2(u, front ? v : -v) : new Vector2(front ? v : -v, u));
                    yaw = alongX ? (front ? 0f : 180f) : front ? 90f : -90f;
                }
                else
                {
                    centre = new Vector2(rng.Range(top.xMin, top.xMax), rng.Range(top.yMin, top.yMax));
                    Vector2 off = centre - top.center;
                    yaw = atWall ? 0f : alongX ? (off.y >= 0f ? 0f : 180f) : off.x >= 0f ? 90f : -90f;
                    yaw += rng.Range(-11f, 11f);
                }
                float rad = yaw * Mathf.Deg2Rad, s = Mathf.Abs(Mathf.Sin(rad)), c = Mathf.Abs(Mathf.Cos(rad));
                float hx = (e.Box.Width * c + e.Box.Depth * s) * scale * 0.5f, hy = (e.Box.Width * s + e.Box.Depth * c) * scale * 0.5f;
                if (hx * 2f > top.width + (small ? 0.06f : 0f) || hy * 2f > top.height + (small ? 0.06f : 0f))
                    continue;
                if (!small)
                    centre = new Vector2(Mathf.Clamp(centre.x, top.xMin + hx, top.xMax - hx), Mathf.Clamp(centre.y, top.yMin + hy, top.yMax - hy));
                var place = new Rect(centre.x - hx, centre.y - hy, hx * 2f, hy * 2f);
                bool free = true;
                foreach (Rect o in taken)
                    free &= place.xMin >= o.xMax + 0.015f || place.xMax <= o.xMin - 0.015f || place.yMin >= o.yMax + 0.015f || place.yMax <= o.yMin - 0.015f;
                if (!free)
                    continue;
                taken.Add(place);
                at = centre - Rotate(own * scale, yaw);
                return true;
            }
            return false;
        }
    }
}
