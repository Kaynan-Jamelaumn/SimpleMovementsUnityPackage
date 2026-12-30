using UnityEngine;

namespace ProceduralDungeon
{
    // What natural caves are made of besides loose rocks: columns the water built, pools, ore, fossils - and who sleeps there.
    public static partial class PropModels
    {
        private static void Depths()
        {
            string g = "Caves";
            Add(DungeonPrimitive.DripstoneColumn, "Dripstone Column", g, 4, Stands(1.3f, 1.2f, 5f), DripstoneColumn, true);
            Add(DungeonPrimitive.RimstonePools, "Rimstone Pools", g, 3, Lies(2.2f, 2.0f, 0.3f), RimstonePools);
            Add(DungeonPrimitive.Geode, "Geode", g, 3, Stands(1.3f, 1.34f, 1.0f), Geode);
            Add(DungeonPrimitive.Fossil, "Fossil", g, 4, OnWall(1.4f, 0.86f, 2.08f, 0.04f, 0.05f), Fossil);
            Add(DungeonPrimitive.SleepingBats, "Sleeping Bats", g, 3, Hangs(1.2f, 1.2f, 2.3f, 5f), SleepingBats, true);

            g = "Mine and Camp";
            Add(DungeonPrimitive.OreVein, "Ore Vein", g, 5, OnWall(1.6f, 0.45f, 2.3f, 0.06f, 0.24f), OreVein);
            Add(DungeonPrimitive.Scaffold, "Miners' Scaffold", g, 3, Stands(2.2f, 1.3f, 2.5f), Scaffold);
        }

        // ------------------------------------------------------------------ dripstone

        private static void DripstoneColumn(PropDesign d)
        {
            float ceiling = Mathf.Max(2.6f, d.Size);
            Color rock = d.Vary(Light(d.Colors.Rock, 0.1f), 0.06f);
            d.Into.Paint(Dark(rock, 0.86f)).Rock(V(0f, 0f, 0f), V(1.24f, 0.3f, 1.1f), d.Variant + 2);
            d.Into.Paint(Dark(rock, 0.82f)).Rock(V(0f, ceiling + 0.03f, 0f), V(1.24f, 0.26f, 1.1f), d.Variant + 5);
            if (d.Variant == 3)
            {
                Grown(d, V(-0.27f, 0f, 0.05f), ceiling, 0.2f, 0.55f, rock);
                Grown(d, V(0.27f, 0f, -0.08f), ceiling, 0.16f, 0.4f, d.Vary(rock));
            }
            else
                Grown(d, Vector3.zero, ceiling, 0.24f + d.Variant * 0.04f, 0.42f + d.Variant * 0.1f, rock);
            for (int i = 0; i < 5; i++)
            {
                float a = i * 72f + d.Dice.Between(-20f, 20f), r = d.Dice.Between(0.36f, 0.46f);
                Dripstone(d, Round(a, r, 0.02f), d.Dice.Between(0.22f, 0.7f), d.Dice.Between(0.07f, 0.12f), d.Vary(rock), false);
                Dripstone(d, Round(a + 36f, r, ceiling), d.Dice.Between(0.2f, 0.6f), d.Dice.Between(0.06f, 0.1f), d.Vary(rock), true);
            }
            d.Block(V(0f, ceiling * 0.5f, 0f), V(d.Variant == 3 ? 0.96f : 0.72f, ceiling, 0.66f));
        }

