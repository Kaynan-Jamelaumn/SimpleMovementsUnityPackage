using UnityEngine;

namespace ProceduralDungeon
{
    // Sunken temples, frozen depths and the volcano's forge.
    public static partial class PropModels
    {
        private static void Water()
        {
            string g = "Sea";
            Add(DungeonPrimitive.SeaShells, "Shells", g, 4, Lies(1.1f, 1.1f, 0.3f), SeaShells);
            Add(DungeonPrimitive.CoralReef, "Coral", g, 4, Stands(1.4f, 1.2f, 1.3f), CoralReef);
            Add(DungeonPrimitive.Seaweed, "Seaweed", g, 3, Stands(0.72f, 0.72f, 1.6f), Seaweed);
            Add(DungeonPrimitive.GiantClam, "Giant Clam", g, 2, Stands(1.16f, 1.02f, 0.94f), GiantClam);
            Add(DungeonPrimitive.Amphorae, "Amphorae", g, 4, Stands(1.34f, 1.06f, 1.04f), Amphorae);
            Add(DungeonPrimitive.Anchor, "Anchor", g, 2, new PropBox(-0.8f, 0.7f, 0f, 1.86f, -0.68f, 0.36f, PropBody.Solid), Anchor);
            Add(DungeonPrimitive.WallFountain, "Wall Fountain", g, 3, OnWall(1.3f, 0f, 2.3f, 0.06f, 0.72f), WallFountain);
            Add(DungeonPrimitive.Rowboat, "Rowing Boat", g, 3, Stands(1.5f, 3.1f, 1.0f), Rowboat);
            Add(DungeonPrimitive.FishingNet, "Fishing Net", g, 2, OnWall(1.9f, 0.55f, 2.3f, 0.05f, 0.24f), FishingNet);

            g = "Ice";
            Add(DungeonPrimitive.IceSpikes, "Ice Crystals", g, 4, Stands(1.2f, 0.9f, 1.4f), IceSpikes);
            Add(DungeonPrimitive.Icicles, "Icicles", g, 4, Hangs(1.4f, 0.8f, 2.2f, 5f), Icicles, true);
            Add(DungeonPrimitive.FrozenFigure, "Frozen in Ice", g, 4, new PropBox(-0.7f, 0.68f, 0f, 2.2f, -0.75f, 0.52f, PropBody.Solid), FrozenFigure);
            Add(DungeonPrimitive.SnowHeap, "Snow", g, 3, Lies(1.74f, 1.54f, 1.2f), SnowHeap);
            Add(DungeonPrimitive.Sled, "Sled", g, 3, Stands(0.96f, 2.1f, 1.02f), Sled);
            Add(DungeonPrimitive.DryingRack, "Drying Rack", g, 2, Stands(1.8f, 0.86f, 1.76f), DryingRack);
            Add(DungeonPrimitive.IceBlocks, "Blocks of Ice", g, 3, Stands(1.4f, 1.16f, 1.02f), IceBlocks);

            g = "Forge";
            Add(DungeonPrimitive.Furnace, "Furnace", g, 2, Stands(2.1f, 1.56f, 3.0f), Furnace);
            Add(DungeonPrimitive.Bellows, "Bellows", g, 2, Stands(0.96f, 1.84f, 1.16f), Bellows);
            Add(DungeonPrimitive.QuenchTrough, "Quenching Trough", g, 2, Stands(0.8f, 1.7f, 1.1f), QuenchTrough);
            Add(DungeonPrimitive.IngotStack, "Ingots", g, 5, Stands(0.96f, 0.72f, 0.58f), IngotStack);
            Add(DungeonPrimitive.CoalHeap, "Coal", g, 3, Stands(1.28f, 1.3f, 1.04f), CoalHeap);
            Add(DungeonPrimitive.Crucible, "Crucible", g, 2, Stands(1.36f, 1.1f, 1.62f), Crucible);
            Add(DungeonPrimitive.HangingHooks, "Chains and Hooks", g, 3, Hangs(1.2f, 0.4f, 1.86f, 5f), HangingHooks, true);
            Add(DungeonPrimitive.ToolRack, "Tools on the Wall", g, 3, OnWall(1.5f, 0.95f, 2.15f, 0.06f, 0.16f), ToolRack);
            Add(DungeonPrimitive.Obsidian, "Obsidian", g, 4, Stands(1.36f, 1.1f, 1.5f), Obsidian);
            Add(DungeonPrimitive.Gears, "Gearwheels", g, 3, Stands(1.3f, 1.0f, 1.0f), Gears);
        }

        // ------------------------------------------------------------------ the sea

        /// <summary>A shell that opens towards +z, lying on its hinge.</summary>
        private static void Scallop(PropDesign d, Vector3 at, Vector3 euler, float size, Color color)
        {
            PropMesh m = d.Into.Push(at, euler, size);
            for (int i = 0; i < 7; i++)
            {
                float a = -54f + i * 18f, b = a + 9f;
                m.Paint(i % 2 == 0 ? color : Dark(color, 0.8f));
                m.Quad(V(0f, 0f, 0f), Round(a - 9f, 0.5f, 0.1f), Round(b, 0.52f, 0.05f), V(0.002f, 0.02f, 0f), Vector3.up);
                m.Triangle(V(0f, 0.03f, 0f), Round(a - 9f, 0.48f, 0.1f), Round(b, 0.5f, 0.07f)).Triangle(V(0f, 0.0f, 0f), Round(b, 0.5f, 0.05f), Round(a - 9f, 0.48f, 0.08f));
            }
            m.Paint(Dark(color, 0.7f)).Box(V(0f, 0.02f, -0.03f), V(0.2f, 0.05f, 0.07f)).Pop();
        }

        private static void Starfish(PropDesign d, Vector3 at, float size, Color color)
        {
            d.Thing("starfish", () =>
            {
                PropMesh m = d.Into.Push(at, V(-90f, d.Dice.Between(0f, 72f), 0f)).Paint(color);
                Star(m, Vector3.zero, size, size * 0.24f);
                m.Paint(Light(color, 0.3f)).Ball(V(0f, 0f, size * 0.12f), Vector3.one * size * 0.14f, 6, 3).Pop();
            });
        }

        private static void SeaShells(PropDesign d)
        {
            PropMesh m = d.Into;
            Color sand = Mix(d.Colors.Straw, d.Colors.Linen, 0.5f);
            m.Paint(d.Vary(sand, 0.06f)).Rock(V(0f, 0f, 0f), V(1.0f, 0.14f, 0.96f), d.Variant, default, 0.12f);
            Color[] shades = { d.Colors.Linen, d.Colors.Coral, Mix(d.Colors.Coral, d.Colors.Linen, 0.6f), Mix(d.Colors.OtherCloth, d.Colors.Linen, 0.6f) };
            for (int i = 0; i < 7; i++)
            {
                Vector3 p = Round(i * 137.5f + 20f, 0.36f * Mathf.Sqrt((i + 0.5f) / 7f), 0.06f);
                switch ((i + d.Variant) % 4)
                {
                    case 0: d.Thing("shell", () => Scallop(d, p, V(-14f, i * 70f, 0f), 0.3f, shades[i % 4])); break;
                    case 1: Starfish(d, p + V(0f, 0.012f, 0f), 0.11f, d.Pick(d.Colors.Coral, d.Colors.Clay, d.Colors.OtherFlower)); break;
                    case 2:   // a snail's house
                        d.Thing("shell", () => m.Paint(d.Vary(shades[(i + 1) % 4])).Push(p + V(0f, 0.03f, 0f), V(78f, i * 60f, 0f)).Turn(Vector3.zero, 7, 0.02f, 0f, 0.07f, 0.03f, 0.055f, 0.07f, 0.062f, 0.075f, 0.036f, 0.12f, 0.042f, 0.125f, 0.0f, 0.21f).Pop());
                        break;
                    default:
                        m.Paint(d.Vary(d.Colors.Rock)).Ball(p, V(0.06f, 0.035f, 0.045f), 6, 3);
                        break;
                }
            }
            if (d.Variant == 2)
                d.Thing("pearl", () => m.Paint(Light(d.Colors.Linen, 0.4f), Glossy).Ball(V(0.05f, 0.09f, 0.1f), Vector3.one * 0.03f, 7, 5));
        }

