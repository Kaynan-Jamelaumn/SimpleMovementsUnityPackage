using UnityEngine;

namespace ProceduralDungeon
{
    // Caves, mines, camps and old ruins.
    public static partial class PropModels
    {
        private static void Caves()
        {
            string g = "Caves";
            Add(DungeonPrimitive.Crystal, "Glowing Crystals", g, 4, Stands(0.84f, 0.72f, 1.12f), Crystal);
            Add(DungeonPrimitive.CrystalCluster, "Crystal Cluster", g, 3, Stands(1.5f, 1.48f, 1.76f), CrystalCluster);
            Add(DungeonPrimitive.Boulder, "Boulder", g, 5, Stands(1.6f, 1.36f, 1.1f), Boulder);
            Add(DungeonPrimitive.Stalagmite, "Stalagmites", g, 4, Stands(1.2f, 1.1f, 1.78f), Stalagmite);
            Add(DungeonPrimitive.Stalactite, "Stalactites", g, 4, Hangs(1.3f, 0.9f, 2.7f, 5f), Stalactite, true);
            Add(DungeonPrimitive.Rubble, "Rubble", g, 4, Lies(1.5f, 1.5f, 0.46f), Rubble);
            Add(DungeonPrimitive.Debris, "Fallen Stones", g, 4, Stands(1.7f, 1.44f, 1.02f), Debris);
            Add(DungeonPrimitive.GlowWorms, "Glow Worms", g, 3, Hangs(1.24f, 1.24f, 2.2f, 5f), GlowWorms, true);
            Add(DungeonPrimitive.CaveDrawing, "Cave Paintings", g, 4, OnWall(1.4f, 0.96f, 2.22f, 0.04f, 0.03f), CaveDrawing);
            Add(DungeonPrimitive.Puddle, "Puddle", g, 4, Covers(1.6f, 1.5f), Puddle);

            g = "Mine and Camp";
            Add(DungeonPrimitive.Minecart, "Mine Cart", g, 5, Stands(1.0f, 1.5f, 1.22f), Minecart);
            Add(DungeonPrimitive.RailTrack, "Rails", g, 3, Lies(1.1f, 2.1f, 0.16f), RailTrack, top: 0.12f);
            Add(DungeonPrimitive.MineSupport, "Mine Timbers", g, 3, new PropBox(-1.5f, 1.5f, 0f, 2.7f, -0.28f, 0.28f, PropBody.Hanging), MineSupport, sized: true, matching: true).Spans = true;
            Add(DungeonPrimitive.OrePile, "Ore", g, 5, Stands(1.4f, 1.2f, 0.94f), OrePile);
            Add(DungeonPrimitive.Campfire, "Campfire", g, 3, Stands(1.2f, 1.2f, 1.34f), Campfire);
            Add(DungeonPrimitive.Bedroll, "Bedroll", g, 4, new PropBox(-0.46f, 0.56f, 0f, 0.32f, -0.96f, 0.96f, PropBody.Flat), Bedroll);
            Add(DungeonPrimitive.Tent, "Tent", g, 3, Stands(2.1f, 2.3f, 1.62f), Tent);
            Add(DungeonPrimitive.Lantern, "Lantern", g, 4, Lies(0.5f, 0.36f, 0.5f), LanternOnTheFloor);
            Add(DungeonPrimitive.LostPack, "Lost Backpack", g, 4, Lies(1.1f, 1.0f, 0.62f), LostPack);

            g = "Ruins";
            Add(DungeonPrimitive.Pillar, "Pillar", g, 6, new PropBox(-0.44f, 0.44f, 0f, 3.2f, -0.44f, 0.44f, PropBody.Solid), Pillar, true, true);
            Add(DungeonPrimitive.BrokenColumn, "Broken Column", g, 4, Stands(1.16f, 1.16f, 2.0f), BrokenColumn);
            Add(DungeonPrimitive.FallenColumn, "Fallen Column", g, 2, new PropBox(-0.5f, 0.62f, 0f, 0.8f, -1.3f, 1.4f, PropBody.Solid), FallenColumn);
            Add(DungeonPrimitive.Pedestal, "Treasure Pedestal", g, 5, Stands(0.72f, 0.72f, 1.5f), Pedestal);
            Add(DungeonPrimitive.Obelisk, "Obelisk", g, 4, Stands(1.1f, 1.1f, 3.36f), Obelisk);
            Add(DungeonPrimitive.Runestone, "Runestone", g, 5, Stands(1.24f, 0.72f, 1.96f), Runestone);
            Add(DungeonPrimitive.StandingMirror, "Mirror", g, 3, Stands(1.0f, 0.7f, 2.16f), StandingMirror);
            Add(DungeonPrimitive.Sundial, "Sundial", g, 2, Stands(1.0f, 1.0f, 1.24f), Sundial);
            Add(DungeonPrimitive.Fountain, "Fountain", g, 4, Stands(2.1f, 2.1f, 1.9f), Fountain);
        }

        /// <summary>A handful of crystals growing out of one spot.</summary>
        private static void Crystals(PropDesign d, Vector3 at, int count, float length, float radius, Color color, float glow, float lean = 34f)
        {
            for (int i = 0; i < count; i++)
            {
                float t = i == 0 ? 0f : 0.45f + 0.55f * d.Dice.Value(), a = i * 137.5f + d.Dice.Between(-20f, 20f), l = length * (i == 0 ? 1f : Mathf.Lerp(0.72f, 0.32f, t) * d.Dice.Between(0.8f, 1.2f));
                Spike(d, at + Round(a, radius * 1.4f * t, -0.04f), V(lean * t * d.Dice.Between(0.7f, 1.25f), a, 0f), l, radius * (i == 0 ? 1f : Mathf.Lerp(0.85f, 0.5f, t)), d.Vary(color, 0.16f), glow);
            }
        }

        private static Color CrystalColor(PropDesign d) => d.LightOr(d.Colors.Crystal);

        private static void Crystal(PropDesign d)
        {
            Color c = CrystalColor(d);
            d.Into.Paint(d.Vary(d.Colors.DarkRock)).Rock(V(0f, 0.06f, 0f), V(0.7f, 0.3f, 0.6f), d.Variant);
            Crystals(d, V(0f, 0.08f, 0f), 5 + d.Variant, d.Variant == 1 ? 0.72f : 0.95f, 0.13f, c, 1.5f, d.Variant == 1 ? 40f : 30f);
            Stones(d, V(0f, 0f, 0f), 0.36f, 5, 0.05f, 0.11f, d.Colors.Rock);
            d.Shines(V(0f, 0.9f, 0f), c, 0.9f);
            d.Block(0.6f, 0.85f, 0.5f);
        }

        private static void CrystalCluster(PropDesign d)
        {
            Color c = CrystalColor(d);
            PropMesh m = d.Into;
            m.Paint(d.Vary(d.Colors.DarkRock)).Rock(V(0f, 0.12f, 0f), V(1.4f, 0.6f, 1.2f), d.Variant + 4);
            Crystals(d, V(0.06f, 0.24f, -0.05f), 7, 1.5f, 0.21f, c, 1.4f, 30f);
            Crystals(d, V(-0.46f, 0.1f, 0.24f), 4, 0.62f, 0.1f, Mix(c, Color.white, 0.25f), 1.8f, 36f);
            Crystals(d, V(0.46f, 0.08f, 0.32f), 4, 0.5f, 0.09f, Mix(c, d.Colors.Magic, 0.3f), 1.8f, 36f);
            Stones(d, Vector3.zero, 0.66f, 9, 0.06f, 0.18f, d.Colors.Rock);
            d.Shines(V(0f, 1.3f, 0.2f), c, 1.1f);
            d.Block(1.3f, 1.35f, 1.1f);
        }

        private static void Boulder(PropDesign d)
        {
            PropMesh m = d.Into;
            Color rock = d.Vary(d.Colors.Rock, 0.1f);
            m.Paint(rock).Rock(V(0f, 0.4f, 0f), V(1.34f, 1.12f, 1.12f), d.Variant * 3 + 1, V(0f, d.Variant * 50f, 0f), 0.22f);
            m.Paint(d.Vary(rock)).Rock(V(0.5f, 0.16f, 0.36f), V(0.46f, 0.4f, 0.44f), d.Variant + 9);
            if (d.Variant % 2 == 1)
                m.Paint(d.Colors.Moss).Rock(V(-0.06f, 0.86f, -0.04f), V(0.74f, 0.18f, 0.62f), 5);
            Stones(d, Vector3.zero, 0.6f, 6, 0.05f, 0.14f, rock);
            d.Block(1.2f, 0.9f, 1f);
        }

        /// <summary>A stone that grew drop by drop: rings that swell and narrow. Upwards from the ground, or down from the ceiling.</summary>
        private static void Dripstone(PropDesign d, Vector3 foot, float length, float radius, Color color, bool down)
        {
            PropMesh m = d.Into;
            const int sides = 7, rings = 5;
            var corners = new Vector3[rings, sides];
            float bend = d.Dice.Between(-0.05f, 0.05f) * length, side = d.Dice.Between(-0.05f, 0.05f) * length;
            for (int r = 0; r < rings; r++)
            {
                float t = r / (float)(rings - 1), at = Mathf.Pow(t, 0.8f), w = r == rings - 1 ? 0.012f : radius * Mathf.Pow(1f - t, 0.8f) * d.Dice.Between(0.86f, 1.16f);
                for (int s = 0; s < sides; s++)
                {
                    float a = (s + r * 0.5f) * 360f / sides;
                    corners[r, s] = foot + V(bend * t * t, (down ? -at : at) * length, side * t * t) + Round(a, w * d.Dice.Between(0.88f, 1.12f));
                }
            }
            for (int r = 0; r + 1 < rings; r++)
            {
                m.Paint(d.Vary(color, 0.09f));
                Vector3 mid = foot + V(bend, 0f, side) * 0.3f;
                for (int s = 0; s < sides; s++)
                {
                    Vector3 a = corners[r, s], b = corners[r, (s + 1) % sides], c = corners[r + 1, s], e = corners[r + 1, (s + 1) % sides], outside = (a + b) * 0.5f - mid;
                    outside.y = 0f;
                    void Tri(Vector3 p, Vector3 q, Vector3 t2)
                    {
                        if (Vector3.Dot(Vector3.Cross(q - p, t2 - p), outside) < 0f)
                            m.Triangle(p, t2, q);
                        else
                            m.Triangle(p, q, t2);
                    }
                    Tri(a, b, c);
                    Tri(b, e, c);
                }
            }
        }