        /// <summary>One column from floor to ceiling: a stalagmite and a stalactite that met at <paramref name="waist"/> (0-1 of the height).</summary>
        private static void Grown(PropDesign d, Vector3 foot, float height, float radius, float waist, Color color)
        {
            const int sides = 9;
            PropMesh m = d.Into;
            int rings = Mathf.Clamp(Mathf.RoundToInt(height / 0.34f), 8, 16);
            float lean = d.Dice.Between(-0.05f, 0.05f), turn = d.Dice.Between(0f, 40f);
            var corners = new Vector3[rings, sides];
            for (int r = 0; r < rings; r++)
            {
                float t = r / (float)(rings - 1), from = t < waist ? (waist - t) / waist : (t - waist) / (1f - waist);
                // Rings of growth: every other one stands out a little.
                float wide = radius * (0.62f + 1.05f * Mathf.Pow(from, 1.7f)) * (r % 2 == 0 ? 1.07f : 0.94f) * d.Dice.Between(0.95f, 1.05f);
                for (int s = 0; s < sides; s++)
                    corners[r, s] = foot + V(Mathf.Sin(t * 3f) * lean, t * height, 0f) + Round(turn + s * 360f / sides, wide * (s % 3 == 0 ? 1.1f : 0.96f) * d.Dice.Between(0.95f, 1.05f));
            }
            for (int r = 0; r + 1 < rings; r++)
            {
                m.Paint(d.Vary(color, 0.045f));
                for (int s = 0; s < sides; s++)
                {
                    int n = (s + 1) % sides;
                    Vector3 outside = Round(turn + (s + 0.5f) * 360f / sides, 1f);
                    m.Quad(corners[r, s], corners[r, n], corners[r + 1, n], corners[r + 1, s], outside);
                }
            }
        }

        /// <summary>Basins the dripping water built one above the other.</summary>
        private static void RimstonePools(PropDesign d)
        {
            Color stone = d.Vary(Mix(d.Colors.PaleStone, d.Colors.Rock, 0.3f), 0.05f), water = d.Variant == 1 ? Mix(d.Colors.Water, d.Colors.Glaze, 0.5f) : d.Colors.Water;
            var at = new[] { V(-0.08f, 0f, -0.4f), V(0.52f, 0f, -0.06f), V(-0.56f, 0f, 0.1f), V(0.06f, 0f, 0.34f), V(0.62f, 0f, 0.52f), V(-0.5f, 0f, 0.64f) };
            float[] radius = { 0.52f, 0.42f, 0.4f, 0.4f, 0.28f, 0.27f }, high = { 0.25f, 0.18f, 0.15f, 0.11f, 0.07f, 0.06f };
            float side = d.Variant == 2 ? -1f : 1f;
            for (int i = 0; i < at.Length; i++)
                Basin(d, V(at[i].x * side, 0f, at[i].z), radius[i], high[i], d.Vary(stone, 0.06f), water);
            Dripstone(d, V(-0.1f * side, 0.1f, -0.74f), 0.16f, 0.1f, d.Vary(stone), false);
            Dripstone(d, V(0.28f * side, 0.08f, -0.62f), 0.12f, 0.07f, d.Vary(stone), false);
        }

        private static void Basin(PropDesign d, Vector3 at, float radius, float high, Color stone, Color water)
        {
            const int corners = 11;
            PropMesh m = d.Into;
            var foot = new Vector3[corners];
            var rim = new Vector3[corners];
            var edge = new Vector3[corners];
            float turn = d.Dice.Between(0f, 30f);
            for (int i = 0; i < corners; i++)
            {
                float a = turn + i * 360f / corners, r = radius * d.Dice.Between(0.88f, 1f);
                foot[i] = at + Round(a, r * 1.08f);
                rim[i] = at + Round(a, r, high);
                edge[i] = at + Round(a, r * 0.86f, high - 0.004f);
            }
            for (int i = 0; i < corners; i++)
            {
                int n = (i + 1) % corners;
                Vector3 outside = (foot[i] + foot[n]) * 0.5f - at;
                m.Paint(d.Vary(Dark(stone, 0.86f), 0.08f)).Quad(foot[i], foot[n], rim[n], rim[i], outside);
                m.Paint(d.Vary(Light(stone, 0.12f), 0.05f)).Quad(rim[i], rim[n], edge[n], edge[i], Vector3.up);
            }
            m.Paint(water, Glossy);
            for (int i = 0; i < corners; i++)
                edge[i] = V(edge[i].x, at.y + high - 0.012f, edge[i].z);
            m.Polygon(edge, Vector3.up);
        }

