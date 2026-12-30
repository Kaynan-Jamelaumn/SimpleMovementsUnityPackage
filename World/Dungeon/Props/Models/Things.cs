using System;
using UnityEngine;

namespace ProceduralDungeon
{
    // Everyday things one by one, as they are carried and lie on the ground: the item's model and the picture in the bag. They are
    // drawn with the very shapes that stand on the tables and shelves of a dungeon.
    public static partial class PropModels
    {
        /// <summary>
        /// Draws one thing, standing or lying on the ground at the origin: an everyday thing ("bread", "goods:bread") or a herb
        /// ("ingredient:nightcap"). False = nothing is known of its look.
        /// </summary>
        public static bool DrawThing(PropDesign d, string id)
        {
            if (d == null || string.IsNullOrEmpty(id))
                return false;
            if (id.StartsWith(AlchemyItems.IngredientPrefix, StringComparison.Ordinal))
                return DrawHerb(d, id.Substring(AlchemyItems.IngredientPrefix.Length));
            if (id.StartsWith(Goods.Prefix, StringComparison.Ordinal))
                id = id.Substring(Goods.Prefix.Length);
            PropMesh m = d.Into;
            PropPalette c = d.Colors;
            switch (id)
            {
                // ---- food
                case "bread": Loaf(d, V(0f, 0.058f, 0f), 14f); break;
                case "cheese_wheel": CheeseWheel(d, Vector3.zero, 0.13f); break;
                case "cheese": CheeseWedge(d, Vector3.zero, 24f); break;
                case "ham": SmokedHam(d, V(0f, 0.1f, 0f), 78f); break;
                case "roast_leg": RoastLeg(d, V(0f, -0.01f, 0f)); break;
                case "fish": Fish(d, V(0f, 0.012f, 0f), V(90f, 24f, 0f), 0.36f); break;
                case "pear":
                    m.Paint(new Color(0.66f, 0.72f, 0.2f), Glossy).Turn(Vector3.zero, 9, 0.018f, 0f, 0.038f, 0.018f, 0.042f, 0.036f, 0.03f, 0.062f, 0.018f, 0.082f, 0.008f, 0.094f);
                    m.Paint(c.Bark).Rod(V(0f, 0.092f, 0f), V(0.008f, 0.116f, 0f), 0.003f, null, 3);
                    break;
                case "plum": Apple(d, V(0f, 0.028f, 0f), 0.028f, new Color(0.3f, 0.12f, 0.32f)); break;
                case "berries": BerryTwig(d, new Color(0.75f, 0.08f, 0.1f), 9); break;
                case "nuts": Nuts(d, V(0f, 0.017f, 0f), 0.055f); break;
                case "mushroom":
                    Toadstool(d, V(-0.02f, 0f, 0f), 0.09f, 0.045f, new Color(0.5f, 0.32f, 0.18f), c.Linen);
                    Toadstool(d, V(0.045f, 0f, 0.02f), 0.06f, 0.032f, new Color(0.55f, 0.36f, 0.2f), c.Linen);
                    break;
                case "truffle": Truffle(d, V(0f, 0.034f, 0f), 0.085f, 1); break;
                case "great_egg": m.Paint(d.Vary(Mix(c.Linen, c.Clay, 0.25f)), Glossy).Ball(V(0f, 0.18f, 0f), V(0.13f, 0.18f, 0.13f), 10, 7); break;
                case "dried_meat":
                    for (int i = 0; i < 3; i++)
                        m.Paint(d.Vary(c.Meat * 0.8f)).Cloth(1, 4, (x, y) => V(-0.045f + i * 0.045f + (x - 0.5f) * 0.036f, 0.008f + 0.012f * Mathf.Sin(y * 7f + i) + 0.012f, (y - 0.5f) * (0.2f + 0.02f * i)));
                    break;
                case "stew": Stew(d, Vector3.zero); break;
                case "pickles": Jar(d, Vector3.zero, 0.2f, new Color(0.45f, 0.58f, 0.24f), 1); break;
                case "jam": Jar(d, Vector3.zero, 0.15f, new Color(0.42f, 0.08f, 0.16f), 1); break;
                case "healing_herb": Bunch(d, 5, 0.2f, c.Leaf, (tip, i) => Petals(d, tip, c.OtherFlower, c.Linen, 0.03f), c.Leaf); break;
                case "rare_herb": Bunch(d, 4, 0.24f, c.DarkLeaf, (tip, i) => Petals(d, tip, new Color(0.4f, 0.75f, 1f), Color.white, 0.045f, 1.5f), c.DarkLeaf); break;

                // ---- drink
                case "ale": Mug(d, Vector3.zero, c.PaleWood, 0f, 0.86f, new Color(0.82f, 0.52f, 0.14f)); break;
                case "wine": Bottle(d, Vector3.zero, 0.3f, new Color(0.2f, 0.3f, 0.16f)); break;
                case "water_jug": Jug(d, Vector3.zero, 0.24f, c.Glaze); break;
                case "milk_jug": Jug(d, Vector3.zero, 0.24f, Light(c.Linen, 0.3f)); break;

                // ---- plates, pots and bottles
                case "tankard": Mug(d, Vector3.zero, c.PaleWood, 0f, 0f); break;
                case "wooden_plate": Dish(d, Vector3.zero, 0.12f, c.PaleWood); break;
                case "clay_plate": Dish(d, Vector3.zero, 0.12f, c.Clay, Glossy); break;
                case "copper_plate": Dish(d, Vector3.zero, 0.12f, c.Copper, Metal); break;
                case "silver_plate": Dish(d, Vector3.zero, 0.12f, c.Silver, Metal); break;
                case "gold_plate": Dish(d, Vector3.zero, 0.12f, c.Gold, Metal); break;
                case "knife": Knife(d, V(0f, 0.005f, -0.03f), 34f, 0.12f); break;
                case "spoon": m.Paint(c.Steel, Metal).Rod(V(0.05f, 0.006f, 0.06f), V(-0.02f, 0.006f, -0.03f), 0.004f, null, 5).Ball(V(-0.034f, 0.008f, -0.048f), V(0.02f, 0.006f, 0.022f), 7, 3); break;
                case "bowl": Cup(m, Vector3.zero, 0.085f, 0.055f, c.Wood, Matte, c.DarkWood, 0.2f, 0.5f, 10); break;
                case "metal_bowl": Cup(m, Vector3.zero, 0.12f, 0.06f, c.Brass, Metal, Dark(c.Brass, 0.6f), 0.3f, 0.4f, 11); break;
                case "jug": Jug(d, Vector3.zero, 0.24f, c.Clay); break;
                case "jar": Jar(d, Vector3.zero, 0.2f, c.Clay); break;
                case "metal_jar": Jar(d, Vector3.zero, 0.3f, c.Brass, 2, Metal); break;
                case "vase": Vase(d, c.Glaze); break;
                case "empty_bottle": Bottle(d, Vector3.zero, 0.28f, c.Glass, false); break;
                case "empty_flask": m.Paint(c.Glass, Glossy).Turn(Vector3.zero, 9, 0.03f, 0f, 0.05f, 0.022f, 0.054f, 0.05f, 0.04f, 0.082f, 0.014f, 0.104f, 0.013f, 0.15f, 0.02f, 0.16f); break;
                case "mortar": Mortar(d, Vector3.zero); break;
                case "basket": Basket(d, Vector3.zero, 0.15f, 0.17f, true); break;
                case "pan":
                    m.Paint(c.Iron, Metal).Turn(V(-0.08f, 0f, 0f), 11, 0.1f, 0f, 0.12f, 0.035f, 0.11f, 0.035f, 0.094f, 0.01f).Box(V(0.13f, 0.03f, 0f), V(0.2f, 0.012f, 0.026f), V(0f, 0f, 5f));
                    break;
                case "cooking_pot": CookingPot(d, Vector3.zero, 0.15f, c.Copper, null); break;
                case "brass_goblet": Goblet(d, Vector3.zero, c.Brass, 0.16f, false); break;
                case "silver_goblet": Goblet(d, Vector3.zero, c.Silver, 0.16f, false); break;
                case "gold_goblet": Goblet(d, Vector3.zero, c.Gold, 0.18f, false); break;

                // ---- light
                case "candle": Candle(d, Vector3.zero, 0.16f, 0.024f, false); break;
                case "brass_candlestick": CandlestickOf(d, Vector3.zero, 0.24f, c.Brass, 1, false); break;
                case "silver_candlestick": CandlestickOf(d, Vector3.zero, 0.26f, c.Silver, 3, false); break;
                case "gold_candlestick": CandlestickOf(d, Vector3.zero, 0.28f, c.Gold, 1, false); break;
                case "lantern": LanternBody(d, c.Iron, false); break;
                case "oil_lamp":
                    m.Paint(c.Brass, Metal).Turn(Vector3.zero, 9, 0.07f, 0f, 0.06f, 0.02f, 0.02f, 0.04f, 0.02f, 0.12f, 0.055f, 0.15f, 0.05f, 0.18f, 0.016f, 0.2f);
                    m.Paint(c.Glass, Glossy).Turn(V(0f, 0.2f, 0f), 8, 0.024f, 0f, 0.034f, 0.04f, 0.02f, 0.11f);
                    break;

                // ---- tools
                case "hammer": Hammer(d, V(-0.15f, 0.028f, 0.03f), V(0f, 12f, -90f), 0.32f, 0.12f); break;
                case "saw": HandSaw(d, V(0.03f, 0.01f, 0f), 14f); break;
                case "chisel": Chisel(d, V(0f, 0.014f, 0f), 0.02f); break;
                case "plane":
                    m.Paint(c.Wood).Block(V(0f, 0.03f, 0f), V(0.24f, 0.055f, 0.06f), 0.01f).Paint(c.Steel, Metal).Box(V(0.02f, 0.066f, 0f), V(0.005f, 0.07f, 0.04f), V(0f, 0f, 38f)).Paint(c.DarkWood).Rod(V(0.09f, 0.055f, 0f), V(0.09f, 0.095f, 0f), 0.014f, 0.01f, 6);
                    break;
                case "tongs": Tongs(d, V(0f, 0.008f, 0f)); break;
                case "compasses": Compasses(d, Vector3.zero); break;
                case "compass":
                    m.Paint(c.Brass, Metal).Turn(Vector3.zero, 12, 0.05f, 0f, 0.05f, 0.02f, 0.041f, 0.02f, 0.041f, 0.013f).Paint(c.Paper);
                    Disc(m, V(0f, 0.0145f, 0f), 0.04f, 12);
                    m.Paint(c.Cloth).Box(V(0f, 0.017f, 0.014f), V(0.009f, 0.004f, 0.032f), V(0f, 0f, 0f)).Paint(c.Ink).Box(V(0f, 0.017f, -0.014f), V(0.009f, 0.004f, 0.032f));
                    break;
                case "spectacles": Spectacles(d, V(0f, 0.005f, 0f)); break;
                case "quill": InkAndQuill(d, Vector3.zero); break;
                case "seal": Seal(d, Vector3.zero); break;
                case "rope": RopeCoil(d, Vector3.zero, 0.15f, 3); break;
                case "broom": SweepingThing(d, V(0f, 0.03f, 0.1f), V(-10f, 0f, -4f), false); break;
                case "mop": SweepingThing(d, V(0f, 0.03f, 0.1f), V(-10f, 0f, -4f), true); break;
                case "cog": Cog(d, V(0f, 0.012f, 0f), 0.06f, c.Brass, V(0f, 10f, 0f), 0.016f); break;

                // ---- worth something
                case "gold_ring":
                    Ring(m.Paint(c.Gold, Metal), V(0f, 0.022f, 0f), 0.018f, 0.0055f, V(74f, 24f, 0f), 12);
                    Gem(m, V(0.005f, 0.042f, -0.004f), 0.01f, Jewels[0]);
                    break;
                case "pearls":
                    m.Paint(Light(c.Linen, 0.3f), Glossy);
                    for (int i = 0; i < 22; i++)
                        m.Ball(Round(i * 360f / 22f, 0.058f + 0.01f * Mathf.Sin(i * 1.1f), 0.008f), Vector3.one * 0.0085f, 6, 4);
                    break;
                case "pearl": m.Paint(Light(c.Linen, 0.4f), Glossy).Ball(V(0f, 0.016f, 0f), Vector3.one * 0.016f, 10, 7); break;
                case "great_pearl": m.Paint(Mix(c.Linen, new Color(0.7f, 0.85f, 1f), 0.45f), Glossy).Ball(V(0f, 0.08f, 0f), Vector3.one * 0.08f, 12, 8); break;
                case "ruby": Gem(m, V(0f, 0.02f, 0f), 0.036f, Jewels[0]); break;
                case "sapphire": Gem(m, V(0f, 0.02f, 0f), 0.036f, Jewels[1]); break;
                case "emerald": Gem(m, V(0f, 0.02f, 0f), 0.036f, Jewels[2]); break;
                case "amethyst": Gem(m, V(0f, 0.02f, 0f), 0.036f, Jewels[3]); break;
                case "diamond": Gem(m, V(0f, 0.02f, 0f), 0.036f, Jewels[4]); break;
                case "great_gem": m.Paint(c.Crystal, Glossy).Turn(Vector3.zero, 8, 0.012f, 0f, 0.075f, 0.08f, 0.056f, 0.12f, 0.02f, 0.126f); break;
                case "circlet": Crown(d, Vector3.zero, c.Gold); break;
                case "golden_mask": Mask(d, V(0f, 0.17f, 0f), V(-12f, 0f, 0f), c.Gold); break;
                case "golden_idol": SmallFigure(d, 0); break;
                case "stone_figurine": SmallFigure(d, 1); break;
                case "ivory_elephant": SmallFigure(d, 2); break;
                case "copper_cat": SmallFigure(d, 3); break;
                case "crystal_obelisk": SmallFigure(d, 4); break;

                // ---- whatever else lies about
                case "skull": Skull(d, Vector3.zero); break;
                case "dice":
                    for (int i = 0; i < 2; i++)
                    {
                        m.Push(V(-0.022f + i * 0.044f, 0.0145f, 0.012f * i), V(0f, 24f + i * 46f, 0f)).Paint(c.Bone).Block(Vector3.zero, Vector3.one * 0.028f, 0.004f).Paint(c.Ink);
                        for (int k = 0; k < 2 + i; k++)
                        {
                            float p = (k - (1f + i) * 0.5f) * 0.008f;
                            m.Box(V(p, 0.0142f, p), V(0.005f, 0.001f, 0.005f)).Box(V(p, p, 0.0142f), V(0.005f, 0.005f, 0.001f));
                        }
                        m.Pop();
                    }
                    break;
                case "cards":
                    for (int i = 0; i < 4; i++)
                    {
                        m.Push(V(-0.045f + i * 0.03f, 0.003f + i * 0.003f, Mathf.Abs(i - 1.5f) * 0.008f), V(0f, -24f + i * 16f, 0f)).Paint(d.Vary(c.Paper, 0.04f)).Box(Vector3.zero, V(0.055f, 0.002f, 0.085f));
                        m.Paint(i % 2 == 0 ? c.Cloth : c.Ink).Push(V(0f, 0.0025f, 0f), V(-90f, 0f, 0f)).Plate(Scaled(Diamond, 0.014f, 0.02f), 0.003f).Pop().Pop();
                    }
                    break;
                case "shell": Scallop(d, V(0f, 0.005f, -0.05f), V(-10f, 0f, 0f), 0.2f, Mix(c.Coral, c.Linen, 0.6f)); break;
                case "starfish": Starfish(d, V(0f, 0.012f, 0f), 0.09f, c.Coral); break;
                case "horseshoe":
                    m.Paint(c.Iron * 1.25f, Metal).Path(new[] { V(-0.045f, 0.01f, 0.07f), V(-0.062f, 0.01f, 0f), V(-0.04f, 0.01f, -0.055f), V(0f, 0.01f, -0.075f), V(0.04f, 0.01f, -0.055f), V(0.062f, 0.01f, 0f), V(0.045f, 0.01f, 0.07f) }, 0.012f, null, 5);
                    break;
                case "horn": m.Paint(c.Bone).Path(new[] { V(0.17f, 0.12f, 0f), V(0.08f, 0.05f, 0f), V(-0.04f, 0.035f, 0f), V(-0.14f, 0.07f, 0f) }, 0.012f, 0.042f, 9); break;
                case "lute": Lute(d, V(0f, 0.24f, 0f), V(-8f, 0f, 0f), 0.9f, c.PaleWood, c.DarkWood); break;
                case "flute":
                    m.Paint(c.PaleWood).Rod(V(-0.15f, 0.012f, 0.02f), V(0.15f, 0.012f, -0.02f), 0.012f, null, 8).Paint(c.Soot);
                    for (int i = 0; i < 6; i++)
                        m.Ball(V(-0.03f + i * 0.028f, 0.0235f, 0.004f - i * 0.0037f), V(0.005f, 0.0015f, 0.005f), 5, 2);
                    break;
                case "feather": m.Paint(d.Vary(c.PaleStone)).Leaf(V(-0.1f, 0.006f, 0.02f), V(0.11f, 0.02f, -0.02f), 0.05f, 0.01f, 5).Paint(c.Bone).Rod(V(-0.14f, 0.004f, 0.028f), V(0.1f, 0.02f, -0.018f), 0.0025f, 0.001f, 4); break;
                default: return false;
            }
            return true;
        }

