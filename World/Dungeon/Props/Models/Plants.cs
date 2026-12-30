using UnityEngine;

namespace ProceduralDungeon
{
    // Gardens, overgrown ruins, mushroom caves, hives and what lives in a dragon's den.
    public static partial class PropModels
    {
        private static void Plants()
        {
            string g = "Plants";
            Add(DungeonPrimitive.HerbPatch, "Healing Herbs", g, 3, Lies(0.96f, 0.96f, 0.46f), HerbPatch);
            Add(DungeonPrimitive.RareHerb, "Rare Herb", g, 3, Stands(0.7f, 0.7f, 0.76f), RareHerb);
            Add(DungeonPrimitive.PoisonPlant, "Poisonous Plant", g, 3, Lies(1.1f, 1.1f, 1.02f), PoisonPlant);
            Add(DungeonPrimitive.Planter, "Planter", g, 4, Stands(1.66f, 0.8f, 1.24f), Planter);
            Add(DungeonPrimitive.Vines, "Vines", g, 4, OnWall(1.6f, 0f, 2.5f, 0.04f, 0.2f), Vines);
            Add(DungeonPrimitive.VineCurtain, "Hanging Vines", g, 4, Hangs(1.6f, 0.5f, 1.9f, 5f), VineCurtain, true);
            Add(DungeonPrimitive.HangingRoots, "Hanging Roots", g, 3, Hangs(1.2f, 1.16f, 2.1f, 5f), HangingRoots, true);
            Add(DungeonPrimitive.GiantRoot, "Giant Root", g, 3, Stands(1.7f, 1.7f, 5f), GiantRoot, true);
            Add(DungeonPrimitive.Ferns, "Ferns", g, 3, Lies(1.24f, 1.24f, 0.62f), Ferns);
            Add(DungeonPrimitive.WildFlowers, "Wild Flowers", g, 4, Lies(1.1f, 1.1f, 0.5f), WildFlowers);
            Add(DungeonPrimitive.TallGrass, "Tall Grass", g, 3, Lies(1.1f, 1.1f, 0.62f), TallGrass);
            Add(DungeonPrimitive.Bush, "Bush", g, 4, Stands(1.3f, 1.2f, 1.06f), BushModel);
            Add(DungeonPrimitive.YoungTree, "Young Tree", g, 4, new PropBox(-0.78f, 0.94f, 0f, 2.8f, -0.84f, 0.82f, PropBody.Solid), YoungTree);
            Add(DungeonPrimitive.FallenLog, "Fallen Log", g, 3, new PropBox(-0.68f, 0.56f, 0f, 0.8f, -1.22f, 1.22f, PropBody.Solid), FallenLog);
            Add(DungeonPrimitive.TreeStump, "Tree Stump", g, 3, Stands(1.24f, 1.24f, 1.0f), TreeStump);

            g = "Fungus and Hive";
            Add(DungeonPrimitive.Mushroom, "Glowing Mushrooms", g, 4, Lies(0.9f, 0.8f, 0.62f), Mushrooms);
            Add(DungeonPrimitive.Fungus, "Giant Mushrooms", g, 4, Stands(1.7f, 1.6f, 2.8f), Fungus);
            Add(DungeonPrimitive.ShelfFungus, "Shelf Fungus", g, 3, OnWall(1.2f, 0.56f, 2.0f, 0.06f, 0.42f), ShelfFungus);
            Add(DungeonPrimitive.SporePod, "Spore Pod", g, 3, Stands(1.1f, 1.1f, 1.3f), SporePod);
            Add(DungeonPrimitive.Tendrils, "Tendrils", g, 3, Hangs(1.1f, 1.04f, 2.1f, 5f), Tendrils, true);
            Add(DungeonPrimitive.Cocoon, "Cocoon", g, 3, Stands(1.1f, 1.0f, 2.0f), Cocoon);
            Add(DungeonPrimitive.EggSac, "Egg Sacs", g, 4, Stands(1.2f, 1.16f, 0.86f), EggSac);
            Add(DungeonPrimitive.Nest, "Nest", g, 3, Stands(2.1f, 2.1f, 0.9f), Nest);
            Add(DungeonPrimitive.SlimePool, "Slime", g, 3, Lies(1.56f, 1.56f, 0.24f), SlimePool);
            Add(DungeonPrimitive.Polyps, "Polyps", g, 3, Stands(1.1f, 1.0f, 0.86f), Polyps);
            Add(DungeonPrimitive.Honeycomb, "Honeycomb", g, 3, OnWall(1.5f, 0.36f, 2.4f, 0.06f, 0.34f), Honeycomb);

            g = "Dragon's Den";
            Add(DungeonPrimitive.GoldPile, "Pile of Gold", g, 4, Lies(2.1f, 1.96f, 1.16f), GoldPile);
            Add(DungeonPrimitive.TreasureHeap, "Treasure", g, 3, Stands(1.9f, 1.7f, 1.2f), TreasureHeap);
            Add(DungeonPrimitive.DragonBones, "Dragon Bones", g, 3, new PropBox(-0.7f, 1.1f, 0f, 1.56f, -2.06f, 3.1f, PropBody.Solid), DragonBones);
            Add(DungeonPrimitive.DragonSkull, "Dragon Skull", g, 2, new PropBox(-0.76f, 0.76f, 0f, 1.32f, -1.2f, 1.2f, PropBody.Solid), DragonSkull);
            Add(DungeonPrimitive.DragonEggs, "Dragon Eggs", g, 4, Stands(1.6f, 1.6f, 1.0f), DragonEggs);
            Add(DungeonPrimitive.MeltedArmor, "Melted Armour", g, 3, Lies(1.1f, 1.16f, 0.6f), MeltedArmor);
            Add(DungeonPrimitive.ScorchMarks, "Scorch Marks", g, 3, Covers(1.92f, 1.92f), ScorchMarks);
            Add(DungeonPrimitive.ClawMarks, "Claw Marks", g, 3, OnWall(1.06f, 0.96f, 2.18f, 0.05f, 0.04f), ClawMarks);
            Add(DungeonPrimitive.AshHeap, "Heap of Ash", g, 3, Lies(1.4f, 1.2f, 0.44f), AshHeap);
        }

        // ------------------------------------------------------------------ herbs and gardens

        private static void HerbPatch(PropDesign d)
        {
            d.Into.Paint(d.Colors.Soil);
            Blot(d, V(0f, 0.006f, 0f), 0.4f, 10);
            Color bloom = d.Variant == 0 ? d.Colors.OtherFlower : d.Variant == 1 ? d.Colors.Linen : d.Colors.Flower;
            for (int i = 0; i < 9; i++)
            {
                Vector3 p = Round(i * 137.5f, 0.32f * Mathf.Sqrt(i / 9f));
                void Herb()
                {
                    Tuft(d, p, 5, d.Dice.Between(0.14f, 0.24f), 0.07f, d.Pick(d.Colors.Leaf, d.Colors.Moss), 0.03f);
                    Flower(d, p + V(0.02f, 0f, 0.02f), d.Dice.Between(0.22f, 0.36f), d.Vary(bloom, 0.08f), d.Colors.OtherFlower, 0f, 0.055f);
                }
                // (Every second one is ripe.)
                if (i % 2 == 0)
                    Plant(d, "healing_herb", Herb);
                else
                    Tuft(d, p, 6, d.Dice.Between(0.12f, 0.2f), 0.08f, d.Pick(d.Colors.Leaf, d.Colors.Moss), 0.03f);
            }
        }

        private static void RareHerb(PropDesign d)
        {
            Color bloom = d.LightOr(d.Variant == 0 ? new Color(0.4f, 0.75f, 1f) : d.Variant == 1 ? new Color(1f, 0.85f, 0.3f) : new Color(0.95f, 0.5f, 1f));
            PropMesh m = d.Into;
            m.Paint(d.Colors.Soil).Rock(V(0f, 0.01f, 0f), V(0.6f, 0.14f, 0.6f), d.Variant);
            for (int i = 0; i < 7; i++)
                m.Paint(d.Vary(d.Colors.DarkLeaf, 0.14f)).Leaf(V(0f, 0.05f, 0f), Round(i * 51f, 0.32f, 0.16f), 0.11f, 0.06f);
            Plant(d, "rare_herb", () =>
            {
                for (int i = 0; i < 4; i++)
                {
                    Vector3 top = Round(i * 90f + 20f, i == 0 ? 0.02f : 0.17f, i == 0 ? 0.68f : d.Dice.Between(0.44f, 0.58f));
                    m.Paint(d.Colors.Leaf).Path(new[] { V(0f, 0.04f, 0f), top * 0.5f + V(0f, 0.08f, 0f), top }, 0.012f, 0.008f, 4);
                    m.Shine(bloom, 1.5f);
                    for (int k = 0; k < 6; k++)
                        m.Leaf(top, top + Round(k * 60f + i * 20f, 0.075f, 0.05f), 0.05f, 0.01f, 2);
                    m.Shine(Light(bloom, 0.5f), 3f).Ball(top + V(0f, 0.02f, 0f), Vector3.one * 0.022f, 5, 3);
                }
            });
            d.Shines(V(0f, 0.85f, 0f), bloom, 0.55f, 3.5f);
            d.Block(0.56f, 0.5f, 0.56f);
        }

        private static void PoisonPlant(PropDesign d)
        {
            PropMesh m = d.Into;
            Color skin = d.Variant == 1 ? new Color(0.32f, 0.42f, 0.1f) : new Color(0.38f, 0.12f, 0.42f), ooze = d.LightOr(d.Colors.Poison);
            m.Paint(d.Vary(d.Colors.Soil)).Rock(V(0f, 0.0f, 0f), V(0.8f, 0.2f, 0.8f), d.Variant);
            m.Paint(d.Vary(skin)).Turn(V(0f, 0.05f, 0f), 9, 0.16f, 0f, 0.27f, 0.16f, 0.25f, 0.4f, 0.13f, 0.56f, 0.19f, 0.66f, 0.14f, 0.62f);
            m.Shine(ooze, 1.9f);
            Disc(m, V(0f, 0.68f, 0f), 0.145f, 9);
            m.Paint(Light(d.Colors.Bone, 0.1f));
            for (int i = 0; i < 9; i++)   // teeth around the mouth
                m.Rod(Round(i * 40f, 0.18f, 0.7f), Round(i * 40f, 0.12f, 0.82f), 0.014f, 0f, 4);
            for (int i = 0; i < 7; i++)
            {
                float a = i * 51.4f + 10f, l = d.Dice.Between(0.4f, 0.52f);
                m.Paint(d.Vary(i % 2 == 0 ? d.Colors.DarkLeaf : Mix(skin, d.Colors.Leaf, 0.6f), 0.12f)).Leaf(Round(a, 0.14f, 0.08f), Round(a, l, 0.2f), 0.17f, -0.14f, 4);
                if (i % 2 == 0)
                {   // feelers with drops
                    Vector3 tip = Round(a + 20f, d.Dice.Between(0.34f, 0.44f), d.Dice.Between(0.62f, 0.94f));
                    Plant(d, "poison_bloom", () =>
                    {
                        m.Paint(d.Vary(skin)).Path(new[] { Round(a + 20f, 0.18f, 0.3f), Round(a + 20f, 0.36f, 0.46f), tip }, 0.02f, 0.01f, 5);
                        m.Shine(ooze, 2.4f).Ball(tip, Vector3.one * 0.04f, 6, 4);
                    });
                }
            }
            for (int i = 0; i < 8; i++)
                m.Shine(ooze, 1.5f).Ball(Round(i * 45f + 12f, 0.255f, 0.26f + (i % 3) * 0.09f), Vector3.one * 0.026f, 5, 3);
            d.Shines(V(0f, 1f, 0f), ooze, 0.6f, 4f);
        }