        private static void CoralReef(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(d.Colors.DarkRock)).Rock(V(0f, 0.06f, 0f), V(1.2f, 0.42f, 1.0f), d.Variant);
            Color[] shades = { d.Colors.Coral, Mix(d.Colors.Coral, d.Colors.OtherFlower, 0.6f), Mix(d.Colors.Coral, d.Colors.OtherCloth, 0.55f), Mix(d.Colors.Coral, d.Colors.Linen, 0.6f) };
            void Branch(Vector3 from, Vector3 dir, float length, float radius, int depth, Color c)
            {
                Vector3 to = from + dir * length;
                m.Paint(c).Rod(from, to, radius, radius * 0.72f, 6);
                if (depth == 0)
                {
                    m.Paint(Light(c, 0.4f)).Ball(to, Vector3.one * radius * 0.9f, 6, 3);
                    return;
                }
                for (int i = 0; i < (depth > 1 ? 3 : 2); i++)
                    Branch(to, (dir + Round(i * (depth > 1 ? 120f : 180f) + d.Dice.Between(-30f, 30f), 0.62f)).normalized, length * 0.7f, radius * 0.72f, depth - 1, c);
            }
            Branch(V(-0.12f, 0.2f, -0.1f), Vector3.up, 0.36f, 0.055f, 2, shades[d.Variant % 4]);
            Branch(V(0.34f, 0.16f, 0.06f), V(0.2f, 1f, 0.1f).normalized, 0.24f, 0.042f, 2, shades[(d.Variant + 1) % 4]);
            // Tubes, a brain coral, a fan.
            for (int i = 0; i < 5; i++)
                m.Paint(d.Vary(shades[(d.Variant + 2) % 4], 0.1f)).Turn(V(-0.42f, 0.1f, 0.22f) + Round(i * 72f, 0.08f), 7, 0.035f, 0f, 0.05f, 0.16f + 0.06f * (i % 3), 0.034f, 0.16f + 0.06f * (i % 3), 0.03f, 0.08f);
            m.Paint(shades[(d.Variant + 3) % 4]).Ball(V(0.22f, 0.22f, 0.32f), V(0.17f, 0.13f, 0.16f), 9, 5);
            m.Paint(Dark(shades[(d.Variant + 3) % 4], 0.75f));
            for (int i = 0; i < 4; i++)
                m.Push(V(0.22f, 0.22f, 0.32f), V(0f, i * 45f, 0f)).Path(new[] { V(-0.166f, 0.03f, 0f), V(-0.11f, 0.105f, 0f), V(0f, 0.136f, 0f), V(0.11f, 0.105f, 0f), V(0.166f, 0.03f, 0f) }, 0.009f, null, 3).Pop();
            Starfish(d, V(0.02f, 0.28f, 0.38f), 0.08f, d.Colors.OtherFlower);
            if (d.LightWasGiven)
                d.Shines(V(0f, 1f, 0.1f), d.Light, 0.5f, 4f);
            d.Block(0.9f, 0.7f, 0.76f);
        }

        private static void Seaweed(PropDesign d)
        {
            PropMesh m = d.Into;
            Color green = d.Variant == 0 ? d.Colors.DarkLeaf : d.Variant == 1 ? Mix(d.Colors.DarkLeaf, d.Colors.Clay, 0.4f) : Mix(d.Colors.Leaf, d.Colors.Glass, 0.4f);
            m.Paint(Mix(d.Colors.Straw, d.Colors.Linen, 0.5f)).Rock(V(0f, 0f, 0f), V(0.7f, 0.1f, 0.7f), 1);
            for (int i = 0; i < 9; i++)
            {
                Vector3 foot = Round(i * 137.5f, 0.28f * Mathf.Sqrt(i / 9f));
                float h = d.Dice.Between(0.8f, 1.72f) * (1f - i * 0.03f), w = d.Dice.Between(0.06f, 0.1f), turn = i * 50f;
                Vector3 P(float t, float side) => foot + V(0f, t * h, 0f) + Quaternion.Euler(0f, turn + t * 80f, 0f) * V(side * w * Mathf.Sin(Mathf.Clamp01(t * 1.06f + 0.1f) * Mathf.PI * 0.95f), 0f, Mathf.Sin(t * 7f + i) * 0.09f * t);
                void Blade()
                {
                    m.Paint(d.Vary(green, 0.16f));
                    for (int k = 0; k < 6; k++)
                        m.Sheet(P(k / 6f, -0.5f), P(k / 6f, 0.5f), P((k + 1) / 6f, 0.5f), P((k + 1) / 6f, -0.5f));
                }
                if (i % 2 == 0)
                    Plant(d, "ingredient:deepsea_kelp", Blade);
                else
                    Blade();
            }
            Stones(d, Vector3.zero, 0.3f, 5, 0.06f, 0.14f, d.Colors.Rock);
        }

        private static void GiantClam(PropDesign d)
        {
            PropMesh m = d.Into;
            Color shell = d.Vary(Mix(d.Colors.Linen, d.Variant == 0 ? d.Colors.OtherCloth : d.Colors.Coral, 0.25f)), flesh = d.Variant == 0 ? Mix(d.Colors.Coral, d.Colors.OtherCloth, 0.5f) : d.Colors.Coral, glow = d.LightOr(new Color(1f, 0.94f, 0.85f));
            void Half(float y, float open, bool upper)
            {
                m.Push(V(0f, y, -0.4f), V(open, 0f, 0f));
                const int ribs = 11;
                Vector3 P(int i, float r, float lift) { float a = Mathf.Lerp(-76f, 76f, i / (float)ribs); return V(Mathf.Sin(a * Mathf.Deg2Rad) * r * 0.62f, (upper ? 1f : -1f) * lift, 0.02f + Mathf.Cos(a * Mathf.Deg2Rad) * r * 0.86f); }
                for (int i = 0; i < ribs; i++)
                {
                    float r0 = i % 2 == 0 ? 1f : 0.88f, r1 = i % 2 == 0 ? 0.88f : 1f;
                    Vector3 hinge = V(0f, 0f, 0f), a = P(i, r0 * 0.6f, 0.2f), b = P(i + 1, r1 * 0.6f, 0.2f), c = P(i, r0, 0.06f), e = P(i + 1, r1, 0.06f);
                    m.Paint(i % 2 == 0 ? shell : Dark(shell, 0.86f));
                    Vector3 outside = upper ? Vector3.up : Vector3.down;
                    m.Quad(a, b, e, c, outside).Quad(hinge, a, b, hinge, outside);
                    m.Paint(Light(flesh, 0.1f));
                    m.Quad(a * 0.94f, b * 0.94f, e * 0.97f, c * 0.97f, -outside).Quad(hinge, a * 0.94f, b * 0.94f, hinge, -outside);
                }
                m.Pop();
            }
            Half(0.22f, 0f, false);
            Half(0.26f, -42f, true);
            m.Paint(flesh).Ball(V(0f, 0.2f, 0.0f), V(0.36f, 0.1f, 0.3f), 10, 4);
            d.Thing("great_pearl", () => m.Shine(glow, 1.3f).Ball(V(0f, 0.36f, 0.1f), Vector3.one * 0.115f, 10, 7));
            m.Paint(Mix(d.Colors.Straw, d.Colors.Linen, 0.5f)).Rock(V(0f, 0.0f, 0f), V(1.0f, 0.2f, 0.9f), 2);
            d.Shines(V(0f, 0.6f, 0.4f), glow, 0.6f, 4.5f);
            d.Block(0.94f, 0.6f, 0.8f);
        }

        private static void Amphorae(PropDesign d)
        {
            Color clay = d.Vary(d.Colors.Clay), dark = d.Vary(d.Colors.DarkClay);
            Amphora(d, V(-0.3f, 0f, -0.1f), 0.98f, clay, V(0f, 20f, 3f));
            Amphora(d, V(0.12f, 0f, -0.2f), 0.86f, dark, V(-4f, 60f, 0f));
            if (d.Variant % 2 == 0)
                Amphora(d, V(0.46f, 0.14f, 0.02f), 0.8f, d.Vary(clay), V(84f, -64f, 0f), d.Variant == 2);
            else
                Amphora(d, V(0.44f, 0f, -0.02f), 0.72f, d.Vary(clay), V(0f, 0f, -6f), d.Variant == 3);
            PropMesh m = d.Into;
            for (int i = 0; i < 6; i++)
                m.Paint(d.Vary(clay, 0.14f)).Push(V(-0.1f + i * 0.09f, 0.02f, 0.26f + (i % 2) * 0.09f), V(d.Dice.Between(-30f, 30f), i * 60f, 90f)).Box(Vector3.zero, V(0.02f, 0.1f, 0.12f)).Pop();
            if (d.Variant > 1)
                Tuft(d, V(-0.5f, 0f, 0.2f), 6, 0.3f, 0.08f, d.Colors.DarkLeaf);
            d.Block(1.0f, 0.85f, 0.6f);
        }

