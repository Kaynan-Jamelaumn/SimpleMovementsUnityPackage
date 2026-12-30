using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    // Furniture with a free top, where the things of OnTables.cs stand, and what time does to floors and walls.
    public static partial class PropModels
    {
        private static void TablesAndStands()
        {
            const string g = "Furniture";
            Add(DungeonPrimitive.SideTable, "Side Table", g, 4, Stands(0.64f, 0.64f, 0.71f), SideTable, matching: true, top: 0.7f);
            Add(DungeonPrimitive.Sideboard, "Sideboard", g, 4, Stands(1.44f, 0.54f, 0.91f), Sideboard, top: 0.9f);
            Add(DungeonPrimitive.StoneTable, "Stone Table", g, 3, Stands(1.64f, 0.92f, 0.79f), StoneTable, top: 0.78f);
            Add(DungeonPrimitive.StonePlinth, "Plinth", g, 5, Stands(0.6f, 0.6f, 1.01f), DisplayPlinth, matching: true, top: 1f);
            Add(DungeonPrimitive.Counter, "Counter", g, 3, Stands(2.2f, 0.74f, 1.05f), Counter, top: 1.04f);
        }

        private static void WornPlaces()
        {
            const string g = "Floors and Walls";
            Add(DungeonPrimitive.MossPatch, "Moss", g, 4, Covers(1.7f, 1.6f), MossPatch);
            Add(DungeonPrimitive.StrewnStraw, "Straw", g, 3, Covers(1.7f, 1.6f), StrewnStraw);
            Add(DungeonPrimitive.FallenLeaves, "Fallen Leaves", g, 3, Covers(1.7f, 1.6f), FallenLeaves);
            Add(DungeonPrimitive.WallMoss, "Damp and Moss", g, 4, OnWall(1.5f, 0f, 1.7f, 0.004f, 0.05f), WallMoss);
            Add(DungeonPrimitive.BareBricks, "Bare Bricks", g, 5, OnWall(1.7f, 0.35f, 2.2f, 0.004f, 0.05f), BareBricks);
        }

        // ------------------------------------------------------------------ free tops

        private static void SideTable(PropDesign d)
        {
            PropMesh m = d.Into;
            const float top = 0.7f;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Vary(d.Colors.DarkWood);
            switch (d.Variant)
            {
                case 0:   // round, on a turned leg with three feet
                    m.Paint(wood).Turn(V(0f, top - 0.04f, 0f), 14, 0.29f, 0f, 0.31f, 0.012f, 0.31f, 0.032f, 0.3f, 0.04f);
                    m.Paint(dark).Turn(V(0f, 0.12f, 0f), 8, 0.05f, 0f, 0.032f, 0.06f, 0.05f, 0.2f, 0.028f, 0.34f, 0.05f, 0.46f, 0.12f, 0.54f);
                    for (int i = 0; i < 3; i++)
                        m.Paint(dark).Path(new[] { Round(i * 120f + 60f, 0.03f, 0.17f), Round(i * 120f + 60f, 0.15f, 0.12f), Round(i * 120f + 60f, 0.25f, 0.018f) }, 0.03f, 0.02f, 5);
                    break;
                case 1:   // square, a board below
                    TableTop(d, 0.6f, 0.6f, top, wood, dark, 3, 0.04f, 0.055f);
                    Boards(d, V(0f, 0.2f, 0f), V(0.44f, 0.025f, 0.44f), 3, dark, Side.Z, 0.008f);
                    break;
                case 2:   // a cabinet for the bedside
                    m.Paint(dark).Box(V(0f, 0.37f, -0.01f), V(0.5f, 0.58f, 0.46f));
                    for (int i = 0; i < 4; i++)
                        m.Paint(dark).Post(V((i % 2 - 0.5f) * 0.44f, 0f, (i / 2 - 0.5f) * 0.4f - 0.01f), V(0.055f, 0.1f, 0.055f), default, new Vector2(1.2f, 1.2f));
                    m.Paint(wood).Block(V(0f, top - 0.02f, 0f), V(0.6f, 0.04f, 0.56f), 0.012f);
                    m.Paint(d.Vary(wood)).Box(V(0f, 0.565f, 0.225f), V(0.43f, 0.14f, 0.02f)).Box(V(0f, 0.285f, 0.225f), V(0.43f, 0.36f, 0.02f));
                    m.Paint(Dark(wood, 0.78f)).Box(V(0f, 0.285f, 0.236f), V(0.29f, 0.24f, 0.012f));
                    m.Paint(d.Colors.Brass, Metal).Ball(V(0f, 0.565f, 0.246f), Vector3.one * 0.018f, 6, 4).Ball(V(0.17f, 0.3f, 0.246f), Vector3.one * 0.018f, 6, 4);
                    break;
                default:   // a cloth down to the floor
                    Color cloth = d.Vary(d.Pick(d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.Linen));
                    m.Paint(cloth);
                    for (int i = 0; i < 16; i++)
                    {
                        float a = i * 22.5f, b = a + 22.5f, ra = i % 2 == 0 ? 0.31f : 0.275f, rb = i % 2 == 0 ? 0.275f : 0.31f;
                        m.Quad(Round(a, ra, 0.015f), Round(b, rb, 0.015f), Round(b, 0.285f, top - 0.004f), Round(a, 0.285f, top - 0.004f), Round(a + 11.25f, 1f));
                    }
                    Disc(m, V(0f, top - 0.003f, 0f), 0.29f, 16);
                    m.Paint(d.Colors.Trim);
                    Disc(m, V(0f, top + 0.002f, 0f), 0.2f, 12);
                    m.Paint(cloth);
                    Disc(m, V(0f, top + 0.007f, 0f), 0.17f, 12);
                    break;
            }
            d.Block(0.56f, top, 0.56f);
        }

        private static void Sideboard(PropDesign d)
        {
            PropMesh m = d.Into;
            const float top = 0.9f, w = 1.34f, dep = 0.46f;
            Color wood = d.Vary(d.Variant == 1 ? d.Colors.DarkWood : d.Colors.Wood), dark = Dark(wood, 0.76f);
            void Knob(float x, float y) => m.Paint(d.Colors.Brass, Metal).Ball(V(x, y, dep * 0.5f + 0.026f), Vector3.one * 0.019f, 6, 4);
            switch (d.Variant)
            {
                case 2:   // open below: two boards with baskets and pots
                    TableTop(d, w + 0.06f, dep + 0.04f, top, wood, dark, 3, 0.045f, 0.07f);
                    Boards(d, V(0f, 0.22f, 0f), V(w - 0.1f, 0.03f, dep - 0.08f), 3, dark, Side.Z, 0.008f);
                    Basket(d, V(-0.38f, 0.235f, 0f), 0.17f, 0.26f);
                    Jar(d, V(0.02f, 0.235f, 0.02f), 0.34f, d.Vary(d.Colors.Clay), 1);
                    Jar(d, V(0.32f, 0.235f, -0.02f), 0.26f, d.Vary(d.Colors.Glaze), 0);
                    Jar(d, V(0.52f, 0.235f, 0.06f), 0.2f, d.Vary(d.Colors.DarkClay), 2);
                    break;
                case 3:   // a slab of marble on iron
                    m.Paint(Light(d.Colors.PaleStone, 0.25f), Glossy).Block(V(0f, top - 0.03f, 0f), V(w + 0.06f, 0.06f, dep + 0.05f), 0.014f);
                    m.Paint(d.Colors.Iron, Metal);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        for (int k = -1; k <= 1; k += 2)
                            m.Path(new[] { V(s * 0.6f, top - 0.06f, k * 0.17f), V(s * 0.52f, 0.62f, k * 0.17f), V(s * 0.6f, 0.34f, k * 0.17f), V(s * 0.56f, 0.02f, k * 0.17f) }, 0.018f, null, 5);
                        m.Rod(V(s * 0.6f, 0.34f, -0.17f), V(s * 0.6f, 0.34f, 0.17f), 0.012f, null, 5);
                    }
                    m.Rod(V(-0.6f, 0.34f, 0f), V(0.6f, 0.34f, 0f), 0.013f, null, 5);
                    Ring(m, V(0f, 0.5f, 0f), 0.14f, 0.018f, V(90f, 0f, 0f), 12);
                    m.Rod(V(0f, 0.35f, 0f), V(0f, 0.37f, 0f), 0.014f, null, 5).Rod(V(0f, 0.63f, 0f), V(0f, top - 0.06f, 0f), 0.014f, null, 5);
                    break;
                default:
                    m.Paint(wood).Box(V(0f, 0.48f, 0f), V(w, 0.76f, dep)).Paint(dark).Box(V(0f, 0.05f, 0f), V(w - 0.05f, 0.1f, dep - 0.05f)).Block(V(0f, top - 0.025f, 0.005f), V(w + 0.08f, 0.05f, dep + 0.05f), 0.014f);
                    if (d.Variant == 0)
                        for (int r = 0; r < 3; r++)   // drawers
                            for (int s = -1; s <= 1; s += 2)
                            {
                                m.Paint(d.Vary(wood)).Block(V(s * w * 0.245f, 0.235f + r * 0.245f, dep * 0.5f + 0.008f), V(w * 0.46f, 0.215f, 0.024f), 0.008f);
                                Knob(s * w * 0.245f, 0.235f + r * 0.245f);
                            }
                    else
                        for (int i = 0; i < 3; i++)
                        {   // carved doors
                            float x = (i - 1) * w * 0.325f;
                            m.Paint(d.Vary(wood)).Block(V(x, 0.48f, dep * 0.5f + 0.008f), V(w * 0.3f, 0.7f, 0.024f), 0.008f);
                            m.Paint(Light(wood, 0.1f));
                            PlateAt(m, Pointed(w * 0.2f, 0.5f, 3), V(x, 0.2f, dep * 0.5f + 0.026f), 0.012f);
                            m.Paint(d.Colors.Brass, Metal);
                            Emblem(d, V(x, 0.44f, dep * 0.5f + 0.036f), 0.13f, 1, 0.008f);
                        }
                    break;
            }
            d.Block(1.4f, top, 0.5f);
        }

        private static void StoneTable(PropDesign d)
        {
            PropMesh m = d.Into;
            const float top = 0.78f;
            Color stone = d.Vary(d.Colors.Stone, 0.06f), dark = d.Vary(d.Colors.DarkStone, 0.06f);
            switch (d.Variant)
            {
                case 0:   // a hewn slab on two blocks
                    m.Paint(stone).Block(V(0f, top - 0.07f, 0f), V(1.6f, 0.14f, 0.88f), 0.025f);
                    for (int s = -1; s <= 1; s += 2)
                        m.Paint(dark).Block(V(s * 0.5f, 0.32f, 0f), V(0.26f, 0.64f, 0.7f), 0.03f).Paint(d.Vary(stone)).Block(V(s * 0.5f, 0.04f, 0f), V(0.36f, 0.08f, 0.78f), 0.02f);
                    break;
                case 1:   // a rough slab on boulders
                    m.Paint(d.Vary(d.Colors.Rock, 0.08f)).Block(V(0f, top - 0.065f, 0f), V(1.52f, 0.13f, 0.82f), 0.045f);
                    m.Paint(d.Vary(d.Colors.DarkRock)).Rock(V(-0.46f, 0.32f, 0.02f), V(0.5f, 0.74f, 0.66f), 3).Paint(d.Vary(d.Colors.DarkRock)).Rock(V(0.48f, 0.32f, -0.03f), V(0.46f, 0.74f, 0.6f), 8);
                    break;
                default:   // round corners on a carved foot
                    m.Paint(Light(stone, 0.08f)).Turn(V(0f, top - 0.1f, 0f), 18, 0.36f, 0f, 0.44f, 0.03f, 0.44f, 0.08f, 0.42f, 0.1f);
                    m.Paint(Light(stone, 0.08f)).Block(V(0f, top - 0.045f, 0f), V(1.5f, 0.09f, 0.62f), 0.03f);
                    m.Paint(dark).Turn(Vector3.zero, 12, 0.4f, 0f, 0.4f, 0.09f, 0.28f, 0.13f, 0.22f, 0.24f, 0.25f, 0.5f, 0.36f, 0.68f);
                    for (int s = -1; s <= 1; s += 2)
                        m.Paint(dark).Box(V(s * 0.6f, 0.34f, 0f), V(0.12f, 0.68f, 0.5f), default, new Vector2(1.2f, 1.1f));
                    break;
            }
            d.Block(1.56f, top, 0.86f);
        }

        private static void DisplayPlinth(PropDesign d)
        {
            PropMesh m = d.Into;
            const float top = 1f;
            Color stone = d.Vary(d.Variant == 3 ? d.Colors.DarkStone * 1.15f : d.Colors.PaleStone, 0.05f);
            switch (d.Variant)
            {
                case 1:   // the stump of a fluted column
                    m.Paint(Dark(stone, 0.85f)).Block(V(0f, 0.06f, 0f), V(0.58f, 0.12f, 0.58f), 0.015f);
                    m.Paint(stone).Turn(V(0f, 0.12f, 0f), 12, 0.27f, 0f, 0.27f, 0.05f, 0.22f, 0.09f);
                    for (int i = 0; i < 10; i++)
                        m.Paint(d.Vary(stone, 0.03f)).Post(Round(i * 36f, 0.165f, 0.2f), V(0.085f, 0.64f, 0.085f), V(0f, i * 36f + 45f, 0f));
                    m.Paint(Dark(stone, 0.82f)).Turn(V(0f, 0.2f, 0f), 10, 0.165f, 0f, 0.165f, 0.64f);
                    m.Paint(stone).Turn(V(0f, 0.83f, 0f), 12, 0.2f, 0f, 0.27f, 0.06f, 0.27f, 0.1f).Block(V(0f, top - 0.035f, 0f), V(0.54f, 0.07f, 0.54f), 0.012f);
                    break;
                case 2:   // a wooden stand
                    Color wood = d.Vary(d.Colors.DarkWood);
                    m.Paint(d.Vary(d.Colors.Wood)).Block(V(0f, top - 0.02f, 0f), V(0.46f, 0.04f, 0.46f), 0.012f).Paint(wood).Box(V(0f, top - 0.075f, 0f), V(0.38f, 0.07f, 0.38f));
                    for (int i = 0; i < 4; i++)
                        m.Paint(wood).Turn(V((i % 2 - 0.5f) * 0.32f, 0f, (i / 2 - 0.5f) * 0.32f), 7, 0.026f, 0f, 0.034f, 0.05f, 0.02f, 0.12f, 0.034f, 0.4f, 0.022f, 0.7f, 0.036f, 0.8f, 0.036f, 0.92f);
                    Boards(d, V(0f, 0.3f, 0f), V(0.34f, 0.022f, 0.34f), 2, wood, Side.Z, 0.006f);
                    break;
                default:
                    Plinth(d, 0.5f, 0.5f, top, stone);
                    if (d.Variant == 4)
                    {   // a brass plate that says what stands on it
                        m.Paint(d.Colors.Brass, Metal).Box(V(0f, 0.56f, 0.236f), V(0.24f, 0.11f, 0.05f));
                        m.Paint(d.Colors.Ink);
                        for (int i = 0; i < 2; i++)
                            m.Box(V(0f, 0.58f - i * 0.035f, 0.263f), V(0.17f - i * 0.05f, 0.012f, 0.004f));
                    }
                    else
                    {
                        m.Paint(d.Colors.Gold, Metal);
                        Emblem(d, V(0f, 0.54f, 0.24f), 0.19f, d.Variant == 3 ? 3 : 1, 0.03f);
                    }
                    break;
            }
            d.Block(0.52f, top, 0.52f);
        }

        private static void Counter(PropDesign d)
        {
            PropMesh m = d.Into;
            const float top = 1.04f, w = 2.1f;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Vary(d.Colors.DarkWood);
            Boards(d, V(0f, top - 0.035f, 0f), V(w + 0.08f, 0.07f, 0.68f), 4, d.Vary(d.Variant == 2 ? d.Colors.DarkWood : d.Colors.PaleWood), Side.Z, 0.004f);
            switch (d.Variant)
            {
                case 1:   // boards over two barrels
                    for (int s = -1; s <= 1; s += 2)
                        Barrel(d, V(s * 0.68f, 0f, 0f), 0.31f, top - 0.07f, d.Vary(wood), d.Colors.Iron);
                    Crate(d, V(0f, 0f, -0.04f), 0.56f, 0.44f, 0.46f, d.Vary(d.Colors.PaleWood), 4f);
                    break;
                case 2:   // carved panels between posts
                    m.Paint(wood).Box(V(0f, 0.5f, 0.05f), V(w - 0.04f, 0.92f, 0.44f)).Paint(dark).Box(V(0f, 0.06f, 0.05f), V(w + 0.02f, 0.12f, 0.5f)).Box(V(0f, top - 0.1f, 0.05f), V(w + 0.02f, 0.07f, 0.5f));
                    for (int i = 0; i < 5; i++)
                        m.Paint(dark).Box(V((i - 2) * w * 0.243f, 0.52f, 0.275f), V(0.09f, 0.8f, 0.05f));
                    for (int i = 0; i < 4; i++)
                    {
                        float x = (i - 1.5f) * w * 0.243f;
                        m.Paint(d.Vary(wood, 0.05f)).Block(V(x, 0.52f, 0.272f), V(0.36f, 0.66f, 0.024f), 0.008f);
                        m.Paint(Light(wood, 0.14f));
                        Emblem(d, V(x, 0.52f, 0.288f), 0.24f, i % 2 == 0 ? 1 : 2, 0.014f);
                    }
                    break;
                default:   // upright planks, a rail for the feet
                    Boards(d, V(0f, 0.5f, 0.26f), V(w, 0.94f, 0.04f), 13, wood, Side.X, 0.008f);
                    for (int s = -1; s <= 1; s += 2)
                        Boards(d, V(s * (w * 0.5f - 0.02f), 0.5f, -0.02f), V(0.04f, 0.94f, 0.52f), 4, dark, Side.Z, 0.008f);
                    Boards(d, V(0f, 0.46f, -0.04f), V(w - 0.1f, 0.03f, 0.48f), 3, dark, Side.Z, 0.008f);
                    for (int i = 0; i < 4; i++)
                        Jug(d, V(-0.7f + i * 0.44f, 0.475f, -0.1f), 0.24f + 0.03f * (i % 2), d.Vary(d.Pick(d.Colors.Clay, d.Colors.Glaze)));
                    m.Paint(d.Colors.Brass, Metal).Rod(V(-w * 0.5f + 0.06f, 0.16f, 0.34f), V(w * 0.5f - 0.06f, 0.16f, 0.34f), 0.018f, null, 7);
                    for (int s = -1; s <= 1; s++)
                        m.Rod(V(s * 0.9f, 0.16f, 0.34f), V(s * 0.9f, 0.16f, 0.27f), 0.014f, null, 5);
                    break;
            }
            d.Block(2.14f, top, 0.66f);
        }

        // ------------------------------------------------------------------ worn places

        /// <summary>A cushion of small lumps that thin out towards the edge.</summary>
        private static void MossPatch(PropDesign d)
        {
            PropMesh m = d.Into;
            float r = 0.5f + 0.09f * d.Variant;
            m.Paint(Mix(d.Colors.Moss, d.Colors.DarkLeaf, 0.45f));
            Blot(d, V(0f, 0.005f, 0f), r, 13, 0.32f);
            m.Paint(d.Vary(d.Colors.Moss, 0.08f));
            Blot(d, V(-0.08f, 0.01f, 0.05f), r * 0.68f, 11, 0.3f);
            for (int i = 0; i < 4; i++)
            {
                m.Paint(d.Vary(d.Colors.Moss, 0.16f));
                Blot(d, Round(i * 90f + d.Variant * 31f, r * 0.82f, 0.007f), d.Dice.Between(0.1f, 0.18f), 7, 0.3f);
            }
            for (int i = 0; i < 9; i++)
            {
                void Cushion() => m.Paint(d.Vary(d.Colors.Moss, 0.2f)).Ball(Round(i * 137.5f, r * 0.72f * Mathf.Sqrt((i + 0.5f) / 9f), 0.002f), V(d.Dice.Between(0.05f, 0.11f), d.Dice.Between(0.012f, 0.026f), d.Dice.Between(0.05f, 0.1f)), 6, 3, 0f, 1f);
                if (d.Variant % 2 == 1 && i < 2)
                    Plant(d, "moss", Cushion);
                else
                    Cushion();
            }
        }

        private static void StrewnStraw(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(Dark(d.Colors.Straw, 0.72f));
            Blot(d, V(0f, 0.004f, 0f), 0.44f, 11, 0.35f);
            int stalks = 46 + 12 * d.Variant;
            for (int i = 0; i < stalks; i++)
            {
                Vector3 at = Round(i * 137.5f, 0.68f * Mathf.Sqrt((i + 0.5f) / stalks), 0.009f + (i % 4) * 0.004f);
                m.Paint(d.Vary(d.Colors.Straw, 0.22f)).Box(at, V(d.Dice.Between(0.14f, 0.27f), 0.004f, 0.011f), V(0f, d.Dice.Between(0f, 180f), 0f));
            }
        }

        private static void FallenLeaves(PropDesign d)
        {
            PropMesh m = d.Into;
            int leaves = 26 + 8 * d.Variant;
            for (int i = 0; i < leaves; i++)
            {
                Vector3 at = Round(i * 137.5f, 0.7f * Mathf.Sqrt((i + 0.5f) / leaves), 0.006f + (i % 4) * 0.004f);
                Color dry = d.Pick(d.Colors.Bread, d.Colors.Clay, d.Colors.Straw, d.Colors.Bark, d.Colors.Moss);
                float yaw = d.Dice.Between(0f, 360f), length = d.Dice.Between(0.055f, 0.09f);
                m.Paint(d.Vary(dry, 0.2f)).Push(at, V(0f, yaw, 0f));
                m.Polygon(new[] { V(0f, 0f, -length), V(length * 0.5f, 0.003f, -length * 0.2f), V(length * 0.34f, 0.002f, length * 0.5f), V(0f, 0.004f, length), V(-length * 0.34f, 0.002f, length * 0.5f), V(-length * 0.5f, 0.003f, -length * 0.2f) }, Vector3.up);
                m.Pop();
            }
        }

        /// <summary>A flat blot on a wall.</summary>
        private static void WallBlot(PropDesign d, Vector3 at, float width, float height, int corners = 11, float uneven = 0.28f)
        {
            var rim = new Vector3[corners];
            for (int i = 0; i < corners; i++)
            {
                float a = i * Mathf.PI * 2f / corners, r = d.Dice.Between(1f - uneven, 1f);
                rim[i] = at + V(Mathf.Sin(a) * width * 0.5f * r, Mathf.Cos(a) * height * 0.5f * r, 0f);
            }
            d.Into.Polygon(rim, Vector3.forward);
        }

        private static void WallMoss(PropDesign d)
        {
            PropMesh m = d.Into;
            // It climbs from the floor, streaks of damp above it.
            float high = 0.62f + 0.12f * (d.Variant % 3);
            m.Paint(Mix(d.Colors.DarkStone, d.Colors.DarkLeaf, 0.4f));
            for (int i = 0; i < 5; i++)
            {
                float x = -0.52f + i * 0.26f, h = high * d.Dice.Between(0.9f, 2f);
                m.Polygon(new[] { V(x - 0.08f, 0.01f, 0.004f + i * 0.0006f), V(x + 0.09f, 0.01f, 0.004f + i * 0.0006f), V(x + 0.05f, h * 0.7f, 0.004f + i * 0.0006f), V(x + 0.012f, h, 0.004f + i * 0.0006f), V(x - 0.04f, h * 0.76f, 0.004f + i * 0.0006f) }, Vector3.forward);
            }
            for (int i = 0; i < 6; i++)
            {
                m.Paint(d.Vary(d.Colors.Moss, 0.14f));
                WallBlot(d, V(-0.58f + i * 0.23f, high * d.Dice.Between(0.22f, 0.6f), 0.011f + i * 0.0025f), d.Dice.Between(0.22f, 0.4f), high * d.Dice.Between(0.45f, 0.8f), 9);
            }
            for (int i = 0; i < 12; i++)
                m.Paint(d.Vary(d.Colors.Moss, 0.2f)).Ball(V(d.Dice.Between(-0.62f, 0.62f), d.Dice.Between(0.04f, high * 0.8f), 0.02f), V(d.Dice.Between(0.03f, 0.07f), d.Dice.Between(0.03f, 0.06f), 0.02f), 6, 3);
            if (d.Variant == 3)
                for (int i = 0; i < 5; i++)
                {   // small ferns in the joints
                    Vector3 root = V(-0.5f + i * 0.24f, d.Dice.Between(0.2f, 0.9f), 0.01f);
                    for (int k = 0; k < 3; k++)
                        m.Paint(d.Vary(d.Colors.Leaf, 0.12f)).Leaf(root, root + V((k - 1) * 0.07f, 0.05f, 0.03f), 0.026f, 0.02f, 2);
                }
        }

        private static void BareBricks(PropDesign d)
        {
            PropMesh m = d.Into;
            // Mortar in the hole, bricks in it, the broken edge of the plaster round them.
            float w = 0.62f + 0.09f * (d.Variant % 4), h = 0.5f + 0.1f * (d.Variant % 3), y = 0.95f + 0.16f * (d.Variant % 3);
            Color brick = d.Variant % 2 == 0 ? Mix(d.Colors.Clay, d.Colors.Stone, 0.35f) : d.Colors.DarkStone;
            m.Paint(Mix(d.Colors.PaleStone, d.Colors.DarkStone, 0.45f));
            WallBlot(d, V(0f, y, 0.004f), w * 2.1f, h * 2.1f, 15, 0.16f);
            const float bw = 0.235f, bh = 0.095f;
            int rows = Mathf.CeilToInt(h * 2f / bh), columns = Mathf.CeilToInt(w * 2f / bw) + 1;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                {
                    float x = (c - (columns - 1) * 0.5f + (r % 2) * 0.5f - 0.25f) * bw, up = (r - (rows - 1) * 0.5f) * bh;
                    float far = (x * x) / (w * w) + (up * up) / (h * h);
                    if (far > d.Dice.Between(0.5f, 0.86f))
                        continue;
                    m.Paint(d.Vary(brick, 0.2f)).Box(V(x, y + up, 0.004f + d.Dice.Between(0.008f, 0.02f) * 0.5f), V(bw - 0.018f, bh - 0.016f, d.Dice.Between(0.016f, 0.036f)));
                }
            if (d.Variant > 2)
            {   // a crack that runs on from it
                m.Paint(d.Colors.Soot);
                Vector3 p = V(w * 0.7f, y + h * 0.55f, 0.006f);
                for (int i = 0; i < 4; i++)
                {
                    Vector3 q = p + V(d.Dice.Between(-0.02f, 0.09f), d.Dice.Between(0.08f, 0.15f), 0f);
                    Strip(m, p, q, 0.016f - i * 0.003f, 0.004f);
                    p = q;
                }
            }
        }
    }
}