        private static void SmokedHam(PropDesign d, Vector3 at, float turn)
        {
            PropMesh m = d.Into.Push(at, V(0f, 0f, turn));
            m.Paint(d.Colors.Meat, Glossy).Turn(V(0f, -0.16f, 0f), 9, 0.05f, 0f, 0.09f, 0.05f, 0.1f, 0.14f, 0.075f, 0.24f, 0.035f, 0.31f);
            m.Paint(d.Colors.Bone).Rod(V(0f, 0.14f, 0f), V(0f, 0.22f, 0f), 0.013f).Ball(V(0.008f, 0.225f, 0f), Vector3.one * 0.018f, 5, 2);
            m.Pop();
        }

        /// <summary>A broom, or a mop: its foot at the place given.</summary>
        private static void SweepingThing(PropDesign d, Vector3 foot, Vector3 lean, bool mop)
        {
            PropMesh m = d.Into.Push(foot, lean);
            m.Paint(d.Colors.PaleWood).Rod(V(0f, 0.32f, 0f), V(0f, 1.5f, 0f), 0.014f, null, 6);
            if (mop)
            {
                m.Paint(d.Colors.PaleWood).Box(V(0f, 0.28f, 0f), V(0.2f, 0.04f, 0.05f));
                for (int i = 0; i < 16; i++)
                    m.Paint(d.Vary(d.Colors.Linen, 0.14f)).Path(new[] { V(-0.09f + (i % 8) * 0.026f, 0.28f, (i / 8 - 0.5f) * 0.05f), V(-0.1f + (i % 8) * 0.029f, 0.14f, (i / 8 - 0.5f) * 0.14f), V(-0.12f + (i % 8) * 0.034f, 0.01f, (i / 8 - 0.5f) * 0.2f) }, 0.012f, 0.009f, 4);
            }
            else
            {
                for (int i = 0; i < 26; i++)
                    m.Paint(d.Vary(d.Colors.Straw, 0.2f)).Rod(Round(i * 137.5f, 0.02f, 0.36f), Round(i * 137.5f, 0.1f * Mathf.Sqrt(i / 26f) + 0.02f, d.Dice.Between(0f, 0.04f)), 0.011f, 0.005f, 3);
                m.Paint(d.Colors.Cloth).Hoop(V(0f, 0.27f, 0f), 0.05f, 0.03f, 0.03f, 8).Hoop(V(0f, 0.21f, 0f), 0.06f, 0.02f, 0.03f, 8);
            }
            m.Pop();
        }

