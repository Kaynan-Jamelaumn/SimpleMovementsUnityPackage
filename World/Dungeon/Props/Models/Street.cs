using UnityEngine;

namespace ProceduralDungeon
{
    // The streets of the undercity, and the windy islands over the chasm.
    public static partial class PropModels
    {
        private static void Street()
        {
            string g = "Street";
            Add(DungeonPrimitive.LampPost, "Street Lamp", g, 3, new PropBox(-0.3f, 0.62f, 0f, 3.5f, -0.3f, 0.3f, PropBody.Solid), LampPost);
            Add(DungeonPrimitive.MarketStall, "Market Stall", g, 5, new PropBox(-1.2f, 1.2f, 0f, 2.6f, -0.72f, 0.98f, PropBody.Solid), MarketStall);
            Add(DungeonPrimitive.Cart, "Cart", g, 4, new PropBox(-0.88f, 1.04f, 0f, 1.4f, -1.06f, 2.34f, PropBody.Solid), Cart);
            Add(DungeonPrimitive.Handcart, "Handcart", g, 3, new PropBox(-0.6f, 0.6f, 0f, 1.0f, -0.64f, 1.16f, PropBody.Solid), Handcart);
            Add(DungeonPrimitive.Well, "Well", g, 3, Stands(2.0f, 1.7f, 2.6f), Well);
            Add(DungeonPrimitive.Signpost, "Signpost", g, 3, Stands(1.4f, 0.5f, 2.5f), Signpost);
            Add(DungeonPrimitive.LaundryLine, "Washing Line", g, 3, Stands(3.2f, 0.5f, 2.3f), LaundryLine);
            Add(DungeonPrimitive.NoticeBoard, "Notice Board", g, 3, Stands(1.7f, 0.5f, 2.2f), NoticeBoard);
            Add(DungeonPrimitive.WaterPump, "Water Pump", g, 2, new PropBox(-0.42f, 0.42f, 0f, 1.6f, -0.54f, 0.62f, PropBody.Solid), WaterPump);
            Add(DungeonPrimitive.Trough, "Trough", g, 3, Stands(0.8f, 1.8f, 0.7f), Trough);
            Add(DungeonPrimitive.FruitCrates, "Fruit and Vegetables", g, 4, Stands(1.5f, 0.94f, 0.92f), FruitCrates);
            Add(DungeonPrimitive.ClothBales, "Rolls of Cloth", g, 3, Stands(1.36f, 0.86f, 1.16f), ClothBales);
            Add(DungeonPrimitive.Stool, "Stool", g, 3, Stands(0.46f, 0.46f, 0.52f), Stool);
            Add(DungeonPrimitive.DrainGrate, "Drain", g, 3, Lies(1.1f, 1.1f, 0.06f), DrainGrate);

            g = "Windy Islands";
            Add(DungeonPrimitive.RopePost, "Posts and Ropes", g, 2, Stands(2.08f, 0.4f, 1.2f), RopePost);
            Add(DungeonPrimitive.WindChimes, "Wind Chimes", g, 3, new PropBox(-0.58f, 0.34f, 0f, 2.24f, -0.28f, 0.28f, PropBody.Solid), WindChimes);
            Add(DungeonPrimitive.PrayerFlags, "Flags on a Line", g, 3, Stands(3.2f, 0.6f, 2.6f), PrayerFlags);
            Add(DungeonPrimitive.Cairn, "Cairn", g, 3, Stands(1.04f, 1.0f, 1.64f), Cairn);
            Add(DungeonPrimitive.Menhir, "Standing Stone", g, 4, Stands(1.12f, 1.04f, 2.44f), Menhir);
            Add(DungeonPrimitive.WindTree, "Tree in the Wind", g, 3, new PropBox(-0.62f, 1.6f, 0f, 2.36f, -0.7f, 0.7f, PropBody.Solid), WindTree);
        }

        // ------------------------------------------------------------------ streets

        private static void LampPost(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Variant == 2 ? d.Colors.DarkWood : d.Colors.Iron);
            PaintFinish f = d.Variant == 2 ? Matte : Metal;
            m.Paint(d.Colors.Stone).Turn(Vector3.zero, 8, 0.26f, 0f, 0.26f, 0.12f, 0.18f, 0.18f, 0.14f, 0.3f);
            m.Paint(iron, f).Turn(V(0f, 0.28f, 0f), 8, 0.1f, 0f, 0.07f, 0.12f, 0.045f, 0.2f, 0.04f, 2.5f, 0.07f, 2.54f, 0.07f, 2.6f, 0.03f, 2.64f, 0.03f, 2.8f);
            m.Hoop(V(0f, 1.1f, 0f), 0.065f, 0.05f, 0.03f, 8);
            Vector3 lamp;
            if (d.Variant == 1)
            {   // on top of the post
                lamp = V(0f, 2.86f, 0f);
                m.Turn(V(0f, 2.84f, 0f), 8, 0.06f, 0f, 0.15f, 0.04f, 0.15f, 0.07f);
            }
            else
            {   // on an arm
                m.Path(new[] { V(0f, 2.86f, 0f), V(0.05f, 3.14f, 0f), V(0.22f, 3.26f, 0f), V(0.4f, 3.2f, 0f), V(0.42f, 3.1f, 0f) }, 0.028f, 0.02f, 6).Path(new[] { V(0.03f, 2.86f, 0f), V(0.18f, 2.94f, 0f), V(0.2f, 3.1f, 0f), V(0.1f, 3.12f, 0f) }, 0.014f, 0.01f, 5);
                lamp = V(0.42f, 2.62f, 0f);
                Chain(m, V(0.42f, 3.12f, 0f), V(0.42f, 3.02f, 0f), 0.035f);
            }
            m.Push(lamp);
            LanternBody(d, d.Colors.Iron);
            m.Pop();
            d.Burns(lamp + V(0f, 0.2f, 0f), 1.1f);
            d.Block(V(0f, 1.4f, 0f), V(0.34f, 2.8f, 0.34f));
        }