        // ------------------------------------------------------------------ in the rock

        /// <summary>A round stone that broke open: grey outside, crystals inside.</summary>
        private static void Geode(PropDesign d)
        {
            PropMesh m = d.Into;
            Color inside = d.LightOr(d.Variant == 0 ? new Color(0.62f, 0.34f, 0.92f) : d.Variant == 1 ? d.Colors.Crystal : new Color(1f, 0.7f, 0.28f)), rind = d.Vary(d.Colors.DarkRock);
            Half(V(0f, 0.44f, -0.12f), V(42f, 0f, 0f), 1f, 30);
            Half(V(d.Variant == 1 ? -0.42f : 0.42f, 0.13f, 0.32f), V(12f, 60f, d.Variant == 1 ? 14f : -14f), 0.36f, 12);
            Stones(d, V(0f, 0f, 0.12f), 0.46f, 7, 0.05f, 0.12f, rind);
            for (int i = 0; i < 5; i++)
                Spike(d, Round(i * 71f + 20f, d.Dice.Between(0.26f, 0.4f), 0.03f) + V(0f, 0f, 0.06f), V(84f, d.Dice.Between(0f, 360f), 0f), 0.13f, 0.03f, inside, 1.2f);
            d.Shines(V(0f, 0.75f, 0.3f), inside, 0.7f);
            d.Block(V(0f, 0.42f, -0.1f), V(0.92f, 0.84f, 0.84f));

            void Half(Vector3 at, Vector3 euler, float k, int crystals)
            {
                m.Push(at, euler, k);
                m.Paint(rind).Turn(Vector3.zero, 11, 0.14f, -0.42f, 0.36f, -0.34f, 0.5f, -0.14f, 0.53f, 0.06f, 0.48f, 0.19f, 0.425f, 0.165f, 0.405f, 0f, 0.295f, -0.19f, 0f, -0.3f);
                m.Paint(Light(d.Colors.PaleStone, 0.1f));
                Hollow(m, 11, 0.485f, 0.194f, 0.41f, 0.176f);
                m.Shine(Dark(inside, 0.45f), 0.5f);
                Hollow(m, 11, 0.41f, 0.176f, 0.38f, 0.01f, 0.27f, -0.17f, 0.01f, -0.27f);
                for (int i = 0; i < crystals; i++)
                {
                    float t = (i + 0.5f) / crystals, a = i * 137.5f, y = Mathf.Lerp(-0.26f, 0.13f, t), r = 0.4f * Mathf.Sqrt(Mathf.Clamp01(1f - Mathf.Pow((0.12f - y) / 0.42f, 2f)));
                    Vector3 from = Round(a, r, y), to = V(0f, 0.34f, 0f) + Round(a, 0.1f) - from;
                    Spike(d, from, PropMesh.Along(to).eulerAngles, d.Dice.Between(0.13f, 0.27f), d.Dice.Between(0.028f, 0.05f), Mix(inside, Color.white, d.Dice.Between(0f, 0.3f)), 1.5f);
                }
                m.Pop();
            }
        }

        /// <summary>The inside of something round and hollow, from its rim down: seen from above, as <see cref="PropMesh.Turn"/> is from outside.</summary>
        private static void Hollow(PropMesh m, int sides, params float[] radiusAndHeight)
        {
            for (int k = 0; k + 3 < radiusAndHeight.Length; k += 2)
            {
                float r0 = radiusAndHeight[k], y0 = radiusAndHeight[k + 1], r1 = radiusAndHeight[k + 2], y1 = radiusAndHeight[k + 3];
                for (int i = 0; i < sides; i++)
                {
                    float a = i * 360f / sides, b = (i + 1) * 360f / sides;
                    m.Quad(Round(a, r0, y0), Round(b, r0, y0), Round(b, r1, y1), Round(a, r1, y1), Round((a + b) * 0.5f, -0.5f) + Vector3.up);
                }
            }
        }