        // ------------------------------------------------------------------ what a bunch of herbs is made of

        /// <summary>Stalks held together by a cord, a leaf on each; <paramref name="head"/> draws what is at a tip.</summary>
        private static void Bunch(PropDesign d, int stalks, float height, Color stalk, Action<Vector3, int> head = null, Color? leaves = null)
        {
            PropMesh m = d.Into;
            for (int i = 0; i < stalks; i++)
            {
                float a = i * 360f / stalks + 20f, high = height * (1f - 0.14f * (i % 3));
                Vector3 foot = Round(a + 180f, 0.016f), knot = Round(a, 0.005f, height * 0.34f), tip = Round(a, height * (stalks == 1 ? 0f : 0.3f), high);
                m.Paint(d.Vary(stalk, 0.1f)).Path(new[] { foot, knot, tip }, 0.0045f, 0.0025f, 4);
                if (leaves.HasValue)
                    for (int k = 0; k < 2; k++)
                    {
                        Vector3 p = Vector3.Lerp(knot, tip, 0.2f + 0.4f * k);
                        m.Paint(d.Vary(leaves.Value, 0.14f)).Leaf(p, p + Round(a + (k == 0 ? 60f : -50f), height * 0.2f, height * 0.12f), height * 0.1f, 0.01f, 2);
                    }
                head?.Invoke(tip, i);
            }
            m.Paint(d.Colors.Rope).Hoop(V(0f, height * 0.32f, 0f), 0.011f, 0.014f, 0.006f, 7);
        }

