using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// How things stand where no room is furnished (part of <see cref="FloorPopulator"/>): caves, hives, islands, tunnels.
    /// Rock walls are uneven, so what goes against one is turned the way the rock faces there and moved as near as it goes;
    /// what grows (crystals, roots, mushrooms) comes out of it. Nothing solid stands where it would stop up a passage.
    /// </summary>
    internal sealed partial class FloorPopulator
    {
        /// <summary>Something a place is looked for: its size, and how high above the ground its pivot goes (meters).</summary>
        private readonly struct Piece
        {
            public readonly PropBox Box;
            public readonly float Scale, Lift;
            public readonly DungeonPrimitive Kind;
            /// <summary>It only decorates: in a corridor it goes beside the wall, not in the middle of the way.</summary>
            public readonly bool Aside;
            /// <summary>Players must be able to walk up to it.</summary>
            public readonly bool Used;

            public Piece(in PropBox box, float scale, float lift, DungeonPrimitive kind, bool aside = false, bool used = false)
            {
                Box = box;
                Scale = scale;
                Lift = lift;
                Kind = kind;
                Aside = aside;
                Used = used;
            }

            public float Width => Box.Width * Scale;
            public float Low => Lift + Box.Min.y * Scale;
            public float High => Lift + Box.Max.y * Scale;
        }

        /// <summary>A lever or a valve on a wall, and the room for a hand in front of it.</summary>
        private static readonly PropBox LeverBox = new PropBox(-0.35f, 0.35f, -0.5f, 0.5f, 0f, 0.25f, PropBody.Wall);
        /// <summary>How high levers and valves are (meters).</summary>
        private const float LeverHeight = 1.1f;

        private static Piece Lever => new Piece(LeverBox, 1f, LeverHeight, DungeonPrimitive.Lever, used: true);

        private RockFace rock;
        private readonly List<RockFace.Face> faces = new List<RockFace.Face>();
        // Outside furnished rooms (whose plans know): cells nobody walks through any more, because something solid stands there,
        // and the ways from a cell to its neighbours (a bit for each Dir4) that have become too narrow.
        private bool[] stood;
        private byte[] narrow;
        // What one thing does to the cells round it: those it stands in, and the ways it narrows (cell * 4 + Dir4).
        private readonly List<int> under = new List<int>(), pinched = new List<int>(), around = new List<int>(), wave = new List<int>();

        /// <summary>Where this floor's rock stands: as the mesher will build it.</summary>
        private RockFace Rock => rock ?? (rock = new RockFace(g, floor.Index, p.Caves.wallRoughness, p.Caves.wallBulge, Cs));

        /// <summary>What grows out of the rock: its back may be in it, and it may stand on uneven ground.</summary>
        private static bool Grows(DungeonPrimitive kind)
        {
            switch (kind)
            {
                case DungeonPrimitive.Crystal:
                case DungeonPrimitive.IceSpikes:
                case DungeonPrimitive.Mushroom:
                case DungeonPrimitive.Fungus:
                case DungeonPrimitive.EggSac:
                case DungeonPrimitive.Nest:
                case DungeonPrimitive.GiantRoot:
                case DungeonPrimitive.Vines:
                case DungeonPrimitive.Rubble:
                case DungeonPrimitive.Debris:
                case DungeonPrimitive.SporeVent:
                case DungeonPrimitive.HerbPatch:
                case DungeonPrimitive.Boulder:
                case DungeonPrimitive.Stalagmite:
                case DungeonPrimitive.CrystalCluster:
                case DungeonPrimitive.OrePile:
                case DungeonPrimitive.Ferns:
                case DungeonPrimitive.WildFlowers:
                case DungeonPrimitive.TallGrass:
                case DungeonPrimitive.Bush:
                case DungeonPrimitive.YoungTree:
                case DungeonPrimitive.TreeStump:
                case DungeonPrimitive.ShelfFungus:
                case DungeonPrimitive.SporePod:
                case DungeonPrimitive.Cocoon:
                case DungeonPrimitive.Polyps:
                case DungeonPrimitive.TreasureHeap:
                case DungeonPrimitive.AshHeap:
                case DungeonPrimitive.CoalHeap:
                case DungeonPrimitive.SeaShells:
                case DungeonPrimitive.CoralReef:
                case DungeonPrimitive.Seaweed:
                case DungeonPrimitive.GiantClam:
                case DungeonPrimitive.SnowHeap:
                case DungeonPrimitive.FrozenFigure:
                case DungeonPrimitive.Obsidian:
                case DungeonPrimitive.StarCrystal:
                case DungeonPrimitive.Menhir:
                case DungeonPrimitive.WindTree:
                case DungeonPrimitive.SkullPile:
                case DungeonPrimitive.DripstoneColumn:
                case DungeonPrimitive.Geode:
                    return true;
                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------ against a wall

        /// <summary>
        /// A place for something against the wall beside a cell: its back on the wall as it really stands there, facing
        /// straight out of it. <paramref name="towards"/>: only the wall on that side; <paramref name="corner"/>: only across
        /// a corner. <paramref name="lift"/> is its height above the cell's own floor. False when it fits nowhere.
        /// </summary>
        private bool ByTheWall(int cell, in Piece what, Dir4? towards, bool corner, out Vector2 pos, out float yaw, out float lift)
        {
            pos = default;
            yaw = lift = 0f;
            Rock.Faces(cell, faces);
            if (faces.Count == 0)
                return false;
            int start = rng.Range(0, faces.Count);
            // Where the wall is as wide as it is first; what stands on the ground may be wider than one piece of rock.
            for (int pass = 0; pass < (what.Box.Body == PropBody.Wall ? 1 : 2); pass++)
                for (int k = 0; k < faces.Count; k++)
                {
                    RockFace.Face face = faces[(start + k) % faces.Count];
                    if ((face.Length * Cs + 0.12f < what.Width) != (pass == 1))
                        continue;
                    if (corner && face.Natural && !face.Corner)
                        continue;
                    if (towards.HasValue && Vector2.Dot(face.Out(0f), towards.Value.Opposite().Delta()) < 0.8f)
                        continue;
                    if (what.Box.Body == PropBody.Wall ? OnFace(cell, face, what, out pos, out yaw, out lift) : BeforeFace(cell, face, what, out pos, out yaw, out lift))
                        return true;
                }
            return false;
        }

        /// <summary>Hangs something on a piece of wall.</summary>
        private bool OnFace(int cell, in RockFace.Face face, in Piece what, out Vector2 pos, out float yaw, out float lift)
        {
            pos = default;
            yaw = lift = 0f;
            Vector2 before = face.Middle + face.Out(0f) * 0.12f;
            if (!Rock.Clear(before, 0.2f, out float ground, out float ceiling) || what.High > (face.Top > 0f ? Mathf.Min(face.Top, ceiling) : ceiling) - ground - 0.05f)
                return false;
            // The rock leans: it hangs where the rock comes out farthest behind it.
            float middle = RockFace.LeanAt(ground + (what.Low + what.High) * 0.5f, ground, ceiling);
            Vector2 facing = face.Out(middle), at = face.At(middle);
            float most = float.MinValue, least = float.MaxValue;
            for (int k = 0; k <= 4; k++)
            {
                float share = RockFace.LeanAt(ground + Mathf.Lerp(what.Low, what.High, k * 0.25f), ground, ceiling);
                float shift = Vector2.Dot(face.At(share) - at, facing) * Cs;
                most = Mathf.Max(most, shift);
                least = Mathf.Min(least, shift);
            }
            if (most - least > 0.3f)
                return false;
            float sink = face.Natural ? 0.03f : -0.01f;
            pos = at + facing * ((what.Box.Back * what.Scale - sink + most) / Cs);
            // (Whoever looks a thing's cell up must find open floor.)
            if (!g.IsWalkable(CellOf(pos)) || (!face.Natural && HasPilaster(face)))
                return false;
            yaw = Mathf.Repeat(YawTowards(Vector2.zero, facing), 360f);
            if (!RoomInFront(what, pos, yaw, most - least + 0.1f + Mathf.Max(0f, sink)))
                return false;
            lift = ground - g.FloorHeight[cell] + what.Lift;
            return true;
        }

        /// <summary>No rock in what hangs on a wall, nor right in front of it.</summary>
        private bool RoomInFront(in Piece what, Vector2 pivot, float yaw, float behind)
        {
            float z0 = what.Box.Min.z * what.Scale + behind, z1 = Mathf.Max(what.Box.Max.z * what.Scale, z0) + 0.25f;
            for (int i = 0; i <= 4; i++)
                for (int j = 0; j <= 1; j++)
                {
                    float x = Mathf.Lerp(what.Box.Min.x, what.Box.Max.x, i * 0.25f) * what.Scale;
                    Vector2 at = pivot + Rotate(new Vector2(x, j == 0 ? z0 : z1) / Cs, yaw);
                    if (!Rock.Clear(at, Mathf.Max(0.05f, what.Low), out _, out _) || !Rock.Clear(at, what.High, out _, out _))
                        return false;
                }
            return true;
        }

        /// <summary>Stands something in front of a piece of wall, a little farther out when it doesn't fit right against it.</summary>
        private bool BeforeFace(int cell, in RockFace.Face face, in Piece what, out Vector2 pos, out float yaw, out float lift)
        {
            pos = default;
            lift = 0f;
            Vector2 facing = face.Out(0f);
            yaw = Mathf.Repeat(YawTowards(Vector2.zero, facing), 360f);
            if (!Rock.Clear(face.Middle + facing * 0.12f, 0.2f, out float ground, out float ceiling))
                return false;
            float most = 0f;
            for (int k = 0; k <= 2; k++)
                most = Mathf.Max(most, Vector2.Dot(face.At(RockFace.LeanAt(ground + what.High * k * 0.5f, ground, ceiling)) - face.Middle, facing) * Cs);
            float into = face.Natural && Grows(what.Kind) ? Mathf.Min(0.4f * what.Box.Depth * what.Scale, 0.35f) : 0f;
            float gap = face.Natural ? 0.03f : 0.01f + Plinth(what.Box);
            for (int step = 0; step < 4; step++)
            {
                pos = face.Middle + facing * ((what.Box.Back * what.Scale + gap + most - into) / Cs + step * 0.08f);
                // (And air in front of it, not the opposite wall of a cleft.)
                Vector2 front = pos + facing * ((what.Box.Max.z * what.Scale + 0.05f) / Cs);
                if (g.IsWalkable(CellOf(pos)) && Rock.Clear(front, 0.1f, out _, out _) && StandsFree(what, pos, yaw, into, out float height, cell) && KeepsWay(what, pos, yaw))
                {
                    lift = height - g.FloorHeight[cell] + what.Lift;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Puts something into a corner of a cell between two walls, facing out of it.</summary>
        private bool InTheCorner(int cell, in Piece what, out Vector2 pos, out float yaw, out float lift)
        {
            for (int d = 0; d < 4; d++)
            {
                Dir4 a = (Dir4)d, b = a.Right();
                if (!g.IsRock(g.Neighbor(cell, d)) || !g.IsRock(g.Neighbor(cell, (int)b)))
                    continue;
                Vector2 into = -((Vector2)a.Delta() + (Vector2)b.Delta()), corner = CellPos(cell) - into * 0.5f;
                if (Rock.Natural(g.X(cell) - (into.x > 0f ? 1 : 0), g.Y(cell) - (into.y > 0f ? 1 : 0)))
                {
                    if (ByTheWall(cell, what, null, true, out pos, out yaw, out lift))
                        return true;
                    continue;
                }
                lift = what.Lift;
                if (what.Box.Body == PropBody.Wall)
                {
                    // Across the corner (cobwebs): its pivot on the diagonal, as far out as it is deep.
                    pos = corner + into.normalized * (what.Box.Back * what.Scale / Cs);
                    yaw = Mathf.Repeat(YawTowards(Vector2.zero, into), 360f);
                    if (CellOf(pos) == cell)
                        return true;
                    continue;
                }
                Dir4 facing = rng.Chance(0.5f) ? a.Opposite() : b.Opposite();
                pos = CornerSpot(what.Box, corner, a, b, facing, what.Scale, 0.05f) - CentreOffset(what.Box, facing, what.Scale);
                yaw = facing.Yaw();
                if (g.IsWalkable(CellOf(pos)) && StandsFree(what, pos, yaw, 0f, out float height, cell) && KeepsWay(what, pos, yaw))
                {
                    lift += height - g.FloorHeight[cell];
                    return true;
                }
            }
            pos = default;
            yaw = lift = 0f;
            return false;
        }

        private bool HasPilaster(in RockFace.Face face)
        {
            foreach (WallPlan.Spot s in Pilasters)
                if ((s.At - face.Middle).sqrMagnitude < 0.25f)
                    return true;
            return false;
        }

        /// <summary>A point is in one of the pilasters on the walls (or right beside it).</summary>
        private bool InPilaster(Vector2 at)
        {
            if (Pilasters.Count == 0)
                return false;
            Bounds size = p.Walls.Pilaster.Foot;
            float half = (size.extents.x + 0.02f) / Cs, depth = (size.max.z + 0.02f) / Cs;
            foreach (WallPlan.Spot s in Pilasters)
            {
                Vector2 off = at - s.At;
                if (Mathf.Abs(Vector2.Dot(off, (Vector2)s.Side.Right().Delta())) < half && -Vector2.Dot(off, (Vector2)s.Side.Delta()) < depth && off.sqrMagnitude < 1f)
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ on the ground

        /// <summary>Puts something on (or hangs it over) open ground near the middle of a cell, turned any way.</summary>
        private bool OnTheGround(int cell, in Piece what, out Vector2 pos, out float yaw, out float lift)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                yaw = rng.Range(0f, 360f);
                float off = 0.15f - 0.07f * attempt;
                pos = CellPos(cell) + new Vector2(rng.Range(-off, off), rng.Range(-off, off));
                float height;
                if (what.Box.Body == PropBody.Hanging)
                {
                    // (The edge of a shaft in the ceiling is uneven rock too: not right beside it.)
                    if (!Rock.Clear(pos, 0.05f, out height, out _) || !UnderCeiling(pos, what.Width * 0.5f / Cs + 0.5f))
                        continue;
                }
                else if (!StandsFree(what, pos, yaw, 0f, out height, cell) || !KeepsWay(what, pos, yaw))
                    continue;
                lift = height - g.FloorHeight[cell] + what.Lift;
                return true;
            }
            pos = default;
            yaw = lift = 0f;
            return false;
        }

        /// <summary>Is there a ceiling over a point and <paramref name="reach"/> cells round it (no shaft that people fall through)?</summary>
        private bool UnderCeiling(Vector2 point, float reach)
        {
            for (int y = Mathf.FloorToInt(point.y - reach); y <= Mathf.FloorToInt(point.y + reach); y++)
                for (int x = Mathf.FloorToInt(point.x - reach); x <= Mathf.FloorToInt(point.x + reach); x++)
                    if (g.InBounds(x, y) && g.Has(g.Index(x, y), CellFlags.NoCeiling))
                        return false;
            return true;
        }

        /// <summary>
        /// Does something stand free at a point: no rock in it (but for the <paramref name="into"/> meters its back may be in
        /// the wall), ground under all of it, level enough, and nothing else there? Gives the height it stands at.
        /// <paramref name="cell"/> is the free cell it was meant for (the one under it, if none is named): along a wall it may come to
        /// stand in the next one, which something else may have.
        /// </summary>
        private bool StandsFree(in Piece what, Vector2 pivot, float yaw, float into, out float height, int cell = -1)
        {
            if (!Rock.Clear(pivot, 0.05f, out height, out float ceiling))
                return false;
            int here = cell >= 0 ? cell : CellOf(pivot);
            float lowest = height, highest = height, z0 = what.Box.Min.z * what.Scale + into, z1 = what.Box.Max.z * what.Scale;
            float x0 = what.Box.Min.x * what.Scale, x1 = what.Box.Max.x * what.Scale;
            // What grows gets narrower towards its top.
            float top = Mathf.Max(0.15f, what.High - 0.1f), narrow = Grows(what.Kind) ? 0.6f : 1f;
            if (SizedByCeiling(what.Kind))
                top = Mathf.Min(top, (ceiling - height) * 0.75f);   // (it is as tall as the cave there, and grown together with its vault)
            int nx = Mathf.Max(1, Mathf.CeilToInt((x1 - x0) / 0.45f)), nz = Mathf.Max(1, Mathf.CeilToInt((z1 - z0) / 0.45f));
            for (int i = 0; i <= nx; i++)
                for (int j = 0; j <= nz; j++)
                {
                    var offset = new Vector2(Mathf.Lerp(x0, x1, i / (float)nx), Mathf.Lerp(z0, z1, j / (float)nz));
                    Vector2 at = pivot + Rotate(offset * narrow / Cs, yaw);
                    if (!Rock.Clear(at, 0.1f, out float floorAt, out _) || (what.Box.Body == PropBody.Solid && InPilaster(at)))
                        return false;
                    lowest = Mathf.Min(lowest, floorAt);
                    highest = Mathf.Max(highest, floorAt);
                    if (what.Box.Body == PropBody.Solid && (!Rock.Clear(at, Mathf.Max(0.1f, height + top * 0.5f - floorAt), out _, out _) || !Rock.Clear(at, Mathf.Max(0.1f, height + top - floorAt), out _, out _)))
                        return false;
                    int c = CellOf(at);
                    if (c != here && g.IsWalkable(c) && (Blocked(c) || g.Type[c] == CellType.Door))
                        return false;
                }
            bool light = what.Kind == DungeonPrimitive.MagicCircle;
            if (highest - lowest > (Grows(what.Kind) ? 0.9f : what.Box.Body == PropBody.Cover ? 0.12f : light ? 0.25f : 0.4f))
                return false;
            // On uneven ground it stands a little in it, rather than over it; only what is flat (a circle of light, a puddle)
            // lies over all of it.
            height = light || what.Box.Body == PropBody.Cover ? highest + (light ? 0.02f : 0f) : Mathf.Lerp(height, lowest, 0.6f);
            return true;
        }

        /// <summary>
        /// Would every way past still be open with something solid standing here: are the cells round it still joined to each
        /// other without the ones it takes, by ways wide enough to walk (and is there still room for somebody in every nook it
        /// reaches into) - and the wide ways still wide?
        /// </summary>
        private bool KeepsWay(in Piece what, Vector2 pivot, float yaw) => KeepsSomeWay(what, pivot, yaw) && KeepsWide(what, pivot, yaw);

        /// <summary>Do the wide ways stay wide with this standing there (see <see cref="WideWays"/>)?</summary>
        private bool KeepsWide(in Piece what, Vector2 pivot, float yaw) =>
            what.Box.Body != PropBody.Solid || ways.Keeps(GroundOf(what.Box, pivot, yaw, what.Scale));

        private WideWays.Ground GroundOf(in PropBox box, Vector2 pivot, float yaw, float scale) =>
            new WideWays.Ground(pivot, yaw, new Vector2(box.Min.x, box.Min.z) * (scale / Cs), new Vector2(box.Max.x, box.Max.z) * (scale / Cs));

        private bool KeepsSomeWay(in Piece what, Vector2 pivot, float yaw)
        {
            if (what.Box.Body != PropBody.Solid)
                return true;
            Under(what, pivot, yaw);
            if (under.Count == 0 && pinched.Count == 0)
                return true;
            foreach (int c in under)
                if (!LeavesRoom(g.Area[c]))
                    return false;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            around.Clear();
            foreach (int c in under)
            {
                if (g.Has(c, CellFlags.Landing))
                    return false;
                Near(c);
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (Passable(nb) && !around.Contains(nb))
                        around.Add(nb);
                }
            }
            foreach (int way in pinched)   // (each is in there twice: from both its ends)
            {
                int c = way >> 2;
                Near(c);
                if (Passable(c) && Passable(g.Neighbor(c, way & 3)) && !around.Contains(c))
                    around.Add(c);
            }
            if (around.Count < 2)
                return true;
            // From one of them to all the others, no farther than a few steps away.
            wave.Clear();
            wave.Add(around[0]);
            for (int i = 0; i < wave.Count; i++)
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(wave[i], d);
                    if (Passable(nb) && Wide(wave[i], d) && g.X(nb) >= x0 && g.X(nb) <= x1 && g.Y(nb) >= y0 && g.Y(nb) <= y1 && !wave.Contains(nb))
                        wave.Add(nb);
                }
            foreach (int c in around)
                if (!wave.Contains(c))
                    return false;
            return true;

            bool Passable(int c) => c >= 0 && g.IsWalkable(c) && (stood == null || !stood[c]) && !under.Contains(c);

            bool Wide(int c, int d) => (narrow == null || (narrow[c] & 1 << d) == 0) && !pinched.Contains(c * 4 + d);

            bool LeavesRoom(int area)
            {
                if (area < 0)
                    return true;
                foreach (int c in floor.Areas[area].Cells)
                    if (Passable(c))
                        return true;
                return false;
            }

            void Near(int c)
            {
                x0 = Mathf.Min(x0, g.X(c) - 3);
                y0 = Mathf.Min(y0, g.Y(c) - 3);
                x1 = Mathf.Max(x1, g.X(c) + 3);
                y1 = Mathf.Max(y1, g.Y(c) + 3);
            }
        }

        /// <summary>
        /// Fills <see cref="under"/> with the cells nobody could stand in the middle of any more with something standing here,
        /// and <see cref="pinched"/> with the ways between two cells' middles it comes too near to.
        /// </summary>
        private void Under(in Piece what, Vector2 pivot, float yaw)
        {
            const float Body = 0.5f;   // half a player (meters); the air round one is FreeWays' business
            under.Clear();
            pinched.Clear();
            Vector2 min = new Vector2(what.Box.Min.x, what.Box.Min.z) * what.Scale, max = new Vector2(what.Box.Max.x, what.Box.Max.z) * what.Scale;
            float reach = (new Vector2(Mathf.Max(-min.x, max.x), Mathf.Max(-min.y, max.y)).magnitude + Body) / Cs + 1f;
            for (int y = Mathf.FloorToInt(pivot.y - reach); y <= Mathf.FloorToInt(pivot.y + reach); y++)
                for (int x = Mathf.FloorToInt(pivot.x - reach); x <= Mathf.FloorToInt(pivot.x + reach); x++)
                {
                    if (!g.InBounds(x, y) || !g.IsWalkable(g.Index(x, y)))
                        continue;
                    int c = g.Index(x, y);
                    Vector2 at = Rotate(new Vector2(x + 0.5f, y + 0.5f) - pivot, -yaw) * Cs;
                    if (Nearness(at, at, min, max) < Body * Body)
                        under.Add(c);
                    for (int d = 0; d < 2; d++)   // (to the south and west it is the neighbour's way north or east)
                    {
                        int nb = g.Neighbor(c, d);
                        if (nb < 0 || !g.IsWalkable(nb) || Nearness(at, at + Rotate(((Dir4)d).Delta(), -yaw) * Cs, min, max) >= Body * Body)
                            continue;
                        pinched.Add(c * 4 + d);
                        pinched.Add(nb * 4 + d + 2);
                    }
                }
        }

        /// <summary>How near the straight way between two points comes to a rectangle (squared; to within a centimeter).</summary>
        private static float Nearness(Vector2 from, Vector2 to, Vector2 min, Vector2 max)
        {
            float least = float.MaxValue;
            int steps = from == to ? 0 : 10;
            for (int i = 0; i <= steps; i++)
            {
                Vector2 at = steps == 0 ? from : Vector2.Lerp(from, to, i / (float)steps);
                float dx = Mathf.Max(0f, Mathf.Max(min.x - at.x, at.x - max.x)), dy = Mathf.Max(0f, Mathf.Max(min.y - at.y, at.y - max.y));
                least = Mathf.Min(least, dx * dx + dy * dy);
            }
            return least;
        }

        /// <summary>Remembers that something stands here (see <see cref="KeepsWay"/>).</summary>
        private void Stood(in Piece what, Vector2 pivot, float yaw)
        {
            if (what.Box.Body != PropBody.Solid)
                return;
            if (stood == null)
            {
                stood = new bool[g.Count];
                narrow = new byte[g.Count];
            }
            ways.Stand(GroundOf(what.Box, pivot, yaw, what.Scale));
            Under(what, pivot, yaw);
            foreach (int c in under)
            {
                stood[c] = true;
                g.Set(c, CellFlags.Occupied);
            }
            foreach (int way in pinched)
                narrow[way >> 2] |= (byte)(1 << (way & 3));
        }
    }
}