        /// <summary>Something that turned to stone long before the dungeon was dug.</summary>
        private static void Fossil(PropDesign d)
        {
            PropMesh m = d.Into;
            Color rock = Light(Mix(d.Colors.Rock, d.Colors.PaleStone, 0.35f), 0.05f), bone = Mix(d.Colors.Bone, d.Colors.PaleStone, 0.25f), dark = Dark(rock, 0.55f);
            SmoothRock(d, 1.4f, 0.86f, 2.08f, rock);
            switch (d.Variant)
            {
                case 0:   // one great shell
                    Ammonite(V(0.02f, 1.47f, 0f), 0.46f, 2.6f, 40);
                    break;
                case 1:   // a fish
                {
                    m.Paint(bone).Path(new[] { V(-0.36f, 1.5f, 0.012f), V(-0.1f, 1.53f, 0.014f), V(0.2f, 1.49f, 0.012f), V(0.44f, 1.44f, 0.01f) }, 0.018f, 0.009f, 5);
                    for (int i = 0; i < 13; i++)
                    {
                        float t = i / 12f, x = Mathf.Lerp(-0.3f, 0.34f, t), y = 1.525f - 0.06f * t * t, l = 0.21f * Mathf.Sin(0.5f + t * 2.3f);
                        for (int s = -1; s <= 1; s += 2)
                            Strip(m, V(x, y, 0.008f), V(x + 0.07f, y + s * l, 0.008f), 0.011f, 0.018f);
                    }
                    for (int s = -1; s <= 1; s += 2)
                        for (int i = 0; i < 5; i++)
                            Strip(m, V(0.43f, 1.44f, 0.008f), V(0.58f, 1.44f + s * (0.04f + i * 0.045f), 0.008f), 0.012f, 0.018f);
                    PlateAt(m, new[] { new Vector2(-0.34f, 1.66f), new Vector2(-0.31f, 1.38f), new Vector2(-0.44f, 1.37f), new Vector2(-0.6f, 1.47f), new Vector2(-0.52f, 1.6f) }, V(0f, 0f, 0.01f), 0.022f);
                    m.Paint(dark);
                    PlateAt(m, Regular(8, 0.035f), V(-0.46f, 1.54f, 0.024f), 0.006f);
                    break;
                }
                case 2:   // small shells and a creature with many legs
                    Ammonite(V(-0.34f, 1.7f, 0f), 0.21f, 2.1f, 24);
                    Ammonite(V(0.4f, 1.24f, 0f), 0.15f, 2f, 20);
                    Ammonite(V(-0.42f, 1.16f, 0f), 0.1f, 1.8f, 16);
                    m.Push(V(0.16f, 1.6f, 0f), V(0f, 0f, 24f));
                    for (int i = 0; i < 10; i++)
                    {
                        float y = 0.14f - i * 0.042f, w = 0.17f * Mathf.Sin(0.75f + i * 0.2f);
                        m.Paint(d.Vary(bone, 0.08f)).Box(V(0f, y, 0.012f), V(w * 1.5f, 0.032f, 0.024f));
                        m.Box(V(0f, y, 0.018f), V(0.05f, 0.034f, 0.03f));
                    }
                    m.Paint(bone);
                    PlateAt(m, new[] { new Vector2(-0.17f, 0.17f), new Vector2(-0.1f, 0.29f), new Vector2(0.1f, 0.29f), new Vector2(0.17f, 0.17f) }, V(0f, 0f, 0.014f), 0.026f);
                    m.Pop();
                    break;
                default:   // ferns of another age
                    for (int i = 0; i < 3; i++)
                    {
                        float lean = (i - 1) * 26f + d.Dice.Between(-5f, 5f), l = i == 1 ? 0.92f : 0.66f;
                        m.Push(V((i - 1) * 0.12f, 0.98f, 0f), V(0f, 0f, -lean));
                        m.Paint(dark);
                        Strip(m, V(0f, 0f, 0.006f), V(0f, l, 0.006f), 0.013f, 0.012f);
                        for (int k = 1; k < 13; k++)
                            for (int s = -1; s <= 1; s += 2)
                            {
                                float y = l * k / 13f, w = 0.19f * (1f - k / 14f);
                                PlateAt(m, new[] { new Vector2(0f, y - 0.014f), new Vector2(s * w * 0.6f, y + 0.03f), new Vector2(s * w, y + 0.075f), new Vector2(s * w * 0.4f, y + 0.045f), new Vector2(0f, y + 0.012f) }, V(0f, 0f, 0.006f), 0.009f);
                            }
                        m.Pop();
                    }
                    break;
            }

            void Ammonite(Vector3 at, float radius, float turns, int pieces)
            {
                float turn = d.Dice.Between(0f, 360f);
                for (int i = 0; i < pieces; i++)
                {
                    float t = i / (float)pieces, r = radius * Mathf.Pow(1f - t, 0.9f) * 0.8f, wide = Mathf.Max(0.018f, r * 0.56f), long1 = 2f * Mathf.PI * r * turns / pieces;
                    float a = (turn + t * turns * 360f) * Mathf.Deg2Rad;
                    m.Paint(d.Vary(i % 2 == 0 ? bone : Dark(bone, 0.8f), 0.05f));
                    m.Push(at + V(Mathf.Sin(a) * r, Mathf.Cos(a) * r, 0.008f + wide * 0.05f), V(0f, 0f, -a * Mathf.Rad2Deg));
                    m.Block(Vector3.zero, V(Mathf.Max(0.02f, long1 * 1.05f), wide, 0.02f + wide * 0.2f), Mathf.Min(0.008f, wide * 0.15f));
                    m.Pop();
                }
            }
        }