        private static void Planter(PropDesign d)
        {
            PropMesh m = d.Into;
            bool wood = d.Variant % 2 == 1;
            if (wood)
            {
                Boards(d, V(0f, 0.28f, 0.33f), V(1.56f, 0.46f, 0.04f), 3, d.Colors.Wood, Side.Y);
                Boards(d, V(0f, 0.28f, -0.33f), V(1.56f, 0.46f, 0.04f), 3, d.Colors.Wood, Side.Y);
                for (int s = -1; s <= 1; s += 2)
                {
                    Boards(d, V(s * 0.78f, 0.28f, 0f), V(0.04f, 0.46f, 0.66f), 3, d.Colors.Wood, Side.Y);
                    for (int k = -1; k <= 1; k += 2)
                        m.Paint(d.Colors.DarkWood).Post(V(s * 0.78f, 0f, k * 0.33f), V(0.09f, 0.56f, 0.09f));
                }
            }
            else
            {
                Color stone = d.Vary(d.Colors.PaleStone, 0.06f);
                m.Paint(Dark(stone, 0.8f)).Block(V(0f, 0.05f, 0f), V(1.62f, 0.1f, 0.76f), 0.02f).Paint(stone).Box(V(0f, 0.28f, 0f), V(1.48f, 0.38f, 0.62f));
                m.Paint(Light(stone, 0.05f));
                for (int s = -1; s <= 1; s += 2)
                    m.Box(V(0f, 0.5f, s * 0.33f), V(1.6f, 0.08f, 0.08f)).Box(V(s * 0.76f, 0.5f, 0f), V(0.08f, 0.08f, 0.6f));
                m.Paint(Dark(stone, 0.7f));
                for (int i = 0; i < 3; i++)
                    PlateAt(m, Scaled(Diamond, 0.24f, 0.24f), V(-0.48f + i * 0.48f, 0.28f, 0.313f), 0.01f);
            }
            m.Paint(d.Colors.Soil).Box(V(0f, 0.47f, 0f), V(1.46f, 0.04f, 0.6f));
            const float y = 0.48f;
            switch (d.Variant)
            {
                case 0:
                    Bush(d, V(-0.48f, y, 0f), 0.44f, 0.5f, d.Colors.Leaf, 4);
                    Bush(d, V(0.02f, y, 0f), 0.4f, 0.64f, d.Colors.DarkLeaf, 4);
                    Bush(d, V(0.5f, y, 0f), 0.44f, 0.48f, d.Colors.Leaf, 4);
                    for (int i = 0; i < 3; i++)
                    {
                        Color petals = d.Pick(d.Colors.Flower, d.Colors.OtherFlower);
                        Plant(d, FlowerOf(petals), () =>
                        {
                            for (int k = 0; k < 3; k++)
                                m.Paint(d.Vary(petals)).Ball(V(-0.48f + i * 0.48f + (k - 1) * 0.1f, y + d.Dice.Between(0.2f, 0.46f), d.Dice.Between(0.14f, 0.2f)), Vector3.one * 0.03f, 5, 3);
                        });
                    }
                    break;
                case 1:
                    for (int i = 0; i < 11; i++)
                    {
                        Vector3 p = V(-0.64f + i * 0.128f, y, d.Dice.Between(-0.16f, 0.16f));
                        Color petals = d.Pick(d.Colors.Flower, d.Colors.OtherFlower, d.Colors.Linen);
                        void Bloom()
                        {
                            Tuft(d, p, 4, 0.26f, 0.06f, d.Colors.Leaf, 0.03f);
                            Flower(d, p, d.Dice.Between(0.3f, 0.52f), petals, null, 0f, 0.07f);
                        }
                        if (i % 3 == 1)
                            Plant(d, FlowerOf(petals), Bloom);
                        else
                            Bloom();
                    }
                    break;
                case 2:
                    for (int i = 0; i < 3; i++)
                        Fern(d, V(-0.48f + i * 0.48f, y, 0f), 8, 0.34f, d.Vary(d.Colors.Leaf, 0.1f));
                    for (int i = 0; i < 2; i++)
                        Vine(d, new[] { V(-0.24f + i * 0.5f, y + 0.02f, 0.26f), V(-0.2f + i * 0.5f, y + 0.06f, 0.4f), V(-0.16f + i * 0.46f, 0.3f, 0.4f), V(-0.24f + i * 0.5f, 0.08f, 0.38f) }, V(0f, 0f, 1f), d.Colors.DarkLeaf, 0.07f);
                    break;
                default:   // vegetables: cabbages and carrots
                    for (int i = 0; i < 3; i++)
                    {
                        Vector3 p = V(-0.5f + i * 0.3f, y, 0.04f);
                        Plant(d, "cabbage", () => Cabbage(d, p));
                    }
                    for (int i = 0; i < 5; i++)
                    {
                        Vector3 p = V(0.32f + i * 0.09f, y, (i % 2 - 0.5f) * 0.24f);
                        Plant(d, "carrot", () =>
                        {
                            m.Paint(d.Colors.Fire * 0.9f).Turn(p + V(0f, -0.02f, 0f), 6, 0.03f, 0f, 0.026f, 0.05f);
                            Tuft(d, p + V(0f, 0.03f, 0f), 6, 0.22f, 0.05f, d.Colors.Leaf, 0.014f);
                        });
                    }
                    break;
            }
            d.Block(1.6f, 0.8f, 0.72f);
        }

        private static void Cabbage(PropDesign d, Vector3 foot)
        {
            d.Into.Paint(Light(d.Colors.Leaf, 0.2f)).Ball(foot + V(0f, 0.09f, 0f), Vector3.one * 0.1f, 7, 4);
            for (int k = 0; k < 6; k++)
                d.Into.Paint(d.Vary(d.Colors.Leaf)).Leaf(foot, foot + Round(k * 60f, 0.15f, 0.12f), 0.13f, -0.04f, 2);
        }

        private static void Vines(PropDesign d)
        {
            Color leaf = d.Variant == 1 ? d.Colors.DarkLeaf : d.Colors.Leaf;
            int count = 5 + d.Variant % 2;
            for (int i = 0; i < count; i++)
            {
                float x = Mathf.Lerp(-0.56f, 0.56f, i / (count - 1f)), top = d.Dice.Between(1.5f, 2.36f);
                bool down = d.Variant > 1;   // from above, or up from the ground
                var way = new Vector3[7];
                for (int k = 0; k < 7; k++)
                {
                    float t = k / 6f, y = down ? 2.4f - t * d.Dice.Between(0.98f, 1.02f) * (top - 0.3f) : t * top;
                    way[k] = V(x + Mathf.Sin(t * 5f + i * 2f) * 0.1f, y, 0.02f + 0.02f * Mathf.Sin(t * 9f + i));
                }
                Vine(d, way, V(0f, 0f, 1f), leaf, d.Dice.Between(0.1f, 0.14f), 0.12f, 0.014f);
            }
            if (d.Variant == 3)
                for (int i = 0; i < 9; i++)
                {
                    Vector3 p = V(d.Dice.Between(-0.6f, 0.6f), d.Dice.Between(0.9f, 2.2f), 0.09f);
                    d.Into.Paint(d.Vary(d.Pick(d.Colors.Flower, d.Colors.Linen)));
                    PlateAt(d.Into, Regular(5, 0.06f, i * 20f), p, 0.012f, V(-14f, 0f, 0f));
                    d.Into.Paint(d.Colors.OtherFlower).Ball(p + V(0f, 0f, 0.012f), Vector3.one * 0.018f, 5, 2);
                }
        }

        private static void VineCurtain(PropDesign d)
        {
            float ceiling = Mathf.Max(3f, d.Size);
            Color leaf = d.Variant == 1 ? d.Colors.DarkLeaf : d.Variant == 2 ? Mix(d.Colors.Leaf, d.Colors.Straw, 0.3f) : d.Colors.Leaf;
            for (int i = 0; i < 8; i++)
            {
                float x = -0.7f + i * 0.2f, z = d.Dice.Between(-0.16f, 0.16f), length = Mathf.Min(ceiling - 1.95f, d.Dice.Between(0.8f, 2.6f));
                var way = new Vector3[5];
                for (int k = 0; k < 5; k++)
                    way[k] = V(x + Mathf.Sin(k * 1.3f + i) * 0.05f, ceiling + 0.02f - length * k / 4f, z + Mathf.Cos(k * 1.7f + i) * 0.04f);
                Vine(d, way, V(Mathf.Sin(i), 0f, Mathf.Cos(i)), d.Vary(leaf, 0.1f), 0.11f, 0.15f, 0.01f);
                if (d.Variant == 3 && i % 2 == 0)
                    for (int k = 0; k < 4; k++)
                        d.Into.Shine(d.LightOr(d.Colors.Flower), 1.6f).Ball(way[k + 1] + V(0f, 0f, 0.04f), Vector3.one * 0.028f, 5, 3);
            }
            d.Into.Paint(d.Colors.Moss).Rock(V(0f, ceiling + 0.02f, 0f), V(1.5f, 0.1f, 0.42f), 4);
            if (d.Variant == 3)
                d.Shines(V(0f, ceiling - 1f, 0f), d.LightOr(d.Colors.Flower), 0.35f, 4f);
        }

