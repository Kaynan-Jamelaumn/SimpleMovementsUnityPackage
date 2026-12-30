using UnityEngine;

namespace ProceduralDungeon
{
    // Crypts, burial galleries and the dead.
    public static partial class PropModels
    {
        private static void Graves()
        {
            const string g = "Crypt";
            Add(DungeonPrimitive.Sarcophagus, "Sarcophagus", g, 4, new PropBox(-0.56f, 0.72f, 0f, 1.24f, -1.12f, 1.14f, PropBody.Solid), Sarcophagus);
            Add(DungeonPrimitive.BurialShelf, "Burial Shelf", g, 4, Stands(2.2f, 0.74f, 1.84f), BurialShelf);
            Add(DungeonPrimitive.Coffin, "Coffin", g, 4, new PropBox(-0.5f, 0.66f, 0f, 0.7f, -1.04f, 1.1f, PropBody.Solid), Coffin);
            Add(DungeonPrimitive.UprightCoffin, "Leaning Coffin", g, 4, new PropBox(-0.48f, 0.7f, 0f, 2.1f, -0.36f, 0.54f, PropBody.Solid), UprightCoffin);
            Add(DungeonPrimitive.Headstone, "Headstone", g, 6, new PropBox(-0.43f, 0.43f, 0f, 1.32f, -0.22f, 0.32f, PropBody.Solid), Headstone);
            Add(DungeonPrimitive.GraveMound, "Grave", g, 3, new PropBox(-0.78f, 0.78f, 0f, 1.24f, -1.26f, 1.1f, PropBody.Solid), GraveMound);
            Add(DungeonPrimitive.GraveLantern, "Grave Light", g, 3, Lies(0.34f, 0.34f, 0.5f), GraveLantern);
            Add(DungeonPrimitive.Wreath, "Wreath", g, 3, new PropBox(-0.36f, 0.36f, 0f, 0.74f, -0.2f, 0.26f, PropBody.Flat), Wreath);
            Add(DungeonPrimitive.Bones, "Bones", g, 6, Lies(1.24f, 1.2f, 0.3f), Bones);
            Add(DungeonPrimitive.SkullPile, "Skull Pile", g, 3, Lies(1.1f, 1.0f, 0.72f), SkullPile);
            Add(DungeonPrimitive.ChainedSkeleton, "Chained Skeleton", g, 3, OnWall(1.06f, 0f, 2.12f, 0.06f, 0.95f), ChainedSkeleton);
            Add(DungeonPrimitive.LostAdventurer, "Lost Adventurer", g, 4, new PropBox(-0.76f, 0.64f, 0f, 0.96f, -0.16f, 1.18f, PropBody.Flat), LostAdventurer);
            Add(DungeonPrimitive.Cobweb, "Cobweb", g, 4, OnWall(1.1f, -0.6f, 0.46f, 0.45f, 0.38f), Cobweb);
        }

