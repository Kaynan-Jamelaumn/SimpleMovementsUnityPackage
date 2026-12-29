using UnityEngine;

namespace ProceduralDungeon
{
    // Small things that stand on tables, desks, boards and chests. Their foot is the table top.
    public static partial class PropModels
    {
        private static void OnTables()
        {
            const string g = "On Tables";
            Add(DungeonPrimitive.PlaceSetting, "Plate and Mug", g, 4, Stands(0.46f, 0.36f, 0.22f), PlaceSetting);
            Add(DungeonPrimitive.BreadAndCheese, "Bread and Cheese", g, 4, Stands(0.6f, 0.4f, 0.26f), BreadAndCheese);
            Add(DungeonPrimitive.FruitBowl, "Bowl of Fruit", g, 3, Stands(0.4f, 0.4f, 0.26f), BowlOfFruit);
            Add(DungeonPrimitive.BottlesAndMugs, "Bottles and Mugs", g, 4, Stands(0.7f, 0.42f, 0.36f), BottlesAndMugs);
            Add(DungeonPrimitive.Candlestick, "Candlestick", g, 4, Stands(0.32f, 0.24f, 0.56f), CandlestickOnATable);
            Add(DungeonPrimitive.SkullAndCandle, "Skull and Candle", g, 3, Stands(0.42f, 0.36f, 0.42f), SkullAndCandle);
            Add(DungeonPrimitive.WritingThings, "Ink and Papers", g, 4, Stands(0.6f, 0.42f, 0.3f), WritingThings);
            Add(DungeonPrimitive.TableBooks, "Books", g, 3, Stands(0.66f, 0.46f, 0.4f), TableBooks, books: true);
            Add(DungeonPrimitive.MapsAndRolls, "Maps and Scrolls", g, 3, Stands(0.7f, 0.5f, 0.24f), MapsAndRolls);
            Add(DungeonPrimitive.AlchemyGlass, "Flasks and Tubes", g, 4, Stands(0.6f, 0.4f, 0.46f), AlchemyGlass);
            Add(DungeonPrimitive.PotionBottles, "Potions", g, 4, Stands(0.46f, 0.32f, 0.3f), PotionBottles);
            Add(DungeonPrimitive.SmallTools, "Tools", g, 4, Stands(0.56f, 0.5f, 0.14f), SmallTools);
            Add(DungeonPrimitive.DiceAndCards, "Dice, Cards and Coins", g, 3, Stands(0.5f, 0.42f, 0.22f), DiceAndCards);
            Add(DungeonPrimitive.FlowerVase, "Vase of Flowers", g, 4, Stands(0.42f, 0.42f, 0.6f), FlowerVase);
            Add(DungeonPrimitive.JewelBox, "Box of Jewels", g, 3, Stands(0.42f, 0.42f, 0.36f), JewelBox);
            Add(DungeonPrimitive.Statuette, "Small Figure", g, 5, Stands(0.28f, 0.28f, 0.42f), Statuette);
        }

        // ------------------------------------------------------------------ meals

        private static void PlaceSetting(PropDesign d)
        {
            PropMesh m = d.Into;
            Color plate = d.Vary(d.Variant == 0 ? d.Colors.PaleWood : d.Variant == 1 ? d.Colors.Clay : d.Variant == 2 ? d.Colors.Silver : d.Colors.Glaze);
            Vector3 at = V(-0.05f, 0f, 0.02f);
            Dish(d, at, 0.125f, plate, d.Variant == 2 ? Metal : Glossy);
            switch (d.Variant)
            {
                case 0:   // stew in a bowl
                    d.Thing("stew", () => Stew(d, at + V(0f, 0.012f, 0f)));
                    break;
                case 1:   // a leg of something
                    d.Thing("roast_leg", () =>
                    {
                        RoastLeg(d, at);
                        m.Paint(d.Colors.Leaf).Leaf(at + V(-0.01f, 0.02f, 0.05f), at + V(0.07f, 0.03f, 0.07f), 0.04f, 0f, 2);
                    });
                    break;
                case 2:   // a fish
                    d.Thing("fish", () =>
                    {
                        Fish(d, at + V(0.01f, 0.03f, 0f), V(90f, 20f, 0f), 0.2f);
                        m.Paint(new Color(0.9f, 0.8f, 0.25f)).Turn(at + V(-0.02f, 0.014f, 0.07f), 8, 0.02f, 0f, 0.02f, 0.006f);
                    });
                    break;
                default:   // eaten up
                    m.Paint(d.Colors.Bone);
                    m.Rod(at + V(-0.05f, 0.022f, 0.02f), at + V(0.04f, 0.022f, -0.02f), 0.007f, null, 5).Rod(at + V(-0.02f, 0.02f, -0.04f), at + V(0.05f, 0.02f, 0.03f), 0.006f, null, 5);
                    m.Paint(d.Colors.Bread);
                    for (int i = 0; i < 5; i++)
                        m.Ball(at + Round(i * 72f, 0.06f, 0.018f), Vector3.one * 0.007f, 4, 2);
                    break;
            }
            if (d.Variant == 2)
                Goblet(d, V(0.14f, 0f, -0.09f), d.Colors.Silver, 0.15f);
            else
                Mug(d, V(0.15f, 0f, -0.08f), d.Vary(d.Pick(d.Colors.PaleWood, d.Colors.Clay)), 30f + 90f * d.Variant, d.Variant == 3 ? 0f : 0.8f);
            // Knife and spoon.
            d.Thing("knife", () => Knife(d, V(0.13f, 0.006f, 0.08f), -6f, 0.1f));
            d.Thing("spoon", () => m.Paint(d.Colors.Steel, Metal).Rod(V(-0.2f, 0.007f, 0.12f), V(-0.2f, 0.007f, 0.0f), 0.004f, null, 4).Ball(V(-0.2f, 0.008f, -0.02f), V(0.014f, 0.006f, 0.022f), 6, 3));
        }