        private static void HangingRoots(PropDesign d)
        {
            float ceiling = Mathf.Max(3f, d.Size);
            PropMesh m = d.Into;
            m.Paint(d.Colors.Soil).Rock(V(0f, ceiling + 0.02f, 0f), V(1.3f, 0.16f, 1.1f), 4);
            for (int i = 0; i < 11; i++)
            {
                Vector3 p = Round(i * 137.5f, 0.5f * Mathf.Sqrt(i / 11f), ceiling);
                float l = Mathf.Min(ceiling - 2.15f, d.Dice.Between(0.5f, 1.9f)), r = d.Dice.Between(0.012f, 0.05f);
                Vector3 Bend(float t) => p + V(Mathf.Sin(t * 5f + i * 2f) * 0.13f * t, -l * t, Mathf.Cos(t * 4f + i) * 0.13f * t);
                m.Paint(d.Vary(d.Colors.Bark, 0.2f)).Path(new[] { Bend(0f), Bend(0.25f), Bend(0.5f), Bend(0.75f), Bend(1f) }, r, 0.004f, r > 0.03f ? 5 : 3);
                for (int k = 0; k < 3; k++)
                {
                    float t = 0.3f + k * 0.22f;
                    m.Path(new[] { Bend(t), Bend(t) + Round(i * 60f + k * 120f, 0.08f, -0.07f), Bend(t) + Round(i * 60f + k * 120f, 0.11f, -0.2f) }, r * 0.4f, 0.002f, 3);
                }
            }
        }

        private static void GiantRoot(PropDesign d)
        {
            float ceiling = Mathf.Max(3f, d.Size);
            PropMesh m = d.Into;
            Color bark = d.Vary(d.Colors.Bark);
            m.Paint(d.Colors.Soil).Rock(V(0f, 0f, 0f), V(1.3f, 0.26f, 1.3f), 2);
            for (int i = 0; i < 3 + d.Variant; i++)
            {   // several strands wound around each other
                float a0 = i * 360f / (3 + d.Variant), thick = i == 0 ? 0.24f : d.Dice.Between(0.1f, 0.17f), around = i == 0 ? 0.05f : 0.22f;
                int steps = Mathf.Max(5, Mathf.RoundToInt(ceiling / 0.6f));
                var way = new Vector3[steps + 1];
                for (int k = 0; k <= steps; k++)
                {
                    float t = k / (float)steps, spread = around * (1f + 1.1f * Mathf.Pow(Mathf.Abs(t - 0.5f) * 2f, 3f));
                    way[k] = Round(a0 + t * (130f + i * 30f), spread, t * (ceiling + 0.06f) - 0.03f);
                }
                m.Paint(d.Vary(bark, 0.14f)).Path(way, thick * 1.15f, thick * 0.85f, 6);
            }
            for (int i = 0; i < 5; i++)   // feet that grip the floor
                m.Paint(d.Vary(bark, 0.14f)).Path(new[] { Round(i * 72f, 0.2f, 0.5f), Round(i * 72f + 10f, 0.42f, 0.16f), Round(i * 72f + 24f, 0.8f, 0.0f) }, 0.1f, 0.03f, 5);
            var vine = new Vector3[7];
            for (int k = 0; k < 7; k++)
                vine[k] = Round(k * 60f, 0.42f, 0.3f + k * Mathf.Min(0.5f, (ceiling - 0.6f) / 7f));
            Vine(d, vine, V(0f, 0f, 1f), d.Colors.Leaf, 0.12f);
            d.Block(V(0f, ceiling * 0.5f, 0f), V(0.84f, ceiling, 0.84f));
        }

        private static void Ferns(PropDesign d)
        {
            Fern(d, V(0.06f, 0f, -0.04f), 10, 0.52f, d.Colors.Leaf);
            Fern(d, V(-0.26f, 0f, 0.24f), 7, 0.32f, d.Vary(d.Colors.DarkLeaf));
            if (d.Variant > 0)
                Fern(d, V(0.3f, 0f, 0.26f), 7, 0.3f, d.Vary(d.Colors.Leaf));
            if (d.Variant == 2)
                Stones(d, V(-0.2f, 0f, -0.3f), 0.16f, 4, 0.1f, 0.22f, d.Colors.Rock);
        }

        private static void WildFlowers(PropDesign d)
        {
            Color one = d.Variant == 0 ? d.Colors.Flower : d.Variant == 1 ? d.Colors.OtherFlower : d.Variant == 2 ? d.Colors.Linen : new Color(0.35f, 0.5f, 0.95f);
            for (int i = 0; i < 15; i++)
            {
                Vector3 p = Round(i * 137.5f, 0.46f * Mathf.Sqrt(i / 15f));
                Color petals = d.Dice.Chance(0.75f) ? one : d.Colors.Linen;
                void Bloom()
                {
                    if (i % 2 == 0)
                        Tuft(d, p, 5, d.Dice.Between(0.14f, 0.26f), 0.07f, d.Colors.Leaf, 0.02f);
                    Flower(d, p, d.Dice.Between(0.2f, 0.42f), d.Vary(petals, 0.1f), null, 0f, 0.05f);
                }
                // (Every third one is worth picking.)
                if (i % 3 == 0)
                    Plant(d, FlowerOf(petals), Bloom);
                else
                    Bloom();
            }
        }

        private static void TallGrass(PropDesign d)
        {
            Color green = d.Variant == 0 ? d.Colors.Leaf : d.Variant == 1 ? d.Colors.Moss : Mix(d.Colors.Leaf, d.Colors.Straw, 0.55f);
            for (int i = 0; i < 8; i++)
            {
                void Blades() => Tuft(d, Round(i * 137.5f, 0.4f * Mathf.Sqrt(i / 8f)), 9, d.Dice.Between(0.3f, 0.54f), 0.14f, d.Vary(green, 0.1f), 0.022f);
                // (Between the yellow grass stands grain that nobody sowed.)
                if (d.Variant == 2 && i % 3 == 1)
                    Plant(d, "ingredient:wild_barley", () =>
                    {
                        Vector3 p = Round(i * 137.5f, 0.4f * Mathf.Sqrt(i / 8f));
                        for (int k = 0; k < 6; k++)
                        {
                            Vector3 top = p + Round(k * 60f, 0.07f, 0.48f + 0.02f * (k % 3));
                            d.Into.Paint(d.Vary(d.Colors.Straw)).Rod(p + Round(k * 60f, 0.02f), top, 0.004f, null, 3).Ball(top + V(0f, 0.03f, 0f), V(0.012f, 0.045f, 0.012f), 5, 3);
                        }
                    });
                else
                    Blades();
            }
        }

        private static void BushModel(PropDesign d)
        {
            Color green = d.Variant % 2 == 0 ? d.Colors.Leaf : d.Colors.DarkLeaf;
            PropMesh m = d.Into;
            for (int i = 0; i < 4; i++)
                m.Paint(d.Colors.Bark).Rod(Round(i * 90f, 0.06f), Round(i * 90f, 0.3f, 0.5f), 0.022f, 0.012f, 4);
            Bush(d, V(0f, 0.08f, 0f), 1.02f, 0.86f, green, 7);
            for (int g = 0; g < 4 && d.Variant > 0; g++)
                Plant(d, d.Variant == 1 ? "red_berries" : d.Variant == 2 ? FlowerOf(d.Colors.Flower) : "dark_berries", () =>
                {   // four handfuls round it
                    for (int i = 0; i < 4; i++)
                    {
                        float a = g * 90f + i * 23f + d.Dice.Between(-8f, 8f), up = 0.2f + 0.2f * i + d.Dice.Between(0f, 0.2f);
                        Vector3 p = Round(a, 0.47f * Mathf.Sqrt(1f - up * up * 0.7f), 0.3f + 0.56f * up);
                        m.Paint(d.Vary(d.Variant == 1 ? new Color(0.75f, 0.08f, 0.1f) : d.Variant == 2 ? d.Colors.Flower : new Color(0.25f, 0.2f, 0.6f)), d.Variant == 2 ? Matte : Glossy).Ball(p, Vector3.one * (d.Variant == 2 ? 0.045f : 0.028f), 5, 3);
                    }
                });
            d.Block(0.76f, 0.8f, 0.76f);
        }

        private static void YoungTree(PropDesign d)
        {
            PropMesh m = d.Into;
            Color bark = d.Vary(d.Colors.Bark);
            float h = d.Variant == 1 ? 1.5f : 1.75f;
            Vector3 fork = V(0.07f, h, -0.04f);
            m.Paint(bark).Path(new[] { Vector3.zero, V(0.05f, h * 0.35f, 0.03f), V(-0.02f, h * 0.7f, -0.02f), fork }, 0.1f, 0.06f, 7);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(bark)).Path(new[] { Round(i * 90f + 20f, 0.05f, 0.14f), Round(i * 90f + 20f, 0.2f, 0.04f), Round(i * 90f + 30f, 0.36f, 0f) }, 0.05f, 0.015f, 5);
            for (int i = 0; i < 5; i++)
            {
                Vector3 tip = fork + Round(i * 72f, d.Dice.Between(0.4f, 0.58f), d.Dice.Between(0.3f, 0.75f));
                m.Paint(d.Vary(bark)).Path(new[] { fork - V(0f, i * 0.09f, 0f), fork + Round(i * 72f, 0.24f, 0.16f), tip }, 0.04f, 0.014f, 5);
                if (d.Variant != 3)
                    m.Paint(d.Vary(d.Variant == 1 ? d.Colors.Flower : i % 2 == 0 ? d.Colors.Leaf : d.Colors.DarkLeaf, 0.12f)).Rock(tip, V(0.68f, 0.5f, 0.66f), i, V(0f, i * 40f, 0f), 0.2f);
                else
                    for (int k = 0; k < 3; k++)   // bare
                        m.Paint(bark).Rod(tip, tip + Round(i * 72f + k * 110f, 0.17f, 0.16f), 0.013f, 0.003f, 4);
            }
            if (d.Variant != 3)
                m.Paint(d.Vary(d.Variant == 1 ? Light(d.Colors.Flower, 0.3f) : d.Colors.Leaf)).Rock(fork + V(0f, 0.72f, 0f), V(0.86f, 0.62f, 0.84f), 7, default, 0.2f);
            if (d.Variant == 2)
                for (int i = 0; i < 9; i++)
                    Plant(d, "apple", () => m.Paint(d.Vary(new Color(0.8f, 0.12f, 0.1f)), Glossy).Ball(fork + Round(i * 40f, d.Dice.Between(0.4f, 0.66f), d.Dice.Between(0.1f, 0.4f)), Vector3.one * 0.05f, 6, 4));
            Tuft(d, V(0.16f, 0f, 0.2f), 7, 0.2f, 0.1f, d.Colors.Leaf);
            d.Block(0.3f, 1.9f, 0.3f);
        }