        /// <summary>An open flower that looks up from a tip.</summary>
        private static void Petals(PropDesign d, Vector3 tip, Color petals, Color heart, float size, float glow = 0f, int count = 5, float up = 0.35f)
        {
            PropMesh m = d.Into;
            if (glow > 0f)
                m.Shine(petals, glow);
            else
                m.Paint(d.Vary(petals, 0.08f));
            float turn = tip.x * 900f;
            for (int i = 0; i < count; i++)
            {
                float a = turn + i * 360f / count, wide = 170f / count;
                m.Sheet(tip, tip + Round(a - wide, size * 0.7f, size * up * 0.8f), tip + Round(a, size * 1.15f, size * up), tip + Round(a + wide, size * 0.7f, size * up * 0.8f));
            }
            if (glow > 0f)
                m.Shine(heart, glow * 1.5f);
            else
                m.Paint(heart);
            m.Ball(tip + V(0f, size * 0.14f, 0f), Vector3.one * size * 0.26f, 6, 3);
        }

        /// <summary>A twig with berries.</summary>
        private static void BerryTwig(PropDesign d, Color berry, int count, float glow = 0f)
        {
            PropMesh m = d.Into;
            Vector3[] way = { V(-0.07f, 0.01f, 0.02f), V(-0.02f, 0.035f, 0f), V(0.04f, 0.045f, 0f), V(0.085f, 0.03f, -0.01f) };
            m.Paint(d.Colors.Bark).Path(way, 0.005f, 0.002f, 4);
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = Vector3.Lerp(way[i / 2 + 1], way[i / 2 + (i % 2 == 0 ? 0 : 2)], 0.4f);
                m.Paint(d.Vary(d.Colors.Leaf, 0.14f)).Leaf(p, p + V(0.01f, 0.03f, i % 2 == 0 ? 0.055f : -0.055f), 0.032f, 0.004f, 2);
            }
            for (int i = 0; i < count; i++)
            {
                Vector3 p = Vector3.Lerp(way[1], way[3], i / (float)count) + Round(i * 137.5f, 0.016f, -0.012f + 0.012f * (i % 3));
                if (glow > 0f && i % 2 == 0)
                    m.Shine(berry, glow);
                else
                    m.Paint(d.Vary(glow > 0f ? Dark(berry, 0.6f) : berry, 0.1f), Glossy);
                m.Ball(p, Vector3.one * 0.0125f, 7, 4);
            }
        }