        private static void Stew(PropDesign d, Vector3 at)
        {
            Cup(d.Into, at, 0.075f, 0.05f, d.Vary(d.Colors.Wood), Matte, new Color(0.45f, 0.26f, 0.1f), 0.8f, 0.55f, 9);
            d.Into.Paint(new Color(0.85f, 0.45f, 0.12f)).Ball(at + V(0.02f, 0.042f, 0.01f), Vector3.one * 0.012f, 5, 3).Paint(d.Colors.Leaf).Ball(at + V(-0.025f, 0.041f, -0.015f), Vector3.one * 0.01f, 5, 3);
        }

        private static void RoastLeg(PropDesign d, Vector3 at) =>
            d.Into.Paint(d.Colors.Meat, Glossy).Ball(at + V(-0.02f, 0.045f, 0f), V(0.055f, 0.035f, 0.04f), 7, 4).Paint(d.Colors.Bone).Rod(at + V(0.02f, 0.045f, 0f), at + V(0.09f, 0.05f, 0.01f), 0.009f, 0.007f, 5).Ball(at + V(0.092f, 0.05f, 0.01f), Vector3.one * 0.013f, 5, 3);

        /// <summary>A knife that lies there, its blade towards -z (<paramref name="blade"/> long).</summary>
        private static void Knife(PropDesign d, Vector3 at, float yaw, float blade)
        {
            PropMesh m = d.Into.Push(at, V(0f, yaw, 0f));
            m.Paint(d.Colors.Steel, Metal).Box(Vector3.zero, V(blade * 0.15f, 0.003f, blade));
            m.Paint(d.Colors.DarkWood).Box(V(0f, 0.002f, blade * 0.5f + 0.03f), V(0.015f, 0.009f, 0.06f)).Pop();
        }

        private static void CheeseWedge(PropDesign d, Vector3 at, float yaw) =>
            PlateAt(d.Into.Paint(d.Vary(d.Colors.Cheese, 0.05f)), new[] { new Vector2(-0.04f, -0.034f), new Vector2(-0.046f, 0f), new Vector2(-0.04f, 0.034f), new Vector2(0.055f, 0f) }, at + V(0f, 0.0225f, 0f), 0.045f, V(90f, yaw, 0f));

        private static void Grapes(PropDesign d, Vector3 at)
        {
            for (int i = 0; i < 9; i++)
                d.Into.Paint(d.Vary(new Color(0.34f, 0.12f, 0.36f)), Glossy).Ball(at + V(0f, 0.014f * (i % 3), 0f) + Round(i * 137.5f, 0.035f * Mathf.Sqrt(i / 9f)), Vector3.one * 0.015f, 6, 4);
        }

        private static void BreadAndCheese(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(d.Colors.PaleWood)).Block(V(0f, 0.012f, 0f), V(0.52f, 0.024f, 0.3f), 0.008f).Paint(d.Vary(d.Colors.PaleWood)).Turn(V(-0.27f, 0.002f, 0f), 8, 0.028f, 0f, 0.028f, 0.02f);
            if (d.Variant == 3)
            {
                m.Push(V(0f, 0.004f, 0f), default, 0.94f);
                Ham(d, V(0f, 0.018f, 0f), 0.9f);
                m.Pop();
                return;
            }
            if (d.Variant != 1)
                CheeseWheel(d, V(0.13f, 0.024f, -0.03f), 0.1f);
            else
                for (int i = 0; i < 4; i++)
                    d.Thing("cheese", () => CheeseWedge(d, V(0.06f + i * 0.05f, 0.03f, -0.05f + (i % 2) * 0.05f), i * 34f));
            // A loaf, two slices cut from it.
            d.Thing("bread", () =>
            {
                m.Push(V(-0.12f, 0.066f, -0.02f), V(0f, 24f, 0f)).Paint(d.Vary(d.Colors.Bread)).Ball(V(-0.02f, 0f, 0f), V(0.11f, 0.05f, 0.062f), 9, 5).Pop();
                for (int i = 0; i < 2; i++)
                {
                    m.Push(V(-0.01f + i * 0.036f, 0.036f + i * 0.008f, 0.09f), V(80f, 24f + i * 12f, 0f)).Paint(Light(d.Colors.Bread, 0.45f)).Turn(V(0f, -0.007f, 0f), 9, 0.042f, 0f, 0.042f, 0.014f).Pop();
                    m.Push(V(-0.01f + i * 0.036f, 0.036f + i * 0.008f, 0.09f), V(80f, 24f + i * 12f, 0f)).Paint(d.Colors.Bread).Hoop(V(0f, -0.007f, 0f), 0.044f, 0.014f, 0.004f, 9).Pop();
                }
            });
            d.Thing("knife", () => Knife(d, V(0.12f, 0.03f, 0.11f), 96f, 0.17f));
            if (d.Variant == 2)
                d.Thing("grapes", () => Grapes(d, V(-0.02f, 0.045f, -0.09f)));
        }

        private static void BowlOfFruit(PropDesign d)
        {
            if (d.Variant < 2)
                FruitBowl(d, Vector3.zero, 0.17f);
            else
            {   // nuts in a wooden bowl, an apple beside it
                d.Thing("bowl", () => Cup(d.Into, Vector3.zero, 0.14f, 0.07f, d.Vary(d.Colors.Wood), Matte, d.Colors.DarkWood, 0.6f, 0.5f, 10));
                d.Thing("nuts", () => Nuts(d, V(0f, 0.06f, 0f), 0.11f), 2);
                d.Thing("apple", () => Apple(d, V(0.155f, 0.036f, 0.1f), 0.038f));
            }
        }

