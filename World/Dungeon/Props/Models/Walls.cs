using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    // What is built into the walls: every kind of dungeon has a set of its own - plinths, bands, cornices, half columns, door
    // frames, windows, cracks. This file has the way they are made; the sets are in the files beside it.
    public static partial class PropModels
    {
        /// <summary>
        /// The architecture of a kind of dungeon, for cells <paramref name="cell"/> meters wide and doors <paramref name="door"/>
        /// meters high (see <see cref="WallSet"/>).
        /// </summary>
        public static WallSet Walls(PropPalette colors, DungeonType type, float cell = 1.5f, float door = 3f)
        {
            var w = new WallSet(type, colors, cell, door);
            switch (type)
            {
                case DungeonType.Crypt: CryptWalls(w); break;
                case DungeonType.DeepCaves: MineWalls(w); break;
                case DungeonType.Fortress: FortressWalls(w); break;
                case DungeonType.Labyrinth: LabyrinthWalls(w); break;
                case DungeonType.SunkenTemple: TempleWalls(w); break;
                case DungeonType.VolcanicForge: ForgeWalls(w); break;
                case DungeonType.Cathedral: CathedralWalls(w); break;
                case DungeonType.Prison: PrisonWalls(w); break;
                case DungeonType.FrozenDepths: FrozenWalls(w); break;
                case DungeonType.OvergrownRuins: OvergrownWalls(w); break;
                case DungeonType.Tower: TowerWalls(w); break;
                case DungeonType.Undercity: TownWalls(w); break;
                case DungeonType.FungalHive: HiveWalls(w); break;
                case DungeonType.ChasmIslands: IslandWalls(w); break;
                case DungeonType.DragonsDen: DragonWalls(w); break;
                case DungeonType.AstralVoid: AstralWalls(w); break;
                default: ClassicWalls(w); break;
            }
            return w;
        }

        // ------------------------------------------------------------------ along the walls

        private const PaintFinish OfWall = PaintFinish.Wall, OfTrim = PaintFinish.Trim;

        /// <summary>
        /// A moulding as long as <paramref name="width"/>: pairs of how far it stands out and how high, going up. What would
        /// close its ends goes into parts of their own, for the places where the wall ends.
        /// </summary>
        private static void Moulding(PropDesign d, float width, Color color, PaintFinish finish, params float[] outAndUp)
        {
            PropMesh m = d.Into.Paint(color, finish), left = EndOf(d, WallSet.LeftEnd).Paint(color, finish), right = EndOf(d, WallSet.RightEnd).Paint(color, finish);
            float x = width * 0.5f;
            for (int i = 0; i + 3 < outAndUp.Length; i += 2)
            {
                float z0 = outAndUp[i], y0 = outAndUp[i + 1], z1 = outAndUp[i + 2], y1 = outAndUp[i + 3];
                m.Quad(V(-x, y0, z0), V(x, y0, z0), V(x, y1, z1), V(-x, y1, z1), V(0f, z0 - z1, y1 - y0));
                if (y1 - y0 < 0.0005f || z0 + z1 < 0.001f)
                    continue;
                left.Quad(V(-x, y0, 0f), V(-x, y0, z0), V(-x, y1, z1), V(-x, y1, 0f), Vector3.left);
                right.Quad(V(x, y0, 0f), V(x, y0, z0), V(x, y1, z1), V(x, y1, 0f), Vector3.right);
            }
        }

        private static PropMesh EndOf(PropDesign d, string side)
        {
            foreach (PropPart part in d.Parts)
                if (part.Name == side)
                    return part.Mesh;
            return d.Part(side, Vector3.zero).Mesh;
        }

        /// <summary>A row of cut stones along the foot of a wall, no two alike.</summary>
        private static void Blocks(PropDesign d, float width, int count, float height, float depth, Color color, float bevel = 0.03f, float uneven = 0.06f, PaintFinish finish = PaintFinish.Matte)
        {
            float from = -width * 0.5f;
            for (int i = 0; i < count; i++)
            {
                float to = i == count - 1 ? width * 0.5f : -width * 0.5f + width * (i + 1f + d.Dice.Between(-0.22f, 0.22f)) / count;
                d.Into.Paint(d.Vary(color, 0.09f), finish);
                Raised(d.Into, Rect.MinMaxRect(from + 0.004f, 0f, to - 0.004f, d.Vary(height, uneven)), 0f, d.Vary(depth, 0.12f), bevel, false);
                from = to;
            }
        }

        // ------------------------------------------------------------------ on the walls

        /// <summary>
        /// A flat stone, board or plate that stands out from <paramref name="z0"/> to <paramref name="z1"/>, its edges bevelled. Nothing is
        /// drawn behind it.
        /// </summary>
        private static void Raised(PropMesh m, Rect r, float z0, float z1, float bevel = 0.012f, bool foot = true)
        {
            bevel = Mathf.Min(bevel, Mathf.Min(r.width, r.height) * 0.45f);
            Vector3 a = V(r.xMin, r.yMin, z0), b = V(r.xMax, r.yMin, z0), c = V(r.xMax, r.yMax, z0), e = V(r.xMin, r.yMax, z0);
            Vector3 a1 = V(r.xMin + bevel, r.yMin + (foot ? bevel : 0f), z1), b1 = V(r.xMax - bevel, a1.y, z1), c1 = V(b1.x, r.yMax - bevel, z1), e1 = V(a1.x, c1.y, z1);
            m.Quad(a1, b1, c1, e1, Vector3.forward);
            if (foot)
                m.Quad(a, b, b1, a1, V(0f, -1f, 0.1f));
            m.Quad(e, c, c1, e1, V(0f, 1f, 0.1f));
            m.Quad(a, e, e1, a1, V(-1f, 0f, 0.1f));
            m.Quad(b, c, c1, b1, V(1f, 0f, 0.1f));
        }

        /// <summary>The same with any convex outline (its corners in order).</summary>
        private static void Raised(PropMesh m, Vector2[] outline, float z0, float z1, float bevel = 0.012f)
        {
            int n = outline.Length;
            Vector2 middle = Vector2.zero;
            foreach (Vector2 p in outline)
                middle += p / n;
            var front = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 q = outline[i] + (middle - outline[i]).normalized * bevel;
                front[i] = V(q.x, q.y, z1);
            }
            m.Polygon(front, Vector3.forward);
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Vector2 edge = outline[j] - outline[i], side = new Vector2(edge.y, -edge.x);
                if (Vector2.Dot(side, (outline[i] + outline[j]) * 0.5f - middle) < 0f)
                    side = -side;
                m.Quad(V(outline[i].x, outline[i].y, z0), V(outline[j].x, outline[j].y, z0), front[j], front[i], V(side.x, side.y, side.magnitude * 0.05f));
            }
        }

        /// <summary>Something flat on the wall: a pane, a stain, a patch.</summary>
        private static void Flat(PropMesh m, IReadOnlyList<Vector2> outline, float z)
        {
            var corners = new Vector3[outline.Count];
            for (int i = 0; i < corners.Length; i++)
                corners[i] = V(outline[i].x, outline[i].y, z);
            m.Polygon(corners, Vector3.forward);
        }

        private static void Flat(PropMesh m, Rect r, float z) => m.Quad(V(r.xMin, r.yMin, z), V(r.xMax, r.yMin, z), V(r.xMax, r.yMax, z), V(r.xMin, r.yMax, z), Vector3.forward);

        /// <summary>A flat stroke from point to point on a wall.</summary>
        private static void Stroke(PropMesh m, Vector2 a, Vector2 b, float width, float z, float endWidth = -1f)
        {
            Vector2 along = b - a;
            if (along.sqrMagnitude < 1e-8f)
                return;
            Vector2 side = new Vector2(-along.y, along.x).normalized * 0.5f, s0 = side * width, s1 = side * (endWidth >= 0f ? endWidth : width);
            m.Quad(V(a.x - s0.x, a.y - s0.y, z), V(b.x - s1.x, b.y - s1.y, z), V(b.x + s1.x, b.y + s1.y, z), V(a.x + s0.x, a.y + s0.y, z), Vector3.forward);
        }

        /// <summary>A small pointed stud on a wall: a nail, a rivet, the end of a bone.</summary>
        private static void Stud(PropMesh m, Vector2 at, float z, float size, float high)
        {
            Vector3 tip = V(at.x, at.y, z + high);
            for (int i = 0; i < 4; i++)
            {
                Vector2 a = at + Regular(4, size, 45f)[i], b = at + Regular(4, size, 45f)[(i + 1) % 4], away = (a + b) * 0.5f - at;
                Vector3 p = V(a.x, a.y, z), q = V(b.x, b.y, z);
                if (Vector3.Dot(Vector3.Cross(q - p, tip - p), V(away.x, away.y, size)) > 0f)
                    m.Triangle(p, q, tip);
                else
                    m.Triangle(p, tip, q);
            }
        }

        /// <summary>A flat blot with an uneven edge around a point: damp, soot, moss, ice.</summary>
        private static void Patch(PropDesign d, PropMesh m, Vector2 at, float halfWidth, float halfHeight, float z, int corners = 9, float uneven = 0.25f)
        {
            var edge = new Vector2[corners];
            float turn = d.Dice.Between(0f, 1f);
            for (int i = 0; i < corners; i++)
            {
                float a = (i + turn) * Mathf.PI * 2f / corners, r = d.Dice.Between(1f - uneven, 1f);
                edge[i] = at + new Vector2(Mathf.Cos(a) * halfWidth * r, Mathf.Sin(a) * halfHeight * r);
            }
            Flat(m, edge, z);
        }

        /// <summary>A leaf on a wall, hanging from its root: one face, seen from the room.</summary>
        private static void WallLeaf(PropMesh m, Vector3 root, float angle, float size, float lift = 0.02f)
        {
            Vector2 way = new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * size, side = new Vector2(way.y, -way.x) * 0.36f;
            m.Quad(root, root + V(way.x * 0.45f + side.x, way.y * 0.45f + side.y, lift), root + V(way.x, way.y, lift * 0.3f), root + V(way.x * 0.45f - side.x, way.y * 0.45f - side.y, lift), Vector3.forward);
        }

        /// <summary>A creeper on a wall from point to point (x, y, and z off the wall), with leaves to both sides.</summary>
        private static void Creeper(PropDesign d, Vector3[] way, Color leaf, float leafSize, float every, float thick = 0.02f)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(d.Colors.Bark));
            for (int i = 0; i + 1 < way.Length; i++)
                Bar(m, way[i], way[i + 1], Mathf.Lerp(thick, thick * 0.4f, i / (float)way.Length));
            float walked = every * 0.5f;
            int side = 1;
            for (int i = 0; i + 1 < way.Length; i++)
            {
                float length = (way[i + 1] - way[i]).magnitude;
                while (walked < length)
                {
                    m.Paint(d.Vary(leaf, 0.22f));
                    WallLeaf(m, Vector3.Lerp(way[i], way[i + 1], walked / length) + V(0f, 0f, 0.012f), side * d.Dice.Between(70f, 150f), leafSize * d.Dice.Between(0.75f, 1.2f));
                    side = -side;
                    walked += every * d.Dice.Between(0.75f, 1.25f);
                }
                walked -= length;
            }
        }

        /// <summary>A skull that looks out of a wall, its chin at the point (about 0.2 m high at scale 1).</summary>
        private static void WallSkull(PropDesign d, Vector3 at, float scale = 1f, Color? color = null)
        {
            Color bone = color ?? d.Vary(d.Colors.OldBone, 0.12f);
            PropMesh m = d.Into.Push(at, default, scale);
            m.Paint(bone);
            HalfTurn(m, V(0f, 0.05f, 0f), 5, 1.05f, 0.045f, 0f, 0.075f, 0.035f, 0.086f, 0.085f, 0.06f, 0.135f, 0f, 0.155f);
            Raised(m, Rect.MinMaxRect(-0.036f, 0f, 0.036f, 0.066f), 0f, 0.075f, 0.008f);
            m.Paint(d.Colors.Soot);
            for (int s = -1; s <= 1; s += 2)
                Flat(m, new[] { new Vector2(s * 0.014f, 0.088f), new Vector2(s * 0.05f, 0.092f), new Vector2(s * 0.048f, 0.122f), new Vector2(s * 0.016f, 0.118f) }, 0.093f);
            Flat(m, new[] { new Vector2(-0.009f, 0.062f), new Vector2(0.009f, 0.062f), new Vector2(0f, 0.083f) }, 0.088f);
            m.Pop();
        }

        /// <summary>
        /// The outline of an arched opening standing on y = 0: straight up to <paramref name="spring"/>, then an arch
        /// <paramref name="rise"/> high (half the width: round; more: pointed; less: flat).
        /// </summary>
        private static Vector2[] Arched(float half, float spring, float rise, int steps = 6, float wider = 0f)
        {
            var o = new Vector2[steps * 2 + 3];
            half += wider;
            rise += wider;
            o[0] = new Vector2(-half, 0f);
            for (int i = 0; i <= steps * 2; i++)
            {
                float x = -half * Mathf.Cos(Mathf.PI * i / (steps * 2f));
                o[i + 1] = new Vector2(x, spring + WallDetails.ArchCurve(x + half, half * 2f, rise));
            }
            o[o.Length - 1] = new Vector2(half, 0f);
            return o;
        }

        private static Vector2[] Moved(Vector2[] outline, float x, float y)
        {
            var o = new Vector2[outline.Length];
            for (int i = 0; i < o.Length; i++)
                o[i] = outline[i] + new Vector2(x, y);
            return o;
        }

        /// <summary>
        /// A frame between two outlines with as many corners each: its front at <paramref name="z1"/>, its outer side going back to
        /// <paramref name="z0"/>, its inner side to <paramref name="zIn"/>.
        /// </summary>
        private static void Framed(PropMesh m, Vector2[] inner, Vector2[] outer, float z0, float z1, float zIn, bool closed = false)
        {
            int n = inner.Length;
            for (int i = 0; i < (closed ? n : n - 1); i++)
            {
                int j = (i + 1) % n;
                Vector2 a = inner[i], b = inner[j], c = outer[j], e = outer[i], away = (c + e - a - b) * 0.5f;
                m.Quad(V(a.x, a.y, z1), V(b.x, b.y, z1), V(c.x, c.y, z1), V(e.x, e.y, z1), Vector3.forward);
                m.Quad(V(e.x, e.y, z0), V(c.x, c.y, z0), V(c.x, c.y, z1), V(e.x, e.y, z1), V(away.x, away.y, 0f));
                m.Quad(V(a.x, a.y, zIn), V(b.x, b.y, zIn), V(b.x, b.y, z1), V(a.x, a.y, z1), V(-away.x, -away.y, 0f));
            }
        }

        /// <summary>The wedge-shaped stones of an arch round a point, standing out from the wall.</summary>
        private static void Voussoirs(PropDesign d, Vector2 center, float inner, float outer, int stones, float depth, Color color, float from = -90f, float to = 90f, float key = 0f)
        {
            for (int i = 0; i < stones; i++)
            {
                float a = Mathf.Lerp(from, to, i / (float)stones) + 0.5f, b = Mathf.Lerp(from, to, (i + 1f) / stones) - 0.5f;
                bool middle = key > 0f && i == stones / 2;
                float r = middle ? outer + key : outer;
                Vector2 P(float angle, float radius) => center + new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * radius;
                d.Into.Paint(d.Vary(color, 0.1f));
                Raised(d.Into, new[] { P(a, inner), P(a, r), P(b, r), P(b, inner) }, 0f, middle ? depth * 1.35f : depth * d.Dice.Between(0.88f, 1.08f), 0.01f);
            }
        }

        // ------------------------------------------------------------------ up the walls

        /// <summary>Sides between two outlines seen from above (x, z), one over the other: they face to the left of the way they run.</summary>
        private static void Sides(PropMesh m, Vector2[] low, float y0, Vector2[] high, float y1)
        {
            for (int i = 0; i + 1 < low.Length; i++)
            {
                Vector2 way = low[i + 1] - low[i];
                if (way.sqrMagnitude < 1e-8f)
                    way = high[i + 1] - high[i];
                if (way.sqrMagnitude < 1e-8f)
                    continue;
                var facing = new Vector2(-way.y, way.x).normalized;
                float outwards = Vector2.Dot((high[i] + high[i + 1] - low[i] - low[i + 1]) * 0.5f, facing), up = y1 - y0;
                m.Quad(V(low[i].x, y0, low[i].y), V(low[i + 1].x, y0, low[i + 1].y), V(high[i + 1].x, y1, high[i + 1].y), V(high[i].x, y1, high[i].y),
                    V(facing.x * up, -outwards, facing.y * up));
            }
        }

        private static Vector2[] PlanOf(float width, float depth, float cut)
        {
            float x = width * 0.5f;
            cut = Mathf.Min(cut, Mathf.Min(x * 0.98f, depth * 0.98f));
            return new[] { new Vector2(-x, 0f), new Vector2(-x, depth - cut), new Vector2(-x + cut, depth), new Vector2(x - cut, depth), new Vector2(x, depth - cut), new Vector2(x, 0f) };
        }

        /// <summary>A square half column: threes of width, depth and height going up, its edges cut off by <paramref name="cut"/>.</summary>
        private static void Pier(PropMesh m, float cut, params float[] widthDepthHeight)
        {
            for (int i = 0; i + 5 < widthDepthHeight.Length; i += 3)
                Sides(m, PlanOf(widthDepthHeight[i], widthDepthHeight[i + 1], cut), widthDepthHeight[i + 2], PlanOf(widthDepthHeight[i + 3], widthDepthHeight[i + 4], cut), widthDepthHeight[i + 5]);
        }

        /// <summary>The front half of a turned shape: pairs of radius and height going up. <paramref name="deep"/> flattens or deepens it.</summary>
        private static void HalfTurn(PropMesh m, Vector3 foot, int sides, float deep, params float[] radiusAndHeight)
        {
            Vector2[] Plan(float radius)
            {
                var plan = new Vector2[sides + 1];
                for (int s = 0; s <= sides; s++)
                {
                    float a = (-90f + s * 180f / sides) * Mathf.Deg2Rad;
                    plan[s] = new Vector2(Mathf.Sin(a) * radius, Mathf.Cos(a) * radius * deep);
                }
                return plan;
            }
            m.Push(foot);
            for (int i = 0; i + 3 < radiusAndHeight.Length; i += 2)
                Sides(m, Plan(radiusAndHeight[i]), radiusAndHeight[i + 1], Plan(radiusAndHeight[i + 2]), radiusAndHeight[i + 3]);
            m.Pop();
        }

        /// <summary>
        /// Round a corner that sticks out into the room (the rock is behind it, towards -x and -z): threes of how far it reaches along
        /// the two walls, how far it stands out from them, and the height, going up.
        /// </summary>
        private static void Edge(PropMesh m, float cut, params float[] reachDepthHeight)
        {
            Vector2[] Plan(float a, float b)
            {
                float c = Mathf.Min(cut, b + a * 0.9f);
                return new[] { new Vector2(-a, 0f), new Vector2(-a, b), new Vector2(b - c, b), new Vector2(b, b - c), new Vector2(b, -a), new Vector2(0f, -a) };
            }
            for (int i = 0; i + 5 < reachDepthHeight.Length; i += 3)
                Sides(m, Plan(reachDepthHeight[i], reachDepthHeight[i + 1]), reachDepthHeight[i + 2], Plan(reachDepthHeight[i + 3], reachDepthHeight[i + 4]), reachDepthHeight[i + 5]);
        }

        /// <summary>A beam under a ceiling, one meter long: how wide, how high, its lower edges cut off.</summary>
        private static void BeamOf(PropMesh m, float width, float height, float cut)
        {
            float w = width * 0.5f;
            Vector2[] outline = { new Vector2(-w, 0f), new Vector2(-w, -height + cut), new Vector2(-w + cut, -height), new Vector2(w - cut, -height), new Vector2(w, -height + cut), new Vector2(w, 0f) };
            for (int i = 0; i + 1 < outline.Length; i++)
            {
                Vector2 a = outline[i], b = outline[i + 1], way = b - a;
                m.Quad(V(-0.5f, a.y, a.x), V(0.5f, a.y, a.x), V(0.5f, b.y, b.x), V(-0.5f, b.y, b.x), V(0f, -Mathf.Abs(way.x), way.x == 0f ? a.x : (a.x + b.x) * Mathf.Abs(way.y)));
            }
        }

        // ------------------------------------------------------------------ doorways

        /// <summary>The measures of a doorway through a wall one cell thick: x across it, z through it.</summary>
        private readonly struct Doorway
        {
            /// <summary>Half of it from rock to rock, half the opening between the posts of the frame.</summary>
            public readonly float Half, Open;
            /// <summary>The height of the opening, and of the gap in the wall that the frame fills up to its top.</summary>
            public readonly float Door, Gap;
            /// <summary>Where the two faces of the wall are (z).</summary>
            public readonly float Face;
            public readonly bool Wide;

            public Doorway(WallSet w, bool wide)
            {
                Wide = wide;
                Half = wide ? w.Cell : w.Cell * 0.5f;
                Open = Half - DungeonMesher.DoorPost(w.Cell, wide);
                Door = w.Door;
                Gap = w.Gap;
                Face = w.Cell * 0.5f;
            }
        }

        /// <summary>Both door frames of a set, drawn by the same hand. They give way between 1.3 and 2 m where a passage is low.</summary>
        private static void Frames(WallSet w, Action<PropDesign, Doorway> draw)
        {
            w.Add(WallPart.DoorFrame, "Door Frame", 1, w.Gap, 1.3f, 2f, d => draw(d, new Doorway(w, false)));
            w.Add(WallPart.WideDoorFrame, "Wide Door Frame", 1, w.Gap, 1.3f, 2f, d => draw(d, new Doorway(w, true)));
        }

        /// <summary>The frame in the middle of the wall: two posts and a lintel up to the top of the gap.</summary>
        private static void Jambs(PropDesign d, Doorway o, Color color, PaintFinish finish = PaintFinish.Matte, float deep = 0.35f)
        {
            PropMesh m = d.Into;
            float z = deep * 0.5f;
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * o.Open, wall = s * o.Half;
                m.Paint(d.Vary(color, 0.05f), finish).Quad(V(x, 0f, -z), V(x, 0f, z), V(x, o.Door, z), V(x, o.Door, -z), V(-s, 0f, 0f));
                for (int f = -1; f <= 1; f += 2)
                    m.Quad(V(x, 0f, f * z), V(wall, 0f, f * z), V(wall, o.Gap, f * z), V(x, o.Gap, f * z), V(0f, 0f, f));
            }
            m.Paint(d.Vary(color, 0.05f), finish).Quad(V(-o.Open, o.Door, -z), V(o.Open, o.Door, -z), V(o.Open, o.Door, z), V(-o.Open, o.Door, z), Vector3.down);
            for (int f = -1; f <= 1; f += 2)
                m.Quad(V(-o.Open, o.Door, f * z), V(o.Open, o.Door, f * z), V(o.Open, o.Gap, f * z), V(-o.Open, o.Gap, f * z), V(0f, 0f, f));
        }

        /// <summary>Draws on the wall round a doorway, once from either side: z = 0 is the wall's face there.</summary>
        private static void OnFaces(PropDesign d, Doorway o, Action<PropMesh> draw)
        {
            for (int i = 0; i < 2; i++)
            {
                d.Into.Push(V(0f, 0f, i == 0 ? o.Face : -o.Face), V(0f, i * 180f, 0f));
                draw(d.Into);
                d.Into.Pop();
            }
        }

        /// <summary>
        /// A casing on the wall round a doorway: upright pieces beside the gap and one over it, <paramref name="wide"/> meters wide and
        /// <paramref name="thick"/> thick, that go a little into the gap. A foot higher than 0 stands on blocks.
        /// </summary>
        private static void Casing(PropDesign d, Doorway o, float wide, float thick, float head, Color color, PaintFinish finish = PaintFinish.Matte, float foot = 0.34f, Color? feet = null)
        {
            const float lap = 0.03f, back = -0.07f;
            float bevel = Mathf.Min(0.03f, thick * 0.4f);
            OnFaces(d, o, m =>
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    float x0 = s * (o.Half - lap), x1 = s * (o.Half + wide);
                    m.Paint(d.Vary(color, 0.05f), finish);
                    m.Quad(V(x0, foot, back), V(x0, foot, thick - bevel), V(x0, o.Gap, thick - bevel), V(x0, o.Gap, back), V(-s, 0f, 0f));
                    m.Quad(V(x0, foot, thick - bevel), V(x0 + s * bevel, foot, thick), V(x0 + s * bevel, o.Gap, thick), V(x0, o.Gap, thick - bevel), V(-s, 0f, 1f));
                    m.Quad(V(x0 + s * bevel, foot, thick), V(x1, foot, thick), V(x1, o.Gap, thick), V(x0 + s * bevel, o.Gap, thick), Vector3.forward);
                    m.Quad(V(x1, foot, 0f), V(x1, foot, thick), V(x1, o.Gap, thick), V(x1, o.Gap, 0f), V(s, 0f, 0f));
                    if (foot <= 0f)
                        continue;
                    m.Paint(d.Vary(feet ?? Dark(color, 0.85f), 0.05f), finish);
                    float a = s * (o.Half - lap - 0.012f), b = s * (o.Half + wide + 0.03f), t = thick + 0.03f;
                    m.Quad(V(a, 0f, back), V(a, 0f, t), V(a, foot, t), V(a, foot, back), V(-s, 0f, 0f));
                    m.Quad(V(a, 0f, t), V(b, 0f, t), V(b, foot, t), V(a, foot, t), Vector3.forward);
                    m.Quad(V(b, 0f, 0f), V(b, 0f, t), V(b, foot, t), V(b, foot, 0f), V(s, 0f, 0f));
                    m.Quad(V(a, foot, t), V(b, foot, t), V(b, foot + 0.03f, 0f), V(a, foot + 0.03f, 0f), Vector3.up);
                }
                if (head <= 0f)
                    return;
                m.Paint(d.Vary(color, 0.05f), finish);
                float w = o.Half + wide, low = o.Gap - lap;
                m.Quad(V(-o.Half, low, back), V(o.Half, low, back), V(o.Half, low, thick), V(-o.Half, low, thick), Vector3.down);
                Raised(m, Rect.MinMaxRect(-w, low, w, o.Gap + head), 0f, thick + 0.012f, 0.012f);
            });
        }
    }
}