        /// <summary>A root, dug up: thick at one end, with fibres and a bit of green.</summary>
        private static void DugRoot(PropDesign d, Color skin, bool forked = false, float glow = 0f)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(skin, 0.08f)).Path(new[] { V(-0.09f, 0.03f, 0f), V(-0.03f, 0.034f, 0.012f), V(0.03f, 0.026f, -0.004f), V(0.1f, 0.012f, 0.012f) }, 0.03f, 0.005f, 7).Ball(V(-0.09f, 0.03f, 0f), Vector3.one * 0.03f, 7, 5);
            if (forked)   // two legs and two arms
                m.Path(new[] { V(0.0f, 0.028f, 0f), V(0.05f, 0.022f, 0.045f), V(0.1f, 0.01f, 0.06f) }, 0.018f, 0.004f, 6).Path(new[] { V(-0.055f, 0.03f, 0.01f), V(-0.03f, 0.022f, 0.06f), V(0.01f, 0.01f, 0.085f) }, 0.012f, 0.003f, 5).Path(new[] { V(-0.055f, 0.03f, -0.01f), V(-0.04f, 0.022f, -0.055f), V(-0.01f, 0.01f, -0.08f) }, 0.012f, 0.003f, 5);
            m.Paint(Dark(skin, 0.8f));
            for (int i = 0; i < 6; i++)
            {
                Vector3 p = V(-0.07f + i * 0.026f, 0.02f, 0f);
                m.Rod(p, p + V(0.012f, -0.012f, i % 2 == 0 ? 0.04f : -0.04f), 0.003f, 0.0008f, 3);
            }
            if (glow > 0f)
                for (int i = 0; i < 6; i++)
                    m.Shine(d.Colors.Ember, glow).Ball(V(-0.08f + i * 0.028f, 0.05f - i * 0.005f, 0.008f * (i % 3 - 1)), V(0.01f, 0.004f, 0.005f), 5, 3);
            m.Paint(d.Vary(d.Colors.Leaf));
            for (int i = 0; i < 3; i++)
                m.Leaf(V(-0.115f, 0.036f, 0f), V(-0.165f, 0.06f + 0.012f * i, (i - 1) * 0.03f), 0.02f, 0.004f, 2);
        }

        /// <summary>A lump of rock with a crust of crystals on it.</summary>
        private static void CrustedLump(PropDesign d, Color crystals, float length, float glow = 0f)
        {
            d.Into.Paint(d.Colors.Rock).Rock(V(0f, 0.03f, 0f), V(0.13f, 0.08f, 0.11f), 4);
            for (int i = 0; i < 13; i++)
                Spike(d, Round(i * 137.5f, 0.045f * Mathf.Sqrt(i / 13f), 0.055f - 0.014f * (i / 13f)), V(Mathf.Cos(i * 2.4f) * 34f * (i / 13f + 0.2f), 0f, -Mathf.Sin(i * 2.4f) * 34f * (i / 13f + 0.2f)), length * d.Dice.Between(0.6f, 1f), length * 0.2f, crystals, glow, 5);
        }

        private static void LeafyBunch(PropDesign d, Color leaf, float width = 0.03f, int stalks = 5)
        {
            Bunch(d, stalks, 0.2f, Dark(leaf, 0.7f), (tip, i) =>
            {
                for (int k = 0; k < 6; k++)
                {
                    Vector3 p = Vector3.Lerp(V(0f, 0.07f, 0f), tip, 0.35f + k * 0.13f);
                    d.Into.Paint(d.Vary(leaf, 0.12f)).Leaf(p, p + Round(k * 137f + i * 40f, 0.05f, 0.024f), width, 0.004f, 2);
                }
            });
        }

        /// <summary>The herbs, roots, berries and mushrooms of the alchemists, as they are carried.</summary>
        private static bool DrawHerb(PropDesign d, string id)
        {
            PropMesh m = d.Into;
            PropPalette c = d.Colors;
            Color white = Light(c.Linen, 0.4f);
            switch (id)
            {
                // ---- flowers
                case "sunpetal": Bunch(d, 3, 0.2f, c.Leaf, (t, i) => Petals(d, t, new Color(1f, 0.78f, 0.12f), new Color(0.75f, 0.4f, 0.08f), 0.042f, 0f, 8, 0.2f), c.Leaf); break;
                case "moonbloom": Bunch(d, 3, 0.2f, c.DarkLeaf, (t, i) => Petals(d, t, new Color(0.7f, 0.78f, 1f), white, 0.045f, 1f, 6, 0.6f), c.DarkLeaf); break;
                case "rose_petals":
                    for (int i = 0; i < 3; i++)
                    {   // two open roses and petals round them
                        Vector3 p = Round(i * 120f + 30f, 0.034f, 0.012f);
                        for (int k = 0; k < 9; k++)
                            m.Paint(d.Vary(new Color(0.78f, 0.08f, 0.14f), 0.12f)).Leaf(p, p + Round(k * 73f + i * 20f, 0.018f + 0.0035f * k, 0.03f - 0.0026f * k), 0.024f, 0.006f, 2);
                    }
                    break;
                case "ashbloom": Bunch(d, 3, 0.18f, Mix(c.Bark, c.Stone, 0.5f), (t, i) => Petals(d, t, new Color(0.55f, 0.54f, 0.56f), c.Ember, 0.04f, 0f, 7, 0.4f), Mix(c.Leaf, c.Stone, 0.6f)); break;
                case "dragontongue": Bunch(d, 3, 0.21f, c.DarkLeaf, (t, i) =>
                {   // like flames
                    for (int k = 0; k < 6; k++)
                        m.Paint(d.Vary(k % 2 == 0 ? new Color(1f, 0.42f, 0.06f) : new Color(1f, 0.68f, 0.12f), 0.08f)).Leaf(t, t + Round(k * 60f, 0.02f, 0.06f + 0.012f * (k % 3)), 0.02f, -0.004f, 2);
                }, c.DarkLeaf); break;
                case "chamomile": Bunch(d, 6, 0.17f, c.Leaf, (t, i) => Petals(d, t, white, new Color(1f, 0.8f, 0.15f), 0.024f, 0f, 9, 0.1f), c.Leaf); break;
                case "starlight_lotus":
                    Petals(d, V(0f, 0.012f, 0f), new Color(0.62f, 0.72f, 1f), new Color(1f, 0.95f, 0.7f), 0.075f, 0.6f, 9, 0.5f);
                    Petals(d, V(0f, 0.02f, 0f), new Color(0.82f, 0.86f, 1f), new Color(1f, 0.95f, 0.7f), 0.05f, 0.9f, 7, 0.9f);
                    m.Paint(c.DarkLeaf);
                    Disc(m, V(0f, 0.004f, 0f), 0.085f, 12);
                    break;
                case "lavender": Bunch(d, 6, 0.22f, Mix(c.Leaf, c.Stone, 0.3f), (t, i) =>
                {
                    for (int k = 0; k < 5; k++)
                        m.Paint(d.Vary(new Color(0.5f, 0.36f, 0.82f), 0.12f)).Ball(t + V(0f, 0.01f - k * 0.013f, 0f), V(0.0085f, 0.008f, 0.0085f), 5, 3);
                }, Mix(c.Leaf, c.Stone, 0.3f)); break;
                case "poppy_pod": Bunch(d, 3, 0.2f, c.Leaf, (t, i) => m.Paint(d.Vary(new Color(0.55f, 0.6f, 0.4f))).Turn(t, 8, 0.006f, 0f, 0.024f, 0.016f, 0.024f, 0.034f, 0.01f, 0.044f, 0.02f, 0.048f, 0.018f, 0.053f), c.Leaf); break;

                // ---- leaves, seeds, grain
                case "frostmint": LeafyBunch(d, new Color(0.55f, 0.85f, 0.88f)); break;
                case "stinging_nettle": LeafyBunch(d, new Color(0.24f, 0.46f, 0.18f), 0.032f); break;
                case "sage_leaves": LeafyBunch(d, new Color(0.52f, 0.6f, 0.48f), 0.026f); break;
                case "wormwood": LeafyBunch(d, new Color(0.66f, 0.72f, 0.62f), 0.014f, 6); break;
                case "silverleaf": Bunch(d, 4, 0.2f, new Color(0.62f, 0.66f, 0.7f), (t, i) => m.Paint(d.Vary(new Color(0.8f, 0.85f, 0.9f), 0.05f), Metal).Leaf(t - V(0f, 0.05f, 0f), t + V(0f, 0.045f, 0f) + Round(i * 90f, 0.03f), 0.05f, 0.01f, 4)); break;
                case "harefoot_clover": Bunch(d, 4, 0.16f, c.Leaf, (t, i) =>
                {
                    for (int k = 0; k < 4; k++)
                        m.Paint(d.Vary(c.Leaf, 0.1f)).Leaf(t, t + Round(k * 90f + i * 20f, 0.032f, 0.006f), 0.036f, 0f, 2);
                }); break;
                case "windchime_seeds": Bunch(d, 5, 0.2f, c.Straw, (t, i) =>
                {
                    for (int k = 0; k < 3; k++)
                        m.Paint(d.Vary(new Color(0.92f, 0.94f, 0.86f), 0.05f)).Leaf(t, t + Round(k * 120f + i * 30f, 0.024f, -0.028f), 0.026f, 0f, 2);
                }); break;
                case "wild_barley": Bunch(d, 7, 0.26f, c.Straw, (t, i) => m.Paint(d.Vary(c.Straw, 0.12f)).Ball(t + V(0f, 0.016f, 0f), V(0.0085f, 0.03f, 0.0085f), 5, 4).Rod(t + V(0f, 0.04f, 0f), t + V(0.006f, 0.085f, 0f), 0.0014f, 0.0006f, 3)); break;
                case "deepsea_kelp":
                    for (int i = 0; i < 4; i++)
                        m.Paint(d.Vary(new Color(0.12f, 0.28f, 0.16f), 0.14f), Glossy).Cloth(1, 6, (x, y) => V(-0.05f + i * 0.034f + (x - 0.5f) * 0.04f * Mathf.Sin((y * 0.9f + 0.05f) * Mathf.PI), 0.012f + 0.012f * Mathf.Sin(y * 8f + i * 1.7f) + 0.006f * i, (y - 0.5f) * (0.24f + 0.02f * i)));
                    break;

                // ---- roots
                case "bitterroot": DugRoot(d, new Color(0.45f, 0.36f, 0.24f)); break;
                case "snakeweed_root": DugRoot(d, new Color(0.62f, 0.52f, 0.34f)); break;
                case "ginger_root":
                    m.Paint(new Color(0.78f, 0.62f, 0.4f)).Ball(V(0f, 0.026f, 0f), V(0.06f, 0.026f, 0.03f), 8, 5).Ball(V(0.05f, 0.026f, 0.025f), V(0.034f, 0.022f, 0.022f), 7, 4).Ball(V(-0.05f, 0.026f, 0.022f), V(0.026f, 0.022f, 0.036f), 7, 4).Ball(V(-0.02f, 0.024f, -0.034f), V(0.022f, 0.02f, 0.03f), 7, 4);
                    break;
                case "mandrake_root": DugRoot(d, new Color(0.6f, 0.46f, 0.32f), true); break;
                case "emberroot": DugRoot(d, new Color(0.34f, 0.12f, 0.09f), false, 2.2f); break;

                // ---- berries and fruit
                case "dreamshade_berries": BerryTwig(d, new Color(0.34f, 0.22f, 0.52f), 9); break;
                case "wakeberries": BerryTwig(d, new Color(0.42f, 0.24f, 0.14f), 9); break;
                case "nightshade": BerryTwig(d, new Color(0.08f, 0.06f, 0.12f), 8); break;
                case "sourfruit": Apple(d, V(0f, 0.032f, 0f), 0.032f, new Color(0.8f, 0.82f, 0.2f)); break;
                case "fire_pepper":
                    for (int i = 0; i < 2; i++)
                        m.Paint(new Color(0.82f, 0.1f, 0.06f), Glossy).Path(new[] { V(-0.05f, 0.014f, -0.014f + i * 0.034f), V(0f, 0.018f, -0.008f + i * 0.034f), V(0.045f, 0.012f, -0.02f + i * 0.034f), V(0.075f, 0.006f, -0.034f + i * 0.034f) }, 0.014f, 0.002f, 7).Paint(c.Leaf).Rod(V(-0.05f, 0.014f, -0.014f + i * 0.034f), V(-0.078f, 0.022f, -0.02f + i * 0.034f), 0.0045f, 0.003f, 4);
                    break;
                case "oak_gall":
                    for (int i = 0; i < 4; i++)
                        m.Paint(d.Vary(new Color(0.5f, 0.34f, 0.2f), 0.12f)).Ball(Round(i * 137.5f, i == 0 ? 0f : 0.034f, 0.02f), Vector3.one * 0.02f, 8, 5);
                    m.Paint(d.Colors.Leaf).Leaf(V(-0.02f, 0.006f, 0.02f), V(0.07f, 0.012f, 0.05f), 0.036f, 0.004f, 3);
                    break;

                // ---- mushrooms and moss
                case "glowcap_mushroom": Clump(d, 3, Glowcap); break;
                case "nightcap": Clump(d, 3, Nightcap); break;
                case "embercap": Clump(d, 3, Embercap); break;
                case "giantcap": Giantcap(d, Vector3.zero, 0.42f); break;
                case "bloodmoss": MossTuft(d, Vector3.zero, 0.12f, new Color(0.42f, 0.06f, 0.07f)); break;
                case "troll_moss": MossTuft(d, Vector3.zero, 0.12f, new Color(0.42f, 0.46f, 0.36f)); break;
                case "glacier_lichen": Lichen(d, Vector3.zero, 0.1f); break;

                // ---- what only grows in caves
                case "dripbell": Dripbell(d, V(-0.02f, 0f, 0f), 40f, 1f); Dripbell(d, V(0.02f, 0f, 0f), 190f, 0.8f); break;
                case "glimmer_moss": GlimmerMoss(d, Vector3.zero, 0.12f); break;
                case "stonebloom": Stonebloom(d, Vector3.zero, 1f); break;
                case "widow's_lace": WidowsLace(d, Vector3.zero, 1f); break;
                case "echo_orchid": EchoOrchid(d, V(0f, 0.02f, -0.06f), 0f, 1f); break;
                case "wyrmroot": DugRoot(d, new Color(0.24f, 0.06f, 0.05f), true, 2.6f); break;
                case "void_lily": VoidLily(d, Vector3.zero, 0f, 1f); break;
                case "gloomberries": BerryTwig(d, new Color(0.24f, 0.3f, 0.95f), 11, 1.1f); break;
                case "brood_eggs":
                    for (int i = 0; i < 6; i++)
                        BroodEgg(d, Round(i * 137.5f, 0.04f * Mathf.Sqrt(i / 2f), 0.026f), 0.026f);
                    break;

                // ---- crusts from cave walls
                case "cave_sulphur": CrustedLump(d, new Color(0.95f, 0.85f, 0.15f), 0.045f); break;
                case "cave_saltpetre": CrustedLump(d, new Color(0.94f, 0.94f, 0.9f), 0.06f); break;
                default: return false;
            }
            return true;
        }

        private static void Clump(PropDesign d, int count, Action<PropDesign, Vector3, float> one)
        {
            for (int i = 0; i < count; i++)
                one(d, Round(i * 137.5f, i == 0 ? 0f : 0.045f), 0.12f - 0.025f * i);
        }
    }
}