        private static void Nuts(PropDesign d, Vector3 at, float spread)
        {
            for (int i = 0; i < 16; i++)
                d.Into.Paint(d.Vary(d.Colors.PaleWood, 0.2f)).Ball(at + Round(i * 137.5f, spread * Mathf.Sqrt(i / 16f), 0.02f * (1f - i / 16f)), V(0.02f, 0.017f, 0.017f), 5, 4);
        }

        /// <summary>An apple around <paramref name="at"/>, with its stalk.</summary>
        private static void Apple(PropDesign d, Vector3 at, float size, Color? skin = null) =>
            d.Into.Paint(skin ?? new Color(0.72f, 0.14f, 0.1f), Glossy).Ball(at, Vector3.one * size, 7, 5).Paint(d.Colors.Bark).Rod(at + V(0f, size * 0.9f, 0f), at + V(size * 0.18f, size * 1.42f, 0f), size * 0.08f, null, 3);

        private static void BottlesAndMugs(PropDesign d)
        {
            PropMesh m = d.Into;
            Bottle(d, V(-0.16f, 0f, -0.07f), d.Dice.Between(0.27f, 0.33f), d.Vary(d.Colors.Glass), d.Variant != 1);
            Bottle(d, V(-0.05f, 0f, -0.1f), d.Dice.Between(0.24f, 0.3f), d.Vary(d.Colors.DarkLeaf));
            if (d.Variant % 2 == 0)
                Jug(d, V(0.14f, 0f, -0.06f), 0.24f, d.Vary(d.Colors.Clay));
            else
                Bottle(d, V(0.12f, 0.045f, -0.09f), 0.26f, d.Vary(d.Colors.Glass), false, V(0f, 24f, -90f));
            Mug(d, V(-0.1f, 0f, 0.08f), d.Vary(d.Colors.PaleWood), 200f, 0.8f);
            Mug(d, V(0.04f, 0f, 0.05f), d.Vary(d.Colors.PaleWood), 320f, d.Variant == 1 ? 0f : 0.7f);
            if (d.Variant > 1)
            {   // spilled
                m.Paint(d.Colors.Wine, Glossy);
                Blot(d, V(0.16f, 0.003f, 0.1f), 0.075f, 9);
                m.Push(V(0.2f, 0.035f, 0.08f), V(0f, 40f, 90f));
                Mug(d, V(0f, 0f, 0f), d.Vary(d.Colors.PaleWood), 90f, 0f);
                m.Pop();
            }
        }

        // ------------------------------------------------------------------ light, writing

        private static void CandlestickOnATable(PropDesign d)
        {
            if (d.Variant == 0)
            {   // candles that melted together on a saucer
                Dish(d, Vector3.zero, 0.09f, d.Colors.Copper, Metal);
                d.Into.Paint(d.Colors.Wax).Turn(V(0f, 0.008f, 0f), 9, 0.062f, 0f, 0.05f, 0.012f, 0.02f, 0.02f);
                Candle(d, V(-0.01f, 0.016f, 0.01f), 0.14f, 0.022f);
                Candle(d, V(0.034f, 0.014f, -0.014f), 0.08f, 0.018f);
                Candle(d, V(-0.036f, 0.014f, -0.024f), 0.055f, 0.018f);
                d.Burns(V(0f, 0.3f, 0f), 0.5f, 4.5f);
            }
            else
            {
                Candlestick(d, Vector3.zero, 0.2f + 0.05f * d.Variant, d.Variant);
                d.Burns(V(0f, 0.48f, 0f), 0.5f + 0.1f * d.Variant, 4.5f + 0.5f * d.Variant);
            }
        }

        private static void SkullAndCandle(PropDesign d)
        {
            PropMesh m = d.Into;
            Skull(d, V(0f, d.Variant == 1 ? 0.14f : 0.1f, 0f), V(0f, 14f * (d.Variant - 1), 0f), 1f, null, d.Variant != 2);
            float top = d.Variant == 1 ? 0.24f : 0.2f;
            d.Thing("candle", () =>
            {
                m.Paint(d.Colors.Wax).Turn(V(0f, top - 0.012f, -0.01f), 8, 0.052f, 0f, 0.04f, 0.018f, 0.02f, 0.024f);
                for (int i = 0; i < 4; i++)
                    m.Rod(V(0f, top, -0.01f) + Round(i * 90f + 30f, 0.04f), V(0f, top - 0.05f - 0.014f * i, -0.01f) + Round(i * 90f + 30f, 0.078f), 0.009f, 0.004f, 4);
                Candle(d, V(0f, top, -0.01f), 0.1f, 0.018f);
            });
            if (d.Variant == 1)
            {   // on a slab with a sign
                m.Paint(d.Colors.DarkStone).Block(V(0f, 0.02f, 0f), V(0.3f, 0.04f, 0.28f), 0.008f);
                m.Shine(d.LightOr(d.Colors.Curse), 1.5f);
                Emblem(d, V(0f, 0.022f, 0.142f), 0.028f, 7, 0.004f);
            }
            for (int s = -1; s <= 1; s += 2)
                Candle(d, V(s * 0.15f, 0f, 0.06f - 0.05f * d.Variant), 0.05f + 0.02f * (d.Variant + s), 0.018f, d.Variant != 0 || s > 0);
            d.Burns(V(0f, top + 0.2f, 0.06f), 0.45f, 4f);
        }

