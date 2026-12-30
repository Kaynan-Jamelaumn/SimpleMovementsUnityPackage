using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    // The small shapes many props are made of. They draw into d.Into, in the colours of the dungeon.
    public static partial class PropModels
    {
        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        /// <summary>A place on a circle around the y axis (degrees; 0 = the front).</summary>
        private static Vector3 Round(float degrees, float radius, float y = 0f) =>
            new Vector3(Mathf.Sin(degrees * Mathf.Deg2Rad) * radius, y, Mathf.Cos(degrees * Mathf.Deg2Rad) * radius);

        private static Color Mix(Color a, Color b, float t) => Color.Lerp(a, b, t);
        private static Color Dark(Color c, float k = 0.7f) => PropDesign.Darker(c, k);
        private static Color Light(Color c, float by = 0.3f) => PropDesign.Lighter(c, by);

        private const PaintFinish Matte = PaintFinish.Matte, Glossy = PaintFinish.Glossy, Metal = PaintFinish.Metal;

        // ------------------------------------------------------------------ boards and legs

        private enum Side { X, Y, Z }

        /// <summary>Boards next to each other that fill a box, no two of the same colour. They are laid side by side along an axis.</summary>
        private static void Boards(PropDesign d, Vector3 center, Vector3 size, int count, Color color, Side beside, float gap = 0.006f, float vary = 0.13f)
        {
            int a = (int)beside;
            float wide = size[a] / count;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = center, s = size;
                p[a] = center[a] - size[a] * 0.5f + (i + 0.5f) * wide;
                s[a] = wide - gap;
                d.Into.Paint(d.Vary(color, vary)).Box(p, s);
            }
        }

        private static void Legs(PropDesign d, float width, float depth, float height, float thick, Color color, float foot = 0f)
        {
            for (int i = 0; i < 4; i++)
                d.Into.Paint(d.Vary(color)).Post(V((i % 2 - 0.5f) * (width - thick), foot, (i / 2 - 0.5f) * (depth - thick)), V(thick, height - foot, thick));
        }

        /// <summary>A plain table top on four legs, with rails under the top.</summary>
        private static void TableTop(PropDesign d, float width, float depth, float height, Color top, Color legs, int boards = 4, float thick = 0.05f, float leg = 0.08f)
        {
            Boards(d, V(0f, height - thick * 0.5f, 0f), V(width, thick, depth), boards, top, Side.Z);
            Legs(d, width - 0.08f, depth - 0.08f, height - thick, leg, legs);
            d.Into.Paint(Dark(legs, 0.9f));
            for (int i = 0; i < 2; i++)
            {
                d.Into.Box(V(0f, height - thick - 0.05f, (i - 0.5f) * (depth - 0.16f)), V(width - 0.2f, 0.09f, 0.03f));
                d.Into.Box(V((i - 0.5f) * (width - 0.16f), height - thick - 0.05f, 0f), V(0.03f, 0.09f, depth - 0.2f));
            }
        }

        /// <summary>A wooden crate standing on its foot: boards in a frame.</summary>
        private static void Crate(PropDesign d, Vector3 foot, float width, float height, float depth, Color wood, float yaw = 0f)
        {
            PropMesh m = d.Into.Push(foot, V(0f, yaw, 0f));
            float f = Mathf.Min(width, height) * 0.13f;
            int boards = Mathf.Max(2, Mathf.RoundToInt(height / 0.17f));
            Boards(d, V(0f, height * 0.5f, 0f), V(width - f * 0.6f, height - f * 0.5f, depth - f * 0.6f), boards, wood, Side.Y, 0.008f);
            Color frame = Dark(wood, 0.78f);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(frame, 0.08f)).Post(V((i % 2 - 0.5f) * (width - f), 0f, (i / 2 - 0.5f) * (depth - f)), V(f, height, f));
            for (int i = 0; i < 4; i++)
            {
                float y = i < 2 ? f * 0.5f : height - f * 0.5f, z = (i % 2 - 0.5f) * (depth - f * 0.98f);
                m.Paint(d.Vary(frame, 0.08f)).Box(V(0f, y, z), V(width - f * 2f, f, f * 0.92f));
                m.Paint(d.Vary(frame, 0.08f)).Box(V((i % 2 - 0.5f) * (width - f * 0.98f), y, 0f), V(f * 0.92f, f, depth - f * 2f));
            }
            m.Pop();
        }

        /// <summary>A barrel standing on its foot.</summary>
        private static void Barrel(PropDesign d, Vector3 foot, float radius, float height, Color wood, Color hoops, bool open = false, Vector3 euler = default)
        {
            PropMesh m = d.Into.Push(foot, euler);
            const int staves = 12;
            // Staves of two shades, bulging in the middle.
            for (int i = 0; i < staves; i++)
            {
                float a = (i + 0.5f) * 360f / staves, b = a + 360f / staves - 1.2f;
                m.Paint(d.Vary(wood, 0.1f));
                float[] r = { radius * 0.84f, radius * 0.98f, radius * 0.98f, radius * 0.84f }, y = { 0f, height * 0.33f, height * 0.67f, height };
                for (int k = 0; k < 3; k++)
                    m.Quad(Round(a, r[k], y[k]), Round(b, r[k], y[k]), Round(b, r[k + 1], y[k + 1]), Round(a, r[k + 1], y[k + 1]), Round((a + b) * 0.5f, 1f));
            }
            float lid = open ? height * 0.9f : height - 0.03f;
            m.Paint(open ? Dark(wood, 0.35f) : Dark(wood, 0.86f)).Turn(V(0f, 0f, 0f), staves, radius * 0.83f, 0.012f, radius * 0.83f, lid);
            m.Paint(Dark(wood, 0.8f)).Hoop(V(0f, height - 0.035f, 0f), radius * 0.852f, 0.035f, 0.03f, staves);
            m.Paint(hoops, Metal);
            foreach (float at in new[] { 0.1f, 0.3f, 0.67f, 0.87f })
            {
                float bulge = radius * Mathf.Lerp(0.84f, 0.98f, Mathf.Clamp01(Mathf.Min(at, 1f - at) * 3f)) + 0.012f;
                m.Hoop(V(0f, height * at, 0f), bulge, height * 0.045f, 0.012f, staves);
            }
            m.Pop();
        }

        // ------------------------------------------------------------------ round and flat bits

        private static void Disc(PropMesh m, Vector3 at, float radius, int sides = 10, float squash = 1f)
        {
            var rim = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                Vector3 p = Round((i + 0.5f) * 360f / sides, radius);
                rim[i] = at + V(p.x, 0f, p.z * squash);
            }
            m.Polygon(rim, Vector3.up);
        }

        /// <summary>A flat blot on the floor: water, blood, soot. No two alike.</summary>
        private static void Blot(PropDesign d, Vector3 at, float radius, int corners = 12, float uneven = 0.3f)
        {
            var rim = new Vector3[corners];
            for (int i = 0; i < corners; i++)
                rim[i] = at + Round(i * 360f / corners, radius * d.Dice.Between(1f - uneven, 1f));
            d.Into.Polygon(rim, Vector3.up);
        }

        /// <summary>A ring, its hole along an axis given by <paramref name="euler"/> (default: lying flat).</summary>
        private static void Ring(PropMesh m, Vector3 center, float radius, float thick, Vector3 euler = default, int sides = 10)
        {
            m.Push(center, euler);
            m.Hoop(V(0f, -thick * 0.5f, 0f), radius + thick * 0.5f, thick, thick, sides);
            m.Pop();
        }

        /// <summary>A flat strip that runs through points on a wall (x, y at a depth z).</summary>
        private static void Strip(PropMesh m, Vector3 a, Vector3 b, float width, float thick)
        {
            Vector3 along = b - a;
            if (along.sqrMagnitude < 1e-6f)
                return;
            float turn = Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg;
            m.Box((a + b) * 0.5f, V(along.magnitude, width, thick), V(0f, 0f, turn));
        }

        private static readonly Vector2[] Diamond = { new Vector2(0f, 1f), new Vector2(0.72f, 0f), new Vector2(0f, -1f), new Vector2(-0.72f, 0f) };

        private static Vector2[] Scaled(Vector2[] outline, float x, float y, Vector2 at = default)
        {
            var o = new Vector2[outline.Length];
            for (int i = 0; i < o.Length; i++)
                o[i] = new Vector2(outline[i].x * x, outline[i].y * y) + at;
            return o;
        }

        private static Vector2[] Regular(int corners, float radius, float turn = 0f, Vector2 at = default)
        {
            var o = new Vector2[corners];
            for (int i = 0; i < corners; i++)
            {
                float a = (turn + i * 360f / corners) * Mathf.Deg2Rad;
                o[i] = at + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * radius;
            }
            return o;
        }

        private static void PlateAt(PropMesh m, Vector2[] outline, Vector3 at, float thick, Vector3 euler = default)
        {
            m.Push(at, euler);
            m.Plate(outline, thick);
            m.Pop();
        }

        /// <summary>A sign sewn on cloth, carved in stone or painted on a shield (facing +z, about <paramref name="size"/> metres tall).</summary>
        private static void Emblem(PropDesign d, Vector3 at, float size, int which, float thick = 0.008f)
        {
            PropMesh m = d.Into;
            float s = size * 0.5f;
            switch (((which % 9) + 9) % 9)
            {
                case 0:   // a cross
                    m.Box(at + V(0f, 0f, 0f), V(s * 0.3f, s * 2f, thick));
                    m.Box(at + V(-s * 0.42f, s * 0.3f, 0f), V(s * 0.54f, s * 0.3f, thick));
                    m.Box(at + V(s * 0.42f, s * 0.3f, 0f), V(s * 0.54f, s * 0.3f, thick));
                    break;
                case 1:   // a diamond in a frame
                    PlateAt(m, Scaled(Diamond, s * 0.62f, s * 0.62f), at, thick);
                    for (int i = 0; i < 4; i++)
                    {
                        Vector2 a = Scaled(Diamond, s, s)[i], b = Scaled(Diamond, s, s)[(i + 1) % 4];
                        Strip(m, at + (Vector3)a, at + (Vector3)b, s * 0.14f, thick);
                    }
                    break;
                case 2:   // a sun
                    PlateAt(m, Regular(10, s * 0.5f), at, thick);
                    for (int i = 0; i < 8; i++)
                        PlateAt(m, new[] { new Vector2(-s * 0.13f, s * 0.6f), new Vector2(0f, s), new Vector2(s * 0.13f, s * 0.6f) }, at, thick, V(0f, 0f, i * 45f));
                    break;
                case 3:   // chevrons
                    for (int i = 0; i < 3; i++)
                    {
                        Vector3 top = at + V(0f, s * (0.85f - i * 0.6f), 0f);
                        Strip(m, top, top + V(-s * 0.7f, -s * 0.5f, 0f), s * 0.24f, thick);
                        Strip(m, top, top + V(s * 0.7f, -s * 0.5f, 0f), s * 0.24f, thick);
                    }
                    break;
                case 4:   // a tower
                    m.Box(at + V(0f, -s * 0.2f, 0f), V(s * 0.9f, s * 1.5f, thick));
                    for (int i = 0; i < 3; i++)
                        m.Box(at + V((i - 1) * s * 0.42f, s * 0.72f, 0f), V(s * 0.26f, s * 0.36f, thick));
                    break;
                case 5:   // a crown
                    m.Box(at + V(0f, -s * 0.52f, 0f), V(s * 1.5f, s * 0.32f, thick));
                    for (int i = 0; i < 3; i++)
                    {
                        float x = (i - 1) * s * 0.52f, top = i == 1 ? 0.62f : 0.42f;
                        PlateAt(m, new[] { new Vector2(x * 1f - s * 0.23f, -s * 0.36f), new Vector2(x * 1.18f, s * top), new Vector2(x * 1f + s * 0.23f, -s * 0.36f) }, at, thick);
                        PlateAt(m, Regular(6, s * 0.13f), at + V(x * 1.18f, s * (top + 0.1f), 0f), thick);
                    }
                    break;
                case 6:   // a star with eight points
                    Star(m, at, s, thick, 8);
                    break;
                case 8:   // the full moon
                    PlateAt(m, Regular(14, s * 0.82f), at, thick);
                    m.Paint(Dark(d.Colors.Silver, 0.35f));
                    PlateAt(m, Regular(7, s * 0.2f), at + V(-s * 0.26f, s * 0.24f, thick * 0.6f), thick);
                    PlateAt(m, Regular(6, s * 0.13f), at + V(s * 0.34f, s * 0.1f, thick * 0.6f), thick);
                    PlateAt(m, Regular(6, s * 0.16f), at + V(s * 0.04f, -s * 0.38f, thick * 0.6f), thick);
                    break;
                default:   // an eye
                    PlateAt(m, new[] { new Vector2(-s, 0f), new Vector2(-s * 0.5f, s * 0.42f), new Vector2(0f, s * 0.55f), new Vector2(s * 0.5f, s * 0.42f), new Vector2(s, 0f), new Vector2(s * 0.5f, -s * 0.42f), new Vector2(0f, -s * 0.55f), new Vector2(-s * 0.5f, -s * 0.42f) }, at, thick);
                    m.Paint(d.Colors.Ink);
                    PlateAt(m, Regular(8, s * 0.3f), at + V(0f, 0f, thick * 0.6f), thick);
                    break;
            }
        }

        private static void Star(PropMesh m, Vector3 at, float radius, float thick, int points = 5)
        {
            for (int i = 0; i < points; i++)
            {
                float a = i * 360f / points;
                Vector2 tip = Regular(1, radius, a)[0], l = Regular(1, radius * 0.42f, a - 180f / points)[0], r = Regular(1, radius * 0.42f, a + 180f / points)[0];
                PlateAt(m, new[] { Vector2.zero, l, tip, r }, at, thick);
            }
        }

        // ------------------------------------------------------------------ light

        private static void SmallFlame(PropDesign d, Vector3 foot, float height = 0.07f)
        {
            d.Into.Shine(Mix(d.Light, new Color(1f, 0.93f, 0.7f), 0.45f), 4f);
            d.Into.Turn(foot, 4, 0f, 0f, height * 0.27f, height * 0.3f, 0f, height);
        }

        private static void Candle(PropDesign d, Vector3 foot, float height, float radius = 0.024f, bool lit = true)
        {
            d.Thing("candle", () =>
            {
                PropMesh m = d.Into;
                m.Paint(d.Vary(d.Colors.Wax, 0.07f), Glossy).Turn(foot, 6, radius * 1.35f, 0f, radius * 1.02f, Mathf.Min(0.03f, height * 0.2f), radius, height * 0.93f, radius * 0.55f, height);
                m.Paint(d.Colors.Soot).Post(foot + V(0f, height, 0f), V(0.005f, 0.016f, 0.005f));
                if (lit)
                    SmallFlame(d, foot + V(0f, height + 0.01f, 0f), 0.05f + radius * 1.1f);
            });
        }

        /// <summary>A fire of logs and flames; the flames are drawn into their own part so that they can dance.</summary>
        private static PropPart Fire(PropDesign d, Vector3 at, float size, int tongues = 3)
        {
            PropPart part = d.Part("Flame", at);
            d.Draw(part, () =>
            {
                d.Into.Flame(Vector3.zero, size, d.Light, 3.6f);
                for (int i = 1; i < tongues; i++)
                {
                    float a = i * 360f / (tongues - 1) + d.Dice.Between(0f, 90f);
                    d.Into.Flame(Round(a, size * 0.24f), size * d.Dice.Between(0.45f, 0.7f), d.Light, 3.2f);
                }
            });
            return part;
        }

        // ------------------------------------------------------------------ bones

        private static void Skull(PropDesign d, Vector3 at, Vector3 euler = default, float scale = 1f, Color? color = null, bool jaw = true)
        {
            d.Thing("skull", () =>
            {
                Color bone = color ?? d.Vary(d.Colors.Bone, 0.1f);
                PropMesh m = d.Into.Push(at, euler, scale);
                m.Paint(bone).Ball(V(0f, 0.112f, -0.018f), V(0.077f, 0.08f, 0.096f), 8, 4);
                m.Box(V(0f, 0.066f, 0.05f), V(0.1f, 0.07f, 0.062f), default, new Vector2(1.12f, 1.06f));
                m.Paint(Dark(bone, 0.86f));
                if (jaw)
                    m.Box(V(0f, 0.016f, 0.044f), V(0.082f, 0.028f, 0.066f), V(4f, 0f, 0f));
                m.Paint(d.Colors.Soot);
                m.Box(V(-0.027f, 0.084f, 0.082f), V(0.033f, 0.03f, 0.01f), V(0f, 0f, -8f));
                m.Box(V(0.027f, 0.084f, 0.082f), V(0.033f, 0.03f, 0.01f), V(0f, 0f, 8f));
                m.Box(V(0f, 0.056f, 0.082f), V(0.014f, 0.022f, 0.006f), default, new Vector2(0.3f, 1f));
                m.Pop();
            });
        }

        private static void LongBone(PropDesign d, Vector3 from, Vector3 to, float radius = 0.016f, Color? color = null)
        {
            Color bone = color ?? d.Vary(d.Colors.Bone, 0.1f);
            d.Into.Paint(bone).Rod(from, to, radius, radius * 0.9f, 5);
            d.Into.Ball(from, Vector3.one * radius * 1.7f, 5, 2);
            d.Into.Ball(to, Vector3.one * radius * 1.7f, 5, 2);
        }

        /// <summary>A rib cage with its spine: lying on its back, the head towards -z... turn it with <paramref name="euler"/>.</summary>
        private static void Ribs(PropDesign d, Vector3 at, Vector3 euler, float scale = 1f)
        {
            Color bone = d.Vary(d.Colors.Bone, 0.1f);
            PropMesh m = d.Into.Push(at, euler, scale);
            for (int i = 0; i < 7; i++)
                m.Paint(d.Vary(bone, 0.08f)).Box(V(0f, 0.02f, -0.24f + i * 0.075f), V(0.04f, 0.035f, 0.05f));
            m.Paint(bone);
            for (int i = 0; i < 5; i++)
            {
                float z = -0.22f + i * 0.062f, w = 0.13f - Mathf.Abs(i - 1.8f) * 0.012f;
                for (int side = -1; side <= 1; side += 2)
                    m.Path(new[] { V(side * 0.015f, 0.03f, z), V(side * w, 0.07f, z + 0.01f), V(side * w * 0.92f, 0.15f, z + 0.02f), V(side * 0.03f, 0.185f, z + 0.03f) }, 0.009f, 0.007f, 4);
            }
            m.Box(V(0f, 0.187f, -0.08f), V(0.04f, 0.012f, 0.2f));
            m.Pop();
        }

        /// <summary>Somebody who lies on the back for a long time: feet towards +z, about 1.7 m long.</summary>
        private static void Skeleton(PropDesign d, Vector3 at, float yaw = 0f, float scale = 1f, bool armsCrossed = true)
        {
            PropMesh m = d.Into.Push(at, V(0f, yaw, 0f), scale);
            d.Fixed(() => Skull(d, V(0f, 0.03f, -0.66f), V(-80f, 0f, d.Dice.Between(-20f, 20f)), 1.05f));
            Ribs(d, V(0f, 0f, -0.28f), Vector3.zero);
            Color bone = d.Vary(d.Colors.Bone, 0.1f);
            m.Paint(bone).Box(V(0f, 0.05f, 0.1f), V(0.22f, 0.06f, 0.1f), default, new Vector2(0.7f, 0.7f));
            for (int s = -1; s <= 1; s += 2)
            {
                LongBone(d, V(s * 0.09f, 0.04f, 0.14f), V(s * 0.11f, 0.05f, 0.52f), 0.017f, bone);
                LongBone(d, V(s * 0.11f, 0.04f, 0.56f), V(s * 0.1f, 0.03f, 0.92f), 0.013f, bone);
                m.Paint(bone).Box(V(s * 0.12f, 0.05f, 0.98f), V(0.05f, 0.09f, 0.1f), default, new Vector2(0.7f, 0.5f));
                LongBone(d, V(s * 0.17f, 0.07f, -0.48f), V(s * 0.24f, 0.05f, -0.2f), 0.013f, bone);
                if (armsCrossed)
                    LongBone(d, V(s * 0.23f, 0.08f, -0.18f), V(-s * 0.05f, 0.22f, -0.3f), 0.011f, bone);
                else
                    LongBone(d, V(s * 0.24f, 0.04f, -0.18f), V(s * 0.27f, 0.03f, 0.1f), 0.011f, bone);
            }
            m.Pop();
        }

        /// <summary>Somebody who sat down against a wall (behind, at -z) and stayed there.</summary>
        private static void SittingSkeleton(PropDesign d, Vector3 at, float yaw = 0f, float scale = 1f)
        {
            PropMesh m = d.Into.Push(at, V(0f, yaw, 0f), scale);
            Color bone = d.Vary(d.Colors.Bone, 0.1f);
            m.Paint(bone).Box(V(0f, 0.06f, 0f), V(0.24f, 0.1f, 0.12f), default, new Vector2(0.8f, 0.7f));
            Ribs(d, V(0f, 0.38f, -0.05f), V(-100f, 0f, 180f));
            d.Fixed(() => Skull(d, V(0.02f, 0.62f, 0.0f), V(24f, 14f, 8f), 1.05f));
            for (int s = -1; s <= 1; s += 2)
            {
                bool up = s > 0;
                Vector3 hip = V(s * 0.09f, 0.07f, 0.05f), knee = up ? V(s * 0.17f, 0.36f, 0.28f) : V(s * 0.19f, 0.05f, 0.46f), foot = up ? V(s * 0.19f, 0.03f, 0.42f) : V(s * 0.25f, 0.03f, 0.84f);
                LongBone(d, hip, knee, 0.017f, bone);
                LongBone(d, knee, foot, 0.013f, bone);
                m.Paint(bone).Box(foot + V(0f, 0.02f, 0.05f), V(0.05f, 0.04f, 0.12f));
                Vector3 shoulder = V(s * 0.17f, 0.56f, -0.05f), elbow = V(s * 0.25f, 0.3f, 0.02f), hand = up ? V(s * 0.2f, 0.3f, 0.24f) : V(s * 0.3f, 0.03f, 0.18f);
                LongBone(d, shoulder, elbow, 0.013f, bone);
                LongBone(d, elbow, hand, 0.011f, bone);
                m.Paint(bone).Box(hand, V(0.05f, 0.02f, 0.07f));
            }
            m.Pop();
        }

        // ------------------------------------------------------------------ vessels

        private static void Bottle(PropDesign d, Vector3 foot, float height, Color glass, bool corked = true, Vector3 euler = default, string what = null)
        {
            d.Thing(what ?? (corked ? "bottle" : "open_bottle"), () =>
            {
                float r = height * 0.17f;
                PropMesh m = d.Into.Push(foot, euler);
                m.Paint(glass, Glossy).Turn(Vector3.zero, 7, r * 0.92f, 0f, r, height * 0.05f, r, height * 0.56f, r * 0.36f, height * 0.74f, r * 0.36f, height * 0.94f, r * 0.46f, height * 0.95f, r * 0.46f, height);
                if (corked)
                    m.Paint(d.Colors.Straw).Turn(V(0f, height, 0f), 5, r * 0.3f, 0f, r * 0.34f, height * 0.06f);
                m.Pop();
            });
        }

        /// <summary>A round flask with something in it that glows (alchemists).</summary>
        private static void Flask(PropDesign d, Vector3 foot, float height, Color liquid, float glow = 1.6f, string what = "flask")
        {
            d.Thing(what, () =>
            {
                float r = height * 0.32f;
                PropMesh m = d.Into;
                m.Shine(liquid, glow).Ball(foot + V(0f, r * 0.94f, 0f), V(r, r, r), 8, 4, -0.94f, 0.3f);
                m.Paint(d.Colors.Glass, Glossy).Turn(foot, 8, r * 0.96f, r * 1.24f, r * 0.72f, r * 1.62f, r * 0.26f, r * 2f, r * 0.24f, height * 0.94f, r * 0.4f, height);
            });
        }

        private static void Jar(PropDesign d, Vector3 foot, float height, Color clay, int lid = 0, PaintFinish finish = PaintFinish.Glossy)
        {
            d.Thing(finish == Metal ? "metal_jar" : lid == 2 ? "open_jar" : "jar", () =>
            {
                float r = height * 0.36f;
                PropMesh m = d.Into;
                m.Paint(clay, finish).Turn(foot, 8, r * 0.76f, 0f, r, height * 0.3f, r * 0.96f, height * 0.66f, r * 0.66f, height * 0.84f, r * 0.72f, height * 0.9f);
                if (lid == 0)
                    m.Paint(Dark(clay, 0.75f), finish).Turn(foot + V(0f, height * 0.9f, 0f), 8, r * 0.78f, 0f, r * 0.7f, height * 0.05f, r * 0.2f, height * 0.08f, r * 0.2f, height * 0.12f);
                else if (lid == 1)
                {   // a cloth tied over it
                    m.Paint(d.Colors.Linen).Turn(foot + V(0f, height * 0.84f, 0f), 8, r * 0.98f, 0f, r * 0.76f, height * 0.05f, r * 0.7f, height * 0.12f, 0f, height * 0.15f);
                    m.Paint(d.Colors.Rope).Hoop(foot + V(0f, height * 0.87f, 0f), r * 0.84f, height * 0.025f, r * 0.1f, 8);
                }
                else
                    m.Paint(d.Colors.Soot).Turn(foot + V(0f, height * 0.9f, 0f), 8, r * 0.6f, 0f, r * 0.6f, 0.002f);
            });
        }

        /// <summary>A big two-handled jar for oil or wine.</summary>
        private static void Amphora(PropDesign d, Vector3 foot, float height, Color clay, Vector3 euler = default, bool broken = false)
        {
            float r = height * 0.24f;
            PropMesh m = d.Into.Push(foot, euler);
            m.Paint(clay);
            if (broken)
            {
                m.Turn(Vector3.zero, 9, r * 0.3f, 0f, r * 0.8f, height * 0.25f, r, height * 0.5f);
                m.Paint(d.Colors.Soot).Turn(V(0f, height * 0.4f, 0f), 9, r * 0.85f, 0f, r * 0.85f, 0.002f);
            }
            else
            {
                m.Turn(Vector3.zero, 9, r * 0.3f, 0f, r * 0.8f, height * 0.25f, r, height * 0.5f, r * 0.82f, height * 0.7f, r * 0.34f, height * 0.82f, r * 0.32f, height * 0.93f, r * 0.5f, height * 0.96f, r * 0.5f, height);
                m.Paint(Dark(clay, 0.6f)).Turn(V(0f, height * 0.46f, 0f), 9, r * 1.005f, 0f, r * 1.005f, height * 0.05f);
                m.Paint(clay);
                for (int s = -1; s <= 1; s += 2)
                    m.Path(new[] { V(s * r * 0.36f, height * 0.92f, 0f), V(s * r * 0.86f, height * 0.88f, 0f), V(s * r * 0.8f, height * 0.7f, 0f) }, r * 0.09f, null, 4);
            }
            m.Pop();
        }

        /// <summary>A cup, bowl or tub: open, with something in it up to <paramref name="full"/> (0-1).</summary>
        private static void Cup(PropMesh m, Vector3 foot, float radius, float height, Color outside, PaintFinish finish, Color inside, float full = 0.7f, float footRadius = 0.8f, int sides = 8)
        {
            m.Paint(outside, finish);
            m.Turn(foot, sides, radius * footRadius, 0f, radius, height, radius * 0.86f, height, radius * Mathf.Lerp(footRadius * 0.86f, 0.86f, full), height * Mathf.Max(0.08f, full) + 0.001f);
            m.Paint(inside, PaintFinish.Glossy);
            Disc(m, foot + V(0f, height * Mathf.Max(0.08f, full) + 0.004f, 0f), radius * Mathf.Lerp(footRadius * 0.86f, 0.86f, full) * 0.99f, sides);
        }

        private static void Mug(PropDesign d, Vector3 foot, Color color, float yaw = 0f, float full = 0.8f, Color? drink = null)
        {
            d.Thing(full > 0f ? "full_mug" : "mug", () =>
            {
                Cup(d.Into, foot, 0.045f, 0.11f, color, Matte, drink ?? d.Pick(d.Colors.Wine, new Color(0.72f, 0.45f, 0.14f)), full, 0.94f, 6);
                d.Into.Push(foot, V(0f, yaw, 0f));
                d.Into.Paint(Dark(color)).Path(new[] { V(0.042f, 0.09f, 0f), V(0.082f, 0.08f, 0f), V(0.08f, 0.035f, 0f), V(0.042f, 0.025f, 0f) }, 0.007f, null, 4);
                d.Into.Pop();
            });
        }

        private static void Goblet(PropDesign d, Vector3 foot, Color metal, float height = 0.15f, bool full = true)
        {
            d.Thing(Precious(d, metal, true) + "_goblet", () =>
            {
                float r = height * 0.28f;
                d.Into.Paint(metal, Metal).Turn(foot, 7, r * 0.9f, 0f, r * 0.18f, height * 0.1f, r * 0.18f, height * 0.42f, r * 0.8f, height * 0.56f, r, height, r * 0.82f, height, r * 0.8f, height * 0.86f);
                d.Into.Paint(full ? d.Colors.Wine : Dark(metal, 0.5f), Glossy);
                Disc(d.Into, foot + V(0f, height * 0.87f, 0f), r * 0.8f, 7);
            });
        }

        private static void Dish(PropDesign d, Vector3 foot, float radius, Color color, PaintFinish finish = PaintFinish.Matte) =>
            d.Thing(PlateOf(d, color, finish), () =>
            {
                Disc(d.Into.Paint(Dark(color, 0.84f), finish), foot + V(0f, radius * 0.076f, 0f), radius * 0.64f, 8);
                d.Into.Paint(color, finish).Turn(foot, 8, radius * 0.62f, 0f, radius, radius * 0.17f, radius * 0.6f, radius * 0.07f);
            });

        private static float Unlike(Color a, Color b) => (a.r - b.r) * (a.r - b.r) + (a.g - b.g) * (a.g - b.g) + (a.b - b.b) * (a.b - b.b);

        /// <summary>Which of the worthy metals a colour is: "gold", "silver" or "brass" (or, for plates, "copper").</summary>
        private static string Precious(PropDesign d, Color c, bool brass)
        {
            float gold = Unlike(c, d.Colors.Gold), silver = Unlike(c, d.Colors.Silver), other = Unlike(c, brass ? d.Colors.Brass : d.Colors.Copper);
            return gold < silver && gold < other ? "gold" : silver < other ? "silver" : brass ? "brass" : "copper";
        }

        private static string PlateOf(PropDesign d, Color c, PaintFinish finish) =>
            finish == Metal ? Precious(d, c, false) + "_plate" : Mathf.Min(Unlike(c, d.Colors.PaleWood), Unlike(c, d.Colors.Wood)) < Mathf.Min(Unlike(c, d.Colors.Clay), Mathf.Min(Unlike(c, d.Colors.Glaze), Unlike(c, d.Colors.Linen))) ? "wooden_plate" : "clay_plate";

        private static void Bucket(PropDesign d, Vector3 foot, float radius, float height, Color wood, Color? inside = null, float full = 0.7f, Vector3 euler = default)
        {
            d.Thing("bucket", () =>
            {
                PropMesh m = d.Into.Push(foot, euler);
                Cup(m, Vector3.zero, radius, height, wood, Matte, inside ?? Dark(wood, 0.35f), inside.HasValue ? full : 0.12f, 0.8f, 9);
                m.Paint(d.Colors.Iron, Metal);
                m.Hoop(V(0f, height * 0.18f, 0f), radius * 0.875f, height * 0.08f, 0.01f, 9).Hoop(V(0f, height * 0.72f, 0f), radius * 0.975f, height * 0.08f, 0.01f, 9);
                m.Path(new[] { V(-radius, height * 0.93f, 0f), V(-radius * 0.86f, height * 1.3f, 0f), V(0f, height * 1.5f, 0f), V(radius * 0.86f, height * 1.3f, 0f), V(radius, height * 0.93f, 0f) }, 0.007f, null, 4);
                m.Pop();
            });
        }

        private static void Basket(PropDesign d, Vector3 foot, float radius, float height, bool handle = false)
        {
            d.Thing("basket", () =>
            {
                PropMesh m = d.Into;
                Color straw = d.Vary(d.Colors.Straw);
                m.Paint(Dark(straw, 0.4f)).Turn(foot, 10, radius * 0.7f, 0.004f, radius * 0.86f, height * 0.5f);
                for (int i = 0; i < 4; i++)
                    m.Paint(i % 2 == 0 ? straw : Dark(straw, 0.82f)).Hoop(foot + V(0f, i * height * 0.25f, 0f), radius * (0.82f + i * 0.055f), height * 0.255f, radius * 0.1f, 10);
                m.Paint(Dark(straw, 0.75f)).Hoop(foot + V(0f, height * 0.97f, 0f), radius * 1.05f, height * 0.09f, radius * 0.17f, 10);
                if (handle)
                    m.Path(new[] { foot + V(-radius, height, 0f), foot + V(-radius * 0.7f, height * 1.7f, 0f), foot + V(0f, height * 2f, 0f), foot + V(radius * 0.7f, height * 1.7f, 0f), foot + V(radius, height, 0f) }, radius * 0.06f, null, 4);
            });
        }

        private static void Sack(PropDesign d, Vector3 foot, float width, float height, Color cloth, float yaw = 0f, bool open = false)
        {
            PropMesh m = d.Into.Push(foot, V(0f, yaw, 0f));
            float r = width * 0.5f;
            m.Paint(cloth).Turn(Vector3.zero, 8, r * 0.78f, 0f, r, height * 0.2f, r * 0.98f, height * 0.5f, r * 0.68f, height * 0.76f, r * 0.27f, height * 0.88f);
            if (open)
                m.Turn(V(0f, height * 0.74f, 0f), 8, r * 0.7f, 0f, r * 0.86f, height * 0.1f, r * 0.7f, height * 0.1f, r * 0.66f, height * 0.05f);
            else
            {
                m.Turn(V(0f, height * 0.86f, 0f), 7, r * 0.25f, 0f, r * 0.42f, height * 0.14f, r * 0.1f, height * 0.11f);
                m.Paint(d.Colors.Rope).Hoop(V(0f, height * 0.85f, 0f), r * 0.32f, height * 0.05f, r * 0.12f, 7);
            }
            m.Pop();
        }

        // ------------------------------------------------------------------ paper

        private static void Sheet(PropDesign d, Vector3 at, float yaw, float width = 0.2f, float height = 0.28f, bool written = true)
        {
            d.Thing("paper", () =>
            {
                PropMesh m = d.Into.Push(at, V(0f, yaw, 0f));
                float w = width * 0.5f, h = height * 0.5f, lift = d.Dice.Between(0.002f, 0.02f);
                m.Paint(d.Vary(d.Colors.Paper, 0.07f));
                m.Sheet(V(-w, 0.003f, -h), V(w, 0.003f, -h), V(w, 0.003f + lift, h), V(-w, 0.003f, h));
                if (written)
                {
                    m.Paint(d.Colors.Ink);
                    for (int i = 0; i < 5; i++)
                        m.Quad(V(-w * 0.72f, 0.0065f + lift * 0.3f, h * (0.62f - i * 0.3f)), V(w * d.Dice.Between(0.1f, 0.72f), 0.0065f + lift * 0.75f, h * (0.62f - i * 0.3f)), V(w * 0.5f, 0.0065f + lift * 0.7f, h * (0.56f - i * 0.3f)), V(-w * 0.72f, 0.0065f + lift * 0.3f, h * (0.56f - i * 0.3f)), Vector3.up);
                }
                m.Pop();
            });
        }

        /// <summary>A rolled map or letter lying on something.</summary>
        private static void Roll(PropDesign d, Vector3 at, float yaw, float length = 0.3f, float radius = 0.022f)
        {
            d.Thing("scroll", () =>
            {
                PropMesh m = d.Into.Push(at + V(0f, radius, 0f), V(0f, yaw, 0f));
                m.Paint(d.Vary(d.Colors.Paper, 0.08f)).Rod(V(-length * 0.5f, 0f, 0f), V(length * 0.5f, 0f, 0f), radius, null, 7);
                m.Paint(d.Pick(d.Colors.Cloth, d.Colors.OtherCloth)).Rod(V(-0.012f, 0f, 0f), V(0.012f, 0f, 0f), radius * 1.12f, null, 7);
                m.Pop();
            });
        }

        private static void InkAndQuill(PropDesign d, Vector3 at, float yaw = 0f)
        {
            d.Thing("quill", () =>
            {
                PropMesh m = d.Into.Push(at, V(0f, yaw, 0f));
                m.Paint(d.Colors.Ink, Glossy).Turn(Vector3.zero, 6, 0.032f, 0f, 0.034f, 0.03f, 0.016f, 0.045f, 0.018f, 0.055f);
                m.Paint(d.Colors.Bone).Rod(V(0f, 0.03f, 0f), V(0.05f, 0.2f, 0.01f), 0.003f, 0.002f, 4);
                m.Paint(d.Pick(d.Colors.Linen, d.Colors.PaleStone, d.Colors.OtherCloth)).Leaf(V(0.018f, 0.09f, 0.004f), V(0.066f, 0.27f, 0.014f), 0.035f, 0f, 4);
                m.Pop();
            });
        }

        // ------------------------------------------------------------------ chains and ropes

        private static void Chain(PropMesh m, Vector3 from, Vector3 to, float size = 0.05f)
        {
            Vector3 along = to - from;
            float length = along.magnitude;
            if (length < 0.01f)
                return;
            int links = Mathf.Clamp(Mathf.RoundToInt(length / (size * 1.5f)), 1, 60);
            Vector3 turn = PropMesh.Along(along / length).eulerAngles;
            for (int i = 0; i < links; i++)
            {
                m.Push(from + along * ((i + 0.5f) / links), turn);
                m.Box(Vector3.zero, i % 2 == 0 ? V(size * 0.8f, length / links * 1.24f, size * 0.24f) : V(size * 0.24f, length / links * 1.24f, size * 0.8f));
                m.Pop();
            }
        }

        private static void HangingChain(PropMesh m, Vector3 from, Vector3 to, float sag, float size = 0.05f, int pieces = 5)
        {
            Vector3 was = from;
            for (int i = 1; i <= pieces; i++)
            {
                float t = i / (float)pieces;
                Vector3 p = Vector3.Lerp(from, to, t) + V(0f, -sag * 4f * t * (1f - t), 0f);
                Chain(m, was, p, size);
                was = p;
            }
        }

        private static void RopeCoil(PropDesign d, Vector3 at, float radius = 0.17f, int turns = 4)
        {
            d.Thing("rope", () =>
            {
                PropMesh m = d.Into;
                for (int i = 0; i < turns; i++)
                {
                    m.Paint(d.Vary(d.Colors.Rope, 0.1f));
                    Ring(m, at + V(d.Dice.Between(-0.012f, 0.012f), 0.02f + i * 0.032f, d.Dice.Between(-0.012f, 0.012f)), radius - (i % 2) * 0.012f, 0.036f, default, 10);
                }
                m.Path(new[] { at + V(radius, turns * 0.032f, 0f), at + V(radius * 1.3f, 0.04f, radius * 0.4f), at + V(radius * 1.5f, 0.016f, radius) }, 0.016f, null, 5);
            });
        }

        // ------------------------------------------------------------------ arms

        /// <summary>A sword, its guard at the place given, the blade up (+y).</summary>
        private static void Sword(PropDesign d, Vector3 guard, Vector3 euler, float length = 0.8f, Color? blade = null, Color? hilt = null)
        {
            d.Thing("sword", () =>
            {
                PropMesh m = d.Into.Push(guard, euler);
                m.Paint(blade ?? d.Colors.Steel, Metal).Post(Vector3.zero, V(0.055f, length * 0.88f, 0.014f), default, new Vector2(0.7f, 0.8f));
                m.Post(V(0f, length * 0.88f, 0f), V(0.0385f, length * 0.12f, 0.0112f), default, new Vector2(0.05f, 0.3f));
                m.Paint(hilt ?? d.Colors.Brass, Metal).Box(V(0f, -0.01f, 0f), V(0.2f, 0.026f, 0.034f)).Ball(V(0f, -0.17f, 0f), Vector3.one * 0.026f, 6, 3);
                m.Paint(d.Colors.Leather).Rod(V(0f, -0.15f, 0f), V(0f, -0.02f, 0f), 0.015f, 0.017f, 6);
                m.Pop();
            });
        }

        private static void Axe(PropDesign d, Vector3 foot, Vector3 euler, float length = 0.8f, bool twoEdged = false)
        {
            d.Thing("axe", () =>
            {
                PropMesh m = d.Into.Push(foot, euler);
                m.Paint(d.Vary(d.Colors.Wood)).Rod(Vector3.zero, V(0f, length, 0f), 0.019f, 0.016f, 6);
                m.Paint(d.Colors.Steel, Metal);
                for (int s = twoEdged ? -1 : 1; s <= 1; s += 2)
                    PlateAt(m, new[] { new Vector2(s * 0.012f, length * 0.79f), new Vector2(s * 0.012f, length * 0.92f), new Vector2(s * 0.19f, length * 1.0f), new Vector2(s * 0.225f, length * 0.86f), new Vector2(s * 0.19f, length * 0.71f) }, Vector3.zero, 0.018f);
                if (!twoEdged)
                    m.Box(V(-0.035f, length * 0.86f, 0f), V(0.06f, 0.06f, 0.03f));
                m.Pop();
            });
        }

        /// <summary>A spear, halberd or trident (0, 1, 2) standing on its foot.</summary>
        private static void PoleArm(PropDesign d, Vector3 foot, Vector3 euler, float length = 1.9f, int head = 0)
        {
            d.Thing("spear", () =>
            {
                PropMesh m = d.Into.Push(foot, euler);
                float shaft = length - 0.3f;
                m.Paint(d.Vary(d.Colors.DarkWood)).Rod(Vector3.zero, V(0f, shaft + 0.04f, 0f), 0.018f, null, 6);
                m.Paint(d.Colors.Steel, Metal);
                m.Turn(V(0f, shaft - 0.06f, 0f), 6, 0.026f, 0f, 0.024f, 0.12f);
                if (head == 2)
                {
                    m.Box(V(0f, shaft + 0.07f, 0f), V(0.24f, 0.025f, 0.022f));
                    for (int i = -1; i <= 1; i++)
                        m.Post(V(i * 0.108f, shaft + 0.07f, 0f), V(0.026f, i == 0 ? 0.25f : 0.2f, 0.018f), default, new Vector2(0.15f, 0.5f));
                }
                else
                {
                    PlateAt(m, new[] { new Vector2(-0.018f, shaft + 0.04f), new Vector2(-0.048f, shaft + 0.12f), new Vector2(0f, length), new Vector2(0.048f, shaft + 0.12f), new Vector2(0.018f, shaft + 0.04f) }, Vector3.zero, 0.014f);
                    if (head == 1)
                    {
                        PlateAt(m, new[] { new Vector2(0.015f, shaft - 0.03f), new Vector2(0.015f, shaft + 0.07f), new Vector2(0.18f, shaft + 0.13f), new Vector2(0.21f, shaft + 0.01f), new Vector2(0.17f, shaft - 0.11f) }, Vector3.zero, 0.014f);
                        PlateAt(m, new[] { new Vector2(-0.015f, shaft - 0.01f), new Vector2(-0.015f, shaft + 0.05f), new Vector2(-0.15f, shaft + 0.0f) }, Vector3.zero, 0.014f);
                    }
                }
                m.Pop();
            });
        }

        private static void Mace(PropDesign d, Vector3 foot, Vector3 euler, float length = 0.6f)
        {
            d.Thing("mace", () =>
            {
                PropMesh m = d.Into.Push(foot, euler);
                m.Paint(d.Colors.DarkWood).Rod(Vector3.zero, V(0f, length, 0f), 0.017f, null, 6);
                m.Paint(d.Colors.Iron, Metal).Ball(V(0f, length + 0.03f, 0f), Vector3.one * 0.07f, 8, 4);
                for (int i = 0; i < 6; i++)
                    m.Rod(V(0f, length + 0.03f, 0f) + Round(i * 60f, 0.05f), V(0f, length + 0.03f, 0f) + Round(i * 60f, 0.11f), 0.014f, 0.001f, 4);
                m.Rod(V(0f, length + 0.08f, 0f), V(0f, length + 0.15f, 0f), 0.014f, 0.001f, 4);
                m.Pop();
            });
        }

        /// <summary>A hammer with a square head, its handle up from the foot.</summary>
        private static void Hammer(PropDesign d, Vector3 foot, Vector3 euler, float length = 0.4f, float head = 0.13f)
        {
            d.Thing("hammer", () =>
            {
                PropMesh m = d.Into.Push(foot, euler);
                m.Paint(d.Vary(d.Colors.Wood)).Rod(Vector3.zero, V(0f, length, 0f), 0.013f, 0.011f, 5);
                m.Paint(d.Colors.Iron, Metal).Block(V(0f, length - head * 0.2f, 0f), V(head, head * 0.42f, head * 0.42f), head * 0.05f);
                m.Pop();
            });
        }

        /// <summary>A shield facing +z around its middle: a kite (0), round (1) or tower shield (2).</summary>
        private static void Shield(PropDesign d, Vector3 at, Vector3 euler, float size = 0.8f, int shape = 0, Color? field = null, int emblem = -1)
        {
            d.Thing("shield", () =>
            {
                PropMesh m = d.Into.Push(at, euler);
                Color cloth = field ?? d.Pick(d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.DarkCloth), rim = d.Pick(d.Colors.Iron, d.Colors.Brass);
                float s = size * 0.5f;
                if (shape == 1)
                {
                    m.Push(Vector3.zero, V(90f, 0f, 0f));
                    m.Paint(rim, Metal).Hoop(V(0f, -0.02f, 0f), s, 0.04f, s * 0.12f, 14);
                    m.Paint(cloth).Turn(V(0f, -0.012f, 0f), 14, s * 0.94f, 0f, s * 0.9f, 0.024f, s * 0.4f, 0.05f);
                    m.Paint(rim, Metal).Ball(V(0f, 0.035f, 0f), V(s * 0.26f, s * 0.2f, s * 0.26f), 8, 4, 0f);
                    m.Pop();
                    m.Paint(d.Colors.Trim);
                    for (int i = 0; i < 4; i++)
                        m.Box(Quaternion.Euler(0f, 0f, i * 90f) * V(s * 0.64f, 0f, 0.028f), V(s * 0.4f, s * 0.1f, 0.012f), V(0f, 0f, i * 90f));
                }
                else
                {
                    Vector2[] outline = shape == 2
                        ? new[] { new Vector2(-0.6f, 1f), new Vector2(0.6f, 1f), new Vector2(0.62f, -0.82f), new Vector2(0f, -1f), new Vector2(-0.62f, -0.82f) }
                        : new[] { new Vector2(-0.74f, 0.92f), new Vector2(0f, 1f), new Vector2(0.74f, 0.92f), new Vector2(0.72f, 0.2f), new Vector2(0.46f, -0.5f), new Vector2(0f, -1f), new Vector2(-0.46f, -0.5f), new Vector2(-0.72f, 0.2f) };
                    m.Paint(rim, Metal);
                    PlateAt(m, Scaled(outline, s, s), Vector3.zero, 0.024f);
                    m.Paint(cloth);
                    PlateAt(m, Scaled(outline, s * 0.87f, s * 0.89f), V(0f, 0f, 0.014f), 0.016f);
                    m.Paint(d.Colors.Trim, Metal);
                    Emblem(d, V(0f, s * 0.12f, 0.026f), size * 0.42f, emblem >= 0 ? emblem : d.Dice.Between(0, 6), 0.01f);
                }
                m.Pop();
            });
        }

        /// <summary>A helmet standing on its rim, facing +z: closed (0), open with a nose guard (1), horned (2).</summary>
        private static void Helmet(PropDesign d, Vector3 at, Vector3 euler, float scale = 1f, int shape = 0, Color? metal = null)
        {
            d.Thing("helmet", () =>
            {
                Color steel = metal ?? d.Colors.Steel;
                PropMesh m = d.Into.Push(at, euler, scale);
                m.Paint(steel, Metal).Turn(Vector3.zero, 8, 0.115f, 0f, 0.12f, 0.12f, 0.108f, 0.2f, 0.06f, 0.265f, 0f, 0.285f);
                if (shape == 0)
                {
                    m.Box(V(0f, 0.09f, 0.075f), V(0.16f, 0.17f, 0.1f), default, new Vector2(0.95f, 0.8f));
                    m.Paint(d.Colors.Soot).Box(V(0f, 0.142f, 0.124f), V(0.13f, 0.016f, 0.006f));
                    for (int i = -2; i <= 2; i++)
                        m.Box(V(i * 0.026f, 0.06f, 0.128f), V(0.009f, 0.05f, 0.006f));
                    m.Paint(d.Colors.Brass, Metal).Box(V(0f, 0.27f, -0.01f), V(0.014f, 0.05f, 0.2f));
                }
                else
                {
                    m.Paint(d.Colors.Soot).Box(V(0f, 0.075f, 0.095f), V(0.13f, 0.12f, 0.05f));
                    m.Paint(d.Colors.Brass, Metal).Hoop(V(0f, 0.13f, 0f), 0.126f, 0.03f, 0.012f, 8).Box(V(0f, 0.09f, 0.126f), V(0.022f, 0.1f, 0.014f));
                    if (shape == 2)
                        for (int s = -1; s <= 1; s += 2)
                            m.Paint(d.Colors.Bone).Path(new[] { V(s * 0.11f, 0.17f, 0f), V(s * 0.19f, 0.2f, 0f), V(s * 0.23f, 0.29f, 0.01f), V(s * 0.21f, 0.37f, 0.03f) }, 0.03f, 0.004f, 6);
                }
                m.Pop();
            });
        }

        /// <summary>Arrows standing in something, their feathers up.</summary>
        private static void Arrows(PropDesign d, Vector3 foot, int count, float spread, float length = 0.7f)
        {
            d.Thing("arrows", () =>
            {
                for (int i = 0; i < count; i++)
                {
                    Vector3 lean = Round(d.Dice.Between(0f, 360f), d.Dice.Between(0f, spread)), top = foot + lean * 1.8f + V(0f, length, 0f);
                    d.Into.Paint(d.Colors.PaleWood).Rod(foot + lean * 0.5f, top, 0.006f, null, 4);
                    d.Into.Paint(d.Pick(d.Colors.Cloth, d.Colors.Linen, d.Colors.OtherCloth)).Post(top - V(0f, 0.11f, 0f), V(0.045f, 0.1f, 0.003f), V(0f, d.Dice.Between(0f, 180f), 0f));
                }
            }, count);
        }

        // ------------------------------------------------------------------ riches

        private static void Coins(PropDesign d, Vector3 at, float spread, int count, Color? metal = null, float lift = 0f)
        {
            d.Thing(CoinsOf(d, metal), () =>
            {
                for (int i = 0; i < count; i++)
                {
                    Vector3 p = at + Round(d.Dice.Between(0f, 360f), spread * Mathf.Sqrt(d.Dice.Value()), lift);
                    d.Into.Paint(d.Vary(metal ?? d.Colors.Gold, 0.12f), Metal).Push(p, V(d.Dice.Between(-14f, 14f), 0f, d.Dice.Between(-14f, 14f)));
                    d.Into.Turn(Vector3.zero, 6, 0.022f, 0f, 0.022f, 0.007f).Pop();
                }
            }, count);
        }

        private static string CoinsOf(PropDesign d, Color? metal) => !metal.HasValue ? "gold_coins" : Precious(d, metal.Value, false) + "_coins";

        private static void CoinStack(PropDesign d, Vector3 at, int count, Color? metal = null)
        {
            d.Thing(CoinsOf(d, metal), () =>
            {
                for (int i = 0; i < count; i++)
                    d.Into.Paint(d.Vary(metal ?? d.Colors.Gold, 0.12f), Metal).Turn(at + V(d.Dice.Between(-0.003f, 0.003f), i * 0.0075f, d.Dice.Between(-0.003f, 0.003f)), 7, 0.021f, 0f, 0.021f, 0.0065f);
            }, count);
        }

        private static readonly Color[] Jewels = { new Color(0.8f, 0.05f, 0.1f), new Color(0.08f, 0.28f, 0.85f), new Color(0.05f, 0.6f, 0.25f), new Color(0.6f, 0.2f, 0.8f), new Color(0.9f, 0.9f, 1f) };
        private static readonly string[] JewelNames = { "ruby", "sapphire", "emerald", "amethyst", "diamond" };

        /// <summary>A cut stone that can be taken: one of the <see cref="Jewels"/>, counted round.</summary>
        private static void Jewel(PropDesign d, Vector3 at, float size, int which, Vector3 euler = default)
        {
            which %= Jewels.Length;
            d.Thing(JewelNames[which], () => Gem(d.Into, at, size, Jewels[which], euler));
        }

        private static void Gem(PropMesh m, Vector3 at, float size, Color color, Vector3 euler = default)
        {
            m.Paint(color, PaintFinish.Glossy).Push(at, euler);
            m.Turn(V(0f, -size * 0.5f, 0f), 6, 0f, 0f, size * 0.5f, size * 0.6f, size * 0.3f, size * 0.9f).Pop();
        }

        // ------------------------------------------------------------------ growing things

        /// <summary>Something that grows and can be gathered (it comes back in time).</summary>
        private static void Plant(PropDesign d, string id, System.Action draw, int count = 1) => d.Thing(id, draw, count, true);

        /// <summary>What a wild flower of a colour is called, see <see cref="GoodsDefaults"/>.</summary>
        private static string FlowerOf(Color c)
        {
            float high = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), low = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            if (high - low < 0.24f)
                return "white_flower";
            return c.b >= high - 0.01f ? "blue_flower" : c.g > (c.r + c.b) * 0.5f ? "yellow_flower" : "red_flower";
        }

        private static void Tuft(PropDesign d, Vector3 foot, int blades, float height, float spread, Color color, float width = 0.018f)
        {
            for (int i = 0; i < blades; i++)
            {
                Vector3 lean = Round(i * 360f / blades + d.Dice.Between(-25f, 25f), spread * d.Dice.Between(0.45f, 1f));
                d.Into.Paint(d.Vary(color, 0.16f)).Leaf(foot + lean * 0.16f, foot + lean + V(0f, height * d.Dice.Between(0.6f, 1f), 0f), width, height * 0.12f, 2);
            }
        }

        private static void Fern(PropDesign d, Vector3 foot, int leaves, float length, Color color)
        {
            for (int i = 0; i < leaves; i++)
            {
                float a = i * 360f / leaves + d.Dice.Between(-18f, 18f), l = length * d.Dice.Between(0.75f, 1f);
                Vector3 mid = foot + Round(a, l * 0.42f, l * 0.52f), tip = foot + Round(a, l * 0.92f, l * 0.3f);
                Color c = d.Vary(color, 0.15f);
                d.Into.Paint(Dark(c, 0.75f)).Path(new[] { foot, mid, tip }, 0.008f, 0.003f, 3);
                d.Into.Paint(c);
                Vector3 side = Round(a + 90f, 1f);
                for (int k = 1; k <= 6; k++)
                {
                    float t = k / 7f;
                    Vector3 p = t < 0.5f ? Vector3.Lerp(foot, mid, t * 2f) : Vector3.Lerp(mid, tip, t * 2f - 1f);
                    float w = l * 0.24f * Mathf.Sin((0.18f + t * 0.8f) * Mathf.PI);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector3 end = p + side * (s * w) + Round(a, w * 0.5f, -w * 0.18f), thick = Round(a, l * 0.05f);
                        d.Into.Triangle(p - thick, p + thick, end).Triangle(p - thick, end, p + thick);
                    }
                }
            }
        }

        /// <summary>A bush: a few green lumps in two shades.</summary>
        private static void Bush(PropDesign d, Vector3 foot, float width, float height, Color color, int lumps = 5)
        {
            for (int i = 0; i < lumps; i++)
            {
                float s = i == 0 ? 0.72f : d.Dice.Between(0.4f, 0.58f);
                Vector3 p = i == 0 ? V(0f, height * 0.52f, 0f) : Round(i * 360f / (lumps - 1) + d.Dice.Between(-20f, 20f), width * 0.27f, height * d.Dice.Between(0.3f, 0.62f));
                d.Into.Paint(d.Vary(color, 0.17f)).Rock(foot + p, V(width * s, height * s * 1.2f, width * s), d.Dice.Between(0, 9999), V(0f, d.Dice.Between(0f, 360f), 0f), 0.34f);
            }
        }

        /// <summary>Leaves on a vine through points; they lie against the side <paramref name="face"/> looks to.</summary>
        private static void Vine(PropDesign d, IReadOnlyList<Vector3> way, Vector3 face, Color leaf, float leafSize = 0.09f, float every = 0.11f, float radius = 0.012f)
        {
            d.Into.Paint(d.Vary(d.Colors.Bark)).Path(way, radius, radius * 0.4f, 4);
            face.Normalize();
            float walked = 0f;
            for (int i = 0; i + 1 < way.Count; i++)
            {
                Vector3 a = way[i], b = way[i + 1];
                float length = (b - a).magnitude;
                while (walked < length)
                {
                    Vector3 p = Vector3.Lerp(a, b, walked / length), side = Vector3.Cross(face, b - a).normalized * (d.Dice.Chance(0.5f) ? 1f : -1f);
                    float s = leafSize * d.Dice.Between(0.7f, 1.25f);
                    Vector3 tip = p + side * s + face * (s * d.Dice.Between(0.2f, 0.5f)) + V(0f, -s * d.Dice.Between(0f, 0.7f), 0f), mid = Vector3.Lerp(p, tip, 0.45f) + face * (s * 0.1f);
                    Vector3 wide = Vector3.Cross(tip - p, face).normalized * (s * 0.42f);
                    d.Into.Paint(d.Vary(leaf, 0.2f)).Sheet(p, mid + wide, tip, mid - wide);
                    walked += every * d.Dice.Between(0.7f, 1.3f);
                }
                walked -= length;
            }
        }

        private static void Flower(PropDesign d, Vector3 foot, float height, Color petals, Color? heart = null, float glow = 0f, float size = 0.05f)
        {
            Vector3 top = foot + V(d.Dice.Between(-0.05f, 0.05f), height, d.Dice.Between(-0.05f, 0.05f));
            PropMesh m = d.Into;
            m.Paint(d.Vary(d.Colors.Leaf)).Rod(foot, top, 0.006f, 0.004f, 3);
            m.Leaf(foot + (top - foot) * 0.3f, foot + (top - foot) * 0.45f + Round(d.Dice.Between(0f, 360f), 0.08f), 0.03f, 0f, 2);
            if (glow > 0f)
                m.Shine(petals, glow);
            else
                m.Paint(d.Vary(petals, 0.1f));
            float turn = d.Dice.Between(0f, 72f);
            for (int i = 0; i < 5; i++)
            {
                float a = turn + i * 72f;
                Vector3 l = Round(a - 28f, size * 0.7f, size * 0.32f), r = Round(a + 28f, size * 0.7f, size * 0.32f), t = Round(a, size * 1.15f, size * 0.42f);
                m.Sheet(top, top + l, top + t, top + r);
            }
            m.Paint(heart ?? d.Colors.OtherFlower).Ball(top + V(0f, size * 0.16f, 0f), Vector3.one * size * 0.26f, 5, 2);
        }

        /// <summary>A crystal that grows from a place, leaning as <paramref name="euler"/> says (up = +y).</summary>
        private static void Spike(PropDesign d, Vector3 foot, Vector3 euler, float length, float radius, Color color, float glow, int sides = 6)
        {
            PropMesh m = d.Into.Push(foot, euler);
            if (glow > 0f)
                m.Shine(d.Vary(color, 0.14f), glow);
            else
                m.Paint(d.Vary(color, 0.14f), PaintFinish.Glossy);
            m.Turn(Vector3.zero, sides, radius * 0.74f, 0f, radius, length * 0.18f, radius * 0.9f, length * 0.72f, 0f, length);
            m.Pop();
        }

        private static void Toadstool(PropDesign d, Vector3 foot, float height, float cap, Color color, Color stem, float glow = 0f, bool spots = false, float lean = 6f)
        {
            PropMesh m = d.Into.Push(foot, V(d.Dice.Between(-lean, lean), d.Dice.Between(0f, 360f), d.Dice.Between(-lean, lean)));
            m.Paint(d.Vary(stem, 0.08f)).Turn(Vector3.zero, 7, cap * 0.3f, 0f, cap * 0.2f, height * 0.3f, cap * 0.17f, height);
            // The gills under the cap, then the cap.
            m.Paint(Mix(stem, color, 0.25f)).Turn(V(0f, height - cap * 0.05f, 0f), 9, cap * 0.2f, 0f, cap * 0.94f, 0.012f);
            if (glow > 0f)
                m.Shine(color, glow);
            else
                m.Paint(d.Vary(color, 0.08f), PaintFinish.Glossy);
            m.Turn(V(0f, height - cap * 0.05f, 0f), 9, cap * 0.94f, 0.012f, cap, cap * 0.12f, cap * 0.78f, cap * 0.4f, cap * 0.4f, cap * 0.58f, 0f, cap * 0.64f);
            if (spots)
            {
                m.Paint(d.Colors.Linen);
                for (int i = 0; i < 6; i++)
                {
                    float r = i == 0 ? 0f : 0.62f;
                    m.Ball(V(0f, height - cap * 0.05f, 0f) + Round(i * 72f, cap * r, cap * (r > 0f ? 0.47f : 0.62f)), V(cap * 0.12f, cap * 0.05f, cap * 0.12f), 5, 2);
                }
            }
            m.Pop();
        }

        // ------------------------------------------------------------------ stones, cloth, webs

        private static void Stones(PropDesign d, Vector3 at, float spread, int count, float small, float large, Color color, float flat = 0.7f)
        {
            for (int i = 0; i < count; i++)
            {
                float s = d.Dice.Between(small, large);
                Vector3 p = at + Round(d.Dice.Between(0f, 360f), spread * Mathf.Sqrt(d.Dice.Value()), s * flat * 0.32f);
                d.Into.Paint(d.Vary(color, 0.16f)).Rock(p, V(s, s * flat, s * d.Dice.Between(0.7f, 1f)), d.Dice.Between(0, 9999), V(0f, d.Dice.Between(0f, 360f), 0f));
            }
        }

        /// <summary>A cloth that hangs from a pole: its top edge around <paramref name="top"/>, facing +z. Tails: 0 straight, 1 one point, 2 two points.</summary>
        private static void Drape(PropDesign d, Vector3 top, float width, float length, Color cloth, Color trim, int tails = 1, int emblem = -1, float wave = 0.03f, float torn = 0f)
        {
            PropMesh m = d.Into;
            float phase = d.Dice.Between(0f, 6f), tear = d.Dice.Between(0f, 6f);
            Vector3 Point(float x, float y)
            {
                float edge = tails == 1 ? 1f - Mathf.Abs(x - 0.5f) * 0.5f : tails == 2 ? 0.8f + Mathf.Abs(x - 0.5f) * 0.4f : 1f;
                edge -= torn * (0.5f + 0.5f * Mathf.Sin(x * 17f + tear) * Mathf.Cos(x * 41f + tear));
                return top + V((x - 0.5f) * width * (1f - 0.04f * y), -y * length * edge, Mathf.Sin(x * 9f + phase) * wave * y + wave * 0.6f);
            }
            m.Paint(cloth).Cloth(6, 4, Point);
            // The hem and the sign are laid on the front.
            m.Paint(trim);
            for (int i = 0; i < 6; i++)
            {
                Vector3 a = Point(i / 6f, 0.9f), b = Point((i + 1) / 6f, 0.9f), c = Point((i + 1) / 6f, 0.97f), e = Point(i / 6f, 0.97f), f = V(0f, 0f, 0.006f);
                m.Quad(a + f, b + f, c + f, e + f, Vector3.forward);
            }
            if (emblem >= 0)
                Emblem(d, Point(0.5f, 0.42f) + V(0f, 0f, 0.012f), width * 0.52f, emblem, 0.008f);
        }

        /// <summary>A spider's web in the corner between two directions, about <paramref name="size"/> metres.</summary>
        private static void Web(PropDesign d, Vector3 corner, Vector3 one, Vector3 other, float size, Color thread)
        {
            PropMesh m = d.Into.Paint(thread);
            const int spokes = 5, rings = 4;
            var ends = new Vector3[spokes + 1];
            for (int i = 0; i <= spokes; i++)
            {
                float t = i / (float)spokes;
                Vector3 dir = Vector3.Slerp(one, other, t);
                ends[i] = corner + dir * size * d.Dice.Between(0.75f, 1f);
                m.Rod(corner, ends[i], 0.0035f, 0.002f, 3);
            }
            for (int r = 1; r <= rings; r++)
                for (int i = 0; i < spokes; i++)
                {
                    float k = r / (rings + 0.4f);
                    Vector3 a = Vector3.Lerp(corner, ends[i], k), b = Vector3.Lerp(corner, ends[i + 1], k), sag = (corner - (a + b) * 0.5f) * 0.1f;
                    m.Rod(a, (a + b) * 0.5f + sag, 0.002f, null, 3).Rod((a + b) * 0.5f + sag, b, 0.002f, null, 3);
                }
        }
    }
}