        private static void Anchor(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Variant == 0 ? Mix(d.Colors.Iron, d.Colors.Rust, 0.6f) : d.Colors.Iron);
            m.Push(V(0f, 0.18f, -0.14f), V(-9f, 0f, 7f));
            m.Paint(iron, Metal).Rod(V(0f, 0.1f, 0f), V(0f, 1.44f, 0f), 0.06f, 0.05f, 7);
            Ring(m, V(0f, 1.55f, 0f), 0.11f, 0.028f, V(90f, 0f, 0f), 10);
            m.Path(new[] { V(-0.62f, 0.52f, 0f), V(-0.5f, 0.24f, 0f), V(-0.26f, 0.06f, 0f), V(0f, 0f, 0f), V(0.26f, 0.06f, 0f), V(0.5f, 0.24f, 0f), V(0.62f, 0.52f, 0f) }, 0.065f, null, 6);
            for (int s = -1; s <= 1; s += 2)
                PlateAt(m, new[] { new Vector2(0f, 0.2f), new Vector2(0.13f, -0.08f), new Vector2(0f, -0.03f), new Vector2(-0.13f, -0.08f) }, V(s * 0.62f, 0.52f, 0f), 0.04f, V(0f, 0f, s * -24f));
            m.Paint(d.Colors.DarkWood).Rod(V(0f, 1.28f, -0.32f), V(0f, 1.28f, 0.32f), 0.045f, null, 6);
            m.Pop();
            Vector3[] way = { V(-0.12f, 1.62f, -0.36f), V(0.16f, 1.1f, 0.04f), V(0.24f, 0.4f, 0.16f), V(0.36f, 0.04f, 0.24f), V(0.1f, 0.04f, 0.3f), V(-0.3f, 0.04f, 0.2f) };
            m.Paint(Dark(iron, 0.85f), Metal);
            for (int i = 0; i + 1 < way.Length; i++)
                Chain(m, way[i], way[i + 1], 0.07f);
            if (d.Variant == 0)
            {
                Starfish(d, V(0.02f, 0.95f, 0.0f), 0.09f, d.Colors.Coral);
                Tuft(d, V(-0.36f, 0f, 0.1f), 7, 0.36f, 0.1f, d.Colors.DarkLeaf);
            }
            d.Block(V(0f, 0.7f, -0.1f), V(1.1f, 1.4f, 0.3f));
        }

        private static void WallFountain(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.PaleStone, 0.05f), water = Mix(d.Colors.Water, d.Colors.Ice, 0.45f);
            m.Paint(Dark(stone, 0.85f));
            PlateAt(m, Pointed(1.2f, 2.2f, 4), V(0f, 0f, 0f), 0.08f);
            m.Paint(stone);
            PlateAt(m, Pointed(0.94f, 1.9f, 4), V(0f, 0.12f, 0.03f), 0.06f);
            // The face.
            Vector3 c = V(0f, 1.36f, 0.09f);
            m.Paint(d.Vary(Light(stone, 0.05f)));
            if (d.Variant == 1)
            {   // a fish
                m.Ball(c, V(0.2f, 0.17f, 0.18f), 8, 6).Ball(c + V(0f, -0.06f, 0.12f), V(0.1f, 0.08f, 0.1f), 7, 4);
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(Dark(stone, 0.6f)).Ball(c + V(s * 0.12f, 0.07f, 0.12f), Vector3.one * 0.035f, 6, 4).Paint(stone).Quad(c + V(s * 0.16f, 0.06f, 0f), c + V(s * 0.42f, 0.2f, 0f), c + V(s * 0.42f, -0.14f, 0f), c + V(s * 0.16f, -0.08f, 0f), Vector3.forward);
            }
            else
            {   // a lion, or something with horns
                m.Ball(c, V(0.19f, 0.22f, 0.16f), 9, 6).Ball(c + V(0f, -0.07f, 0.12f), V(0.1f, 0.08f, 0.1f), 7, 4);
                for (int i = 0; i < 12; i++)
                    m.Paint(d.Vary(Dark(stone, 0.88f), 0.08f)).Push(c + V(0f, 0f, 0f), V(0f, 0f, i * 30f)).Post(V(0f, 0.16f, 0f), V(0.12f, d.Variant == 0 ? 0.17f : 0.07f, 0.09f), V(8f, 0f, 0f), new Vector2(0.3f, 0.5f)).Pop();
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Colors.Soot).Ball(c + V(s * 0.075f, 0.06f, 0.14f), Vector3.one * 0.024f, 6, 3);
                    m.Paint(Dark(stone, 0.8f)).Box(c + V(s * 0.08f, 0.1f, 0.15f), V(0.1f, 0.03f, 0.04f), V(0f, 0f, s * 14f));
                    if (d.Variant == 2)
                        m.Paint(Light(stone, 0.1f)).Path(new[] { c + V(s * 0.12f, 0.16f, 0.04f), c + V(s * 0.3f, 0.26f, 0.06f), c + V(s * 0.34f, 0.42f, 0.02f) }, 0.045f, 0.008f, 5);
                }
            }
            m.Paint(d.Colors.Soot).Ball(c + V(0f, -0.1f, 0.2f), V(0.05f, 0.03f, 0.03f), 6, 3);
            m.Shine(water, 1.1f).Path(new[] { c + V(0f, -0.1f, 0.2f), c + V(0f, -0.14f, 0.3f), c + V(0f, -0.36f, 0.36f), V(0f, 0.72f, 0.42f) }, 0.022f, 0.032f, 6);
            // The basin.
            m.Paint(stone);
            Loft(m, V(0f, 0f, 0f), 8, 0.2f, 0.17f, 0f, 0.2f, 0.16f, 0.14f, 0.1f, 0.18f, 0.18f, 0.16f, 0.36f, 0.2f, 0.52f, 0.33f, 0.62f, 0.32f, 0.54f, 0.34f, 0.76f, 0.33f, 0.44f, 0.26f, 0.76f, 0.33f, 0.4f, 0.22f, 0.66f, 0.33f);
            m.Shine(water, 0.55f);
            m.Push(V(0f, 0.72f, 0.33f)).Polygon(new[] { V(-0.42f, 0f, 0.1f), V(-0.2f, 0f, 0.24f), V(0.2f, 0f, 0.24f), V(0.42f, 0f, 0.1f), V(0.42f, 0f, -0.1f), V(0.2f, 0f, -0.24f), V(-0.2f, 0f, -0.24f), V(-0.42f, 0f, -0.1f) }, Vector3.up).Pop();
            m.Paint(Light(water, 0.6f), Glossy);
            Disc(m, V(0f, 0.726f, 0.42f), 0.08f, 7);
            d.Shines(V(0f, 1.0f, 0.7f), d.LightOr(d.Colors.Ice), 0.35f, 4f);
            d.Block(V(0f, 0.4f, 0.3f), V(1.04f, 0.8f, 0.66f));
        }

        private static void Rowboat(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            m.Push(V(0f, 0.04f, 0f), V(0f, 0f, d.Variant == 1 ? 14f : -5f));
            // The hull: ribs of a boat shape, three boards high.
            const int parts = 8;
            float[] high = { 0f, 0.16f, 0.34f, 0.52f }, wide = { 0.16f, 0.4f, 0.54f, 0.6f };
            Vector3 P(int i, int r, int side)
            {
                float t = i / (float)parts * 2f - 1f, narrow = Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(Mathf.Abs(t), 2.6f)));
                return V(side * (wide[r] * narrow + 0.012f), high[r] + 0.16f * t * t * (r / 3f) + (Mathf.Abs(t) > 0.99f ? high[r] * 0.2f : 0f), t * (1.24f + 0.09f * r));
            }
            for (int r = 0; r < 3; r++)
                for (int i = 0; i < parts; i++)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        if (d.Variant == 2 && r == 1 && i == 5 && s > 0)
                            continue;   // that is why it lies here
                        m.Paint(d.Vary(r == 2 ? Dark(wood, 0.85f) : wood, 0.1f));
                        Vector3 a = P(i, r, s), b = P(i + 1, r, s), c = P(i + 1, r + 1, s), e = P(i, r + 1, s), o = V(s, -0.3f, 0f);
                        m.Quad(a, b, c, e, o);
                        Vector3 In(Vector3 v) => V(v.x * 0.94f, v.y + 0.012f, v.z * 0.985f);
                        m.Quad(In(a), In(b), In(c), In(e), -o);
                    }
            for (int i = 0; i < parts; i++)
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(d.Colors.DarkWood).Rod(P(i, 3, s), P(i + 1, 3, s), 0.026f, null, 4);
            m.Paint(Dark(wood, 0.7f)).Box(V(0f, 0.02f, 0f), V(0.3f, 0.03f, 2.2f));
            for (int i = 0; i < 3; i++)
                m.Paint(d.Vary(d.Colors.PaleWood)).Box(V(0f, 0.36f + (i == 1 ? 0f : 0.03f), -0.68f + i * 0.66f), V(i == 1 ? 1.06f : 0.92f, 0.035f, 0.2f));
            for (int s = -1; s <= 1; s += 2)
            {   // the oars
                m.Push(V(s * 0.2f, 0.42f, 0.02f), V(90f, s * 5f, 0f));
                m.Paint(d.Colors.PaleWood).Rod(V(0f, -0.94f, 0f), V(0f, 0.66f, 0f), 0.018f, null, 6).Box(V(0f, 0.84f, 0f), V(0.13f, 0.42f, 0.02f));
                m.Pop();
            }
            if (d.Variant == 1)
                RopeCoil(d, V(0f, 0.1f, -1.0f), 0.13f, 3);
            m.Pop();
            Stones(d, Vector3.zero, 0.56f, 6, 0.06f, 0.14f, d.Colors.Rock);
            d.Block(1.1f, 0.62f, 2.7f);
        }

        private static void FishingNet(PropDesign d)
        {
            PropMesh m = d.Into;
            Color rope = d.Vary(d.Colors.Rope);
            Vector3 P(float x, float y) => V((x - 0.5f) * 1.7f * (1f - 0.12f * y), 2.2f - y * (0.95f + 0.45f * Mathf.Sin(x * Mathf.PI)) - 0.12f * Mathf.Sin(x * Mathf.PI) * (1f - y), 0.015f + 0.05f * y);
            m.Paint(rope);
            for (int i = 0; i <= 9; i++)
                for (int k = 0; k < 7; k++)
                {
                    if (i < 9)
                        m.Rod(P(i / 9f, k / 7f), P((i + 1) / 9f, (k + 1) / 7f), 0.004f, null, 3);
                    if (i > 0)
                        m.Rod(P(i / 9f, k / 7f), P((i - 1) / 9f, (k + 1) / 7f), 0.004f, null, 3);
                }
            for (int i = 0; i < 9; i++)
                m.Rod(P(i / 9f, 0f), P((i + 1) / 9f, 0f), 0.012f, null, 4).Rod(P(i / 9f, 1f), P((i + 1) / 9f, 1f), 0.009f, null, 4);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Colors.Iron, Metal).Rod(P(i / 3f, 0f) + V(0f, 0.01f, -0.04f), P(i / 3f, 0f) + V(0f, 0.03f, 0.04f), 0.012f, null, 5);
            for (int i = 0; i < 5; i++)
                m.Paint(d.Vary(i % 2 == 0 ? d.Colors.Glass : d.Colors.Coral), Glossy).Ball(P(0.12f + i * 0.19f, 0.98f) + V(0f, -0.05f, 0.03f), Vector3.one * 0.06f, 7, 5);
            Star(m.Paint(d.Colors.Coral), P(0.34f, 0.5f) + V(0f, 0f, 0.02f), 0.09f, 0.018f);
            if (d.Variant == 1)
                for (int i = 0; i < 3; i++)
                    Fish(d, P(0.3f + i * 0.2f, 0.72f) + V(0f, 0f, 0.05f), V(0f, 0f, -70f + i * 30f), 0.26f);
        }

        /// <summary>A fish that looks along +x.</summary>
        private static void Fish(PropDesign d, Vector3 at, Vector3 euler, float length)
        {
            d.Thing("fish", () =>
            {
                Color skin = d.Vary(Mix(d.Colors.Silver, d.Colors.Water, 0.4f), 0.14f);
                PropMesh m = d.Into.Push(at, euler, length);
                m.Paint(skin, Glossy).Push(V(-0.32f, 0f, 0f), V(0f, 0f, -90f));
                Loft(m, Vector3.zero, 6, 0.05f, 0.02f, 0f, 0f, 0.15f, 0.06f, 0.3f, 0f, 0.13f, 0.06f, 0.55f, 0f, 0.03f, 0.03f, 0.78f, 0f);
                m.Pop();
                m.Paint(Dark(skin, 0.7f)).Sheet(V(-0.3f, 0f, 0f), V(-0.52f, 0.16f, 0f), V(-0.46f, 0f, 0f), V(-0.52f, -0.16f, 0f)).Sheet(V(-0.08f, 0.12f, 0f), V(-0.14f, 0.24f, 0f), V(0.08f, 0.2f, 0f), V(0.12f, 0.12f, 0f));
                m.Paint(d.Colors.Soot).Ball(V(0.33f, 0.04f, 0f), V(0.022f, 0.022f, 0.062f), 5, 3).Pop();
            });
        }

        // ------------------------------------------------------------------ ice

        private static Color IceColor(PropDesign d) => d.LightOr(d.Colors.Ice);

        private static void IceSpikes(PropDesign d)
        {
            Color ice = IceColor(d);
            d.Into.Paint(d.Colors.Snow).Rock(V(0f, 0.0f, 0f), V(1.0f, 0.24f, 0.8f), d.Variant);
            Crystals(d, V(0.02f, 0.02f, 0f), 6 + d.Variant, 1.24f, 0.13f, ice, 0.75f, 28f);
            Crystals(d, V(-0.34f, 0f, 0.16f), 3, 0.46f, 0.08f, Light(ice, 0.3f), 0.75f, 34f);
            d.Shines(V(0f, 1f, 0.2f), ice, 0.45f, 4.5f);
            d.Block(0.8f, 1f, 0.6f);
        }

        private static void Icicles(PropDesign d)
        {
            float ceiling = Mathf.Max(3f, d.Size), room = Mathf.Clamp(ceiling - 2.25f, 0.3f, 1.9f);
            PropMesh m = d.Into;
            Color ice = IceColor(d);
            m.Paint(d.Colors.Snow).Rock(V(0f, ceiling + 0.02f, 0f), V(1.34f, 0.16f, 0.7f), d.Variant);
            for (int i = 0; i < 13; i++)
            {
                float l = room * (i < 2 ? d.Dice.Between(0.8f, 1f) : d.Dice.Between(0.2f, 0.66f)), r = Mathf.Min(0.085f, l * 0.12f);
                Vector3 p = V(-0.56f + (i * 0.618f % 1f) * 1.12f, ceiling, d.Dice.Between(-0.22f, 0.22f));
                m.Paint(d.Vary(ice, 0.08f), Glossy).Path(new[] { p, p + V(0.01f, -l * 0.3f, 0f), p + V(0f, -l * 0.7f, 0.01f), p + V(0f, -l, 0f) }, r, 0.004f, 6);
            }
        }

        private static void FrozenFigure(PropDesign d)
        {
            PropMesh m = d.Into;
            Color ice = IceColor(d);
            m.Paint(d.Colors.Snow).Rock(V(0f, 0f, 0f), V(1.08f, 0.3f, 1.0f), d.Variant);
            Color cloth = Mix(d.Pick(d.Colors.Cloth, d.Colors.Leather, d.Colors.OtherCloth), ice, 0.45f);
            // Somebody, half out of the ice: the block stands behind and climbs over the legs.
            Pose pose = d.Variant == 0 ? Pose.Reaching : d.Variant == 1 ? Pose.Folded : d.Variant == 2 ? Pose.SwordDown : Pose.Weeping;
            Head head = d.Variant == 0 ? Head.Bare : d.Variant == 1 ? Head.Hood : d.Variant == 2 ? Head.Helmet : Head.Veil;
            Figure(d, V(0f, 0.08f, 0.1f), 0f, 0.94f, cloth, pose, head, d.Variant % 2 == 1);
            Spike(d, V(-0.02f, 0f, -0.3f), V(-5f, 20f, 0f), 2.14f, 0.34f, ice, 0.55f, 6);
            Spike(d, V(-0.34f, 0f, -0.12f), V(3f, 0f, 7f), 1.6f, 0.21f, d.Vary(ice), 0.55f, 6);
            Spike(d, V(0.35f, 0f, -0.1f), V(4f, 40f, -6f), 1.44f, 0.2f, d.Vary(ice), 0.55f, 6);
            Spike(d, V(-0.24f, 0f, 0.26f), V(-6f, 10f, 5f), 0.82f, 0.17f, d.Vary(ice), 0.55f, 6);
            Spike(d, V(0.22f, 0f, 0.3f), V(-8f, 70f, -5f), 0.66f, 0.18f, d.Vary(ice), 0.55f, 6);
            Spike(d, V(0.0f, 0f, 0.38f), V(-10f, 0f, 0f), 0.46f, 0.15f, d.Vary(ice), 0.55f, 6);
            d.Shines(V(0f, 1.4f, 0.7f), ice, 0.4f, 4.5f);
            d.Block(0.86f, 1.95f, 0.86f);
        }

        private static void SnowHeap(PropDesign d)
        {
            PropMesh m = d.Into;
            Color snow = d.Colors.Snow;
            m.Paint(snow);
            Loft(m, V(-0.1f, 0f, 0f), 11, 0.72f, 0.62f, 0f, 0f, 0.58f, 0.5f, 0.17f, 0f, 0.3f, 0.26f, 0.38f, -0.04f, 0.06f, 0.06f, 0.46f, -0.06f);
            m.Paint(d.Vary(snow, 0.03f));
            Loft(m, V(0.46f, 0f, 0.26f), 9, 0.4f, 0.36f, 0f, 0f, 0.3f, 0.26f, 0.13f, 0f, 0.1f, 0.1f, 0.24f, 0f, 0.02f, 0.02f, 0.26f, 0f);
            for (int i = 0; i < 7; i++)
                m.Paint(d.Vary(snow, 0.05f)).Rock(Round(i * 51f, d.Dice.Between(0.6f, 0.74f), 0.03f), Vector3.one * d.Dice.Between(0.07f, 0.16f), i);
            if (d.Variant == 1)
                Sword(d, V(-0.1f, 0.9f, 0.1f), V(170f, 20f, 12f), 0.72f);
            else if (d.Variant == 2)
            {   // a shovel
                m.Push(V(0.0f, 0.3f, 0.06f), V(-12f, 10f, -14f));
                m.Paint(d.Colors.PaleWood).Rod(V(0f, 0f, 0f), V(0f, 0.86f, 0f), 0.016f).Paint(d.Colors.Wood).Box(V(0f, -0.06f, 0f), V(0.24f, 0.28f, 0.02f)).Box(V(0f, 0.87f, 0f), V(0.14f, 0.03f, 0.03f)).Pop();
            }
        }

        private static void Sled(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Colors.DarkWood).Path(new[] { V(s * 0.33f, 0.04f, -0.94f), V(s * 0.33f, 0.035f, 0.62f), V(s * 0.33f, 0.14f, 0.86f), V(s * 0.31f, 0.36f, 0.98f), V(s * 0.28f, 0.44f, 0.9f) }, 0.032f, 0.022f, 5);
                for (int i = 0; i < 3; i++)
                    m.Rod(V(s * 0.33f, 0.05f, -0.76f + i * 0.56f), V(s * 0.3f, 0.3f, -0.76f + i * 0.56f), 0.022f, null, 4);
                m.Rod(V(s * 0.31f, 0.3f, -0.86f), V(s * 0.3f, 0.3f, 0.74f), 0.024f, null, 4).Rod(V(s * 0.3f, 0.28f, -0.84f), V(s * 0.29f, 0.94f, -0.98f), 0.022f, null, 4);
            }
            m.Rod(V(-0.29f, 0.93f, -0.98f), V(0.29f, 0.93f, -0.98f), 0.022f, null, 5);
            for (int i = 0; i < 6; i++)
                m.Paint(d.Vary(wood)).Box(V(0f, 0.335f, -0.74f + i * 0.28f), V(0.68f, 0.025f, 0.2f));
            m.Paint(d.Colors.Rope).Path(new[] { V(-0.28f, 0.42f, 0.9f), V(-0.12f, 0.24f, 1.0f), V(0.12f, 0.22f, 1.0f), V(0.28f, 0.42f, 0.9f) }, 0.01f, null, 4);
            if (d.Variant == 0)
            {   // furs and a crate
                Crate(d, V(0f, 0.35f, -0.4f), 0.5f, 0.36f, 0.46f, d.Colors.Wood);
                m.Paint(d.Colors.Leather).Block(V(0f, 0.42f, 0.2f), V(0.56f, 0.12f, 0.6f), 0.05f).Paint(Light(d.Colors.Leather, 0.25f)).Block(V(0.02f, 0.53f, 0.18f), V(0.5f, 0.1f, 0.5f), 0.05f, V(0f, 8f, 0f));
            }
            else if (d.Variant == 1)
            {   // firewood
                for (int i = 0; i < 9; i++)
                    m.Paint(d.Vary(d.Colors.Bark)).Push(V(-0.2f + (i % 3) * 0.2f, 0.42f + i / 3 * 0.13f, -0.1f), V(90f, 0f, 0f)).Turn(V(0f, -0.56f, 0f), 6, 0.07f, 0f, 0.07f, 1.1f).Paint(d.Colors.PaleWood).Turn(V(0f, 0.541f, 0f), 6, 0.06f, 0f, 0.06f, 0.004f).Pop();
                m.Paint(d.Colors.Rope);
                for (int k = 0; k < 2; k++)
                    m.Path(new[] { V(-0.32f, 0.34f, -0.4f + k * 0.6f), V(-0.31f, 0.7f, -0.4f + k * 0.6f), V(0.31f, 0.7f, -0.4f + k * 0.6f), V(0.32f, 0.34f, -0.4f + k * 0.6f) }, 0.012f, null, 4);
            }
            else
                m.Paint(d.Colors.Snow).Block(V(0.04f, 0.37f, 0.1f), V(0.54f, 0.07f, 1.0f), 0.03f);
            d.Block(0.76f, 0.7f, 1.86f);
        }

        private static void DryingRack(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.DarkWood);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(wood)).Rod(V(s * 0.8f, 0f, -0.34f), V(s * 0.72f, 1.7f, 0.03f), 0.032f, 0.026f, 5).Rod(V(s * 0.8f, 0f, 0.34f), V(s * 0.72f, 1.7f, -0.03f), 0.032f, 0.026f, 5);
            m.Paint(d.Vary(wood)).Rod(V(-0.86f, 1.6f, 0f), V(0.86f, 1.6f, 0f), 0.026f, null, 5).Rod(V(-0.8f, 0.98f, 0.14f), V(0.8f, 0.98f, 0.14f), 0.022f, null, 5);
            if (d.Variant == 0)
            {
                for (int i = 0; i < 6; i++)
                {
                    float x = -0.56f + i * 0.225f;
                    m.Paint(d.Colors.Rope).Rod(V(x, 1.6f, 0f), V(x, 1.47f, 0f), 0.004f, null, 3);
                    Fish(d, V(x, 1.29f, 0f), V(0f, 0f, 90f), 0.36f);
                }
                for (int i = 0; i < 4; i++)
                    Fish(d, V(-0.42f + i * 0.28f, 0.72f, 0.14f), V(0f, 0f, 90f), 0.32f);
            }
            else
            {   // a hide, stretched, and strips of meat
                d.Thing("hide", () => m.Paint(d.Colors.Leather).Cloth(4, 4, (x, y) => V(-0.36f + (x - 0.5f) * (0.62f + 0.12f * Mathf.Cos(y * 6.28f)), 1.54f - y * 1.0f, 0.02f + 0.02f * Mathf.Sin(x * 9f))));
                for (int i = 0; i < 5; i++)
                    d.Thing("dried_meat", () => m.Paint(d.Vary(d.Colors.Meat * 0.8f)).Cloth(1, 3, (x, y) => V(0.18f + i * 0.12f + (x - 0.5f) * 0.07f, 1.59f - y * (0.4f + 0.05f * (i % 3)), 0.02f * Mathf.Sin(y * 6f + i))));
            }
            d.Block(1.6f, 1.6f, 0.5f);
        }

        private static void IceBlocks(PropDesign d)
        {
            PropMesh m = d.Into;
            Color ice = d.Colors.Ice;
            void Cut(Vector3 at, float yaw, float s = 1f)
            {
                m.Paint(d.Vary(ice, 0.08f), Glossy).Block(at, V(0.54f, 0.4f, 0.42f) * s, 0.03f, V(0f, yaw, 0f));
                m.Paint(Light(ice, 0.5f), Glossy).Push(at, V(0f, yaw, 0f)).Box(V(-0.1f, 0.06f, 0.2125f * s), V(0.2f, 0.012f, 0.004f), V(0f, 0f, 40f)).Box(V(0.08f, -0.05f, 0.2125f * s), V(0.14f, 0.012f, 0.004f), V(0f, 0f, 40f)).Pop();
            }
            Cut(V(-0.3f, 0.2f, -0.14f), 4f);
            Cut(V(0.3f, 0.2f, -0.16f), -5f);
            Cut(V(0.02f, 0.2f, 0.3f), 12f);
            if (d.Variant != 2)
                Cut(V(-0.04f, 0.61f, -0.1f), 20f);
            else
                Cut(V(-0.28f, 0.61f, -0.12f), -8f);
            m.Paint(d.Colors.Snow).Rock(V(0f, 0f, 0f), V(1.3f, 0.08f, 1.1f), 3);
            if (d.Variant == 1)
            {   // the saw is still there
                m.Push(V(0.52f, 0.5f, 0.24f), V(-16f, 40f, -10f));
                m.Paint(d.Colors.Steel, Metal).Box(V(0f, 0f, 0f), V(0.12f, 0.8f, 0.008f)).Paint(d.Colors.Wood).Box(V(0f, 0.44f, 0f), V(0.24f, 0.05f, 0.04f)).Pop();
            }
            else if (d.Variant == 2)
            {   // something is frozen into one of them
                Fish(d, V(0.02f, 0.22f, 0.515f), V(0f, 12f, 8f), 0.3f);
            }
            d.Block(1.14f, 0.76f, 0.9f);
        }

        // ------------------------------------------------------------------ the forge

        private static void Furnace(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Variant == 0 ? d.Colors.DarkStone : Mix(d.Colors.Clay, d.Colors.DarkStone, 0.6f);
            // Rows of blocks around a mouth, a dome, a chimney.
            for (int row = 0; row < 5; row++)
                for (int i = 0; i < 6; i++)
                {
                    float w = 1.96f / 6f, x = -0.98f + w * (i + 0.5f) + (row % 2 == 0 ? 0f : 0.06f), y = 0.14f + row * 0.28f;
                    if (Mathf.Abs(x) < 0.46f && row < 3)
                        continue;
                    m.Paint(d.Vary(stone, 0.1f)).Block(V(Mathf.Clamp(x, -0.84f, 0.84f), y, 0.42f), V(w * 0.96f, 0.265f, 0.4f), 0.02f);
                }
            m.Paint(Dark(stone, 0.75f)).Box(V(0f, 0.7f, -0.2f), V(1.9f, 1.4f, 0.9f));
            m.Paint(Dark(stone, 0.4f)).Box(V(0f, 0.44f, 0.255f), V(0.98f, 0.86f, 0.02f));
            m.Paint(Light(stone, 0.05f)).Block(V(0f, 0.92f, 0.5f), V(1.1f, 0.2f, 0.36f), 0.03f);
            m.Shine(d.Colors.Lava, 2.2f).Rock(V(0f, 0.2f, 0.34f), V(0.8f, 0.34f, 0.24f), 3);
            m.Shine(d.Colors.Ember, 2.8f);
            for (int i = 0; i < 8; i++)
                m.Rock(V(-0.32f + i * 0.09f, 0.3f + (i % 3) * 0.03f, 0.42f), Vector3.one * 0.1f, i);
            Fire(d, V(0f, 0.28f, 0.36f), 0.36f, 3);
            m.Paint(d.Colors.Iron, Metal);
            for (int i = 0; i < 6; i++)
                m.Rod(V(-0.4f + i * 0.16f, 0.06f, 0.62f), V(-0.4f + i * 0.16f, 0.3f, 0.62f), 0.018f, null, 5);
            m.Box(V(0f, 0.32f, 0.62f), V(0.96f, 0.04f, 0.04f)).Box(V(0f, 0.07f, 0.62f), V(0.96f, 0.04f, 0.04f));
            m.Paint(d.Vary(stone));
            Loft(m, V(0f, 1.4f, -0.05f), 4, 1.34f, 0.9f, 0f, 0f, 0.62f, 0.5f, 0.6f, -0.06f, 0.48f, 0.42f, 0.7f, -0.08f, 0.44f, 0.4f, 1.56f, -0.1f);
            m.Paint(d.Colors.Iron, Metal).Box(V(0f, 1.42f, 0.2f), V(1.98f, 0.07f, 0.86f));
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Colors.Iron, Metal).Box(V(s * 0.72f, 0.7f, 0.625f), V(0.07f, 1.36f, 0.02f));
            if (d.Variant == 1)
            {   // a channel for the melt
                m.Paint(Dark(stone, 0.8f)).Box(V(0.68f, 0.24f, 0.66f), V(0.24f, 0.1f, 0.12f));
                m.Shine(d.Colors.Lava, 2.4f).Box(V(0.68f, 0.295f, 0.665f), V(0.12f, 0.02f, 0.1f)).Box(V(0.68f, 0.19f, 0.725f), V(0.1f, 0.2f, 0.02f));
            }
            d.Burns(V(0f, 0.6f, 1.0f), 1.4f);
            d.Block(V(0f, 0.72f, -0.02f), V(1.96f, 1.44f, 1.3f));
            d.Block(V(0f, 2.2f, -0.1f), V(0.96f, 1.5f, 0.9f));
        }

        private static void Bellows(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), leather = d.Vary(d.Colors.Leather);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Colors.DarkWood).Post(V(s * 0.4f, 0f, -0.26f), V(0.08f, 1.0f, 0.08f)).Post(V(s * 0.4f, 0f, 0.4f), V(0.08f, 0.5f, 0.08f)).Box(V(s * 0.4f, 0.1f, 0.06f), V(0.08f, 0.08f, 0.8f));
            }
            m.Paint(d.Colors.DarkWood).Box(V(0f, 0.98f, -0.26f), V(0.92f, 0.08f, 0.1f)).Box(V(0f, 0.5f, 0.4f), V(0.92f, 0.08f, 0.1f));
            Vector2[] board = { new Vector2(-0.08f, 0.62f), new Vector2(0.08f, 0.62f), new Vector2(0.36f, 0f), new Vector2(0.32f, -0.4f), new Vector2(0f, -0.52f), new Vector2(-0.32f, -0.4f), new Vector2(-0.36f, 0f) };
            float open = d.Variant == 0 ? 14f : 5f;
            for (int k = 0; k < 2; k++)
            {
                m.Push(V(0f, 0.6f, 0.16f), V(90f + (k == 0 ? open * 0.4f : -open), 0f, 0f));
                m.Paint(d.Vary(wood));
                PlateAt(m, board, V(0f, 0f, k == 0 ? 0.1f : -0.06f), 0.045f);
                m.Paint(d.Colors.Iron, Metal);
                PlateAt(m, Regular(8, 0.09f), V(0f, -0.1f, k == 0 ? 0.125f : -0.085f), 0.012f);
                m.Pop();
            }
            for (int i = 0; i < 4; i++)
            {   // the folds between them
                m.Push(V(0f, 0.6f, 0.16f), V(90f + open * 0.4f - (i + 0.5f) * open * 0.35f, 0f, 0f));
                m.Paint(i % 2 == 0 ? leather : Dark(leather, 0.75f));
                PlateAt(m, Scaled(board, i % 2 == 0 ? 0.98f : 0.88f, i % 2 == 0 ? 0.98f : 0.9f), V(0f, 0f, 0.075f - i * 0.035f), 0.03f);
                m.Pop();
            }
            m.Paint(d.Colors.Iron, Metal).Rod(V(0f, 0.6f, 0.76f), V(0f, 0.58f, 0.9f), 0.05f, 0.026f, 7);
            m.Paint(d.Colors.PaleWood).Rod(V(0f, 1.1f, 0.1f), V(0f, 1.0f, -0.86f), 0.028f, null, 6);
            m.Paint(d.Colors.Rope).Rod(V(0f, 1.07f, -0.2f), V(0f, 0.72f, -0.3f), 0.01f, null, 4);
            d.Block(V(0f, 0.55f, 0.06f), V(0.9f, 1.1f, 1.3f));
        }

        private static void QuenchTrough(PropDesign d)
        {
            PropMesh m = d.Into;
            bool stone = d.Variant == 1;
            Color body = stone ? d.Vary(d.Colors.Stone) : d.Vary(d.Colors.Wood);
            for (int s = -1; s <= 1; s += 2)
            {
                if (stone)
                    m.Paint(d.Vary(body, 0.06f)).Box(V(s * 0.29f, 0.32f, 0f), V(0.12f, 0.56f, 1.5f)).Box(V(0f, 0.32f, s * 0.7f), V(0.5f, 0.56f, 0.12f));
                else
                {
                    Boards(d, V(s * 0.3f, 0.34f, 0f), V(0.05f, 0.52f, 1.5f), 3, body, Side.Y);
                    Boards(d, V(0f, 0.34f, s * 0.72f), V(0.6f, 0.52f, 0.05f), 3, body, Side.Y);
                    m.Paint(d.Colors.Iron, Metal).Box(V(s * 0.33f, 0.34f, 0.46f), V(0.02f, 0.54f, 0.06f)).Box(V(s * 0.33f, 0.34f, -0.46f), V(0.02f, 0.54f, 0.06f));
                }
                m.Paint(d.Colors.DarkWood).Box(V(0f, 0.04f, s * 0.5f), V(0.72f, 0.08f, 0.12f));
            }
            m.Paint(Dark(body, 0.5f)).Box(V(0f, 0.1f, 0f), V(0.56f, 0.06f, 1.44f));
            m.Paint(Mix(d.Colors.Water, d.Colors.Soot, 0.35f), Glossy).Box(V(0f, 0.5f, 0f), V(0.5f, 0.02f, 1.38f));
            // A glowing blade hangs in it, steam above.
            m.Shine(d.Colors.Ember, 2.4f).Push(V(0.06f, 0.52f, 0.34f), V(-22f, 14f, 0f)).Box(V(0f, 0.16f, 0f), V(0.05f, 0.3f, 0.012f)).Paint(d.Colors.Iron, Metal).Box(V(0f, 0.38f, 0f), V(0.026f, 0.16f, 0.014f)).Pop();
            m.Paint(d.Colors.Iron, Metal).Path(new[] { V(0.3f, 0.62f, -0.36f), V(0.1f, 0.63f, -0.3f), V(-0.4f, 0.63f, -0.2f) }, 0.012f).Path(new[] { V(0.3f, 0.62f, -0.28f), V(0.1f, 0.64f, -0.33f), V(-0.4f, 0.63f, -0.34f) }, 0.012f);
            d.Shines(V(0.06f, 0.9f, 0.4f), d.LightOr(d.Colors.Ember), 0.35f, 3f);
            d.Block(0.7f, 0.62f, 1.56f);
        }

        private static void IngotStack(PropDesign d)
        {
            PropMesh m = d.Into;
            Color metal = new[] { d.Colors.Gold, d.Colors.Silver, d.Colors.Iron * 1.3f, d.Colors.Copper, d.Colors.Ember }[d.Variant % 5];
            bool hot = d.Variant == 4;
            m.Paint(d.Colors.DarkWood).Box(V(0f, 0.03f, -0.18f), V(0.86f, 0.06f, 0.1f)).Box(V(0f, 0.03f, 0.18f), V(0.86f, 0.06f, 0.1f));
            for (int layer = 0; layer < 4; layer++)
            {
                bool across = layer % 2 == 1;
                int count = across ? 4 : 3;
                for (int i = 0; i < count; i++)
                {
                    if (layer == 3 && i > 1)
                        continue;
                    void Bar()
                    {
                        if (hot && layer < 3)
                            m.Paint(d.Vary(d.Colors.Iron, 0.1f), Metal);
                        else if (hot)
                            m.Shine(metal, 2.2f);
                        else
                            m.Paint(d.Vary(metal, 0.07f), Metal);
                        Vector3 p = across ? V(-0.3f + i * 0.2f, 0.06f + layer * 0.105f, 0f) : V(0f, 0.06f + layer * 0.105f, -0.2f + i * 0.2f);
                        m.Post(p, across ? V(0.17f, 0.1f, 0.56f) : V(0.78f, 0.1f, 0.17f), V(0f, d.Dice.Between(-3f, 3f), 0f), across ? new Vector2(0.7f, 0.9f) : new Vector2(0.9f, 0.7f));
                    }
                    if (hot)
                        Bar();   // (nobody picks up a glowing one, nor those under it)
                    else
                        d.Thing(new[] { "gold_bar", "silver_bar", "iron_bar", "copper_bar" }[d.Variant % 5], Bar);
                }
            }
            if (hot)
                d.Shines(V(0f, 0.7f, 0f), d.LightOr(d.Colors.Ember), 0.4f, 3.5f);
            d.Block(0.8f, 0.48f, 0.6f);
        }

        private static void CoalHeap(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Colors.Soot).Rock(V(0f, 0.08f, 0f), V(1.0f, 0.5f, 0.88f), 2);
            for (int i = 0; i < 38; i++)
            {
                float t = i / 38f, size = d.Dice.Between(0.1f, 0.22f);
                Vector3 p = Round(i * 137.5f, 0.56f * Mathf.Sqrt(t), 0.36f * (1f - t * 0.95f));
                bool hot = d.Variant > 0 && i % 5 == 0;
                void Lump() => m.Rock(p, V(size * 1.1f, size, size), i, V(0f, i * 60f, 0f));
                if (hot)
                    m.Shine(d.Colors.Ember, 1.9f);
                else
                    m.Paint(d.Vary(d.Colors.Soot * 1.5f, 0.3f), Glossy);
                if (hot || i < 24)
                    Lump();
                else
                    d.Thing("coal", Lump);
            }
            if (d.Variant != 1)
            {
                m.Push(V(0.24f, 0.2f, 0.32f), V(-24f, 30f, -16f));
                m.Paint(d.Colors.PaleWood).Rod(V(0f, 0.12f, 0f), V(0f, 0.86f, 0f), 0.017f).Box(V(0f, 0.87f, 0f), V(0.13f, 0.03f, 0.03f)).Paint(d.Colors.Iron, Metal).Box(V(0f, 0f, 0f), V(0.2f, 0.28f, 0.016f)).Pop();
            }
            if (d.Variant > 0)
                d.Shines(V(0f, 0.8f, 0f), d.LightOr(d.Colors.Ember), 0.5f, 4f);
            d.Block(1.0f, 0.42f, 0.9f);
        }

        private static void Crucible(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Colors.Iron) * 1.1f, melt = d.LightOr(d.Variant == 0 ? d.Colors.Lava : d.Colors.Gold);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(iron, Metal).Rod(V(s * 0.6f, 0f, -0.4f), V(s * 0.56f, 1.1f, 0f), 0.04f, null, 5).Rod(V(s * 0.6f, 0f, 0.4f), V(s * 0.56f, 1.1f, 0f), 0.04f, null, 5).Box(V(s * 0.6f, 0.04f, 0f), V(0.1f, 0.08f, 0.96f)).Rod(V(s * 0.64f, 1.1f, 0f), V(s * 0.36f, 1.1f, 0f), 0.045f, null, 7);
            }
            m.Push(V(0f, 1.1f, 0f), V(d.Variant == 1 ? 12f : 0f, 0f, 0f));
            m.Paint(d.Vary(d.Colors.DarkStone)).Turn(V(0f, -0.6f, 0f), 11, 0.24f, 0f, 0.36f, 0.14f, 0.42f, 0.4f, 0.4f, 0.86f, 0.33f, 0.86f, 0.33f, 0.7f);
            m.Paint(iron, Metal).Hoop(V(0f, -0.06f, 0f), 0.41f, 0.09f, 0.03f, 11).Hoop(V(0f, 0.2f, 0f), 0.4f, 0.05f, 0.03f, 11);
            m.Shine(melt, 2.2f);
            Disc(m, V(0f, 0.19f, 0f), 0.34f, 11);
            m.Shine(Light(melt, 0.4f), 3f);
            for (int i = 0; i < 6; i++)
                m.Ball(Round(i * 137.5f, 0.2f * Mathf.Sqrt(i / 6f) + 0.03f, 0.19f), V(0.04f, 0.022f, 0.04f), 6, 3, 0f, 1f);
            m.Pop();
            m.Paint(d.Colors.Soot);
            Blot(d, V(0f, 0.005f, 0f), 0.42f, 10);
            m.Shine(d.Colors.Ember, 2f);
            for (int i = 0; i < 12; i++)
                m.Rock(Round(i * 137.5f, 0.32f * Mathf.Sqrt(i / 12f), 0.05f), V(0.13f, 0.1f, 0.13f), i);
            d.Shines(V(0f, 1.6f, 0f), melt, 1.1f);
            d.Block(1.2f, 1.4f, 0.9f);
        }

        private static void HangingHooks(PropDesign d)
        {
            float ceiling = Mathf.Max(3f, d.Size);
            PropMesh m = d.Into;
            m.Paint(d.Colors.DarkWood).Box(V(0f, ceiling - 0.08f, 0f), V(1.1f, 0.14f, 0.14f));
            for (int i = 0; i < 4; i++)
            {
                float x = -0.42f + i * 0.28f, low = Mathf.Max(2.2f, ceiling - d.Dice.Between(0.7f, 1.7f));
                m.Paint(d.Vary(i % 2 == 0 ? d.Colors.Iron : d.Colors.Rust), Metal);
                Chain(m, V(x, ceiling - 0.14f, 0f), V(x, low + 0.22f, 0f), 0.05f);
                m.Path(new[] { V(x, low + 0.24f, 0f), V(x, low + 0.12f, 0f), V(x + 0.05f, low + 0.03f, 0f), V(x + 0.12f, low + 0.07f, 0f), V(x + 0.12f, low + 0.14f, 0f) }, 0.014f, 0.004f, 5);
                if (d.Variant == 1 && i == 1)
                {   // a smoked ham
                    m.Paint(d.Vary(d.Colors.Meat * 0.7f)).Turn(V(x + 0.07f, low - 0.3f, 0f), 8, 0.05f, 0f, 0.11f, 0.08f, 0.1f, 0.2f, 0.035f, 0.32f);
                    m.Paint(d.Colors.Bone).Rod(V(x + 0.07f, low + 0.0f, 0f), V(x + 0.07f, low + 0.09f, 0f), 0.02f, null, 5);
                }
                else if (d.Variant == 2 && i == 2)
                    Bucket(d, V(x + 0.05f, low - 0.02f, 0f), 0.09f, 0.16f, d.Colors.Iron);
            }
        }

        private static void ToolRack(PropDesign d)
        {
            PropMesh m = d.Into;
            Boards(d, V(0f, 1.55f, -0.03f), V(1.36f, 0.86f, 0.035f), 4, d.Vary(d.Colors.Wood), Side.Y);
            m.Paint(d.Colors.DarkWood).Box(V(0f, 1.86f, 0.01f), V(1.42f, 0.07f, 0.05f)).Box(V(0f, 1.34f, 0.01f), V(1.42f, 0.05f, 0.05f));
            Color iron = d.Colors.Iron * 1.25f;
            for (int i = 0; i < 6; i++)
            {
                Vector3 p = V(-0.56f + i * 0.225f, 1.84f, 0.07f);
                m.Paint(d.Colors.Iron, Metal).Rod(p + V(0f, 0.01f, -0.05f), p + V(0f, 0.02f, 0.02f), 0.01f, null, 4);
                switch ((i + d.Variant) % 6)
                {
                    case 0: Hammer(d, p + V(0f, -0.34f, 0f), V(0f, 0f, 0f), 0.36f, 0.13f); break;
                    case 1:   // tongs
                        d.Thing("tongs", () => m.Paint(iron, Metal).Path(new[] { p + V(-0.035f, 0f, 0f), p + V(-0.02f, -0.3f, 0f), p + V(0.03f, -0.42f, 0f), p + V(0.0f, -0.52f, 0f) }, 0.009f, null, 4).Path(new[] { p + V(0.035f, 0f, 0.01f), p + V(0.02f, -0.3f, 0.01f), p + V(-0.03f, -0.42f, 0.01f), p + V(0.0f, -0.52f, 0.01f) }, 0.009f, null, 4));
                        break;
                    case 2:   // a saw
                        d.Thing("saw", () => m.Paint(d.Colors.Steel, Metal).Quad(p + V(-0.05f, -0.12f, 0f), p + V(0.05f, -0.12f, 0f), p + V(0.02f, -0.56f, 0f), p + V(-0.05f, -0.56f, 0f), Vector3.forward).Paint(d.Colors.PaleWood).Block(p + V(0f, -0.07f, 0f), V(0.13f, 0.12f, 0.03f), 0.015f));
                        break;
                    case 3:   // a file and a chisel
                        for (int s = -1; s <= 1; s += 2)
                            d.Thing("chisel", () => m.Paint(d.Colors.Steel, Metal).Box(p + V(s * 0.03f, -0.28f, 0f), V(0.022f, 0.24f, 0.01f)).Paint(d.Colors.PaleWood).Rod(p + V(s * 0.03f, -0.16f, 0f), p + V(s * 0.03f, -0.05f, 0f), 0.016f, null, 6));
                        break;
                    case 4: Hammer(d, p + V(0f, -0.42f, 0f), V(0f, 90f, 0f), 0.44f, 0.17f); break;
                    default:   // horseshoes
                        for (int k = 0; k < 2; k++)
                            d.Thing("horseshoe", () => m.Paint(iron, Metal).Path(new[] { p + V(-0.06f, -0.2f - k * 0.18f, 0f), p + V(-0.07f, -0.1f - k * 0.18f, 0f), p + V(0f, -0.03f - k * 0.18f, 0f), p + V(0.07f, -0.1f - k * 0.18f, 0f), p + V(0.06f, -0.2f - k * 0.18f, 0f) }, 0.013f, null, 4));
                        break;
                }
            }
        }

        private static void Obsidian(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glass = Mix(d.Colors.Soot, new Color(0.12f, 0.08f, 0.2f), 0.5f);
            m.Paint(d.Colors.DarkRock).Rock(V(0f, 0f, 0f), V(1.2f, 0.36f, 1.0f), d.Variant);
            for (int i = 0; i < 9; i++)
            {
                float t = i / 9f, l = i == 0 ? 1.4f : Mathf.Lerp(1.05f, 0.36f, t) * d.Dice.Between(0.85f, 1.15f), a = i * 137.5f;
                m.Push(Round(a, 0.34f * Mathf.Sqrt(t), 0.02f), V(30f * t, a, 0f)).Paint(d.Vary(glass, 0.3f), Glossy).Post(Vector3.zero, V(0.3f, l * 0.72f, 0.2f) * (1f - t * 0.4f), V(0f, i * 40f, 0f), new Vector2(0.7f, 0.8f));
                m.Push(V(0f, l * 0.72f * (1f - t * 0.4f), 0f), V(0f, i * 40f, 0f)).Post(Vector3.zero, V(0.21f, l * 0.3f, 0.16f) * (1f - t * 0.4f), V(0f, 0f, 6f), new Vector2(0.06f, 0.4f)).Pop().Pop();
            }
            if (d.Variant % 2 == 1)
            {   // the fire below shines through the cracks
                m.Shine(d.Colors.Lava, 2.2f);
                for (int i = 0; i < 7; i++)
                    m.Rock(Round(i * 51f, 0.46f, 0.06f), V(0.16f, 0.1f, 0.1f), i);
                d.Shines(V(0f, 0.6f, 0.5f), d.LightOr(d.Colors.Lava), 0.5f, 4f);
            }
            d.Block(0.9f, 1.1f, 0.74f);
        }

        private static void Gears(PropDesign d)
        {
            PropMesh m = d.Into;
            Color a = d.Variant == 1 ? d.Colors.Rust : d.Colors.Brass, b = d.Colors.Iron * 1.2f;
            void Wheel(Vector3 at, Vector3 euler, float radius, float thick, int teeth, Color color)
            {
                m.Push(at, euler);
                m.Paint(d.Vary(color, 0.05f), Metal).Hoop(V(0f, -thick * 0.5f, 0f), radius * 0.8f, thick, radius * 0.2f, 14);
                for (int i = 0; i < teeth; i++)
                    m.Push(default, V(0f, i * 360f / teeth, 0f)).Box(V(0f, 0f, radius * 0.92f), V(radius * 0.17f, thick, radius * 0.2f)).Pop();
                for (int i = 0; i < 3; i++)
                    m.Push(default, V(0f, i * 60f, 0f)).Box(Vector3.zero, V(radius * 0.13f, thick * 0.7f, radius * 1.5f)).Pop();
                m.Turn(V(0f, -thick * 0.7f, 0f), 8, radius * 0.2f, 0f, radius * 0.2f, thick * 1.4f).Pop();
            }
            Wheel(V(0f, 0.06f, 0f), V(0f, 10f, 0f), 0.44f, 0.1f, 14, b);
            Wheel(V(0.1f, 0.42f, -0.24f), V(-74f, 14f, 0f), 0.4f, 0.09f, 12, a);
            Wheel(V(-0.34f, 0.16f, 0.24f), V(8f, 0f, 0f), 0.22f, 0.07f, 9, a);
            if (d.Variant == 2)
                Wheel(V(0.44f, 0.2f, 0.26f), V(-60f, -50f, 0f), 0.24f, 0.07f, 10, b);
            m.Paint(d.Colors.Iron, Metal).Rod(V(-0.5f, 0.05f, -0.2f), V(0.34f, 0.16f, 0.4f), 0.03f, null, 6);
            for (int i = 0; i < 7; i++)
                m.Turn(Round(i * 137.5f, 0.42f), 6, 0.03f, 0f, 0.03f, 0.03f);
            d.Block(0.94f, 0.6f, 0.8f);
        }
    }
}
