using UnityEngine;

namespace ProceduralDungeon
{
    // Shelves, tables, seats, beds, chests: what stands in the rooms of every dungeon.
    public static partial class PropModels
    {
        private static void Furniture()
        {
            const string g = "Furniture";
            Add(DungeonPrimitive.Bookshelf, "Bookshelf", g, 4, Stands(1.46f, 0.48f, 2.42f), Bookshelf, books: true);
            Add(DungeonPrimitive.FloatingBook, "Lectern with a Floating Book", g, 3, Stands(0.7f, 0.7f, 1.6f), Lectern, books: true);
            Add(DungeonPrimitive.StorageShelf, "Storage Shelf", g, 4, Stands(1.5f, 0.52f, 1.95f), StorageShelf);
            Add(DungeonPrimitive.Table, "Table", g, 4, Stands(1.6f, 0.9f, 0.8f), Table, top: 0.795f);
            Add(DungeonPrimitive.LongTable, "Long Table, Laid", g, 4, Stands(3.2f, 1f, 1.31f), LongTable);
            Add(DungeonPrimitive.Bench, "Bench", g, 3, Stands(2.4f, 0.4f, 0.5f), Bench, matching: true);
            Add(DungeonPrimitive.Chair, "Chair", g, 4, Stands(0.5f, 0.52f, 1.08f), Chair, matching: true);
            Add(DungeonPrimitive.Bed, "Bed", g, 4, new PropBox(-0.5f, 0.5f, 0f, 1.05f, -1.08f, 1.04f, PropBody.Solid), Bed, matching: true);
            Add(DungeonPrimitive.Workbench, "Workbench", g, 3, new PropBox(-0.95f, 0.95f, 0f, 1.17f, -0.4f, 0.5f, PropBody.Solid), Workbench);
            Add(DungeonPrimitive.AlchemyTable, "Alchemy Table", g, 3, Stands(1.44f, 0.74f, 1.3f), AlchemyTable, books: true);
            Add(DungeonPrimitive.MapTable, "Map Table", g, 2, Stands(2.2f, 1.6f, 1.2f), MapTable);
            Add(DungeonPrimitive.WineRack, "Wine Rack", g, 3, Stands(1.6f, 0.6f, 2f), WineRack);
            Add(DungeonPrimitive.WineBarrel, "Wine Barrel", g, 2, new PropBox(-0.5f, 0.5f, 0f, 1.18f, -0.64f, 0.76f, PropBody.Solid), WineBarrel);
            Add(DungeonPrimitive.Stove, "Stove", g, 2, new PropBox(-0.85f, 0.85f, 0f, 3.15f, -0.64f, 0.46f, PropBody.Solid), Stove);
            Add(DungeonPrimitive.Pots, "Pots of Stew", g, 3, new PropBox(-0.68f, 0.68f, 0f, 0.75f, -0.32f, 0.5f, PropBody.Solid), Pots);
            Add(DungeonPrimitive.Hearth, "Hearth", g, 3, Stands(2.3f, 0.74f, 2.7f), Hearth);
            Add(DungeonPrimitive.Throne, "Throne", g, 2, new PropBox(-1.1f, 1.1f, 0f, 3.5f, -1f, 0.92f, PropBody.Solid), Throne);
            Add(DungeonPrimitive.Rug, "Rug", g, 6, Covers(3f, 2f), Rug);
            Add(DungeonPrimitive.Carpet, "Carpet Runner", g, 1, Covers(1.5f, 2f), Carpet);
            Add(DungeonPrimitive.Chandelier, "Chandelier", g, 3, Hangs(1.5f, 1.5f, 2.6f, 5f), Chandelier, true, true);
            Add(DungeonPrimitive.Banner, "Banner", g, 8, OnWall(1.2f, 0.95f, 3.2f, 0.1f, 0.06f), Banner, matching: true);
            Add(DungeonPrimitive.Painting, "Painting", g, 8, OnWall(1.76f, 1.18f, 2.62f, 0.08f, 0.06f), Painting);
            Add(DungeonPrimitive.Chest, "Chest", "Storage", 2, new PropBox(-0.5f, 0.5f, 0f, 0.74f, -0.32f, 0.36f, PropBody.Solid), Chest);
            Add(DungeonPrimitive.Barrel, "Barrel", "Storage", 4, Stands(0.66f, 0.66f, 1f), BarrelProp);
            Add(DungeonPrimitive.Crate, "Crate", "Storage", 4, Stands(0.86f, 0.86f, 0.95f), CrateProp);
            Add(DungeonPrimitive.Sacks, "Sacks", "Storage", 4, Stands(0.94f, 0.8f, 0.84f), Sacks);
            Add(DungeonPrimitive.Urn, "Urn", "Storage", 5, Stands(0.56f, 0.56f, 0.95f), Urn);
            Add(DungeonPrimitive.Torch, "Wall Torch", "Light", 3, OnWall(0.24f, -0.3f, 0.62f, 0.11f, 0.24f), Torch, matching: true);
            Add(DungeonPrimitive.Brazier, "Brazier", "Light", 3, Stands(0.8f, 0.8f, 1.5f), Brazier, matching: true);
            Add(DungeonPrimitive.Candles, "Candles", "Light", 5, Lies(0.5f, 0.45f, 0.45f), Candles);
        }

        // ------------------------------------------------------------------ books