        /// <summary>A seam of ore that runs up the wall of a cave. Its rocks are at home in the uneven rock behind them.</summary>
        private static void OreVein(PropDesign d)
        {
            PropMesh m = d.Into;
            Color ore = d.Variant == 0 ? d.Colors.Copper : d.Variant == 1 ? d.Colors.Gold : d.Variant == 2 ? d.Colors.Silver : d.Variant == 3 ? d.Colors.Soot : CrystalColor(d);
            const int lumps = 13;
            for (int i = 0; i < lumps; i++)
            {
                float t = i / (lumps - 1f), bend = Mathf.Sin(t * 5f + d.Variant) * 0.14f;
                Vector3 p = V(Mathf.Lerp(-0.52f, 0.52f, t) - bend * 0.5f, Mathf.Lerp(0.72f, 1.98f, t) + bend, -0.16f);
                float size = d.Dice.Between(0.34f, 0.46f);
                m.Paint(d.Vary(d.Colors.DarkRock, 0.12f)).Rock(p, V(size, size * 0.9f, 0.6f), i + d.Variant * 7);
                for (int k = 0; k < 4; k++)
                {
                    Vector3 q = p + V(d.Dice.Between(-0.15f, 0.15f), d.Dice.Between(-0.14f, 0.14f), 0.2f);
                    float s = d.Dice.Between(0.06f, 0.14f);
                    if (d.Variant == 4)
                        Spike(d, q - V(0f, 0f, 0.05f), V(90f + d.Dice.Between(-36f, 36f), d.Dice.Between(-36f, 36f), 0f), s * 1.7f, s * 0.3f, ore, 1.5f);
                    else
                        m.Paint(d.Vary(ore, 0.12f), d.Variant == 3 ? Glossy : Metal).Rock(q, V(s, s * 0.8f, s), i * 5 + k);
                }
            }
            if (d.Variant == 4)
                d.Shines(V(0f, 1.4f, 0.4f), ore, 0.5f, 4f);
        }

        // ------------------------------------------------------------------ bats

