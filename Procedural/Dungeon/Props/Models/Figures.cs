using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    // Statues and everybody else with a head and two arms.
    public static partial class PropModels
    {
        private static void Figures()
        {
            const string g = "Statues";
            Add(DungeonPrimitive.Statue, "Statue", g, 8, Stands(0.96f, 1.12f, 2.86f), Statue);
            Add(DungeonPrimitive.AngelStatue, "Angel Statue", g, 3, Stands(1.7f, 1.05f, 2.85f), AngelStatue);
            Add(DungeonPrimitive.MournerStatue, "Mourning Statue", g, 3, Stands(0.96f, 0.96f, 2.1f), MournerStatue);
            Add(DungeonPrimitive.BeastStatue, "Beast Statue", g, 4, Stands(0.9f, 1.5f, 2.1f), BeastStatue);
            Add(DungeonPrimitive.MinotaurStatue, "Minotaur Statue", g, 2, new PropBox(-0.56f, 0.8f, 0f, 3.12f, -0.54f, 0.54f, PropBody.Solid), MinotaurStatue);
            Add(DungeonPrimitive.FishStatue, "Fish Statue", g, 2, Stands(1.1f, 1.1f, 2.3f), FishStatue);
            Add(DungeonPrimitive.SerpentIdol, "Serpent Idol", g, 3, Stands(1.1f, 1.1f, 2.4f), SerpentIdol);
            Add(DungeonPrimitive.IvyStatue, "Overgrown Statue", g, 4, Stands(1.14f, 1.14f, 2.75f), IvyStatue);
            Add(DungeonPrimitive.Gargoyle, "Gargoyle", g, 2, OnWall(1.1f, 1.66f, 2.7f, 0.1f, 0.56f), Gargoyle);
        }

        // ------------------------------------------------------------------ bodies

        /// <summary>A body made of oval rings going up: for each one its half width, half depth, height and how far forward it is.</summary>
        private static void Loft(PropMesh m, Vector3 foot, int sides, params float[] rings)
        {
            int n = rings.Length / 4;
            Vector3 At(int r, int s)
            {
                float a = (s + 0.5f) * Mathf.PI * 2f / sides;
                return foot + V(Mathf.Sin(a) * rings[r * 4], rings[r * 4 + 2], Mathf.Cos(a) * rings[r * 4 + 1] + rings[r * 4 + 3]);
            }
            for (int r = 0; r + 1 < n; r++)
                for (int s = 0; s < sides; s++)
                {
                    float a = (s + 1f) * Mathf.PI * 2f / sides;
                    // A ring above that is much wider or narrower turns the face down or up.
                    float grow = rings[r * 4 + 4] - rings[r * 4], up = rings[r * 4 + 6] - rings[r * 4 + 2];
                    m.Quad(At(r, s), At(r, s + 1), At(r + 1, s + 1), At(r + 1, s), V(Mathf.Sin(a) * Mathf.Max(0.02f, up), -grow, Mathf.Cos(a) * Mathf.Max(0.02f, up)));
                }
            for (int end = 0; end < 2; end++)
            {
                int r = end == 0 ? 0 : n - 1;
                if (rings[r * 4] < 0.004f)
                    continue;
                var rim = new Vector3[sides];
                for (int s = 0; s < sides; s++)
                    rim[s] = At(r, s);
                m.Polygon(rim, end == 0 ? Vector3.down : Vector3.up);
            }
        }

        private enum Pose { Folded, SwordDown, Staff, Blessing, Weeping, Offering, ArmsDown, Reaching, Cheering }

        private enum Head { Bare, Hood, Helmet, Crown, Mitre, Veil, Bull, None, WizardHat }

        /// <summary>
        /// Somebody who stands and faces +z, 1.8 m tall: a statue, somebody caught in ice - of one colour, or somebody alive with
        /// a <paramref name="skin"/> and <paramref name="hair"/>.
        /// </summary>
        private static void Figure(PropDesign d, Vector3 foot, float yaw, float scale, Color color, Pose pose, Head head, bool robe, PaintFinish finish = Matte, Color? skin = null, Color? hair = null)
        {
            PropMesh m = d.Into.Push(foot, V(0f, yaw, 0f), scale);
            Color light = Light(color, 0.1f), dark = Dark(color, 0.8f);
            if (robe)
            {
                m.Paint(color, finish);
                Loft(m, Vector3.zero, 9, 0.29f, 0.24f, 0f, 0f, 0.24f, 0.19f, 0.2f, 0f, 0.185f, 0.145f, 0.92f, 0f, 0.165f, 0.12f, 1.06f, 0f, 0.2f, 0.135f, 1.28f, 0.01f, 0.215f, 0.12f, 1.42f, 0f, 0.075f, 0.07f, 1.52f, 0f);
                // The folds of the robe, the belt.
                m.Paint(dark, finish);
                for (int i = -2; i <= 2; i++)
                    m.Rod(V(i * 0.055f, 1.0f, 0.125f - Mathf.Abs(i) * 0.014f), V(i * 0.1f, 0.03f, 0.238f - Mathf.Abs(i) * 0.028f), 0.008f, 0.02f, 4);
                m.Paint(light, finish);
                Loft(m, V(0f, 1.0f, 0f), 9, 0.182f, 0.138f, 0f, 0f, 0.18f, 0.135f, 0.05f, 0f);
            }
            else
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(color, finish);
                    Loft(m, V(s * 0.1f, 0f, 0f), 7, 0.075f, 0.13f, 0f, 0.04f, 0.07f, 0.085f, 0.1f, 0f, 0.085f, 0.09f, 0.42f, 0f, 0.075f, 0.08f, 0.5f, 0f, 0.1f, 0.105f, 0.92f, 0f);
                    m.Paint(light, finish).Ball(V(s * 0.1f, 0.5f, 0.05f), V(0.075f, 0.075f, 0.06f), 6, 3);
                    m.Paint(light, finish).Ball(V(s * 0.225f, 1.4f, 0f), V(0.105f, 0.085f, 0.11f), 7, 4);
                }
                m.Paint(color, finish);
                Loft(m, V(0f, 0.86f, 0f), 9, 0.17f, 0.13f, 0f, 0f, 0.155f, 0.115f, 0.2f, 0f, 0.2f, 0.14f, 0.42f, 0.01f, 0.2f, 0.12f, 0.56f, 0f, 0.075f, 0.07f, 0.66f, 0f);
                // The skirt of the armour and its tabard.
                m.Paint(dark, finish);
                Loft(m, V(0f, 0.72f, 0f), 9, 0.23f, 0.18f, 0f, 0f, 0.165f, 0.125f, 0.3f, 0f);
                m.Paint(light, finish).Box(V(0f, 0.72f, 0.165f), V(0.15f, 0.44f, 0.02f), V(-8f, 0f, 0f));
            }

            Vector3 S(int s) => V(s * 0.2f, 1.39f, 0f);
            void Arm(int s, Vector3 elbow, Vector3 hand)
            {
                m.Paint(color, finish).Rod(S(s), elbow, 0.062f, 0.05f, 6);
                m.Rod(elbow, hand, 0.05f, robe ? 0.066f : 0.042f, 6);
                m.Paint(skin ?? light, finish).Ball(hand, V(0.042f, 0.045f, 0.042f), 6, 3);
            }
            float bow = 0f;
            switch (pose)
            {
                case Pose.Folded:
                    for (int s = -1; s <= 1; s += 2)
                        Arm(s, V(s * 0.28f, 1.1f, 0.05f), V(s * 0.03f, 1.23f, 0.2f));
                    bow = 12f;
                    break;
                case Pose.SwordDown:
                    for (int s = -1; s <= 1; s += 2)
                        Arm(s, V(s * 0.31f, 1.12f, 0.06f), V(s * 0.03f, 0.98f + s * 0.03f, 0.25f));
                    Sword(d, V(0f, 0.86f, 0.25f), V(180f, 0f, 0f), 0.86f, light, dark);
                    break;
                case Pose.Staff:
                    Arm(1, V(0.33f, 1.14f, 0.08f), V(0.34f, 1.2f, 0.26f));
                    Arm(-1, V(-0.29f, 1.12f, -0.02f), V(-0.27f, 0.88f, 0.08f));
                    m.Paint(dark, finish).Rod(V(0.34f, 0f, 0.27f), V(0.34f, 1.86f, 0.27f), 0.021f, null, 6);
                    m.Paint(light, finish).Ball(V(0.34f, 1.9f, 0.27f), Vector3.one * 0.06f, 7, 4);
                    break;
                case Pose.Blessing:
                    Arm(1, V(0.34f, 1.22f, 0.1f), V(0.3f, 1.52f, 0.2f));
                    Arm(-1, V(-0.28f, 1.12f, 0.06f), V(-0.06f, 1.2f, 0.19f));
                    break;
                case Pose.Weeping:
                    for (int s = -1; s <= 1; s += 2)
                        Arm(s, V(s * 0.24f, 1.16f, 0.16f), V(s * 0.055f, 1.52f, 0.2f));
                    bow = 32f;
                    break;
                case Pose.Offering:
                    for (int s = -1; s <= 1; s += 2)
                        Arm(s, V(s * 0.28f, 1.1f, 0.1f), V(s * 0.12f, 1.14f, 0.34f));
                    m.Paint(dark, finish).Turn(V(0f, 1.14f, 0.36f), 9, 0.07f, 0f, 0.17f, 0.09f, 0.15f, 0.09f, 0.1f, 0.03f);
                    bow = 8f;
                    break;
                case Pose.Reaching:
                    Arm(1, V(0.3f, 1.42f, 0.16f), V(0.2f, 1.62f, 0.36f));
                    Arm(-1, V(-0.33f, 1.24f, 0.08f), V(-0.26f, 1.3f, 0.3f));
                    break;
                case Pose.Cheering:
                    for (int s = -1; s <= 1; s += 2)
                        Arm(s, V(s * 0.36f, 1.52f, 0.05f), V(s * 0.31f, 1.82f, 0.13f));
                    bow = -8f;
                    break;
                default:
                    for (int s = -1; s <= 1; s += 2)
                        Arm(s, V(s * 0.28f, 1.12f, -0.02f), V(s * 0.27f, 0.87f, 0.06f));
                    break;
            }

            if (head != Head.None)
            {
                m.Push(V(0f, 1.52f, 0.01f), V(bow, 0f, 0f));
                bool bare = head == Head.Bare || head == Head.Crown || head == Head.Bull;
                HeadOf(d, head, bare ? skin ?? color : color, skin ?? light, bare ? hair ?? dark : dark, finish);
                m.Pop();
            }
            m.Pop();
        }

        /// <summary>A head on its neck at (0, 0, 0), looking to +z.</summary>
        private static void HeadOf(PropDesign d, Head head, Color color, Color light, Color dark, PaintFinish finish)
        {
            PropMesh m = d.Into;
            if (head == Head.Helmet)
            {
                Helmet(d, V(0f, -0.02f, 0f), default, 1f, 0, color);
                return;
            }
            if (head == Head.Bull)
            {
                m.Paint(color, finish).Block(V(0f, 0.13f, 0.02f), V(0.24f, 0.24f, 0.24f), 0.06f);
                m.Box(V(0f, 0.08f, 0.2f), V(0.15f, 0.14f, 0.2f), V(8f, 0f, 0f), new Vector2(0.9f, 0.9f));
                m.Paint(dark, finish).Box(V(0f, 0.05f, 0.3f), V(0.13f, 0.08f, 0.03f));
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(light, finish).Path(new[] { V(s * 0.1f, 0.2f, 0f), V(s * 0.24f, 0.25f, 0.02f), V(s * 0.33f, 0.37f, 0.08f), V(s * 0.31f, 0.5f, 0.14f) }, 0.045f, 0.006f, 6);
                    m.Paint(dark, finish).Leaf(V(s * 0.11f, 0.16f, -0.02f), V(s * 0.25f, 0.13f, -0.04f), 0.08f, 0f, 2);
                    m.Paint(d.Colors.Soot).Box(V(s * 0.06f, 0.15f, 0.145f), V(0.03f, 0.024f, 0.012f), V(0f, 0f, s * 20f));
                    m.Box(V(s * 0.035f, 0.06f, 0.316f), V(0.024f, 0.02f, 0.008f));
                }
                return;
            }
            // Neck, skull, the face with its brow, nose and chin.
            m.Paint(color, finish).Rod(V(0f, -0.05f, 0f), V(0f, 0.06f, 0.005f), 0.06f, 0.055f, 7);
            m.Paint(light, finish).Ball(V(0f, 0.15f, 0.005f), V(0.098f, 0.125f, 0.11f), 8, 5);
            m.Box(V(0f, 0.09f, 0.06f), V(0.105f, 0.1f, 0.08f), default, new Vector2(1.2f, 1.1f));
            m.Box(V(0f, 0.135f, 0.112f), V(0.026f, 0.06f, 0.035f), V(-10f, 0f, 0f), new Vector2(0.6f, 0.4f));
            m.Paint(dark, finish);
            m.Box(V(-0.04f, 0.152f, 0.1f), V(0.04f, 0.016f, 0.02f)).Box(V(0.04f, 0.152f, 0.1f), V(0.04f, 0.016f, 0.02f)).Box(V(0f, 0.076f, 0.102f), V(0.05f, 0.009f, 0.01f));
            switch (head)
            {
                case Head.Hood:
                case Head.Veil:
                    m.Paint(color, finish);
                    Loft(m, V(0f, -0.1f, -0.03f), 8, 0.19f, 0.15f, 0f, 0f, 0.145f, 0.13f, 0.14f, -0.01f, 0.14f, 0.13f, 0.28f, -0.02f, 0.1f, 0.1f, 0.38f, -0.02f, 0.02f, 0.03f, head == Head.Hood ? 0.46f : 0.42f, -0.05f);
                    // The dark under the hood; only the face looks out.
                    m.Paint(dark, finish).Box(V(0f, 0.15f, 0.095f), V(0.17f, 0.2f, 0.02f), default, new Vector2(0.7f, 1f));
                    m.Paint(light, finish).Box(V(0f, 0.12f, 0.104f), V(0.105f, 0.15f, 0.02f), default, new Vector2(1.1f, 1f)).Box(V(0f, 0.13f, 0.12f), V(0.024f, 0.05f, 0.03f), default, new Vector2(0.6f, 0.3f));
                    break;
                case Head.Crown:
                    m.Paint(dark, finish).Ball(V(0f, 0.17f, -0.03f), V(0.112f, 0.125f, 0.105f), 8, 4);
                    m.Paint(light, finish).Hoop(V(0f, 0.22f, 0f), 0.115f, 0.035f, 0.016f, 10);
                    for (int i = 0; i < 8; i++)
                        m.Post(Round(i * 45f, 0.107f, 0.25f), V(0.034f, 0.055f, 0.012f), V(0f, i * 45f, 0f), new Vector2(0.15f, 1f));
                    break;
                case Head.Mitre:
                    m.Paint(color, finish);
                    Loft(m, V(0f, 0.2f, 0f), 6, 0.11f, 0.11f, 0f, 0f, 0.13f, 0.1f, 0.12f, 0f, 0.01f, 0.05f, 0.32f, 0f);
                    m.Paint(light, finish).Box(V(0f, 0.32f, 0.088f), V(0.022f, 0.15f, 0.012f), V(-14f, 0f, 0f)).Box(V(0f, 0.34f, 0.084f), V(0.08f, 0.022f, 0.012f), V(-14f, 0f, 0f));
                    break;
                case Head.WizardHat:
                    m.Paint(color, finish).Turn(V(0f, 0.21f, 0f), 9, 0.23f, 0f, 0.13f, 0.03f, 0.1f, 0.14f, 0.055f, 0.28f, 0.01f, 0.42f);
                    m.Paint(light, finish);
                    Loft(m, V(0f, -0.12f, 0.07f), 6, 0.02f, 0.02f, 0f, 0.02f, 0.06f, 0.035f, 0.12f, 0.01f, 0.07f, 0.03f, 0.2f, 0f);
                    break;
                default:   // hair
                    m.Paint(dark, finish).Ball(V(0f, 0.17f, -0.03f), V(0.113f, 0.13f, 0.105f), 8, 4);
                    break;
            }
        }

        /// <summary>The base a statue stands on; returns nothing, its top is at <paramref name="height"/>.</summary>
        private static void Plinth(PropDesign d, float width, float depth, float height, Color stone)
        {
            PropMesh m = d.Into;
            m.Paint(Dark(stone, 0.88f)).Block(V(0f, height * 0.14f, 0f), V(width, height * 0.28f, depth), 0.02f);
            m.Paint(stone).Box(V(0f, height * 0.5f, 0f), V(width * 0.8f, height * 0.5f, depth * 0.8f));
            m.Paint(Light(stone, 0.08f)).Block(V(0f, height * 0.86f, 0f), V(width * 0.92f, height * 0.28f, depth * 0.92f), 0.025f);
        }

        /// <summary>A pair of feathered wings, their roots at the shoulders (<paramref name="at"/>), folded or spread.</summary>
        private static void Wings(PropDesign d, Vector3 at, float size, Color color, bool spread, PaintFinish finish = Matte)
        {
            PropMesh m = d.Into;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Push(at, V(0f, s * (spread ? 16f : 38f), 0f), size);
                Vector2 Arm(float t) => t < 0.5f ? Vector2.Lerp(new Vector2(0.04f, 0f), new Vector2(0.24f, 0.36f), t * 2f) : Vector2.Lerp(new Vector2(0.24f, 0.36f), new Vector2(spread ? 0.56f : 0.4f, spread ? 0.5f : 0.42f), t * 2f - 1f);
                for (int row = 0; row < 2; row++)
                {
                    int count = row == 0 ? 8 : 6;
                    for (int i = 0; i < count; i++)
                    {
                        float t = (i + 0.5f) / count, turn = Mathf.Lerp(2f, spread ? 24f : 10f, t * t), length = row == 0 ? Mathf.Lerp(0.55f, 1.0f, t) : Mathf.Lerp(0.3f, 0.46f, t), w = row == 0 ? 0.115f : 0.12f;
                        Vector2 a = Arm(t);
                        m.Paint(row == 0 ? d.Vary(Dark(color, 0.9f), 0.06f) : d.Vary(color, 0.06f), finish);
                        PlateAt(m, new[] { new Vector2(-w * 0.5f, 0f), new Vector2(w * 0.5f, 0f), new Vector2(w * 0.62f, -length * 0.6f), new Vector2(w * 0.1f, -length), new Vector2(-w * 0.5f, -length * 0.72f) },
                            V(s * a.x, a.y, row * 0.03f - i * 0.004f), 0.02f, V(0f, 0f, s * turn));
                    }
                }
                m.Paint(Light(color, 0.08f), finish);
                m.Path(new[] { V(s * 0.04f, 0f, 0.03f), V(s * 0.24f, 0.36f, 0.03f), V(s * (spread ? 0.56f : 0.4f), spread ? 0.5f : 0.42f, 0.02f) }, 0.045f, 0.028f, 5);
                m.Pop();
            }
        }

        // ------------------------------------------------------------------ statues

        private static void Statue(PropDesign d)
        {
            Color stone = d.Vary(d.Variant % 3 == 1 ? d.Colors.PaleStone : d.Colors.Stone, 0.06f);
            float h = d.Pick2(0.62f, 0.72f);
            Plinth(d, 0.92f, 0.92f, h, Dark(stone, 0.92f));
            float k = (2.6f - h) / 1.82f;
            Vector3 on = V(0f, h, 0f);
            switch (d.Variant)
            {
                case 0: Figure(d, on, 0f, k, stone, Pose.SwordDown, Head.Helmet, false); break;
                case 1: Figure(d, on, 0f, k, stone, Pose.Folded, Head.Hood, true); break;
                case 2: Figure(d, on, 0f, k * 0.98f, stone, Pose.Staff, Head.Crown, true); break;
                case 3: Figure(d, on, 0f, k * 0.8f, stone, Pose.Staff, Head.WizardHat, true); break;
                case 4: Figure(d, on, 0f, k, stone, Pose.Offering, Head.Bare, true); break;
                case 5:
                    // Somebody took its head off; it lies beside the plinth.
                    Figure(d, on, 0f, k, stone, Pose.ArmsDown, Head.None, true);
                    d.Into.Paint(Dark(stone, 0.7f)).Rock(on + V(0f, 1.5f * k, 0f), V(0.13f, 0.07f, 0.12f), 3);
                    d.Into.Push(V(0.34f, 0.1f, 0.3f), V(-60f, 40f, 70f), 0.9f);
                    HeadOf(d, Head.Bare, stone, Light(stone, 0.1f), Dark(stone, 0.8f), Matte);
                    d.Into.Pop();
                    Stones(d, V(0.34f, 0f, 0.4f), 0.08f, 4, 0.03f, 0.07f, stone);
                    break;
                case 6: Figure(d, on, 0f, k, stone, Pose.Blessing, Head.Mitre, true); break;
                default: Figure(d, on, 0f, k, stone, Pose.SwordDown, Head.Crown, false); break;
            }
            d.Block(0.82f, 2.5f, 0.82f);
        }

        private static void AngelStatue(PropDesign d)
        {
            Color stone = d.Vary(d.Colors.PaleStone, 0.05f);
            Plinth(d, 0.96f, 0.96f, 0.6f, Dark(stone, 0.88f));
            Pose pose = d.Variant == 0 ? Pose.Folded : d.Variant == 1 ? Pose.SwordDown : Pose.Weeping;
            Figure(d, V(0f, 0.6f, 0.04f), 0f, 1.16f, stone, pose, d.Variant == 1 ? Head.Bare : Head.Bare, true);
            Wings(d, V(0f, 2.0f, -0.1f), 1.0f, Light(stone, 0.06f), d.Variant != 2);
            if (d.Variant == 0)
            {
                d.Into.Paint(d.Colors.Gold, Metal);
                Ring(d.Into, V(0f, 2.72f, 0.02f), 0.15f, 0.02f, V(-12f, 0f, 0f), 12);
            }
            d.Block(0.84f, 2.6f, 0.84f);
        }

        private static void MournerStatue(PropDesign d)
        {
            Color stone = d.Vary(d.Colors.DarkStone, 0.06f) * 1.25f;
            Plinth(d, 0.92f, 0.92f, 0.36f, d.Colors.DarkStone);
            Figure(d, V(0f, 0.36f, 0f), 0f, 0.92f, stone, d.Variant == 0 ? Pose.Weeping : d.Variant == 1 ? Pose.Folded : Pose.Offering, d.Variant == 1 ? Head.Hood : Head.Veil, true);
            if (d.Variant == 2)
            {   // a light in the bowl it holds out
                Candle(d, V(0f, 1.44f, 0.33f), 0.09f, 0.03f);
                d.Burns(V(0f, 1.66f, 0.36f), 0.45f, 4f);
            }
            d.Block(0.8f, 1.95f, 0.8f);
        }

        /// <summary>A lion or a griffin that sits on a plinth, looking to +z.</summary>
        private static void BeastStatue(PropDesign d)
        {
            Color stone = d.Vary(d.Colors.Stone, 0.06f), light = Light(stone, 0.08f), dark = Dark(stone, 0.78f);
            Plinth(d, 0.88f, 1.46f, 0.5f, dark);
            PropMesh m = d.Into.Push(V(0f, 0.5f, 0f), default, 1f);
            bool wings = d.Variant % 2 == 1, beak = d.Variant >= 2;
            // Haunches, back, chest; the front legs stand.
            m.Paint(stone);
            Loft(m, V(0f, 0f, -0.34f), 8, 0.3f, 0.27f, 0f, 0f, 0.31f, 0.3f, 0.22f, 0.02f, 0.25f, 0.25f, 0.5f, 0.12f, 0.2f, 0.2f, 0.78f, 0.3f, 0.17f, 0.17f, 0.95f, 0.4f);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(light);
                Loft(m, V(s * 0.13f, 0f, 0.22f), 6, 0.07f, 0.12f, 0f, 0.05f, 0.055f, 0.065f, 0.08f, 0f, 0.06f, 0.07f, 0.5f, -0.02f, 0.09f, 0.1f, 0.74f, -0.06f);
                m.Paint(stone).Block(V(s * 0.27f, 0.1f, -0.2f), V(0.17f, 0.2f, 0.42f), 0.05f);   // hind paws and thighs
                m.Paint(light).Block(V(s * 0.27f, 0.05f, 0.07f), V(0.13f, 0.1f, 0.16f), 0.03f);
            }
            m.Paint(dark).Path(new[] { V(0.1f, 0.08f, -0.6f), V(0.34f, 0.06f, -0.55f), V(0.4f, 0.12f, -0.3f), V(0.38f, 0.26f, -0.16f) }, 0.035f, 0.02f, 5);
            m.Ball(V(0.38f, 0.3f, -0.14f), Vector3.one * 0.05f, 6, 3);
            // The head: a mane, or feathers and a beak.
            Vector3 head = V(0f, 1.12f, 0.16f);
            if (!beak)
                for (int i = 0; i < 9; i++)
                    m.Paint(d.Vary(dark, 0.1f)).Rock(head + Quaternion.Euler(0f, 0f, i * 40f) * V(0f, 0.2f, -0.03f), V(0.2f, 0.2f, 0.18f), i, V(0f, 0f, i * 40f), 0.2f);
            m.Paint(stone).Ball(head, V(0.17f, 0.19f, 0.17f), 8, 5);
            if (beak)
                m.Paint(light).Box(head + V(0f, -0.02f, 0.2f), V(0.1f, 0.12f, 0.16f), V(100f, 0f, 0f), new Vector2(0.3f, 0.2f)).Box(head + V(0f, -0.09f, 0.2f), V(0.07f, 0.04f, 0.1f));
            else
                m.Paint(light).Block(head + V(0f, -0.05f, 0.16f), V(0.16f, 0.13f, 0.14f), 0.03f).Paint(d.Colors.Soot).Box(head + V(0f, -0.01f, 0.235f), V(0.06f, 0.035f, 0.012f));
            m.Paint(d.Colors.Soot);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Box(head + V(s * 0.075f, 0.055f, 0.15f), V(0.04f, 0.024f, 0.02f), V(0f, s * 20f, 0f));
                m.Paint(stone).Post(head + V(s * 0.11f, 0.14f, 0.02f), V(0.07f, beak ? 0.14f : 0.08f, 0.03f), V(0f, 0f, -s * 14f), new Vector2(0.2f, 0.6f));
                m.Paint(d.Colors.Soot);
            }
            m.Pop();
            if (wings)
                Wings(d, V(0f, 1.18f, -0.16f), 0.72f, light, false);
            d.Block(V(0f, 0.95f, 0f), V(0.8f, 1.9f, 1.4f));
        }

        private static void MinotaurStatue(PropDesign d)
        {
            Color stone = d.Vary(d.Variant == 0 ? d.Colors.Stone : Mix(d.Colors.Copper, d.Colors.DarkStone, 0.45f), 0.05f);
            PaintFinish f = d.Variant == 0 ? Matte : Metal;
            Plinth(d, 1.1f, 1.06f, 0.6f, d.Colors.DarkStone);
            PropMesh m = d.Into;
            Figure(d, V(0f, 0.6f, 0f), 0f, 1.24f, stone, Pose.ArmsDown, Head.Bull, false, f);
            // Broad shoulders and an axe as tall as a man.
            m.Paint(stone, f).Ball(V(0f, 2.3f, -0.04f), V(0.42f, 0.2f, 0.22f), 9, 4);
            m.Paint(Dark(stone, 0.7f), f).Rod(V(0.52f, 0.6f, 0.18f), V(0.52f, 2.62f, 0.18f), 0.032f, null, 6);
            m.Paint(Light(stone, 0.2f), Metal);
            for (int s = -1; s <= 1; s += 2)
                PlateAt(m, new[] { new Vector2(s * 0.03f, 2.2f), new Vector2(s * 0.03f, 2.44f), new Vector2(s * 0.22f, 2.6f), new Vector2(s * 0.27f, 2.32f), new Vector2(s * 0.22f, 2.04f) }, V(0.52f, 0f, 0.18f), 0.03f);
            m.Paint(stone, f).Rod(V(0.33f, 1.98f, 0f), V(0.5f, 1.7f, 0.17f), 0.07f, 0.05f, 6);
            d.Block(1.05f, 2.9f, 0.95f);
        }

        private static void FishStatue(PropDesign d)
        {
            Color stone = d.Vary(d.Variant == 0 ? Mix(d.Colors.Stone, d.Colors.Moss, 0.25f) : Mix(d.Colors.Brass, d.Colors.Stone, 0.3f), 0.05f), light = Light(stone, 0.12f), dark = Dark(stone, 0.72f);
            PaintFinish f = d.Variant == 0 ? Matte : Metal;
            Plinth(d, 1.06f, 1.06f, 0.5f, d.Colors.Stone);
            PropMesh m = d.Into;
            // Waves it leaps out of.
            for (int i = 0; i < 7; i++)
                m.Paint(d.Vary(light, 0.06f), f).Push(Round(i * 51f, 0.3f, 0.5f), V(0f, i * 51f + 90f, 0f)).Path(new[] { V(-0.16f, 0f, 0f), V(-0.06f, 0.2f, 0f), V(0.08f, 0.24f, 0f), V(0.12f, 0.14f, 0f) }, 0.07f, 0.02f, 5).Pop();
            // The body stands on its head's curve: the tail up.
            var spine = new[] { V(0f, 0.72f, 0.3f), V(0f, 0.86f, 0.12f), V(0f, 1.12f, 0f), V(0f, 1.42f, -0.02f), V(0f, 1.7f, 0.08f), V(0f, 1.92f, 0.24f) };
            float[] thick = { 0.14f, 0.24f, 0.25f, 0.2f, 0.12f, 0.06f };
            m.Paint(stone, f);
            for (int i = 0; i + 1 < spine.Length; i++)
                m.Paint(i % 2 == 0 ? stone : Light(stone, 0.06f), f).Rod(spine[i], spine[i + 1], thick[i], thick[i + 1], 8);
            m.Paint(dark, f).Ball(V(0f, 0.7f, 0.34f), V(0.1f, 0.08f, 0.08f), 7, 3);   // the open mouth
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Colors.Soot).Ball(V(s * 0.17f, 0.9f, 0.24f), Vector3.one * 0.04f, 6, 3);
                m.Paint(light, f);
                PlateAt(m, new[] { new Vector2(0f, 0f), new Vector2(s * 0.3f, 0.16f), new Vector2(s * 0.34f, -0.02f), new Vector2(s * 0.2f, -0.12f) }, V(s * 0.17f, 1.08f, 0.06f), 0.03f, V(0f, s * 24f, 0f));
                PlateAt(m, new[] { new Vector2(0f, -0.04f), new Vector2(s * 0.3f, 0.26f), new Vector2(s * 0.12f, 0.24f), new Vector2(0f, 0.12f) }, V(0f, 1.94f, 0.26f), 0.03f, V(34f, 0f, 0f));
            }
            m.Paint(light, f);
            for (int i = 0; i < 4; i++)   // the comb on its back
                m.Post(Vector3.Lerp(spine[1], spine[4], 0.15f + i * 0.22f) + V(0f, 0.06f, -0.2f), V(0.03f, 0.22f - i * 0.03f, 0.14f), V(-50f + i * 8f, 0f, 0f), new Vector2(0.4f, 0.3f));
            d.Block(0.95f, 1.9f, 0.95f);
        }

        private static void SerpentIdol(PropDesign d)
        {
            Color stone = d.Vary(d.Variant == 1 ? d.Colors.Gold : Mix(d.Colors.Stone, d.Colors.Glaze, d.Variant == 2 ? 0.6f : 0.25f), 0.05f), light = Light(stone, 0.12f), dark = Dark(stone, 0.7f);
            PaintFinish f = d.Variant == 1 ? Metal : Matte;
            Plinth(d, 1.06f, 1.06f, 0.55f, d.Colors.Stone);
            PropMesh m = d.Into;
            // Two and a half coils, then the neck rises.
            var way = new List<Vector3>();
            for (int i = 0; i <= 20; i++)
                way.Add(Round(i * 45f, Mathf.Lerp(0.36f, 0.2f, i / 20f), 0.64f + i * 0.028f));
            way.Add(V(0f, 1.36f, -0.12f));
            way.Add(V(0f, 1.66f, -0.18f));
            way.Add(V(0f, 1.92f, -0.08f));
            way.Add(V(0f, 2.06f, 0.08f));
            for (int i = 0; i + 1 < way.Count; i++)
            {
                float r = i < 2 ? 0.04f + i * 0.03f : i < 20 ? 0.105f : 0.09f;
                m.Paint(i % 2 == 0 ? stone : dark, f).Rod(way[i], way[i + 1], r, i < 2 ? r + 0.03f : r, 7);
            }
            // The hood, the head, the fangs, eyes that glow.
            m.Paint(light, f);
            PlateAt(m, new[] { new Vector2(0f, -0.34f), new Vector2(-0.24f, -0.12f), new Vector2(-0.27f, 0.12f), new Vector2(-0.12f, 0.28f), new Vector2(0.12f, 0.28f), new Vector2(0.27f, 0.12f), new Vector2(0.24f, -0.12f) }, V(0f, 1.8f, -0.12f), 0.05f, V(14f, 0f, 0f));
            m.Paint(stone, f).Block(V(0f, 2.1f, 0.14f), V(0.22f, 0.14f, 0.3f), 0.05f).Box(V(0f, 2.0f, 0.2f), V(0.16f, 0.04f, 0.24f), V(16f, 0f, 0f));
            m.Paint(d.Colors.Bone);
            Color eyes = d.LightOr(d.Variant == 1 ? new Color(1f, 0.25f, 0.1f) : d.Colors.Poison);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Post(V(s * 0.05f, 2.04f, 0.27f), V(0.018f, 0.07f, 0.018f), V(180f, 0f, 0f), new Vector2(0.1f, 0.1f));
                m.Shine(eyes, 3f).Box(V(s * 0.09f, 2.14f, 0.2f), V(0.05f, 0.028f, 0.05f)).Paint(d.Colors.Bone);
            }
            m.Paint(d.Colors.Blood).Box(V(0f, 2.03f, 0.38f), V(0.02f, 0.008f, 0.14f));
            d.Shines(V(0f, 2.1f, 0.45f), eyes, 0.4f, 4f);
            d.Block(1f, 2.1f, 1f);
        }

        private static void IvyStatue(PropDesign d)
        {
            Color stone = d.Vary(Mix(d.Colors.Stone, d.Colors.Moss, 0.2f), 0.06f);
            Plinth(d, 0.92f, 0.92f, 0.6f, Dark(stone, 0.9f));
            Vector3 on = V(0f, 0.6f, 0f);
            switch (d.Variant)
            {
                case 0: Figure(d, on, 0f, 1.1f, stone, Pose.Offering, Head.Bare, true); break;
                case 1: Figure(d, on, 0f, 1.1f, stone, Pose.SwordDown, Head.Helmet, false); break;
                case 2: Figure(d, on, 0f, 1.1f, stone, Pose.ArmsDown, Head.None, true); break;
                default: Figure(d, on, 0f, 1.08f, stone, Pose.Folded, Head.Hood, true); break;
            }
            // Ivy climbs round it from the ground.
            for (int v = 0; v < 3; v++)
            {
                float turn = d.Dice.Between(0f, 360f), way = d.Dice.Chance(0.5f) ? 1f : -1f, top = d.Dice.Between(1.3f, 2.1f);
                var path = new List<Vector3>();
                for (int i = 0; i <= 9; i++)
                {
                    float t = i / 9f, y = t * top;
                    path.Add(Round(turn + way * t * 250f, y < 0.62f ? 0.49f : Mathf.Lerp(0.34f, 0.24f, (y - 0.6f) / 1.6f), y));
                }
                Vine(d, path, Round(turn + 120f, 1f), v == 0 ? d.Colors.DarkLeaf : d.Colors.Leaf, 0.09f, 0.08f);
            }
            for (int i = 0; i < 4; i++)
                Tuft(d, Round(i * 90f + 30f, 0.44f), 6, 0.24f, 0.12f, d.Colors.Leaf);
            d.Into.Paint(d.Colors.Moss).Rock(on + V(0.2f, 0.02f, 0.28f), V(0.2f, 0.06f, 0.16f), 5);
            d.Block(0.84f, 2.5f, 0.84f);
        }

        /// <summary>It crouches on a bracket high on the wall, spreads its wings and looks down on people.</summary>
        private static void Gargoyle(PropDesign d)
        {
            Color stone = d.Vary(d.Colors.DarkStone, 0.06f) * 1.2f, light = Light(stone, 0.1f), dark = Dark(stone, 0.7f);
            PropMesh m = d.Into;
            m.Paint(Dark(d.Colors.Stone, 0.85f)).Block(V(0f, 1.86f, 0.14f), V(0.44f, 0.14f, 0.48f), 0.02f);
            m.Box(V(0f, 1.74f, 0.04f), V(0.32f, 0.12f, 0.28f));
            m.Push(V(0f, 1.93f, 0.1f));
            m.Paint(stone);
            Loft(m, V(0f, 0f, 0f), 7, 0.16f, 0.17f, 0f, 0f, 0.15f, 0.16f, 0.16f, 0.03f, 0.12f, 0.12f, 0.34f, 0.12f, 0.08f, 0.08f, 0.42f, 0.18f);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(stone).Path(new[] { V(s * 0.12f, 0.1f, 0f), V(s * 0.24f, 0.22f, 0.12f), V(s * 0.18f, 0.03f, 0.18f) }, 0.055f, 0.04f, 5);
                m.Path(new[] { V(s * 0.11f, 0.34f, 0.12f), V(s * 0.2f, 0.18f, 0.24f), V(s * 0.09f, 0.03f, 0.28f) }, 0.04f, 0.03f, 5);
                m.Paint(dark);
                for (int c = -1; c <= 1; c++)
                    m.Post(V(s * 0.09f + c * 0.025f, 0.03f, 0.29f), V(0.016f, 0.06f, 0.016f), V(110f, 0f, 0f), new Vector2(0.1f, 0.1f));
                // Bat wings: three fingers with skin between them.
                Vector3 root = V(s * 0.08f, 0.34f, -0.02f), a = V(s * 0.3f, 0.72f, -0.04f), b = V(s * 0.52f, 0.5f, 0.02f), c2 = V(s * 0.46f, 0.18f, 0.04f), low = V(s * 0.16f, 0.12f, -0.04f);
                m.Paint(dark).Sheet(root, a, b, Vector3.Lerp(b, c2, 0.5f) + V(-s * 0.06f, 0f, 0f)).Sheet(root, Vector3.Lerp(b, c2, 0.5f) + V(-s * 0.06f, 0f, 0f), c2, low);
                m.Paint(stone).Rod(root, a, 0.022f, 0.014f, 4).Rod(a, b, 0.014f, 0.006f, 4).Rod(a, c2, 0.012f, 0.005f, 4);
            }
            Vector3 h = V(0f, 0.48f, 0.27f);
            m.Paint(stone).Ball(h, V(0.1f, 0.1f, 0.12f), 7, 4);
            m.Paint(light).Box(h + V(0f, -0.04f, 0.1f), V(0.12f, 0.07f, 0.12f), V(14f, 0f, 0f), new Vector2(0.8f, 0.8f));
            m.Paint(d.Colors.Soot).Box(h + V(0f, -0.075f, 0.135f), V(0.09f, 0.03f, 0.07f), V(14f, 0f, 0f));
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(light).Path(new[] { h + V(s * 0.05f, 0.08f, 0f), h + V(s * 0.1f, 0.17f, -0.02f), h + V(s * 0.09f, 0.25f, -0.08f) }, 0.025f, 0.004f, 5);
                m.Paint(stone).Leaf(h + V(s * 0.09f, 0.03f, -0.01f), h + V(s * 0.2f, 0.09f, -0.06f), 0.06f, 0f, 2);
                if (d.Variant == 1)
                    m.Shine(d.LightOr(d.Colors.Ember), 2.5f);
                else
                    m.Paint(d.Colors.Soot);
                m.Box(h + V(s * 0.045f, 0.03f, 0.1f), V(0.035f, 0.02f, 0.03f), V(0f, 0f, -s * 18f));
            }
            m.Pop();
        }
    }
}