        private static void Sarcophagus(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Variant == 2 ? d.Colors.DarkStone * 1.2f : d.Colors.Stone, 0.06f), light = Light(stone, 0.1f), dark = Dark(stone, 0.7f);
            m.Paint(dark).Block(V(0f, 0.07f, 0f), V(1.08f, 0.14f, 2.2f), 0.025f);
            m.Paint(stone).Box(V(0f, 0.42f, 0f), V(0.86f, 0.58f, 1.94f));
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 0; i < 4; i++)
                {
                    m.Paint(dark);
                    PlateAt(m, Pointed(0.3f, 0.42f, 3), V(s * 0.431f, 0.18f, -0.69f + i * 0.46f), 0.014f, V(0f, 90f, 0f));
                    m.Paint(light);
                    if (d.Variant != 3)
                        m.Push(V(s * 0.44f, 0.18f, -0.69f + i * 0.46f), V(0f, s * 90f, 0f)).Post(Vector3.zero, V(0.13f, 0.28f, 0.05f), default, new Vector2(0.6f, 0.8f)).Ball(V(0f, 0.32f, 0.01f), V(0.045f, 0.05f, 0.03f), 6, 3).Pop();   // small mourners in the niches
                }
                m.Paint(dark);
                PlateAt(m, Pointed(0.44f, 0.46f, 3), V(0f, 0.17f, s * 0.971f), 0.014f);
                m.Paint(d.Colors.Gold, Metal);
                Emblem(d, V(0f, 0.36f, s * 0.98f), 0.26f, new[] { 0, 4, 5, 7 }[d.Variant], 0.012f);
            }
            bool open = d.Variant == 1;
            m.Push(open ? V(0.17f, 0.76f, 0.04f) : V(0f, 0.76f, 0f), open ? V(0f, 4f, -3f) : default);
            m.Paint(light).Block(V(0f, 0.07f, 0f), V(0.98f, 0.14f, 2.08f), 0.04f);
            if (d.Variant == 0)
            {   // the knight himself lies on it, a sword in his hands
                m.Push(V(0f, 0.25f, 0.86f), V(-90f, 0f, 0f), 0.98f);
                m.Paint(stone);
                Loft(m, Vector3.zero, 7, 0.16f, 0.1f, 0f, 0f, 0.15f, 0.1f, 0.5f, 0f, 0.18f, 0.12f, 1.0f, 0f, 0.21f, 0.12f, 1.36f, 0f, 0.08f, 0.07f, 1.46f, 0f);
                m.Push(V(0f, 1.46f, 0.02f));
                HeadOf(d, Head.Crown, stone, light, dark, Matte);
                m.Pop();
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(stone).Path(new[] { V(s * 0.21f, 1.33f, 0f), V(s * 0.25f, 1.04f, 0.04f), V(s * 0.03f, 1.02f, 0.15f) }, 0.05f, 0.04f, 5);
                d.Fixed(() => Sword(d, V(0f, 0.94f, 0.17f), V(180f, 0f, 0f), 0.8f, light, dark));
                m.Pop();
                m.Paint(dark).Block(V(0f, 0.2f, -0.76f), V(0.42f, 0.12f, 0.28f), 0.05f);   // his pillow
            }
            else if (d.Variant == 2)
            {   // a coffin's shape carved on the lid
                m.Paint(dark);
                m.Push(V(0f, 0.145f, 0f), V(-90f, 0f, 0f));
                PlateAt(m, new[] { new Vector2(-0.16f, -0.86f), new Vector2(-0.3f, 0.5f), new Vector2(-0.18f, 0.86f), new Vector2(0.18f, 0.86f), new Vector2(0.3f, 0.5f), new Vector2(0.16f, -0.86f) }, Vector3.zero, 0.024f);
                m.Paint(d.Colors.Silver, Metal);
                Emblem(d, V(0f, 0.2f, 0.016f), 0.66f, 5, 0.014f);
                m.Pop();
                Candle(d, V(0.36f, 0.14f, 0.86f), 0.09f, 0.03f);
                Candle(d, V(-0.36f, 0.14f, 0.86f), 0.13f, 0.03f);
                d.Burns(V(0f, 0.5f, 0.86f), 0.4f, 4f);
            }
            else
            {
                m.Paint(stone).Block(V(0f, 0.17f, 0f), V(0.66f, 0.07f, 1.7f), 0.03f);
                m.Paint(dark).Box(V(0f, 0.21f, 0f), V(0.1f, 0.014f, 1.4f)).Box(V(0f, 0.21f, -0.36f), V(0.44f, 0.014f, 0.1f));
            }
            m.Pop();
            if (open)
            {   // dark inside, with a hand on the edge
                m.Paint(d.Colors.Soot).Box(V(0f, 0.716f, 0f), V(0.7f, 0.004f, 1.78f));
                LongBone(d, V(-0.26f, 0.72f, 0.2f), V(-0.42f, 0.78f, 0.12f), 0.012f);
                for (int i = 0; i < 4; i++)
                    LongBone(d, V(-0.42f, 0.78f, 0.12f + i * 0.02f), V(-0.47f, 0.7f, 0.08f + i * 0.035f), 0.006f);
                d.Fixed(() => Skull(d, V(-0.22f, 0.7f, -0.5f), V(-30f, -40f, 0f)));
                Web(d, V(-0.43f, 0.72f, 0.95f), V(0f, 0.2f, -1f).normalized, V(0f, -1f, 0f), 0.4f, d.Colors.Linen);
            }
            if (d.Variant == 3)
            {   // broken at a corner; stones lie around
                m.Paint(dark).Rock(V(0.36f, 0.6f, 0.9f), V(0.24f, 0.32f, 0.18f), 7);
                Stones(d, V(0.36f, 0.14f, 0.98f), 0.07f, 5, 0.05f, 0.1f, stone);
            }
            d.Block(0.98f, 0.92f, 2.1f);
        }

        private static void BurialShelf(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.Stone, 0.06f), dark = Dark(stone, 0.72f);
            m.Paint(Dark(stone, 0.45f)).Box(V(0f, 0.85f, -0.33f), V(2.1f, 1.62f, 0.04f));
            for (int i = 0; i < 3; i++)
                m.Paint(d.Vary(stone, 0.05f)).Block(V(0f, i == 0 ? 0.07f : i == 1 ? 0.86f : 1.64f, 0f), V(2.18f, 0.14f, 0.7f), 0.02f);
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 2; i++)
                    m.Paint(d.Vary(dark, 0.06f)).Block(V(s * 1.0f, 0.46f + i * 0.79f, 0f), V(0.17f, 0.66f, 0.66f), 0.02f);
            for (int level = 0; level < 2; level++)
            {
                float y = level == 0 ? 0.145f : 0.935f;
                int what = (d.Variant + level * 2 + (d.Variant > 1 ? 1 : 0)) % 5;
                if (what == 0)
                {   // somebody wrapped in linen
                    m.Push(V(0.82f, y + 0.13f, 0.02f), V(0f, 0f, 90f));
                    m.Paint(d.Vary(d.Colors.Linen, 0.08f) * 0.86f);
                    Loft(m, Vector3.zero, 8, 0.09f, 0.1f, 0f, 0f, 0.1f, 0.1f, 0.14f, 0f, 0.09f, 0.1f, 0.6f, 0f, 0.13f, 0.17f, 0.9f, 0f, 0.14f, 0.2f, 1.22f, 0f, 0.07f, 0.09f, 1.34f, 0f, 0.1f, 0.1f, 1.44f, 0f, 0.09f, 0.09f, 1.56f, 0f, 0.03f, 0.03f, 1.62f, 0f);
                    m.Paint(Dark(d.Colors.Linen, 0.66f));
                    for (int i = 0; i < 6; i++)
                        Loft(m, V(0f, 0.2f + i * 0.2f, 0f), 8, 0.115f + i * 0.007f, 0.115f + i * 0.02f, 0f, 0f, 0.115f + i * 0.007f, 0.115f + i * 0.02f, 0.025f, 0f);
                    m.Pop();
                }
                else if (what == 1 || what == 4)
                {   // only bones are left
                    m.Push(V(0.1f, y, 0.02f), V(0f, 90f, 0f));
                    Skeleton(d, Vector3.zero, 0f, 0.95f, what == 1);
                    m.Pop();
                }
                else if (what == 2)
                {   // urns
                    for (int i = 0; i < 4; i++)
                        d.Thing("urn", () => Jar(d, V(-0.62f + i * 0.41f, y, d.Dice.Between(-0.06f, 0.1f)), d.Dice.Between(0.3f, 0.44f), d.Vary(i % 2 == 0 ? d.Colors.Clay : d.Colors.DarkClay, 0.15f), i % 3 == 1 ? 1 : 0, Matte));
                }
                else
                {   // skulls in a row
                    for (int i = 0; i < 9; i++)
                        Skull(d, V(-0.7f + i * 0.175f, y, 0.12f), V(0f, d.Dice.Between(-24f, 24f), 0f), 1f, null, d.Dice.Chance(0.5f));
                    for (int i = 0; i < 6; i++)
                        LongBone(d, V(-0.7f + i * 0.02f, y + 0.03f + (i % 2) * 0.03f, -0.12f - i * 0.02f), V(0.72f - i * 0.03f, y + 0.03f + (i % 3) * 0.03f, -0.1f - i * 0.02f), 0.018f);
                }
            }
            if (d.Variant % 2 == 0)
                Candle(d, V(0.9f, 1.71f, 0.16f), 0.1f, 0.028f, false);
            Web(d, V(0.9f, 1.56f, 0.3f), V(-1f, 0f, 0f), V(0f, -1f, 0f), 0.42f, d.Colors.Linen);
            d.Block(2.18f, 1.7f, 0.7f);
        }

        private static readonly Vector2[] CoffinShape = { new Vector2(-0.22f, -0.97f), new Vector2(-0.42f, 0.46f), new Vector2(-0.24f, 0.97f), new Vector2(0.24f, 0.97f), new Vector2(0.42f, 0.46f), new Vector2(0.22f, -0.97f) };

        /// <summary>The box of a coffin, lying: open upwards, its head towards +y of the outline. Drawn in the x-y plane, 0.4 deep along z.</summary>
        private static void CoffinBox(PropDesign d, Color wood, float depth, bool dark)
        {
            PropMesh m = d.Into;
            m.Paint(dark ? Dark(wood, 0.4f) : wood);
            PlateAt(m, CoffinShape, V(0f, 0f, 0.02f), 0.04f);
            for (int i = 0; i < CoffinShape.Length; i++)
            {
                Vector2 a = CoffinShape[i], b = CoffinShape[(i + 1) % CoffinShape.Length];
                float turn = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
                m.Paint(d.Vary(wood, 0.07f)).Box((Vector3)((a + b) * 0.5f) + V(0f, 0f, depth * 0.5f), V((b - a).magnitude + 0.03f, 0.035f, depth), V(0f, 0f, turn));
            }
        }

        private static void CoffinLid(PropDesign d, Color wood)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(wood, 0.05f));
            PlateAt(m, Scaled(CoffinShape, 1.05f, 1.03f), Vector3.zero, 0.05f);
            m.Paint(Light(wood, 0.06f));
            PlateAt(m, Scaled(CoffinShape, 0.8f, 0.88f), V(0f, 0f, 0.035f), 0.03f);
            m.Paint(d.Variant % 2 == 0 ? d.Colors.Brass : d.Colors.Iron, Metal);
            Emblem(d, V(0f, 0.32f, 0.056f), 0.5f, 0, 0.018f);
        }

        private static void Coffin(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Pick(d.Colors.DarkWood, d.Colors.Wood), 0.08f) * 1.1f;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Colors.DarkWood).Box(V(0f, 0.05f, s * 0.6f), V(0.7f, 0.1f, 0.1f));
            m.Push(V(0f, 0.1f, 0f), V(-90f, 0f, 0f));   // lying: the outline's +y becomes -z
            CoffinBox(d, wood, 0.4f, true);
            m.Pop();
            switch (d.Variant)
            {
                case 0:
                case 1:
                    m.Push(V(0f, 0.525f, 0f), V(-90f, 0f, 0f));
                    CoffinLid(d, wood);
                    m.Pop();
                    for (int s = -1; s <= 1; s += 2)
                        m.Paint(d.Colors.Brass, Metal).Path(new[] { V(s * 0.4f, 0.34f, -0.42f), V(s * 0.46f, 0.28f, -0.4f), V(s * 0.46f, 0.28f, -0.2f), V(s * 0.38f, 0.34f, -0.18f) }, 0.014f);
                    if (d.Variant == 1)
                        for (int i = 0; i < 5; i++)
                            Flower(d, V(-0.12f + i * 0.06f, 0.57f, 0.34f + (i % 2) * 0.08f), 0.05f, d.Pick(d.Colors.Flower, d.Colors.Linen), null, 0f, 0.05f);
                    break;
                case 2:   // open, with its owner; the lid lies askew
                    Skeleton(d, V(0f, 0.15f, -0.04f), 0f, 1.0f);
                    m.Push(V(0.17f, 0.55f, 0.06f), V(-90f, 7f, 0f), 0.98f);
                    CoffinLid(d, wood);
                    m.Pop();
                    break;
                default:   // empty, its lining torn
                    m.Paint(d.Colors.Cloth).Cloth(4, 3, (x, y) => V((x - 0.5f) * (0.62f - Mathf.Abs(y - 0.3f) * 0.3f), 0.17f + 0.05f * Mathf.Sin(x * 7f + y * 5f), Mathf.Lerp(-0.86f, 0.6f, y)));
                    m.Paint(d.Colors.Linen).Block(V(0f, 0.22f, -0.7f), V(0.34f, 0.1f, 0.22f), 0.04f);
                    break;
            }
            d.Block(0.84f, 0.55f, 1.98f);
        }

        private static void UprightCoffin(PropDesign d)
        {
            PropMesh m = d.Into;
            bool stone = d.Variant == 3;
            Color wood = stone ? d.Vary(d.Colors.Stone, 0.05f) : d.Vary(d.Colors.DarkWood, 0.08f) * 1.25f;
            m.Push(V(0f, 1.02f, -0.02f), V(-7f, 0f, 0f));   // leans back against the wall
            m.Push(V(0f, 0f, -0.2f));
            CoffinBox(d, wood, 0.36f, true);
            m.Pop();
            if (d.Variant != 0)
            {   // somebody stands in it
                if (d.Variant == 2)
                {   // wrapped in linen
                    m.Paint(d.Vary(d.Colors.Linen, 0.06f) * 0.88f);
                    Loft(m, V(0f, -0.92f, -0.06f), 8, 0.12f, 0.1f, 0f, 0.02f, 0.12f, 0.09f, 0.3f, 0f, 0.17f, 0.12f, 0.9f, 0f, 0.23f, 0.14f, 1.3f, 0f, 0.09f, 0.08f, 1.42f, 0f, 0.1f, 0.11f, 1.52f, 0.01f, 0.09f, 0.1f, 1.66f, 0.01f, 0.03f, 0.04f, 1.73f, 0f);
                    m.Paint(Dark(d.Colors.Linen, 0.6f));
                    for (int i = 0; i < 7; i++)
                        m.Box(V(0f, -0.78f + i * 0.2f, 0.045f + (i > 3 ? 0.02f : 0f)), V(0.26f + i * 0.025f, 0.016f, 0.03f), V(0f, 0f, i % 2 == 0 ? 12f : -10f));
                    m.Shine(d.LightOr(d.Colors.Poison), 2.4f).Box(V(-0.035f, 0.64f, 0.05f), V(0.03f, 0.014f, 0.02f)).Box(V(0.035f, 0.64f, 0.05f), V(0.03f, 0.014f, 0.02f));
                }
                else
                {
                    m.Push(V(0f, -0.02f, -0.15f), V(90f, 0f, 0f));   // upright: what is -z of somebody lying is up
                    Skeleton(d, Vector3.zero, 0f, 0.96f, d.Variant == 1);
                    m.Pop();
                }
            }
            if (d.Variant == 0)
            {
                m.Push(V(0f, 0f, 0.19f));
                CoffinLid(d, wood);
                m.Pop();
            }
            m.Pop();
            if (d.Variant != 0)
            {   // the lid leans beside it
                m.Push(V(0.3f, 0.98f, 0.24f), V(-10f, 24f, -4f), 0.96f);
                CoffinLid(d, wood);
                m.Pop();
            }
            Web(d, V(-0.4f, 1.9f, 0.02f), V(1f, 0.1f, 0f), V(0f, -1f, 0.2f), 0.36f, d.Colors.Linen);
            d.Block(V(0.04f, 1f, 0.06f), V(0.96f, 2f, 0.58f));
        }

        private static void Headstone(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.Stone, 0.1f), dark = Dark(stone, 0.62f);
            float lean = d.Dice.Between(-7f, 7f);
            m.Paint(Dark(stone, 0.85f)).Block(V(0f, 0.06f, 0f), V(0.8f, 0.12f, 0.38f), 0.02f);
            m.Push(V(0f, 0.1f, 0f), V(d.Dice.Between(-6f, 3f), 0f, lean));
            void Text(float y, int lines, float width)
            {
                m.Paint(dark);
                for (int i = 0; i < lines; i++)
                    m.Box(V(0f, y - i * 0.085f, 0.076f), V(width * d.Dice.Between(0.7f, 1f), 0.022f, 0.008f));
            }
            m.Paint(stone);
            switch (d.Variant)
            {
                case 0:   // round at the top
                    PlateAt(m, new[] { new Vector2(-0.3f, 0f), new Vector2(-0.3f, 0.72f), new Vector2(-0.24f, 0.88f), new Vector2(-0.12f, 0.97f), new Vector2(0.12f, 0.97f), new Vector2(0.24f, 0.88f), new Vector2(0.3f, 0.72f), new Vector2(0.3f, 0f) }, Vector3.zero, 0.15f);
                    m.Paint(dark); Emblem(d, V(0f, 0.78f, 0.076f), 0.2f, 0, 0.01f); Text(0.54f, 4, 0.4f);
                    break;
                case 1:   // pointed
                    PlateAt(m, Pointed(0.62f, 1.06f, 4), Vector3.zero, 0.15f);
                    m.Paint(dark); PlateAt(m, Pointed(0.42f, 0.36f, 3), V(0f, 0.6f, 0.076f), 0.01f); Text(0.48f, 4, 0.42f);
                    Skull(d, V(0f, 0.66f, 0.03f), default, 0.9f, Light(stone, 0.12f));
                    break;
                case 2:   // a cross
                    m.Box(V(0f, 0.56f, 0f), V(0.18f, 1.12f, 0.15f)).Box(V(0f, 0.78f, 0f), V(0.62f, 0.18f, 0.14f));
                    m.Paint(Light(stone, 0.08f)); Ring(m, V(0f, 0.78f, 0f), 0.2f, 0.06f, V(90f, 0f, 0f), 12);
                    break;
                case 3:   // broken
                    PlateAt(m, new[] { new Vector2(-0.32f, 0f), new Vector2(-0.32f, 0.62f), new Vector2(-0.1f, 0.5f), new Vector2(0.08f, 0.62f), new Vector2(0.32f, 0.36f), new Vector2(0.32f, 0f) }, Vector3.zero, 0.16f);
                    Text(0.4f, 3, 0.36f);
                    m.Pop();
                    m.Push(V(0.12f, 0.05f, 0.2f), V(-82f, 20f, 0f)).Paint(d.Vary(stone));
                    PlateAt(m, new[] { new Vector2(-0.26f, 0f), new Vector2(-0.18f, 0.2f), new Vector2(0.06f, 0.26f), new Vector2(0.24f, 0.08f), new Vector2(0.04f, -0.04f) }, Vector3.zero, 0.1f);
                    break;
                case 4:   // a small obelisk
                    m.Block(V(0f, 0.12f, 0f), V(0.44f, 0.24f, 0.36f), 0.03f).Post(V(0f, 0.24f, 0f), V(0.28f, 0.82f, 0.26f), default, new Vector2(0.72f, 0.72f)).Post(V(0f, 1.06f, 0f), V(0.2f, 0.13f, 0.19f), default, new Vector2(0.05f, 0.05f));
                    m.Paint(d.Colors.Brass, Metal).Box(V(0f, 0.12f, 0.182f), V(0.28f, 0.13f, 0.01f)); Text(0.62f, 3, 0.16f);
                    break;
                default:   // a slab with a square top
                    PlateAt(m, new[] { new Vector2(-0.34f, 0f), new Vector2(-0.34f, 0.84f), new Vector2(-0.26f, 0.84f), new Vector2(-0.2f, 0.95f), new Vector2(0.2f, 0.95f), new Vector2(0.26f, 0.84f), new Vector2(0.34f, 0.84f), new Vector2(0.34f, 0f) }, Vector3.zero, 0.15f);
                    m.Paint(dark); Emblem(d, V(0f, 0.72f, 0.076f), 0.26f, d.Dice.Between(1, 6), 0.01f); Text(0.48f, 4, 0.46f);
                    break;
            }
            m.Pop();
            if (d.Dice.Chance(0.6f))
                Tuft(d, V(0.24f, 0f, 0.2f), 7, 0.16f, 0.09f, d.Colors.Moss);
            m.Paint(d.Colors.Moss).Rock(V(-0.24f, 0.12f, 0.1f), V(0.24f, 0.07f, 0.18f), 3);
            d.Block(0.72f, 1f, 0.3f);
        }

        private static void GraveMound(PropDesign d)
        {
            PropMesh m = d.Into;
            Color soil = d.Vary(d.Colors.Soil, 0.08f) * 1.15f;
            m.Paint(soil).Rock(V(0f, 0.04f, 0.1f), V(1.2f, 0.5f, 1.85f), 6, default, 0.16f);
            for (int i = 0; i < 9; i++)
                m.Paint(d.Vary(soil, 0.2f)).Rock(Round(i * 40f, 0.62f + (i % 2) * 0.1f, 0.03f) + V(0f, 0f, 0.1f + (i % 3 - 1) * 0.3f), Vector3.one * d.Dice.Between(0.1f, 0.2f), i);
            if (d.Variant == 2)
            {   // stones laid on it, and flowers
                for (int i = 0; i < 12; i++)
                    m.Paint(d.Vary(d.Colors.Stone, 0.14f)).Rock(V(Mathf.Sin(i * 30f * Mathf.Deg2Rad) * 0.56f, 0.07f, 0.1f + Mathf.Cos(i * 30f * Mathf.Deg2Rad) * 0.88f), V(0.24f, 0.18f, 0.24f), i + 20);
                for (int i = 0; i < 6; i++)
                    Flower(d, V(d.Dice.Between(-0.2f, 0.2f), 0.24f, 0.1f + d.Dice.Between(-0.4f, 0.4f)), 0.16f, d.Pick(d.Colors.Flower, d.Colors.Linen, d.Colors.OtherFlower));
            }
            // At the head a cross of two boards, or a plank with a name.
            m.Push(V(0f, 0f, -1.12f), V(d.Dice.Between(-8f, 2f), 0f, d.Dice.Between(-7f, 7f)));
            Color wood = d.Vary(d.Colors.Wood);
            if (d.Variant == 1)
            {
                m.Paint(wood).Post(Vector3.zero, V(0.09f, 0.9f, 0.05f)).Paint(d.Vary(wood)).Box(V(0f, 0.72f, 0.04f), V(0.62f, 0.3f, 0.03f));
                m.Paint(d.Colors.Ink).Box(V(0f, 0.77f, 0.058f), V(0.4f, 0.03f, 0.004f)).Box(V(-0.04f, 0.68f, 0.058f), V(0.3f, 0.03f, 0.004f));
            }
            else
            {
                m.Paint(wood).Post(Vector3.zero, V(0.1f, 1.14f, 0.05f)).Paint(d.Vary(wood)).Box(V(0f, 0.8f, 0.04f), V(0.6f, 0.1f, 0.04f), V(0f, 0f, 3f));
                m.Paint(d.Colors.Rope).Box(V(0f, 0.8f, 0.03f), V(0.13f, 0.13f, 0.08f), V(0f, 0f, 45f));
            }
            m.Pop();
            if (d.Variant != 2)
            {   // the spade is still there
                m.Push(V(0.36f, 0.22f, 0.56f), V(-16f, 0f, -20f));
                m.Paint(d.Colors.PaleWood).Rod(V(0f, 0.18f, 0f), V(0f, 1.0f, 0f), 0.017f).Box(V(0f, 1.01f, 0f), V(0.14f, 0.03f, 0.03f));
                m.Paint(d.Colors.Iron, Metal);
                PlateAt(m, new[] { new Vector2(-0.1f, 0.26f), new Vector2(0.1f, 0.26f), new Vector2(0.1f, 0.06f), new Vector2(0f, -0.04f), new Vector2(-0.1f, 0.06f) }, Vector3.zero, 0.014f);
                m.Pop();
            }
            d.Block(V(0f, 0.12f, 0.1f), V(1.1f, 0.24f, 1.7f));
            d.Block(V(0f, 0.55f, -1.12f), V(0.5f, 1.1f, 0.14f));
        }

        private static void GraveLantern(PropDesign d)
        {
            PropMesh m = d.Into;
            if (d.Variant == 2)
            {   // three candles that ran into each other
                m.Paint(d.Colors.Wax, Glossy);
                Blot(d, V(0f, 0.008f, 0f), 0.15f, 9);
                Candle(d, V(-0.05f, 0f, 0f), 0.22f, 0.034f);
                Candle(d, V(0.05f, 0f, 0.03f), 0.13f, 0.032f);
                Candle(d, V(0.01f, 0f, -0.06f), 0.17f, 0.03f);
            }
            else
            {
                Color metal = d.Variant == 0 ? d.Colors.Iron : d.Colors.Brass;
                d.Thing("lantern", () =>
                {
                    m.Paint(metal, Metal).Block(V(0f, 0.02f, 0f), V(0.24f, 0.04f, 0.24f), 0.01f).Turn(V(0f, 0.32f, 0f), 4, 0.18f, 0f, 0.06f, 0.09f, 0.03f, 0.1f, 0.03f, 0.13f);
                    for (int i = 0; i < 4; i++)
                        m.Post(V((i % 2 - 0.5f) * 0.2f, 0.03f, (i / 2 - 0.5f) * 0.2f), V(0.018f, 0.3f, 0.018f));
                    Ring(m, V(0f, 0.47f, 0f), 0.03f, 0.01f, V(90f, 0f, 0f), 8);
                    m.Shine(d.Variant == 0 ? new Color(0.9f, 0.15f, 0.08f) : d.Light, 1.3f).Turn(V(0f, 0.04f, 0f), 6, 0.05f, 0f, 0.055f, 0.13f);
                    SmallFlame(d, V(0f, 0.17f, 0f), 0.09f);
                });
            }
            d.Burns(V(0f, 0.5f, 0f), 0.4f, 4f);
        }

        private static void Wreath(PropDesign d)
        {
            PropMesh m = d.Into.Push(V(0f, 0.34f, 0f), V(-20f, 0f, 0f));
            for (int i = 0; i < 26; i++)
            {
                float a = i * 360f / 26f;
                Vector3 p = Quaternion.Euler(0f, 0f, a) * V(0f, 0.25f, 0f);
                m.Paint(d.Vary(i % 2 == 0 ? d.Colors.DarkLeaf : d.Colors.Leaf, 0.16f)).Leaf(p, p + Quaternion.Euler(0f, 0f, a + d.Dice.Between(40f, 130f)) * V(0f, 0.13f, 0f) + V(0f, 0f, 0.05f), 0.055f, 0f, 2);
            }
            m.Paint(d.Colors.Bark);
            for (int i = 0; i < 12; i++)
                m.Rod(Quaternion.Euler(0f, 0f, i * 30f) * V(0f, 0.25f, 0f), Quaternion.Euler(0f, 0f, i * 30f + 30f) * V(0f, 0.25f, 0f), 0.022f, null, 4);
            Color flowers = d.Variant == 0 ? d.Colors.Linen : d.Variant == 1 ? d.Colors.Flower : d.Colors.OtherFlower;
            for (int i = 0; i < 9; i++)
            {
                Vector3 p = Quaternion.Euler(0f, 0f, i * 40f + 12f) * V(0f, 0.25f, 0f) + V(0f, 0f, 0.05f);
                m.Paint(d.Vary(flowers, 0.1f));
                PlateAt(m, Regular(6, 0.04f, i * 13f), p, 0.012f, V(d.Dice.Between(-20f, 20f), d.Dice.Between(-20f, 20f), 0f));
                m.Paint(d.Colors.OtherFlower).Ball(p + V(0f, 0f, 0.01f), Vector3.one * 0.013f, 5, 2);
            }
            m.Paint(d.Colors.Cloth).Box(V(-0.05f, -0.3f, 0.05f), V(0.06f, 0.2f, 0.006f), V(0f, 0f, -14f)).Box(V(0.05f, -0.3f, 0.05f), V(0.06f, 0.2f, 0.006f), V(0f, 0f, 14f)).Box(V(0f, -0.21f, 0.055f), V(0.14f, 0.05f, 0.02f));
            m.Pop();
            m.Paint(d.Colors.DarkWood).Rod(V(0f, 0.6f, -0.08f), V(0f, 0.01f, -0.18f), 0.012f, null, 4);
        }

        private static void Bones(PropDesign d)
        {
            PropMesh m = d.Into;
            switch (d.Variant)
            {
                case 0:
                case 1:   // somebody lay down here
                    Skeleton(d, V(0f, 0.004f, 0.02f), d.Variant == 0 ? 38f : -36f, 0.62f + 0.0f, d.Variant == 0);
                    break;
                case 2:   // a beast: spine, ribs, a long skull
                    m.Push(V(-0.05f, 0f, 0f), V(0f, 24f, 0f));
                    for (int i = 0; i < 9; i++)
                        m.Paint(d.Vary(d.Colors.OldBone, 0.1f)).Block(V(-0.42f + i * 0.09f, 0.05f, Mathf.Sin(i * 0.6f) * 0.05f), V(0.075f, 0.07f, 0.06f), 0.02f);
                    for (int i = 0; i < 5; i++)
                        for (int s = -1; s <= 1; s += 2)
                            m.Paint(d.Vary(d.Colors.OldBone, 0.1f)).Path(new[] { V(-0.24f + i * 0.09f, 0.06f, s * 0.02f), V(-0.24f + i * 0.09f, 0.2f, s * 0.16f), V(-0.22f + i * 0.09f, 0.1f, s * 0.26f), V(-0.2f + i * 0.09f, 0.01f, s * 0.24f) }, 0.014f, 0.006f, 4);
                    m.Paint(d.Colors.OldBone).Block(V(0.5f, 0.08f, 0.02f), V(0.2f, 0.12f, 0.13f), 0.03f).Box(V(0.64f, 0.05f, 0.02f), V(0.16f, 0.06f, 0.08f));
                    m.Paint(d.Colors.Soot).Box(V(0.52f, 0.1f, 0.088f), V(0.05f, 0.035f, 0.01f)).Box(V(0.52f, 0.1f, -0.048f), V(0.05f, 0.035f, 0.01f));
                    m.Pop();
                    for (int i = 0; i < 4; i++)
                        LongBone(d, Round(i * 90f + 30f, 0.3f, 0.02f), Round(i * 90f + 60f, 0.5f, 0.02f), 0.014f, d.Colors.OldBone);
                    break;
                default:   // scattered
                    for (int i = 0; i < 11; i++)
                    {
                        Vector3 p = Round(d.Dice.Between(0f, 360f), 0.42f * Mathf.Sqrt(d.Dice.Value()), 0.02f), to = p + Round(d.Dice.Between(0f, 360f), d.Dice.Between(0.1f, 0.26f), d.Dice.Between(0f, 0.04f));
                        LongBone(d, p, to, d.Dice.Between(0.01f, 0.018f));
                    }
                    for (int i = 0; i < d.Variant - 2; i++)
                        Skull(d, Round(i * 130f + 20f, 0.24f, 0f), V(d.Dice.Between(-30f, 10f), d.Dice.Between(0f, 360f), d.Dice.Between(-40f, 40f)), 1f, null, d.Dice.Chance(0.5f));
                    if (d.Variant > 3)
                        Ribs(d, V(-0.12f, d.Variant == 5 ? 0.18f : 0f, 0.1f), V(0f, d.Dice.Between(0f, 360f), d.Variant == 5 ? 172f : 8f), 1f);
                    if (d.Variant == 5)
                        Sword(d, V(-0.08f, 0.03f, -0.24f), V(90f, 120f, 0f), 0.6f, d.Colors.Rust, d.Colors.Iron);
                    break;
            }
        }

        private static void SkullPile(PropDesign d)
        {
            int[] rows = d.Variant == 1 ? new[] { 8, 5, 2 } : new[] { 9, 6, 3, 1 };
            for (int r = 0; r < rows.Length; r++)
                for (int i = 0; i < rows[r]; i++)
                {
                    float radius = rows[r] == 1 ? 0f : 0.42f - r * 0.125f, a = i * 360f / rows[r] + r * 17f + d.Dice.Between(-6f, 6f);
                    Skull(d, Round(a, radius, r * 0.135f), V(d.Dice.Between(-14f, 6f), a + d.Dice.Between(-26f, 26f), d.Dice.Between(-10f, 10f)), d.Dice.Between(1f, 1.12f), d.Vary(d.Dice.Chance(0.3f) ? d.Colors.OldBone : d.Colors.Bone, 0.1f), r == 0 && d.Dice.Chance(0.5f));
                }
            if (d.Variant != 1)
                d.Into.Paint(d.Colors.OldBone).Rock(V(0f, 0.16f, 0f), V(0.6f, 0.46f, 0.6f), 3);
            if (d.Variant == 1)
            {   // candles between them
                Candle(d, V(0f, 0.36f, 0f), 0.16f, 0.036f);
                Candle(d, V(0.18f, 0.26f, 0.12f), 0.1f, 0.03f);
                Candle(d, V(-0.2f, 0.26f, 0.06f), 0.13f, 0.03f);
                d.Into.Paint(d.Colors.OldBone).Rock(V(0f, 0.14f, 0f), V(0.6f, 0.44f, 0.6f), 3);
                d.Burns(V(0f, 0.75f, 0.1f), 0.5f, 4.5f);
            }
            else if (d.Variant == 2)
                for (int i = 0; i < 7; i++)
                    LongBone(d, Round(i * 51f, 0.3f, 0.02f), Round(i * 51f + 30f, 0.48f, 0.03f), 0.016f);
        }

        private static void ChainedSkeleton(PropDesign d)
        {
            PropMesh m = d.Into;
            for (int s = -1; s <= 1; s += 2)
            {   // the rings in the wall
                Vector3 at = V(s * 0.42f, d.Variant == 2 ? 1.5f : 2.0f, 0.02f);
                m.Paint(d.Colors.Iron, Metal).Box(at + V(0f, 0.02f, -0.03f), V(0.1f, 0.12f, 0.04f));
                Ring(m, at + V(0f, 0f, 0.02f), 0.04f, 0.016f, V(90f, 0f, 0f), 8);
            }
            if (d.Variant == 2)
            {   // it sat down at last, one arm still held up
                SittingSkeleton(d, V(0f, 0f, 0.07f), 0f, 0.92f);
                HangingChain(m.Paint(d.Colors.Iron, Metal), V(-0.42f, 1.5f, 0.02f), V(-0.27f, 0.05f, 0.24f), 0.02f, 0.045f, 3);
                HangingChain(m.Paint(d.Colors.Iron, Metal), V(0.42f, 1.5f, 0.02f), V(0.19f, 0.3f, 0.3f), 0.02f, 0.045f, 3);
                return;
            }
            float y = d.Variant == 0 ? 0.42f : 0.36f;
            Color bone = d.Vary(d.Colors.Bone, 0.08f);
            m.Push(V(0f, y, 0.07f));
            Ribs(d, V(0f, 0.92f, 0f), V(-90f, 0f, 180f));
            Skull(d, V(d.Variant == 0 ? 0.05f : -0.04f, 1.2f, 0.03f), V(28f, d.Variant == 0 ? 20f : -16f, d.Variant == 0 ? -14f : 10f), 1.05f);
            m.Paint(bone).Box(V(0f, 0.58f, 0.03f), V(0.23f, 0.1f, 0.1f), default, new Vector2(0.8f, 0.8f)).Rod(V(0f, 0.6f, 0.02f), V(0f, 0.78f, 0.02f), 0.02f, null, 5);
            for (int s = -1; s <= 1; s += 2)
            {
                LongBone(d, V(s * 0.17f, 1.14f, 0.02f), V(s * 0.33f, 1.3f, 0.04f), 0.013f, bone);
                LongBone(d, V(s * 0.33f, 1.3f, 0.04f), V(s * 0.41f, 1.52f, 0.02f), 0.011f, bone);
                m.Paint(bone).Box(V(s * 0.42f, 1.57f, 0.02f), V(0.05f, 0.08f, 0.02f));
                if (d.Variant == 0 || s > 0)
                {
                    LongBone(d, V(s * 0.09f, 0.55f, 0.03f), V(s * 0.1f, 0.2f, 0.07f), 0.017f, bone);
                    LongBone(d, V(s * 0.1f, 0.18f, 0.07f), V(s * 0.09f, -0.18f, 0.03f), 0.013f, bone);
                    m.Paint(bone).Box(V(s * 0.09f, -0.22f, 0.06f), V(0.05f, 0.04f, 0.13f));
                }
                m.Paint(d.Colors.Iron, Metal);
                Ring(m, V(s * 0.41f, 1.5f, 0.02f), 0.035f, 0.014f, default, 8);
                Chain(m, V(s * 0.41f, 1.53f, 0.02f), V(s * 0.42f, 2.0f - y, -0.05f), 0.045f);
            }
            m.Paint(d.Colors.Linen * 0.7f).Cloth(4, 2, (x, t) => V((x - 0.5f) * 0.28f, 0.64f - t * (0.22f + 0.1f * Mathf.Sin(x * 9f)), 0.09f + 0.012f * Mathf.Sin(x * 11f)));
            m.Pop();
            if (d.Variant == 1)
            {   // a leg fell off long ago
                LongBone(d, V(-0.2f, 0.02f, 0.2f), V(0.1f, 0.02f, 0.34f), 0.017f, bone);
                LongBone(d, V(-0.05f, 0.02f, 0.16f), V(-0.3f, 0.02f, 0.38f), 0.013f, bone);
            }
        }

        private static void LostAdventurer(PropDesign d)
        {
            PropMesh m = d.Into;
            SittingSkeleton(d, V(0f, 0f, 0f), 0f, 1f);
            Color cloth = d.Pick(d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.Leather);
            // What is left of the clothes.
            m.Paint(Dark(cloth, 0.8f)).Cloth(4, 3, (x, t) => V((x - 0.5f) * (0.36f - t * 0.05f), 0.58f - t * 0.34f, 0.07f + 0.05f * t + 0.014f * Mathf.Sin(x * 10f)));
            switch (d.Variant)
            {
                case 0:   // a swordsman
                    Helmet(d, V(0.02f, 0.68f, 0.0f), V(24f, 14f, 8f), 0.95f, 1);
                    Sword(d, V(0.42f, 0.03f, 0.52f), V(90f, -28f, 0f), 0.72f, Mix(d.Colors.Steel, d.Colors.Rust, 0.5f));
                    Shield(d, V(-0.44f, 0.3f, 0.02f), V(-14f, -24f, 6f), 0.62f, 1);
                    break;
                case 1:   // an archer: three arrows are his own, one is not
                    m.Paint(d.Colors.PaleWood).Path(new[] { V(-0.42f, 0.02f, 0.1f), V(-0.52f, 0.2f, 0.24f), V(-0.52f, 0.36f, 0.4f), V(-0.42f, 0.5f, 0.56f) }, 0.012f, null, 4);
                    m.Paint(d.Colors.Linen).Rod(V(-0.42f, 0.02f, 0.1f), V(-0.42f, 0.5f, 0.56f), 0.003f, null, 3);
                    Arrows(d, V(0.44f, 0f, 0.0f), 4, 0.05f, 0.6f);
                    m.Paint(d.Colors.Leather).Turn(V(0.44f, 0f, 0f), 7, 0.07f, 0f, 0.085f, 0.42f);
                    m.Paint(d.Colors.PaleWood).Rod(V(0f, 0.5f, 0.04f), V(0.12f, 0.62f, 0.56f), 0.007f, null, 4);
                    m.Paint(d.Colors.Cloth).Post(V(0.1f, 0.6f, 0.46f), V(0.045f, 0.1f, 0.003f), V(80f, 12f, 0f));
                    break;
                case 2:   // with a map that did not help
                    m.Paint(d.Colors.Leather).Block(V(-0.42f, 0.17f, 0.06f), V(0.32f, 0.34f, 0.2f), 0.05f).Paint(Dark(d.Colors.Leather)).Box(V(-0.42f, 0.27f, 0.165f), V(0.33f, 0.14f, 0.02f));
                    Sheet(d, V(0.3f, 0.002f, 0.52f), 30f, 0.34f, 0.26f);
                    Candle(d, V(0.44f, 0f, 0.16f), 0.05f, 0.03f, false);
                    RopeCoil(d, V(-0.42f, 0f, 0.44f), 0.12f, 3);
                    break;
                default:   // with a sack of gold
                    Sack(d, V(-0.4f, 0f, 0.16f), 0.34f, 0.34f, d.Colors.Linen * 0.8f, 0f, true);
                    Coins(d, V(-0.4f, 0f, 0.42f), 0.16f, 12);
                    d.Thing("gold_coins", () => m.Paint(d.Colors.Gold, Metal).Block(V(-0.4f, 0.25f, 0.16f), V(0.2f, 0.06f, 0.2f), 0.03f), 24);
                    Mace(d, V(0.42f, 0.03f, 0.2f), V(84f, 10f, 0f), 0.5f);
                    break;
            }
        }

        /// <summary>In a corner under the ceiling, or between a beam and a wall; the corner is at its back (0, 0.4, -0.4).</summary>
        private static void Cobweb(PropDesign d)
        {
            Color thread = Mix(d.Colors.Linen, Color.white, 0.4f);
            Vector3 corner = V(-0.52f, 0.42f, -0.42f);
            float size = d.Variant == 3 ? 0.8f : 1.02f;
            Web(d, corner, V(1f, 0f, 0.1f).normalized, V(0.06f, -1f, 0.04f).normalized, size, thread);
            if (d.Variant != 1)
                Web(d, corner, V(0f, 0.02f, 1f).normalized, V(0.02f, -1f, 0.1f).normalized, size * 0.72f, thread);
            Web(d, corner, V(1f, 0f, 0.1f).normalized, V(0.02f, 0f, 1f).normalized, size * 0.8f, thread);
            PropMesh m = d.Into;
            if (d.Variant == 1 || d.Variant == 2)
            {   // its owner hangs from a thread
                Vector3 p = V(0.02f, -0.3f, 0.05f);
                m.Paint(thread).Rod(V(0f, 0.36f, 0.05f), p, 0.002f, null, 3);
                m.Paint(d.Colors.Soot, Glossy).Ball(p, V(0.05f, 0.06f, 0.05f), 7, 4).Ball(p + V(0f, -0.07f, 0.01f), Vector3.one * 0.03f, 6, 3);
                for (int i = 0; i < 8; i++)
                {
                    float a = (i < 4 ? 40f : 220f) + (i % 4) * 33f;
                    m.Path(new[] { p + V(0f, -0.04f, 0f), p + Round(a, 0.09f, 0.02f), p + Round(a, 0.13f, -0.09f) }, 0.006f, 0.003f, 3);
                }
            }
            else if (d.Variant == 3)
            {   // something is wrapped up in it
                m.Paint(Mix(thread, d.Colors.OldBone, 0.3f)).Turn(V(-0.16f, -0.12f, -0.2f), 7, 0f, 0f, 0.06f, 0.06f, 0.075f, 0.16f, 0.05f, 0.27f, 0f, 0.32f);
                m.Paint(thread).Rod(V(-0.16f, 0.2f, -0.2f), V(-0.2f, 0.4f, -0.2f), 0.003f, null, 3);
            }
        }
    }
}