        private static void SleepingBats(PropDesign d)
        {
            float ceiling = Mathf.Max(3f, d.Size);
            d.Into.Paint(d.Vary(d.Colors.DarkRock)).Rock(V(0f, ceiling + 0.03f, 0f), V(1.16f, 0.22f, 1.1f), d.Variant + 9);
            int bats = 6 + d.Variant * 3;
            for (int i = 0; i < bats; i++)
            {
                Vector3 at = Round(i * 137.5f + d.Variant * 40f, 0.44f * Mathf.Sqrt((i + 0.4f) / bats), ceiling - d.Dice.Between(0.03f, 0.09f));
                float yaw = d.Dice.Between(0f, 360f), size = d.Dice.Between(0.85f, 1.15f);
                bool awake = i == bats - 1;
                Color fur = d.Vary(i % 3 == 0 ? new Color(0.46f, 0.3f, 0.2f) : new Color(0.34f, 0.27f, 0.26f), 0.14f);
                if (i % 3 == 2)   // some turn in their sleep
                    d.Draw(d.Moving("Bat", at, Vector3.zero, 0f, d.Dice.Between(4f, 8f), d.Dice.Between(2.6f, 5f)), () => Bat(d, Vector3.zero, yaw, size, fur, awake));
                else
                    Bat(d, at, yaw, size, fur, awake);
            }
        }

        /// <summary>A bat that hangs by its feet from <paramref name="feet"/>, wrapped in its wings.</summary>
        private static void Bat(PropDesign d, Vector3 feet, float yaw, float size, Color fur, bool awake)
        {
            PropMesh m = d.Into.Push(feet, V(0f, yaw, 0f), size);
            Color skin = Dark(fur, 0.72f);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(skin).Rod(V(s * 0.022f, 0.02f, 0f), V(s * 0.026f, -0.07f, 0f), 0.007f, null, 4);
            m.Paint(fur).Ball(V(0f, -0.16f, 0f), V(0.05f, 0.11f, 0.048f), 7, 5);
            m.Ball(V(0f, -0.29f, 0.012f), V(0.036f, 0.034f, 0.038f), 6, 4);
            m.Paint(skin).Ball(V(0f, -0.296f, 0.05f), V(0.014f, 0.012f, 0.014f), 5, 3);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(skin).Sheet(V(s * 0.012f, -0.31f, 0f), V(s * 0.036f, -0.3f, 0.004f), V(s * 0.05f, -0.375f, 0.012f), V(s * 0.03f, -0.36f, 0.006f));
                // A wing folded round its side, in two panes, with the finger that holds it.
                Vector3 shoulder = V(s * 0.05f, -0.25f, 0.01f), elbow = V(s * 0.085f, -0.1f, 0.012f), front = V(s * 0.01f, -0.24f, 0.066f), low = V(s * 0.014f, -0.06f, 0.052f);
                m.Paint(d.Vary(skin, 0.1f)).Sheet(shoulder, elbow, low, front);
                m.Paint(d.Vary(skin, 0.1f)).Sheet(shoulder, elbow, V(s * 0.02f, -0.05f, -0.045f), V(s * 0.03f, -0.24f, -0.05f));
                m.Paint(Light(skin, 0.12f)).Rod(shoulder, elbow, 0.006f, null, 4);
                if (awake)
                    m.Shine(new Color(1f, 0.8f, 0.3f), 2.6f).Ball(V(s * 0.016f, -0.284f, 0.045f), Vector3.one * 0.006f, 4, 2);
            }
            m.Pop();
        }

        // ------------------------------------------------------------------ the miners