        private static void Stalagmite(PropDesign d)
        {
            Color rock = d.Vary(d.Colors.Rock, 0.1f);
            d.Into.Paint(Dark(rock, 0.85f)).Rock(V(0f, 0f, 0f), V(1.1f, 0.3f, 1.0f), d.Variant + 2);
            Dripstone(d, V(0f, 0.02f, 0f), d.Variant == 2 ? 1.15f : 1.62f, 0.27f, rock, false);
            Dripstone(d, V(0.33f, 0.02f, 0.16f), 0.86f, 0.17f, d.Vary(rock), false);
            Dripstone(d, V(-0.32f, 0.02f, 0.12f), d.Variant == 1 ? 1.05f : 0.6f, 0.17f, d.Vary(rock), false);
            Dripstone(d, V(0.06f, 0.02f, -0.34f), 0.7f, 0.15f, d.Vary(rock), false);
            if (d.Variant == 3)
                Dripstone(d, V(0.02f, 0.02f, 0.38f), 0.42f, 0.12f, d.Vary(rock), false);
            Stones(d, Vector3.zero, 0.44f, 5, 0.05f, 0.12f, rock);
            d.Block(0.8f, 1.2f, 0.76f);
        }

        private static void Stalactite(PropDesign d)
        {
            float ceiling = Mathf.Max(3f, d.Size), room = Mathf.Clamp(ceiling - 2.7f, 0.3f, 2.4f);
            Color rock = d.Vary(d.Colors.Rock, 0.1f);
            d.Into.Paint(Dark(rock, 0.85f)).Rock(V(0f, ceiling + 0.02f, 0f), V(1.24f, 0.24f, 0.84f), d.Variant + 6);
            Dripstone(d, V(0f, ceiling, 0f), room, Mathf.Min(0.26f, room * 0.34f), rock, true);
            for (int i = 0; i < 5; i++)
                Dripstone(d, V(d.Dice.Between(-0.44f, 0.44f), ceiling, d.Dice.Between(-0.26f, 0.26f)), room * d.Dice.Between(0.25f, 0.75f), Mathf.Min(0.15f, room * 0.24f), d.Vary(rock), true);
        }

        private static void Rubble(PropDesign d)
        {
            Color stone = d.Variant % 2 == 0 ? d.Colors.Rock : d.Colors.Stone;
            for (int i = 0; i < 18; i++)
            {
                float r = 0.62f * Mathf.Sqrt(i / 18f), size = Mathf.Lerp(0.42f, 0.09f, i / 18f) * d.Dice.Between(0.8f, 1.2f);
                Vector3 p = Round(i * 137.5f + d.Variant * 40f, r, size * 0.22f);
                d.Into.Paint(d.Vary(stone, 0.14f));
                if (d.Variant % 2 == 1 && i % 3 != 0)
                    d.Into.Block(p, V(size * 1.2f, size * 0.7f, size * 0.8f), size * 0.1f, V(d.Dice.Between(-24f, 24f), d.Dice.Between(0f, 180f), d.Dice.Between(-24f, 24f)));
                else
                    d.Into.Rock(p, V(size * 1.2f, size, size), i, V(0f, d.Dice.Between(0f, 360f), 0f));
            }
            if (d.Variant > 1)
                Tuft(d, V(0.1f, 0f, 0.3f), 8, 0.2f, 0.1f, d.Colors.Moss);
        }

        private static void Debris(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.Stone);
            // What fell out of the vault: blocks, a piece of an arch, a broken beam.
            for (int i = 0; i < 11; i++)
            {
                float s = Mathf.Lerp(0.5f, 0.2f, i / 11f);
                m.Paint(d.Vary(stone, 0.12f)).Block(Round(i * 137.5f, 0.56f * Mathf.Sqrt(i / 11f), s * 0.34f + (i < 3 ? 0.06f : 0f)), V(s * 1.25f, s * 0.72f, s * 0.8f), 0.025f, V(d.Dice.Between(-20f, 20f), d.Dice.Between(0f, 180f), d.Dice.Between(-20f, 20f)));
            }
            Stones(d, Vector3.zero, 0.68f, 14, 0.05f, 0.13f, stone);
            if (d.Variant % 2 == 0)
                m.Paint(d.Colors.DarkWood).Box(V(0.05f, 0.4f, -0.06f), V(1.4f, 0.14f, 0.16f), V(6f, d.Variant == 0 ? 34f : -28f, 16f)).Paint(d.Colors.PaleWood).Box(V(0.05f, 0.4f, -0.06f), V(1.416f, 0.1f, 0.12f), V(6f, d.Variant == 0 ? 34f : -28f, 16f));
            else
            {   // two stones of the arch still hold together
                m.Push(V(-0.2f, 0.36f, 0.02f), V(20f, d.Variant * 40f, 60f)).Paint(Light(stone, 0.05f));
                for (int i = 0; i < 3; i++)
                    m.Push(default, V(0f, 0f, i * 24f - 24f)).Post(V(0f, 0.32f, 0f), V(0.26f, 0.3f, 0.34f), default, new Vector2(1.45f, 1f)).Pop();
                m.Pop();
            }
            d.Block(1.3f, 0.5f, 1.1f);
        }

        private static void GlowWorms(PropDesign d)
        {
            PropMesh m = d.Into;
            float ceiling = Mathf.Max(3f, d.Size);
            Color glow = d.LightOr(d.Variant == 1 ? d.Colors.Fungus : new Color(0.45f, 0.95f, 1f));
            m.Paint(d.Colors.DarkRock).Rock(V(0f, ceiling + 0.02f, 0f), V(1.3f, 0.12f, 1.1f), 3);
            for (int i = 0; i < 26; i++)
            {
                Vector3 p = Round(i * 137.5f, 0.62f * Mathf.Sqrt(i / 26f), ceiling - 0.02f);
                float l = Mathf.Min(ceiling - 2.25f, d.Dice.Between(0.25f, 1.25f));
                m.Shine(d.Vary(glow, 0.1f), 0.5f).Rod(p, p + V(0f, -l, 0f), 0.0035f, null, 3);
                int drops = 2 + Mathf.FloorToInt(l * 4f);
                m.Shine(glow, 2.4f);
                for (int k = 1; k <= drops; k++)
                    m.Ball(p + V(0f, -l * k / drops, 0f), Vector3.one * (k == drops ? 0.02f : 0.011f), 4, 2);
            }
            d.Shines(V(0f, ceiling - 0.8f, 0f), glow, 0.7f);
        }