        private static void MarketStall(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), one = d.Variant == 0 ? d.Colors.Cloth : d.Variant == 1 ? d.Colors.OtherCloth : d.Variant == 2 ? d.Colors.DarkLeaf : d.Variant == 3 ? d.Colors.DarkCloth : d.Colors.Trim, two = d.Colors.Linen;
            // Posts, a counter, an awning in stripes.
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Colors.DarkWood).Post(V(s * 1.0f, 0f, -0.5f), V(0.08f, 2.5f, 0.08f)).Post(V(s * 1.0f, 0f, 0.5f), V(0.08f, 2.1f, 0.08f));
                m.Rod(V(s * 1.0f, 2.46f, -0.5f), V(s * 1.0f, 2.06f, 0.5f), 0.03f, null, 5);
            }
            m.Rod(V(-1.04f, 2.46f, -0.5f), V(1.04f, 2.46f, -0.5f), 0.03f, null, 5).Rod(V(-1.04f, 2.06f, 0.5f), V(1.04f, 2.06f, 0.5f), 0.03f, null, 5);
            const int stripes = 9;
            for (int i = 0; i < stripes; i++)
            {
                float x0 = Mathf.Lerp(-1.12f, 1.12f, i / (float)stripes), x1 = Mathf.Lerp(-1.12f, 1.12f, (i + 1f) / stripes), low = i % 2 == 0 ? 1.76f : 1.82f;
                m.Paint(i % 2 == 0 ? one : two).Sheet(V(x0, 2.53f, -0.6f), V(x1, 2.53f, -0.6f), V(x1, 2.0f, 0.84f), V(x0, 2.0f, 0.84f));
                m.Sheet(V(x0, 2.0f, 0.84f), V(x1, 2.0f, 0.84f), V((x0 + x1) * 0.5f + 0.09f, low, 0.88f), V((x0 + x1) * 0.5f - 0.09f, low, 0.88f));
            }
            Boards(d, V(0f, 0.86f, 0.16f), V(2.1f, 0.05f, 0.8f), 4, wood, Side.Z);
            Boards(d, V(0f, 0.46f, 0.5f), V(1.96f, 0.72f, 0.04f), 5, d.Vary(wood), Side.Y);
            for (int s = -1; s <= 1; s += 2)
                Boards(d, V(s * 1.0f, 0.46f, 0f), V(0.04f, 0.72f, 0.94f), 5, wood, Side.Y);
            const float y = 0.886f;
            switch (d.Variant)
            {
                case 0: Heaps(d, V(0f, y, 0.14f), 1.9f, 0.7f, false); break;
                case 1:   // cloth and carpets
                    for (int i = 0; i < 7; i++)
                        d.Thing("cloth", () => m.Paint(d.Pick(d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.Trim, d.Colors.DarkCloth, d.Colors.Linen)).Rod(V(-0.84f + i * 0.28f, y + 0.09f, -0.2f), V(-0.84f + i * 0.28f, y + 0.09f, 0.48f), 0.09f, null, 8));
                    for (int i = 0; i < 3; i++)
                        m.Paint(d.Pick(d.Colors.Cloth, d.Colors.Trim, d.Colors.OtherFlower)).Cloth(3, 3, (u, v) => V(-0.7f + i * 0.7f + (u - 0.5f) * 0.5f, 2.42f - v * 0.7f, -0.46f + 0.02f * Mathf.Sin(u * 9f)));
                    break;
                case 2:   // herbs and potions
                    for (int i = 0; i < 9; i++)
                        if (i % 3 == 1)
                            Flask(d, V(-0.86f + i * 0.21f, y, 0.3f), 0.2f, d.Pick(d.Colors.Poison, d.Colors.Magic, d.Colors.Blood), 1.2f);
                        else
                            Jar(d, V(-0.86f + i * 0.21f, y, 0.3f), d.Dice.Between(0.14f, 0.22f), d.Vary(d.Colors.Clay), i % 2);
                    for (int i = 0; i < 5; i++)
                        Basket(d, V(-0.8f + i * 0.4f, y, -0.04f), 0.14f, 0.1f);
                    for (int i = 0; i < 5; i++)
                        d.Thing("dried_herbs", () =>
                        {
                            for (int k = 0; k < 3; k++)
                                Tuft(d, V(-0.8f + i * 0.4f, y + 0.05f, -0.04f), 4, 0.17f, 0.1f, d.Pick(d.Colors.Leaf, d.Colors.DarkLeaf, d.Colors.Moss), 0.026f);
                        });
                    for (int i = 0; i < 8; i++)
                        d.Thing("dried_herbs", () =>
                        {
                            for (int k = 0; k < 3; k++)
                                m.Paint(d.Vary(d.Colors.DarkLeaf, 0.2f)).Leaf(V(-0.84f + i * 0.24f, 2.42f, -0.48f), V(-0.84f + i * 0.24f + (k - 1) * 0.05f, 2.14f, -0.46f), 0.05f, 0f, 2);
                        });
                    break;
                case 3:   // weapons and pots
                    for (int i = 0; i < 4; i++)
                        Sword(d, V(-0.82f + i * 0.2f, y + 0.02f, -0.04f), V(90f, 0f, 0f), 0.52f);
                    for (int i = 0; i < 2; i++)
                        Helmet(d, V(0.12f + i * 0.34f, y, 0.2f), V(0f, i * 20f - 10f, 0f), 1f, i);
                    Shield(d, V(-0.5f, 2.02f, -0.42f), V(0f, 0f, 0f), 0.62f, 1);
                    Shield(d, V(0.3f, 2.02f, -0.42f), V(0f, 0f, 0f), 0.62f, 0, d.Colors.DarkCloth);
                    d.Thing("cooking_pot", () => CookingPot(d, V(0.82f, y, 0.16f), 0.14f, d.Colors.Copper, null));
                    break;
                default:   // fish on ice
                    m.Paint(Light(d.Colors.Ice, 0.4f), Glossy).Block(V(0f, y + 0.04f, 0.14f), V(1.96f, 0.08f, 0.66f), 0.03f);
                    for (int i = 0; i < 10; i++)
                        Fish(d, V(-0.84f + i * 0.19f, y + 0.1f, 0.0f + (i % 2) * 0.26f), V(90f, 70f + d.Dice.Between(-12f, 12f), 0f), 0.34f);
                    m.Paint(d.Colors.Rope).Rod(V(-0.9f, 2.0f, -0.42f), V(0.9f, 2.0f, -0.42f), 0.008f, null, 4);
                    for (int i = 0; i < 6; i++)
                        Fish(d, V(-0.75f + i * 0.3f, 1.84f, -0.42f), V(0f, 0f, 90f), 0.32f);
                    break;
            }
            Crate(d, V(-0.62f, 0f, 0.74f), 0.42f, 0.34f, 0.36f, wood, 8f);
            Sack(d, V(0.6f, 0f, 0.76f), 0.36f, 0.42f, d.Colors.Linen, 20f, true);
            if (d.LightWasGiven)
                d.Shines(V(0f, 1.8f, 0.3f), d.Light, 0.6f);
            d.Block(V(0f, 0.45f, 0.1f), V(2.1f, 0.9f, 1.0f));
            for (int s = -1; s <= 1; s += 2)
                d.Block(V(s * 1.0f, 1.2f, -0.5f), V(0.1f, 2.4f, 0.1f));
        }

        /// <summary>Boxes with heaps of fruit, vegetables and bread beside each other.</summary>
        private static void Heaps(PropDesign d, Vector3 at, float width, float depth, bool boxes)
        {
            PropMesh m = d.Into;
            int across = Mathf.Max(2, Mathf.RoundToInt(width / 0.42f)), rows = depth > 0.5f ? 2 : 1;
            float w = width / across, dep = depth / rows;
            Color[] fruit = { new Color(0.75f, 0.12f, 0.1f), new Color(0.62f, 0.42f, 0.24f), d.Colors.Leaf, new Color(0.85f, 0.78f, 0.25f), new Color(0.45f, 0.2f, 0.45f) };
            string[] names = { "apple", "potato", "cabbage", "pear", "plum", "carrot", "bread" };
            for (int r = 0; r < rows; r++)
                for (int i = 0; i < across; i++)
                {
                    Vector3 c = at + V((i + 0.5f) * w - width * 0.5f, 0f, (r + 0.5f) * dep - depth * 0.5f);
                    float high = boxes ? 0.2f : 0.09f;
                    for (int s = -1; s <= 1; s += 2)
                        m.Paint(d.Vary(d.Colors.Wood)).Box(c + V(s * (w * 0.5f - 0.02f), high * 0.5f, 0f), V(0.02f, high, dep - 0.02f)).Box(c + V(0f, high * 0.5f, s * (dep * 0.5f - 0.02f)), V(w - 0.05f, high, 0.02f));
                    m.Paint(d.Colors.DarkWood).Box(c + V(0f, high * 0.35f, 0f), V(w - 0.05f, high * 0.4f, dep - 0.05f));
                    int kind = (i * 2 + r * 3 + d.Variant) % 7;
                    for (int k = 0; k < 12; k++)
                    {
                        Vector3 p = c + V(((k % 4) - 1.5f) * (w - 0.1f) / 4f, high * 0.55f + 0.045f + (k % 2) * 0.012f, (k / 4 - 1f) * (dep - 0.1f) / 3f);
                        if (kind == 6 && k % 2 != 0)
                            continue;
                        d.Thing(names[kind], () =>
                        {
                            if (kind < 5)
                                m.Paint(d.Vary(fruit[kind], 0.14f), kind == 1 ? Matte : Glossy).Ball(p, Vector3.one * (w * 0.13f), 6, 4);
                            else if (kind == 5)
                                m.Paint(d.Vary(new Color(0.9f, 0.45f, 0.12f))).Rod(p + V(0f, 0f, 0.05f), p + V(0f, 0f, -0.07f), 0.02f, 0.004f, 5).Paint(d.Colors.Leaf).Rod(p + V(0f, 0f, 0.05f), p + V(0f, 0.02f, 0.1f), 0.008f, 0.02f, 3);
                            else
                                m.Paint(d.Vary(d.Colors.Bread)).Ball(p, V(w * 0.2f, w * 0.12f, w * 0.13f), 7, 4);
                        });
                    }
                }
        }

        /// <summary>A wheel with spokes that rolls along z.</summary>
        private static void WheelOf(PropDesign d, Vector3 centre, float radius, Color wood, bool broken = false)
        {
            PropMesh m = d.Into.Push(centre, V(0f, 0f, 90f));
            int n = 14;
            for (int i = 0; i < n; i++)
                if (!broken || (i != 3 && i != 4))
                    m.Paint(i % 2 == 0 ? wood : Dark(wood, 0.9f)).Rod(Round(i * 360f / n, radius * 0.92f), Round((i + 1.05f) * 360f / n, radius * 0.92f), radius * 0.09f, null, 4);
            m.Paint(d.Colors.Iron, Metal);
            if (!broken)
                m.Hoop(V(0f, -0.022f, 0f), radius, 0.044f, 0.012f, n);
            m.Paint(Dark(wood, 0.8f)).Turn(V(0f, -0.07f, 0f), 8, radius * 0.16f, 0f, radius * 0.2f, 0.07f, radius * 0.16f, 0.14f);
            for (int i = 0; i < 8; i++)
                if (!broken || i != 2)
                    m.Rod(Round(i * 45f, radius * 0.12f), Round(i * 45f, radius * 0.9f), radius * 0.05f, null, 4);
            m.Pop();
        }

        private static void Cart(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            bool broken = d.Variant == 3;
            m.Push(V(0f, 0f, 0f), broken ? V(0f, 0f, -9f) : default);
            Boards(d, V(0f, 0.62f, 0f), V(1.2f, 0.05f, 2.0f), 6, wood, Side.X);
            for (int s = -1; s <= 1; s += 2)
            {
                Boards(d, V(s * 0.6f, 0.86f, 0f), V(0.04f, 0.42f, 2.0f), 3, wood, Side.Y);
                for (int i = 0; i < 4; i++)
                    m.Paint(d.Colors.DarkWood).Post(V(s * 0.635f, 0.6f, -0.92f + i * 0.61f), V(0.06f, 0.54f, 0.07f));
                m.Paint(d.Colors.DarkWood).Rod(V(s * 0.46f, 0.6f, 0.9f), V(s * 0.4f, 0.5f, 2.28f), 0.04f, 0.03f, 6);   // the shafts
            }
            Boards(d, V(0f, 0.86f, -0.98f), V(1.16f, 0.42f, 0.04f), 3, wood, Side.Y);
            m.Paint(d.Colors.DarkWood).Rod(V(-0.76f, 0.46f, -0.1f), V(0.76f, 0.46f, -0.1f), 0.04f, null, 6).Box(V(0f, 0.55f, -0.1f), V(1.1f, 0.12f, 0.12f)).Rod(V(-0.42f, 0.52f, 2.06f), V(0.42f, 0.52f, 2.06f), 0.026f, null, 5);
            for (int s = -1; s <= 1; s += 2)
                if (!broken || s < 0)
                    WheelOf(d, V(s * 0.74f, 0.46f, -0.1f), 0.46f, d.Colors.DarkWood);
            const float y = 0.65f;
            switch (d.Variant)
            {
                case 0:
                    Barrel(d, V(-0.26f, y, -0.6f), 0.24f, 0.6f, d.Colors.Wood, d.Colors.Iron);
                    Barrel(d, V(0.28f, y, -0.62f), 0.23f, 0.56f, d.Colors.Wood, d.Colors.Iron);
                    Crate(d, V(-0.22f, y, 0.16f), 0.5f, 0.42f, 0.5f, wood, 6f);
                    Sack(d, V(0.28f, y, 0.1f), 0.44f, 0.5f, d.Colors.Linen, 30f);
                    Sack(d, V(0.06f, y, 0.68f), 0.46f, 0.44f, d.Vary(d.Colors.Linen), 110f);
                    break;
                case 1:   // hay
                    m.Paint(d.Colors.Straw).Rock(V(0f, y + 0.2f, 0f), V(1.24f, 0.84f, 2.0f), 3).Rock(V(0f, y + 0.42f, -0.1f), V(0.96f, 0.6f, 1.4f), 5);
                    for (int i = 0; i < 60; i++)
                    {
                        Vector3 p = V(d.Dice.Between(-0.5f, 0.5f), y + 0.3f, d.Dice.Between(-0.85f, 0.85f));
                        m.Paint(d.Vary(d.Colors.Straw, 0.2f)).Rod(p, p + V(d.Dice.Between(-0.18f, 0.18f), d.Dice.Between(0.22f, 0.4f), d.Dice.Between(-0.18f, 0.18f)), 0.008f, 0.004f, 3);
                    }
                    break;
                case 2: Heaps(d, V(0f, y, 0f), 1.1f, 1.84f, true); break;
            }
            m.Pop();
            if (broken)
            {   // the other wheel lies beside it
                m.Push(V(0.6f, 0.07f, 0.72f), V(0f, 0f, 86f));
                WheelOf(d, V(0f, 0f, 0f), 0.44f, d.Colors.DarkWood, true);
                m.Pop();
                Crate(d, V(-0.1f, 0f, -0.0f), 0.4f, 0.4f, 0.4f, wood, 20f);
            }
            d.Block(V(0f, 0.6f, 0f), V(1.5f, 1.1f, 2.0f));
            d.Block(V(0f, 0.5f, 1.6f), V(0.96f, 0.2f, 1.2f));
        }

        private static void Handcart(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            m.Push(V(0f, 0f, 0f), V(7f, 0f, 0f));
            Boards(d, V(0f, 0.5f, 0f), V(0.78f, 0.04f, 1.2f), 4, wood, Side.X);
            for (int s = -1; s <= 1; s += 2)
            {
                Boards(d, V(s * 0.4f, 0.64f, 0f), V(0.035f, 0.26f, 1.2f), 2, wood, Side.Y);
                m.Paint(d.Colors.DarkWood).Rod(V(s * 0.36f, 0.48f, -0.6f), V(s * 0.3f, 0.62f, 1.06f), 0.03f, 0.024f, 6).Rod(V(s * 0.34f, 0.5f, 0.5f), V(s * 0.36f, 0.06f, 0.56f), 0.024f, null, 5);
            }
            Boards(d, V(0f, 0.64f, -0.6f), V(0.78f, 0.26f, 0.035f), 2, wood, Side.Y);
            m.Paint(d.Colors.DarkWood).Rod(V(-0.32f, 0.615f, 1.0f), V(0.32f, 0.615f, 1.0f), 0.02f, null, 6);
            const float y = 0.52f;
            if (d.Variant == 0)
                for (int i = 0; i < 3; i++)
                    Sack(d, V((i % 2 - 0.5f) * 0.26f, y, -0.36f + i * 0.34f), 0.36f, 0.4f, d.Vary(d.Colors.Linen), i * 40f);
            else if (d.Variant == 1)
                Heaps(d, V(0f, y, 0f), 0.74f, 1.12f, true);
            else
            {   // tools and stones
                Stones(d, V(0f, y, -0.1f), 0.3f, 9, 0.14f, 0.24f, d.Colors.Stone);
                m.Paint(d.Colors.PaleWood).Rod(V(-0.24f, 0.62f, -0.5f), V(0.2f, 0.84f, 0.5f), 0.018f).Paint(d.Colors.Iron, Metal).Box(V(0.22f, 0.85f, 0.54f), V(0.2f, 0.02f, 0.2f), V(-12f, 24f, 0f));
            }
            m.Pop();
            m.Paint(d.Colors.DarkWood).Rod(V(-0.52f, 0.36f, -0.24f), V(0.52f, 0.36f, -0.24f), 0.03f, null, 6);
            for (int s = -1; s <= 1; s += 2)
                WheelOf(d, V(s * 0.5f, 0.36f, -0.24f), 0.36f, d.Colors.DarkWood);
            d.Block(V(0f, 0.45f, 0f), V(1.0f, 0.86f, 1.3f));
        }

        private static void Well(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Variant == 1 ? d.Colors.PaleStone : d.Colors.Stone), wood = d.Vary(d.Colors.DarkWood);
            for (int row = 0; row < 3; row++)
                for (int i = 0; i < 11; i++)
                    m.Push(default, V(0f, (i + (row % 2) * 0.5f) * 360f / 11f, 0f)).Paint(d.Vary(stone, 0.12f)).Block(V(0f, 0.14f + row * 0.255f, 0.66f), V(0.4f, 0.245f, 0.22f), 0.025f).Pop();
            for (int i = 0; i < 11; i++)
                m.Push(default, V(0f, (i + 0.25f) * 360f / 11f, 0f)).Paint(d.Vary(Light(stone, 0.08f), 0.06f)).Block(V(0f, 0.8f, 0.66f), V(0.44f, 0.09f, 0.3f), 0.02f).Pop();
            m.Paint(d.Colors.Soot);
            Disc(m, V(0f, 0.2f, 0f), 0.6f, 11);
            m.Paint(Mix(d.Colors.Water, d.Colors.Soot, 0.4f), Glossy);
            Disc(m, V(0f, 0.32f, 0f), 0.58f, 11);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(wood).Post(V(s * 0.72f, 0f, 0f), V(0.12f, 2.1f, 0.12f));
                m.Rod(V(s * 0.72f, 1.62f, 0f), V(s * 0.72f, 2.0f, 0.42f), 0.03f, null, 5).Rod(V(s * 0.72f, 1.62f, 0f), V(s * 0.72f, 2.0f, -0.42f), 0.03f, null, 5);
            }
            m.Paint(d.Vary(d.Colors.Wood)).Rod(V(-0.82f, 1.5f, 0f), V(0.92f, 1.5f, 0f), 0.07f, null, 8);
            m.Push(V(-0.2f, 1.5f, 0f), V(0f, 0f, -90f)).Paint(d.Colors.Rope);
            for (int i = 0; i < 7; i++)
                m.Hoop(V(0f, i * 0.05f, 0f), 0.088f, 0.044f, 0.02f, 8);
            m.Pop();
            m.Paint(d.Colors.Iron, Metal).Path(new[] { V(0.9f, 1.5f, 0f), V(0.94f, 1.5f, 0f), V(0.94f, 1.26f, 0f), V(0.99f, 1.26f, 0f) }, 0.02f, null, 5);
            float low = d.Variant == 1 ? 0.6f : 1.06f;
            m.Paint(d.Colors.Rope).Rod(V(0.02f, 1.43f, 0f), V(0.02f, low + 0.2f, 0f), 0.012f, null, 4);
            Bucket(d, V(0.02f, low - 0.14f, 0f), 0.13f, 0.24f, d.Colors.Wood, d.Colors.Water, 0.7f);
            // A little roof.
            if (d.Variant != 2)
            {
                Color roof = d.Variant == 0 ? d.Colors.Clay : d.Colors.PaleWood;
                for (int s = -1; s <= 1; s += 2)
                    for (int row = 0; row < 3; row++)
                    {
                        float t = row / 3f;
                        for (int i = 0; i < 7; i++)
                            m.Paint(d.Vary(roof, 0.14f)).Push(V(-0.84f + i * 0.28f, Mathf.Lerp(2.5f, 1.98f, t + 0.16f), s * Mathf.Lerp(0f, 0.72f, t + 0.16f)), V(s * 36f, 0f, 0f)).Box(Vector3.zero, V(0.27f, 0.035f, 0.33f)).Pop();
                    }
                m.Paint(wood).Rod(V(-0.98f, 2.52f, 0f), V(0.98f, 2.52f, 0f), 0.04f, null, 5);
            }
            else
                m.Paint(wood).Rod(V(-0.8f, 2.08f, 0f), V(0.8f, 2.08f, 0f), 0.05f, null, 6);
            d.Block(V(0f, 0.43f, 0f), V(1.56f, 0.86f, 1.56f));
            for (int s = -1; s <= 1; s += 2)
                d.Block(V(s * 0.72f, 1.5f, 0f), V(0.14f, 1.3f, 0.14f));
        }

        private static void Signpost(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Colors.DarkWood).Post(V(0f, 0f, 0f), V(0.11f, 2.42f, 0.11f), V(1f, 0f, 2f), new Vector2(0.8f, 0.8f));
            Stones(d, Vector3.zero, 0.2f, 6, 0.1f, 0.18f, d.Colors.Stone);
            for (int i = 0; i < 3 + d.Variant % 2; i++)
            {
                float y = 2.18f - i * 0.28f, side = i % 2 == 0 ? 1f : -1f;
                Color board = d.Vary(d.Colors.Wood, 0.16f);
                m.Push(V(-y * 0.034f, y, 0.075f), V(0f, side * d.Dice.Between(2f, 10f), d.Dice.Between(-5f, 5f)));
                m.Paint(board);
                PlateAt(m, new[] { new Vector2(-0.2f * side, 0.09f), new Vector2(0.46f * side, 0.09f), new Vector2(0.6f * side, 0f), new Vector2(0.46f * side, -0.09f), new Vector2(-0.2f * side, -0.09f) }, V(0f, 0f, 0f), 0.035f);
                m.Paint(Dark(board, 0.45f));
                for (int k = 0; k < 4; k++)   // writing
                    m.Box(V(side * (-0.06f + k * 0.13f), 0.012f * (k % 2), 0.0195f), V(0.09f, 0.03f, 0.004f), V(0f, 0f, k * 8f - 12f));
                m.Paint(d.Colors.Iron, Metal).Ball(V(0f, 0.045f, 0.02f), Vector3.one * 0.012f, 5, 3).Ball(V(0f, -0.045f, 0.02f), Vector3.one * 0.012f, 5, 3);
                m.Pop();
            }
            if (d.Variant == 2)
            {
                Chain(m.Paint(d.Colors.Iron, Metal), V(-0.02f, 1.24f, 0.08f), V(-0.02f, 1.14f, 0.1f), 0.03f);
                Skull(d, V(-0.02f, 0.94f, 0.1f), V(0f, 10f, 0f), 1f);
            }
            d.Block(0.2f, 2.3f, 0.2f);
        }

        private static void LaundryLine(PropDesign d)
        {
            PropMesh m = d.Into;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Colors.DarkWood).Post(V(s * 1.5f, 0f, 0f), V(0.09f, 2.2f, 0.09f), V(0f, 0f, s * -1.5f), new Vector2(0.8f, 0.8f)).Rod(V(s * 1.45f, 2.12f, -0.2f), V(s * 1.45f, 2.12f, 0.2f), 0.024f, null, 5);
            float Sag(float x) => 2.1f - 0.16f * (1f - x * x / 2.1f);
            for (int line = -1; line <= 1; line += 2)
                for (int i = 0; i < 8; i++)
                {
                    float a = -1.44f + i * 0.36f, b = a + 0.36f;
                    m.Paint(d.Colors.Rope).Rod(V(a, Sag(a), line * 0.17f), V(b, Sag(b), line * 0.17f), 0.006f, null, 3);
                }
            for (int i = 0; i < 6; i++)
            {
                float x = -1.14f + i * 0.45f, z = i % 2 == 0 ? 0.17f : -0.17f, w = d.Dice.Between(0.3f, 0.42f), l = d.Dice.Between(0.5f, 0.95f), wave = d.Dice.Between(0f, 6f);
                Color cloth = d.Vary(d.Pick(d.Colors.Linen, d.Colors.Linen, d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.DarkCloth), 0.08f);
                PropPart part = d.Moving("Washing " + (i + 1), V(x, Sag(x), z), Vector3.zero, 0f, 3f, 4f + i * 0.3f);
                int kind = (i + d.Variant) % 3;
                d.Draw(part, () =>
                {
                    PropMesh c = d.Into.Paint(cloth);
                    if (kind == 0)   // a sheet
                        c.Cloth(4, 4, (u, v) => V((u - 0.5f) * w, 0.01f - v * l, 0.03f * v * Mathf.Sin(u * 7f + wave)));
                    else if (kind == 1)
                    {   // a shirt
                        c.Cloth(3, 3, (u, v) => V((u - 0.5f) * w * 0.8f, 0.01f - v * l * 0.72f, 0.03f * v * Mathf.Sin(u * 7f + wave)));
                        for (int s = -1; s <= 1; s += 2)
                            c.Sheet(V(s * w * 0.38f, 0f, 0f), V(s * w * 0.4f, -0.14f, 0f), V(s * w * 0.68f, -0.34f, 0.01f), V(s * w * 0.6f, -0.02f, 0.01f));
                    }
                    else   // trousers
                        for (int s = -1; s <= 1; s += 2)
                            c.Cloth(1, 3, (u, v) => V(s * w * 0.2f + (u - 0.5f) * w * 0.34f, 0.01f - v * l * 0.86f, 0.04f * v * Mathf.Sin(s + wave)));
                    for (int s = -1; s <= 1; s += 2)
                        c.Paint(d.Colors.PaleWood).Box(V(s * w * 0.32f, 0.0f, 0f), V(0.016f, 0.06f, 0.03f));
                });
            }
            Basket(d, V(-0.5f, 0f, 0.02f), 0.2f, 0.22f);
            m.Paint(d.Colors.Linen).Rock(V(-0.5f, 0.2f, 0.02f), V(0.32f, 0.16f, 0.32f), 3);
            for (int s = -1; s <= 1; s += 2)
                d.Block(V(s * 1.5f, 1.1f, 0f), V(0.12f, 2.2f, 0.12f));
        }

        private static void NoticeBoard(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Colors.DarkWood).Post(V(s * 0.7f, 0f, 0f), V(0.1f, 2.0f, 0.1f));
            Boards(d, V(0f, 1.36f, 0f), V(1.34f, 0.9f, 0.05f), 5, wood, Side.Y);
            m.Paint(d.Colors.DarkWood).Box(V(0f, 1.84f, 0f), V(1.46f, 0.07f, 0.09f)).Box(V(0f, 0.89f, 0f), V(1.46f, 0.07f, 0.09f));
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 6; i++)
                    m.Paint(d.Vary(d.Colors.PaleWood, 0.14f)).Push(V(-0.7f + i * 0.28f, 2.06f, s * 0.11f), V(s * 32f, 0f, 0f)).Box(Vector3.zero, V(0.27f, 0.03f, 0.27f)).Pop();
            int papers = 6 + d.Variant;
            for (int i = 0; i < papers; i++)
            {
                Vector3 p = V(-0.5f + (i % 4) * 0.33f + d.Dice.Between(-0.03f, 0.03f), 1.58f - i / 4 * 0.42f + d.Dice.Between(-0.04f, 0.04f), 0.036f + i * 0.002f);
                float w = d.Dice.Between(0.18f, 0.27f), h = d.Dice.Between(0.24f, 0.34f), turn = d.Dice.Between(-7f, 7f);
                d.Thing(i % 3 == 0 ? "decree" : "paper", () =>
                {
                    m.Push(p, V(0f, 0f, turn));
                    m.Paint(d.Vary(d.Colors.Paper, 0.12f)).Box(Vector3.zero, V(w, h, 0.004f));
                    m.Paint(d.Colors.Ink);
                    if (i % 3 == 0)
                    {   // a wanted face
                        m.Paint(Mix(d.Colors.Paper, d.Colors.Ink, 0.55f)).Push(V(0f, 0.02f, 0.002f), V(90f, 0f, 0f)).Turn(Vector3.zero, 8, w * 0.22f, 0f, w * 0.2f, 0.003f).Pop();
                        m.Paint(d.Colors.Ink).Box(V(0f, h * 0.38f, 0.004f), V(w * 0.7f, 0.026f, 0.002f)).Box(V(0f, -h * 0.34f, 0.004f), V(w * 0.5f, 0.02f, 0.002f));
                    }
                    else
                        for (int k = 0; k < 5; k++)
                            m.Box(V(-w * 0.05f * (k % 2), h * (0.32f - k * 0.14f), 0.004f), V(w * (0.7f - 0.1f * (k % 2)), 0.008f, 0.002f));
                    m.Paint(i % 2 == 0 ? d.Colors.Cloth : d.Colors.Iron, Metal).Ball(V(0f, h * 0.44f, 0.006f), Vector3.one * 0.01f, 5, 3).Pop();
                });
            }
            d.Block(V(0f, 1.0f, 0f), V(1.5f, 2.0f, 0.14f));
        }

        private static void WaterPump(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Variant == 0 ? d.Colors.Iron * 1.2f : Mix(d.Colors.Iron, d.Colors.DarkLeaf, 0.4f));
            m.Paint(d.Colors.Stone).Block(V(0f, 0.05f, 0f), V(0.78f, 0.1f, 1.0f), 0.02f);
            m.Paint(iron, Metal).Turn(V(0f, 0.1f, -0.16f), 9, 0.17f, 0f, 0.16f, 0.05f, 0.1f, 0.08f, 0.09f, 0.72f, 0.13f, 0.76f, 0.13f, 1.0f, 0.09f, 1.05f, 0.04f, 1.12f);
            m.Hoop(V(0f, 0.44f, -0.16f), 0.115f, 0.04f, 0.03f, 9);
            m.Path(new[] { V(0f, 0.96f, -0.08f), V(0f, 0.98f, 0.1f), V(0f, 0.93f, 0.2f), V(0f, 0.84f, 0.22f) }, 0.05f, 0.042f, 7);
            m.Rod(V(0f, 1.2f, -0.16f), V(0f, 1.36f, -0.16f), 0.018f, null, 5).Path(new[] { V(0f, 1.36f, -0.08f), V(0f, 1.38f, -0.3f), V(0f, 1.22f, -0.42f), V(0f, 0.92f, -0.48f) }, 0.022f, 0.026f, 6).Rod(V(0f, 1.14f, -0.26f), V(0f, 1.36f, -0.26f), 0.018f, null, 5);
            m.Paint(d.Colors.DarkWood).Rod(V(0f, 1.02f, -0.45f), V(0f, 0.84f, -0.5f), 0.03f, null, 6);
            m.Paint(d.Colors.Soot).Box(V(0f, 0.102f, 0.24f), V(0.3f, 0.004f, 0.3f)).Paint(d.Colors.Iron, Metal);
            for (int i = 0; i < 4; i++)
                m.Box(V(-0.12f + i * 0.08f, 0.106f, 0.24f), V(0.024f, 0.01f, 0.3f));
            Bucket(d, V(0.0f, 0.11f, 0.24f), 0.13f, 0.24f, d.Colors.Wood, d.Colors.Water, 0.75f);
            if (d.Variant == 0)
                m.Shine(Mix(d.Colors.Water, d.Colors.Ice, 0.5f), 0.7f).Rod(V(0f, 0.84f, 0.22f), V(0f, 0.3f, 0.235f), 0.016f, 0.012f, 5);
            d.Block(V(0f, 0.6f, -0.1f), V(0.4f, 1.2f, 0.4f));
        }

        private static void Trough(PropDesign d)
        {
            PropMesh m = d.Into;
            if (d.Variant == 0)
            {   // hollowed out of a trunk
                Color bark = d.Vary(d.Colors.Bark);
                m.Push(V(0f, 0.36f, 0f), V(90f, 0f, 0f));
                for (int i = 0; i < 7; i++)
                {
                    float a = 100f + i * 26.6f, b = a + 26.6f;
                    Vector3 P(float w, float r, float y) => V(Mathf.Sin(w * Mathf.Deg2Rad) * r, y, -Mathf.Cos(w * Mathf.Deg2Rad) * r);
                    Vector3 o = P((a + b) * 0.5f, 1f, 0f);
                    m.Paint(d.Vary(bark, 0.1f)).Quad(P(a, 0.32f, -0.82f), P(b, 0.32f, -0.82f), P(b, 0.32f, 0.82f), P(a, 0.32f, 0.82f), o);
                    m.Paint(d.Colors.PaleWood).Quad(P(a, 0.25f, -0.76f), P(b, 0.25f, -0.76f), P(b, 0.25f, 0.76f), P(a, 0.25f, 0.76f), -o);
                }
                m.Pop();
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(d.Colors.PaleWood).Push(V(0f, 0.36f, s * 0.8f), V(90f, 0f, 0f)).Turn(V(0f, -0.03f, 0f), 12, 0.31f, 0f, 0.31f, 0.06f).Pop();
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(d.Colors.PaleWood).Box(V(s * 0.285f, 0.415f, 0f), V(0.07f, 0.02f, 1.6f)).Paint(d.Colors.DarkWood).Box(V(0f, 0.05f, s * 0.5f), V(0.6f, 0.1f, 0.1f));
            }
            else
            {
                Color stone = d.Vary(d.Variant == 1 ? d.Colors.Stone : d.Colors.PaleStone);
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(d.Vary(stone, 0.05f)).Post(V(s * 0.29f, 0.08f, 0f), V(0.13f, 0.52f, 1.66f), default, new Vector2(0.86f, 1f)).Post(V(0f, 0.08f, s * 0.77f), V(0.5f, 0.52f, 0.13f), default, new Vector2(1f, 0.86f));
                m.Paint(Dark(stone, 0.7f)).Box(V(0f, 0.16f, 0f), V(0.5f, 0.12f, 1.44f)).Box(V(0f, 0.05f, 0f), V(0.66f, 0.1f, 1.5f));
                m.Paint(d.Colors.Moss).Rock(V(0.32f, 0.08f, 0.6f), V(0.1f, 0.24f, 0.4f), 1);
            }
            bool hay = d.Variant == 2;
            if (!hay)
                m.Paint(d.Colors.Water, Glossy).Box(V(0f, 0.4f, 0f), V(0.46f, 0.02f, 1.5f));
            else
            {
                m.Paint(d.Colors.Straw).Rock(V(0f, 0.5f, 0f), V(0.5f, 0.3f, 1.44f), 3);
                for (int i = 0; i < 26; i++)
                {
                    Vector3 p = V(d.Dice.Between(-0.2f, 0.2f), 0.52f, d.Dice.Between(-0.66f, 0.66f));
                    m.Paint(d.Vary(d.Colors.Straw, 0.2f)).Rod(p, p + V(d.Dice.Between(-0.16f, 0.16f), d.Dice.Between(0.05f, 0.14f), d.Dice.Between(-0.16f, 0.16f)), 0.007f, 0.004f, 3);
                }
            }
            d.Block(0.72f, 0.6f, 1.7f);
        }

        private static void FruitCrates(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Push(V(-0.26f, 0f, 0f), V(0f, 4f, 0f));
            Heaps(d, V(0f, 0f, 0f), 0.84f, 0.7f, true);
            m.Pop();
            m.Push(V(-0.3f, 0.23f, -0.12f), V(0f, -7f, 0f));
            Heaps(d, V(0f, 0f, 0f), 0.82f, 0.4f, true);
            m.Pop();
            Basket(d, V(0.48f, 0f, 0.14f), 0.2f, 0.26f);
            Color fruit = d.Variant % 2 == 0 ? new Color(0.75f, 0.12f, 0.1f) : new Color(0.45f, 0.55f, 0.16f);
            for (int i = 0; i < 11; i++)
                d.Thing(d.Variant % 2 == 0 ? "apple" : "pear", () => m.Paint(d.Vary(fruit, 0.16f), Glossy).Ball(V(0.48f, 0.25f, 0.14f) + Round(i * 137.5f, 0.13f * Mathf.Sqrt(i / 11f), 0.03f * (1f - i / 11f)), Vector3.one * 0.048f, 6, 4));
            if (d.Variant > 1)
                Sack(d, V(0.5f, 0f, -0.24f), 0.36f, 0.5f, d.Colors.Linen, 20f, true);
            else
                Barrel(d, V(0.5f, 0f, -0.26f), 0.17f, 0.42f, d.Colors.Wood, d.Colors.Iron, true);
            for (int i = 0; i < 3; i++)
                d.Thing(d.Variant % 2 == 0 ? "apple" : "pear", () => m.Paint(d.Vary(fruit), Glossy).Ball(V(0.1f + i * 0.15f, 0.045f, 0.4f - 0.05f * (i % 2)), Vector3.one * 0.045f, 6, 4));
            d.Block(V(0f, 0.32f, 0f), V(1.34f, 0.64f, 0.76f));
        }

        private static void ClothBales(PropDesign d)
        {
            PropMesh m = d.Into;
            Color[] cloths = { d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.Trim, d.Colors.DarkCloth, d.Colors.Linen, d.Colors.DarkLeaf };
            m.Paint(d.Colors.Wood).Box(V(0f, 0.05f, -0.2f), V(1.2f, 0.1f, 0.1f)).Box(V(0f, 0.05f, 0.2f), V(1.2f, 0.1f, 0.1f));
            int k = d.Variant;
            for (int row = 0; row < 3; row++)
                for (int i = 0; i < 4 - row; i++)
                {
                    Color c = d.Vary(cloths[k++ % cloths.Length], 0.1f);
                    const float r = 0.125f;
                    Vector3 p = V((i - (3 - row) * 0.5f) * r * 2.06f - 0.06f, 0.1f + r + row * r * 1.76f, d.Dice.Between(-0.03f, 0.03f));
                    d.Thing("cloth", () =>
                    {
                        m.Push(p, V(90f, 0f, 0f)).Paint(c).Turn(V(0f, -0.36f, 0f), 10, r, 0f, r, 0.72f).Paint(Dark(c, 0.8f)).Turn(V(0f, 0.361f, 0f), 9, r * 0.68f, 0f, r * 0.68f, 0.004f).Paint(d.Colors.PaleWood).Turn(V(0f, 0.36f, 0f), 6, 0.022f, 0f, 0.022f, 0.03f).Pop();
                        m.Paint(Light(c, 0.12f)).Box(p + V(r * 0.72f, r * 0.72f, 0f), V(0.05f, 0.05f, 0.71f), V(0f, 0f, 45f));
                    });
                }
            // Some that stand.
            for (int i = 0; i < 2; i++)
            {
                Color c = d.Vary(cloths[(k + i) % cloths.Length], 0.1f);
                d.Thing("cloth", () => m.Push(V(0.52f + i * 0.02f, 0f, 0.16f - i * 0.36f), V(i * 7f - 3f, 0f, 8f - i * 3f)).Paint(c).Turn(Vector3.zero, 9, 0.085f, 0f, 0.085f, 0.96f - i * 0.16f).Paint(d.Colors.PaleWood).Turn(V(0f, 0.95f - i * 0.16f, 0f), 6, 0.02f, 0f, 0.02f, 0.1f).Pop());
            }
            d.Block(V(0f, 0.36f, 0f), V(1.16f, 0.72f, 0.74f));
        }

        private static void Stool(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Variant == 1 ? d.Colors.DarkWood : d.Colors.Wood);
            int legs = d.Variant == 2 ? 4 : 3;
            for (int i = 0; i < legs; i++)
                m.Paint(d.Vary(wood)).Rod(Round(i * 360f / legs + 20f, 0.19f), Round(i * 360f / legs + 20f, 0.1f, 0.44f), 0.02f, 0.024f, 6).Rod(Round(i * 360f / legs + 20f, 0.155f, 0.17f), Round((i + 1) * 360f / legs + 20f, 0.155f, 0.17f), 0.011f, null, 5);
            m.Paint(d.Vary(wood)).Turn(V(0f, 0.43f, 0f), 11, 0.17f, 0f, 0.185f, 0.012f, 0.185f, 0.034f, 0.17f, 0.045f);
            if (d.Variant == 1)
                m.Paint(d.Colors.Cloth).Turn(V(0f, 0.475f, 0f), 11, 0.17f, 0f, 0.172f, 0.02f, 0.13f, 0.036f);
            d.Block(0.36f, 0.48f, 0.36f);
        }

        private static void DrainGrate(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.Stone, 0.06f);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(stone)).Box(V(s * 0.44f, 0.018f, 0f), V(0.14f, 0.036f, 1.02f)).Paint(d.Vary(stone)).Box(V(0f, 0.018f, s * 0.44f), V(0.74f, 0.036f, 0.14f));
            m.Paint(d.Colors.Soot * 0.5f).Box(V(0f, 0.004f, 0f), V(0.75f, 0.006f, 0.75f));
            if (d.Variant == 1)
                m.Shine(d.LightOr(d.Colors.Poison), 0.8f).Box(V(0f, 0.008f, 0f), V(0.7f, 0.004f, 0.7f));
            m.Paint(d.Variant == 2 ? d.Colors.Rust : d.Colors.Iron, Metal);
            for (int i = 0; i < 6; i++)
                m.Box(V(-0.31f + i * 0.124f, 0.026f, 0f), V(0.03f, 0.022f, 0.74f));
            for (int i = 0; i < 2; i++)
                m.Box(V(0f, 0.03f, -0.18f + i * 0.36f), V(0.74f, 0.024f, 0.03f));
            m.Paint(d.Colors.Moss).Rock(V(0.4f, 0.026f, 0.4f), V(0.3f, 0.05f, 0.24f), 2);
            if (d.Variant == 1)
                d.Shines(V(0f, 0.4f, 0f), d.LightOr(d.Colors.Poison), 0.35f, 3f);
        }

        // ------------------------------------------------------------------ islands in the wind

        private static void RopePost(PropDesign d)
        {
            PropMesh m = d.Into;
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = V(-0.86f + i * 0.86f, 0f, 0f);
                m.Paint(d.Vary(d.Colors.Wood)).Post(p, V(0.12f, 1.12f, 0.12f), V(d.Dice.Between(-3f, 3f), i * 30f, d.Dice.Between(-3f, 3f)), new Vector2(0.86f, 0.86f));
                m.Paint(d.Colors.Rope).Hoop(p + V(0f, 0.9f, 0f), 0.095f, 0.07f, 0.03f, 8).Hoop(p + V(0f, 0.5f, 0f), 0.098f, 0.06f, 0.03f, 8);
                if (d.Variant == 1)
                    m.Paint(d.Pick(d.Colors.Cloth, d.Colors.Trim, d.Colors.Ice)).Sheet(p + V(0.06f, 0.94f, 0.06f), p + V(0.1f, 0.9f, 0.07f), p + V(0.16f, 0.56f, 0.13f), p + V(0.07f, 0.6f, 0.11f));
                Stones(d, p, 0.13f, 4, 0.06f, 0.13f, d.Colors.Rock);
            }
            for (int i = 0; i < 2; i++)
                for (int r = 0; r < 2; r++)
                {
                    float y = r == 0 ? 0.93f : 0.53f, x = -0.86f + i * 0.86f;
                    m.Paint(d.Colors.Rope).Path(new[] { V(x, y, 0f), V(x + 0.22f, y - 0.1f, 0f), V(x + 0.43f, y - 0.14f, 0f), V(x + 0.64f, y - 0.1f, 0f), V(x + 0.86f, y, 0f) }, 0.018f, null, 5);
                }
            d.Block(1.84f, 1.05f, 0.16f);
        }

        private static void WindChimes(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Colors.DarkWood).Path(new[] { V(-0.36f, 0f, 0f), V(-0.38f, 1.2f, 0f), V(-0.3f, 1.9f, 0f), V(-0.04f, 2.16f, 0f), V(0.24f, 2.14f, 0f) }, 0.055f, 0.03f, 6);
            Stones(d, V(-0.36f, 0f, 0f), 0.17f, 6, 0.1f, 0.2f, d.Colors.Rock);
            m.Paint(d.Colors.Rope).Rod(V(0.12f, 2.14f, 0f), V(0.12f, 1.95f, 0f), 0.006f, null, 3);
            Color metal = d.Variant == 0 ? d.Colors.Silver : d.Variant == 1 ? d.Colors.PaleWood : d.Colors.Ice;
            PropPart ring = d.Moving("Chimes", V(0.12f, 1.95f, 0f), Vector3.zero, 0f, 6f, 5f);
            d.Draw(ring, () =>
            {
                PropMesh a = d.Into;
                a.Paint(d.Colors.DarkWood).Turn(V(0f, -0.03f, 0f), 9, 0.17f, 0f, 0.17f, 0.025f, 0.03f, 0.05f);
                for (int i = 0; i < 7; i++)
                {
                    Vector3 p = Round(i * 360f / 7f, 0.14f, -0.03f);
                    float l = 0.3f + 0.055f * ((i * 3) % 7);
                    a.Paint(d.Colors.Rope).Rod(p, p + V(0f, -0.1f, 0f), 0.003f, null, 3);
                    if (d.Variant == 2)
                        a.Shine(d.LightOr(metal), 1.4f).Turn(p + V(0f, -0.1f - l * 0.7f, 0f), 5, 0f, 0f, 0.024f, l * 0.3f, 0.02f, l * 0.6f, 0f, l * 0.7f);
                    else
                        a.Paint(d.Vary(metal), d.Variant == 0 ? Metal : Matte).Rod(p + V(0f, -0.1f, 0f), p + V(0f, -0.1f - l, 0f), 0.017f, null, 6);
                }
                a.Paint(d.Colors.Rope).Rod(V(0f, -0.03f, 0f), V(0f, -0.84f, 0f), 0.003f, null, 3).Paint(d.Colors.PaleWood).Turn(V(0f, -0.42f, 0f), 7, 0.05f, 0f, 0.05f, 0.03f);
                a.Paint(d.Colors.Cloth);
                PlateAt(a, Scaled(Diamond, 0.08f, 0.16f), V(0f, -0.92f, 0f), 0.01f);
            });
            if (d.Variant == 2)
                d.Shines(V(0.12f, 1.5f, 0.3f), d.LightOr(d.Colors.Ice), 0.3f, 3.5f);
            d.Block(V(-0.34f, 0.8f, 0f), V(0.2f, 1.6f, 0.2f));
        }

        private static void PrayerFlags(PropDesign d)
        {
            PropMesh m = d.Into;
            Color[] colors = { new Color(0.16f, 0.3f, 0.62f), d.Colors.Linen, d.Colors.Cloth, d.Colors.DarkLeaf, new Color(0.85f, 0.65f, 0.15f) };
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Colors.DarkWood).Rod(V(s * 1.5f, 0f, 0f), V(s * 1.46f, 2.5f, 0f), 0.05f, 0.03f, 6);
                Stones(d, V(s * 1.42f, 0f, 0f), 0.14f, 5, 0.1f, 0.18f, d.Colors.Rock);
                m.Paint(d.Colors.Cloth).Ball(V(s * 1.46f, 2.52f, 0f), Vector3.one * 0.05f, 6, 4);
            }
            int lines = d.Variant == 1 ? 1 : 2;
            for (int line = 0; line < lines; line++)
            {
                float top = 2.42f - line * 0.42f, sag = 0.34f - line * 0.1f;
                Vector3 P(float t) => V(Mathf.Lerp(-1.46f, 1.46f, t), top - sag * 4f * t * (1f - t), 0f);
                for (int i = 0; i < 10; i++)
                    m.Paint(d.Colors.Rope).Rod(P(i / 10f), P((i + 1) / 10f), 0.006f, null, 3);
                for (int i = 0; i < 9; i++)
                {
                    float t = (i + 0.8f) / 10.6f;
                    Vector3 p = P(t);
                    Color c = d.Vary(colors[(i + line * 2) % colors.Length], 0.08f);
                    float slope = Mathf.Atan2(P(t + 0.02f).y - P(t - 0.02f).y, 2.92f * 0.04f) * Mathf.Rad2Deg;
                    PropPart flag = d.Moving("Flag", p, Vector3.zero, 0f, 9f, 2.6f + (i % 4) * 0.3f, V(0f, 0f, slope));
                    int k = i;
                    d.Draw(flag, () =>
                    {
                        if (d.Variant == 2)
                            d.Into.Paint(c).Sheet(V(-0.11f, 0f, 0f), V(0.11f, 0f, 0f), V(0f, -0.3f, 0.02f), V(0f, -0.3f, 0.02f));
                        else
                            d.Into.Paint(c).Cloth(2, 3, (u, v) => V((u - 0.5f) * 0.22f, -v * 0.27f, 0.02f * v * Mathf.Sin(u * 6f + k)));
                    });
                }
            }
            for (int s = -1; s <= 1; s += 2)
                d.Block(V(s * 1.48f, 1.2f, 0f), V(0.14f, 2.4f, 0.14f));
        }

        private static void Cairn(PropDesign d)
        {
            PropMesh m = d.Into;
            float y = 0f;
            int layers = 6 + d.Variant % 2;
            for (int i = 0; i < layers; i++)
            {
                float t = i / (float)layers, r = Mathf.Lerp(0.44f, 0.12f, t), h = Mathf.Lerp(0.26f, 0.15f, t);
                int around = i < 3 ? 5 - i : 1;
                if (around > 1)
                    for (int k = 0; k < around; k++)
                        m.Paint(d.Vary(d.Colors.Rock, 0.16f)).Rock(Round(k * 360f / around + i * 40f, r * 0.62f, y + h * 0.5f), V(r * 1.0f, h * 1.24f, r * 0.96f), k + i * 5, V(0f, k * 70f, 0f));
                else
                    m.Paint(d.Vary(d.Colors.Rock, 0.16f)).Rock(V(d.Dice.Between(-0.03f, 0.03f), y + h * 0.5f, d.Dice.Between(-0.03f, 0.03f)), V(r * 2f, h * 1.2f, r * 1.84f), i, V(0f, i * 50f, 0f));
                y += h * 0.92f;
            }
            if (d.Variant == 1)
            {
                m.Paint(d.Colors.DarkWood).Rod(V(0.1f, 0.4f, 0f), V(0.2f, y + 0.24f, 0f), 0.02f, null, 5);
                m.Paint(d.Colors.Cloth).Sheet(V(0.2f, y + 0.22f, 0f), V(0.2f, y + 0.04f, 0f), V(0.46f, y + 0.02f, 0.05f), V(0.46f, y + 0.16f, 0.05f));
            }
            else if (d.Variant == 2)
            {
                m.Shine(d.LightOr(d.Colors.Ice), 1.7f);
                for (int i = 0; i < 5; i++)
                    m.Push(Round(i * 72f, 0.41f - 0.05f * (i % 3), 0.2f + (i % 3) * 0.2f), V(-20f, i * 72f, 0f)).Box(Vector3.zero, V(0.02f, 0.1f, 0.03f)).Box(V(0.025f, 0.02f, 0f), V(0.05f, 0.02f, 0.03f), V(0f, 0f, 40f)).Pop();
                d.Shines(V(0f, 0.8f, 0.6f), d.LightOr(d.Colors.Ice), 0.4f, 3.5f);
            }
            Tuft(d, V(0.4f, 0f, 0.22f), 7, 0.2f, 0.1f, d.Colors.Leaf);
            d.Block(0.76f, 1.1f, 0.76f);
        }

        private static void Menhir(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.Stone, 0.1f);
            float h = d.Variant == 1 ? 1.9f : 2.4f;
            m.Push(Vector3.zero, V(d.Dice.Between(-4f, 4f), d.Dice.Between(-12f, 12f), d.Dice.Between(-5f, 5f)));
            m.Paint(stone);
            Loft(m, V(0f, -0.05f, 0f), 7, 0.44f, 0.28f, 0f, 0f, 0.48f, 0.3f, h * 0.25f, 0.02f, 0.42f, 0.27f, h * 0.6f, 0f, 0.31f, 0.22f, h * 0.88f, -0.02f, 0.12f, 0.12f, h, -0.03f);
            m.Paint(d.Colors.Moss).Rock(V(-0.06f, h * 0.96f, 0f), V(0.32f, 0.14f, 0.3f), 1).Rock(V(-0.2f, h * 0.86f, 0.02f), V(0.26f, 0.14f, 0.36f), 3).Rock(V(0.32f, h * 0.2f, 0.12f), V(0.36f, 0.5f, 0.36f), 2);
            if (d.Variant > 1)
            {   // spirals somebody carved
                m.Shine(d.LightOr(d.Variant == 2 ? d.Colors.Magic : d.Colors.Ice), 1.7f);
                for (int k = 0; k < 2; k++)
                {
                    Vector3 c = V(k == 0 ? 0f : 0.05f, h * (k == 0 ? 0.62f : 0.32f), 0.3f);
                    for (int i = 0; i < 14; i++)
                    {
                        float a = i * 40f * Mathf.Deg2Rad, b = (i + 1) * 40f * Mathf.Deg2Rad, ra = 0.02f + i * 0.0105f, rb = 0.02f + (i + 1) * 0.0105f;
                        Strip(m, c + V(Mathf.Cos(a) * ra, Mathf.Sin(a) * ra, 0f), c + V(Mathf.Cos(b) * rb, Mathf.Sin(b) * rb, 0f), 0.02f, 0.05f);
                    }
                }
                d.Shines(V(0f, h * 0.5f, 0.8f), d.LightOr(d.Variant == 2 ? d.Colors.Magic : d.Colors.Ice), 0.45f, 4f);
            }
            m.Pop();
            Stones(d, Vector3.zero, 0.46f, 6, 0.12f, 0.24f, d.Colors.Rock);
            Tuft(d, V(0.42f, 0f, 0.26f), 8, 0.24f, 0.12f, d.Colors.Leaf);
            d.Block(0.86f, h * 0.94f, 0.54f);
        }

        private static void WindTree(PropDesign d)
        {
            PropMesh m = d.Into;
            Color bark = d.Vary(d.Colors.Bark), leaf = d.Variant == 0 ? d.Colors.DarkLeaf : d.Variant == 1 ? d.Colors.Flower : d.Colors.Leaf;
            Vector3[] trunk = { V(-0.2f, 0f, 0f), V(-0.24f, 0.4f, 0.03f), V(-0.12f, 0.85f, -0.02f), V(0.12f, 1.25f, 0.02f), V(0.42f, 1.55f, 0f), V(0.78f, 1.74f, 0.02f) };
            m.Paint(bark).Path(trunk, 0.13f, 0.045f, 7);
            for (int i = 0; i < 5; i++)
                m.Paint(d.Vary(bark)).Path(new[] { V(-0.2f, 0.16f, 0f), V(-0.2f, 0.05f, 0f) + Round(i * 72f, 0.22f), V(-0.2f, 0f, 0f) + Round(i * 72f + 16f, 0.4f) }, 0.06f, 0.015f, 5);
            // Every branch follows the wind, the leaves are flat clouds.
            for (int i = 0; i < 6; i++)
            {
                Vector3 from = trunk[2 + i % 4], to = from + V(0.36f + 0.07f * (i % 3), 0.3f + 0.05f * (i % 2), (i - 2.5f) * 0.17f);
                m.Paint(d.Vary(bark)).Path(new[] { from, Vector3.Lerp(from, to, 0.5f) + V(0f, 0.09f, 0f), to }, 0.045f, 0.016f, 5);
                if (d.Variant != 2 || i % 2 == 0)
                    m.Paint(d.Vary(leaf, 0.14f)).Rock(to + V(0.12f, 0.08f, 0f), V(0.72f, 0.26f, 0.5f), i, V(0f, d.Dice.Between(-14f, 14f), 7f), 0.2f);
            }
            m.Paint(d.Vary(leaf)).Rock(V(0.86f, 1.96f, 0f), V(0.9f, 0.3f, 0.66f), 9, V(0f, 0f, 6f), 0.2f);
            Stones(d, V(-0.2f, 0f, 0f), 0.34f, 5, 0.1f, 0.2f, d.Colors.Rock);
            Tuft(d, V(0.12f, 0f, 0.26f), 9, 0.24f, 0.1f, d.Colors.Leaf);
            d.Block(V(-0.2f, 0.9f, 0f), V(0.32f, 1.8f, 0.32f));
        }
    }
}