        private static void Scaffold(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.PaleWood, 0.08f), pole = d.Vary(d.Colors.Wood);
            const float w = 1.9f, deep = 0.9f, floor = 1.66f;
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 - 0.5f) * w, z = (i / 2 - 0.5f) * deep;
                m.Paint(d.Vary(pole)).Rod(V(x * 1.03f, 0f, z * 1.04f), V(x, i / 2 == 0 ? 2.42f : 1.86f, z), 0.05f, 0.042f, 7);
                d.Block(V(x, 0.9f, z), V(0.13f, 1.8f, 0.13f));
                m.Paint(d.Colors.Rope).Turn(V(x, floor - 0.12f, z), 8, 0.062f, 0f, 0.07f, 0.03f, 0.07f, 0.1f, 0.062f, 0.13f);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                float z = s * deep * 0.5f;
                m.Paint(d.Vary(pole)).Rod(V(-w * 0.54f, floor - 0.05f, z), V(w * 0.54f, floor - 0.05f, z), 0.036f, null, 6);
                m.Paint(d.Vary(pole)).Rod(V(-w * 0.5f * s, 0.16f, z), V(w * 0.5f * s, floor - 0.2f, z), 0.028f, null, 6);
                m.Paint(d.Vary(pole)).Rod(V(s * w * 0.5f, floor - 0.1f, -deep * 0.56f), V(s * w * 0.5f, floor - 0.1f, deep * 0.56f), 0.034f, null, 6);
            }
            m.Paint(d.Vary(pole)).Rod(V(-w * 0.52f, 2.28f, -deep * 0.5f), V(w * 0.52f, 2.3f, -deep * 0.5f), 0.028f, null, 6);
            // Loose boards to stand on.
            for (int i = 0; i < 5; i++)
                if (d.Variant != 2 || i != 3)
                    m.Paint(d.Vary(wood, 0.14f)).Box(V(d.Dice.Between(-0.03f, 0.03f), floor + 0.012f, (i - 2f) * deep * 0.205f), V(w + 0.16f, 0.03f, deep * 0.19f), V(0f, d.Dice.Between(-1.5f, 1.5f), 0f));
            d.Block(V(0f, floor, 0f), V(w + 0.1f, 0.07f, deep));
            // The ladder.
            float at = d.Variant == 1 ? 0.55f : -0.55f;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(wood)).Rod(V(at + s * 0.17f, 0f, deep * 0.5f + 0.16f), V(at + s * 0.15f, floor + 0.34f, deep * 0.5f + 0.03f), 0.022f, null, 6);
            for (int i = 0; i < 6; i++)
            {
                float t = (i + 0.7f) / 6.8f;
                m.Paint(d.Vary(wood)).Rod(V(at - 0.18f, t * (floor + 0.34f), Mathf.Lerp(deep * 0.5f + 0.16f, deep * 0.5f + 0.03f, t)), V(at + 0.18f, t * (floor + 0.34f), Mathf.Lerp(deep * 0.5f + 0.16f, deep * 0.5f + 0.03f, t)), 0.014f, null, 5);
            }
            // What somebody left up there and below.
            m.Paint(d.Vary(d.Colors.DarkWood)).Turn(V(-at, floor + 0.03f, 0.1f), 9, 0.1f, 0f, 0.13f, 0.2f, 0.115f, 0.2f, 0.1f, 0.05f);
            m.Paint(d.Colors.Iron, Metal).Hoop(V(-at, floor + 0.13f, 0.1f), 0.126f, 0.02f, 0.008f, 9);
            m.Push(V(-at * 0.3f, floor + 0.05f, -0.16f), V(90f, 70f, 0f));
            m.Paint(d.Colors.PaleWood).Rod(V(0f, -0.36f, 0f), V(0f, 0.36f, 0f), 0.018f, null, 6);
            m.Paint(d.Colors.Iron, Metal).Path(new[] { V(-0.26f, 0.26f, 0f), V(-0.1f, 0.33f, 0f), V(0.1f, 0.33f, 0f), V(0.26f, 0.26f, 0f) }, 0.024f, 0.007f, 4);
            m.Pop();
            Stones(d, V(-at * 0.9f, 0f, 0.1f), 0.34f, 8, 0.07f, 0.18f, d.Colors.Rock);
        }
    }
}
