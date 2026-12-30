using UnityEngine;

namespace ProceduralDungeon
{
    // What people leave about where they live and work - and what is left of it later.
    public static partial class PropModels
    {
        private static void Household()
        {
            string g = "Household";
            Add(DungeonPrimitive.Wardrobe, "Wardrobe", g, 3, new PropBox(-0.68f, 0.68f, 0f, 2.24f, -0.33f, 0.62f, PropBody.Solid), Wardrobe);
            Add(DungeonPrimitive.Cupboard, "Cupboard", g, 3, Stands(1.5f, 0.56f, 2.1f), Cupboard);
            Add(DungeonPrimitive.FoldingScreen, "Folding Screen", g, 3, Stands(1.9f, 0.5f, 1.8f), FoldingScreen);
            Add(DungeonPrimitive.SpinningWheel, "Spinning Wheel", g, 2, Stands(1.3f, 0.66f, 1.3f), SpinningWheel);
            Add(DungeonPrimitive.Instruments, "Instruments", g, 4, Stands(1.0f, 0.8f, 1.56f), Instruments);
            Add(DungeonPrimitive.GameTable, "Game Table", g, 3, Stands(0.8f, 0.8f, 0.96f), GameTable);
            Add(DungeonPrimitive.Washtub, "Washtub", g, 2, Stands(1.0f, 0.9f, 0.96f), Washtub);
            Add(DungeonPrimitive.Ladder, "Ladder", g, 3, Stands(0.66f, 0.86f, 2.6f), LadderModel);
            Add(DungeonPrimitive.Broom, "Broom", g, 3, Stands(0.4f, 0.42f, 1.56f), Broom);
            Add(DungeonPrimitive.Bucket, "Bucket", g, 4, new PropBox(-0.22f, 0.34f, 0f, 0.52f, -0.2f, 0.2f, PropBody.Solid), BucketOnTheFloor);
            Add(DungeonPrimitive.RopeCoil, "Coil of Rope", g, 3, Lies(0.62f, 0.6f, 0.26f), RopeOnTheFloor);
            Add(DungeonPrimitive.Baskets, "Baskets", g, 4, Stands(0.84f, 0.76f, 0.66f), BasketsModel);
            Add(DungeonPrimitive.Firewood, "Firewood", g, 3, Stands(1.52f, 0.62f, 0.9f), Firewood);
            Add(DungeonPrimitive.HayBale, "Hay", g, 3, Stands(1.24f, 0.92f, 0.98f), HayBale);
            Add(DungeonPrimitive.Cushions, "Cushions", g, 3, Lies(1.2f, 1.1f, 0.36f), CushionsModel);

            g = "On the Wall";
            Add(DungeonPrimitive.WallSconce, "Candles on the Wall", g, 4, OnWall(0.6f, 1.2f, 2.2f, 0.05f, 0.32f), WallSconce);
            Add(DungeonPrimitive.WallShelf, "Shelf on the Wall", g, 4, OnWall(1.36f, 1.0f, 2.1f, 0.05f, 0.34f), WallShelf, books: true);
            Add(DungeonPrimitive.HuntingTrophy, "Hunting Trophy", g, 4, OnWall(1.2f, 1.3f, 2.7f, 0.05f, 0.62f), HuntingTrophy);

            g = "What Was Left";
            Add(DungeonPrimitive.BrokenCrate, "Broken Crate", g, 3, Lies(1.2f, 1.1f, 0.56f), BrokenCrate);
            Add(DungeonPrimitive.BrokenBarrel, "Broken Barrel", g, 3, Lies(1.24f, 1.24f, 0.54f), BrokenBarrel);
            Add(DungeonPrimitive.PotShards, "Broken Pots", g, 4, Lies(0.9f, 0.9f, 0.3f), PotShards);
            Add(DungeonPrimitive.LoosePapers, "Papers on the Floor", g, 4, new PropBox(-0.5f, 0.5f, 0f, 0.08f, -0.52f, 0.52f, PropBody.Cover), LoosePapers);
            Add(DungeonPrimitive.DroppedWeapons, "Dropped Weapons", g, 5, Lies(1.3f, 1.2f, 0.34f), DroppedWeapons);
            Add(DungeonPrimitive.BloodStain, "Blood", g, 4, Covers(1.6f, 1.6f), BloodStain);
        }

        // ------------------------------------------------------------------ furniture