        private static void FallenLog(PropDesign d)
        {
            PropMesh m = d.Into;
            Color bark = d.Vary(d.Colors.Bark), wood = d.Colors.PaleWood;
            const float r = 0.3f, y = 0.29f;
            m.Push(V(0f, y, -1.18f), V(90f, 0f, 0f));
            m.Paint(bark).Turn(Vector3.zero, 9, r * 0.8f, 0f, r * 0.96f, 0.02f, r, 0.8f, r * 0.94f, 1.6f, r * 1.02f, 2.36f, r * 0.8f, 2.36f, r * 0.76f, 2.1f);
            m.Paint(Dark(wood, 0.4f)).Turn(V(0f, 2.1f, 0f), 9, r * 0.75f, 0f, r * 0.75f, 0.01f);
            m.Pop();
            m.Paint(wood);
            m.Push(V(0f, y, -1.19f), V(90f, 0f, 0f)).Turn(Vector3.zero, 9, r * 0.78f, 0f, r * 0.78f, 0.012f).Paint(Dark(wood, 0.75f)).Hoop(V(0f, -0.004f, 0f), r * 0.5f, 0.012f, 0.012f, 9).Hoop(V(0f, -0.004f, 0f), r * 0.24f, 0.012f, 0.012f, 7).Pop();
            m.Paint(bark).Rod(V(0.2f, 0.42f, -0.3f), V(0.5f, 0.62f, -0.18f), 0.07f, 0.05f, 6).Rod(V(-0.18f, 0.46f, 0.5f), V(-0.42f, 0.7f, 0.62f), 0.05f, 0.03f, 5);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(d.Colors.Moss, 0.12f)).Rock(V(d.Dice.Between(-0.06f, 0.06f), 0.55f, -0.86f + i * 0.5f), V(0.36f, 0.12f, 0.44f), i, V(0f, i * 40f, 0f));
            Color cap = d.Variant == 1 ? d.Colors.Fungus : d.Variant == 2 ? d.Colors.Linen : Mix(d.Colors.Clay, d.Colors.Straw, 0.4f);
            for (int i = 0; i < 7; i++)
            {   // shelves of fungus on the side
                Vector3 p = V(0.27f, 0.2f + (i % 3) * 0.12f, -0.9f + i * 0.27f);
                Plant(d, "shelf_fungus", () => m.Paint(d.Vary(cap, 0.1f)).Push(p, V(0f, 90f, 0f)).Turn(Vector3.zero, 7, 0.02f, 0f, 0.09f + 0.03f * (i % 2), 0.03f, 0.05f, 0.05f).Pop());
            }
            for (int i = 0; i < 3; i++)
                Plant(d, d.Variant == 1 ? "glowing_mushroom" : "wild_mushroom", () => Toadstool(d, V(-0.1f + i * 0.1f, 0.57f, 0.72f + i * 0.09f), 0.1f + i * 0.03f, 0.055f, cap, d.Colors.Linen, d.Variant == 1 ? 1.5f : 0f));
            Fern(d, V(-0.4f, 0f, -0.5f), 6, 0.3f, d.Colors.Leaf);
            Tuft(d, V(0.42f, 0f, 0.6f), 8, 0.22f, 0.12f, d.Colors.Leaf);
            if (d.Variant == 1)
                d.Shines(V(0.1f, 0.9f, 0.8f), d.LightOr(d.Colors.Fungus), 0.35f, 3.5f);
            d.Block(0.6f, 0.58f, 2.36f);
        }

        private static void TreeStump(PropDesign d)
        {
            PropMesh m = d.Into;
            Color bark = d.Vary(d.Colors.Bark), wood = d.Colors.PaleWood;
            m.Paint(bark).Turn(Vector3.zero, 10, 0.42f, 0f, 0.34f, 0.14f, 0.32f, 0.44f).Paint(wood).Turn(V(0f, 0.44f, 0f), 10, 0.31f, 0f, 0.29f, 0.02f);
            m.Paint(Dark(wood, 0.72f)).Hoop(V(0f, 0.45f, 0f), 0.21f, 0.014f, 0.012f, 10).Hoop(V(0f, 0.45f, 0f), 0.13f, 0.014f, 0.012f, 9).Hoop(V(0f, 0.45f, 0f), 0.05f, 0.014f, 0.012f, 7);
            for (int i = 0; i < 6; i++)
                m.Paint(d.Vary(bark)).Path(new[] { Round(i * 60f, 0.28f, 0.22f), Round(i * 60f + 6f, 0.42f, 0.07f), Round(i * 60f + 14f, 0.58f, 0f) }, 0.07f, 0.02f, 5);
            m.Paint(d.Colors.Moss).Rock(V(-0.24f, 0.44f, 0.08f), V(0.3f, 0.1f, 0.36f), 3);
            if (d.Variant == 0)
                for (int i = 0; i < 4; i++)
                    Plant(d, "toadstool", () => Toadstool(d, Round(i * 26f + 40f, 0.38f, 0.02f), 0.12f + 0.05f * (i % 2), 0.06f, d.Pick(d.Colors.Cloth, d.Colors.Clay), d.Colors.Linen, 0f, true));
            else if (d.Variant == 1)
                {
                m.Push(V(0.02f, 0.5f, -0.02f), V(0f, 0f, -42f));
                Axe(d, V(0f, 0.62f, 0f), V(180f, 90f, 0f), 0.68f, false);
                m.Pop();
            }
            else
            {   // new shoots
                for (int i = 0; i < 5; i++)
                {
                    Vector3 p = Round(i * 70f, 0.27f, 0.42f);
                    m.Paint(d.Colors.Bark).Rod(p, p + V(0f, 0.3f, 0f) + Round(i * 70f, 0.06f), 0.01f, 0.005f, 4);
                    for (int k = 0; k < 4; k++)
                        m.Paint(d.Vary(d.Colors.Leaf)).Leaf(p + V(0f, 0.1f + k * 0.055f, 0f), p + V(0f, 0.16f + k * 0.055f, 0f) + Round(i * 70f + k * 100f, 0.11f), 0.05f, 0.01f, 2);
                }
            }
            d.Block(0.62f, 0.46f, 0.62f);
        }

        // ------------------------------------------------------------------ fungus and hive

        private static Color FungusColor(PropDesign d) => d.LightOr(d.Colors.Fungus);

        private static void Mushrooms(PropDesign d)
        {
            Color glow = FungusColor(d);
            d.Into.Paint(d.Colors.Moss).Rock(V(0f, -0.01f, 0f), V(0.7f, 0.12f, 0.6f), d.Variant);
            for (int i = 0; i < 6 + d.Variant; i++)
            {
                float t = i / (6f + d.Variant);
                Plant(d, "glowing_mushroom", () => Toadstool(d, Round(i * 137.5f + d.Variant * 30f, 0.3f * Mathf.Sqrt(t), 0.02f), Mathf.Lerp(0.46f, 0.12f, t) * d.Dice.Between(0.85f, 1.1f), Mathf.Lerp(0.17f, 0.06f, t), d.Vary(glow, 0.14f), Mix(glow, d.Colors.Linen, 0.7f), 1.3f, d.Variant % 2 == 0));
            }
            d.Shines(V(0f, 0.7f, 0f), glow, 0.7f);
        }

        private static void Fungus(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = FungusColor(d), cap = d.Variant % 2 == 0 ? Mix(glow, d.Colors.Clay, 0.5f) : Mix(glow, d.Colors.OtherCloth, 0.45f), stem = Mix(d.Colors.Linen, glow, 0.15f);
            void Giant(Vector3 foot, float h, float r, float lean, float turn)
            {
                Vector3 top = foot + Round(turn, lean, h);
                m.Paint(d.Vary(stem)).Path(new[] { foot, foot + Round(turn, lean * 0.2f, h * 0.4f), foot + Round(turn, lean * 0.6f, h * 0.75f), top }, r * 0.3f, r * 0.2f, 8);
                m.Paint(d.Vary(stem)).Turn(foot, 8, r * 0.44f, 0f, r * 0.3f, h * 0.12f);
                m.Paint(Dark(stem, 0.8f)).Hoop(foot + Round(turn, lean * 0.55f, h * 0.7f), r * 0.24f, 0.05f, 0.05f, 9);   // the ring
                m.Shine(glow, 1.1f).Turn(top + V(0f, -r * 0.16f, 0f), 11, r * 0.2f, 0f, r * 0.94f, 0.0f, r * 0.96f, 0.02f);   // gills
                m.Paint(d.Vary(cap)).Turn(top + V(0f, -r * 0.14f, 0f), 11, r, 0f, r * 0.98f, r * 0.16f, r * 0.74f, r * 0.42f, r * 0.36f, r * 0.58f, 0f, r * 0.62f);
                m.Shine(Light(glow, 0.3f), 1.8f);
                for (int i = 0; i < 8; i++)
                    m.Ball(top + Round(i * 137.5f, r * Mathf.Lerp(0.3f, 0.82f, (i % 4) / 3f), r * Mathf.Lerp(0.42f, 0.16f, (i % 4) / 3f)), V(0.06f, 0.035f, 0.06f), 5, 3);
            }
            Giant(V(0.04f, 0f, -0.08f), d.Variant == 1 ? 2.0f : 2.25f, 0.66f, 0.1f, d.Variant * 80f);
            Giant(V(-0.36f, 0f, 0.3f), 1.15f, 0.36f, 0.12f, 230f);
            if (d.Variant == 2)
                Giant(V(0.4f, 0f, 0.26f), 1.5f, 0.28f, 0.08f, 80f);
            else
                Plant(d, "ingredient:giantcap", () => Giant(V(0.4f, 0f, 0.26f), 0.75f, 0.28f, 0.08f, 80f));
            for (int i = 0; i < 6; i++)
                Plant(d, "glowing_mushroom", () => Toadstool(d, Round(i * 60f + 20f, 0.56f), d.Dice.Between(0.12f, 0.26f), 0.08f, d.Vary(cap), stem, 1.2f, false));
            d.Shines(V(0f, 1.7f, 0.3f), glow, 1f);
            d.Block(V(0.02f, 1.1f, -0.04f), V(0.5f, 2.2f, 0.5f));
        }

        private static void ShelfFungus(PropDesign d)
        {
            Color glow = FungusColor(d), cap = d.Variant == 0 ? Mix(glow, d.Colors.Clay, 0.55f) : d.Variant == 1 ? Mix(glow, d.Colors.Linen, 0.5f) : Mix(glow, d.Colors.Bark, 0.5f);
            PropMesh m = d.Into;
            for (int i = 0; i < 11; i++)
            {
                float r = Mathf.Lerp(0.34f, 0.12f, i / 11f) * d.Dice.Between(0.9f, 1.1f);
                Vector3 p = V(Mathf.Sin(i * 2.4f) * 0.34f * (0.5f + i / 14f), 0.62f + i * 0.125f, -0.02f);
                void Shelf()
                {
                    m.Paint(d.Vary(Dark(cap, 0.7f))).Rod(p + V(0f, r * 0.1f, -0.2f), p + V(0f, r * 0.1f, r * 0.24f), r * 0.24f, r * 0.42f);   // (rooted in the rock)
                    m.Paint(d.Vary(cap, 0.12f));
                    Loft(m, p, 10, r * 0.86f, r * 0.42f, 0f, r * 0.4f, r, r * 0.56f, r * 0.12f, r * 0.5f, r * 0.8f, r * 0.46f, r * 0.26f, r * 0.42f, r * 0.2f, r * 0.12f, r * 0.34f, r * 0.16f);
                    m.Shine(glow, 1.5f);
                    for (int k = -2; k <= 2; k++)
                        m.Ball(p + V(Mathf.Sin(k * 32f * Mathf.Deg2Rad) * r * 0.98f, r * 0.05f, r * (0.5f + 0.54f * Mathf.Cos(k * 32f * Mathf.Deg2Rad))), Vector3.one * 0.016f, 4, 2);
                }
                // (The great ones at the foot are as hard as wood.)
                if (i < 4)
                    Shelf();
                else
                    Plant(d, "shelf_fungus", Shelf);
            }
            d.Shines(V(0f, 1.3f, 0.6f), glow, 0.6f);
        }

        private static void SporePod(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = d.LightOr(d.Variant == 2 ? d.Colors.Poison : d.Colors.Fungus), skin = Mix(glow, d.Colors.Flesh, 0.6f) * 0.75f;
            for (int i = 0; i < 7; i++)
                m.Paint(d.Vary(skin * 0.8f)).Path(new[] { Round(i * 51f, 0.2f, 0.26f), Round(i * 51f + 8f, 0.38f, 0.1f), Round(i * 51f + 20f, 0.52f, 0f) }, 0.05f, 0.012f, 5);
            m.Paint(d.Vary(skin)).Turn(V(0f, 0.12f, 0f), 10, 0.18f, 0f, 0.36f, 0.24f, 0.4f, 0.5f, 0.3f, 0.78f, 0.16f, 0.94f, 0.2f, 1.02f, 0.14f, 0.98f);
            m.Shine(glow, 2f);
            Disc(m, V(0f, 1.11f, 0f), 0.14f, 10);
            for (int i = 0; i < 14; i++)
            {
                float up = 0.24f + (i % 4) * 0.18f, r = new[] { 0.33f, 0.4f, 0.39f, 0.31f }[i % 4];
                m.Ball(Round(i * 137.5f, r, up + 0.12f), Vector3.one * d.Dice.Between(0.03f, 0.055f), 6, 4);
            }
            for (int i = 0; i < 6; i++)   // what drifts out
                m.Shine(glow, 2.6f).Ball(Round(i * 60f, 0.06f + 0.03f * i, 1.14f + i * 0.02f), Vector3.one * 0.012f, 4, 2);
            for (int i = 0; i < 5 && d.Variant == 1; i++)
                Plant(d, "glowing_mushroom", () => Toadstool(d, Round(i * 72f, 0.44f), 0.16f, 0.07f, glow, d.Colors.Linen, 1f));
            d.Shines(V(0f, 1.3f, 0f), glow, 0.8f);
            d.Block(0.72f, 1.1f, 0.72f);
        }

        private static void Tendrils(PropDesign d)
        {
            float ceiling = Mathf.Max(3f, d.Size);
            PropMesh m = d.Into;
            Color skin = d.Vary(d.Colors.Flesh) * 0.8f, glow = d.LightOr(d.Variant == 1 ? d.Colors.Poison : d.Colors.Fungus);
            m.Paint(skin * 0.8f).Rock(V(0f, ceiling + 0.02f, 0f), V(1.1f, 0.3f, 1.0f), 5);
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = Round(i * 137.5f, 0.38f * Mathf.Sqrt(i / 8f), ceiling - 0.05f);
                float l = Mathf.Min(ceiling - 2.2f, d.Dice.Between(0.7f, 2f));
                Vector3 B(float t) => p + V(Mathf.Sin(t * 6f + i) * 0.1f * t, -l * t + (t > 0.8f ? (t - 0.8f) * l * 0.5f : 0f), Mathf.Cos(t * 5f + i * 2f) * 0.1f * t);
                m.Paint(d.Vary(skin, 0.12f)).Path(new[] { B(0f), B(0.2f), B(0.4f), B(0.6f), B(0.8f), B(1f) }, 0.05f, 0.012f, 6);
                m.Shine(glow, 1.8f).Ball(B(1f), Vector3.one * 0.035f, 6, 4);
                m.Paint(Light(skin, 0.25f));
                for (int k = 1; k < 5; k++)
                    m.Ball(B(k * 0.18f) + Round(i * 50f, 0.035f), Vector3.one * 0.016f, 5, 2);
            }
            d.Shines(V(0f, ceiling - 1.4f, 0f), glow, 0.5f, 5f);
        }

        private static void Cocoon(PropDesign d)
        {
            PropMesh m = d.Into;
            Color silk = d.Vary(Mix(d.Colors.Linen, d.Colors.OldBone, 0.4f), 0.05f);
            m.Push(V(0f, 0f, 0f), V(d.Variant == 1 ? -8f : 3f, 0f, d.Variant == 2 ? 7f : -4f));
            m.Paint(silk);
            Loft(m, V(0f, 0.04f, 0f), 9, 0.16f, 0.15f, 0f, 0f, 0.3f, 0.26f, 0.3f, 0f, 0.27f, 0.24f, 0.75f, 0f, 0.33f, 0.28f, 1.2f, 0f, 0.2f, 0.2f, 1.5f, 0f, 0.21f, 0.22f, 1.68f, 0f, 0.08f, 0.08f, 1.86f, 0f);
            m.Paint(Dark(silk, 0.75f));
            for (int i = 0; i < 9; i++)
            {
                float y = 0.2f + i * 0.17f, r = 0.3f - 0.04f * Mathf.Sin(i);
                m.Push(V(0f, y, 0f), V(d.Dice.Between(-16f, 16f), i * 40f, d.Dice.Between(-16f, 16f)));
                Ring(m, Vector3.zero, r, 0.014f, default, 9);
                m.Pop();
            }
            if (d.Variant != 1)
            {   // a hand got out
                m.Paint(d.Colors.Bone);
                LongBone(d, V(0.24f, 1.0f, 0.12f), V(0.42f, 0.86f, 0.26f), 0.014f);
                for (int i = 0; i < 4; i++)
                    m.Rod(V(0.42f, 0.86f, 0.26f), V(0.45f + i * 0.012f, 0.78f, 0.27f + i * 0.02f), 0.006f, null, 4);
            }
            m.Pop();
            for (int i = 0; i < 8; i++)   // tied to the ground
                m.Paint(silk).Rod(Round(i * 45f, 0.24f, d.Dice.Between(0.5f, 1.1f)), Round(i * 45f + 8f, 0.42f, 0f), 0.006f, null, 3);
            if (d.Variant == 1)
            {   // something else got out
                m.Paint(d.Colors.Soot).Ball(V(0f, 0.86f, 0.2f), V(0.15f, 0.26f, 0.08f), 9, 5);
                m.Shine(d.LightOr(d.Colors.Poison), 1.6f);
                for (int i = 0; i < 6; i++)
                    m.Ball(V(0f, 0.86f, 0.24f) + Quaternion.Euler(0f, 0f, i * 60f) * V(0f, 0.22f, 0f), Vector3.one * 0.02f, 5, 3);
                Blot(d, V(0f, 0.006f, 0.24f), 0.17f, 8);
                d.Shines(V(0f, 0.9f, 0.5f), d.LightOr(d.Colors.Poison), 0.35f, 3f);
            }
            d.Block(0.6f, 1.8f, 0.54f);
        }

        private static void EggSac(PropDesign d)
        {
            PropMesh m = d.Into;
            Color shell = d.Vary(Mix(d.Colors.Linen, d.Colors.Flesh, 0.35f)), glow = d.LightOr(d.Variant == 1 ? d.Colors.Poison : d.Colors.Ember);
            m.Paint(shell * 0.6f).Rock(V(0f, 0.0f, 0f), V(1.1f, 0.24f, 1.0f), d.Variant);
            for (int i = 0; i < 8; i++)
            {
                float t = i / 8f, r = Mathf.Lerp(0.23f, 0.12f, t);
                Vector3 p = Round(i * 137.5f, 0.38f * Mathf.Sqrt(t), r * 0.9f + 0.04f);
                bool open = d.Variant == 3 && i % 3 == 0;
                if (open)
                    m.Paint(d.Vary(shell)).Turn(p - V(0f, r, 0f), 9, r * 0.5f, 0f, r, r * 0.8f, r * 0.8f, r * 1.4f, r * 0.7f, r * 1.3f, r * 0.7f, r * 0.7f);
                else
                {
                    void Sac()
                    {
                        m.Paint(d.Vary(shell, 0.08f), Glossy).Ball(p, V(r, r * 1.25f, r), 9, 6);
                        m.Shine(glow, 1.5f).Ball(p + Round(i * 60f, r * 0.62f, r * 0.2f), V(r * 0.42f, r * 0.55f, r * 0.42f), 7, 4);
                    }
                    if (i < 4)
                        Sac();
                    else
                        Plant(d, "brood_eggs", Sac);
                }
            }
            m.Paint(Mix(d.Colors.Linen, Color.white, 0.3f));
            for (int i = 0; i < 12; i++)
                m.Rod(Round(i * 30f, 0.3f, 0.3f), Round(i * 30f + 14f, 0.54f, 0.01f), 0.005f, null, 3);
            d.Shines(V(0f, 0.8f, 0f), glow, 0.5f, 4f);
            d.Block(0.8f, 0.55f, 0.76f);
        }

        private static void Nest(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stick = d.Colors.Bark;
            m.Paint(d.Vary(d.Colors.Soil)).Turn(Vector3.zero, 12, 0.92f, 0f, 0.86f, 0.24f, 0.6f, 0.36f, 0.5f, 0.12f);
            for (int i = 0; i < 74; i++)
            {
                float a = i * 137.5f, r = d.Dice.Between(0.62f, 0.86f), y = d.Dice.Between(0.06f, 0.46f) * (1.2f - Mathf.Abs(r - 0.72f) * 2.4f);
                Vector3 p = Round(a, r, y), along = Quaternion.Euler(0f, a + 90f + d.Dice.Between(-30f, 30f), 0f) * V(0f, d.Dice.Between(-0.14f, 0.14f), d.Dice.Between(0.2f, 0.36f));
                m.Paint(d.Vary(i % 6 == 0 ? d.Colors.OldBone : i % 4 == 0 ? d.Colors.Straw : stick, 0.2f)).Rod(p - along, p + along, 0.018f, 0.012f, 4);
            }
            m.Paint(d.Colors.Straw);
            for (int i = 0; i < 18; i++)
                m.Box(Round(i * 137.5f, 0.4f * Mathf.Sqrt(i / 18f), 0.16f + 0.002f * i), V(0.26f, 0.012f, 0.016f), V(0f, d.Dice.Between(0f, 180f), 0f));
            Color shell = d.Variant == 0 ? d.Colors.Linen : d.Variant == 1 ? Mix(d.Colors.Ice, d.Colors.Linen, 0.5f) : Mix(d.Colors.Clay, d.Colors.Linen, 0.5f);
            for (int i = 0; i < 3 + d.Variant; i++)
                Plant(d, "great_egg", () => m.Paint(d.Vary(shell, 0.06f), Glossy).Push(Round(i * 100f, i == 0 ? 0.06f : 0.24f, 0.3f), V(d.Dice.Between(-24f, 24f), 0f, d.Dice.Between(-24f, 24f))).Ball(Vector3.zero, V(0.13f, 0.18f, 0.13f), 9, 6).Pop());
            Skull(d, Round(200f, 0.86f, 0.1f), V(-10f, 210f, 20f), 1.1f);
            d.Block(1.7f, 0.42f, 1.7f);
        }

        private static void SlimePool(PropDesign d)
        {
            PropMesh m = d.Into;
            Color slime = d.LightOr(d.Variant == 1 ? d.Colors.Fungus : d.Colors.Poison);
            m.Paint(Mix(slime, Color.black, 0.6f));
            Blot(d, V(0f, 0.005f, 0f), 0.78f, 14, 0.24f);
            m.Shine(slime, 0.75f);
            Blot(d, V(0f, 0.012f, 0f), 0.66f, 14, 0.24f);
            for (int i = 0; i < 13; i++)
            {
                float r = d.Dice.Between(0.03f, 0.12f);
                m.Shine(d.Vary(slime, 0.12f), i % 3 == 0 ? 1.7f : 0.9f).Ball(Round(i * 137.5f, 0.52f * Mathf.Sqrt(i / 13f), 0.012f), V(r, r * 0.8f, r), 7, 4, 0f, 1f);
            }
            if (d.Variant == 2)
            {   // what it has not finished yet
                Skull(d, V(0.18f, 0.0f, 0.1f), V(-26f, 30f, 24f));
                LongBone(d, V(-0.3f, 0.03f, 0.1f), V(-0.06f, 0.05f, 0.24f), 0.016f);
                LongBone(d, V(-0.2f, 0.03f, -0.2f), V(0.1f, 0.04f, -0.26f), 0.014f);
            }
            d.Shines(V(0f, 0.5f, 0f), slime, 0.55f, 4f);
        }

        private static void Polyps(PropDesign d)
        {
            PropMesh m = d.Into;
            Color skin = d.Vary(d.Variant == 1 ? Mix(d.Colors.Flesh, d.Colors.OtherCloth, 0.4f) : d.Colors.Flesh), glow = d.LightOr(d.Variant == 2 ? d.Colors.Poison : d.Colors.Ember);
            m.Paint(skin * 0.7f).Rock(V(0f, 0f, 0f), V(0.96f, 0.24f, 0.86f), d.Variant);
            for (int i = 0; i < 11; i++)
            {
                float t = i / 11f, h = Mathf.Lerp(0.66f, 0.18f, t) * d.Dice.Between(0.85f, 1.1f), r = Mathf.Lerp(0.12f, 0.06f, t);
                m.Push(Round(i * 137.5f, 0.34f * Mathf.Sqrt(t), 0.02f), V(16f * t, i * 137.5f, 0f));
                m.Paint(d.Vary(skin, 0.1f)).Turn(Vector3.zero, 8, r * 0.9f, 0f, r * 0.6f, h * 0.4f, r * 0.8f, h * 0.8f, r * 1.15f, h, r * 0.72f, h, r * 0.6f, h * 0.9f);
                m.Shine(glow, 1.6f);
                Disc(m, V(0f, h * 0.93f, 0f), r * 0.66f, 8);
                m.Pop();
            }
            d.Shines(V(0f, 0.95f, 0f), glow, 0.45f, 3.5f);
            d.Block(0.76f, 0.6f, 0.7f);
        }

        private static void Honeycomb(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wax = d.Vary(Mix(d.Colors.Straw, d.Colors.Clay, 0.35f)), honey = d.LightOr(new Color(1f, 0.62f, 0.12f));
            const float r = 0.108f, Root = 0.26f;   // (they go on into the wall, which on rock is not flat)
            for (int row = 0; row < 11; row++)
                for (int col = 0; col < 7; col++)
                {
                    Vector3 p = V((col - 3.25f + (row % 2) * 0.5f) * r * 1.78f, 0.62f + row * r * 1.52f, -Root);
                    float far = V(p.x / 0.68f, (p.y - 1.44f) / 0.88f, 0f).magnitude;
                    if (far > 1f + d.Dice.Between(-0.1f, 0.06f))
                        continue;
                    float deep = Root + Mathf.Lerp(0.28f, 0.1f, far) * d.Dice.Between(0.85f, 1.1f);
                    bool full = d.Dice.Chance(d.Variant == 1 ? 0.75f : 0.45f);
                    void Cell(bool filled)
                    {
                        m.Push(p + V(0f, 0f, -0.05f), V(90f, 0f, 0f));
                        if (!filled)
                            m.Paint(d.Vary(wax, 0.12f)).Turn(Vector3.zero, 6, r, 0f, r, deep, r * 0.78f, deep, r * 0.74f, deep - 0.13f).Paint(Dark(wax, 0.45f)).Turn(V(0f, deep - 0.14f, 0f), 6, r * 0.76f, 0f, r * 0.76f, 0.02f);
                        else   // (the honey stands in it up to the rim)
                            m.Shine(d.Vary(honey, 0.08f), 1.1f).Turn(V(0f, deep - 0.12f, 0f), 6, r * 0.76f, 0f, r * 0.76f, 0.09f);
                        m.Pop();
                    }
                    Cell(false);
                    if (full)
                        Plant(d, "honeycomb", () => Cell(true));
                }
            m.Shine(honey, 1.1f);
            for (int i = 0; i < 4; i++)
                m.Turn(V(-0.32f + i * 0.21f, 0.44f - (i % 2) * 0.07f, 0.04f), 6, 0f, 0f, 0.026f, 0.04f, 0.01f, 0.12f, 0.006f, 0.26f);
            d.Shines(V(0f, 1.4f, 0.6f), honey, 0.7f);
        }

        // ------------------------------------------------------------------ the dragon's den

        /// <summary>A heap of coins: a low hill covered with them.</summary>
        private static void CoinHill(PropDesign d, Vector3 at, float width, float depth, float height, Color metal)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(metal, 0.04f) * 0.9f, Metal);
            Loft(m, at, 13, width * 0.5f, depth * 0.5f, 0f, 0f, width * 0.4f, depth * 0.4f, height * 0.36f, 0f, width * 0.24f, depth * 0.24f, height * 0.74f, 0f, width * 0.08f, depth * 0.08f, height * 0.98f, 0f);
            int count = Mathf.RoundToInt(38f * width * depth);
            for (int i = 0; i < count; i++)
            {
                float t = Mathf.Sqrt((i + 0.5f) / count), a = i * 137.5f, y = height * (t > 0.8f ? (1f - t) * 1.8f : t > 0.48f ? Mathf.Lerp(0.74f, 0.36f, (t - 0.48f) / 0.32f) : Mathf.Lerp(1f, 0.74f, t / 0.48f));
                Vector3 p = at + V(Mathf.Sin(a * Mathf.Deg2Rad) * width * 0.52f * t, Mathf.Max(0.01f, y) + 0.008f, Mathf.Cos(a * Mathf.Deg2Rad) * depth * 0.52f * t);
                m.Paint(d.Vary(metal, 0.12f), Metal).Push(p, V(d.Dice.Between(-34f, 34f), i * 50f, d.Dice.Between(-34f, 34f))).Turn(V(0f, -0.006f, 0f), 6, 0.032f, 0f, 0.032f, 0.012f).Pop();
            }
        }

        private static void GoldPile(PropDesign d)
        {
            PropMesh m = d.Into;
            float h = d.Variant == 1 ? 0.42f : 0.6f;
            CoinHill(d, V(0f, 0f, 0f), 1.9f, 1.7f, h, d.Colors.Gold);
            // (The great heap is more than anybody can carry; the small one is not.)
            d.Thing(d.Variant == 2 ? "silver_coins" : "gold_coins", () => CoinHill(d, V(0.62f, 0f, 0.52f), 0.8f, 0.8f, 0.22f, d.Variant == 2 ? d.Colors.Silver : d.Colors.Gold), 60);
            for (int i = 0; i < 9; i++)
                Jewel(d, Round(i * 137.5f, 0.3f + 0.07f * i, h * Mathf.Lerp(0.9f, 0.3f, i / 9f)), d.Dice.Between(0.045f, 0.08f), i, V(d.Dice.Between(-40f, 40f), 0f, 20f));
            m.Push(V(-0.3f, h * 0.75f, 0.3f), V(0f, 0f, -58f));
            Goblet(d, Vector3.zero, d.Colors.Gold, 0.24f, false);
            m.Pop();
            if (d.Variant != 1)
                Sword(d, V(0.24f, h + 0.34f, -0.1f), V(172f, 30f, 14f), 0.8f, d.Colors.Steel, d.Colors.Gold);
            if (d.Variant == 3)
            {
                Helmet(d, V(-0.44f, h * 0.7f, -0.2f), V(-20f, 30f, 24f), 1f, 0, d.Colors.Gold);
                Jar(d, V(0.5f, 0.12f, -0.4f), 0.4f, d.Colors.Brass, 2, Metal);
            }
            else if (d.Variant == 2)
                d.Thing("circlet", () => m.Paint(d.Colors.Gold, Metal).Push(V(0.1f, h * 0.9f, 0.36f), V(24f, 20f, 10f)).Hoop(Vector3.zero, 0.13f, 0.08f, 0.014f, 10).Pop());
            if (d.LightWasGiven)
                d.Shines(V(0f, 1f, 0f), d.Light, 0.5f);
        }

        private static void TreasureHeap(PropDesign d)
        {
            PropMesh m = d.Into;
            CoinHill(d, V(0f, 0f, 0.1f), 1.7f, 1.4f, 0.42f, d.Colors.Gold);
            // An open chest in the middle of it.
            m.Push(V(0f, 0.2f, -0.12f), V(-8f, d.Variant * 22f - 20f, 4f));
            Boards(d, V(0f, 0.2f, 0.23f), V(0.8f, 0.36f, 0.035f), 3, d.Colors.Wood, Side.Y);
            Boards(d, V(0f, 0.2f, -0.23f), V(0.8f, 0.36f, 0.035f), 3, d.Colors.Wood, Side.Y);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Vary(d.Colors.Wood)).Box(V(s * 0.39f, 0.2f, 0f), V(0.035f, 0.36f, 0.46f));
                m.Paint(d.Colors.Brass, Metal).Box(V(s * 0.26f, 0.2f, 0.25f), V(0.05f, 0.37f, 0.02f)).Box(V(s * 0.4f, 0.2f, 0.24f), V(0.05f, 0.37f, 0.05f));
            }
            CoinHill(d, V(0f, 0.3f, 0f), 0.76f, 0.44f, 0.18f, d.Colors.Gold);
            m.Push(V(0f, 0.39f, -0.25f), V(-104f, 0f, 0f));
            m.Paint(d.Vary(d.Colors.Wood));
            for (int i = 0; i < 4; i++)
                m.Push(V(0f, 0f, 0.24f), V(-54f + i * 36f, 0f, 0f)).Box(V(0f, 0.235f, 0f), V(0.82f, 0.03f, 0.165f)).Pop();
            m.Paint(d.Colors.Brass, Metal);
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 4; i++)
                    m.Push(V(s * 0.28f, 0f, 0.24f), V(-54f + i * 36f, 0f, 0f)).Box(V(0f, 0.25f, 0f), V(0.05f, 0.015f, 0.17f)).Pop();
            m.Pop();
            for (int i = 0; i < 5; i++)
                Jewel(d, V(-0.26f + i * 0.13f, 0.46f, (i % 2 - 0.5f) * 0.2f), 0.06f, i + d.Variant, V(20f, i * 40f, 30f));
            d.Thing("pearls", () =>
            {
                m.Paint(Light(d.Colors.Linen, 0.3f), Glossy);
                for (int i = 0; i < 12; i++)   // a string of pearls over the edge
                    m.Ball(V(-0.3f + i * 0.02f, 0.46f - Mathf.Max(0, i - 3) * 0.035f, 0.18f + Mathf.Min(i, 4) * 0.022f), Vector3.one * 0.017f, 5, 3);
            });
            m.Pop();
            Goblet(d, V(0.56f, 0.16f, 0.36f), d.Colors.Gold, 0.24f, false);
            m.Push(V(-0.56f, 0.12f, 0.36f), V(0f, 0f, 70f));
            Jar(d, Vector3.zero, 0.36f, d.Colors.Silver, 2, Metal);
            m.Pop();
            if (d.Variant == 1)
                Shield(d, V(0.6f, 0.4f, -0.3f), V(-24f, 24f, 0f), 0.6f, 1, d.Colors.Cloth);
            else if (d.Variant == 2)
                Helmet(d, V(0.44f, 0.24f, 0.5f), V(-14f, 20f, 10f), 1f, 0, d.Colors.Gold);
            d.Block(V(0f, 0.32f, 0f), V(1.2f, 0.64f, 1.0f));
        }

        private static void DragonBones(PropDesign d)
        {
            PropMesh m = d.Into;
            Color bone = d.Vary(d.Variant == 1 ? d.Colors.Bone : d.Colors.OldBone, 0.06f);
            // The spine lies in a bow, the ribs stand up from it.
            Vector3 Spine(float t) => V(Mathf.Sin(t * 3f - 1.2f) * 0.34f, 0.2f + 0.12f * Mathf.Sin(t * Mathf.PI), Mathf.Lerp(-1.95f, 1.75f, t));
            for (int i = 0; i < 24; i++)
            {
                float t = i / 23f, s = Mathf.Lerp(0.07f, 0.2f, Mathf.Sin(Mathf.Clamp01(t * 1.15f) * Mathf.PI));
                Vector3 p = Spine(t), dir = Spine(Mathf.Min(1f, t + 0.02f)) - Spine(Mathf.Max(0f, t - 0.02f));
                m.Push(p, V(0f, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, 0f)).Paint(d.Vary(bone, 0.08f)).Block(Vector3.zero, V(s, s, 0.13f), 0.02f).Post(V(0f, s * 0.4f, 0f), V(s * 0.3f, s * 1.3f, 0.07f), V(-20f, 0f, 0f), new Vector2(0.4f, 0.4f)).Pop();
            }
            for (int i = 0; i < 8; i++)
                for (int s = -1; s <= 1; s += 2)
                {
                    if (d.Variant == 2 && (i + s) % 5 == 0)
                        continue;
                    float t = 0.36f + i * 0.055f, big = 0.62f + 0.38f * Mathf.Sin((i + 1f) / 9f * Mathf.PI);
                    Vector3 p = Spine(t);
                    m.Paint(d.Vary(bone, 0.08f)).Path(new[] { p, p + V(s * 0.42f * big, 0.6f * big, -0.05f), p + V(s * 0.72f * big, 0.86f * big, -0.12f), p + V(s * 0.74f * big, 1.2f * big, -0.26f) }, 0.05f, 0.014f, 5);
                }
            m.Push(V(Spine(1f).x + 0.06f, 0.02f, 2.36f), V(0f, 14f, 0f), 0.62f);
            SkullOfADragon(d, bone, false);
            m.Pop();
            for (int s = -1; s <= 1; s += 2)
            {   // the front legs
                Vector3 p = Spine(0.8f);
                LongBone(d, p + V(s * 0.24f, 0.1f, 0f), p + V(s * 0.66f, 0f, 0.34f), 0.055f, bone);
                LongBone(d, p + V(s * 0.66f, 0.02f, 0.34f), p + V(s * 0.6f, -0.14f, 0.76f), 0.045f, bone);
                for (int k = 0; k < 3; k++)
                    m.Paint(bone).Path(new[] { p + V(s * 0.6f, -0.18f, 0.76f), p + V(s * 0.6f + (k - 1) * 0.09f, -0.15f, 0.92f), p + V(s * 0.6f + (k - 1) * 0.12f, -0.27f, 1.02f) }, 0.026f, 0.004f, 4);
            }
            d.Block(V(0f, 0.6f, 0.1f), V(1.4f, 1.2f, 2.2f));
        }

        /// <summary>A dragon's skull that looks along +z: about 1.5 wide with its horns, 2.3 long, 1.2 high.</summary>
        private static void SkullOfADragon(PropDesign d, Color bone, bool open)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(bone, 0.05f));
            // The upper skull, box by box towards the snout.
            void Piece(float z0, float z1, float w0, float w1, float low0, float low1, float top0, float top1)
            {
                Vector3 A(float x, float y, float z) => V(x, y, z);
                Vector3 a = A(-w0, low0, z0), b = A(w0, low0, z0), c = A(w0 * 0.7f, top0, z0), e = A(-w0 * 0.7f, top0, z0), f = A(-w1, low1, z1), g = A(w1, low1, z1), h = A(w1 * 0.7f, top1, z1), k = A(-w1 * 0.7f, top1, z1);
                m.Quad(e, c, h, k, Vector3.up).Quad(a, b, g, f, Vector3.down).Quad(b, c, h, g, Vector3.right).Quad(a, e, k, f, Vector3.left).Quad(f, g, h, k, Vector3.forward).Quad(a, b, c, e, Vector3.back);
            }
            float lift = open ? 0.18f : 0.06f;
            Piece(-0.5f, 0f, 0.3f, 0.4f, 0.34f + lift, 0.3f + lift, 0.86f + lift, 0.96f + lift);
            Piece(0f, 0.36f, 0.4f, 0.3f, 0.3f + lift, 0.28f + lift, 0.96f + lift, 0.72f + lift);
            Piece(0.36f, 0.9f, 0.27f, 0.22f, 0.28f + lift, 0.26f + lift, 0.62f + lift, 0.54f + lift);
            Piece(0.9f, 1.14f, 0.23f, 0.14f, 0.26f + lift, 0.28f + lift, 0.56f + lift, 0.44f + lift);
            Color dark = d.Colors.Soot;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(dark).Ball(V(s * 0.31f, 0.68f + lift, 0.18f), V(0.1f, 0.13f, 0.15f), 8, 5).Ball(V(s * 0.12f, 0.5f + lift, 1.0f), V(0.05f, 0.05f, 0.09f), 6, 4);
                m.Paint(Dark(bone, 0.8f)).Path(new[] { V(s * 0.24f, 0.84f + lift, -0.36f), V(s * 0.44f, 1.02f + lift, -0.66f), V(s * 0.62f, 1.08f + lift, -0.96f), V(s * 0.7f, 1.0f + lift, -1.16f) }, 0.1f, 0.012f, 6);
                m.Path(new[] { V(s * 0.36f, 0.56f + lift, -0.36f), V(s * 0.54f, 0.58f + lift, -0.58f), V(s * 0.64f, 0.52f + lift, -0.76f) }, 0.06f, 0.008f, 5);
                m.Paint(bone).Path(new[] { V(s * 0.34f, 0.3f + lift, -0.32f), V(s * 0.3f, 0.12f, -0.1f), V(s * 0.24f, 0.1f, 0.5f), V(s * 0.1f, 0.12f, 0.98f) }, 0.075f, 0.05f, 5);   // the lower jaw
                for (int i = 0; i < 7; i++)
                {
                    float z = 0.24f + i * 0.125f, x = Mathf.Lerp(0.29f, 0.17f, i / 6f);
                    m.Paint(Light(bone, 0.2f)).Rod(V(s * x, 0.3f + lift, z), V(s * x, (i % 3 == 1 ? 0.08f : 0.16f) + lift * 0.9f, z + 0.02f), 0.03f, 0f, 4);
                    if (i < 6)
                        m.Rod(V(s * x * 0.86f, 0.12f, z + 0.06f), V(s * x * 0.9f, 0.27f, z + 0.07f), 0.025f, 0f, 4);
                }
            }
            for (int i = 0; i < 5; i++)
                m.Paint(Dark(bone, 0.85f)).Post(V(0f, (i < 2 ? 0.92f : 0.7f - (i - 2) * 0.06f) + lift, -0.3f + i * 0.26f), V(0.06f, 0.14f - i * 0.015f, 0.12f), V(-24f, 0f, 0f), new Vector2(0.2f, 0.3f));
        }

        private static void DragonSkull(PropDesign d)
        {
            PropMesh m = d.Into;
            SkullOfADragon(d, d.Vary(d.Variant == 0 ? d.Colors.OldBone : Mix(d.Colors.Bone, d.Colors.Soot, 0.25f), 0.05f), d.Variant == 1);
            if (d.Variant == 1)
            {   // something still burns in there
                m.Shine(d.LightOr(d.Colors.Ember), 2.4f);
                for (int s = -1; s <= 1; s += 2)
                    m.Ball(V(s * 0.37f, 0.86f, 0.2f), V(0.045f, 0.055f, 0.06f), 6, 4);
                m.Ball(V(0f, 0.3f, 0.3f), V(0.16f, 0.06f, 0.34f), 7, 4);
                d.Shines(V(0f, 0.9f, 0.7f), d.LightOr(d.Colors.Ember), 0.6f);
            }
            else
                Stones(d, V(0f, 0f, -0.2f), 0.44f, 8, 0.06f, 0.18f, d.Colors.Rock);
            d.Block(V(0f, 0.5f, 0.2f), V(0.8f, 1f, 1.7f));
        }

        private static void DragonEggs(PropDesign d)
        {
            PropMesh m = d.Into;
            Color scale = d.Variant == 0 ? new Color(0.5f, 0.1f, 0.08f) : d.Variant == 1 ? new Color(0.1f, 0.32f, 0.2f) : d.Variant == 2 ? new Color(0.14f, 0.2f, 0.45f) : d.Colors.Gold, glow = d.LightOr(d.Colors.Ember);
            for (int i = 0; i < 11; i++)
                m.Paint(d.Vary(d.Colors.DarkRock, 0.14f)).Rock(Round(i * 32.7f, 0.58f, 0.09f), V(0.38f, 0.32f, 0.36f), i);
            m.Paint(d.Colors.Soot);
            Blot(d, V(0f, 0.02f, 0f), 0.5f, 10);
            m.Shine(d.Colors.Ember, 1.6f);
            for (int i = 0; i < 9; i++)
                m.Rock(Round(i * 137.5f, 0.4f * Mathf.Sqrt(i / 9f), 0.04f), V(0.12f, 0.08f, 0.12f), i);
            void Egg(Vector3 foot, float h, Vector3 euler, bool hatched)
            {
                m.Push(foot, euler, h);
                float[] ring = { 0.2f, 0.32f, 0.36f, 0.33f, 0.24f, 0.11f };
                int upTo = hatched ? 4 : 6;
                if (hatched)
                    m.Paint(Dark(scale, 0.8f)).Turn(Vector3.zero, 9, 0.18f, 0f, 0.32f, 0.17f, 0.36f, 0.4f, 0.32f, 0.62f, 0.27f, 0.6f, 0.28f, 0.2f);
                else
                    m.Paint(Dark(scale, 0.6f)).Turn(Vector3.zero, 9, 0.17f, 0f, 0.31f, 0.17f, 0.345f, 0.38f, 0.31f, 0.62f, 0.2f, 0.84f, 0.07f, 0.97f, 0f, 1f);
                for (int r = 0; r < upTo; r++)
                    for (int i = 0; i < 9; i++)
                    {   // scales
                        float a = (i + (r % 2) * 0.5f) * 40f, y = 0.08f + r * 0.165f;
                        m.Push(Round(a, ring[r], y), V(-22f - r * 7f + 34f * (r < 2 ? 1f : 0f), a, 0f)).Paint(d.Vary(scale, 0.16f), Glossy);
                        PlateAt(m, new[] { new Vector2(-0.12f, 0.02f), new Vector2(0f, 0.17f), new Vector2(0.12f, 0.02f), new Vector2(0f, -0.05f) }.Times(ring[r] / 0.36f), Vector3.zero, 0.03f);
                        m.Pop();
                    }
                m.Pop();
            }
            Egg(V(0.02f, 0.06f, -0.14f), 0.82f, V(6f, 0f, -5f), false);
            Egg(V(-0.32f, 0.05f, 0.22f), 0.6f, V(-8f, 30f, 12f), d.Variant % 2 == 1);
            Egg(V(0.34f, 0.05f, 0.2f), 0.66f, V(-6f, 60f, -12f), false);
            d.Shines(V(0f, 0.9f, 0.1f), glow, 0.7f, 5f);
            d.Block(1.1f, 0.8f, 1.1f);
        }

        private static void MeltedArmor(PropDesign d)
        {
            PropMesh m = d.Into;
            Color metal = Mix(d.Colors.Steel, d.Colors.Soot, 0.45f);
            m.Paint(d.Colors.Soot);
            Blot(d, V(0f, 0.005f, 0f), 0.46f, 12);
            m.Paint(metal, Metal);
            Blot(d, V(0.04f, 0.012f, 0.04f), 0.34f, 11);
            m.Paint(Dark(metal, 0.85f), Metal);
            Blot(d, V(-0.02f, 0.018f, -0.03f), 0.2f, 9);
            // A breastplate that ran down on one side.
            m.Push(V(-0.02f, 0.08f, -0.06f), V(-24f, 14f, 10f));
            m.Paint(d.Vary(metal), Metal);
            Loft(m, Vector3.zero, 8, 0.21f, 0.18f, 0f, 0f, 0.16f, 0.13f, 0.12f, 0f, 0.23f, 0.17f, 0.34f, 0f, 0.2f, 0.13f, 0.46f, 0f, 0.1f, 0.08f, 0.5f, 0f);
            for (int i = 0; i < 6; i++)
                m.Path(new[] { Round(i * 60f, 0.2f, 0.32f), Round(i * 60f, 0.22f, 0.12f), Round(i * 60f, 0.25f, 0.01f) }, 0.016f, 0.026f, 4);
            m.Pop();
            Helmet(d, V(0.36f, 0.06f, 0.24f), V(-20f, 60f, 40f), 0.95f, d.Variant % 3, metal);
            Sword(d, V(-0.34f, 0.03f, 0.36f), V(90f, 100f, 0f), 0.5f, metal, d.Colors.Soot);
            Skull(d, V(0.3f, 0f, -0.3f), V(-10f, 140f, 20f), 1f, d.Colors.Soot * 1.6f);
            if (d.Variant == 1)
            {
                m.Shine(d.Colors.Ember, 1.8f);
                for (int i = 0; i < 7; i++)
                    m.Rock(Round(i * 51f, 0.36f, 0.02f), V(0.05f, 0.035f, 0.05f), i);
                d.Shines(V(0f, 0.6f, 0f), d.LightOr(d.Colors.Ember), 0.35f, 3f);
            }
        }

        private static void ScorchMarks(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(Mix(d.Colors.Soot, d.Colors.DarkRock, 0.55f));
            var outer = new Vector2[18];
            for (int i = 0; i < 18; i++)
                outer[i] = Regular(1, (i % 2 == 0 ? 0.92f : 0.62f) * d.Dice.Between(0.84f, 1.08f), i * 20f)[0];
            for (int i = 0; i < 18; i++)
                m.Triangle(V(0f, 0.004f, 0f), V(outer[i].x, 0.004f, outer[i].y), V(outer[(i + 1) % 18].x, 0.004f, outer[(i + 1) % 18].y));
            for (int i = 0; i < 18; i++)
                m.Triangle(V(0f, 0.004f, 0f), V(outer[(i + 1) % 18].x, 0.004f, outer[(i + 1) % 18].y), V(outer[i].x, 0.004f, outer[i].y));
            m.Paint(d.Colors.Soot);
            Blot(d, V(0f, 0.009f, 0f), 0.46f, 12, 0.3f);
            if (d.Variant > 0)
            {
                m.Shine(d.Colors.Ember, 1.4f);
                for (int i = 0; i < 8; i++)
                {
                    Vector3 p = Round(i * 45f + 10f, 0.16f, 0.015f), q = Round(i * 45f + d.Dice.Between(-14f, 34f), d.Dice.Between(0.34f, 0.52f), 0.015f);
                    m.Box((p + q) * 0.5f, V(0.018f, 0.004f, (q - p).magnitude), V(0f, Mathf.Atan2(q.x - p.x, q.z - p.z) * Mathf.Rad2Deg, 0f));
                }
            }
        }

        private static void ClawMarks(PropDesign d)
        {
            PropMesh m = d.Into;
            int sets = d.Variant == 2 ? 2 : 1;
            SmoothRock(d, 1.06f, 0.92f, 2.2f, d.Colors.Rock);
            m.Push(V(0f, 0f, 0.012f));
            for (int s = 0; s < sets; s++)
                for (int i = 0; i < 4; i++)
                {
                    float x = -0.38f + i * 0.25f, turn = (d.Variant == 1 ? -1f : 1f) * (s == 0 ? 1f : -1f) * 18f, l = i == 0 || i == 3 ? 0.82f : 1.16f;
                    m.Push(V(x * 0.9f, 1.56f, 0f), V(0f, 0f, turn));
                    m.Paint(d.Colors.Soot);
                    PlateAt(m, new[] { new Vector2(-0.012f, l * 0.5f), new Vector2(0.012f, l * 0.5f), new Vector2(0.045f, l * 0.1f), new Vector2(0.026f, -l * 0.32f), new Vector2(0f, -l * 0.5f), new Vector2(-0.034f, -l * 0.26f), new Vector2(-0.04f, l * 0.14f) }, V(0f, 0f, -0.012f), 0.012f);
                    m.Paint(Light(d.Colors.Stone, 0.12f));   // the edge the claws broke
                    Strip(m, V(-0.05f, l * 0.12f, 0f), V(-0.012f, l * 0.48f, 0f), 0.018f, 0.02f);
                    Strip(m, V(0.05f, l * 0.08f, 0f), V(0.03f, -l * 0.34f, 0f), 0.018f, 0.02f);
                    m.Pop();
                }
            m.Pop();
        }

        private static void AshHeap(PropDesign d)
        {
            PropMesh m = d.Into;
            Color ash = Mix(d.Colors.Soot, d.Colors.Stone, 0.4f);
            m.Paint(ash);
            Loft(m, Vector3.zero, 12, 0.62f, 0.52f, 0f, 0f, 0.46f, 0.38f, 0.12f, 0.02f, 0.24f, 0.2f, 0.25f, 0.04f, 0.05f, 0.05f, 0.32f, 0.03f);
            for (int i = 0; i < 10; i++)
                m.Paint(d.Vary(ash, 0.2f)).Rock(Round(i * 137.5f, 0.5f * Mathf.Sqrt(i / 10f), 0.2f * (1f - i / 11f)), Vector3.one * d.Dice.Between(0.07f, 0.16f), i);
            for (int i = 0; i < 4; i++)
                LongBone(d, Round(i * 90f, 0.2f, 0.2f), Round(i * 90f + 40f, 0.46f, 0.09f), 0.014f, d.Colors.Soot * 1.7f);
            if (d.Variant != 0)
                Skull(d, V(0.16f, 0.16f, 0.2f), V(-16f, 30f, 14f), 1f, Mix(d.Colors.OldBone, d.Colors.Soot, 0.5f));
            if (d.Variant == 2)
            {
                m.Shine(d.Colors.Ember, 1.9f);
                for (int i = 0; i < 9; i++)
                    m.Rock(Round(i * 137.5f, 0.36f * Mathf.Sqrt(i / 9f), 0.24f * (1f - i / 12f)), Vector3.one * 0.05f, i);
                d.Shines(V(0f, 0.6f, 0f), d.LightOr(d.Colors.Ember), 0.35f, 3f);
            }
        }
    }
}