        private static void WritingThings(PropDesign d)
        {
            PropMesh m = d.Into;
            for (int i = 0; i < 5; i++)
                Sheet(d, V(-0.08f + 0.05f * (i % 3), i * 0.0045f, 0.02f * (i % 2) + 0.03f), i * 17f - 30f, 0.18f, 0.25f, i != 3);
            InkAndQuill(d, V(0.19f, 0f, -0.08f), d.Variant * 30f);
            if (d.Variant == 1 || d.Variant == 3)
                Roll(d, V(0.12f, 0f, 0.14f), 24f, 0.26f, 0.018f);
            if (d.Variant == 2)
            {
                d.Thing("spectacles", () => Spectacles(d, V(0.16f, 0.012f, 0.09f)));
                Candle(d, V(-0.22f, 0f, -0.12f), 0.1f, 0.02f);
                d.Burns(V(-0.2f, 0.26f, -0.08f), 0.35f, 3.5f);
            }
            else
            {   // a seal and its wax
                m.Paint(d.Colors.Cloth, Glossy).Turn(V(0.2f, 0f, 0.03f), 7, 0.018f, 0f, 0.016f, 0.006f).Rod(V(-0.24f, 0.01f, -0.1f), V(-0.18f, 0.01f, -0.13f), 0.009f, null, 5);
                d.Thing("seal", () => Seal(d, V(0.235f, 0f, 0.07f)));
            }
        }

        private static void Spectacles(PropDesign d, Vector3 at)
        {
            PropMesh m = d.Into.Paint(d.Colors.Brass, Metal);
            for (int s = -1; s <= 1; s += 2)
                Ring(m, at + V(s * 0.03f, 0f, 0f), 0.024f, 0.004f, V(0f, 0f, 0f), 9);
            m.Rod(at + V(-0.006f, 0.002f, 0f), at + V(0.006f, 0.002f, 0f), 0.002f, null, 3);
        }

        private static void Seal(PropDesign d, Vector3 at) =>
            d.Into.Paint(d.Colors.Brass, Metal).Turn(at, 7, 0.014f, 0f, 0.014f, 0.008f, 0.006f, 0.012f, 0.009f, 0.035f, 0.003f, 0.045f);

        private static void Compasses(PropDesign d, Vector3 at)
        {
            PropMesh m = d.Into.Paint(d.Colors.Brass, Metal);
            for (int s = -1; s <= 1; s += 2)
                m.Rod(at + V(0f, 0.15f, 0f), at + V(s * 0.035f, 0.014f, 0f), 0.005f, 0.001f, 4);
            m.Ball(at + V(0f, 0.155f, 0f), Vector3.one * 0.01f, 6, 4);
        }

        private static void TableBooks(PropDesign d)
        {
            // Every book is a real one: two piles of them, or one that lies open.
            if (d.Variant == 2)
            {
                d.Shows = BookShelfShows.OneOpenBook;
                d.Board(V(0f, 0.004f, 0f), 0.5f, 0.36f, 0.12f);
                InkAndQuill(d, V(0.25f, 0f, -0.13f), 40f);
                Candle(d, V(-0.25f, 0f, -0.14f), 0.12f, 0.02f);
                d.Burns(V(-0.2f, 0.28f, -0.1f), 0.35f, 3.5f);
                return;
            }
            d.Fill = 1f;
            d.Piles = 1f;
            d.Scrolls = 0f;
            d.Board(V(-0.12f, 0f, -0.03f), 0.35f, 0.27f, 0.36f, d.Variant == 0 ? 8f : -10f);
            d.Board(V(0.16f, 0f, 0.03f), 0.35f, 0.24f, d.Variant == 0 ? 0.12f : 0.2f, d.Variant == 0 ? 76f : 104f);
        }

        private static void MapsAndRolls(PropDesign d)
        {
            PropMesh m = d.Into;
            // A map that wants to roll up again, held by a stone and a cup.
            Color paper = d.Vary(d.Colors.Paper, 0.05f);
            d.Thing("map", () =>
            {
                m.Push(V(0f, 0f, 0.01f), V(0f, d.Variant * 9f - 8f, 0f));
                m.Paint(paper).Box(V(0f, 0.004f, 0f), V(0.46f, 0.004f, 0.32f));
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(d.Vary(paper, 0.05f)).Rod(V(s * 0.235f, 0.017f, -0.16f), V(s * 0.235f, 0.017f, 0.16f), 0.017f, null, 7);
                // Land, a river, a way with a cross at its end.
                m.Paint(Mix(paper, d.Colors.Leaf, 0.42f));
                Disc(m, V(-0.09f, 0.0095f, -0.04f), 0.075f, 9, 0.8f);
                Disc(m, V(0.1f, 0.0095f, 0.05f), 0.06f, 8, 1.2f);
                m.Paint(Mix(paper, d.Colors.Water, 0.6f));
                Vector3[] river = { V(-0.2f, 0.0135f, 0.1f), V(-0.08f, 0.0135f, 0.06f), V(0.0f, 0.0135f, -0.02f), V(0.07f, 0.0135f, -0.06f), V(0.2f, 0.0135f, -0.12f) };
                for (int i = 0; i < 4; i++)
                    Line(m, river[i], river[i + 1], 0.012f, 0.002f);
                m.Paint(d.Colors.Ink);
                for (int i = 0; i < 6; i++)
                    Line(m, V(-0.16f + i * 0.048f, 0.0175f, -0.1f + 0.026f * i + 0.012f * (i % 2)), V(-0.132f + i * 0.048f, 0.0175f, -0.09f + 0.026f * i), 0.005f, 0.002f);
                m.Paint(d.Colors.Blood);
                for (int s = -1; s <= 1; s += 2)
                    Line(m, V(0.14f - 0.016f, 0.0175f, 0.07f - s * 0.016f), V(0.14f + 0.016f, 0.0175f, 0.07f + s * 0.016f), 0.007f, 0.002f);
                m.Pop();
            });
            m.Paint(d.Colors.Stone).Rock(V(-0.18f, 0.03f, 0.13f), V(0.07f, 0.05f, 0.06f), 2);
            if (d.Variant == 0)
                CoinStack(d, V(0.17f, 0.008f, -0.1f), 5);
            else
                Mug(d, V(0.18f, 0.008f, -0.11f), d.Vary(d.Colors.PaleWood), 60f, 0.7f);
            for (int i = 0; i < 2 + d.Variant; i++)
                Roll(d, V(-0.02f + 0.03f * (i % 2), i == 2 ? 0.038f : i == 3 ? 0.038f : 0f, -0.2f + 0.045f * (i % 2)), 4f - i * 5f, 0.34f, 0.02f);
            if (d.Variant == 2)
                d.Thing("compasses", () => Compasses(d, V(0.02f, 0f, 0.06f)));
        }