        private static void Wardrobe(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Variant == 1 ? d.Colors.DarkWood : d.Colors.Wood);
            const float w = 1.2f, dep = 0.54f, h = 2.0f;
            bool open = d.Variant == 2;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(wood)).Box(V(s * (w * 0.5f - 0.02f), h * 0.5f + 0.04f, 0f), V(0.04f, h, dep));
            m.Paint(Dark(wood, 0.62f)).Box(V(0f, h * 0.5f + 0.04f, -dep * 0.5f + 0.015f), V(w - 0.06f, h - 0.06f, 0.03f));
            m.Paint(Dark(wood, 0.85f)).Box(V(0f, 0.08f, 0f), V(w, 0.16f, dep)).Block(V(0f, h + 0.07f, 0.01f), V(w + 0.1f, 0.07f, dep + 0.08f), 0.02f).Box(V(0f, h + 0.01f, 0f), V(w, 0.06f, dep));
            for (int s = -1; s <= 1; s += 2)
            {
                m.Push(V(s * (w * 0.5f - 0.03f), 0f, dep * 0.5f), V(0f, open ? s * (s > 0 ? 38f : 26f) : 0f, 0f));
                float at = -s * (w * 0.25f - 0.02f);
                m.Paint(d.Vary(wood, 0.05f)).Box(V(at, h * 0.5f + 0.08f, 0f), V(w * 0.5f - 0.05f, h - 0.18f, 0.035f));
                m.Paint(Dark(wood, 0.75f));
                for (int i = 0; i < 2; i++)
                    for (int k = -1; k <= 1; k += 2)
                    {   // the frames of the panels
                        float y = 0.6f + i * 0.92f;
                        m.Box(V(at + k * 0.2f, y, 0.02f), V(0.03f, 0.74f, 0.02f)).Box(V(at, y + k * 0.36f, 0.02f), V(0.43f, 0.03f, 0.02f));
                    }
                m.Paint(d.Colors.Brass, Metal).Ball(V(-s * (w * 0.5f - 0.1f), 1.04f, 0.035f), Vector3.one * 0.024f, 6, 4).Pop();
            }
            if (open)
            {   // clothes on a rail
                m.Paint(d.Colors.PaleWood).Rod(V(-w * 0.5f + 0.05f, 1.78f, 0f), V(w * 0.5f - 0.05f, 1.78f, 0f), 0.016f, null, 6);
                for (int i = 0; i < 6; i++)
                {
                    Color cloth = d.Vary(d.Pick(d.Colors.Cloth, d.Colors.DarkCloth, d.Colors.OtherCloth, d.Colors.Linen, d.Colors.Leather));
                    float x = -0.42f + i * 0.165f, l = d.Dice.Between(0.8f, 1.2f);
                    m.Paint(cloth);
                    Loft(m, V(x, 1.74f - l, 0f), 6, 0.055f, 0.2f, 0f, 0f, 0.045f, 0.18f, l * 0.6f, 0f, 0.05f, 0.2f, l * 0.92f, 0f, 0.015f, 0.05f, l, 0f);
                }
                m.Paint(d.Colors.Leather).Block(V(-0.3f, 0.23f, 0.04f), V(0.12f, 0.12f, 0.28f), 0.03f).Block(V(-0.14f, 0.23f, 0.04f), V(0.12f, 0.12f, 0.28f), 0.03f, V(0f, 8f, 0f));
            }
            else if (d.Variant == 1)
            {
                Crate(d, V(-0.3f, h + 0.105f, 0f), 0.4f, 0.1f, 0.34f, d.Colors.Wood);
            }
            d.Block(w + 0.02f, h + 0.1f, dep + 0.04f);
        }

        private static void Cupboard(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Variant == 2 ? d.Colors.DarkWood : d.Colors.Wood);
            const float w = 1.36f, h = 1.94f;
            // Below doors and drawers, above open boards with dishes.
            m.Paint(wood).Box(V(0f, 0.48f, 0f), V(w, 0.8f, 0.46f)).Paint(Dark(wood, 0.8f)).Box(V(0f, 0.04f, 0f), V(w - 0.04f, 0.08f, 0.42f)).Block(V(0f, 0.9f, 0.01f), V(w + 0.06f, 0.05f, 0.52f), 0.012f);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Vary(wood)).Box(V(s * w * 0.25f, 0.78f, 0.235f), V(w * 0.46f, 0.14f, 0.02f)).Box(V(s * w * 0.25f, 0.4f, 0.235f), V(w * 0.46f, 0.56f, 0.02f)).Paint(Dark(wood, 0.78f)).Box(V(s * w * 0.25f, 0.4f, 0.246f), V(w * 0.34f, 0.42f, 0.012f));
                m.Paint(d.Colors.Brass, Metal).Ball(V(s * w * 0.25f, 0.78f, 0.256f), Vector3.one * 0.02f, 6, 4).Ball(V(s * 0.07f, 0.44f, 0.256f), Vector3.one * 0.02f, 6, 4);
                m.Paint(d.Vary(wood)).Box(V(s * (w * 0.5f - 0.02f), 1.42f, -0.08f), V(0.04f, 1.0f, 0.28f));
            }
            m.Paint(Dark(wood, 0.62f)).Box(V(0f, 1.42f, -0.215f), V(w - 0.06f, 1.0f, 0.02f));
            m.Paint(Dark(wood, 0.85f)).Block(V(0f, h, -0.06f), V(w + 0.08f, 0.06f, 0.36f), 0.015f);
            for (int r = 0; r < 2; r++)
                m.Paint(d.Vary(wood)).Box(V(0f, 1.24f + r * 0.34f, -0.08f), V(w - 0.06f, 0.026f, 0.26f));
            for (int i = 0; i < 5; i++)
            {   // plates that lean at the back
                m.Push(V(-0.52f + i * 0.26f, 1.365f, -0.17f), V(78f, 0f, 0f));
                Dish(d, V(0f, -0.01f, 0f), 0.11f, d.Vary(d.Variant == 1 ? d.Colors.Glaze : d.Colors.Linen));
                m.Pop();
            }
            for (int i = 0; i < 6; i++)
                Mug(d, V(-0.52f + i * 0.21f, 1.594f, -0.06f), d.Vary(d.Pick(d.Colors.Clay, d.Colors.PaleWood, d.Colors.Glaze)), i * 50f, 0f);
            if (d.Variant != 2)
            {
                Jar(d, V(-0.5f, 0.925f, 0.04f), 0.24f, d.Vary(d.Colors.Clay), 0);
                Jar(d, V(-0.28f, 0.925f, 0.06f), 0.18f, d.Vary(d.Colors.Linen), 1);
                Loaves(d, V(0.36f, 0.925f, 0.06f), 2);
            }
            else
            {
                Bottle(d, V(-0.5f, 0.925f, 0.02f), 0.28f, d.Colors.Glass);
                Bottle(d, V(-0.38f, 0.925f, 0.07f), 0.24f, d.Colors.DarkLeaf);
                Candle(d, V(0.5f, 0.925f, 0.08f), 0.15f);
            }
            Basket(d, V(0.36f, h + 0.03f, -0.06f), 0.13f, 0.12f);
            d.Block(w, h, 0.5f);
        }

        private static void FoldingScreen(PropDesign d)
        {
            PropMesh m = d.Into;
            Color frame = d.Vary(d.Colors.DarkWood), cloth = d.Vary(d.Variant == 0 ? d.Colors.Linen : d.Variant == 1 ? d.Colors.Cloth : d.Colors.DarkCloth, 0.05f);
            const float w = 0.46f;
            Vector3 at = V(-0.86f, 0f, -0.1f);
            for (int i = 0; i < 4; i++)
            {
                float turn = i % 2 == 0 ? -24f : 24f;
                m.Push(at, V(0f, turn, 0f));
                for (int k = 0; k < 2; k++)
                    m.Paint(frame).Post(V(k * w, 0f, 0f), V(0.04f, 1.72f, 0.04f));
                m.Box(V(w * 0.5f, 1.68f, 0f), V(w, 0.05f, 0.035f)).Box(V(w * 0.5f, 0.14f, 0f), V(w, 0.05f, 0.035f)).Box(V(w * 0.5f, 0.56f, 0f), V(w, 0.035f, 0.03f));
                m.Paint(cloth).Box(V(w * 0.5f, 1.12f, 0f), V(w - 0.03f, 1.08f, 0.012f)).Paint(Dark(cloth, 0.8f)).Box(V(w * 0.5f, 0.35f, 0f), V(w - 0.03f, 0.38f, 0.014f));
                // A picture that runs over all panels: hills, a tree, the moon.
                for (int s = -1; s <= 1; s += 2)
                {
                    float z = s * 0.011f;
                    m.Paint(d.Variant == 0 ? d.Colors.DarkLeaf : d.Colors.Gold);
                    PlateAt(m, new[] { new Vector2(0.02f, 0.6f), new Vector2(0.02f, 0.72f + 0.08f * (i % 3)), new Vector2(w * 0.5f, 0.84f + 0.05f * (i % 2)), new Vector2(w - 0.02f, 0.72f + 0.08f * ((i + 1) % 3)), new Vector2(w - 0.02f, 0.6f) }, V(0f, 0f, z), 0.008f);
                    if (i == 1)
                        PlateAt(m.Paint(d.Colors.OtherFlower), Regular(12, 0.09f), V(w * 0.5f, 1.42f, z), 0.008f);
                    if (i == 2)
                    {
                        m.Paint(d.Colors.Bark).Box(V(w * 0.5f, 1.02f, z), V(0.03f, 0.4f, 0.008f), V(0f, 0f, 7f));
                        for (int k = 0; k < 6; k++)
                            PlateAt(m.Paint(d.Vary(d.Colors.Flower)), Regular(6, 0.05f), V(w * 0.5f, 1.26f, z * 1.4f) + Quaternion.Euler(0f, 0f, k * 60f) * V(0f, 0.08f, 0f), 0.006f);
                    }
                }
                m.Pop();
                at += Quaternion.Euler(0f, turn, 0f) * V(w, 0f, 0f);
            }
            d.Block(1.76f, 1.72f, 0.26f);
        }

        private static void SpinningWheel(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            m.Paint(wood).Block(V(0f, 0.4f, 0f), V(1.0f, 0.06f, 0.2f), 0.015f, V(0f, 0f, 9f));
            m.Paint(d.Colors.DarkWood).Rod(V(-0.4f, 0.32f, 0f), V(-0.5f, 0f, 0f), 0.026f, null, 6).Rod(V(0.36f, 0.44f, 0.06f), V(0.46f, 0f, 0.24f), 0.026f, null, 6).Rod(V(0.36f, 0.44f, -0.06f), V(0.46f, 0f, -0.24f), 0.026f, null, 6);
            for (int s = -1; s <= 1; s += 2)
                m.Rod(V(0.2f, 0.42f, s * 0.07f), V(0.2f, 0.88f, s * 0.05f), 0.02f, null, 6);
            PropPart wheel = d.Moving("Wheel", V(0.2f, 0.84f, 0f), V(0f, 0f, 24f));
            d.Draw(wheel, () =>
            {
                PropMesh a = d.Into;
                a.Paint(Dark(wood, 0.9f));
                Ring(a, Vector3.zero, 0.36f, 0.05f, V(90f, 0f, 0f), 16);
                for (int i = 0; i < 8; i++)
                    a.Push(default, V(0f, 0f, i * 45f)).Rod(V(0f, 0.04f, 0f), V(0f, 0.34f, 0f), 0.012f, null, 5).Pop();
                a.Push(default, V(90f, 0f, 0f)).Turn(V(0f, -0.05f, 0f), 8, 0.045f, 0f, 0.045f, 0.1f).Pop();
            });
            m.Paint(d.Colors.DarkWood).Rod(V(-0.36f, 0.34f, 0f), V(-0.4f, 0.66f, 0f), 0.024f, null, 6).Rod(V(-0.44f, 0.66f, -0.09f), V(-0.44f, 0.66f, 0.09f), 0.014f, null, 5);
            m.Paint(d.Colors.Linen).Rod(V(-0.44f, 0.66f, -0.05f), V(-0.44f, 0.66f, 0.05f), 0.04f, null, 8);
            m.Rod(V(-0.44f, 0.7f, 0f), V(0.2f, 1.215f, 0f), 0.003f, null, 3).Rod(V(-0.44f, 0.62f, 0f), V(0.2f, 0.465f, 0f), 0.003f, null, 3);
            m.Paint(d.Colors.DarkWood).Rod(V(-0.22f, 0.36f, 0f), V(-0.22f, 1.04f, 0f), 0.016f, null, 5).Paint(d.Vary(d.Variant == 0 ? d.Colors.Linen : d.Colors.OtherCloth)).Turn(V(-0.22f, 0.92f, 0f), 8, 0.03f, 0f, 0.09f, 0.08f, 0.08f, 0.18f, 0.02f, 0.3f);
            m.Paint(d.Colors.DarkWood).Box(V(0.08f, 0.06f, 0f), V(0.4f, 0.02f, 0.14f), V(0f, 0f, 8f)).Rod(V(0.2f, 0.08f, 0.03f), V(0.23f, 0.8f, 0.05f), 0.008f, null, 4);
            Basket(d, V(-0.36f, 0f, 0.18f), 0.12f, 0.13f);
            for (int i = 0; i < 4; i++)
                d.Thing("yarn", () => m.Paint(d.Pick(d.Colors.Linen, d.Colors.Cloth, d.Colors.OtherCloth)).Ball(V(-0.36f, 0.13f, 0.18f) + Round(i * 90f, 0.05f), Vector3.one * 0.05f, 7, 5));
            d.Block(V(0.05f, 0.5f, 0f), V(0.9f, 1.0f, 0.36f));
        }

        private static void Lute(PropDesign d, Vector3 at, Vector3 euler, float scale, Color wood, Color dark)
        {
            d.Thing("lute", () =>
            {
                PropMesh m = d.Into.Push(at, euler, scale);
                m.Paint(d.Vary(d.Colors.Wood));
                Loft(m, V(0f, -0.24f, -0.02f), 10, 0.03f, 0.01f, 0f, 0f, 0.14f, 0.06f, 0.06f, -0.03f, 0.17f, 0.08f, 0.17f, -0.04f, 0.12f, 0.06f, 0.33f, -0.03f, 0.035f, 0.02f, 0.46f, 0f);
                m.Paint(wood);
                PlateAt(m, new[] { new Vector2(-0.05f, -0.23f), new Vector2(0.05f, -0.23f), new Vector2(0.14f, -0.15f), new Vector2(0.16f, -0.05f), new Vector2(0.11f, 0.1f), new Vector2(0.03f, 0.22f), new Vector2(-0.03f, 0.22f), new Vector2(-0.11f, 0.1f), new Vector2(-0.16f, -0.05f), new Vector2(-0.14f, -0.15f) }, V(0f, 0f, 0.012f), 0.012f);
                m.Paint(d.Colors.Soot).Push(V(0f, -0.02f, 0.02f), V(90f, 0f, 0f)).Turn(Vector3.zero, 9, 0.045f, 0f, 0.045f, 0.002f).Pop();
                m.Paint(dark).Box(V(0f, 0.38f, 0.015f), V(0.045f, 0.36f, 0.024f)).Box(V(0f, 0.6f, -0.02f), V(0.055f, 0.14f, 0.02f), V(-28f, 0f, 0f)).Box(V(0f, -0.15f, 0.022f), V(0.1f, 0.016f, 0.014f));
                m.Paint(d.Colors.Linen);
                for (int i = 0; i < 4; i++)
                    m.Rod(V(-0.018f + i * 0.012f, -0.15f, 0.032f), V(-0.015f + i * 0.01f, 0.55f, 0.03f), 0.0014f, null, 3);
                m.Pop();
            });
        }

        private static void Instruments(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.PaleWood), dark = d.Vary(d.Colors.DarkWood);
            void Drum(Vector3 foot, float r, float h)
            {
                m.Paint(d.Vary(d.Colors.Cloth)).Turn(foot, 12, r, 0f, r, h).Paint(d.Colors.Linen).Turn(foot + V(0f, h, 0f), 12, r * 0.96f, 0f, r * 0.96f, 0.006f).Paint(dark).Hoop(foot, r * 1.03f, 0.03f, 0.03f, 12).Hoop(foot + V(0f, h - 0.03f, 0f), r * 1.03f, 0.03f, 0.03f, 12).Paint(d.Colors.Rope);
                for (int i = 0; i < 12; i++)
                    m.Rod(foot + Round(i * 30f, r * 1.03f, 0.03f), foot + Round(i * 30f + 15f, r * 1.03f, h - 0.03f), 0.005f, null, 3);
            }
            switch (d.Variant)
            {
                case 0:   // a harp
                {
                    Vector3[] neck = { V(-0.34f, 1.34f, 0f), V(-0.2f, 1.44f, 0f), V(0.0f, 1.34f, 0f), V(0.2f, 1.24f, 0f), V(0.36f, 1.3f, 0f) };
                    m.Paint(d.Colors.Gold, Metal).Path(neck, 0.04f, 0.032f, 6);
                    m.Path(new[] { V(-0.34f, 1.34f, 0f), V(-0.4f, 0.9f, 0f), V(-0.36f, 0.4f, 0f), V(-0.24f, 0.1f, 0f) }, 0.035f, 0.045f, 7);
                    m.Paint(d.Vary(d.Colors.Wood)).Rod(V(0.36f, 1.28f, 0f), V(-0.16f, 0.1f, 0f), 0.04f, 0.1f, 6);
                    m.Block(V(-0.2f, 0.05f, 0f), V(0.4f, 0.1f, 0.34f), 0.02f);
                    m.Paint(d.Colors.Linen);
                    for (int i = 0; i < 11; i++)
                    {
                        float t = i / 10f, k = t * 3.6f;
                        int n = Mathf.Min(3, (int)k);
                        m.Rod(Vector3.Lerp(neck[n], neck[n + 1], k - n), Vector3.Lerp(V(-0.12f, 0.22f, 0f), V(0.33f, 1.18f, 0f), t), 0.0025f, null, 3);
                    }
                    d.Block(0.8f, 1.4f, 0.32f);
                    return;
                }
                case 1:   // a lute on its stand, a drum
                    m.Paint(dark).Rod(V(-0.2f, 0f, 0.2f), V(-0.18f, 0.5f, -0.08f), 0.014f, null, 5).Rod(V(0.14f, 0f, 0.2f), V(0.02f, 0.5f, -0.08f), 0.014f, null, 5).Rod(V(-0.04f, 0f, -0.22f), V(-0.08f, 0.56f, -0.08f), 0.014f, null, 5).Rod(V(-0.2f, 0.16f, 0.14f), V(0.1f, 0.16f, 0.14f), 0.012f, null, 5);
                    Lute(d, V(-0.06f, 0.5f, 0.06f), V(-14f, 0f, 0f), 1.24f, wood, dark);
                    Drum(V(0.3f, 0f, -0.06f), 0.16f, 0.24f);
                    d.Block(V(0f, 0.5f, 0f), V(0.8f, 1.0f, 0.4f));
                    break;
                case 2:   // drums and a horn
                    Drum(V(-0.2f, 0f, -0.06f), 0.25f, 0.46f);
                    Drum(V(0.26f, 0f, 0.1f), 0.18f, 0.28f);
                    d.Thing("horn", () => m.Paint(d.Colors.Bone).Path(new[] { V(0.1f, 0.05f, 0.32f), V(-0.06f, 0.05f, 0.36f), V(-0.2f, 0.06f, 0.3f), V(-0.28f, 0.1f, 0.2f) }, 0.012f, 0.05f, 8));
                    m.Paint(d.Colors.PaleWood).Rod(V(-0.28f, 0.48f, 0.02f), V(-0.02f, 0.5f, -0.1f), 0.01f, null, 5).Rod(V(-0.3f, 0.48f, -0.12f), V(-0.06f, 0.5f, 0.06f), 0.01f, null, 5);
                    d.Block(0.8f, 0.46f, 0.56f);
                    break;
                default:   // a stand with notes, a stool with a flute
                    m.Paint(dark).Turn(V(-0.2f, 0f, -0.1f), 8, 0.18f, 0f, 0.18f, 0.04f, 0.05f, 0.07f).Rod(V(-0.2f, 0.06f, -0.1f), V(-0.2f, 1.1f, -0.1f), 0.02f, null, 6);
                    m.Push(V(-0.2f, 1.16f, -0.06f), V(-32f, 0f, 0f)).Paint(d.Vary(d.Colors.Wood)).Box(Vector3.zero, V(0.5f, 0.36f, 0.02f)).Box(V(0f, -0.18f, 0.03f), V(0.5f, 0.02f, 0.06f));
                    for (int s = -1; s <= 1; s += 2)
                        d.Fixed(() =>
                        {
                            m.Paint(d.Colors.Paper).Box(V(s * 0.115f, 0f, 0.014f), V(0.21f, 0.29f, 0.006f));
                            m.Paint(d.Colors.Ink);
                            for (int k = 0; k < 5; k++)
                                m.Box(V(s * 0.115f, 0.11f - k * 0.05f, 0.019f), V(0.17f, 0.003f, 0.003f)).Box(V(s * 0.115f - 0.06f + (k * 37 % 5) * 0.03f, 0.118f - k * 0.05f, 0.02f), V(0.012f, 0.016f, 0.003f));
                        });
                    m.Pop();
                    m.Push(V(0.28f, 0f, 0.1f));
                    Stool(d);
                    m.Pop();
                    d.Thing("flute", () => m.Paint(d.Colors.PaleWood).Rod(V(0.14f, 0.5f, 0.1f), V(0.42f, 0.5f, 0.14f), 0.012f, null, 7));
                    d.Solid.Clear();
                    d.Block(V(0f, 0.6f, 0f), V(0.8f, 1.2f, 0.4f));
                    break;
            }
        }

        private static void GameTable(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.DarkWood);
            m.Paint(wood).Turn(Vector3.zero, 8, 0.26f, 0f, 0.24f, 0.04f, 0.07f, 0.08f, 0.05f, 0.4f, 0.09f, 0.6f, 0.2f, 0.68f);
            m.Paint(d.Vary(d.Colors.Wood)).Block(V(0f, 0.71f, 0f), V(0.74f, 0.05f, 0.74f), 0.015f);
            const float y = 0.736f;
            if (d.Variant < 2)
            {   // a board of squares and its pieces
                Color light = d.Colors.PaleWood, dark = d.Vary(d.Colors.DarkWood * 0.7f);
                m.Paint(dark).Box(V(0f, y + 0.006f, 0f), V(0.56f, 0.012f, 0.56f));
                m.Paint(light);
                for (int i = 0; i < 8; i++)
                    for (int k = 0; k < 8; k++)
                        if ((i + k) % 2 == 0)
                            m.Quad(V(-0.24f + i * 0.06f, y + 0.0165f, -0.24f + k * 0.06f), V(-0.18f + i * 0.06f, y + 0.0165f, -0.24f + k * 0.06f), V(-0.18f + i * 0.06f, y + 0.0165f, -0.18f + k * 0.06f), V(-0.24f + i * 0.06f, y + 0.0165f, -0.18f + k * 0.06f), Vector3.up);
                for (int side = 0; side < 2; side++)
                {
                    Color c = side == 0 ? d.Colors.Bone : d.Colors.Soot * 2f;
                    for (int i = 0; i < 13; i++)
                    {
                        int file = (i * 5 + side * 3) % 8, rank = i < 7 ? 0 : i < 11 ? 1 : 2 + (i % 2);
                        if (side == 1)
                            rank = 7 - rank;
                        Vector3 p = V(-0.21f + file * 0.06f, y + 0.017f, -0.21f + rank * 0.06f);
                        float h = i < 7 ? 0.05f + 0.012f * (i % 4) : 0.036f;
                        m.Paint(d.Vary(c, 0.06f), Glossy).Turn(p, 6, 0.018f, 0f, 0.016f, 0.008f, 0.008f, 0.014f, 0.008f, h * 0.7f, 0.013f, h * 0.8f, 0.004f, h);
                    }
                }
                if (d.Variant == 1)
                    Goblet(d, V(0.32f, y, -0.3f), d.Colors.Brass, 0.12f);
            }
            else
            {   // dice, cards, money
                d.Thing("cards", () =>
                {
                    for (int i = 0; i < 9; i++)
                        m.Paint(d.Vary(d.Colors.Paper, 0.04f)).Box(V(d.Dice.Between(-0.24f, 0.24f), y + 0.003f + i * 0.0016f, d.Dice.Between(-0.24f, 0.24f)), V(0.06f, 0.002f, 0.09f), V(0f, i * 47f, 0f));
                });
                d.Thing("dice", () =>
                {
                    for (int i = 0; i < 3; i++)
                        m.Paint(d.Colors.Bone).Block(V(-0.05f + i * 0.05f, y + 0.032f, 0.02f * (i % 2)), Vector3.one * 0.028f, 0.004f, V(0f, i * 30f, 0f));
                });
                CoinStack(d, V(0.22f, y, 0.2f), 6);
                CoinStack(d, V(0.16f, y, 0.25f), 3, d.Colors.Silver);
                CoinStack(d, V(-0.24f, y, -0.22f), 8);
                Mug(d, V(-0.26f, y, 0.22f), d.Colors.PaleWood, 40f, 0.8f);
                Mug(d, V(0.27f, y, -0.2f), d.Colors.PaleWood, 200f, 0.8f);
            }
            d.Block(0.72f, 0.74f, 0.72f);
        }

        private static void Washtub(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            for (int i = 0; i < 16; i++)
            {
                float a = i * 22.5f, b = a + 22.5f;
                m.Paint(d.Vary(wood, 0.14f)).Quad(Round(a, 0.38f, 0f), Round(b, 0.38f, 0f), Round(b, 0.44f, 0.4f), Round(a, 0.44f, 0.4f), Round(a + 11f, 1f));
                m.Quad(Round(a, 0.35f, 0.04f), Round(b, 0.35f, 0.04f), Round(b, 0.41f, 0.4f), Round(a, 0.41f, 0.4f), -Round(a + 11f, 1f)).Quad(Round(a, 0.41f, 0.4f), Round(b, 0.41f, 0.4f), Round(b, 0.44f, 0.4f), Round(a, 0.44f, 0.4f), Vector3.up);
            }
            m.Paint(d.Colors.Iron, Metal).Hoop(V(0f, 0.06f, 0f), 0.405f, 0.035f, 0.02f, 16).Hoop(V(0f, 0.3f, 0f), 0.44f, 0.035f, 0.02f, 16);
            m.Paint(d.Colors.Water, Glossy);
            Disc(m, V(0f, 0.31f, 0f), 0.4f, 16);
            m.Paint(Color.Lerp(d.Colors.Linen, Color.white, 0.6f), Glossy);
            for (int i = 0; i < 16; i++)
            {
                float r = d.Dice.Between(0.03f, 0.075f);
                m.Ball(Round(i * 137.5f, 0.32f * Mathf.Sqrt(i / 16f), 0.31f), V(r, r * 0.8f, r), 6, 4, 0f, 1f);
            }
            // The washboard, a cloth over the rim.
            m.Push(V(0.06f, 0.24f, -0.12f), V(-24f, 8f, 0f)).Paint(d.Colors.PaleWood);
            for (int s = -1; s <= 1; s += 2)
                m.Box(V(s * 0.13f, 0.32f, 0f), V(0.035f, 0.72f, 0.03f));
            m.Box(V(0f, 0.66f, 0f), V(0.26f, 0.05f, 0.03f)).Paint(d.Colors.Steel, Metal);
            for (int i = 0; i < 11; i++)
                m.Rod(V(-0.12f, 0.12f + i * 0.045f, 0f), V(0.12f, 0.12f + i * 0.045f, 0f), 0.014f, null, 5);
            m.Pop();
            m.Paint(d.Vary(d.Variant == 0 ? d.Colors.Linen : d.Colors.Cloth)).Cloth(3, 5, (u, v) =>
            {
                float along = v * 0.62f;
                Vector3 p = along < 0.2f ? V(0f, 0.3f + along * 0.62f, 0.24f + along) : V(0f, 0.43f - (along - 0.2f), 0.455f + 0.02f * Mathf.Sin(u * 8f));
                return Quaternion.Euler(0f, (u - 0.5f) * 38f + 30f, 0f) * p;
            });
            if (d.Variant == 1)
                Bucket(d, V(-0.36f, 0f, 0.34f), 0.1f, 0.2f, wood);
            d.Block(0.86f, 0.42f, 0.86f);
        }

        private static void LadderModel(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Variant == 1 ? d.Colors.Bark : d.Colors.PaleWood);
            // Its back is the wall: it leans that way.
            m.Push(V(0f, 0f, 0.32f), V(-15f, 0f, d.Variant == 2 ? 3f : 0f));
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(wood)).Rod(V(s * 0.24f, 0f, 0f), V(s * 0.2f, 2.56f, 0f), 0.03f, 0.026f, 6);
            for (int i = 0; i < 8; i++)
            {
                if (d.Variant == 2 && i == 4)
                {   // broken
                    m.Paint(d.Vary(wood)).Rod(V(-0.23f, 0.26f + i * 0.29f, 0f), V(-0.06f, 0.2f + i * 0.29f, 0.03f), 0.018f, 0.01f, 5);
                    continue;
                }
                m.Paint(d.Vary(wood)).Rod(V(-0.24f, 0.26f + i * 0.29f, 0f), V(0.24f, 0.26f + i * 0.29f, 0f), 0.018f, null, 5);
                if (d.Variant == 1)
                    for (int s = -1; s <= 1; s += 2)
                        m.Paint(d.Colors.Rope).Ball(V(s * 0.225f, 0.26f + i * 0.29f, 0f), V(0.042f, 0.032f, 0.042f), 6, 3);
            }
            m.Pop();
            d.Block(V(0f, 1.2f, 0f), V(0.5f, 2.4f, 0.4f));
        }

        private static void Broom(PropDesign d)
        {
            d.Thing(d.Variant == 2 ? "mop" : "broom", () => SweepingThing(d, V(0f, 0f, 0.1f), V(-10f, 0f, d.Variant == 1 ? 6f : -4f), d.Variant == 2));
            if (d.Variant == 2)
                Bucket(d, V(0.06f, 0f, 0.08f), 0.1f, 0.18f, d.Colors.Wood);
        }

        private static void BucketOnTheFloor(PropDesign d)
        {
            Color wood = d.Vary(d.Variant == 3 ? d.Colors.Iron * 1.3f : d.Colors.Wood);
            if (d.Variant == 1)
            {   // knocked over
                Bucket(d, V(-0.14f, 0.15f, 0f), 0.15f, 0.3f, wood, null, 0f, V(0f, 0f, -90f));
                d.Into.Paint(Mix(d.Colors.Water, d.Colors.DarkStone, 0.4f), Glossy);
                Blot(d, V(0.04f, 0.004f, 0f), 0.16f, 9);
            }
            else
                Bucket(d, V(0f, 0f, 0f), 0.16f, 0.32f, wood, d.Variant == 0 ? d.Colors.Water : d.Variant == 2 ? d.Colors.Soot : d.Colors.Straw, 0.72f);
            d.Block(0.34f, 0.32f, 0.34f);
        }

        private static void RopeOnTheFloor(PropDesign d)
        {
            d.Thing("rope", () =>
            {
                RopeCoil(d, V(0f, 0f, 0f), 0.2f, 4 + d.Variant);
                PropMesh m = d.Into;
                m.Paint(d.Colors.Rope).Path(new[] { V(0.18f, 0.03f, 0.04f), V(0.24f, 0.02f, 0.14f), V(0.18f, 0.02f, 0.25f), V(0.06f, 0.02f, 0.27f) }, 0.018f, null, 5);
                if (d.Variant == 1)
                {   // a hook at its end
                    m.Paint(d.Colors.Iron, Metal);
                    for (int i = 0; i < 3; i++)
                        m.Path(new[] { V(0.05f, 0.03f, 0.27f), V(-0.04f, 0.03f, 0.27f), V(-0.1f, 0.03f, 0.27f) + Quaternion.Euler(i * 120f, 0f, 0f) * V(0f, 0.05f, 0f) * 0.9f, V(-0.05f, 0.05f, 0.27f) + Quaternion.Euler(i * 120f, 0f, 0f) * V(0f, 0.05f, 0f) }, 0.009f, 0.003f, 4);
                }
            });
        }

        private static void BasketsModel(PropDesign d)
        {
            PropMesh m = d.Into;
            Basket(d, V(-0.18f, 0f, -0.1f), 0.2f, 0.32f);
            Basket(d, V(0.2f, 0f, 0.04f), 0.17f, 0.22f, d.Variant % 2 == 0);
            if (d.Variant > 1)
                Basket(d, V(-0.12f, 0f, 0.24f), 0.12f, 0.14f);
            switch (d.Variant)
            {
                case 0:   // wool
                    for (int i = 0; i < 5; i++)
                        d.Thing("yarn", () => m.Paint(d.Vary(d.Pick(d.Colors.Cloth, d.Colors.Linen, d.Colors.OtherCloth, d.Colors.Trim))).Ball(V(-0.18f, 0.33f, -0.1f) + Round(i * 72f, 0.09f), Vector3.one * 0.075f, 8, 5));
                    break;
                case 1:   // apples
                    for (int i = 0; i < 10; i++)
                        d.Thing("apple", () => m.Paint(d.Vary(new Color(0.75f, 0.14f, 0.1f), 0.16f), Glossy).Ball(V(-0.18f, 0.32f, -0.1f) + Round(i * 137.5f, 0.13f * Mathf.Sqrt(i / 10f)), Vector3.one * 0.045f, 6, 4));
                    break;
                case 2:   // linen
                    for (int i = 0; i < 3; i++)
                        d.Thing("cloth", () => m.Paint(d.Vary(d.Colors.Linen)).Block(V(-0.18f, 0.32f + i * 0.045f, -0.1f), V(0.26f, 0.045f, 0.22f), 0.015f, V(0f, i * 14f, 0f)));
                    break;
                default:   // mushrooms and herbs
                    for (int i = 0; i < 7; i++)
                        d.Thing("wild_mushroom", () => Toadstool(d, V(-0.18f, 0.25f, -0.1f) + Round(i * 51f, 0.1f), 0.12f, 0.045f, d.Vary(d.Colors.Clay), d.Colors.Linen));
                    d.Thing("dried_herbs", () => Tuft(d, V(0.2f, 0.16f, 0.04f), 9, 0.22f, 0.12f, d.Colors.Leaf, 0.024f));
                    break;
            }
            d.Block(0.66f, 0.32f, 0.46f);
        }

        private static void Firewood(PropDesign d)
        {
            PropMesh m = d.Into;
            const float r = 0.072f;
            for (int row = 0; row < 5; row++)
                for (int i = 0; i < 8 - (row > 2 ? row - 2 : 0); i++)
                {
                    float x = (i - (7f - (row > 2 ? row - 2 : 0)) * 0.5f) * r * 2.02f, y = 0.06f + r + row * r * 1.8f, l = d.Dice.Between(0.44f, 0.52f);
                    void Log()
                    {
                        m.Push(V(x + (row % 2) * 0.02f, y, d.Dice.Between(-0.02f, 0.02f)), V(90f, 0f, 0f));
                        m.Paint(d.Vary(d.Colors.Bark, 0.18f)).Turn(V(0f, -l * 0.5f, 0f), 6, r, 0f, r, l);
                        m.Paint(d.Vary(d.Colors.PaleWood, 0.12f)).Turn(V(0f, l * 0.5f, 0f), 6, r * 0.88f, 0f, r * 0.88f, 0.004f).Turn(V(0f, -l * 0.5f - 0.004f, 0f), 6, r * 0.88f, 0f, r * 0.88f, 0.004f);
                        m.Pop();
                    }
                    // (The two upper rows lie loose, the others carry them - or the snow.)
                    if (row > 2 && d.Variant != 1)
                        d.Thing("firewood", Log);
                    else
                        Log();
                }
            for (int s = -1; s <= 1; s += 2)
                for (int z = -1; z <= 1; z += 2)
                    m.Paint(d.Colors.DarkWood).Post(V(s * 0.63f, 0f, z * 0.17f), V(0.05f, 0.76f, 0.05f), V(0f, 0f, -s * 3f));
            m.Box(V(0f, 0.03f, 0.17f), V(1.24f, 0.05f, 0.05f)).Box(V(0f, 0.03f, -0.17f), V(1.24f, 0.05f, 0.05f));
            if (d.Variant == 0)
                Axe(d, V(0.1f, 0.62f, 0.2f), V(-24f, 0f, -70f), 0.62f, false);
            else if (d.Variant == 1)
                m.Paint(d.Colors.Snow).Rock(V(0f, 0.8f, 0f), V(0.9f, 0.1f, 0.46f), 3);
            d.Block(1.24f, 0.74f, 0.52f);
        }

        private static void HayBale(PropDesign d)
        {
            PropMesh m = d.Into;
            Color hay = d.Colors.Straw;
            void Bale(Vector3 at, float yaw)
            {
                m.Push(at, V(0f, yaw, 0f)).Paint(d.Vary(hay, 0.08f)).Block(V(0f, 0.22f, 0f), V(0.9f, 0.42f, 0.5f), 0.04f).Paint(d.Colors.Rope);
                for (int s = -1; s <= 1; s += 2)
                    m.Box(V(s * 0.24f, 0.22f, 0f), V(0.014f, 0.434f, 0.514f));
                for (int i = 0; i < 34; i++)
                {
                    Vector3 side = i % 3 == 0 ? V(d.Dice.Between(-0.42f, 0.42f), 0.43f, d.Dice.Between(-0.22f, 0.22f)) : V(d.Dice.Between(-0.42f, 0.42f), d.Dice.Between(0.06f, 0.4f), i % 2 == 0 ? 0.25f : -0.25f);
                    Vector3 outwards = i % 3 == 0 ? Vector3.up : V(0f, 0f, Mathf.Sign(side.z));
                    m.Paint(d.Vary(hay, 0.24f)).Rod(side, side + outwards * 0.06f + V(d.Dice.Between(-0.12f, 0.12f), d.Dice.Between(-0.05f, 0.03f), 0f), 0.006f, 0.003f, 3);
                }
                m.Pop();
            }
            if (d.Variant == 2)
            {   // round
                m.Push(V(0f, 0.42f, -0.3f), V(90f, 0f, 0f)).Paint(d.Vary(hay)).Turn(Vector3.zero, 14, 0.38f, 0f, 0.42f, 0.03f, 0.42f, 0.57f, 0.38f, 0.6f);
                for (int i = 0; i < 4; i++)
                    m.Paint(Dark(hay, 0.8f)).Hoop(V(0f, 0.6f, 0f), 0.34f - i * 0.09f, 0.008f, 0.02f, 12);
                m.Paint(d.Colors.Rope).Hoop(V(0f, 0.16f, 0f), 0.426f, 0.014f, 0.01f, 14).Hoop(V(0f, 0.42f, 0f), 0.426f, 0.014f, 0.01f, 14).Pop();
            }
            else
            {
                Bale(Vector3.zero, 4f);
                if (d.Variant == 1)
                    Bale(V(0.06f, 0.43f, 0f), -14f);
                else
                {   // a fork in it
                    m.Paint(d.Colors.PaleWood).Rod(V(0.2f, 0.4f, 0.06f), V(0.42f, 0.94f, 0.2f), 0.014f, null, 6);
                }
            }
            for (int i = 0; i < 12; i++)
                m.Paint(d.Vary(hay, 0.2f)).Box(Round(i * 137.5f, d.Dice.Between(0.3f, 0.42f), 0.006f + 0.001f * i), V(0.2f, 0.006f, 0.008f), V(0f, i * 40f, 0f));
            d.Block(V(0f, d.Variant == 1 ? 0.43f : 0.24f, 0f), V(0.92f, d.Variant == 1 ? 0.86f : 0.46f, 0.6f));
        }

        private static void CushionsModel(PropDesign d)
        {
            PropMesh m = d.Into;
            Color[] cloths = { d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.Trim, d.Colors.DarkCloth };
            for (int i = 0; i < 5; i++)
            {
                Vector3 p = i == 0 ? V(0f, 0.08f, 0f) : Round(i * 90f + d.Variant * 30f, 0.34f, 0.08f);
                bool round = (i + d.Variant) % 3 == 0;
                Color c = d.Vary(cloths[(i + d.Variant) % 4]);
                m.Push(p + V(0f, i == 0 ? 0f : 0.02f * (i % 2), 0f), V(i == 0 ? 0f : -14f, i * 90f + d.Variant * 30f + 180f, 0f));
                if (round)
                    m.Paint(c).Turn(V(0f, -0.07f, 0f), 12, 0.14f, 0f, 0.21f, 0.05f, 0.21f, 0.09f, 0.13f, 0.14f).Paint(d.Colors.Gold).Ball(V(0f, 0.07f, 0f), V(0.025f, 0.012f, 0.025f), 6, 3);
                else
                {
                    m.Paint(c).Block(Vector3.zero, V(0.38f, 0.13f, 0.36f), 0.055f).Paint(d.Colors.Gold);
                    for (int s = -1; s <= 1; s += 2)
                        for (int k = -1; k <= 1; k += 2)
                            m.Turn(V(s * 0.19f, -0.03f, k * 0.18f), 5, 0.008f, 0f, 0.02f, 0.02f, 0.006f, 0.05f);
                }
                m.Pop();
            }
            if (d.Variant == 1)
                m.Paint(d.Colors.Leather).Block(V(0.02f, 0.012f, 0f), V(1.0f, 0.02f, 0.9f), 0.006f);
        }

        // ------------------------------------------------------------------ on the wall

        private static void WallSconce(PropDesign d)
        {
            PropMesh m = d.Into;
            Color metal = d.Variant % 2 == 0 ? d.Colors.Iron : d.Colors.Brass;
            m.Paint(metal, Metal);
            PlateAt(m, Scaled(Diamond, 0.16f, 0.34f), V(0f, 1.58f, -0.005f), 0.03f);
            int arms = d.Variant < 2 ? 1 : d.Variant == 2 ? 2 : 3;
            for (int i = 0; i < arms; i++)
            {
                float x = arms == 1 ? 0f : arms == 2 ? (i - 0.5f) * 0.34f : (i - 1f) * 0.2f, z = arms == 3 && i == 1 ? 0.22f : 0.17f, y = arms == 3 && i == 1 ? 1.72f : 1.62f;
                m.Paint(metal, Metal).Path(new[] { V(0f, 1.56f, 0.01f), V(x * 0.5f, 1.48f, z * 0.7f), V(x, 1.5f, z), V(x, y - 0.02f, z) }, 0.014f, 0.012f, 6).Turn(V(x, y - 0.03f, z), 9, 0.02f, 0f, 0.06f, 0.02f, 0.06f, 0.03f);
                Candle(d, V(x, y, z), 0.15f, 0.024f);
            }
            if (d.Variant == 1)
            {   // a mirror behind the flame
                m.Paint(metal, Metal);
                PlateAt(m, Regular(12, 0.2f), V(0f, 1.84f, 0.0f), 0.02f);
                m.Paint(Light(d.Colors.Silver, 0.3f), Metal);
                PlateAt(m, Regular(12, 0.165f), V(0f, 1.84f, 0.012f), 0.012f);
            }
            d.Burns(V(0f, 1.92f, 0.3f), 0.55f + 0.1f * arms, 5f);
        }

        private static void WallShelf(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Variant % 2 == 0 ? d.Colors.Wood : d.Colors.DarkWood);
            for (int r = 0; r < 2; r++)
            {
                float y = 1.26f + r * 0.42f, w = r == 0 ? 1.2f : 0.9f;
                m.Paint(d.Vary(wood)).Box(V(0f, y, 0.11f), V(w, 0.035f, 0.26f));
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(Dark(wood, 0.75f)).Path(new[] { V(s * (w * 0.5f - 0.12f), y - 0.17f, -0.01f), V(s * (w * 0.5f - 0.12f), y - 0.08f, 0.07f), V(s * (w * 0.5f - 0.12f), y - 0.015f, 0.2f) }, 0.018f, null, 4);
            }
            const float low = 1.279f, high = 1.699f;
            if (d.Variant < 2)
            {   // books, and something beside them
                d.Board(V(d.Variant == 0 ? -0.18f : 0.2f, low, 0.11f), 0.76f, 0.24f, 0.36f);
                d.Board(V(d.Variant == 0 ? 0.14f : -0.1f, high, 0.11f), 0.5f, 0.24f, 0.34f);
                d.Fill = 0.8f;
                float x = d.Variant == 0 ? 0.42f : -0.42f;
                if (d.Variant == 0)
                    Jar(d, V(x, low, 0.11f), 0.2f, d.Colors.Glaze, 0);
                else
                    Skull(d, V(x, low, 0.12f), V(0f, 14f, 0f));
                Candle(d, V(d.Variant == 0 ? -0.32f : 0.34f, high, 0.12f), 0.13f);
                d.Burns(V(0f, 2.0f, 0.4f), 0.3f, 3.5f);
            }
            else if (d.Variant == 2)
            {   // dishes
                for (int i = 0; i < 4; i++)
                {
                    m.Push(V(-0.42f + i * 0.28f, low + 0.125f, 0.03f), V(76f, 0f, 0f));
                    Dish(d, V(0f, -0.01f, 0f), 0.115f, d.Vary(i % 2 == 0 ? d.Colors.Glaze : d.Colors.Linen));
                    m.Pop();
                }
                for (int i = 0; i < 4; i++)
                    Mug(d, V(-0.32f + i * 0.21f, high, 0.12f), d.Vary(d.Pick(d.Colors.Clay, d.Colors.PaleWood)), i * 40f, 0f);
                for (int i = 0; i < 4; i++)
                {   // pans under it
                    d.Thing("pan", () =>
                    {
                        m.Paint(i % 2 == 0 ? d.Colors.Copper : d.Colors.Iron, Metal).Rod(V(-0.4f + i * 0.27f, 1.24f, 0.14f), V(-0.4f + i * 0.27f, 1.15f, 0.14f), 0.008f, null, 4);
                        m.Push(V(-0.4f + i * 0.27f, 1.08f, 0.12f), V(90f, 0f, 0f)).Turn(V(0f, -0.02f, 0f), 10, 0.07f, 0f, 0.08f, 0.04f, 0.07f, 0.04f, 0.062f, 0.01f).Pop();
                    });
                }
            }
            else
                for (int i = 0; i < 10; i++)
                {   // jars and bottles
                    Vector3 p = i < 6 ? V(-0.5f + i * 0.2f, low, 0.11f) : V(-0.33f + (i - 6) * 0.21f, high, 0.11f);
                    if (i % 3 == 1)
                        Bottle(d, p, d.Dice.Between(0.2f, 0.28f), d.Pick(d.Colors.Glass, d.Colors.DarkLeaf));
                    else
                        Jar(d, p, d.Dice.Between(0.13f, 0.22f), d.Vary(d.Pick(d.Colors.Clay, d.Colors.Linen, d.Colors.Glaze)), i % 2);
                }
        }

        private static void HuntingTrophy(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(d.Colors.DarkWood));
            PlateAt(m, new[] { new Vector2(-0.2f, 0.28f), new Vector2(0f, 0.34f), new Vector2(0.2f, 0.28f), new Vector2(0.24f, 0.02f), new Vector2(0.12f, -0.24f), new Vector2(0f, -0.32f), new Vector2(-0.12f, -0.24f), new Vector2(-0.24f, 0.02f) }, V(0f, 1.86f, -0.01f), 0.05f);
            m.Paint(d.Colors.Brass, Metal).Box(V(0f, 1.6f, 0.02f), V(0.12f, 0.035f, 0.01f));
            Vector3 c = V(0f, 1.88f, 0f);
            if (d.Variant == 3)
            {   // only antlers
                Skull(d, c + V(0f, -0.1f, 0.05f), V(8f, 0f, 0f), 1.2f, d.Colors.Bone, false);
                Antlers(d, c + V(0f, 0.1f, 0.08f), 1f);
                return;
            }
            Color fur = d.Variant == 0 ? new Color(0.44f, 0.29f, 0.17f) : d.Variant == 1 ? new Color(0.24f, 0.19f, 0.16f) : new Color(0.42f, 0.42f, 0.44f);
            m.Paint(d.Vary(fur, 0.05f)).Path(new[] { c + V(0f, -0.1f, 0f), c + V(0f, -0.06f, 0.16f), c + V(0f, 0.06f, 0.26f) }, 0.16f, 0.105f, 8);
            Vector3 h = c + V(0f, 0.1f, 0.3f);
            m.Push(h, V(14f, 0f, 0f));
            m.Paint(d.Vary(fur, 0.05f)).Ball(Vector3.zero, V(0.105f, 0.11f, 0.12f), 9, 6);
            float snout = d.Variant == 1 ? 0.24f : 0.2f;
            m.Path(new[] { V(0f, -0.02f, 0.05f), V(0f, -0.05f, snout * 0.7f), V(0f, -0.06f, snout) }, 0.085f, d.Variant == 1 ? 0.06f : 0.045f, 8);
            m.Paint(d.Colors.Soot).Ball(V(0f, -0.05f, snout + 0.01f), V(d.Variant == 1 ? 0.05f : 0.03f, 0.028f, 0.022f), 6, 4);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Colors.Soot, Glossy).Ball(V(s * 0.085f, 0.025f, 0.075f), Vector3.one * 0.018f, 6, 4);
                m.Paint(Dark(fur, 0.8f)).Leaf(V(s * 0.08f, 0.06f, -0.01f), V(s * (d.Variant == 0 ? 0.24f : 0.15f), d.Variant == 0 ? 0.09f : 0.2f, -0.04f), 0.075f, 0f, 2);
                if (d.Variant == 1)   // tusks
                    m.Paint(d.Colors.Bone).Path(new[] { V(s * 0.05f, -0.08f, 0.18f), V(s * 0.095f, -0.05f, 0.22f), V(s * 0.1f, 0.03f, 0.22f) }, 0.014f, 0.003f, 5);
                else if (d.Variant == 2)   // teeth
                    m.Paint(d.Colors.Bone).Rod(V(s * 0.03f, -0.09f, 0.18f), V(s * 0.03f, -0.14f, 0.185f), 0.009f, 0f, 4);
            }
            if (d.Variant == 0)
                Antlers(d, V(0f, 0.08f, -0.01f), 1f);
            m.Pop();
        }

        private static void Antlers(PropDesign d, Vector3 at, float scale)
        {
            PropMesh m = d.Into.Push(at, default, scale).Paint(Mix(d.Colors.Bone, d.Colors.Bark, 0.3f));
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3[] beam = { V(s * 0.04f, 0f, 0f), V(s * 0.18f, 0.14f, -0.05f), V(s * 0.34f, 0.3f, -0.04f), V(s * 0.38f, 0.5f, 0.02f), V(s * 0.32f, 0.66f, 0.06f) };
                m.Path(beam, 0.024f, 0.006f, 5);
                m.Path(new[] { beam[1], beam[1] + V(0f, 0.1f, 0.08f), beam[1] + V(-s * 0.02f, 0.2f, 0.1f) }, 0.014f, 0.003f, 4).Path(new[] { beam[2], beam[2] + V(s * 0.1f, 0.08f, 0.04f), beam[2] + V(s * 0.14f, 0.2f, 0.06f) }, 0.014f, 0.003f, 4).Path(new[] { beam[3], beam[3] + V(s * 0.08f, 0.08f, -0.02f), beam[3] + V(s * 0.1f, 0.18f, -0.02f) }, 0.011f, 0.003f, 4);
            }
            m.Pop();
        }

        // ------------------------------------------------------------------ what was left

        private static void BrokenCrate(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(Dark(wood, 0.8f)).Box(V(s * 0.24f, 0.03f, 0f), V(0.06f, 0.06f, 0.5f));
            Boards(d, V(0f, 0.075f, 0f), V(0.54f, 0.024f, 0.5f), 4, wood, Side.Z);
            m.Push(V(0f, 0.08f, -0.24f), V(-8f, 0f, 0f));
            Boards(d, V(0f, 0.2f, 0f), V(0.54f, 0.36f, 0.024f), 3, wood, Side.Y);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(Dark(wood, 0.8f)).Box(V(s * 0.25f, 0.22f, 0.025f), V(0.06f, 0.44f, 0.03f));
            m.Pop();
            for (int i = 0; i < 8; i++)
            {   // boards that flew
                Vector3 p = Round(i * 45f + d.Variant * 20f, d.Dice.Between(0.24f, 0.42f), 0.02f + 0.012f * (i % 3));
                m.Paint(d.Vary(wood, 0.18f)).Box(p, V(d.Dice.Between(0.2f, 0.4f), 0.02f, 0.085f), V(d.Dice.Between(-6f, 6f), i * 57f, d.Dice.Between(-7f, 7f)));
            }
            m.Paint(d.Colors.Iron, Metal);
            for (int i = 0; i < 5; i++)
                m.Rod(Round(i * 72f, 0.36f, 0.006f), Round(i * 72f + 6f, 0.4f, 0.006f), 0.004f, 0.001f, 3);
            if (d.Variant == 1)
                m.Paint(d.Colors.Straw).Rock(V(0f, 0.1f, 0f), V(0.4f, 0.14f, 0.38f), 2);
            else if (d.Variant == 2)
                for (int i = 0; i < 6; i++)
                    d.Thing("apple", () => m.Paint(d.Vary(new Color(0.72f, 0.2f, 0.12f), 0.2f), Glossy).Ball(Round(i * 60f + 20f, d.Dice.Between(0.1f, 0.4f), 0.04f), Vector3.one * 0.04f, 6, 4));
        }

        private static void BrokenBarrel(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            // The lower half still stands, the staves lie around.
            for (int i = 0; i < 12; i++)
            {
                float a = i * 30f, h = 0.22f + 0.3f * (((i * 5) % 7) / 7f);
                m.Push(Round(a, 0.23f, 0f), V(5f, a, 0f)).Paint(d.Vary(wood, 0.14f)).Post(Vector3.zero, V(0.118f, h, 0.026f), default, new Vector2(d.Dice.Between(0.3f, 1f), 1f)).Pop();
            }
            m.Paint(Dark(wood, 0.5f));
            Disc(m, V(0f, 0.03f, 0f), 0.22f, 12);
            m.Paint(d.Colors.Iron, Metal).Hoop(V(0f, 0.09f, 0f), 0.262f, 0.04f, 0.014f, 14);
            m.Push(V(0.3f, 0.05f, 0.26f), V(-12f, 0f, 8f)).Hoop(Vector3.zero, 0.24f, 0.036f, 0.012f, 14).Pop();
            for (int i = 0; i < 7; i++)
                m.Paint(d.Vary(wood, 0.16f)).Box(Round(i * 51f + d.Variant * 24f, d.Dice.Between(0.36f, 0.46f), 0.02f + 0.008f * (i % 3)), V(0.09f, 0.02f, d.Dice.Between(0.26f, 0.44f)), V(d.Dice.Between(-5f, 5f), i * 77f, 0f));
            if (d.Variant != 2)
            {
                m.Paint(d.Variant == 0 ? Mix(d.Colors.Wine, d.Colors.DarkStone, 0.35f) : Mix(d.Colors.Water, d.Colors.DarkStone, 0.4f), Glossy);
                Blot(d, V(0.1f, 0.004f, 0.1f), 0.44f, 12);
            }
            else
            {
                m.Paint(d.Colors.Bread * 0.9f).Rock(V(0.06f, 0.03f, 0.1f), V(0.7f, 0.12f, 0.64f), 4);   // grain
            }
        }

        private static void PotShards(PropDesign d)
        {
            PropMesh m = d.Into;
            Color clay = d.Vary(d.Variant % 2 == 0 ? d.Colors.Clay : d.Variant == 1 ? d.Colors.Glaze : d.Colors.DarkClay);
            // The foot of the pot, still whole.
            m.Paint(clay).Turn(V(-0.05f, 0f, 0f), 10, 0.09f, 0f, 0.16f, 0.09f, 0.18f, 0.17f, 0.165f, 0.16f, 0.14f, 0.06f);
            for (int i = 0; i < 5; i++)
                m.Paint(d.Vary(clay, 0.08f)).Push(V(-0.05f, 0.16f, 0f) + Round(i * 72f, 0.172f), V(4f, i * 72f, 0f)).Post(Vector3.zero, V(0.13f, 0.05f + 0.07f * (i % 3) / 2f, 0.02f), default, new Vector2(0.15f, 0.8f)).Pop();
            for (int i = 0; i < 13; i++)
            {
                float s = d.Dice.Between(0.05f, 0.13f);
                m.Push(Round(i * 137.5f, 0.2f + 0.18f * Mathf.Sqrt(i / 13f), 0.012f + s * 0.12f), V(d.Dice.Between(-24f, 24f), i * 50f, d.Dice.Between(-24f, 24f))).Paint(d.Vary(clay, 0.14f));
                m.Push(default, V(90f, 0f, 0f)).Plate(new[] { new Vector2(-s, -s * 0.6f), new Vector2(s * 0.7f, -s * 0.8f), new Vector2(s, s * 0.4f), new Vector2(-s * 0.2f, s) }, 0.014f).Pop().Pop();
            }
            if (d.Variant > 1)
            {   // what was in it
                if (d.Variant == 2)
                    Coins(d, V(0.14f, 0f, 0.1f), 0.24f, 11);
                else
                {
                    m.Paint(Mix(d.Colors.Soot, d.Colors.Stone, 0.5f)).Rock(V(0.08f, 0f, 0.08f), V(0.46f, 0.1f, 0.4f), 3);
                    LongBone(d, V(0.04f, 0.05f, 0.16f), V(0.24f, 0.04f, 0.04f), 0.01f);
                }
            }
        }

        private static void LoosePapers(PropDesign d)
        {
            for (int i = 0; i < 7 + d.Variant; i++)
                Sheet(d, Round(i * 137.5f, 0.38f * Mathf.Sqrt(i / 9f), 0.002f + i * 0.0045f), i * 73f, 0.17f, 0.24f, i % 4 != 3);
            if (d.Variant > 1)
                Roll(d, V(0.2f, 0.03f, -0.3f), 40f, 0.3f, 0.014f);
            if (d.Variant == 3)
                d.Thing("paper", () =>
                {   // the ink went over this one
                    Sheet(d, V(-0.2f, 0.05f, 0.12f), 12f, 0.24f, 0.3f);
                    d.Into.Paint(d.Colors.Ink, Glossy);
                    Blot(d, V(-0.2f, 0.074f, 0.12f), 0.1f, 9);
                });
        }

        private static void DroppedWeapons(PropDesign d)
        {
            PropMesh m = d.Into;
            Color steel = Mix(d.Colors.Steel, d.Colors.Rust, 0.25f);
            switch (d.Variant)
            {
                case 0:
                    Sword(d, V(-0.3f, 0.03f, -0.1f), V(90f, 40f, 0f), 0.8f, steel);
                    Shield(d, V(0.22f, 0.08f, -0.14f), V(-84f, 20f, 0f), 0.66f, 1);
                    break;
                case 1:
                    Axe(d, V(-0.4f, 0.03f, -0.24f), V(90f, 60f, 0f), 0.8f, true);
                    Helmet(d, V(0.28f, 0f, -0.16f), V(-24f, 50f, 40f), 1f, 1, steel);
                    break;
                case 2:   // arrows, a bow
                    m.Paint(d.Colors.Wood).Path(new[] { V(-0.5f, 0.02f, -0.24f), V(-0.24f, 0.02f, -0.02f), V(0.06f, 0.02f, 0.04f), V(0.36f, 0.02f, -0.02f), V(0.56f, 0.02f, -0.24f) }, 0.014f, null, 5).Paint(d.Colors.Linen).Rod(V(-0.5f, 0.02f, -0.24f), V(0.56f, 0.02f, -0.24f), 0.002f, null, 3);
                    for (int i = 0; i < 5; i++)
                        m.Paint(d.Colors.PaleWood).Rod(V(-0.3f + i * 0.1f, 0.012f + i * 0.004f, 0.1f), V(-0.4f + i * 0.17f, 0.012f + i * 0.004f, 0.5f), 0.006f, null, 4).Paint(d.Colors.Steel, Metal).Rod(V(-0.4f + i * 0.17f, 0.012f + i * 0.004f, 0.5f), V(-0.41f + i * 0.178f, 0.012f + i * 0.004f, 0.55f), 0.012f, 0f, 4);
                    break;
                case 3:   // a broken sword
                    Sword(d, V(-0.24f, 0.03f, 0.14f), V(90f, 110f, 0f), 0.36f, steel);
                    m.Paint(steel, Metal).Box(V(0.32f, 0.012f, -0.1f), V(0.05f, 0.012f, 0.34f), V(0f, 60f, 0f));
                    Mace(d, V(-0.4f, 0.05f, -0.3f), V(90f, 80f, 0f), 0.6f);
                    break;
                default:   // a spear and a kite shield
                    m.Push(V(0f, 0.026f, 0f), V(0f, 30f, 0f));
                    m.Paint(d.Colors.Wood).Rod(V(-0.5f, 0f, 0f), V(0.4f, 0f, 0f), 0.015f, null, 6).Paint(steel, Metal).Push(V(0.4f, 0f, 0f), V(0f, 0f, -90f)).Post(Vector3.zero, V(0.06f, 0.2f, 0.012f), default, new Vector2(0.06f, 0.6f)).Pop().Pop();
                    Shield(d, V(-0.06f, 0.1f, 0.24f), V(-82f, 150f, 0f), 0.6f, 0, d.Colors.DarkCloth);
                    break;
            }
        }

        private static void BloodStain(PropDesign d)
        {
            PropMesh m = d.Into;
            Color blood = Mix(d.Colors.Blood, d.Colors.Soot, 0.45f);
            m.Paint(blood);
            Blot(d, V(-0.12f, 0.004f, 0f), 0.4f, 14, 0.36f);
            m.Paint(Dark(blood, 0.75f), Glossy);
            Blot(d, V(-0.1f, 0.009f, 0.02f), 0.22f, 11, 0.3f);
            m.Paint(blood);
            for (int i = 0; i < 9; i++)
                Blot(d, Round(i * 137.5f, d.Dice.Between(0.46f, 0.68f), 0.004f), d.Dice.Between(0.018f, 0.055f), 7);
            if (d.Variant == 1)   // somebody was dragged away
                for (int i = 0; i < 3; i++)
                    m.Paint(blood).Box(V(0.44f, 0.005f + i * 0.004f, -0.14f + i * 0.12f), V(0.64f - i * 0.1f, 0.003f, 0.05f), V(0f, i * 5f - 4f, 0f));
            else if (d.Variant == 2)   // or walked
                for (int i = 0; i < 4; i++)
                    m.Paint(blood).Push(V(0.24f + i * 0.15f, 0.006f, (i % 2 - 0.5f) * 0.17f), V(0f, 90f, 0f)).Turn(V(0f, 0f, 0.04f), 7, 0.036f, 0f, 0.036f, 0.002f).Turn(V(0f, 0f, -0.045f), 7, 0.028f, 0f, 0.028f, 0.002f).Pop();
        }
    }
}