        /// <summary>
        /// A smooth face of rock, to paint or scratch something on: flat in front (at z = 0), at home in the uneven wall behind it.
        /// </summary>
        private static void SmoothRock(PropDesign d, float width, float low, float high, Color color, float deep = 0.3f)
        {
            const int Corners = 13;
            PropMesh m = d.Into;
            var front = new Vector3[Corners];
            for (int i = 0; i < Corners; i++)
            {   // (nearly a rectangle with round corners, no two alike)
                float a = i * 2f * Mathf.PI / Corners, k = d.Dice.Between(0.93f, 1f), x = Mathf.Sin(a), y = Mathf.Cos(a);
                front[i] = V(Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), 0.62f) * width * 0.47f * k, (low + high) * 0.5f + Mathf.Sign(y) * Mathf.Pow(Mathf.Abs(y), 0.62f) * (high - low) * 0.47f * k, 0f);
            }
            Vector3 middle = V(0f, (low + high) * 0.5f, 0f);
            for (int i = 0; i < Corners; i++)
            {
                Vector3 a = front[i], b = front[(i + 1) % Corners], back = V(0f, 0f, -deep), outwards = (a + b) * 0.5f - middle;
                m.Paint(i % 2 == 0 ? color : Light(color, 0.03f)).Polygon(new[] { middle, a, b }, Vector3.forward);
                Vector3 a1 = middle + (a - middle) * 1.07f + back, b1 = middle + (b - middle) * 1.07f + back;
                m.Paint(d.Vary(Dark(color, 0.82f), 0.1f)).Quad(a, b, b1, a1, outwards);
            }
        }

        private static void CaveDrawing(PropDesign d)
        {
            PropMesh m = d.Into;
            SmoothRock(d, 1.4f, 0.96f, 2.22f, Light(d.Colors.Rock, 0.1f));
            m.Push(V(0f, 0.38f, 0.016f), default, 0.76f);
            Color red = Mix(d.Colors.Clay, d.Colors.Blood, 0.4f), black = d.Colors.Soot, yellow = Mix(d.Colors.Straw, d.Colors.Clay, 0.3f);
            float z = -0.012f;
            void Beast(Vector3 at, float size, Color color, bool horns, bool left)
            {
                float s = left ? -1f : 1f;
                m.Paint(color);
                PlateAt(m, new[] { new Vector2(-0.5f * s, 0.05f), new Vector2(-0.36f * s, 0.26f), new Vector2(0.1f * s, 0.24f), new Vector2(0.42f * s, 0.34f), new Vector2(0.44f * s, 0.06f), new Vector2(0.1f * s, -0.08f), new Vector2(-0.36f * s, -0.1f) }.Times(size), at, 0.006f);
                PlateAt(m, new[] { new Vector2(0.4f * s, 0.32f), new Vector2(0.64f * s, 0.22f), new Vector2(0.6f * s, 0.1f), new Vector2(0.42f * s, 0.08f) }.Times(size), at, 0.006f);
                for (int i = 0; i < 4; i++)
                    Strip(m, at + V((i < 2 ? -0.32f + i * 0.1f : 0.16f + (i - 2) * 0.12f) * s, 0f, 0f) * size, at + V((i < 2 ? -0.42f + i * 0.18f : 0.1f + (i - 2) * 0.22f) * s, -0.36f, 0f) * size, 0.05f * size, 0.006f);
                Strip(m, at + V(-0.48f * s, 0.12f, 0f) * size, at + V(-0.62f * s, -0.06f, 0f) * size, 0.03f * size, 0.006f);
                if (horns)
                    for (int i = 0; i < 2; i++)
                    {
                        Strip(m, at + V((0.46f + i * 0.06f) * s, 0.3f, 0f) * size, at + V((0.42f + i * 0.2f) * s, 0.56f, 0f) * size, 0.03f * size, 0.006f);
                        Strip(m, at + V((0.44f + i * 0.13f) * s, 0.44f, 0f) * size, at + V((0.32f + i * 0.36f) * s, 0.52f, 0f) * size, 0.024f * size, 0.006f);
                    }
            }
            void Hunter(Vector3 at, float size, bool spear)
            {
                m.Paint(black);
                PlateAt(m, Regular(6, 0.07f * size), at + V(0f, 0.36f, 0f) * size, 0.006f);
                Strip(m, at + V(0f, 0.3f, 0f) * size, at + V(-0.02f, 0f, 0f) * size, 0.045f * size, 0.006f);
                Strip(m, at + V(-0.02f, 0.02f, 0f) * size, at + V(-0.14f, -0.28f, 0f) * size, 0.036f * size, 0.006f);
                Strip(m, at + V(-0.02f, 0.02f, 0f) * size, at + V(0.12f, -0.26f, 0f) * size, 0.036f * size, 0.006f);
                Strip(m, at + V(0f, 0.24f, 0f) * size, at + V(0.2f, 0.2f, 0f) * size, 0.03f * size, 0.006f);
                Strip(m, at + V(0f, 0.24f, 0f) * size, at + V(-0.16f, 0.1f, 0f) * size, 0.03f * size, 0.006f);
                if (spear)
                    Strip(m, at + V(-0.1f, 0.12f, 0f) * size, at + V(0.56f, 0.3f, 0f) * size, 0.016f * size, 0.006f);
            }
            void Hand(Vector3 at, float turn)
            {
                m.Push(at, V(0f, 0f, turn));
                PlateAt(m, Regular(7, 0.06f), Vector3.zero, 0.006f);
                for (int i = 0; i < 5; i++)
                    m.Box(Quaternion.Euler(0f, 0f, 56f - i * 27f) * V(0f, i == 0 ? 0.08f : 0.1f, 0f), V(0.022f, 0.09f, 0.006f), V(0f, 0f, 56f - i * 27f));
                m.Pop();
            }
            switch (d.Variant)
            {
                case 0:
                    Beast(V(0.2f, 1.75f, z), 0.8f, red, true, false);
                    Hunter(V(-0.56f, 1.6f, z), 0.72f, true);
                    Hunter(V(-0.26f, 1.36f, z), 0.6f, true);
                    break;
                case 1:
                    Beast(V(-0.35f, 1.85f, z), 0.6f, red, false, true);
                    Beast(V(0.34f, 1.75f, z), 0.66f, yellow, true, true);
                    Beast(V(0.02f, 1.32f, z), 0.7f, black, false, true);
                    break;
                case 2:
                    for (int i = 0; i < 9; i++)
                    {
                        m.Paint(i % 3 == 0 ? black : i % 3 == 1 ? red : yellow);
                        Hand(V(-0.66f + i % 5 * 0.32f + i / 5 * 0.16f, 1.86f - i / 5 * 0.42f + d.Dice.Between(-0.07f, 0.07f), z), d.Dice.Between(-26f, 26f));
                    }
                    break;
                default:
                    m.Paint(yellow);
                    PlateAt(m, Regular(10, 0.16f), V(0.44f, 1.96f, z), 0.006f);
                    for (int i = 0; i < 10; i++)
                        Strip(m, V(0.44f, 1.96f, z) + Quaternion.Euler(0f, 0f, i * 36f) * V(0f, 0.19f, 0f), V(0.44f, 1.96f, z) + Quaternion.Euler(0f, 0f, i * 36f) * V(0f, 0.28f, 0f), 0.02f, 0.006f);
                    for (int i = 0; i < 5; i++)
                        Hunter(V(-0.66f + i * 0.26f, 1.36f + Mathf.Sin(i * 1.4f) * 0.06f, z), 0.5f, false);
                    m.Paint(red);
                    for (int i = 0; i < 9; i++)
                    {   // a spiral
                        float a = i * 50f, r = 0.03f + i * 0.02f;
                        Strip(m, V(-0.4f, 1.92f, z) + Quaternion.Euler(0f, 0f, a) * V(0f, r, 0f), V(-0.4f, 1.92f, z) + Quaternion.Euler(0f, 0f, a + 50f) * V(0f, r + 0.02f, 0f), 0.02f, 0.006f);
                    }
                    break;
            }
            m.Pop();
        }

        private static void Puddle(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(Mix(d.Colors.Soil, d.Colors.DarkRock, 0.6f));
            Blot(d, V(0f, 0.004f, 0f), 0.74f, 14, 0.2f);
            m.Paint(Mix(d.Colors.Water, d.Colors.DarkRock, 0.35f), Glossy);
            Blot(d, V(0f, 0.009f, 0f), 0.62f, 14, 0.22f);
            if (d.Variant % 2 == 1)
                Blot(d, V(0.6f, 0.01f, 0.4f), 0.18f, 8);
            if (d.Variant > 1)
                Stones(d, Vector3.zero, 0.6f, 5, 0.05f, 0.1f, d.Colors.Rock);
        }

        // ------------------------------------------------------------------ mines and camps

        private static void Minecart(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Variant % 2 == 0 ? d.Colors.Iron : d.Colors.Rust), wood = d.Vary(d.Colors.Wood);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Colors.DarkWood).Box(V(s * 0.22f, 0.27f, 0f), V(0.09f, 0.1f, 1.24f));
                for (int k = -1; k <= 1; k += 2)
                    m.Paint(iron, Metal).Push(V(s * 0.38f, 0.17f, k * 0.36f), V(0f, 0f, s * -90f)).Turn(V(0f, -0.05f, 0f), 10, 0.17f, 0f, 0.17f, 0.03f, 0.13f, 0.035f, 0.13f, 0.06f, 0.04f, 0.09f).Pop();
            }
            for (int k = -1; k <= 1; k += 2)
                m.Paint(d.Colors.Iron, Metal).Rod(V(-0.4f, 0.17f, k * 0.36f), V(0.4f, 0.17f, k * 0.36f), 0.025f);
            // A box that opens towards the top.
            const float y0 = 0.32f, y1 = 0.92f;
            Vector3 C(int i, float y) { float t = (y - y0) / (y1 - y0), w = Mathf.Lerp(0.28f, 0.42f, t), l = Mathf.Lerp(0.46f, 0.64f, t); return V((i == 0 || i == 3 ? -1f : 1f) * w, y, (i < 2 ? -1f : 1f) * l); }
            for (int r = 0; r < 4; r++)
                for (int i = 0; i < 4; i++)
                {
                    float a = Mathf.Lerp(y0, y1, r / 4f), b = Mathf.Lerp(y0, y1, (r + 1) / 4f) - 0.008f;
                    m.Paint(d.Vary(wood, 0.12f));
                    Vector3 p = C(i, a), q = C((i + 1) % 4, a), s = C((i + 1) % 4, b), t = C(i, b), mid = (p + q) * 0.5f;
                    mid.y = 0f;
                    m.Quad(p, q, s, t, mid);
                    Vector3 In(Vector3 v) => V(v.x * 0.9f, v.y, v.z * 0.93f);
                    m.Quad(In(p), In(q), In(s), In(t), -mid);
                }
            m.Paint(Dark(wood, 0.6f)).Box(V(0f, y0 + 0.01f, 0f), V(0.52f, 0.02f, 0.9f));
            m.Paint(iron, Metal);
            for (int i = 0; i < 4; i++)
            {
                m.Rod(C(i, y0 - 0.02f), C(i, y1 + 0.01f), 0.028f, null, 4);
                Vector3 p = C(i, y1), q = C((i + 1) % 4, y1);
                m.Rod(p, q, 0.026f, null, 4);
                m.Rod((C(i, y0) + C((i + 1) % 4, y0)) * 0.5f * 1.01f, (p + q) * 0.5f * 1.0f, 0.02f, null, 4);
            }
            m.Path(new[] { V(-0.2f, 0.86f, -0.64f), V(-0.2f, 1.02f, -0.72f), V(0.2f, 1.02f, -0.72f), V(0.2f, 0.86f, -0.64f) }, 0.018f);
            if (d.Variant == 4)
            {   // empty, somebody left a lantern in it
                d.Thing("pickaxe", () =>
                {
                    m.Paint(d.Colors.PaleWood).Rod(V(-0.15f, 0.36f, 0.3f), V(0.2f, 1.1f, -0.2f), 0.018f);
                    m.Paint(d.Colors.Iron, Metal).Path(new[] { V(0.0f, 1.12f, -0.06f), V(0.19f, 1.13f, -0.19f), V(0.36f, 1.06f, -0.3f) }, 0.024f, 0.008f, 4);
                });
            }
            else
            {
                Color ore = d.Variant == 0 ? d.Colors.DarkRock : d.Variant == 1 ? d.Colors.Gold : d.Variant == 2 ? d.Colors.Soot : d.Colors.Rock;
                for (int i = 0; i < 26; i++)
                {
                    Vector3 p = V(d.Dice.Between(-0.28f, 0.28f), 0f, d.Dice.Between(-0.48f, 0.48f));
                    p.y = 0.86f + 0.1f * (1f - p.x * p.x * 9f) * (1f - p.z * p.z * 3f);
                    bool shiny = d.Variant == 1 ? i % 2 == 0 : false;
                    void Lump() => m.Paint(d.Vary(shiny ? ore : d.Variant == 1 ? d.Colors.Rock : ore, 0.16f), shiny ? Metal : Matte).Rock(p, Vector3.one * d.Dice.Between(0.12f, 0.24f), i);
                    // (A few of them lie loose; the load stays.)
                    if (i < 18)
                        Lump();
                    else if (d.Variant != 1 || shiny)
                        d.Thing(d.Variant == 0 ? "iron_ore" : d.Variant == 1 ? "gold_ore" : d.Variant == 2 ? "coal" : "copper_ore", Lump);
                    else
                        Lump();
                }
                m.Paint(d.Vary(d.Variant == 1 ? d.Colors.Rock : ore)).Box(V(0f, 0.8f, 0f), V(0.66f, 0.1f, 1.0f));
                if (d.Variant == 3)
                {
                    Color c = CrystalColor(d);
                    Crystals(d, V(0.02f, 0.9f, 0.06f), 5, 0.36f, 0.06f, c, 1.7f, 46f);
                    d.Shines(V(0f, 1.3f, 0f), c, 0.6f);
                }
            }
            d.Block(0.86f, 0.98f, 1.32f);
        }

        private static void RailTrack(PropDesign d)
        {
            PropMesh m = d.Into;
            for (int i = 0; i < 5; i++)
                if (d.Variant != 2 || i != 3)
                    m.Paint(d.Vary(d.Colors.DarkWood, 0.16f)).Box(V(d.Dice.Between(-0.02f, 0.02f), 0.03f, -0.82f + i * 0.41f), V(1.0f, 0.06f, 0.15f), V(0f, d.Dice.Between(-4f, 4f), 0f));
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Vary(d.Variant == 1 ? d.Colors.Rust : d.Colors.Iron), Metal);
                if (d.Variant == 2 && s > 0)
                {   // torn up at one end
                    m.Box(V(0.36f, 0.09f, -0.4f), V(0.05f, 0.06f, 1.24f)).Rod(V(0.36f, 0.09f, 0.2f), V(0.44f, 0.13f, 0.66f), 0.03f, null, 4).Rod(V(0.44f, 0.13f, 0.66f), V(0.5f, 0.12f, 0.96f), 0.03f, null, 4);
                }
                else
                    m.Box(V(s * 0.36f, 0.09f, 0f), V(0.05f, 0.06f, 2.04f)).Box(V(s * 0.36f, 0.065f, 0f), V(0.09f, 0.012f, 2.04f));
            }
            Stones(d, Vector3.zero, 0.46f, 9, 0.04f, 0.09f, d.Colors.Rock);
        }

        private static void MineSupport(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood) * 0.9f;
            // From wall to wall: a frame as wide as its tunnel, people walk through under the beam.
            float half = d.Size > 1f ? Mathf.Clamp(d.Size * 0.5f, 1.1f, 3f) : 1.5f, post = half - 0.2f;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Vary(wood)).Post(V(s * post, 0f, 0f), V(0.2f, 2.4f, 0.2f), V(0f, 0f, s * 2f)).Paint(d.Vary(wood)).Rod(V(s * (post - 0.06f), 1.78f, 0f), V(s * (post - 0.52f), 2.42f, 0f), 0.07f, null, 4);
                m.Paint(d.Colors.Stone).Rock(V(s * post, 0.05f, 0f), V(0.4f, 0.24f, 0.42f), 3);
                m.Paint(d.Colors.Iron, Metal).Box(V(s * (post - 0.04f), 2.32f, 0.105f), V(0.24f, 0.05f, 0.02f)).Box(V(s * (post - 0.04f), 2.32f, 0.105f), V(0.05f, 0.24f, 0.02f));
            }
            m.Paint(d.Vary(wood)).Box(V(0f, 2.52f, 0f), V(half * 2f - 0.04f, 0.22f, 0.24f), V(0f, 0f, d.Variant == 2 ? 3f / half : 0f));
            if (d.Variant == 1)
            {   // a lamp hangs from the beam
                Chain(m.Paint(d.Colors.Iron, Metal), V(0.3f, 2.42f, 0f), V(0.3f, 2.24f, 0f), 0.035f);
                m.Push(V(0.3f, 1.94f, 0f), default, 0.7f);
                LanternBody(d, d.Colors.Iron);
                m.Pop();
                d.Burns(V(0.3f, 1.86f, 0.1f), 0.8f);
            }
            else
            {
                int boards = Mathf.Max(2, Mathf.RoundToInt(post * 2f / 0.75f));
                for (int i = 0; i < boards; i++)
                    m.Paint(d.Vary(d.Colors.PaleWood)).Box(V((i - (boards - 1) * 0.5f) * 0.75f, 2.65f, 0f), V(0.3f, 0.05f, 0.5f), V(0f, d.Dice.Between(-12f, 12f), 0f));
            }
            for (int s = -1; s <= 1; s += 2)
                d.Block(V(s * post, 1.2f, 0f), V(0.26f, 2.4f, 0.26f));
        }

        private static void OrePile(PropDesign d)
        {
            PropMesh m = d.Into;
            Color ore = d.Variant == 0 ? d.Colors.Copper : d.Variant == 1 ? d.Colors.Gold : d.Variant == 2 ? d.Colors.Silver : d.Variant == 3 ? d.Colors.Soot : CrystalColor(d);
            for (int i = 0; i < 24; i++)
            {
                float t = i / 24f, size = Mathf.Lerp(0.42f, 0.13f, t);
                Vector3 p = Round(i * 137.5f, 0.52f * Mathf.Sqrt(t), Mathf.Max(size * 0.25f, 0.34f * (1f - t * 1.5f)));
                void Lump()
                {
                    m.Paint(d.Vary(d.Colors.Rock, 0.12f)).Rock(p, Vector3.one * size, i);
                    if (d.Variant == 3)
                        m.Paint(d.Vary(ore, 0.2f), Glossy).Rock(p + V(0f, size * 0.24f, 0f), Vector3.one * size * 0.9f, i + 3);
                    else if (d.Variant == 4)
                        Spike(d, p + V(0f, size * 0.3f, 0f), V(d.Dice.Between(-40f, 40f), i * 60f, 0f), size * 0.7f, size * 0.16f, ore, 1.5f);
                    else
                        for (int k = 0; k < 2; k++)
                            m.Paint(d.Vary(ore, 0.1f), Metal).Rock(p + Round(i * 70f + k * 140f, size * 0.33f, size * 0.24f), Vector3.one * size * 0.36f, i + k);
                }
                // (The small lumps at the edge can be taken, the heap stays.)
                if (i < 16)
                    Lump();
                else
                    d.Thing(new[] { "copper_ore", "gold_ore", "silver_ore", "coal", "crystal" }[Mathf.Clamp(d.Variant, 0, 4)], Lump);
            }
            // The pickaxe leans in the heap.
            Pickaxe(d, V(0.18f, 0.12f, 0.3f), V(-14f, 24f, -24f), 0.8f);
            if (d.Variant == 4)
                d.Shines(V(0f, 0.9f, 0f), ore, 0.5f, 4f);
            d.Block(1.0f, 0.5f, 0.9f);
        }

        private static void Campfire(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Colors.Soot);
            Blot(d, V(0f, 0.006f, 0f), 0.44f, 11);
            for (int i = 0; i < 10; i++)
                m.Paint(d.Vary(d.Colors.Stone, 0.14f)).Rock(Round(i * 36f, 0.46f, 0.06f), V(0.2f, 0.18f, 0.18f), i);
            for (int i = 0; i < 5; i++)
                m.Paint(d.Vary(d.Colors.Bark, 0.2f)).Rod(Round(i * 72f, 0.34f, 0.03f), Round(i * 72f + 180f, 0.05f, 0.26f), 0.04f, 0.035f, 5);
            m.Shine(d.Colors.Ember, 2f);
            for (int i = 0; i < 8; i++)
                m.Rock(Round(i * 45f, 0.15f, 0.05f), V(0.1f, 0.07f, 0.1f), i);
            Fire(d, V(0f, 0.08f, 0f), 0.42f, 4);
            if (d.Variant == 1)
            {   // a pot over it
                for (int i = 0; i < 3; i++)
                    m.Paint(d.Colors.DarkWood).Rod(Round(i * 120f + 30f, 0.52f, 0f), V(0f, 1.24f, 0f), 0.022f, 0.018f, 5);
                Chain(m.Paint(d.Colors.Iron, Metal), V(0f, 1.2f, 0f), V(0f, 0.86f, 0f), 0.035f);
                m.Paint(d.Colors.Soot, Metal).Turn(V(0f, 0.6f, 0f), 9, 0.09f, 0f, 0.15f, 0.07f, 0.16f, 0.15f, 0.13f, 0.22f, 0.11f, 0.22f, 0.12f, 0.16f);
                m.Paint(d.Colors.Bread);
                Disc(m, V(0f, 0.775f, 0f), 0.115f, 9);
                m.Paint(d.Colors.Iron, Metal).Path(new[] { V(-0.13f, 0.8f, 0f), V(-0.1f, 0.9f, 0f), V(0.1f, 0.9f, 0f), V(0.13f, 0.8f, 0f) }, 0.008f, null, 4);
            }
            else if (d.Variant == 2)
            {   // something on a spit
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(d.Colors.Bark).Rod(V(s * 0.5f, 0f, 0f), V(s * 0.5f, 0.66f, 0f), 0.022f, null, 5).Rod(V(s * 0.5f, 0.6f, 0f), V(s * 0.5f, 0.74f, 0.07f), 0.016f, null, 4).Rod(V(s * 0.5f, 0.6f, 0f), V(s * 0.5f, 0.74f, -0.07f), 0.016f, null, 4);
                m.Paint(d.Colors.PaleWood).Rod(V(-0.57f, 0.68f, 0f), V(0.57f, 0.68f, 0f), 0.013f, null, 5);
                d.Thing("roast_leg", () => m.Paint(d.Vary(d.Colors.Meat)).Push(V(-0.17f, 0.68f, 0f), V(0f, 0f, -90f)).Turn(Vector3.zero, 8, 0.03f, 0f, 0.09f, 0.05f, 0.11f, 0.17f, 0.08f, 0.3f, 0.03f, 0.35f).Pop(), 3);
            }
            d.Burns(V(0f, 0.9f, 0f), 1.1f);
            d.Block(0.9f, 0.4f, 0.9f);
        }

        private static void Bedroll(PropDesign d)
        {
            PropMesh m = d.Into;
            Color cloth = d.Pick(d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.Leaf, d.Colors.Leather);
            if (d.Variant == 3)
            {   // rolled up
                m.Paint(d.Vary(cloth)).Push(V(-0.4f, 0.14f, 0f), V(0f, 0f, -90f)).Turn(Vector3.zero, 9, 0.13f, 0f, 0.14f, 0.02f, 0.14f, 0.78f, 0.13f, 0.8f).Pop();
                m.Paint(d.Colors.Leather);
                for (int s = -1; s <= 1; s += 2)
                    m.Push(V(s * 0.22f, 0.14f, 0f), V(0f, 0f, 90f)).Hoop(V(0f, -0.02f, 0f), 0.148f, 0.04f, 0.012f, 9).Pop();
                m.Paint(Light(cloth, 0.3f));
                m.Push(V(0.402f, 0.14f, 0f), V(0f, 90f, 0f));
                for (int i = 0; i < 9; i++)
                    Strip(m, Quaternion.Euler(0f, 0f, i * 60f) * V(0f, 0.02f + i * 0.011f, 0f), Quaternion.Euler(0f, 0f, i * 60f + 60f) * V(0f, 0.031f + i * 0.011f, 0f), 0.012f, 0.004f);
                m.Pop();
                return;
            }
            m.Paint(d.Colors.Leather).Block(V(0f, 0.03f, 0f), V(0.78f, 0.06f, 1.84f), 0.02f);
            m.Paint(Light(d.Colors.Linen, 0.1f)).Block(V(0f, 0.09f, -0.72f), V(0.46f, 0.12f, 0.26f), 0.04f);
            m.Paint(cloth).Cloth(4, 5, (x, t) => V((x - 0.5f) * 0.82f, 0.13f - Mathf.Pow(Mathf.Abs(x - 0.5f) * 2f, 4f) * 0.09f + Mathf.Sin(t * 8f + x * 5f) * 0.012f, Mathf.Lerp(-0.42f, 0.93f, t)));
            m.Paint(Dark(cloth, 0.75f)).Cloth(4, 1, (x, t) => V((x - 0.5f) * 0.83f, 0.15f - Mathf.Pow(Mathf.Abs(x - 0.5f) * 2f, 4f) * 0.09f + 0.012f * Mathf.Sin(t * 3f), Mathf.Lerp(-0.44f, -0.24f, t)));
            if (d.Variant == 1)
                Sword(d, V(0.44f, 0.02f, 0.18f), V(90f, 4f, 0f), 0.68f);
            else if (d.Variant == 2)
                Candle(d, V(-0.38f, 0f, -0.82f), 0.06f, 0.03f, false);
        }

        private static void Tent(PropDesign d)
        {
            PropMesh m = d.Into;
            Color cloth = d.Variant == 0 ? d.Vary(d.Colors.Linen * 0.85f) : d.Variant == 1 ? d.Vary(d.Colors.Leather) : d.Vary(d.Colors.Leaf * 0.9f);
            const float h = 1.5f, l = 1.0f;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(cloth).Cloth(4, 4, (x, t) => V(s * Mathf.Lerp(0.02f, 0.92f, t) + s * -0.05f * Mathf.Sin(t * Mathf.PI), Mathf.Lerp(h, 0.02f, t) - 0.05f * Mathf.Sin(x * Mathf.PI) * (1f - t), Mathf.Lerp(-l, l, x)));
                m.Paint(d.Colors.DarkWood).Rod(V(0f, 0f, s * (l - 0.06f)), V(0f, h + 0.08f, s * (l - 0.06f)), 0.03f, null, 6);
                for (int k = -1; k <= 1; k += 2)
                {
                    m.Paint(d.Colors.Rope).Rod(V(s * 0.9f, 0.05f, k * 0.92f), V(s * 1.02f, 0.02f, k * 1.02f), 0.008f, null, 4);
                    m.Paint(d.Colors.PaleWood).Rod(V(s * 1.0f, 0.1f, k * 1.0f), V(s * 0.98f, 0f, k * 0.98f), 0.014f, null, 4);
                }
            }
            m.Paint(Dark(cloth, 0.8f)).Sheet(V(0f, h - 0.02f, -l + 0.02f), V(0.9f, 0.02f, -l + 0.02f), V(-0.9f, 0.02f, -l + 0.02f), V(0f, h - 0.02f, -l + 0.02f));
            // The front stands open: two flaps folded back.
            for (int s = -1; s <= 1; s += 2)
                m.Paint(Dark(cloth, 0.86f)).Sheet(V(s * 0.03f, h - 0.03f, l), V(s * 0.92f, 0.02f, l), V(s * 0.66f, 0.02f, l + 0.12f), V(s * 0.1f, h - 0.16f, l + 0.05f));
            m.Paint(d.Colors.DarkWood).Rod(V(0f, h, -l), V(0f, h, l), 0.025f, null, 5);
            m.Push(V(0.14f, 0f, -0.02f));
            m.Paint(d.Colors.Leather).Block(V(-0.1f, 0.05f, 0f), V(0.86f, 0.08f, 1.7f), 0.03f);
            m.Paint(d.Colors.OtherCloth).Cloth(3, 3, (x, t) => V((x - 0.5f) * 0.8f - 0.1f, 0.13f + Mathf.Sin(x * 9f) * 0.012f, Mathf.Lerp(-0.2f, 0.82f, t)));
            m.Paint(d.Colors.Linen).Block(V(-0.1f, 0.14f, -0.62f), V(0.44f, 0.11f, 0.24f), 0.04f);
            m.Pop();
            if (d.Variant == 1)
            {
                m.Push(V(0f, 0.96f, 0.5f), default, 0.6f);
                LanternBody(d, d.Colors.Brass);
                m.Pop();
                m.Paint(d.Colors.Rope).Rod(V(0f, 1.27f, 0.5f), V(0f, h, 0.5f), 0.006f, null, 3);
                d.Burns(V(0f, 0.9f, 0.6f), 0.5f, 4f);
            }
            for (int s = -1; s <= 1; s += 2)
                d.Block(V(s * 0.62f, 0.4f, 0f), V(0.5f, 0.8f, 2.0f));
        }

        /// <summary>A lantern, 0.42 high, standing at the origin.</summary>
        private static void LanternBody(PropDesign d, Color metal, bool lit = true)
        {
            d.Thing("lantern", () =>
            {
                PropMesh m = d.Into;
                m.Paint(metal, Metal).Turn(Vector3.zero, 6, 0.12f, 0f, 0.12f, 0.03f, 0.09f, 0.05f).Turn(V(0f, 0.27f, 0f), 6, 0.13f, 0f, 0.07f, 0.06f, 0.03f, 0.08f, 0.04f, 0.1f, 0.02f, 0.11f);
                for (int i = 0; i < 6; i++)
                    m.Rod(Round(i * 60f, 0.1f, 0.04f), Round(i * 60f, 0.1f, 0.28f), 0.008f, null, 4);
                m.Path(new[] { V(-0.11f, 0.29f, 0f), V(-0.09f, 0.42f, 0f), V(0.09f, 0.42f, 0f), V(0.11f, 0.29f, 0f) }, 0.007f, null, 4);
                m.Paint(d.Colors.Wax, Glossy).Turn(V(0f, 0.05f, 0f), 6, 0.035f, 0f, 0.032f, 0.07f);
                if (lit)
                    m.Flame(V(0f, 0.12f, 0f), 0.12f, d.Light, 3.4f);
            });
        }

        private static void LanternOnTheFloor(PropDesign d)
        {
            if (d.Variant == 3)
            {   // it went out and fell over
                d.Into.Push(V(-0.19f, 0.11f, 0.05f), V(0f, 12f, -86f));
                LanternBody(d, d.Colors.Rust, false);
                d.Into.Pop();
                return;
            }
            LanternBody(d, d.Variant == 0 ? d.Colors.Iron : d.Variant == 1 ? d.Colors.Brass : d.Colors.Copper);
            d.Burns(V(0f, 0.5f, 0f), 0.6f, 5f);
        }

        private static void LostPack(PropDesign d)
        {
            PropMesh m = d.Into;
            Color leather = d.Vary(d.Pick(d.Colors.Leather, d.Colors.Leaf * 0.8f));
            bool lies = d.Variant % 2 == 1;
            m.Push(lies ? V(-0.06f, 0.12f, 0.12f) : V(-0.08f, 0f, -0.16f), lies ? V(-78f, 20f, 0f) : V(-6f, 10f, 0f));
            m.Paint(leather).Block(V(0f, 0.22f, 0f), V(0.4f, 0.44f, 0.22f), 0.06f);
            m.Paint(Dark(leather, 0.8f)).Block(V(0f, 0.37f, 0.03f), V(0.42f, 0.18f, 0.24f), 0.05f).Block(V(0f, 0.16f, 0.13f), V(0.26f, 0.2f, 0.07f), 0.025f);
            m.Paint(d.Colors.Brass, Metal).Box(V(0f, 0.27f, 0.162f), V(0.05f, 0.05f, 0.012f)).Box(V(0f, 0.16f, 0.17f), V(0.04f, 0.04f, 0.012f));
            m.Paint(d.Vary(d.Pick(d.Colors.Cloth, d.Colors.OtherCloth))).Push(V(-0.25f, 0.5f, 0f), V(0f, 0f, -90f)).Turn(Vector3.zero, 8, 0.075f, 0f, 0.075f, 0.5f).Pop();
            for (int s = -1; s <= 1; s += 2)
                m.Paint(Dark(leather, 0.6f)).Path(new[] { V(s * 0.13f, 0.42f, -0.11f), V(s * 0.15f, 0.3f, -0.18f), V(s * 0.13f, 0.06f, -0.12f) }, 0.018f, null, 4).Box(V(s * 0.14f, 0.5f, 0f), V(0.03f, 0.165f, 0.165f));
            m.Pop();
            switch (d.Variant)
            {
                case 0:
                    RopeCoil(d, V(0.28f, 0f, 0.14f), 0.12f, 3);
                    Bottle(d, V(0.05f, 0.03f, 0.3f), 0.2f, d.Colors.Glass, true, V(86f, 60f, 0f));
                    break;
                case 1:
                    Sheet(d, V(0.3f, 0.003f, 0.2f), 24f, 0.3f, 0.22f);
                    Coins(d, V(0.1f, 0f, 0.36f), 0.12f, 6);
                    break;
                case 2:
                    d.Thing("bread", () => m.Paint(d.Colors.Bread).Ball(V(0.24f, 0.05f, 0.2f), V(0.1f, 0.055f, 0.07f), 7, 4));
                    d.Thing("cheese", () => m.Paint(d.Colors.Cheese).Post(V(0.05f, 0f, 0.3f), V(0.12f, 0.06f, 0.08f)));
                    Hammer(d, V(0.33f, 0.025f, -0.1f), V(90f, 20f, 0f), 0.34f, 0.12f);
                    break;
                default:
                    m.Push(V(0.28f, 0.0f, 0.18f));
                    LanternBody(d, d.Colors.Iron, false);
                    m.Pop();
                    break;
            }
        }

        // ------------------------------------------------------------------ ruins

        private static void Pillar(PropDesign d)
        {
            PropMesh m = d.Into;
            float h = d.Size > 0.5f ? Mathf.Max(2f, d.Size) : 3.2f;
            Color stone = d.Vary(d.Colors.Stone, 0.06f), light = Light(stone, 0.08f), dark = Dark(stone, 0.75f);
            m.Paint(dark).Block(V(0f, 0.09f, 0f), V(0.86f, 0.18f, 0.86f), 0.03f);
            float top = h - 0.14f;
            switch (d.Variant)
            {
                case 1:   // eight-sided with bands
                    m.Paint(stone).Turn(V(0f, 0.18f, 0f), 8, 0.38f, 0f, 0.38f, 0.1f, 0.29f, 0.2f, 0.29f, h - 0.7f, 0.39f, h - 0.36f);
                    m.Paint(light).Hoop(V(0f, h * 0.36f, 0f), 0.285f, 0.09f, 0.05f, 8).Hoop(V(0f, h * 0.68f, 0f), 0.285f, 0.09f, 0.05f, 8);
                    break;
                case 2:   // square, a niche in each side
                    m.Paint(stone).Box(V(0f, h * 0.5f, 0f), V(0.56f, h - 0.34f, 0.56f));
                    for (int i = 0; i < 4; i++)
                    {
                        m.Push(default, V(0f, i * 90f, 0f));
                        m.Paint(dark);
                        PlateAt(m, Pointed(0.32f, Mathf.Min(1.6f, h * 0.45f), 3), V(0f, h * 0.24f, 0.281f), 0.012f);
                        m.Paint(light).Box(V(0.28f, h * 0.5f, 0.28f), V(0.09f, h - 0.36f, 0.09f), V(0f, 45f, 0f));
                        m.Pop();
                    }
                    break;
                case 3:   // four slender shafts
                    m.Paint(stone).Turn(V(0f, 0.18f, 0f), 8, 0.2f, 0f, 0.2f, h - 0.4f);
                    for (int i = 0; i < 4; i++)
                        m.Paint(d.Vary(light, 0.05f)).Turn(Round(i * 90f + 45f, 0.23f, 0.18f), 7, 0.13f, 0f, 0.13f, 0.08f, 0.09f, 0.14f, 0.09f, h - 0.62f, 0.14f, h - 0.44f);
                    m.Paint(dark).Hoop(V(0f, h * 0.5f, 0f), 0.31f, 0.07f, 0.05f, 8);
                    break;
                case 4:   // wound
                    for (int i = 0; i < 9; i++)
                    {
                        float a = (h - 0.7f) / 9f;
                        m.Paint(d.Vary(i % 2 == 0 ? stone : light, 0.03f)).Push(V(0f, 0.3f + i * a, 0f), V(0f, i * 22f, 0f)).Turn(Vector3.zero, 6, 0.27f, 0f, 0.31f, a * 0.5f, 0.27f, a).Pop();
                    }
                    m.Paint(stone).Turn(V(0f, 0.18f, 0f), 8, 0.37f, 0f, 0.3f, 0.12f).Turn(V(0f, h - 0.42f, 0f), 8, 0.28f, 0f, 0.38f, 0.26f);
                    break;
                default:   // fluted drums
                    int drums = Mathf.Max(3, Mathf.RoundToInt((h - 0.6f) / 0.6f));
                    for (int i = 0; i < drums; i++)
                    {
                        float a = (h - 0.62f) / drums;
                        m.Paint(d.Vary(stone, 0.06f)).Turn(V(0f, 0.28f + i * a, 0f), 12, 0.3f, 0f, 0.31f, 0.02f, 0.31f, a - 0.02f, 0.3f, a);
                    }
                    m.Paint(light).Turn(V(0f, 0.18f, 0f), 10, 0.4f, 0f, 0.4f, 0.07f, 0.32f, 0.12f).Turn(V(0f, h - 0.36f, 0f), 10, 0.31f, 0f, 0.41f, 0.16f, 0.41f, 0.22f);
                    if (d.Variant == 5)
                    {   // ivy climbs it
                        var way = new Vector3[8];
                        for (int i = 0; i < way.Length; i++)
                            way[i] = Round(i * 55f, 0.33f, 0.2f + i * Mathf.Min(2.4f, h - 0.6f) / 7f);
                        Vine(d, way, V(0f, 0f, 1f), d.Colors.Leaf, 0.1f);
                    }
                    break;
            }
            m.Paint(dark).Block(V(0f, top, 0f), V(0.86f, 0.28f, 0.86f), 0.04f);
            d.Block(V(0f, h * 0.5f, 0f), V(0.72f, h, 0.72f));
        }

        private static void BrokenColumn(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.PaleStone, 0.08f);
            float h = new[] { 1.7f, 1.05f, 0.62f, 1.3f }[d.Variant % 4];
            m.Paint(Dark(stone, 0.8f)).Block(V(0f, 0.09f, 0f), V(0.86f, 0.18f, 0.86f), 0.03f).Paint(stone).Turn(V(0f, 0.18f, 0f), 10, 0.39f, 0f, 0.39f, 0.07f, 0.31f, 0.13f);
            for (float y = 0.3f; y < h - 0.05f; y += 0.42f)
                m.Paint(d.Vary(stone, 0.07f)).Turn(V(0f, y, 0f), 12, 0.29f, 0f, 0.3f, 0.02f, 0.3f, Mathf.Min(0.4f, h - y) - 0.02f, 0.29f, Mathf.Min(0.42f, h - y));
            // The jagged end.
            for (int i = 0; i < 5; i++)
                m.Paint(d.Vary(Light(stone, 0.06f), 0.05f)).Rock(V(0f, h, 0f) + Round(i * 72f + 20f, 0.15f, 0.02f * i), V(0.26f, 0.12f + 0.09f * (i % 3), 0.24f), i + 3);
            Stones(d, V(0f, 0f, 0f), 0.5f, 8, 0.07f, 0.2f, stone);
            if (d.Variant == 1 || d.Variant == 3)
                m.Paint(d.Colors.Moss).Rock(V(0.05f, h + 0.05f, 0f), V(0.5f, 0.1f, 0.46f), 3);
            if (d.Variant == 3)
                Fern(d, V(0.36f, 0f, 0.3f), 6, 0.3f, d.Colors.Leaf);
            d.Block(0.8f, h, 0.8f);
        }

        private static void FallenColumn(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.PaleStone, 0.08f);
            float[] at = { -1.24f, -0.72f, -0.18f, 0.42f }, turn = { 2f, -3f, 5f, -14f };
            for (int i = 0; i < 4; i++)
            {
                m.Push(V(i == 3 ? 0.12f : 0f, 0.31f, at[i]), V(90f, turn[i], 0f)).Paint(d.Vary(stone, 0.07f)).Turn(Vector3.zero, 12, 0.3f, 0f, 0.31f, 0.02f, 0.31f, 0.46f, 0.3f, 0.48f).Pop();
                m.Paint(Dark(stone, 0.7f)).Rock(V(d.Dice.Between(-0.1f, 0.1f), 0.12f, at[i] + 0.5f), V(0.3f, 0.2f, 0.2f), i);
            }
            // Its capital lies a step further on.
            m.Push(V(0.16f, 0.36f, 1.0f), V(78f, 24f, 0f)).Paint(Light(stone, 0.05f)).Turn(V(0f, -0.1f, 0f), 10, 0.3f, 0f, 0.38f, 0.16f).Block(V(0f, 0.13f, 0f), V(0.74f, 0.14f, 0.74f), 0.03f).Pop();
            Stones(d, V(0f, 0f, 0f), 0.52f, 12, 0.05f, 0.16f, stone);
            if (d.Variant == 1)
            {
                m.Paint(d.Colors.Moss).Rock(V(0f, 0.6f, -0.5f), V(0.36f, 0.08f, 0.8f), 4);
                Tuft(d, V(-0.38f, 0f, 0.2f), 9, 0.26f, 0.12f, d.Colors.Leaf);
                Tuft(d, V(0.4f, 0f, -0.6f), 9, 0.22f, 0.12f, d.Colors.Leaf);
            }
            d.Block(V(0.04f, 0.3f, -0.02f), V(0.7f, 0.6f, 2.5f));
        }

        private static void Crown(PropDesign d, Vector3 at, Color gold)
        {
            PropMesh m = d.Into;
            m.Paint(gold, Metal).Hoop(at, 0.13f, 0.08f, 0.014f, 10);
            for (int i = 0; i < 5; i++)
                m.Paint(gold, Metal).Rod(at + Round(i * 72f, 0.127f, 0.06f), at + Round(i * 72f, 0.14f, 0.19f), 0.024f, 0.004f, 4).Paint(i % 2 == 0 ? new Color(0.8f, 0.08f, 0.12f) : new Color(0.1f, 0.3f, 0.85f), Glossy).Ball(at + Round(i * 72f, 0.136f, 0.045f), Vector3.one * 0.018f, 5, 3);
        }

        private static void GreatGem(PropDesign d, Vector3 at, Color color) =>
            d.Into.Shine(color, 1.7f).Turn(at, 8, 0.01f, 0f, 0.12f, 0.13f, 0.09f, 0.19f, 0.03f, 0.2f);

        private static void Mask(PropDesign d, Vector3 at, Vector3 euler, Color gold)
        {
            PropMesh m = d.Into.Push(at, euler);
            m.Paint(gold, Metal).Ball(V(0f, 0f, -0.03f), V(0.12f, 0.17f, 0.09f), 8, 6, -1f, 1f);
            m.Paint(d.Colors.Soot).Box(V(-0.045f, 0.03f, 0.052f), V(0.05f, 0.022f, 0.02f), V(0f, 0f, 10f)).Box(V(0.045f, 0.03f, 0.052f), V(0.05f, 0.022f, 0.02f), V(0f, 0f, -10f)).Box(V(0f, -0.075f, 0.045f), V(0.07f, 0.014f, 0.02f));
            m.Paint(gold, Metal).Rod(V(0f, 0.04f, 0.05f), V(0f, -0.035f, 0.075f), 0.012f, null, 4);
            m.Pop();
        }

        private static void Pickaxe(PropDesign d, Vector3 foot, Vector3 euler, float length)
        {
            d.Thing("pickaxe", () =>
            {
                PropMesh m = d.Into.Push(foot, euler);
                m.Paint(d.Colors.PaleWood).Rod(V(0f, 0f, 0f), V(0f, length, 0f), 0.02f, null, 6);
                m.Paint(d.Colors.Iron, Metal).Path(new[] { V(-0.3f, length - 0.1f, 0f), V(-0.12f, length - 0.02f, 0f), V(0.12f, length - 0.02f, 0f), V(0.3f, length - 0.1f, 0f) }, 0.028f, 0.008f, 4);
                m.Pop();
            });
        }

        private static void Pedestal(PropDesign d)
        {
            PropMesh m = d.Into;
            Plinth(d, 0.66f, 0.66f, 1.0f, d.Vary(d.Colors.PaleStone, 0.05f));
            Color gold = d.Colors.Gold;
            m.Paint(d.Colors.Cloth).Block(V(0f, 1.03f, 0f), V(0.36f, 0.07f, 0.36f), 0.03f, V(0f, 45f, 0f));
            const float y = 1.06f;
            switch (d.Variant)
            {
                case 0: Goblet(d, V(0f, y, 0f), gold, 0.3f); break;
                case 1: d.Thing("circlet", () => Crown(d, V(0f, y, 0f), gold)); break;
                case 2:   // a great gem
                    m.Paint(gold, Metal).Turn(V(0f, y, 0f), 6, 0.08f, 0f, 0.03f, 0.05f, 0.07f, 0.09f);
                    d.Thing("great_gem", () => GreatGem(d, V(0f, y + 0.07f, 0f), CrystalColor(d)));
                    break;
                case 3: d.Thing("golden_mask", () => Mask(d, V(0f, y + 0.18f, 0.02f), V(-14f, 0f, 0f), gold)); break;
                default:   // a golden idol
                    d.Thing("golden_idol", () => Figure(d, V(0f, y, 0f), 0f, 0.18f, gold, Pose.Offering, Head.Crown, true, Metal));
                    break;
            }
            d.Shines(V(0f, 1.75f, 0.1f), d.LightOr(new Color(1f, 0.85f, 0.5f)), 0.6f, 4.5f);
            d.Block(0.62f, 1.3f, 0.62f);
        }

        /// <summary>Signs cut into stone that shine: <paramref name="count"/> of them below each other.</summary>
        private static void Runes(PropDesign d, Vector3 top, float size, int count, float step, Color color, float strength)
        {
            PropMesh m = d.Into;
            m.Shine(color, strength);
            for (int i = 0; i < count; i++)
            {
                Vector3 c = top + V(0f, -i * step, 0f);
                float s = size * 0.5f, w = size * 0.13f;
                void L(float x0, float y0, float x1, float y1) => Strip(m, c + V(x0 * s, y0 * s, 0f), c + V(x1 * s, y1 * s, 0f), w, 0.012f);
                switch (d.Dice.Between(0, 6))
                {
                    case 0: L(0f, -1f, 0f, 1f); L(0f, 1f, 0.6f, 0.4f); L(0f, 0.2f, 0.6f, -0.4f); break;
                    case 1: L(-0.5f, -1f, -0.5f, 1f); L(0.5f, -1f, 0.5f, 1f); L(-0.5f, 0.6f, 0.5f, -0.2f); break;
                    case 2: L(0f, -1f, 0f, 1f); L(-0.6f, 0.3f, 0f, 1f); L(0.6f, 0.3f, 0f, 1f); break;
                    case 3: L(-0.5f, 1f, 0.5f, 0f); L(0.5f, 0f, -0.5f, -1f); break;
                    case 4: L(-0.5f, -1f, 0.5f, 1f); L(0.5f, -1f, -0.5f, 1f); break;
                    case 5: L(0f, 1f, 0.6f, 0f); L(0.6f, 0f, 0f, -1f); L(0f, -1f, -0.6f, 0f); L(-0.6f, 0f, 0f, 1f); break;
                    default: L(-0.4f, -1f, -0.4f, 1f); L(-0.4f, 1f, 0.5f, 0.5f); L(0.5f, 0.5f, -0.4f, 0f); L(-0.4f, 0f, 0.5f, -1f); break;
                }
            }
        }

        private static void Obelisk(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Variant == 1 ? d.Colors.DarkRock : d.Variant == 3 ? d.Colors.PaleStone : d.Colors.DarkStone), glow = d.LightOr(d.Colors.Magic);
            m.Paint(Dark(stone, 0.8f)).Block(V(0f, 0.12f, 0f), V(1.06f, 0.24f, 1.06f), 0.04f).Paint(stone).Block(V(0f, 0.34f, 0f), V(0.82f, 0.22f, 0.82f), 0.03f);
            if (d.Variant == 2)
            {   // broken, the upper part floats
                m.Post(V(0f, 0.44f, 0f), V(0.56f, 1.2f, 0.56f), default, new Vector2(0.86f, 0.86f));
                m.Push(V(0.03f, 1.86f, 0f), V(5f, 14f, -4f)).Post(Vector3.zero, V(0.46f, 0.9f, 0.46f), default, new Vector2(0.82f, 0.82f)).Post(V(0f, 0.9f, 0f), V(0.38f, 0.34f, 0.38f), default, new Vector2(0.02f, 0.02f)).Pop();
                for (int i = 0; i < 5; i++)
                    m.Rock(Round(i * 72f, 0.24f, 1.75f + (i % 2) * 0.07f), Vector3.one * 0.09f, i);
                m.Shine(glow, 2.2f).Ball(V(0f, 1.75f, 0f), Vector3.one * 0.07f, 6, 4);
            }
            else
                m.Post(V(0f, 0.44f, 0f), V(0.56f, 2.36f, 0.56f), default, new Vector2(0.7f, 0.7f)).Paint(d.Variant == 3 ? d.Colors.Gold : Light(stone, 0.1f), d.Variant == 3 ? Metal : Matte).Post(V(0f, 2.8f, 0f), V(0.392f, 0.46f, 0.392f), default, new Vector2(0.02f, 0.02f));
            float lean = Mathf.Atan2(0.56f * 0.15f, 2.36f) * Mathf.Rad2Deg;
            for (int i = 0; i < 4; i++)
            {
                m.Push(default, V(0f, i * 90f, 0f));
                m.Push(V(0f, 0.44f, 0.283f), V(-lean, 0f, 0f));
                Runes(d, V(0f, d.Variant == 2 ? 0.95f : 1.9f, 0f), 0.24f, d.Variant == 2 ? 3 : 5, 0.36f, glow, 1.8f);
                m.Pop().Pop();
            }
            d.Shines(V(0f, 1.7f, 0f), glow, 0.8f);
            d.Block(0.8f, 3f, 0.8f);
        }

        private static void Runestone(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.Rock), glow = d.LightOr(d.Colors.Magic);
            float h = d.Variant == 1 ? 1.4f : 1.86f;
            // A tall flat stone, rough at the edges.
            var outline = new Vector2[9];
            for (int i = 0; i < 9; i++)
            {
                float a = i / 8f * Mathf.PI, r = d.Dice.Between(0.92f, 1.06f);
                outline[i] = new Vector2(Mathf.Cos(a) * 0.46f * r, i == 0 || i == 8 ? 0f : h * (0.42f + 0.56f * Mathf.Sin(a) * r));
            }
            m.Push(Vector3.zero, V(-3f, 0f, d.Variant == 3 ? 6f : 0f));
            m.Paint(Dark(stone, 0.85f));
            PlateAt(m, outline, V(0f, 0f, -0.03f), 0.34f);
            m.Paint(stone);
            PlateAt(m, Scaled(outline, 0.86f, 0.93f), V(0f, 0.03f, 0.02f), 0.32f);
            float front = 0.186f;
            if (d.Variant % 2 == 0)
            {
                m.Shine(glow, 1.8f);
                Ring(m, V(0f, h * 0.62f, front - 0.01f), 0.23f, 0.02f, V(90f, 0f, 0f), 12);
                Runes(d, V(0f, h * 0.62f, front), 0.26f, 1, 0f, glow, 2f);
                Runes(d, V(-0.17f, h * 0.3f, front), 0.15f, 2, 0.2f, glow, 1.8f);
                Runes(d, V(0.17f, h * 0.3f, front), 0.15f, 2, 0.2f, glow, 1.8f);
            }
            else
            {
                Runes(d, V(-0.13f, h * 0.76f, front), 0.18f, d.Variant == 1 ? 4 : 5, 0.25f, glow, 1.8f);
                Runes(d, V(0.13f, h * 0.76f, front), 0.18f, d.Variant == 1 ? 4 : 5, 0.25f, glow, 1.8f);
            }
            m.Pop();
            m.Paint(d.Colors.Moss).Rock(V(0.28f, 0.06f, 0.18f), V(0.4f, 0.14f, 0.22f), 4);
            Stones(d, Vector3.zero, 0.32f, 6, 0.06f, 0.14f, stone);
            d.Shines(V(0f, h * 0.7f, 0.5f), glow, 0.7f);
            d.Block(0.94f, h * 0.95f, 0.4f);
        }

        private static void StandingMirror(PropDesign d)
        {
            PropMesh m = d.Into;
            Color frame = d.Variant == 1 ? d.Colors.Silver : d.Variant == 2 ? d.Colors.DarkWood : d.Colors.Gold;
            PaintFinish finish = d.Variant == 2 ? Matte : Metal;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(frame, finish).Post(V(s * 0.44f, 0.05f, 0f), V(0.055f, 1.4f, 0.055f)).Turn(V(s * 0.44f, 1.45f, 0f), 6, 0.03f, 0f, 0.045f, 0.03f, 0f, 0.12f).Box(V(s * 0.44f, 0.04f, 0f), V(0.09f, 0.08f, 0.62f));
            m.Paint(frame, finish).Box(V(0f, 0.18f, 0f), V(0.86f, 0.06f, 0.05f));
            m.Push(V(0f, 1.18f, 0.02f), V(-7f, 0f, 0f));
            var oval = new Vector2[16];
            for (int i = 0; i < 16; i++)
            {
                float a = i * 22.5f * Mathf.Deg2Rad;
                oval[i] = new Vector2(Mathf.Sin(a) * 0.35f, Mathf.Cos(a) * 0.86f);
            }
            m.Paint(Dark(frame, 0.7f), finish);
            PlateAt(m, oval, V(0f, 0f, -0.02f), 0.03f);
            m.Paint(frame, finish);
            FrameAlong(m, oval, Vector3.zero, 0.08f, 0.06f);
            Color glass = Mix(d.Colors.Silver, d.Colors.Ice, 0.5f);
            if (d.Variant == 1)
                m.Shine(d.LightOr(d.Colors.Magic), 0.9f);
            else
                m.Paint(glass, Metal);
            PlateAt(m, Scaled(oval, 0.9f, 0.95f), V(0f, 0f, 0.004f), 0.02f);
            m.Paint(Light(glass, 0.4f), Glossy);
            Strip(m, V(-0.18f, 0.1f, 0.016f), V(0.06f, 0.52f, 0.016f), 0.05f, 0.004f);
            if (d.Variant == 2)
            {   // cracked
                m.Paint(d.Colors.Soot);
                for (int i = 0; i < 7; i++)
                    Strip(m, V(0.06f, 0.1f, 0.017f), V(0.06f, 0.1f, 0.017f) + Quaternion.Euler(0f, 0f, i * 51f + 10f) * V(0f, d.Dice.Between(0.16f, 0.3f), 0f), 0.008f, 0.004f);
                m.Paint(glass, Metal);
                PlateAt(m, Regular(3, 0.06f), V(0.1f, -1.13f, 0.18f), 0.006f, V(-80f, 20f, 0f));
            }
            m.Pop();
            if (d.Variant == 1)
                d.Shines(V(0f, 1.3f, 0.5f), d.LightOr(d.Colors.Magic), 0.6f, 5f);
            d.Block(0.92f, 1.9f, 0.3f);
        }

        private static void Sundial(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.PaleStone, 0.06f);
            m.Paint(Dark(stone, 0.8f)).Turn(Vector3.zero, 8, 0.46f, 0f, 0.46f, 0.1f, 0.38f, 0.1f, 0.38f, 0.18f);
            m.Paint(stone).Turn(V(0f, 0.18f, 0f), 8, 0.2f, 0f, 0.15f, 0.08f, 0.13f, 0.4f, 0.24f, 0.6f);
            m.Paint(Light(stone, 0.06f)).Turn(V(0f, 0.78f, 0f), 12, 0.42f, 0f, 0.46f, 0.05f, 0.46f, 0.11f);
            m.Paint(d.Colors.Brass, Metal);
            Disc(m, V(0f, 0.896f, 0f), 0.38f, 12);
            m.Paint(d.Colors.Ink);
            for (int i = 0; i < 12; i++)
                m.Push(V(0f, 0.901f, 0f), V(0f, i * 30f, 0f)).Box(V(0f, 0f, 0.32f), V(i % 3 == 0 ? 0.03f : 0.014f, 0.004f, i % 3 == 0 ? 0.09f : 0.06f)).Pop();
            m.Paint(d.Colors.Brass, Metal).Push(V(0f, 0.9f, 0f), V(0f, d.Variant == 1 ? 40f : 0f, 0f));
            PlateAt(m, new[] { new Vector2(-0.2f, 0f), new Vector2(0.18f, 0.3f), new Vector2(0.18f, 0f) }, Vector3.zero, 0.016f, V(0f, 90f, 0f));
            m.Pop();
            if (d.Variant == 1)
            {
                m.Paint(d.Colors.Moss).Rock(V(0.24f, 0.88f, 0.2f), V(0.3f, 0.08f, 0.26f), 2);
                Vine(d, new[] { V(0.4f, 0.02f, 0.2f), V(0.24f, 0.3f, 0.14f), V(0.2f, 0.62f, 0.16f), V(0.42f, 0.86f, 0.22f) }, V(0.5f, 0f, 1f), d.Colors.Leaf, 0.08f);
            }
            d.Block(0.8f, 0.92f, 0.8f);
        }

        private static void Fountain(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.PaleStone, 0.05f), water = Mix(d.Colors.Water, d.Colors.Ice, 0.45f), glow = d.LightOr(new Color(0.5f, 0.85f, 1f));
            int sides = d.Variant == 1 ? 4 : d.Variant == 2 ? 6 : 10;
            float round = sides == 4 ? 45f : 0f;
            m.Push(default, V(0f, round, 0f));
            m.Paint(Dark(stone, 0.8f)).Turn(Vector3.zero, sides, 1.02f, 0f, 1.02f, 0.09f);
            m.Paint(stone).Turn(V(0f, 0.09f, 0f), sides, 0.86f, 0f, 0.86f, 0.08f, 0.8f, 0.12f, 0.8f, 0.3f, 0.92f, 0.36f, 0.92f, 0.46f, 0.74f, 0.46f, 0.74f, 0.28f);
            m.Shine(water, 0.45f);
            Disc(m, V(0f, 0.45f, 0f), 0.75f, sides);
            m.Pop();
            m.Paint(stone).Turn(V(0f, 0.3f, 0f), 8, 0.2f, 0f, 0.12f, 0.14f, 0.1f, 0.5f, 0.2f, 0.66f);
            m.Paint(Light(stone, 0.05f)).Turn(V(0f, 0.92f, 0f), 10, 0.2f, 0f, 0.46f, 0.14f, 0.46f, 0.2f, 0.36f, 0.2f, 0.34f, 0.15f);
            m.Shine(water, 0.6f);
            Disc(m, V(0f, 1.1f, 0f), 0.36f, 10);
            // What stands in the middle.
            if (d.Variant == 3)
            {
                m.Paint(stone).Turn(V(0f, 1.1f, 0f), 8, 0.08f, 0f, 0.06f, 0.06f, 0.05f, 0.24f, 0.09f, 0.3f);
                m.Shine(glow, 1.6f).Ball(V(0f, 1.56f, 0f), Vector3.one * 0.17f, 9, 6);
            }
            else
            {
                m.Paint(stone).Turn(V(0f, 1.1f, 0f), 8, 0.09f, 0f, 0.05f, 0.1f, 0.05f, 0.3f, 0.12f, 0.38f, 0.05f, 0.46f, 0f, 0.58f);
                m.Shine(water, 1.1f);
                for (int i = 0; i < 6; i++)
                    m.Path(new[] { V(0f, 1.5f, 0f) + Round(i * 60f, 0.05f), Round(i * 60f, 0.16f, 1.58f), Round(i * 60f, 0.26f, 1.44f), Round(i * 60f, 0.3f, 1.1f) }, 0.014f, 0.009f, 4);
            }
            m.Shine(water, 0.9f);
            for (int i = 0; i < 8; i++)   // it runs over
                m.Path(new[] { Round(i * 45f, 0.45f, 1.12f), Round(i * 45f, 0.52f, 1.02f), Round(i * 45f, 0.55f, 0.45f) }, 0.016f, 0.012f, 4);
            m.Paint(Light(water, 0.6f), Glossy);
            for (int i = 0; i < 8; i++)
                Disc(m, Round(i * 45f, 0.55f, 0.456f), 0.05f, 6);
            Coins(d, V(0.2f, 0.452f, 0.62f), 0.1f, 5, d.Colors.Gold, 0.002f);
            d.Shines(V(0f, 1.8f, 0f), glow, 0.8f);
            d.Block(V(0f, 0.28f, 0f), V(1.8f, 0.56f, 1.8f));
            d.Block(V(0f, 0.9f, 0f), V(0.8f, 1.2f, 0.8f));
        }

        /// <summary>An outline made larger or smaller.</summary>
        private static Vector2[] Times(this Vector2[] outline, float size) => Scaled(outline, size, size);
    }
}