        // ------------------------------------------------------------------ alchemy

        private static void AlchemyGlass(PropDesign d)
        {
            PropMesh m = d.Into;
            Color one = d.LightWasGiven ? d.Light : d.Variant == 0 ? d.Colors.Poison : d.Variant == 1 ? d.Colors.Magic : d.Variant == 2 ? d.Colors.Fire : d.Colors.Ice, two = d.Pick(d.Colors.Curse, d.Colors.Blood, d.Colors.Poison);
            // A flask over a little flame.
            m.Paint(d.Colors.Iron, Metal);
            for (int i = 0; i < 3; i++)
                m.Rod(V(-0.13f, 0f, -0.03f) + Round(i * 120f, 0.075f), V(-0.13f, 0.13f, -0.03f) + Round(i * 120f, 0.05f), 0.005f, null, 4);
            m.Hoop(V(-0.13f, 0.125f, -0.03f), 0.055f, 0.008f, 0.008f, 9);
            SmallFlame(d, V(-0.13f, 0.04f, -0.03f), 0.07f);
            m.Paint(d.Colors.Brass, Metal).Turn(V(-0.13f, 0f, -0.03f), 7, 0.03f, 0f, 0.026f, 0.03f, 0.008f, 0.04f);
            d.Fixed(() => Flask(d, V(-0.13f, 0.13f, -0.03f), 0.2f, one, 1.8f));   // (it is one with the tube)
            // A bent tube leads into the next.
            m.Paint(d.Colors.Glass, Glossy).Path(new[] { V(-0.13f, 0.32f, -0.03f), V(-0.1f, 0.38f, -0.03f), V(-0.02f, 0.37f, -0.03f), V(0.05f, 0.25f, -0.03f), V(0.07f, 0.16f, -0.03f) }, 0.009f, 0.007f, 5);
            Flask(d, V(0.07f, 0f, -0.03f), 0.17f, two, 1.2f);
            // Test tubes in a rack.
            m.Paint(d.Vary(d.Colors.Wood)).Box(V(0.19f, 0.008f, 0.08f), V(0.17f, 0.016f, 0.05f)).Box(V(0.19f, 0.085f, 0.08f), V(0.17f, 0.012f, 0.05f)).Box(V(0.112f, 0.046f, 0.08f), V(0.012f, 0.08f, 0.05f)).Box(V(0.268f, 0.046f, 0.08f), V(0.012f, 0.08f, 0.05f));
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = V(0.136f + i * 0.036f, 0.02f, 0.08f);
                d.Thing("flask", () => m.Shine(d.Pick(one, two, d.Colors.Fire, d.Colors.Poison), 1f).Rod(p, p + V(0f, 0.045f, 0f), 0.009f, null, 6).Paint(d.Colors.Glass, Glossy).Rod(p + V(0f, 0.045f, 0f), p + V(0f, 0.11f, 0f), 0.0105f, null, 6));
            }
            // A mortar.
            if (d.Variant % 2 == 0)
                d.Thing("mortar", () => Mortar(d, V(-0.03f, 0f, 0.12f)));
            else
                Sheet(d, V(-0.05f, 0f, 0.13f), 14f, 0.15f, 0.11f);
            d.Shines(V(-0.1f, 0.4f, 0.1f), one, 0.4f, 3.5f);
        }

        private static void Mortar(PropDesign d, Vector3 at)
        {
            Cup(d.Into, at, 0.045f, 0.055f, d.Colors.PaleStone, Matte, d.Colors.Leaf, 0.5f, 0.7f, 8);
            d.Into.Paint(d.Colors.PaleStone).Rod(at + V(-0.005f, 0.03f, 0f), at + V(0.04f, 0.1f, 0.02f), 0.011f, 0.007f, 6);
        }

        private static void PotionBottles(PropDesign d)
        {
            Color[] colors = { d.Colors.Blood, d.Colors.Magic, d.Colors.Poison, d.Colors.Curse, d.Colors.Fire, d.Colors.Ice };
            int count = 3 + d.Variant;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = V((i - (count - 1) * 0.5f) * 0.075f, 0f, i % 2 == 0 ? -0.05f : 0.05f);
                Color c = colors[(i * 2 + d.Variant) % colors.Length];
                if (i % 3 == 2)
                    Bottle(d, p, 0.17f, Mix(d.Colors.Glass, c, 0.6f));
                else
                    Flask(d, p, d.Dice.Between(0.12f, 0.2f), c, 1.5f);
            }
            d.Shines(V(0f, 0.3f, 0.12f), d.LightOr(colors[d.Variant % colors.Length]), 0.3f, 3f);
        }

        // ------------------------------------------------------------------ work, play, treasure

        private static void SmallTools(PropDesign d)
        {
            PropMesh m = d.Into;
            Hammer(d, V(-0.24f, 0.022f, 0.05f), V(90f, 62f, 0f), 0.3f, 0.09f);
            switch (d.Variant)
            {
                case 0:   // chisels, a plane
                    for (int i = 0; i < 3; i++)
                        d.Thing("chisel", () => Chisel(d, V(-0.12f + i * 0.055f, 0.014f, 0.06f), 0.012f + 0.006f * i));
                    d.Thing("plane", () => m.Paint(d.Vary(d.Colors.Wood)).Block(V(0.17f, 0.03f, -0.04f), V(0.06f, 0.055f, 0.24f), 0.01f, V(0f, 20f, 0f)).Paint(d.Colors.Steel, Metal).Box(V(0.17f, 0.07f, -0.02f), V(0.04f, 0.07f, 0.005f), V(-40f, 20f, 0f)).Paint(d.Colors.DarkWood).Rod(V(0.142f, 0.055f, -0.12f), V(0.142f, 0.095f, -0.12f), 0.014f, 0.01f, 6));
                    for (int i = 0; i < 6; i++)
                        m.Paint(Light(d.Colors.PaleWood, 0.2f)).Turn(V(0.02f + 0.04f * i, 0f, -0.13f + 0.02f * (i % 3)), 6, 0.016f, 0f, 0.016f, 0.012f, 0.012f, 0.012f, 0.012f, 0f);
                    break;
                case 1:   // tongs, nails
                    d.Thing("tongs", () => Tongs(d, V(0.02f, 0.012f, 0f)));
                    Jar(d, V(0.2f, 0f, -0.08f), 0.1f, d.Colors.Clay, 2);
                    for (int i = 0; i < 11; i++)
                        m.Paint(d.Colors.Steel, Metal).Rod(V(0.19f, 0.004f, 0.06f) + Round(i * 137.5f, 0.05f * Mathf.Sqrt(i / 11f)), V(0.19f, 0.004f, 0.06f) + Round(i * 137.5f + 40f, 0.05f * Mathf.Sqrt(i / 11f) + 0.035f), 0.0025f, 0.0008f, 4);
                    break;
                case 2:   // a saw, a rule
                    d.Thing("saw", () => HandSaw(d, V(0.06f, 0.006f, 0.02f), 24f));
                    m.Paint(d.Colors.Brass, Metal).Box(V(0.12f, 0.005f, 0.16f), V(0.26f, 0.004f, 0.022f), V(0f, -6f, 0f)).Box(V(0.0f, 0.005f, 0.13f), V(0.022f, 0.004f, 0.08f), V(0f, -6f, 0f));
                    break;
                default:   // cogs and a magnifying glass
                    d.Thing("cog", () => Cog(d, V(0.02f, 0.012f, 0.07f), 0.05f, d.Colors.Brass, V(0f, 10f, 0f), 0.014f));
                    d.Thing("cog", () => Cog(d, V(0.1f, 0.012f, 0.0f), 0.036f, d.Colors.Copper, V(0f, 30f, 0f), 0.014f));
                    d.Thing("cog", () => Cog(d, V(0.05f, 0.026f, -0.06f), 0.045f, d.Colors.Steel, V(12f, 0f, 0f), 0.012f));
                    d.Thing("magnifier", () =>
                    {
                        Ring(m.Paint(d.Colors.Brass, Metal), V(0.2f, 0.012f, 0.06f), 0.042f, 0.012f, default, 11);
                        m.Paint(d.Colors.Glass, Glossy);
                        Disc(m, V(0.2f, 0.014f, 0.06f), 0.038f, 11);
                        m.Paint(d.Colors.DarkWood).Rod(V(0.2f, 0.012f, 0.1f), V(0.2f, 0.012f, 0.2f), 0.009f, null, 6);
                    });
                    break;
            }
        }

        /// <summary>A chisel that lies there; its handle begins at <paramref name="at"/> and points to +z.</summary>
        private static void Chisel(PropDesign d, Vector3 at, float width) =>
            d.Into.Paint(d.Vary(d.Colors.PaleWood)).Rod(at + V(0f, 0f, 0.09f), at, 0.013f, 0.01f, 6).Paint(d.Colors.Steel, Metal).Box(at + V(0f, 0f, -0.06f), V(width, 0.005f, 0.12f));

        private static void Tongs(PropDesign d, Vector3 at)
        {
            for (int s = -1; s <= 1; s += 2)
                d.Into.Paint(d.Colors.Iron, Metal).Path(new[] { at + V(s * 0.03f, 0f, 0.16f), at + V(s * 0.006f, 0f, -0.02f), at + V(-s * 0.024f, 0f, -0.08f), at + V(-s * 0.006f, 0f, -0.14f) }, 0.007f, null, 5);
        }

        private static void HandSaw(PropDesign d, Vector3 at, float yaw)
        {
            PropMesh m = d.Into;
            m.Paint(d.Colors.Steel, Metal).Push(at, V(90f, yaw, 0f)).Plate(new[] { new Vector2(-0.16f, 0.035f), new Vector2(0.17f, 0.02f), new Vector2(0.17f, -0.015f), new Vector2(-0.16f, -0.045f) }, 0.004f).Pop();
            m.Paint(d.Colors.Wood).Push(at + V(0f, 0.006f, 0f), V(0f, yaw, 0f)).Block(V(-0.2f, 0f, 0f), V(0.09f, 0.022f, 0.1f), 0.008f).Pop();
        }

        private static void DiceAndCards(PropDesign d)
        {
            PropMesh m = d.Into;
            d.Thing("cards", () => Cards(d));
            d.Thing("dice", () => DiceThrown(d));
            CoinStack(d, V(0.17f, 0f, -0.05f), 6 + d.Variant);
            CoinStack(d, V(0.13f, 0f, -0.1f), 3, d.Colors.Silver);
            CoinStack(d, V(-0.17f, 0f, 0.09f), 4 + d.Variant, d.Colors.Copper);
            if (d.Variant == 1)
            {   // the dice cup
                d.Thing("mug", () => Cup(m, V(-0.04f, 0f, 0.12f), 0.035f, 0.09f, d.Colors.Leather, Matte, d.Colors.Soot, 0.2f, 0.9f, 8));
            }
            else if (d.Variant == 2)
                Mug(d, V(-0.17f, 0f, -0.11f), d.Colors.PaleWood, 200f, 0.7f);
        }

        private static void Cards(PropDesign d)
        {
            PropMesh m = d.Into;
            for (int i = 0; i < 7; i++)
            {
                m.Push(V(-0.1f + (i % 4) * 0.055f, 0.003f + i * 0.0045f, -0.06f + i / 4 * 0.09f), V(0f, i * 23f - 40f, 0f)).Paint(d.Vary(d.Colors.Paper, 0.04f)).Box(Vector3.zero, V(0.055f, 0.002f, 0.085f));
                m.Paint(i % 2 == 0 ? d.Colors.Cloth : d.Colors.Ink).Push(V(0f, 0.0025f, 0f), V(-90f, 0f, 0f)).Plate(Scaled(Diamond, 0.014f, 0.02f), 0.003f).Pop().Pop();
            }
        }

        private static void DiceThrown(PropDesign d)
        {
            PropMesh m = d.Into;
            for (int i = 0; i < 3; i++)
            {
                m.Push(V(0.03f + i * 0.045f, 0.013f, 0.1f - 0.03f * (i % 2)), V(0f, i * 40f, 0f)).Paint(d.Colors.Bone).Block(Vector3.zero, Vector3.one * 0.025f, 0.004f).Paint(d.Colors.Ink);
                for (int k = 0; k <= i; k++)
                    m.Box(V((k - i * 0.5f) * 0.007f, 0.0127f, (k - i * 0.5f) * 0.007f), V(0.004f, 0.001f, 0.004f));
                m.Pop();
            }
        }

        private static void Vase(PropDesign d, Color clay)
        {
            PropMesh m = d.Into;
            m.Paint(clay, Glossy).Turn(Vector3.zero, 9, 0.045f, 0f, 0.075f, 0.07f, 0.07f, 0.13f, 0.034f, 0.2f, 0.05f, 0.24f, 0.042f, 0.24f, 0.026f, 0.2f);
            m.Paint(d.Colors.Gold, Metal).Hoop(V(0f, 0.1f, 0f), 0.075f, 0.008f, 0.004f, 9);
        }

        private static void FlowerVase(PropDesign d)
        {
            PropMesh m = d.Into;
            bool dead = d.Variant == 3;
            // (Whoever takes the vase takes the flowers.)
            d.Thing("vase", () =>
            {
                Vase(d, d.Vary(d.Pick(d.Colors.Glaze, d.Colors.Clay, d.Colors.PaleStone)));
                for (int i = 0; i < 8; i++)
                {
                    Vector3 to = Round(i * 137.5f, 0.03f + 0.11f * Mathf.Sqrt(i / 8f), 0.5f - 0.13f * (i / 8f));
                    Color stalk = dead ? Mix(d.Colors.Bark, d.Colors.Straw, 0.4f) : d.Vary(d.Colors.Leaf);
                    if (dead)
                        to.y -= 0.06f + 0.05f * (i % 2);
                    m.Paint(stalk).Path(new[] { V(0f, 0.2f, 0f), Vector3.Lerp(V(0f, 0.24f, 0f), to, 0.5f) + V(0f, dead ? 0.08f : 0.03f, 0f), to }, 0.005f, 0.004f, 4);
                    m.Leaf(Vector3.Lerp(V(0f, 0.24f, 0f), to, 0.4f), Vector3.Lerp(V(0f, 0.24f, 0f), to, 0.4f) + Round(i * 137.5f + 60f, 0.09f, 0.02f), 0.03f, 0f, 2);
                    Color petals = dead ? d.Vary(Mix(d.Colors.Flower, d.Colors.Bark, 0.7f)) : d.Vary(d.Pick(d.Colors.Flower, d.Colors.OtherFlower, d.Colors.Linen));
                    m.Push(to, V(20f, i * 137.5f, 0f));
                    for (int k = 0; k < 5; k++)
                        m.Paint(petals).Leaf(Vector3.zero, Round(k * 72f, 0.042f, dead ? -0.03f : 0.014f), 0.034f, 0f, 2);
                    m.Paint(dead ? d.Colors.Bark : d.Colors.OtherFlower).Ball(V(0f, 0.006f, 0f), V(0.012f, 0.009f, 0.012f), 6, 3).Pop();
                }
            });
            if (dead)
                for (int i = 0; i < 6; i++)
                    m.Paint(d.Vary(Mix(d.Colors.Flower, d.Colors.Bark, 0.7f))).Leaf(Round(i * 60f, 0.1f, 0.006f), Round(i * 60f + 12f, 0.14f, 0.009f), 0.026f, 0f, 2);
        }

        private static void JewelBox(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Variant == 1 ? d.Colors.Silver : d.Colors.DarkWood);
            PaintFinish f = d.Variant == 1 ? Metal : Matte;
            const float w = 0.24f, h = 0.1f, dep = 0.16f;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(wood, f).Box(V(s * (w * 0.5f - 0.006f), h * 0.5f, 0f), V(0.012f, h, dep)).Box(V(0f, h * 0.5f, s * (dep * 0.5f - 0.006f)), V(w - 0.02f, h, 0.012f));
            m.Paint(d.Colors.Cloth).Box(V(0f, 0.03f, 0f), V(w - 0.02f, 0.06f, dep - 0.02f));
            m.Paint(d.Colors.Gold, Metal);
            for (int s = -1; s <= 1; s += 2)
                for (int k = -1; k <= 1; k += 2)
                    m.Box(V(s * w * 0.49f, h * 0.5f, k * dep * 0.48f), V(0.018f, h + 0.006f, 0.02f));
            // The lid is open.
            m.Push(V(0f, h, -dep * 0.5f), V(-112f, 0f, 0f)).Paint(wood, f).Box(V(0f, 0.014f, dep * 0.5f), V(w, 0.028f, dep)).Paint(d.Colors.Cloth).Box(V(0f, -0.002f, dep * 0.5f), V(w - 0.03f, 0.008f, dep - 0.03f)).Pop();
            for (int i = 0; i < 9; i++)
                Jewel(d, V(d.Dice.Between(-0.085f, 0.085f), 0.07f + 0.008f * (i % 3), d.Dice.Between(-0.05f, 0.05f)), d.Dice.Between(0.018f, 0.032f), i + d.Variant, V(i * 30f, i * 50f, 20f));
            d.Thing("gold_ring", () => Ring(m.Paint(d.Colors.Gold, Metal), V(-0.05f, 0.08f, 0.02f), 0.026f, 0.007f, V(70f, 20f, 0f), 9));
            d.Thing("pearls", () =>
            {   // a string of them over the edge
                m.Paint(d.Colors.Linen, Glossy);
                for (int i = 0; i < 15; i++)
                {
                    float t = i / 14f;
                    Vector3 p = t < 0.35f ? V(0.02f + t * 0.1f, 0.082f + 0.05f * t, -0.02f + t * 0.24f) : t < 0.62f ? V(0.055f + 0.04f * t, 0.1f - (t - 0.35f) * 0.33f, 0.09f) : V(0.08f + 0.08f * (t - 0.62f) * 2f, 0.009f, 0.1f + 0.05f * Mathf.Sin((t - 0.62f) * 7f));
                    m.Ball(p, Vector3.one * 0.009f, 6, 4);
                }
            });
            Coins(d, V(-0.12f, 0f, 0.13f), 0.07f, 6);
        }

        private static readonly string[] SmallFigures = { "golden_idol", "stone_figurine", "ivory_elephant", "copper_cat", "crystal_obelisk" };

        private static void Statuette(PropDesign d)
        {
            d.Thing(SmallFigures[d.Variant % SmallFigures.Length], () => SmallFigure(d, d.Variant % SmallFigures.Length));
            if (d.Variant % SmallFigures.Length == 4)
                d.Shines(V(0f, 0.38f, 0.1f), d.LightOr(d.Colors.Magic), 0.25f, 3f);
        }

        private static void SmallFigure(PropDesign d, int which)
        {
            PropMesh m = d.Into;
            Color c = d.Vary(which == 0 ? d.Colors.Gold : which == 1 ? d.Colors.PaleStone : which == 2 ? d.Colors.Bone : which == 3 ? d.Colors.Copper : d.Colors.Crystal);
            PaintFinish f = which == 0 || which == 3 ? Metal : which == 4 ? Glossy : Matte;
            m.Paint(d.Colors.DarkStone, Glossy).Block(V(0f, 0.02f, 0f), V(0.14f, 0.04f, 0.14f), 0.008f);
            switch (which)
            {
                case 0: Figure(d, V(0f, 0.04f, 0f), 0f, 0.17f, c, Pose.Offering, Head.Crown, true, Metal); break;
                case 1: Figure(d, V(0f, 0.04f, 0f), 0f, 0.18f, c, Pose.Folded, Head.Hood, true); break;
                case 2:   // an elephant
                    m.Paint(c).Ball(V(0f, 0.15f, -0.012f), V(0.05f, 0.05f, 0.07f), 8, 5).Ball(V(0f, 0.18f, 0.062f), V(0.034f, 0.038f, 0.034f), 7, 5).Path(new[] { V(0f, 0.17f, 0.09f), V(0f, 0.12f, 0.108f), V(0f, 0.085f, 0.104f), V(0f, 0.08f, 0.12f) }, 0.014f, 0.007f, 6);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(c).Rod(V(s * 0.028f, 0.13f, 0.03f), V(s * 0.03f, 0.04f, 0.034f), 0.018f, null, 6).Rod(V(s * 0.028f, 0.13f, -0.05f), V(s * 0.03f, 0.04f, -0.054f), 0.018f, null, 6);
                        m.Paint(Dark(c, 0.85f)).Leaf(V(s * 0.03f, 0.2f, 0.05f), V(s * 0.075f, 0.155f, 0.036f), 0.055f, 0f, 2);
                        m.Paint(d.Colors.Linen).Rod(V(s * 0.016f, 0.155f, 0.09f), V(s * 0.022f, 0.14f, 0.12f), 0.005f, 0.002f, 4);
                    }
                    break;
                case 3:   // a cat that sits
                    m.Paint(c, f);
                    Loft(m, V(0f, 0.04f, -0.01f), 8, 0.042f, 0.05f, 0f, 0f, 0.046f, 0.054f, 0.03f, 0f, 0.034f, 0.036f, 0.11f, 0.014f, 0.022f, 0.022f, 0.16f, 0.02f);
                    m.Ball(V(0f, 0.222f, 0.018f), V(0.03f, 0.028f, 0.03f), 8, 5).Path(new[] { V(0.03f, 0.05f, -0.04f), V(0.06f, 0.05f, 0f), V(0.045f, 0.048f, 0.045f) }, 0.009f, 0.006f, 5);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(c, f).Rod(V(s * 0.018f, 0.24f, 0.012f), V(s * 0.024f, 0.278f, 0.01f), 0.012f, 0f, 4).Rod(V(s * 0.016f, 0.13f, 0.03f), V(s * 0.018f, 0.042f, 0.046f), 0.011f, 0.012f, 6);
                        Gem(m, V(s * 0.012f, 0.226f, 0.046f), 0.008f, Jewels[1], default);
                    }
                    break;
                default:   // an obelisk of crystal
                    m.Paint(c, f).Post(V(0f, 0.04f, 0f), V(0.055f, 0.24f, 0.055f), V(0f, 45f, 0f), new Vector2(0.6f, 0.6f)).Post(V(0f, 0.28f, 0f), V(0.033f, 0.05f, 0.033f), V(0f, 45f, 0f), new Vector2(0.02f, 0.02f));
                    m.Shine(d.LightOr(d.Colors.Magic), 1.8f).Ball(V(0f, 0.352f, 0f), Vector3.one * 0.016f, 6, 4);
                    break;
            }
        }
    }
}