        private static void Bookshelf(PropDesign d)
        {
            Color wood = d.Vary(d.Colors.DarkWood, 0.1f), light = d.Vary(d.Colors.Wood, 0.08f);
            PropMesh m = d.Into;
            bool cabinet = d.Variant == 2;
            const float w = 1.4f, dep = 0.42f, h = 2.12f, side = 0.055f;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(wood).Box(V(s * (w - side) * 0.5f, h * 0.5f, 0f), V(side, h, dep));
                // A raised edge on the front of the sides, a foot below.
                m.Paint(light).Box(V(s * (w - side) * 0.5f, h * 0.5f + 0.04f, dep * 0.5f + 0.008f), V(side * 0.6f, h - 0.16f, 0.016f));
                m.Paint(Dark(wood, 0.85f)).Box(V(s * (w - side) * 0.5f, 0.045f, 0.012f), V(side + 0.03f, 0.09f, dep + 0.03f));
            }
            Boards(d, V(0f, h * 0.5f, -dep * 0.5f + 0.012f), V(w - side * 2f, h, 0.022f), 6, Dark(wood, 0.8f), Side.X, 0.004f);
            int first = 0;
            const int boards = 5;
            const float step = 0.4f, low = 0.11f;
            if (cabinet)
            {   // two doors below, books above
                first = 2;
                float top = low + step * 2f;
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Vary(wood)).Box(V(s * 0.322f, top * 0.5f + 0.03f, dep * 0.5f - 0.02f), V(0.63f, top - 0.1f, 0.03f));
                    m.Paint(light).Block(V(s * 0.322f, top * 0.5f + 0.03f, dep * 0.5f), V(0.42f, top - 0.3f, 0.02f), 0.01f);
                    m.Paint(d.Colors.Brass, Metal).Ball(V(s * 0.05f, top * 0.5f + 0.1f, dep * 0.5f + 0.02f), Vector3.one * 0.02f, 6, 3);
                }
            }
            for (int i = first; i < boards; i++)
            {
                float y = low + i * step;
                m.Paint(d.Vary(light, 0.07f)).Box(V(0f, y - 0.018f, 0f), V(w - side * 2f, 0.036f, dep - 0.02f));
                d.Board(V(0f, y, -0.005f), w - side * 2f - 0.02f, dep - 0.09f, i == boards - 1 ? h - y - 0.05f : step - 0.045f);
            }
            m.Paint(wood).Box(V(0f, h - 0.02f, 0f), V(w - side * 2f, 0.04f, dep));
            m.Paint(wood).Box(V(0f, 0.05f, dep * 0.5f - 0.03f), V(w - side * 2f, 0.09f, 0.02f));
            switch (d.Variant)
            {
                case 1:   // a pointed gable with a carved rose
                    m.Paint(light);
                    PlateAt(m, new[] { new Vector2(-w * 0.5f, 0f), new Vector2(-w * 0.5f, 0.05f), new Vector2(0f, 0.28f), new Vector2(w * 0.5f, 0.05f), new Vector2(w * 0.5f, 0f) }, V(0f, h, 0.02f), dep * 0.7f);
                    m.Paint(wood);
                    for (int s = -1; s <= 1; s += 2)
                        m.Box(V(s * w * 0.255f, h + 0.18f, 0.02f), V(w * 0.56f, 0.04f, dep * 0.86f), V(0f, 0f, -s * 18.2f));
                    m.Paint(d.Colors.Brass, Metal);
                    Star(m, V(0f, h + 0.1f, dep * 0.36f + 0.022f), 0.075f, 0.014f, 8);
                    break;
                case 3:   // braces across the back and a plank on top
                    m.Paint(light).Box(V(0f, h + 0.02f, 0f), V(w + 0.05f, 0.04f, dep + 0.04f));
                    for (int s = -1; s <= 1; s += 2)
                        m.Paint(d.Colors.Iron, Metal).Box(V(s * (w * 0.5f - 0.005f), h * 0.5f, dep * 0.5f - 0.05f), V(0.014f, h * 0.96f, 0.05f));
                    break;
                default:   // a crown
                    m.Paint(wood).Box(V(0f, h + 0.02f, 0.005f), V(w + 0.03f, 0.04f, dep + 0.03f));
                    m.Paint(light).Box(V(0f, h + 0.06f, 0.01f), V(w + 0.06f, 0.045f, dep + 0.05f));
                    for (int i = 0; i < 9; i++)
                        m.Paint(wood).Box(V(-w * 0.44f + i * w * 0.11f, h - 0.005f, dep * 0.5f + 0.018f), V(0.05f, 0.03f, 0.016f));
                    break;
            }
            d.Block(w, h + 0.06f, dep + 0.03f);
        }

        /// <summary>A lectern with an open book, floating over it in a light of its own.</summary>
        private static void Lectern(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = d.LightOr(d.Colors.Trim);
            Color stone = d.Colors.Stone, wood = d.Vary(d.Colors.Wood);
            if (d.Variant == 1)
            {   // turned wood on three feet
                for (int i = 0; i < 3; i++)
                    m.Paint(Dark(wood)).Path(new[] { V(0f, 0.16f, 0f), Round(i * 120f, 0.18f, 0.1f), Round(i * 120f, 0.31f, 0.02f) }, 0.035f, 0.03f, 5);
                m.Paint(wood).Turn(V(0f, 0.08f, 0f), 8, 0.05f, 0f, 0.075f, 0.08f, 0.04f, 0.16f, 0.035f, 0.4f, 0.06f, 0.5f, 0.035f, 0.6f, 0.05f, 0.8f, 0.09f, 0.86f);
            }
            else
            {
                m.Paint(Dark(stone)).Turn(Vector3.zero, 8, 0.33f, 0f, 0.33f, 0.07f, 0.25f, 0.12f);
                m.Paint(stone).Turn(V(0f, 0.12f, 0f), 8, 0.15f, 0f, 0.1f, 0.1f, 0.09f, 0.6f, 0.13f, 0.72f, 0.18f, 0.8f);
                if (d.Variant == 2)   // two wings spread under the desk
                    for (int s = -1; s <= 1; s += 2)
                        for (int i = 0; i < 4; i++)
                            m.Paint(d.Vary(d.Colors.Brass, 0.1f), Metal).Box(V(s * (0.09f + i * 0.055f), 0.8f - i * 0.03f, 0.12f), V(0.05f, 0.3f - i * 0.03f, 0.025f), V(12f, 0f, s * (-18f - i * 9f)));
            }
            // The desk leans towards the reader, who stands in front (+z).
            m.Push(V(0f, 0.98f, 0f), V(24f, 0f, 0f));
            m.Paint(d.Variant == 1 ? wood : Light(stone, 0.12f)).Box(Vector3.zero, V(0.6f, 0.045f, 0.44f));
            m.Paint(d.Variant == 1 ? Dark(wood) : stone).Box(V(0f, 0.035f, 0.21f), V(0.6f, 0.035f, 0.03f));
            m.Pop();
            d.Board(V(0f, 1.2f, 0.02f), 0.56f, 0.4f, 0.4f, 0f, 24f);
            d.Shows = BookShelfShows.OneOpenBook;
            // Sparks that rise round the book.
            for (int i = 0; i < 7; i++)
            {
                m.Shine(glow, 3.4f).Push(Round(i * 51f, d.Dice.Between(0.2f, 0.33f), d.Dice.Between(1.08f, 1.55f)), V(45f, i * 40f, 35f));
                m.Box(Vector3.zero, Vector3.one * d.Dice.Between(0.012f, 0.024f)).Pop();
            }
            d.Shines(V(0f, 1.5f, 0.12f), glow, 0.55f, 0f);
            d.Block(0.6f, 1.12f, 0.6f);
        }

        // ------------------------------------------------------------------ shelves and tables

        private static void StorageShelf(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Colors.Wood, dark = d.Colors.DarkWood;
            const float w = 1.5f, dep = 0.48f, h = 1.9f;
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(dark)).Post(V((i % 2 - 0.5f) * (w - 0.07f), 0f, (i / 2 - 0.5f) * (dep - 0.07f)), V(0.07f, h, 0.07f));
            for (int s = -1; s <= 1; s += 2)
                Strip(m.Paint(Dark(dark, 0.85f)), V(-0.68f, s > 0 ? 0.2f : 1.7f, -dep * 0.5f), V(0.68f, s > 0 ? 1.7f : 0.2f, -dep * 0.5f), 0.05f, 0.02f);
            const float step = 0.55f;
            for (int i = 0; i < 4; i++)
            {
                float y = 0.14f + i * step;
                Boards(d, V(0f, y - 0.02f, 0f), V(w - 0.06f, 0.04f, dep), 3, wood, Side.Z, 0.01f);
                if (i == 3)
                    y = 1.79f;
                float x = -0.6f, room = i == 3 ? 0.16f : step - 0.08f;
                while (x < 0.5f)
                {
                    float left = 0.68f - x;
                    int what = (d.Dice.Between(0, 5) + d.Variant) % 6;
                    float z = d.Dice.Between(-0.05f, 0.05f);
                    if (i == 3)
                        what = d.Dice.Chance(0.5f) ? 5 : 6;
                    switch (what)
                    {
                        case 0:
                            Jar(d, V(x + 0.09f, y, z), Mathf.Min(room, d.Dice.Between(0.22f, 0.32f)), d.Pick(d.Colors.Clay, d.Colors.Glaze, d.Colors.DarkClay), d.Dice.Between(0, 2));
                            x += 0.23f;
                            break;
                        case 1:
                            Crate(d, V(x + 0.15f, y, z), 0.3f, 0.26f, 0.32f, d.Vary(d.Colors.PaleWood), d.Dice.Between(-6f, 6f));
                            x += 0.36f;
                            break;
                        case 2:
                            for (int b = 0; b < 3; b++)
                                Bottle(d, V(x + 0.05f + b * 0.11f, y, z + d.Dice.Between(-0.06f, 0.06f)), d.Dice.Between(0.24f, 0.31f), d.Pick(d.Colors.Glass, new Color(0.2f, 0.36f, 0.2f), new Color(0.4f, 0.25f, 0.14f)));
                            x += 0.36f;
                            break;
                        case 3:
                            Sack(d, V(x + 0.15f, y, z), 0.3f, 0.36f, d.Vary(d.Colors.Linen), 0f);
                            x += 0.34f;
                            break;
                        case 4:
                            Basket(d, V(x + 0.15f, y, z), 0.14f, 0.2f);
                            int filled = d.Dice.Between(0, 2);
                            for (int k = 0; k < 4; k++)
                            {
                                Vector3 p = V(x + 0.15f, y + 0.2f, z) + Round(k * 90f, 0.055f);
                                d.Thing(filled == 0 ? "cabbage" : filled == 1 ? "cheese" : "yarn", () => m.Paint(filled == 0 ? d.Colors.Leaf : filled == 1 ? d.Colors.Cheese : d.Colors.Cloth).Ball(p, Vector3.one * 0.05f, 6, 3));
                            }
                            x += 0.35f;
                            break;
                        case 5:
                            RopeCoil(d, V(x + 0.18f, y, z * 0.5f), 0.13f, 3);
                            x += 0.42f;
                            break;
                        default:
                            d.Thing("cloth", () => m.Paint(d.Vary(d.Colors.OtherCloth)).Block(V(x + 0.16f, y + 0.05f, z), V(0.3f, 0.1f, 0.3f), 0.03f, V(0f, d.Dice.Between(-8f, 8f), 0f)));
                            x += 0.4f;
                            break;
                    }
                    x += d.Dice.Between(0.02f, 0.14f);
                    if (left < 0.4f)
                        break;
                }
            }
            d.Block(w, h, dep);
        }

        private static void Table(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Vary(d.Colors.DarkWood);
            switch (d.Variant)
            {
                case 1:   // trestles
                    Boards(d, V(0f, 0.765f, 0f), V(1.6f, 0.05f, 0.88f), 4, wood, Side.Z, 0.01f);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(dark);
                        for (int k = -1; k <= 1; k += 2)
                            m.Rod(V(s * 0.55f, 0f, k * 0.36f), V(s * 0.55f, 0.74f, -k * 0.12f), 0.035f, 0.03f, 4);
                        m.Box(V(s * 0.55f, 0.72f, 0f), V(0.07f, 0.05f, 0.74f));
                    }
                    m.Box(V(0f, 0.36f, 0f), V(1.2f, 0.07f, 0.04f));
                    break;
                case 2:   // round legs under a thick top
                    Boards(d, V(0f, 0.75f, 0f), V(1.56f, 0.09f, 0.86f), 3, wood, Side.Z, 0.004f);
                    for (int i = 0; i < 4; i++)
                        m.Paint(dark).Turn(V((i % 2 - 0.5f) * 1.36f, 0f, (i / 2 - 0.5f) * 0.66f), 8, 0.045f, 0f, 0.06f, 0.06f, 0.035f, 0.14f, 0.06f, 0.4f, 0.04f, 0.6f, 0.065f, 0.7f);
                    m.Paint(dark).Box(V(0f, 0.68f, 0f), V(1.36f, 0.08f, 0.62f));
                    break;
                case 3:   // a cloth over it
                    TableTop(d, 1.56f, 0.86f, 0.78f, wood, dark);
                    Color cloth = d.Pick(d.Colors.Cloth, d.Colors.OtherCloth);
                    m.Paint(cloth).Box(V(0f, 0.786f, 0f), V(0.52f, 0.01f, 0.89f));
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(cloth).Box(V(0f, 0.66f, s * 0.445f), V(0.52f, 0.26f, 0.008f));
                        m.Paint(d.Colors.Trim).Box(V(0f, 0.55f, s * 0.446f), V(0.52f, 0.03f, 0.01f));
                    }
                    break;
                default:
                    TableTop(d, 1.6f, 0.9f, 0.79f, wood, dark);
                    break;
            }
            d.Block(1.6f, 0.79f, 0.9f);
        }

        private static void LongTable(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Vary(d.Colors.DarkWood);
            const float top = 0.8f;
            Boards(d, V(0f, top - 0.03f, 0f), V(3.2f, 0.06f, 1f), 5, wood, Side.Z, 0.008f);
            for (int i = 0; i < 3; i++)
            {
                float x = (i - 1) * 1.25f;
                m.Paint(dark).Box(V(x, 0.05f, 0f), V(0.12f, 0.1f, 0.84f)).Box(V(x, 0.4f, 0f), V(0.1f, 0.62f, 0.3f)).Box(V(x, 0.71f, 0f), V(0.1f, 0.08f, 0.8f));
            }
            m.Paint(d.Vary(dark)).Box(V(0f, 0.3f, 0f), V(2.5f, 0.08f, 0.05f));
            int feast = d.Variant;   // 0 a feast, 1 a soldier's supper, 2 what was left, 3 laid for guests
            if (feast == 3)
            {
                m.Paint(d.Colors.Cloth).Box(V(0f, top + 0.004f, 0f), V(3.1f, 0.008f, 0.36f));
                m.Paint(d.Colors.Trim).Box(V(0f, top + 0.006f, 0.165f), V(3.1f, 0.008f, 0.02f)).Box(V(0f, top + 0.006f, -0.165f), V(3.1f, 0.008f, 0.02f));
            }
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 4; i++)
                {
                    float x = -1.2f + i * 0.8f + d.Dice.Between(-0.05f, 0.05f), z = s * d.Dice.Between(0.31f, 0.36f);
                    if (feast == 2 && d.Dice.Chance(0.35f))
                        continue;
                    Color dish = feast == 0 || feast == 3 ? d.Colors.Silver : d.Pick(d.Colors.PaleWood, d.Colors.Clay);
                    Dish(d, V(x, top, z), 0.13f, dish, feast == 0 || feast == 3 ? Metal : Matte);
                    if (feast == 3)
                        Goblet(d, V(x + 0.19f, top, z - s * 0.06f), d.Colors.Gold);
                    else if (feast == 2 && d.Dice.Chance(0.5f))
                    {   // a cup that fell over
                        m.Push(V(x + 0.2f, top + 0.045f, z), V(90f, d.Dice.Between(0f, 360f), 0f));
                        Mug(d, V(0f, -0.05f, 0f), d.Colors.PaleWood, 0f, 0f);
                        m.Pop();
                    }
                    else
                        Mug(d, V(x + 0.19f, top, z - s * 0.05f), d.Pick(d.Colors.Wood, d.Colors.Clay, d.Colors.Iron), d.Dice.Between(0f, 360f));
                    if (feast == 0 || feast == 1)
                    {
                        if (d.Dice.Chance(0.5f))
                            d.Thing("roast_leg", () => m.Paint(d.Colors.Meat).Rock(V(x, top + 0.035f, z), V(0.11f, 0.05f, 0.08f), i + s * 7));
                        else
                            d.Thing("bread", () => m.Paint(d.Vary(d.Colors.Bread)).Ball(V(x, top + 0.03f, z), V(0.06f, 0.035f, 0.05f), 7, 3));
                    }
                    else if (feast == 2 && d.Dice.Chance(0.6f))
                        LongBone(d, V(x - 0.05f, top + 0.03f, z - 0.02f), V(x + 0.05f, top + 0.03f, z + 0.03f), 0.007f);
                }
            if (feast == 0)
            {
                Ham(d, V(-0.1f, top, 0f), 1.1f);
                FruitBowl(d, V(0.72f, top, 0f), 0.17f);
                Loaves(d, V(-0.95f, top, 0f), 3);
                Candlestick(d, V(1.22f, top, 0f), 0.3f, 3);
            }
            else if (feast == 1)
            {
                Loaves(d, V(0.2f, top, 0.02f), 4);
                CheeseWheel(d, V(-0.7f, top, 0f), 0.13f);
                Jug(d, V(0.95f, top, 0.02f), 0.24f, d.Colors.Clay);
            }
            else if (feast == 2)
            {
                Bottle(d, V(0.5f, top + 0.05f, 0.1f), 0.28f, d.Colors.Glass, false, V(90f, 40f, 0f));
                Bottle(d, V(-0.6f, top, -0.05f), 0.28f, new Color(0.2f, 0.36f, 0.2f), false);
                d.Into.Paint(d.Colors.Wine, Glossy);
                Blot(d, V(0.72f, top + 0.004f, 0.2f), 0.13f, 10);
                Skull(d, V(0.05f, top, 0f), V(0f, 25f, 0f), 0.95f);
            }
            else
            {
                Candlestick(d, V(-0.8f, top, 0f), 0.32f, 3);
                Candlestick(d, V(0.8f, top, 0f), 0.32f, 3);
                FruitBowl(d, V(0f, top, 0f), 0.18f);
            }
            d.Block(3.2f, 0.8f, 1f);
        }

        private static void Bench(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Vary(d.Colors.DarkWood);
            switch (d.Variant)
            {
                case 1:   // stone
                    m.Paint(d.Colors.PaleStone).Block(V(0f, 0.43f, 0f), V(2.3f, 0.12f, 0.4f), 0.02f);
                    for (int s = -1; s <= 1; s += 2)
                        m.Paint(d.Vary(d.Colors.Stone)).Post(V(s * 0.8f, 0f, 0f), V(0.22f, 0.37f, 0.32f), default, new Vector2(1.2f, 1.1f));
                    break;
                case 2:   // half a log
                    m.Push(V(0f, 0.33f, 0f), V(0f, 0f, 90f));
                    m.Paint(d.Vary(d.Colors.Bark)).Turn(V(0f, -1.18f, 0f), 8, 0.17f, 0f, 0.19f, 0.6f, 0.18f, 2.36f);
                    m.Pop();
                    m.Paint(d.Colors.PaleWood).Box(V(0f, 0.475f, 0f), V(2.34f, 0.03f, 0.3f));
                    for (int s = -1; s <= 1; s += 2)
                        for (int k = -1; k <= 1; k += 2)
                            m.Paint(dark).Rod(V(s * 0.92f, 0f, k * 0.17f), V(s * 0.84f, 0.28f, k * 0.07f), 0.035f, null, 5);
                    break;
                default:
                    Boards(d, V(0f, 0.455f, 0f), V(2.4f, 0.05f, 0.36f), 2, wood, Side.Z, 0.008f);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(dark).Box(V(s * 0.95f, 0.215f, 0f), V(0.06f, 0.43f, 0.3f), default, new Vector2(1f, 0.86f));
                        m.Box(V(s * 0.72f, 0.36f, 0f), V(0.36f, 0.05f, 0.05f), V(0f, 0f, -s * 32f));
                    }
                    m.Paint(d.Vary(dark)).Box(V(0f, 0.4f, 0f), V(2.05f, 0.06f, 0.04f));
                    break;
            }
            d.Block(2.4f, 0.5f, 0.38f);
        }

        private static void Chair(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Vary(d.Colors.DarkWood);
            float back = d.Variant == 2 ? 1.05f : 0.95f;
            if (d.Variant == 3)
            {   // an armchair with cushions
                m.Paint(dark);
                for (int i = 0; i < 4; i++)
                    m.Post(V((i % 2 - 0.5f) * 0.4f, 0f, (i / 2 - 0.5f) * 0.42f), V(0.05f, i < 2 ? 0.95f : 0.66f, 0.05f));
                for (int s = -1; s <= 1; s += 2)
                    m.Box(V(s * 0.2f, 0.66f, 0.01f), V(0.055f, 0.04f, 0.47f));
                m.Box(V(0f, 0.36f, 0f), V(0.4f, 0.06f, 0.42f)).Box(V(0f, 0.93f, -0.21f), V(0.44f, 0.05f, 0.05f));
                Color cushion = d.Pick(d.Colors.Cloth, d.Colors.OtherCloth);
                m.Paint(cushion).Block(V(0f, 0.43f, 0.01f), V(0.37f, 0.1f, 0.4f), 0.04f);
                m.Paint(Dark(cushion, 0.9f)).Block(V(0f, 0.68f, -0.185f), V(0.36f, 0.42f, 0.07f), 0.03f);
                d.Block(0.48f, 0.7f, 0.48f);
                return;
            }
            Boards(d, V(0f, 0.45f, 0f), V(0.44f, 0.035f, 0.42f), 3, wood, Side.X, 0.005f);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(dark).Post(V(s * 0.19f, 0f, 0.18f), V(0.045f, 0.44f, 0.045f));
                m.Rod(V(s * 0.19f, 0f, -0.18f), V(s * 0.19f, 0.46f, -0.18f), 0.026f, null, 4).Rod(V(s * 0.19f, 0.45f, -0.18f), V(s * 0.18f, back, -0.235f), 0.026f, 0.02f, 4);
                m.Box(V(s * 0.19f, 0.2f, 0f), V(0.025f, 0.03f, 0.34f));
            }
            m.Box(V(0f, 0.24f, 0.18f), V(0.36f, 0.03f, 0.025f));
            if (d.Variant == 1)
                for (int i = 0; i < 4; i++)   // spindles
                    m.Paint(wood).Rod(V(-0.12f + i * 0.08f, 0.47f, -0.18f), V(-0.12f + i * 0.08f, back - 0.04f, -0.23f), 0.012f, null, 4);
            else if (d.Variant == 2)
                m.Paint(wood).Box(V(0f, 0.76f, -0.208f), V(0.17f, 0.5f, 0.022f), V(-6.5f, 0f, 0f), new Vector2(1.35f, 1f));
            else
                for (int i = 0; i < 2; i++)
                    m.Paint(d.Vary(wood)).Box(V(0f, 0.63f + i * 0.17f, -0.204f - i * 0.018f), V(0.36f, 0.09f, 0.022f), V(-6f, 0f, 0f));
            m.Paint(dark).Box(V(0f, back - 0.02f, -0.232f), V(0.43f, 0.07f, 0.035f), V(-6f, 0f, 0f));
            d.Block(0.46f, 0.7f, 0.46f);
        }

        private static void Bed(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Vary(d.Colors.DarkWood), blanket = d.Pick(d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.DarkCloth, d.Colors.Leaf);
            bool rich = d.Variant == 3, bare = d.Variant == 2;
            for (int i = 0; i < 4; i++)
            {
                bool head = i < 2;
                m.Paint(dark).Post(V((i % 2 - 0.5f) * 0.9f, 0f, head ? -1.02f : 0.98f), V(0.08f, head ? (rich ? 0.98f : 0.84f) : 0.52f, 0.08f));
                if (rich)
                    m.Paint(d.Colors.Brass, Metal).Ball(V((i % 2 - 0.5f) * 0.9f, head ? 1.0f : 0.54f, head ? -1.02f : 0.98f), Vector3.one * 0.045f, 7, 4);
            }
            Boards(d, V(0f, rich ? 0.62f : 0.55f, -1.02f), V(0.84f, rich ? 0.56f : 0.44f, 0.04f), 5, wood, Side.X, 0.005f);
            Boards(d, V(0f, 0.32f, 0.98f), V(0.84f, 0.26f, 0.04f), 5, wood, Side.X, 0.005f);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(dark)).Box(V(s * 0.45f, 0.27f, -0.02f), V(0.045f, 0.16f, 1.94f));
            m.Paint(Dark(d.Colors.Straw, 0.8f)).Block(V(0f, 0.37f, -0.02f), V(0.84f, 0.18f, 1.92f), 0.05f);
            m.Paint(d.Colors.Linen).Block(V(0f, 0.41f, -0.03f), V(0.82f, 0.14f, 1.9f), 0.05f);
            m.Paint(d.Vary(Light(d.Colors.Linen, 0.25f), 0.05f)).Block(V(0f, 0.52f, -0.74f), V(0.58f, 0.12f, 0.34f), 0.05f, V(-8f, bare ? 14f : 0f, 0f));
            if (bare)
            {   // straw sticks out, the blanket lies in a heap
                for (int i = 0; i < 14; i++)
                    m.Paint(d.Vary(d.Colors.Straw)).Box(V(d.Dice.Between(-0.42f, 0.42f), 0.485f, d.Dice.Between(-0.4f, 0.85f)), V(0.008f, 0.004f, 0.16f), V(0f, d.Dice.Between(0f, 180f), 0f));
                m.Paint(blanket).Rock(V(0.1f, 0.54f, 0.55f), V(0.6f, 0.2f, 0.5f), 5, V(0f, 20f, 0f), 0.35f);
            }
            else
            {
                m.Paint(blanket).Block(V(0f, 0.445f, 0.27f), V(0.88f, 0.16f, 1.34f), 0.06f);
                m.Paint(rich ? d.Colors.Trim : Dark(blanket, 0.72f)).Box(V(0f, 0.527f, -0.36f), V(0.8f, 0.014f, 0.13f));
                if (d.Variant == 1)
                    for (int i = 0; i < 3; i++)   // patches
                        m.Paint(d.Vary(d.Colors.OtherCloth, 0.3f)).Box(V(-0.2f + i * 0.22f, 0.527f, 0.05f + i * 0.28f), V(0.19f, 0.008f, 0.17f), V(0f, 4f - i * 5f, 0f));
            }
            d.Block(0.98f, 0.55f, 2.1f);
        }

        private static void Workbench(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Vary(d.Colors.DarkWood);
            const float top = 0.88f;
            Boards(d, V(0f, top - 0.045f, 0f), V(1.9f, 0.09f, 0.76f), 4, wood, Side.Z, 0.006f);
            Legs(d, 1.76f, 0.66f, top - 0.09f, 0.11f, dark);
            Boards(d, V(0f, 0.22f, 0f), V(1.6f, 0.035f, 0.56f), 3, dark, Side.Z, 0.01f);
            m.Paint(dark).Box(V(0f, 0.7f, 0.3f), V(1.56f, 0.12f, 0.04f)).Box(V(0f, 0.7f, -0.3f), V(1.56f, 0.12f, 0.04f));
            // Below: a box of odds and ends, a plank or two.
            Crate(d, V(-0.5f, 0.24f, 0f), 0.42f, 0.24f, 0.36f, d.Vary(d.Colors.PaleWood), 6f);
            m.Paint(d.Vary(d.Colors.PaleWood)).Box(V(0.38f, 0.26f, 0.05f), V(0.9f, 0.035f, 0.15f), V(0f, 6f, 0f)).Box(V(0.42f, 0.3f, 0.02f), V(0.84f, 0.035f, 0.13f), V(0f, -4f, 0f));
            // The vice.
            m.Paint(d.Colors.Iron, Metal).Box(V(-0.78f, top - 0.02f, 0.4f), V(0.2f, 0.16f, 0.07f)).Rod(V(-0.78f, top - 0.05f, 0.36f), V(-0.78f, top - 0.05f, 0.5f), 0.016f).Rod(V(-0.86f, top - 0.05f, 0.49f), V(-0.7f, top - 0.05f, 0.49f), 0.009f, null, 4);
            switch (d.Variant)
            {
                case 0:   // joinery
                    Hammer(d, V(0.05f, top + 0.03f, 0.1f), V(0f, 30f, 90f));
                    m.Paint(d.Vary(d.Colors.PaleWood)).Box(V(0.5f, top + 0.025f, -0.12f), V(0.7f, 0.05f, 0.12f), V(0f, -8f, 0f));
                    d.Thing("saw", () =>
                    {
                        m.Paint(d.Colors.Steel, Metal).Plate(new[] { new Vector2(0.18f, top + 0.012f), new Vector2(0.64f, top + 0.012f), new Vector2(0.64f, top + 0.06f), new Vector2(0.18f, top + 0.13f) }, 0.004f);
                        m.Paint(dark).Block(V(0.12f, top + 0.07f, 0f), V(0.13f, 0.12f, 0.03f), 0.02f);
                    });
                    for (int i = 0; i < 12; i++)
                        m.Paint(d.Colors.PaleWood).Box(V(d.Dice.Between(0.1f, 0.85f), top + 0.006f, d.Dice.Between(0.02f, 0.3f)), V(0.05f, 0.006f, 0.014f), V(0f, d.Dice.Between(0f, 180f), 0f));
                    break;
                case 1:   // an armourer's: helmet, plates, tongs
                    Helmet(d, V(0.45f, top, -0.05f), V(0f, -20f, 0f), 1f, 1);
                    Hammer(d, V(-0.25f, top + 0.025f, 0.15f), V(0f, -25f, 90f), 0.34f, 0.1f);
                    d.Thing("tongs", () => m.Paint(d.Colors.Iron, Metal).Rod(V(-0.05f, top + 0.012f, -0.2f), V(0.32f, top + 0.012f, 0.06f), 0.009f, null, 4).Rod(V(-0.02f, top + 0.018f, 0.02f), V(0.3f, top + 0.018f, -0.18f), 0.009f, null, 4));
                    for (int i = 0; i < 3; i++)
                        m.Paint(d.Vary(d.Colors.Steel), Metal).Box(V(-0.45f, top + 0.01f + i * 0.012f, -0.15f), V(0.24f, 0.008f, 0.16f), V(0f, i * 13f, 0f));
                    break;
                default:   // a tinkerer's: cogs, a spring, a lamp
                    for (int i = 0; i < 3; i++)
                        d.Thing("cog", () => Cog(d, V(0.12f + i * 0.2f, top, 0.05f - i * 0.09f), 0.075f - i * 0.013f, d.Pick(d.Colors.Brass, d.Colors.Iron, d.Colors.Copper)));
                    d.Thing("oil_lamp", () =>
                    {
                        m.Paint(d.Colors.Brass, Metal).Turn(V(0.72f, top, -0.12f), 8, 0.07f, 0f, 0.06f, 0.02f, 0.02f, 0.04f, 0.02f, 0.14f, 0.05f, 0.17f);
                        m.Shine(d.Light, 2.4f).Ball(V(0.72f, top + 0.21f, -0.12f), V(0.035f, 0.05f, 0.035f), 6, 3);
                    });
                    Roll(d, V(-0.32f, top, 0.05f), 12f);
                    Sheet(d, V(-0.1f, top, -0.2f), -10f, 0.34f, 0.26f);
                    break;
            }
            d.Block(1.9f, 0.9f, 0.8f);
        }

        private static void Cog(PropDesign d, Vector3 at, float radius, Color metal, Vector3 euler = default, float thick = 0.025f)
        {
            PropMesh m = d.Into.Push(at, euler);
            m.Paint(metal, Metal);
            m.Hoop(Vector3.zero, radius, thick, radius * 0.3f, 12);
            for (int i = 0; i < 10; i++)
                m.Box(Round(i * 36f, radius * 1.08f, thick * 0.5f), V(radius * 0.26f, thick, radius * 0.24f), V(0f, i * 36f, 0f));
            for (int i = 0; i < 3; i++)
                m.Box(V(0f, thick * 0.5f, 0f), V(radius * 0.16f, thick * 0.7f, radius * 1.5f), V(0f, i * 60f, 0f));
            m.Turn(Vector3.zero, 8, radius * 0.22f, 0f, radius * 0.2f, thick * 1.3f);
            m.Pop();
        }

        private static void AlchemyTable(PropDesign d)
        {
            PropMesh m = d.Into;
            const float top = 0.85f;
            TableTop(d, 1.44f, 0.72f, top, d.Vary(d.Colors.DarkWood), Dark(d.Colors.DarkWood, 0.85f), 4, 0.05f, 0.08f);
            Boards(d, V(0f, 0.25f, 0f), V(1.24f, 0.03f, 0.5f), 3, d.Colors.DarkWood, Side.Z, 0.01f);
            for (int i = 0; i < 4; i++)
                Jar(d, V(-0.45f + i * 0.3f, 0.265f, d.Dice.Between(-0.08f, 0.08f)), d.Dice.Between(0.2f, 0.3f), d.Pick(d.Colors.Clay, d.Colors.Glaze, d.Colors.DarkClay), i % 3);
            Color one = d.Pick(d.Colors.Poison, d.Colors.Magic, d.Colors.Curse), other = d.Pick(new Color(1f, 0.45f, 0.35f), new Color(0.35f, 1f, 0.75f), new Color(1f, 0.8f, 0.3f));
            if (d.Variant != 1)
            {   // a still: a flask over a flame, a copper pipe into the next
                m.Paint(d.Colors.Iron, Metal);
                for (int i = 0; i < 3; i++)
                    m.Rod(V(-0.42f, top, 0f) + Round(i * 120f, 0.11f), V(-0.42f, top + 0.15f, 0f) + Round(i * 120f, 0.07f), 0.006f, null, 4);
                m.Hoop(V(-0.42f, top + 0.145f, 0f), 0.08f, 0.012f, 0.012f, 8);
                SmallFlame(d, V(-0.42f, top + 0.02f, 0f), 0.11f);
                d.Fixed(() => Flask(d, V(-0.42f, top + 0.15f, 0f), 0.24f, one, 1.9f));   // (it is one with the pipe)
                m.Paint(d.Colors.Copper, Metal).Path(new[] { V(-0.42f, top + 0.37f, 0f), V(-0.38f, top + 0.43f, 0f), V(-0.2f, top + 0.42f, 0f), V(-0.06f, top + 0.3f, 0f), V(-0.05f, top + 0.22f, 0f) }, 0.011f, null, 5);
                Flask(d, V(-0.05f, top, 0f), 0.23f, other, 1.5f);
            }
            else
            {   // a book of recipes lies open between the jars
                d.Board(V(-0.32f, top + 0.004f, 0.05f), 0.5f, 0.36f, 0.3f, 6f, 0f);
                d.Shows = BookShelfShows.OneOpenBook;
                Flask(d, V(0.1f, top, -0.14f), 0.24f, one, 1.9f);
                Candle(d, V(-0.62f, top, -0.2f), 0.14f);
            }
            // A mortar, bottles in a stand, a skull that watches.
            d.Thing("mortar", () =>
            {
                Cup(m, V(0.24f, top, 0.14f), 0.075f, 0.09f, d.Colors.PaleStone, Matte, d.Colors.Leaf, 0.5f, 0.7f);
                m.Paint(d.Colors.PaleStone).Rod(V(0.26f, top + 0.05f, 0.14f), V(0.33f, top + 0.18f, 0.11f), 0.012f, 0.018f, 6);
            });
            m.Paint(d.Colors.PaleWood).Box(V(0.5f, top + 0.05f, -0.16f), V(0.34f, 0.02f, 0.1f)).Box(V(0.34f, top + 0.05f, -0.16f), V(0.02f, 0.1f, 0.1f)).Box(V(0.66f, top + 0.05f, -0.16f), V(0.02f, 0.1f, 0.1f));
            for (int i = 0; i < 4; i++)
            {
                Color c = d.Pick(one, other, d.Colors.Magic, d.Colors.Ember);
                d.Thing("flask", () =>
                {
                    m.Shine(c, 1.5f).Turn(V(0.39f + i * 0.073f, top + 0.008f, -0.16f), 6, 0.018f, 0f, 0.022f, 0.02f, 0.022f, 0.1f);
                    m.Paint(d.Colors.Glass, Glossy).Turn(V(0.39f + i * 0.073f, top + 0.108f, -0.16f), 6, 0.022f, 0f, 0.022f, 0.05f, 0.027f, 0.06f);
                });
            }
            if (d.Variant == 2)
                Skull(d, V(0.55f, top, 0.16f), V(0f, -28f, 0f), 0.95f);
            else
                Sheet(d, V(0.52f, top, 0.16f), 12f);
            d.Block(1.44f, 0.9f, 0.74f);
        }

        private static void MapTable(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = d.LightOr(d.Colors.Magic);
            m.Paint(d.Colors.DarkStone).Block(V(0f, 0.06f, 0f), V(1.5f, 0.12f, 1.1f), 0.03f);
            m.Paint(d.Colors.Stone).Box(V(0f, 0.45f, 0f), V(1.24f, 0.7f, 0.84f), default, new Vector2(1.12f, 1.12f));
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Colors.DarkStone).Box(V(s * 0.42f, 0.45f, 0.44f), V(0.1f, 0.68f, 0.06f)).Box(V(s * 0.42f, 0.45f, -0.44f), V(0.1f, 0.68f, 0.06f));
            m.Paint(d.Colors.DarkStone).Block(V(0f, 0.88f, 0f), V(2.2f, 0.16f, 1.6f), 0.03f);
            m.Paint(d.Colors.Paper).Box(V(0f, 0.965f, 0f), V(1.9f, 0.012f, 1.3f));
            // The rooms of the dungeon in light, joined by corridors.
            m.Shine(glow, 1.6f);
            Vector3 was = V(-0.72f, 0.974f, -0.38f);
            for (int i = 0; i < 9; i++)
            {
                Vector3 p = V(-0.72f + (i % 5) * 0.36f, 0.974f, i < 5 ? -0.38f + (i % 2) * 0.2f : 0.36f - (i % 2) * 0.22f);
                m.Box(p, V(d.Dice.Between(0.14f, 0.26f), 0.006f, d.Dice.Between(0.12f, 0.24f)));
                if (i > 0 && i != 5)
                {
                    m.Box(V((p.x + was.x) * 0.5f, 0.973f, was.z), V(Mathf.Abs(p.x - was.x), 0.004f, 0.03f));
                    m.Box(V(p.x, 0.973f, (p.z + was.z) * 0.5f), V(0.03f, 0.004f, Mathf.Abs(p.z - was.z)));
                }
                was = p;
            }
            // Pieces that stand for the armies, a compass, a candle.
            for (int i = 0; i < 6; i++)
                m.Paint(i % 2 == 0 ? d.Colors.Cloth : d.Colors.OtherCloth).Turn(V(d.Dice.Between(-0.8f, 0.8f), 0.972f, d.Dice.Between(-0.5f, 0.5f)), 6, 0.028f, 0f, 0.014f, 0.03f, 0.014f, 0.05f, 0.02f, 0.065f, 0f, 0.085f);
            d.Thing("compass", () =>
            {
                m.Paint(d.Colors.Brass, Metal).Turn(V(0.78f, 0.972f, 0.5f), 10, 0.07f, 0f, 0.07f, 0.025f, 0.055f, 0.025f, 0.055f, 0.018f);
                m.Paint(d.Colors.Cloth).Box(V(0.78f, 0.994f, 0.5f), V(0.012f, 0.006f, 0.09f), V(0f, 40f, 0f));
            });
            if (d.Variant == 0)
                Candle(d, V(-0.98f, 0.96f, 0.66f), 0.15f, 0.03f);
            else
                Roll(d, V(-0.6f, 0.972f, 0.68f), 8f, 0.4f);
            d.Shines(V(0f, 1.8f, 0f), glow, 0.55f, 5f);
            d.Block(2.2f, 1f, 1.6f);
        }

        private static void WineRack(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Vary(d.Colors.DarkWood);
            const float w = 1.6f, h = 2f, dep = 0.5f;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(dark).Box(V(s * (w * 0.5f - 0.03f), h * 0.5f, -0.02f), V(0.06f, h, dep));
            m.Box(V(0f, h * 0.5f, -dep * 0.5f - 0.01f), V(w - 0.1f, h, 0.02f)).Box(V(0f, h - 0.03f, -0.02f), V(w - 0.1f, 0.06f, dep)).Box(V(0f, 0.05f, -0.02f), V(w - 0.1f, 0.1f, dep));
            // Lozenges with bottles in them, or barrels below the bottles.
            bool kegs = d.Variant == 1;
            float low = kegs ? 0.75f : 0.1f;
            int rows = kegs ? 4 : 6;
            const int columns = 5;
            float cw = (w - 0.12f) / columns, ch = (h - 0.06f - low) / rows;
            for (int r = 0; r <= rows; r++)
                m.Paint(d.Vary(wood)).Box(V(0f, low + r * ch, 0f), V(w - 0.12f, 0.025f, dep - 0.06f));
            for (int c = 1; c < columns; c++)
                m.Paint(d.Vary(wood)).Box(V(-w * 0.5f + 0.06f + c * cw, low + rows * ch * 0.5f, 0f), V(0.025f, rows * ch, dep - 0.06f));
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                {
                    if (d.Dice.Chance(0.16f))
                        continue;
                    float x = -w * 0.5f + 0.06f + (c + 0.5f) * cw, y = low + r * ch + 0.065f;
                    Bottle(d, V(x, y, -0.13f), 0.34f, d.Pick(new Color(0.16f, 0.3f, 0.16f), new Color(0.24f, 0.36f, 0.2f), new Color(0.33f, 0.12f, 0.14f), new Color(0.3f, 0.22f, 0.12f)), true, V(90f, 0f, 0f), "wine");
                }
            if (kegs)
                for (int i = 0; i < 2; i++)
                {
                    float x = (i - 0.5f) * 0.72f;
                    Barrel(d, V(x, 0.41f, -0.24f), 0.29f, 0.48f, d.Vary(d.Colors.Wood), d.Colors.Iron, false, V(90f, 0f, 0f));
                    m.Paint(d.Colors.Brass, Metal).Rod(V(x, 0.28f, 0.22f), V(x, 0.28f, 0.3f), 0.016f).Rod(V(x, 0.28f, 0.28f), V(x, 0.33f, 0.28f), 0.01f, null, 4);
                }
            d.Block(w, h, 0.56f);
        }

        private static void WineBarrel(PropDesign d)
        {
            PropMesh m = d.Into;
            Color dark = d.Vary(d.Colors.DarkWood);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(dark).Box(V(0f, 0.09f, s * 0.36f), V(0.92f, 0.18f, 0.12f));
                for (int k = -1; k <= 1; k += 2)
                    m.Box(V(k * 0.33f, 0.22f, s * 0.36f), V(0.26f, 0.12f, 0.12f), V(0f, 0f, k * 32f));
            }
            Barrel(d, V(0f, 0.64f, -0.6f), 0.5f, 1.2f, d.Vary(d.Colors.Wood), d.Colors.Iron, false, V(90f, 0f, 0f));
            m.Paint(d.Colors.Brass, Metal).Rod(V(0f, 0.34f, 0.58f), V(0f, 0.34f, 0.72f), 0.024f).Rod(V(0f, 0.34f, 0.68f), V(0f, 0.43f, 0.68f), 0.014f, null, 5).Rod(V(0f, 0.33f, 0.71f), V(0f, 0.27f, 0.72f), 0.018f, null, 5);
            m.Paint(d.Colors.Linen);
            Emblem(d, V(0f, 0.76f, 0.578f), 0.28f, d.Variant == 0 ? 2 : 6, 0.01f);
            if (d.Variant == 1)
                Bucket(d, V(0f, 0f, 0.66f), 0.1f, 0.16f, d.Vary(d.Colors.Wood), d.Colors.Wine, 0.5f);
            d.Block(V(0f, 0.6f, 0f), V(0.98f, 1.16f, 1.26f));
        }

        // ------------------------------------------------------------------ kitchens

        private static void Loaves(PropDesign d, Vector3 at, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 p = at + (i < 3 ? V((i - 1) * 0.16f, 0.055f, (i % 2) * 0.05f - 0.02f) : V(-0.05f, 0.13f, 0f));
                Loaf(d, p, 70f + i * 25f);
            }
        }

        private static void Loaf(PropDesign d, Vector3 at, float yaw)
        {
            d.Thing("bread", () =>
            {
                d.Into.Push(at, V(0f, yaw, 0f));
                d.Into.Paint(d.Vary(d.Colors.Bread)).Ball(Vector3.zero, V(0.13f, 0.06f, 0.07f), 8, 4);
                for (int k = -1; k <= 1; k++)
                    d.Into.Paint(Light(d.Colors.Bread, 0.35f)).Box(V(k * 0.055f, 0.055f, 0f), V(0.012f, 0.01f, 0.07f), V(0f, 25f, 0f));
                d.Into.Pop();
            });
        }

        private static void CheeseWheel(PropDesign d, Vector3 at, float radius)
        {
            d.Thing("cheese_wheel", () =>
            {
                PropMesh m = d.Into;
                float h = radius * 0.62f;
                Color rind = Dark(d.Colors.Cheese, 0.8f);
                const int sides = 12, cut = 2;
                for (int i = 0; i < sides - cut; i++)
                {
                    Vector3 a = Round(i * 30f, radius), b = Round((i + 1) * 30f, radius), up = V(0f, h, 0f);
                    m.Paint(rind).Quad(at + a, at + b, at + b + up, at + a + up, a + b);
                    m.Triangle(at + up, at + a + up, at + b + up);
                }
                m.Paint(d.Colors.Cheese);
                foreach (float a in new[] { 0f, (sides - cut) * 30f })
                    m.Quad(at, at + Round(a, radius), at + Round(a, radius, h), at + V(0f, h, 0f), Round(a + (a > 0f ? 90f : -90f), 1f));
            });
        }

        private static void Ham(PropDesign d, Vector3 at, float scale = 1f)
        {
            PropMesh m = d.Into.Push(at, V(0f, 24f, 0f), scale);
            m.Paint(d.Colors.PaleWood).Block(V(0f, 0.012f, 0f), V(0.46f, 0.024f, 0.26f), 0.008f);
            d.Thing("ham", () => SmokedHam(d, V(-0.02f, 0.1f, 0f), 76f));
            d.Thing("knife", () => Knife(d, V(0.1f, 0.028f, 0.1f), 98f, 0.17f));
            m.Pop();
        }

        private static void FruitBowl(PropDesign d, Vector3 at, float radius)
        {
            d.Thing("metal_bowl", () => Cup(d.Into, at, radius, radius * 0.5f, d.Colors.Brass, Metal, Dark(d.Colors.Brass, 0.6f), 0.5f, 0.4f, 10));
            Color[] fruit = { new Color(0.75f, 0.13f, 0.1f), new Color(0.9f, 0.6f, 0.12f), new Color(0.5f, 0.66f, 0.2f), new Color(0.35f, 0.12f, 0.32f) };
            string[] kinds = { "apple", "pear", "apple", "plum" };
            for (int i = 0; i < 8; i++)
            {
                float r = radius * d.Dice.Between(0.24f, 0.3f);
                Vector3 p = i < 6 ? Round(i * 60f, radius * 0.55f, radius * 0.5f) : Round(i * 90f, radius * 0.18f, radius * 0.78f);
                int which = (i + d.Variant) % fruit.Length;
                d.Thing(kinds[which], () => d.Into.Paint(d.Vary(fruit[which]), Glossy).Ball(at + p, Vector3.one * r, 7, 4));
            }
        }

        private static void Jug(PropDesign d, Vector3 at, float height, Color clay)
        {
            d.Thing("jug", () =>
            {
                float r = height * 0.32f;
                d.Into.Paint(clay, Glossy).Turn(at, 8, r * 0.7f, 0f, r, height * 0.3f, r * 0.9f, height * 0.55f, r * 0.5f, height * 0.78f, r * 0.62f, height, r * 0.5f, height, r * 0.42f, height * 0.85f);
                d.Into.Path(new[] { at + V(0f, height * 0.94f, -r * 0.55f), at + V(0f, height * 0.9f, -r * 1.25f), at + V(0f, height * 0.5f, -r * 1.3f), at + V(0f, height * 0.38f, -r * 0.9f) }, r * 0.13f, null, 4);
            });
        }

        private static void Candlestick(PropDesign d, Vector3 at, float height, int arms = 1, bool lit = true)
        {
            bool brass = d.Dice.Chance(0.5f);
            d.Thing(brass ? "brass_candlestick" : "silver_candlestick", () => CandlestickOf(d, at, height, brass ? d.Colors.Brass : d.Colors.Silver, arms, lit));
        }

        private static void CandlestickOf(PropDesign d, Vector3 at, float height, Color metal, int arms, bool lit)
        {
            PropMesh m = d.Into;
            m.Paint(metal, Metal).Turn(at, 8, 0.075f, 0f, 0.06f, 0.015f, 0.018f, 0.035f, 0.014f, height * 0.45f, 0.026f, height * 0.5f, 0.012f, height * 0.56f, 0.012f, height * 0.92f, 0.036f, height * 0.96f, 0.036f, height);
            Candle(d, at + V(0f, height, 0f), 0.11f, 0.018f, lit);
            for (int i = 1; i < arms; i++)
            {
                float s = i % 2 == 0 ? 1f : -1f, reach = 0.11f;
                m.Paint(metal, Metal).Path(new[] { at + V(0f, height * 0.55f, 0f), at + V(s * reach * 0.7f, height * 0.52f, 0f), at + V(s * reach, height * 0.74f, 0f) }, 0.009f, null, 5);
                m.Turn(at + V(s * reach, height * 0.72f, 0f), 7, 0.012f, 0f, 0.032f, 0.03f, 0.032f, 0.045f);
                Candle(d, at + V(s * reach, height * 0.72f + 0.045f, 0f), 0.1f, 0.016f, lit);
            }
        }

        private static void CookingPot(PropDesign d, Vector3 foot, float radius, Color metal, Color? food, bool legs = true)
        {
            PropMesh m = d.Into;
            float y = legs ? radius * 0.2f : 0f, h = radius * 1.35f;
            m.Paint(metal, Metal).Turn(foot + V(0f, y, 0f), 10, radius * 0.5f, 0f, radius * 0.95f, h * 0.28f, radius, h * 0.55f, radius * 0.82f, h * 0.88f, radius * 0.94f, h, radius * 0.8f, h, radius * 0.74f, h * 0.84f);
            if (food.HasValue)
            {
                m.Paint(food.Value, Glossy);
                Disc(m, foot + V(0f, y + h * 0.85f, 0f), radius * 0.75f, 10);
                for (int i = 0; i < 5; i++)
                    m.Paint(d.Pick(d.Colors.Meat, d.Colors.Leaf, d.Colors.Cheese)).Rock(foot + Round(i * 72f, radius * 0.42f, y + h * 0.86f), V(0.07f, 0.045f, 0.06f), i);
            }
            if (legs)
                for (int i = 0; i < 3; i++)
                    m.Paint(metal, Metal).Rod(foot + Round(i * 120f, radius * 0.62f, y + h * 0.12f), foot + Round(i * 120f, radius * 0.75f), radius * 0.07f, null, 4);
            for (int s = -1; s <= 1; s += 2)
                Ring(m.Paint(metal, Metal), foot + V(s * radius * 0.98f, y + h * 0.72f, 0f), radius * 0.16f, radius * 0.06f, V(0f, 0f, 70f * s), 7);
        }

        private static void Pots(PropDesign d)
        {
            Color stew = new Color(0.5f, 0.3f, 0.12f), soup = new Color(0.72f, 0.42f, 0.14f);
            CookingPot(d, V(-0.36f, 0f, 0f), 0.3f, d.Colors.Iron, stew);
            CookingPot(d, V(0.3f, 0f, 0.14f), 0.24f, d.Colors.Copper, soup);
            PropMesh m = d.Into;
            if (d.Variant == 0)
                Bucket(d, V(0.44f, 0f, -0.16f), 0.13f, 0.24f, d.Vary(d.Colors.Wood), d.Colors.Water, 0.8f);
            else if (d.Variant == 1)
                Jug(d, V(0.5f, 0f, -0.14f), 0.36f, d.Colors.Clay);
            else
                Sack(d, V(0.44f, 0f, -0.12f), 0.32f, 0.42f, d.Vary(d.Colors.Linen), 0f, true);
            // The ladle stands in the big one.
            m.Paint(d.Colors.PaleWood).Rod(V(-0.36f, 0.4f, 0f), V(-0.2f, 0.72f, -0.08f), 0.012f, null, 5);
            d.Block(V(0f, 0.28f, 0.08f), V(1.3f, 0.56f, 0.74f));
        }

        private static void Stove(PropDesign d)
        {
            PropMesh m = d.Into;
            // Bricks round an oven mouth, an iron plate, a chimney up the wall.
            Color stone = d.Colors.Stone, dark = d.Colors.DarkStone;
            for (int row = 0; row < 4; row++)
                for (int c = 0; c < 4; c++)
                {
                    if ((c == 1 || c == 2) && row > 0 && row < 3)
                        continue;
                    m.Paint(d.Vary(row % 2 == 0 ? stone : dark, 0.14f)).Block(V(-0.6f + c * 0.4f, 0.15f + row * 0.29f, 0.3f), V(0.395f, 0.285f, 0.24f), 0.016f);
                }
            m.Paint(dark).Box(V(0f, 0.58f, -0.17f), V(1.58f, 1.16f, 0.9f));
            m.Paint(d.Colors.Soot).Box(V(0f, 0.59f, 0.285f), V(0.8f, 0.58f, 0.02f));
            m.Paint(d.Colors.Bark);
            for (int i = 0; i < 3; i++)
                m.Rod(V(-0.28f, 0.34f + (i == 2 ? 0.07f : 0f), 0.33f + (i == 1 ? 0.06f : 0f)), V(0.28f, 0.34f + (i == 2 ? 0.07f : 0f), 0.35f), 0.04f, null, 6);
            Fire(d, V(0f, 0.38f, 0.35f), 0.36f, 4);
            m.Paint(d.Colors.Iron, Metal).Block(V(0f, 1.2f, -0.09f), V(1.7f, 0.08f, 1.06f), 0.02f);
            m.Paint(dark).Box(V(0.45f, 2.17f, -0.38f), V(0.5f, 1.9f, 0.44f), default, new Vector2(0.72f, 0.8f));
            CookingPot(d, V(-0.38f, 1.24f, -0.1f), 0.2f, d.Colors.Copper, new Color(0.55f, 0.3f, 0.12f), false);
            if (d.Variant == 0)
            {
                d.Thing("pan", () =>
                {
                    m.Paint(d.Colors.Iron, Metal).Turn(V(0.32f, 1.24f, 0.12f), 10, 0.13f, 0f, 0.15f, 0.04f, 0.138f, 0.04f, 0.12f, 0.012f).Box(V(0.54f, 1.28f, 0.16f), V(0.26f, 0.016f, 0.03f), V(0f, -10f, 0f));
                    m.Paint(d.Colors.Cheese).Ball(V(0.32f, 1.258f, 0.12f), V(0.06f, 0.012f, 0.055f), 7, 2);
                });
            }
            else
                Jug(d, V(0.3f, 1.24f, 0.1f), 0.24f, d.Colors.Clay);
            d.Burns(V(0f, 0.62f, 0.8f), 0.75f);
            d.Block(V(0f, 0.62f, -0.1f), V(1.64f, 1.24f, 1.06f));
        }

        private static void Hearth(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Colors.Stone, dark = d.Colors.DarkStone;
            for (int s = -1; s <= 1; s += 2)
                for (int r = 0; r < 4; r++)
                    m.Paint(d.Vary(stone, 0.13f)).Block(V(s * 0.88f, 0.165f + r * 0.325f, 0f), V(0.46f - (r % 2) * 0.05f, 0.32f, 0.7f), 0.02f);
            m.Paint(Dark(dark, 0.55f)).Box(V(0f, 0.65f, -0.29f), V(1.36f, 1.3f, 0.1f));
            m.Paint(dark).Box(V(0f, 0.035f, 0.03f), V(1.36f, 0.07f, 0.68f));
            m.Paint(d.Vary(d.Variant == 1 ? d.Colors.DarkWood : dark)).Block(V(0f, 1.4f, 0f), V(2.3f, 0.18f, 0.74f), 0.03f);
            // The hood leans back to the wall.
            m.Paint(d.Vary(stone, 0.05f)).Box(V(0f, 2.08f, -0.08f), V(1.76f, 1.2f, 0.54f), default, new Vector2(0.66f, 0.8f));
            m.Paint(d.Colors.Trim, d.Variant == 2 ? Metal : Matte);
            if (d.Variant == 0)
            {
                Shield(d, V(0f, 2.0f, 0.19f), V(-4f, 0f, 0f), 0.62f, 0);
                Sword(d, V(-0.02f, 2.0f, 0.17f), V(-4f, 0f, 45f), 0.62f);
                Sword(d, V(0.02f, 2.0f, 0.165f), V(-4f, 0f, -45f), 0.62f);
            }
            else if (d.Variant == 1)
            {
                Candle(d, V(-0.85f, 1.49f, 0.15f), 0.2f, 0.034f);
                Candle(d, V(-0.72f, 1.49f, 0.2f), 0.13f, 0.032f);
                Jug(d, V(0.8f, 1.49f, 0.12f), 0.26f, d.Colors.Glaze);
                Skull(d, V(0.35f, 1.49f, 0.16f), V(0f, -12f, 0f), 0.9f);
            }
            else
                Emblem(d, V(0f, 2.05f, 0.205f), 0.5f, 2, 0.03f);
            // Firedogs, logs, fire.
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Colors.Iron, Metal).Rod(V(s * 0.42f, 0.07f, 0.26f), V(s * 0.42f, 0.38f, 0.26f), 0.018f, null, 5).Ball(V(s * 0.42f, 0.4f, 0.26f), Vector3.one * 0.035f, 6, 3).Rod(V(s * 0.42f, 0.15f, 0.26f), V(s * 0.42f, 0.15f, -0.2f), 0.014f, null, 4);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(d.Colors.Bark)).Rod(V(-0.5f + (i % 2) * 0.05f, 0.21f + (i == 3 ? 0.1f : 0f), -0.12f + i * 0.09f - (i == 3 ? 0.18f : 0f)), V(0.5f, 0.21f + (i == 3 ? 0.1f : 0f), -0.09f + i * 0.09f - (i == 3 ? 0.2f : 0f)), 0.055f, 0.048f, 6);
            m.Shine(d.Colors.Ember, 1.8f).Box(V(0f, 0.09f, 0f), V(0.9f, 0.05f, 0.4f));
            PropPart flame = Fire(d, V(0f, 0.26f, -0.02f), 0.62f, 5);
            d.Burns(V(0f, 0.75f, 0.6f), 1.2f, 0f, flame);
            d.Block(2.24f, 2.6f, 0.72f);
        }

        // ------------------------------------------------------------------ rank and splendour

        private static void Throne(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Colors.Stone, dark = d.Colors.DarkStone;
            m.Paint(dark).Block(V(0f, 0.08f, 0f), V(2.2f, 0.16f, 1.84f), 0.03f);
            m.Paint(d.Vary(dark)).Block(V(0f, 0.23f, -0.12f), V(1.8f, 0.15f, 1.5f), 0.03f);
            m.Paint(d.Colors.Cloth).Box(V(0f, 0.312f, 0.3f), V(0.8f, 0.012f, 0.68f)).Box(V(0f, 0.17f, 0.645f), V(0.8f, 0.3f, 0.012f)).Box(V(0f, 0.166f, 0.78f), V(0.8f, 0.012f, 0.26f));
            bool gold = d.Variant == 1;
            Color body = gold ? d.Colors.DarkWood : stone;
            m.Paint(body).Box(V(0f, 0.62f, -0.15f), V(1.06f, 0.62f, 0.84f)).Box(V(0f, 1.9f, -0.62f), V(1.14f, 2.8f, 0.2f), default, new Vector2(0.86f, 1f));
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Vary(body, 0.08f)).Box(V(s * 0.52f, 0.98f, -0.14f), V(0.17f, 0.46f, 0.86f)).Block(V(s * 0.52f, 1.24f, -0.12f), V(0.22f, 0.09f, 0.94f), 0.02f);
                m.Paint(gold ? d.Colors.Gold : d.Colors.Brass, Metal).Ball(V(s * 0.52f, 1.25f, 0.36f), Vector3.one * 0.085f, 8, 4);
                // Spires at the sides of the back.
                m.Paint(body).Turn(V(s * 0.58f, 0.31f, -0.62f), 6, 0.13f, 0f, 0.12f, 2.55f, 0.15f, 2.6f, 0.15f, 2.7f, 0f, 3.05f);
                m.Paint(d.Colors.Gold, Metal).Ball(V(s * 0.58f, 3.38f, -0.62f), Vector3.one * 0.055f, 7, 4);
            }
            m.Paint(d.Colors.Cloth).Block(V(0f, 0.97f, -0.1f), V(0.84f, 0.12f, 0.74f), 0.05f).Block(V(0f, 1.75f, -0.5f), V(0.76f, 1.3f, 0.08f), 0.03f);
            m.Paint(d.Colors.Gold, Metal);
            Emblem(d, V(0f, 2.72f, -0.5f), 0.46f, gold ? 2 : 6, 0.04f);
            for (int i = 0; i < 5; i++)
                m.Box(V(-0.4f + i * 0.2f, 3.32f - Mathf.Abs(i - 2) * 0.05f, -0.62f), V(0.07f, 0.3f - Mathf.Abs(i - 2) * 0.05f, 0.07f), V(0f, 45f, 0f), new Vector2(0.1f, 0.1f));
            Gem(m, V(0f, 2.72f, -0.47f), 0.14f, d.Colors.Curse);
            d.Block(V(0f, 0.15f, 0f), V(2.2f, 0.3f, 1.84f));
            d.Block(V(0f, 1.6f, -0.3f), V(1.3f, 3f, 1.1f));
        }

        private static void Rug(PropDesign d)
        {
            PropMesh m = d.Into;
            Color cloth = d.Pick(d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.DarkCloth, d.Colors.Leaf), trim = d.Colors.Trim, inner = Dark(cloth, 0.66f);
            if (d.Variant == 5)
            {   // the hide of a bear
                Color fur = d.Pick(new Color(0.34f, 0.22f, 0.13f), new Color(0.24f, 0.17f, 0.13f), new Color(0.46f, 0.33f, 0.2f));
                var half = new[] { new Vector2(0f, -0.62f), new Vector2(0.24f, -0.66f), new Vector2(0.52f, -0.84f), new Vector2(0.92f, -0.98f), new Vector2(1.04f, -0.82f), new Vector2(0.82f, -0.52f), new Vector2(0.62f, -0.2f), new Vector2(0.66f, 0.22f), new Vector2(0.86f, 0.5f), new Vector2(1.12f, 0.72f), new Vector2(1.0f, 0.92f), new Vector2(0.58f, 0.82f), new Vector2(0.24f, 0.86f), new Vector2(0f, 0.98f) };
                Vector3 spine = V(0f, 0.034f, 0.1f);
                for (int s = -1; s <= 1; s += 2)
                    for (int i = 0; i + 1 < half.Length; i++)
                    {
                        Vector3 a = V(half[i].x * s, 0.008f, half[i].y), b = V(half[i + 1].x * s, 0.008f, half[i + 1].y);
                        m.Paint(Dark(fur, 0.8f)).Quad(a, b, Vector3.Lerp(b, spine, 0.3f) + V(0f, 0.008f, 0f), Vector3.Lerp(a, spine, 0.3f) + V(0f, 0.008f, 0f), Vector3.up);
                        Vector3 p = Vector3.Lerp(a, spine, 0.3f) + V(0f, 0.008f, 0f), q = Vector3.Lerp(b, spine, 0.3f) + V(0f, 0.008f, 0f);
                        m.Paint(d.Vary(fur, 0.05f)).Triangle(p, s > 0 ? q : spine, s > 0 ? spine : q).Triangle(p, s > 0 ? spine : q, s > 0 ? q : spine);
                    }
                // The head, ears and snout.
                m.Paint(fur).Rock(V(0f, 0.08f, -0.72f), V(0.34f, 0.2f, 0.32f), 4, default, 0.12f);
                m.Paint(Dark(fur, 0.8f)).Block(V(0f, 0.06f, -0.89f), V(0.15f, 0.1f, 0.14f), 0.03f);
                m.Paint(d.Colors.Soot).Box(V(0f, 0.1f, -0.965f), V(0.05f, 0.035f, 0.02f)).Box(V(-0.075f, 0.13f, -0.85f), Vector3.one * 0.024f).Box(V(0.075f, 0.13f, -0.85f), Vector3.one * 0.024f);
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(Dark(fur, 0.8f)).Ball(V(s * 0.13f, 0.17f, -0.66f), V(0.045f, 0.045f, 0.02f), 6, 3);
                return;
            }
            // Each colour lies 4 mm above the one below: closer ones would flicker from afar.
            m.Paint(trim).Box(V(0f, 0.006f, 0f), V(2.86f, 0.012f, 1.98f));
            m.Paint(cloth).Box(V(0f, 0.01f, 0f), V(2.7f, 0.012f, 1.82f));
            m.Paint(inner).Box(V(0f, 0.014f, 0f), V(2.34f, 0.012f, 1.46f));
            m.Paint(cloth).Box(V(0f, 0.018f, 0f), V(2.24f, 0.012f, 1.36f));
            m.Paint(trim);
            m.Push(V(0f, 0.024f, 0f), V(-90f, 0f, 0f));
            if (d.Variant == 4)
                for (int i = 0; i < 9; i++)
                    PlateAt(m, Scaled(Diamond, 0.16f, 0.2f), V(-0.9f + i * 0.225f, i % 2 == 0 ? 0.3f : -0.3f, 0f), 0.006f);
            else
            {
                Emblem(d, Vector3.zero, 0.86f, new[] { 1, 6, 2, 5 }[d.Variant], 0.006f);
                for (int s = -1; s <= 1; s += 2)
                    PlateAt(m.Paint(trim), Scaled(Diamond, 0.2f, 0.26f), V(s * 0.82f, 0f, 0f), 0.006f);
            }
            m.Pop();
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 22; i++)   // the fringe
                    m.Paint(d.Colors.Linen).Box(V(s * 1.465f, 0.005f, -0.93f + i * 0.0886f), V(0.07f, 0.006f, 0.022f), V(0f, d.Dice.Between(-14f, 14f), 0f));
        }

        private static void Carpet(PropDesign d)
        {
            PropMesh m = d.Into;
            // Laid end to end: nothing at its short sides, so that the pieces make one long runner.
            m.Paint(d.Colors.Trim).Box(V(0f, 0.006f, 0f), V(1.5f, 0.012f, 2f));
            m.Paint(d.Colors.Cloth).Box(V(0f, 0.01f, 0f), V(1.36f, 0.012f, 2.0f));
            m.Paint(d.Colors.DarkCloth).Box(V(-0.5f, 0.014f, 0f), V(0.08f, 0.012f, 2f)).Box(V(0.5f, 0.014f, 0f), V(0.08f, 0.012f, 2f));
            m.Paint(d.Colors.Trim).Push(V(0f, 0.018f, 0f), V(-90f, 0f, 0f));
            for (int i = 0; i < 4; i++)
                PlateAt(m, Scaled(Diamond, 0.17f, 0.2f), V(0f, -0.75f + i * 0.5f, 0f), 0.004f);
            m.Pop();
        }

        /// <summary>A ring of candles on chains. <see cref="PropDesign.Size"/> = the height of the ceiling.</summary>
        private static void Chandelier(PropDesign d)
        {
            PropMesh m = d.Into;
            float top = Mathf.Max(3.2f, d.Size), y = DungeonPrimitives.ChandelierHeight(top);
            Color iron = d.Variant == 1 ? d.Colors.Brass : d.Colors.Iron;
            if (d.Variant == 2)
            {   // a cart wheel
                m.Paint(d.Vary(d.Colors.Wood)).Hoop(V(0f, y - 0.03f, 0f), 0.66f, 0.07f, 0.09f, 14);
                for (int i = 0; i < 3; i++)
                    m.Paint(d.Vary(d.Colors.Wood)).Box(V(0f, y, 0f), V(1.2f, 0.05f, 0.07f), V(0f, i * 60f, 0f));
                m.Paint(d.Colors.DarkWood).Turn(V(0f, y - 0.06f, 0f), 8, 0.12f, 0f, 0.12f, 0.13f);
            }
            else
            {
                m.Paint(iron, Metal).Hoop(V(0f, y - 0.03f, 0f), 0.64f, 0.06f, 0.035f, 16);
                for (int i = 0; i < 2; i++)
                    m.Box(V(0f, y, 0f), V(1.24f, 0.035f, 0.035f), V(0f, i * 90f, 0f));
                m.Turn(V(0f, y - 0.16f, 0f), 8, 0f, 0f, 0.05f, 0.04f, 0.09f, 0.14f, 0.04f, 0.22f);
                if (d.Variant == 1)
                    m.Hoop(V(0f, y + 0.3f, 0f), 0.34f, 0.045f, 0.03f, 12);
            }
            for (int i = 0; i < 8; i++)
            {
                Vector3 at = Round(i * 45f, 0.62f, y + 0.03f);
                m.Paint(iron, Metal).Turn(at, 7, 0.02f, 0f, 0.05f, 0.03f);
                Candle(d, at + V(0f, 0.03f, 0f), 0.12f, 0.024f);
            }
            if (d.Variant == 1)
                for (int i = 0; i < 4; i++)
                    Candle(d, Round(i * 90f + 45f, 0.32f, y + 0.345f), 0.11f, 0.022f);
            float knot = Mathf.Min(top - 0.1f, y + 0.95f);
            m.Paint(d.Colors.Iron, Metal);
            for (int i = 0; i < 4; i++)
                Chain(m, Round(i * 90f + 45f, 0.62f, y + 0.02f), V(0f, knot, 0f), 0.05f);
            Chain(m, V(0f, knot, 0f), V(0f, top, 0f), 0.06f);
            d.Burns(V(0f, y + 0.12f, 0f), 1.2f, 10f);
        }

        private static void Banner(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Colors.Brass, Metal).Rod(V(-0.56f, 3.08f, -0.03f), V(0.56f, 3.08f, -0.03f), 0.022f, null, 6);
            for (int s = -1; s <= 1; s += 2)
                m.Ball(V(s * 0.575f, 3.08f, -0.03f), Vector3.one * 0.042f, 7, 4);
            m.Paint(d.Colors.Iron, Metal).Box(V(-0.36f, 3.1f, -0.065f), V(0.04f, 0.1f, 0.06f)).Box(V(0.36f, 3.1f, -0.065f), V(0.04f, 0.1f, 0.06f));
            Color cloth = d.Variant % 2 == 0 ? d.Colors.Cloth : d.Colors.OtherCloth;
            bool torn = d.Variant >= 6;
            Drape(d, V(0f, 3.07f, -0.03f), 0.94f, d.Variant % 3 == 2 ? 1.75f : 2.05f, d.Vary(cloth, 0.08f), d.Colors.Trim, d.Variant % 3, d.Variant % 7, 0.02f, torn ? 0.22f : 0f);
        }

        private static void Painting(PropDesign d)
        {
            PropMesh m = d.Into;
            float w = 1f + (d.Variant % 3) * 0.28f, h = 0.8f + (d.Variant % 2) * 0.38f, y = 1.9f;
            Color frame = d.Pick(d.Colors.Gold, d.Colors.DarkWood, d.Colors.Brass);
            PaintFinish finish = d.Variant % 3 == 1 ? Matte : Metal;
            m.Paint(Dark(frame, 0.8f), finish).Box(V(0f, y, -0.05f), V(w + 0.1f, h + 0.1f, 0.05f));
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(frame, finish).Box(V(0f, y + s * (h * 0.5f + 0.04f), -0.01f), V(w + 0.18f, 0.09f, 0.07f)).Box(V(s * (w * 0.5f + 0.04f), y, -0.01f), V(0.09f, h, 0.07f));
                for (int k = -1; k <= 1; k += 2)
                    m.Block(V(s * (w * 0.5f + 0.04f), y + k * (h * 0.5f + 0.04f), 0.005f), V(0.12f, 0.12f, 0.09f), 0.02f);
            }
            m.Push(V(0f, y, -0.022f));
            Picture(d, w, h, d.Variant);
            m.Pop();
        }

        /// <summary>What is painted on a canvas: landscapes, faces, ships, still lifes (facing +z, around 0).</summary>
        private static void Picture(PropDesign d, float w, float h, int which)
        {
            PropMesh m = d.Into;
            void Fill(Color c, float x0, float y0, float x1, float y1, float z = 0f) =>
                m.Paint(c).Quad(V(x0 * w, y0 * h, z), V(x1 * w, y0 * h, z), V(x1 * w, y1 * h, z), V(x0 * w, y1 * h, z), Vector3.forward);
            void Hill(Color c, float left, float peak, float right, float low, float high, float z) =>
                m.Paint(c).Polygon(new[] { V(left * w, low * h, z), V(Mathf.Lerp(left, peak, 0.55f) * w, Mathf.Lerp(low, high, 0.7f) * h, z), V(peak * w, high * h, z), V(Mathf.Lerp(peak, right, 0.5f) * w, Mathf.Lerp(low, high, 0.62f) * h, z), V(right * w, low * h, z) }, Vector3.forward);
            void Round2(Color c, float x, float y, float r, float z, float tall = 1f)
            {
                var o = new Vector3[10];
                for (int i = 0; i < 10; i++)
                {
                    Vector2 p = Regular(1, 1f, i * 36f)[0];
                    o[i] = V(x * w + p.x * r * h, y * h + p.y * r * h * tall, z);
                }
                m.Paint(c).Polygon(o, Vector3.forward);
            }
            switch (((which % 8) + 8) % 8)
            {
                case 0:   // mountains at dusk
                    Fill(new Color(0.86f, 0.55f, 0.35f), -0.5f, -0.5f, 0.5f, 0.5f);
                    Fill(new Color(0.52f, 0.34f, 0.45f), -0.5f, 0.18f, 0.5f, 0.5f, 0.001f);
                    Round2(new Color(1f, 0.86f, 0.55f), 0.18f, 0.12f, 0.13f, 0.002f);
                    Hill(new Color(0.36f, 0.27f, 0.42f), -0.5f, -0.16f, 0.42f, -0.36f, 0.24f, 0.003f);
                    Hill(new Color(0.24f, 0.22f, 0.32f), -0.2f, 0.32f, 0.5f, -0.4f, 0.12f, 0.004f);
                    Fill(new Color(0.17f, 0.22f, 0.19f), -0.5f, -0.5f, 0.5f, -0.32f, 0.005f);
                    break;
                case 1:   // somebody of rank
                case 5:
                {
                    bool lady = which % 8 == 5;
                    Fill(new Color(0.2f, 0.17f, 0.14f), -0.5f, -0.5f, 0.5f, 0.5f);
                    Fill(new Color(0.27f, 0.22f, 0.17f), -0.5f, -0.5f, 0.1f, 0.5f, 0.001f);
                    Color coat = lady ? new Color(0.3f, 0.1f, 0.24f) : new Color(0.13f, 0.18f, 0.32f), hair = lady ? new Color(0.45f, 0.2f, 0.08f) : new Color(0.25f, 0.2f, 0.17f);
                    m.Paint(coat).Polygon(new[] { V(-0.36f * w, -0.5f * h, 0.003f), V(-0.3f * w, -0.2f * h, 0.003f), V(-0.1f * w, -0.06f * h, 0.003f), V(0.1f * w, -0.06f * h, 0.003f), V(0.3f * w, -0.2f * h, 0.003f), V(0.36f * w, -0.5f * h, 0.003f) }, Vector3.forward);
                    Round2(hair, 0f, 0.13f, lady ? 0.24f : 0.2f, 0.004f, lady ? 1.15f : 1.1f);
                    Round2(new Color(0.86f, 0.68f, 0.54f), 0f, 0.09f, 0.155f, 0.005f, 1.2f);
                    Round2(new Color(0.16f, 0.12f, 0.1f), -0.055f, 0.12f, 0.018f, 0.006f);
                    Round2(new Color(0.16f, 0.12f, 0.1f), 0.055f, 0.12f, 0.018f, 0.006f);
                    Round2(new Color(0.65f, 0.28f, 0.24f), 0f, 0.0f, 0.03f, 0.006f, 0.4f);
                    if (!lady)
                        Round2(hair, 0f, -0.06f, 0.09f, 0.0055f, 0.8f);
                    Fill(new Color(0.9f, 0.75f, 0.35f), -0.07f, -0.24f, 0.07f, -0.18f, 0.006f);
                    break;
                }
                case 2:   // a ship
                    Fill(new Color(0.62f, 0.72f, 0.74f), -0.5f, -0.5f, 0.5f, 0.5f);
                    Fill(new Color(0.16f, 0.32f, 0.4f), -0.5f, -0.5f, 0.5f, -0.14f, 0.001f);
                    m.Paint(new Color(0.3f, 0.19f, 0.11f)).Polygon(new[] { V(-0.26f * w, -0.12f * h, 0.003f), V(-0.18f * w, -0.27f * h, 0.003f), V(0.16f * w, -0.27f * h, 0.003f), V(0.28f * w, -0.1f * h, 0.003f) }, Vector3.forward);
                    Fill(new Color(0.24f, 0.16f, 0.1f), -0.008f, -0.12f, 0.008f, 0.38f, 0.003f);
                    m.Paint(new Color(0.92f, 0.88f, 0.76f)).Polygon(new[] { V(-0.2f * w, -0.04f * h, 0.004f), V(-0.16f * w, 0.3f * h, 0.004f), V(0.14f * w, 0.3f * h, 0.004f), V(0.21f * w, -0.04f * h, 0.004f) }, Vector3.forward);
                    Fill(new Color(0.65f, 0.16f, 0.13f), -0.03f, -0.02f, 0.03f, 0.29f, 0.005f);
                    for (int i = 0; i < 6; i++)
                        Fill(new Color(0.5f, 0.66f, 0.7f), -0.45f + i * 0.15f, -0.34f - (i % 3) * 0.05f, -0.36f + i * 0.15f, -0.33f - (i % 3) * 0.05f, 0.002f);
                    break;
                case 3:   // a castle on a hill
                    Fill(new Color(0.55f, 0.7f, 0.82f), -0.5f, -0.5f, 0.5f, 0.5f);
                    Hill(new Color(0.35f, 0.48f, 0.3f), -0.5f, 0.05f, 0.5f, -0.4f, 0.06f, 0.001f);
                    Fill(new Color(0.5f, 0.47f, 0.43f), -0.16f, -0.02f, 0.22f, 0.16f, 0.002f);
                    for (int i = 0; i < 3; i++)
                    {
                        float x = -0.17f + i * 0.17f;
                        Fill(new Color(0.42f, 0.4f, 0.38f), x, -0.04f, x + 0.07f, 0.26f + (i % 2) * 0.08f, 0.003f);
                        m.Paint(new Color(0.55f, 0.18f, 0.14f)).Polygon(new[] { V((x - 0.015f) * w, (0.26f + (i % 2) * 0.08f) * h, 0.004f), V((x + 0.035f) * w, (0.38f + (i % 2) * 0.08f) * h, 0.004f), V((x + 0.085f) * w, (0.26f + (i % 2) * 0.08f) * h, 0.004f) }, Vector3.forward);
                    }
                    Fill(new Color(0.26f, 0.38f, 0.22f), -0.5f, -0.5f, 0.5f, -0.3f, 0.004f);
                    break;
                case 4:   // fruit on a table
                    Fill(new Color(0.24f, 0.2f, 0.17f), -0.5f, -0.5f, 0.5f, 0.5f);
                    Fill(new Color(0.46f, 0.3f, 0.17f), -0.5f, -0.5f, 0.5f, -0.2f, 0.001f);
                    Round2(new Color(0.75f, 0.16f, 0.12f), -0.12f, -0.12f, 0.13f, 0.003f);
                    Round2(new Color(0.88f, 0.62f, 0.16f), 0.06f, -0.14f, 0.12f, 0.004f);
                    Round2(new Color(0.42f, 0.55f, 0.2f), -0.02f, -0.02f, 0.12f, 0.002f);
                    Fill(new Color(0.18f, 0.3f, 0.22f), 0.2f, -0.2f, 0.3f, 0.14f, 0.003f);
                    Fill(new Color(0.18f, 0.3f, 0.22f), 0.228f, 0.1f, 0.272f, 0.3f, 0.003f);
                    break;
                case 6:   // a beast in the dark
                    Fill(new Color(0.09f, 0.1f, 0.13f), -0.5f, -0.5f, 0.5f, 0.5f);
                    Hill(new Color(0.16f, 0.15f, 0.2f), -0.44f, 0f, 0.44f, -0.5f, 0.3f, 0.001f);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(new Color(0.16f, 0.15f, 0.2f)).Polygon(new[] { V(s * 0.12f * w, 0.18f * h, 0.002f), V(s * 0.3f * w, 0.44f * h, 0.002f), V(s * 0.22f * w, 0.1f * h, 0.002f) }, Vector3.forward);
                        Round2(new Color(0.95f, 0.3f, 0.12f), s * 0.09f, 0.08f, 0.035f, 0.003f, 0.6f);
                    }
                    break;
                default:   // the moon over water
                    Fill(new Color(0.12f, 0.17f, 0.3f), -0.5f, -0.5f, 0.5f, 0.5f);
                    Round2(new Color(0.93f, 0.93f, 0.82f), 0.12f, 0.2f, 0.14f, 0.001f);
                    Fill(new Color(0.08f, 0.13f, 0.22f), -0.5f, -0.5f, 0.5f, -0.1f, 0.002f);
                    for (int i = 0; i < 6; i++)
                        Fill(new Color(0.75f, 0.78f, 0.74f), 0.12f - 0.09f + i * 0.008f, -0.15f - i * 0.055f, 0.12f + 0.09f - (i % 2) * 0.05f, -0.135f - i * 0.055f, 0.003f);
                    Hill(new Color(0.06f, 0.09f, 0.14f), -0.5f, -0.3f, -0.02f, -0.1f, 0.1f, 0.0025f);
                    break;
            }
        }

        // ------------------------------------------------------------------ storage

        private static void Chest(PropDesign d)
        {
            PropMesh m = d.Into;
            bool ornate = d.Variant == 1;
            Color wood = ornate ? d.Vary(d.Colors.Cloth, 0.05f) : d.Vary(d.Colors.Wood), band = ornate ? d.Colors.Gold : d.Colors.Iron;
            const float w = 0.95f, h = 0.45f, dep = 0.6f;
            Boards(d, V(0f, h * 0.5f + 0.03f, 0f), V(w - 0.04f, h - 0.06f, dep - 0.04f), 3, wood, Side.Y, 0.006f, 0.08f);
            m.Paint(Dark(wood, 0.3f)).Box(V(0f, h + 0.001f, 0f), V(w - 0.12f, 0.012f, dep - 0.12f));
            if (ornate)
                Coins(d, V(0f, h + 0.012f, 0f), 0.24f, 14);
            m.Paint(band, Metal);
            foreach (float x in new[] { -w * 0.5f + 0.035f, -0.17f, 0.17f, w * 0.5f - 0.035f })
                m.Box(V(x, h * 0.5f, 0f), V(0.07f, h + 0.01f, dep));
            m.Box(V(0f, 0.03f, 0f), V(w, 0.06f, dep)).Box(V(0f, h - 0.02f, dep * 0.5f - 0.012f), V(w, 0.05f, 0.03f));
            for (int s = -1; s <= 1; s += 2)
                Ring(m, V(s * (w * 0.5f + 0.012f), h * 0.55f, 0f), 0.06f, 0.016f, V(0f, 0f, 90f), 8);
            // The lid hinges on its back edge (DungeonChest opens it).
            PropPart lid = d.Part("Lid", V(0f, h + 0.01f, -dep * 0.5f));
            d.Draw(lid, () =>
            {
                PropMesh l = d.Into;
                const int pieces = 5;
                for (int i = 0; i < pieces; i++)
                {
                    float a = i * 180f / pieces, b = (i + 1) * 180f / pieces;
                    Vector3 p = V(0f, Mathf.Sin(a * Mathf.Deg2Rad) * 0.27f, dep * 0.5f - Mathf.Cos(a * Mathf.Deg2Rad) * dep * 0.5f), q = V(0f, Mathf.Sin(b * Mathf.Deg2Rad) * 0.27f, dep * 0.5f - Mathf.Cos(b * Mathf.Deg2Rad) * dep * 0.5f);
                    Vector3 x = V(w * 0.5f - 0.015f, 0f, 0f), outside = (p + q) * 0.5f - V(0f, 0f, dep * 0.5f);
                    l.Paint(d.Vary(wood, 0.08f)).Quad(p - x, p + x, q + x, q - x, outside);
                    l.Paint(Dark(wood, 0.4f)).Quad(p - x, p + x, q + x, q - x, -outside);
                    l.Paint(band, Metal);
                    foreach (float at in new[] { -w * 0.5f + 0.035f, -0.17f, 0.17f, w * 0.5f - 0.035f })
                    {
                        Vector3 u = outside.normalized * 0.012f, half = V(0.035f, 0f, 0f), c = V(at, 0f, 0f);
                        l.Quad(c + p + u - half, c + p + u + half, c + q + u + half, c + q + u - half, outside);
                        if (Mathf.Abs(at) > 0.3f)
                        {
                            Vector3 end = V(at + Mathf.Sign(at) * 0.035f, 0f, 0f);
                            l.Triangle(end + p + u, end + q + u, end + V(0f, 0f, dep * 0.5f)).Triangle(end + p + u, end + V(0f, 0f, dep * 0.5f), end + q + u);
                        }
                    }
                }
                l.Paint(band, Metal).Box(V(0f, 0.015f, dep - 0.002f), V(w, 0.05f, 0.03f));
                l.Paint(d.Colors.Gold, Metal).Block(V(0f, -0.03f, dep + 0.022f), V(0.13f, 0.16f, 0.035f), 0.01f);
                l.Paint(d.Colors.Soot).Box(V(0f, -0.04f, dep + 0.041f), V(0.02f, 0.045f, 0.004f));
                if (ornate)
                    Gem(l, V(0f, 0.26f, dep * 0.6f), 0.09f, d.Colors.Curse);
            });
            d.Block(V(0f, 0.35f, 0f), V(0.97f, 0.7f, 0.62f));
        }

        private static void BarrelProp(PropDesign d)
        {
            Color wood = d.Vary(d.Colors.Wood);
            switch (d.Variant)
            {
                case 1:   // open, with rain water
                    Barrel(d, Vector3.zero, 0.31f, 0.86f, wood, d.Colors.Iron, true);
                    d.Into.Paint(d.Colors.Water, Glossy);
                    Disc(d.Into, V(0f, 0.8f, 0f), 0.255f, 12);
                    break;
                case 2:   // apples
                    Barrel(d, Vector3.zero, 0.31f, 0.82f, wood, d.Colors.Iron, true);
                    for (int i = 0; i < 9; i++)
                        d.Into.Paint(d.Vary(i % 3 == 0 ? new Color(0.5f, 0.62f, 0.2f) : new Color(0.72f, 0.16f, 0.12f)), Glossy).Ball(Round(i * 47f, i < 6 ? 0.17f : 0.06f, i < 6 ? 0.8f : 0.85f), Vector3.one * 0.062f, 7, 4);
                    break;
                case 3:   // a lid with a stone on it
                    Barrel(d, Vector3.zero, 0.31f, 0.88f, wood, d.Colors.Rust);
                    d.Into.Paint(d.Vary(d.Colors.PaleWood)).Box(V(0f, 0.895f, 0f), V(0.46f, 0.025f, 0.16f), V(0f, 30f, 0f));
                    d.Into.Paint(d.Colors.Stone).Rock(V(0.02f, 0.95f, 0f), V(0.16f, 0.1f, 0.13f), 3);
                    break;
                default:
                    Barrel(d, Vector3.zero, 0.31f, 0.9f, wood, d.Colors.Iron);
                    break;
            }
            d.Block(0.6f, 0.9f, 0.6f);
        }

        private static void CrateProp(PropDesign d)
        {
            Color wood = d.Vary(d.Colors.Wood);
            switch (d.Variant)
            {
                case 1:   // with a smaller one on top
                    Crate(d, Vector3.zero, 0.84f, 0.62f, 0.84f, wood);
                    Crate(d, V(0.06f, 0.62f, -0.05f), 0.46f, 0.33f, 0.42f, d.Vary(d.Colors.PaleWood), 18f);
                    break;
                case 2:   // open, straw and bottles in it
                    Crate(d, Vector3.zero, 0.84f, 0.6f, 0.84f, wood);
                    d.Into.Paint(d.Colors.Straw).Box(V(0f, 0.6f, 0f), V(0.62f, 0.03f, 0.62f));
                    for (int i = 0; i < 6; i++)
                        Bottle(d, V(-0.2f + (i % 3) * 0.2f, 0.56f, -0.13f + (i / 3) * 0.26f), 0.27f, d.Pick(d.Colors.Glass, new Color(0.18f, 0.32f, 0.18f), new Color(0.36f, 0.16f, 0.14f)));
                    for (int i = 0; i < 16; i++)
                        d.Into.Paint(d.Vary(d.Colors.Straw)).Box(V(d.Dice.Between(-0.34f, 0.34f), 0.625f, d.Dice.Between(-0.34f, 0.34f)), V(0.008f, 0.01f, 0.17f), V(d.Dice.Between(-20f, 20f), d.Dice.Between(0f, 180f), 0f));
                    break;
                case 3:   // marked and roped
                    Crate(d, Vector3.zero, 0.8f, 0.78f, 0.8f, wood);
                    d.Into.Paint(d.Colors.Ink);
                    Emblem(d, V(0f, 0.4f, 0.4f), 0.3f, d.Dice.Between(0, 6), 0.01f);
                    d.Into.Paint(d.Colors.Rope).Box(V(0.02f, 0.4f, 0f), V(0.035f, 0.81f, 0.83f)).Box(V(0f, 0.4f, -0.02f), V(0.83f, 0.81f, 0.035f));
                    break;
                default:
                    Crate(d, Vector3.zero, 0.84f, 0.8f, 0.84f, wood);
                    break;
            }
            d.Block(0.84f, 0.8f, 0.84f);
        }

        private static void Sacks(PropDesign d)
        {
            Color a = d.Vary(d.Colors.Linen), b = d.Vary(d.Colors.Rope), c = d.Vary(Mix(d.Colors.Linen, d.Colors.Straw, 0.5f));
            bool open = d.Variant == 1 || d.Variant == 3;
            Sack(d, V(-0.22f, 0f, -0.08f), 0.46f, 0.62f, a, 20f);
            Sack(d, V(0.22f, 0f, 0.0f), 0.44f, open ? 0.5f : 0.58f, b, -15f, open);
            if (open)
            {   // grain, or something greener
                Color grain = d.Variant == 1 ? d.Colors.Straw : d.Colors.Moss;
                d.Into.Paint(grain).Ball(V(0.22f, 0.36f, 0f), V(0.17f, 0.09f, 0.17f), 8, 3, 0f);
                for (int i = 0; i < 12; i++)
                    d.Into.Paint(d.Vary(grain)).Box(V(d.Dice.Between(0.08f, 0.44f), 0.006f, d.Dice.Between(0.2f, 0.36f)), V(0.014f, 0.01f, 0.01f), V(0f, i * 40f, 0f));
            }
            if (d.Variant >= 2)
            {
                d.Into.Push(V(-0.02f, 0.66f, -0.1f), V(0f, 25f, 84f));
                Sack(d, V(0f, -0.3f, 0f), 0.38f, 0.56f, c, 0f);
                d.Into.Pop();
            }
            else
                Sack(d, V(-0.02f, 0f, 0.24f), 0.34f, 0.4f, c, 60f);
            d.Block(0.86f, 0.6f, 0.66f);
        }

        private static void Urn(PropDesign d)
        {
            PropMesh m = d.Into;
            Color clay = d.Pick(d.Colors.Clay, d.Colors.Stone, d.Colors.DarkClay, d.Colors.Glaze), band = d.Pick(d.Colors.Trim, Dark(clay, 0.6f), d.Colors.Ink);
            switch (d.Variant)
            {
                case 1:   // tall, with ears
                    m.Paint(clay, Glossy).Turn(Vector3.zero, 10, 0.13f, 0f, 0.15f, 0.04f, 0.09f, 0.09f, 0.21f, 0.42f, 0.22f, 0.54f, 0.13f, 0.72f, 0.1f, 0.8f, 0.15f, 0.9f, 0.12f, 0.9f, 0.08f, 0.82f);
                    m.Paint(band, Glossy).Turn(V(0f, 0.47f, 0f), 10, 0.219f, 0f, 0.226f, 0.05f);
                    for (int s = -1; s <= 1; s += 2)
                        m.Paint(clay, Glossy).Path(new[] { V(s * 0.12f, 0.84f, 0f), V(s * 0.24f, 0.8f, 0f), V(s * 0.23f, 0.62f, 0f), V(s * 0.17f, 0.58f, 0f) }, 0.016f, null, 5);
                    break;
                case 2:   // squat, sealed with a cloth
                    m.Paint(clay).Turn(Vector3.zero, 10, 0.17f, 0f, 0.26f, 0.16f, 0.26f, 0.34f, 0.17f, 0.5f, 0.18f, 0.56f);
                    m.Paint(d.Colors.Linen).Turn(V(0f, 0.52f, 0f), 10, 0.21f, 0f, 0.19f, 0.06f, 0f, 0.09f);
                    m.Paint(d.Colors.Rope).Hoop(V(0f, 0.53f, 0f), 0.2f, 0.025f, 0.02f, 10);
                    m.Paint(band).Turn(V(0f, 0.22f, 0f), 10, 0.263f, 0f, 0.263f, 0.03f);
                    break;
                case 3:   // carved stone with a lid
                    m.Paint(d.Colors.PaleStone).Turn(Vector3.zero, 8, 0.19f, 0f, 0.19f, 0.07f, 0.1f, 0.12f, 0.12f, 0.2f, 0.24f, 0.38f, 0.24f, 0.58f, 0.2f, 0.64f);
                    m.Paint(d.Colors.Stone).Turn(V(0f, 0.64f, 0f), 8, 0.23f, 0f, 0.23f, 0.04f, 0.12f, 0.13f, 0.04f, 0.16f, 0.06f, 0.21f, 0f, 0.27f);
                    for (int i = 0; i < 8; i++)
                        m.Paint(d.Colors.DarkStone).Box(Round(i * 45f, 0.225f, 0.48f), V(0.05f, 0.14f, 0.02f), V(0f, i * 45f, 0f));
                    break;
                case 4:   // cracked, a piece is missing
                    m.Paint(clay).Turn(Vector3.zero, 10, 0.14f, 0f, 0.24f, 0.22f, 0.25f, 0.4f);
                    m.Paint(d.Colors.Soot).Turn(V(0f, 0.36f, 0f), 10, 0.236f, 0f, 0.236f, 0.002f);
                    for (int i = 0; i < 7; i++)
                    {
                        float a = i * 36f, b = a + 36f, up = 0.4f + (i % 3) * 0.09f + 0.06f;
                        m.Paint(d.Vary(clay)).Sheet(Round(a + 18f, 0.25f, 0.4f), Round(b + 18f, 0.25f, 0.4f), Round(b + 18f, 0.215f, up), Round(a + 18f, 0.22f, up + 0.05f));
                    }
                    for (int i = 0; i < 4; i++)
                        m.Paint(d.Vary(clay)).Box(Round(200f + i * 30f, 0.26f, 0.012f), V(0.09f, 0.014f, 0.07f), V(6f, i * 50f, 4f));
                    break;
                default:
                    m.Paint(clay, Glossy).Turn(Vector3.zero, 10, 0.13f, 0f, 0.14f, 0.05f, 0.23f, 0.3f, 0.24f, 0.44f, 0.12f, 0.66f, 0.11f, 0.72f, 0.16f, 0.78f);
                    m.Paint(Dark(clay, 0.7f), Glossy).Turn(V(0f, 0.78f, 0f), 10, 0.17f, 0f, 0.16f, 0.03f, 0.05f, 0.08f, 0.03f, 0.1f, 0.05f, 0.14f, 0f, 0.16f);
                    m.Paint(band, Glossy).Turn(V(0f, 0.33f, 0f), 10, 0.234f, 0f, 0.242f, 0.035f).Turn(V(0f, 0.4f, 0f), 10, 0.243f, 0f, 0.243f, 0.02f);
                    break;
            }
            d.Block(0.48f, 0.84f, 0.48f);
        }

        // ------------------------------------------------------------------ light

        /// <summary>A torch on a wall: the wall behind it at z = -0.11, the pivot at its middle.</summary>
        private static void Torch(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Colors.Iron, Metal);
            Vector3 fire;
            if (d.Variant == 1)
            {   // a little cage of iron
                m.Block(V(0f, 0f, -0.09f), V(0.12f, 0.34f, 0.04f), 0.012f).Rod(V(0f, -0.08f, -0.08f), V(0f, 0.02f, 0.08f), 0.016f, null, 5);
                m.Turn(V(0f, 0.02f, 0.08f), 8, 0.03f, 0f, 0.075f, 0.05f, 0.085f, 0.07f);
                for (int i = 0; i < 6; i++)
                    m.Rod(Round(i * 60f, 0.08f, 0.08f) + V(0f, 0f, 0.08f), Round(i * 60f, 0.1f, 0.24f) + V(0f, 0f, 0.08f), 0.007f, null, 4);
                m.Hoop(V(0f, 0.23f, 0.08f), 0.108f, 0.016f, 0.01f, 8);
                fire = V(0f, 0.09f, 0.08f);
            }
            else
            {
                m.Block(V(0f, 0f, -0.09f), V(0.13f, 0.28f, 0.04f), 0.012f);
                m.Hoop(V(0f, 0.07f, 0.03f), 0.045f, 0.03f, 0.014f, 8).Box(V(0f, 0.085f, -0.04f), V(0.03f, 0.03f, 0.1f)).Box(V(0f, -0.09f, -0.04f), V(0.025f, 0.03f, 0.08f));
                m.Paint(d.Vary(d.Colors.Wood)).Rod(V(0f, -0.26f, -0.03f), V(0f, 0.2f, 0.07f), 0.022f, 0.032f, 6);
                m.Paint(d.Colors.Leather).Rod(V(0f, 0.17f, 0.063f), V(0f, 0.28f, 0.087f), 0.044f, 0.05f, 7);
                m.Paint(d.Colors.Iron, Metal).Rod(V(0f, 0.17f, 0.063f), V(0f, 0.19f, 0.067f), 0.05f, null, 7);
                if (d.Variant == 2)
                    Skull(d, V(0f, 0.02f, 0.045f), V(-10f, 0f, 0f), 0.7f);
                fire = V(0f, 0.27f, 0.085f);
            }
            PropPart flame = Fire(d, fire, 0.32f, 3);
            d.Burns(fire + V(0f, 0.14f, 0.17f), 1f, 0f, flame);
        }

        private static void Brazier(PropDesign d)
        {
            PropMesh m = d.Into;
            float rim;
            if (d.Variant == 1)
            {   // a stone bowl on a foot
                m.Paint(d.Colors.DarkStone).Turn(Vector3.zero, 8, 0.34f, 0f, 0.34f, 0.08f, 0.2f, 0.16f, 0.14f, 0.3f, 0.14f, 0.52f, 0.24f, 0.64f);
                m.Paint(d.Colors.Stone).Turn(V(0f, 0.64f, 0f), 8, 0.24f, 0f, 0.4f, 0.18f, 0.4f, 0.24f, 0.33f, 0.24f, 0.3f, 0.17f);
                rim = 0.86f;
            }
            else
            {
                m.Paint(d.Colors.Iron, Metal);
                for (int i = 0; i < 3; i++)
                {
                    Vector3 foot = Round(i * 120f, 0.36f), knee = Round(i * 120f, 0.13f, 0.45f), hip = Round(i * 120f, 0.24f, 0.86f);
                    m.Path(new[] { foot, knee, hip }, 0.026f, 0.022f, 5).Ball(foot + V(0f, 0.03f, 0f), Vector3.one * 0.045f, 6, 3);
                }
                Ring(m, V(0f, 0.45f, 0f), 0.13f, 0.03f, default, 9);
                if (d.Variant == 2)
                {   // a basket of iron strips
                    m.Turn(V(0f, 0.84f, 0f), 8, 0.18f, 0f, 0.25f, 0.05f);
                    for (int i = 0; i < 8; i++)
                        m.Rod(Round(i * 45f, 0.24f, 0.88f), Round(i * 45f, 0.35f, 1.16f), 0.012f, null, 4);
                    m.Hoop(V(0f, 1.02f, 0f), 0.31f, 0.025f, 0.014f, 12).Hoop(V(0f, 1.14f, 0f), 0.36f, 0.03f, 0.016f, 12);
                    rim = 1.0f;
                }
                else
                {
                    m.Turn(V(0f, 0.8f, 0f), 10, 0.14f, 0f, 0.3f, 0.1f, 0.37f, 0.2f, 0.4f, 0.22f, 0.36f, 0.24f, 0.28f, 0.16f);
                    rim = 1.0f;
                }
            }
            m.Shine(d.Colors.Ember, 2.2f).Turn(V(0f, rim - 0.05f, 0f), 8, 0.27f, 0f, 0.2f, 0.05f);
            for (int i = 0; i < 7; i++)
                m.Paint(i % 2 == 0 ? d.Colors.Soot : d.Colors.Bark).Rock(Round(i * 51f, 0.16f, rim + 0.02f), Vector3.one * 0.12f, i);
            PropPart flame = Fire(d, V(0f, rim, 0f), 0.46f, 4);
            d.Burns(V(0f, rim + 0.4f, 0f), 1.3f, 0f, flame);
            d.Block(0.74f, 1.1f, 0.74f);
        }

        private static void Candles(PropDesign d)
        {
            if (d.Variant == 3)
            {   // on a skull
                Skull(d, V(0f, 0f, 0f), V(0f, d.Dice.Between(-30f, 30f), 0f), 1.15f);
                Candle(d, V(0f, 0.2f, -0.02f), 0.12f, 0.03f);
                Candle(d, V(0.17f, 0f, 0.05f), 0.1f, 0.028f);
            }
            else if (d.Variant == 4)
                Candlestick(d, Vector3.zero, 0.28f, 3);
            else
            {
                int count = 3 + d.Variant * 2;
                d.Into.Paint(d.Vary(d.Colors.Wax, 0.05f), Glossy);
                Blot(d, V(0f, 0.004f, 0f), 0.1f + d.Variant * 0.03f, 10);
                for (int i = 0; i < count; i++)
                    Candle(d, Round(i * 137f, 0.05f + 0.035f * Mathf.Sqrt(i) * 1.6f), d.Dice.Between(0.09f, 0.3f), d.Dice.Between(0.022f, 0.034f), !d.Dice.Chance(0.15f) || i == 0);
            }
            d.Burns(V(0f, 0.5f, 0f), 0.5f, 0f);
        }
    }
}
