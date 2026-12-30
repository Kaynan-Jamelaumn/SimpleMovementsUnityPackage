using UnityEngine;

namespace ProceduralDungeon
{
    // Wizards' towers, laboratories, forbidden altars and the void between the stars.
    public static partial class PropModels
    {
        private static void Magic()
        {
            string g = "Magic";
            Add(DungeonPrimitive.Cauldron, "Cauldron", g, 3, Stands(1.24f, 1.24f, 1.24f), Cauldron);
            Add(DungeonPrimitive.ArcaneOrb, "Arcane Orb", g, 3, Stands(0.9f, 0.9f, 1.66f), ArcaneOrb);
            Add(DungeonPrimitive.MagicCircle, "Magic Circle", g, 4, Covers(2.64f, 2.64f), MagicCircle);
            Add(DungeonPrimitive.BloodAltar, "Blood Altar", g, 2, Stands(1.8f, 1.2f, 1.44f), BloodAltar);
            Add(DungeonPrimitive.CursedAltar, "Cursed Altar", g, 2, Stands(1.8f, 1.2f, 1.9f), CursedAltar);
            Add(DungeonPrimitive.CrystalBall, "Crystal Ball", g, 3, Stands(0.96f, 0.96f, 1.3f), CrystalBall);
            Add(DungeonPrimitive.Telescope, "Telescope", g, 2, Stands(1.24f, 1.24f, 2.06f), Telescope);
            Add(DungeonPrimitive.Orrery, "Orrery", g, 2, Stands(1.5f, 1.5f, 1.7f), Orrery);
            Add(DungeonPrimitive.Globe, "Globe", g, 3, Stands(0.86f, 0.86f, 1.3f), Globe);
            Add(DungeonPrimitive.OwlPerch, "Owl on its Perch", g, 3, Stands(0.64f, 0.6f, 1.74f), OwlPerch);
            Add(DungeonPrimitive.Trunk, "Travelling Trunk", g, 4, new PropBox(-0.52f, 0.52f, 0f, 1.0f, -0.48f, 0.34f, PropBody.Solid), Trunk);
            Add(DungeonPrimitive.StarChart, "Chart of the Stars", g, 3, OnWall(1.76f, 0.9f, 2.4f, 0.05f, 0.1f), StarChart);
            Add(DungeonPrimitive.ScrollRack, "Rack of Scrolls", g, 2, Stands(1.28f, 0.54f, 1.74f), ScrollRack, books: true);
            Add(DungeonPrimitive.PotionShelf, "Shelf of Potions", g, 3, OnWall(1.4f, 0.9f, 2.14f, 0.05f, 0.34f), PotionShelf);
            Add(DungeonPrimitive.Desk, "Writing Desk", g, 3, Stands(1.6f, 0.9f, 1.4f), WritingDesk, books: true);

            g = "Beyond the Stars";
            Add(DungeonPrimitive.StarMote, "Star", g, 3, Hangs(0.86f, 0.86f, 1.3f, 3.5f), StarMote);
            Add(DungeonPrimitive.StarCrystal, "Star Crystal", g, 3, Stands(1.04f, 1.04f, 2.06f), StarCrystal);
            Add(DungeonPrimitive.FloatingRocks, "Floating Rocks", g, 4, Stands(1.1f, 1.1f, 2.3f), FloatingRocks);
            Add(DungeonPrimitive.FloatingCube, "Floating Cube", g, 3, Stands(1.04f, 1.04f, 1.94f), FloatingCube);
            Add(DungeonPrimitive.MoonPillar, "Pillar of the Moon", g, 4, Stands(0.9f, 0.9f, 2.64f), MoonPillar);
            Add(DungeonPrimitive.Hourglass, "Great Hourglass", g, 2, Stands(0.96f, 0.96f, 1.66f), Hourglass);
            Add(DungeonPrimitive.Rift, "Rift", g, 3, Stands(1.12f, 1.0f, 2.5f), Rift);
            Add(DungeonPrimitive.Constellation, "Constellation", g, 4, Covers(2.5f, 2.5f), Constellation);
        }

        // ------------------------------------------------------------------ the magician's rooms

        /// <summary>A strip of light on the floor from <paramref name="a"/> to <paramref name="b"/>.</summary>
        private static void Line(PropMesh m, Vector3 a, Vector3 b, float width, float thick = 0.006f)
        {
            Vector3 along = b - a;
            m.Box((a + b) * 0.5f, V(width, thick, along.magnitude), V(0f, Mathf.Atan2(along.x, along.z) * Mathf.Rad2Deg, 0f));
        }

        private static void FloorRing(PropMesh m, float radius, float width, float y, int sides = 28)
        {
            for (int i = 0; i < sides; i++)
                Line(m, Round(i * 360f / sides, radius, y), Round((i + 1.03f) * 360f / sides, radius, y), width);
        }

        private static void Cauldron(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Colors.Iron), brew = d.LightOr(d.Variant == 0 ? d.Colors.Poison : d.Variant == 1 ? d.Colors.Magic : d.Colors.Curse);
            for (int i = 0; i < 3; i++)
                m.Paint(iron, Metal).Path(new[] { Round(i * 120f, 0.32f, 0.36f), Round(i * 120f, 0.46f, 0.2f), Round(i * 120f, 0.42f, 0f) }, 0.05f, 0.04f, 6);
            m.Paint(iron, Metal).Turn(V(0f, 0.2f, 0f), 13, 0.2f, 0f, 0.42f, 0.1f, 0.52f, 0.3f, 0.5f, 0.5f, 0.42f, 0.62f, 0.49f, 0.68f, 0.49f, 0.72f, 0.41f, 0.72f, 0.4f, 0.55f);
            for (int s = -1; s <= 1; s += 2)
                Ring(m, V(s * 0.52f, 0.72f, 0f), 0.08f, 0.02f, V(90f, 0f, 0f), 8);
            m.Shine(brew, 1.9f);
            Disc(m, V(0f, 0.82f, 0f), 0.42f, 13);
            for (int i = 0; i < 9; i++)
            {
                float r = d.Dice.Between(0.03f, 0.08f);
                m.Shine(Light(brew, 0.25f), 2.4f).Ball(Round(i * 137.5f, 0.32f * Mathf.Sqrt(i / 9f), 0.815f), V(r, r * 0.8f, r), 7, 4, 0f, 1f);
            }
            // The fire below, a ladle, what went over the rim.
            for (int i = 0; i < 6; i++)
                m.Paint(d.Vary(d.Colors.Bark)).Rod(Round(i * 60f, 0.36f, 0.03f), Round(i * 60f + 170f, 0.08f, 0.08f), 0.035f, 0.03f, 5);
            m.Shine(d.Colors.Ember, 2.2f);
            for (int i = 0; i < 7; i++)
                m.Rock(Round(i * 51f, 0.13f, 0.04f), Vector3.one * 0.08f, i);
            m.Paint(d.Colors.PaleWood).Rod(V(0.1f, 0.8f, 0.1f), V(0.36f, 1.18f, 0.3f), 0.016f, null, 6);
            m.Shine(brew, 1.6f);
            for (int i = 0; i < 4; i++)
                m.Path(new[] { Round(i * 80f + 20f, 0.485f, 0.925f), Round(i * 80f + 20f, 0.5f, 0.86f), Round(i * 80f + 20f, 0.525f, 0.72f - 0.05f * i) }, 0.018f, 0.012f, 5);
            d.Burns(V(0f, 1.3f, 0f), 0.75f);
            d.Block(1.04f, 0.92f, 1.04f);
        }

        private static void ArcaneOrb(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.DarkStone), glow = d.LightOr(d.Colors.Magic), metal = d.Colors.Brass;
            m.Paint(stone).Turn(Vector3.zero, 8, 0.4f, 0f, 0.4f, 0.09f, 0.3f, 0.13f, 0.3f, 0.19f, 0.16f, 0.26f, 0.13f, 0.68f, 0.24f, 0.8f, 0.27f, 0.88f);
            m.Shine(glow, 1.6f);
            for (int i = 0; i < 4; i++)
                m.Push(default, V(0f, i * 90f + 22.5f, 0f)).Box(V(0f, 0.48f, 0.137f), V(0.03f, 0.22f, 0.012f)).Pop();
            for (int i = 0; i < 4; i++)   // claws
                m.Paint(metal, Metal).Path(new[] { Round(i * 90f, 0.2f, 0.86f), Round(i * 90f, 0.3f, 0.98f), Round(i * 90f, 0.3f, 1.12f), Round(i * 90f, 0.22f, 1.22f) }, 0.03f, 0.006f, 5);
            PropPart orb = d.Moving("Orb", V(0f, 1.22f, 0f), V(0f, 14f, 0f), 0.035f);
            d.Draw(orb, () =>
            {
                d.Into.Shine(glow, 2.2f).Ball(Vector3.zero, Vector3.one * 0.19f, 12, 8);
                if (d.Variant == 1)
                    for (int i = 0; i < 2; i++)
                        Ring(d.Into.Paint(metal, Metal), Vector3.zero, 0.29f - i * 0.03f, 0.018f, V(i * 70f + 30f, i * 80f, 0f), 18);
                else if (d.Variant == 2)
                    for (int i = 0; i < 6; i++)
                        d.Into.Shine(Light(glow, 0.4f), 2.6f).Rock(Round(i * 60f, 0.31f, 0.05f * (i % 3 - 1)), Vector3.one * 0.05f, i);
            });
            d.Shines(V(0f, 1.3f, 0f), glow, 0.75f);
            d.Block(0.6f, 1.4f, 0.6f);
        }

        private static void MagicCircle(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = d.LightOr(d.Colors.Magic);
            m.Shine(glow, 1.7f);
            FloorRing(m, 1.26f, 0.05f, 0.012f, 32);
            FloorRing(m, 1.06f, 0.025f, 0.012f, 32);
            int points = new[] { 7, 9, 8, 10 }[d.Variant % 4], step = new[] { 3, 2, 3, 3 }[d.Variant % 4];
            for (int i = 0; i < points; i++)
                Line(m, Round(i * 360f / points, 1.04f, 0.017f), Round((i + step) * 360f / points, 1.04f, 0.017f), 0.03f, 0.005f);
            for (int i = 0; i < 16; i++)
            {   // signs between the two rings
                m.Push(Round(i * 22.5f + 11f, 1.16f, 0.012f), V(0f, i * 22.5f + 11f, 0f));
                int sign = (i * 7 + d.Variant * 3) % 5;
                Line(m, V(0f, 0f, -0.06f), V(0f, 0f, 0.06f), 0.016f);
                if (sign != 0)
                    Line(m, V(0f, 0.001f, 0.06f), V(sign % 2 == 0 ? 0.05f : -0.05f, 0.001f, 0.01f), 0.015f);
                if (sign > 2)
                    Line(m, V(-0.045f, 0.001f, -0.05f), V(0.045f, 0.001f, -0.03f), 0.015f);
                m.Pop();
            }
            m.Shine(Light(glow, 0.35f), 2.2f);
            FloorRing(m, 0.3f, 0.03f, 0.028f, 14);
            if (d.Variant % 2 == 1)
                for (int i = 0; i < points; i++)
                {
                    Vector3 p = Round(i * 360f / points, 1.04f, 0.026f);
                    m.Turn(p, 8, 0.07f, 0f, 0.07f, 0.004f);
                }
            d.Shines(V(0f, 0.6f, 0f), glow, 0.6f);
        }

        private static void DarkAltar(PropDesign d, Color stone, Color glow, bool blood)
        {
            PropMesh m = d.Into;
            m.Paint(Dark(stone, 0.8f)).Block(V(0f, 0.07f, 0f), V(1.76f, 0.14f, 1.12f), 0.02f);
            m.Paint(stone).Post(V(0f, 0.14f, 0f), V(1.5f, 0.7f, 0.86f), default, new Vector2(0.88f, 0.88f));
            m.Paint(d.Vary(Light(stone, 0.06f))).Block(V(0f, 0.92f, 0f), V(1.74f, 0.16f, 1.08f), 0.04f);
            for (int s = -1; s <= 1; s += 2)
            {   // teeth of stone at the corners
                for (int k = -1; k <= 1; k += 2)
                    m.Paint(Dark(stone, 0.7f)).Post(V(s * 0.74f, 0.14f, k * 0.42f), V(0.16f, 0.66f, 0.16f), V(0f, 45f, 0f), new Vector2(0.6f, 0.6f));
                Skull(d, V(s * 0.38f, 0.4f, 0.405f), V(0f, 0f, 0f), 1.05f, d.Colors.OldBone, false);
            }
            // What shines on it is a part of its own: it goes out when the altar has been paid.
            PropPart shine = d.Part("Glow", Vector3.zero);
            d.Draw(shine, () =>
            {
                PropMesh g = d.Into.Shine(glow, 2f);
                g.Push(V(0f, 0.5f, 0.402f), V(-4f, 0f, 0f));   // an eye that watches
                for (int s = -1; s <= 1; s += 2)
                    for (int k = -1; k <= 1; k += 2)
                        g.Box(V(s * 0.1f, k * 0.05f, 0f), V(0.23f, 0.026f, 0.03f), V(0f, 0f, -s * k * 27f));
                PlateAt(g, Scaled(Diamond, 0.05f, 0.15f), V(0f, 0f, 0.004f), 0.03f);
                for (int i = -1; i <= 1; i++)
                    g.Box(V(i * 0.11f, 0.17f - Mathf.Abs(i) * 0.03f, 0f), V(0.022f, 0.09f, 0.03f), V(0f, 0f, -i * 28f));
                g.Pop();
                for (int s = -1; s <= 1; s += 2)
                    for (int k = 0; k < 2; k++)
                        d.Into.Flame(V(s * (0.72f - k * 0.12f), 1.13f + k * 0.06f, 0.36f - k * 0.05f), 0.11f, Light(glow, 0.2f), 3f);
                if (blood)
                {
                    g.Shine(glow, 1.1f);
                    Disc(g, V(0f, 1.066f, 0f), 0.31f, 12, 0.76f);
                    for (int i = 0; i < 4; i++)
                        g.Path(new[] { V(-0.24f + i * 0.17f, 1.01f, 0.555f), V(-0.24f + i * 0.17f, 0.9f, 0.556f), V(-0.23f + i * 0.17f, 0.78f - (i % 3) * 0.09f, 0.548f) }, 0.022f, 0.012f, 5);
                }
            });
            for (int s = -1; s <= 1; s += 2)
                for (int k = 0; k < 2; k++)
                    m.Paint(blood ? d.Colors.Wax : d.Colors.Soot * 2f).Turn(V(s * (0.72f - k * 0.12f), 1.0f, 0.36f - k * 0.05f), 7, 0.045f, 0f, 0.038f, 0.12f + k * 0.06f);
        }

        private static void BloodAltar(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = d.LightOr(d.Colors.Blood), stone = d.Vary(Mix(d.Colors.DarkStone, d.Colors.Blood, 0.22f));
            DarkAltar(d, stone, Light(glow, 0.05f), true);
            // The bowl in the slab.
            m.Paint(Dark(stone, 0.55f));
            for (int i = 0; i < 14; i++)
            {
                Vector3 a = Round(i * 360f / 14f, 0.36f, 1.03f), b = Round((i + 1) * 360f / 14f, 0.36f, 1.03f);
                a.z *= 0.76f;
                b.z *= 0.76f;
                m.Rod(a, b, 0.05f, null, 5);
            }
            // The knife.
            m.Push(V(0.52f, 1.02f, 0.06f), V(0f, d.Variant == 0 ? 26f : -30f, 0f));
            m.Paint(d.Colors.Steel, Metal);
            m.Quad(V(-0.022f, 0.004f, 0.02f), V(0.022f, 0.004f, 0.02f), V(0.004f, 0.004f, 0.27f), V(-0.004f, 0.004f, 0.27f), Vector3.up);
            m.Paint(d.Colors.Gold, Metal).Box(V(0f, 0.012f, 0.01f), V(0.1f, 0.022f, 0.024f)).Paint(d.Colors.Leather).Box(V(0f, 0.012f, -0.06f), V(0.026f, 0.022f, 0.12f)).Pop();
            if (d.Variant == 1)
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(d.Colors.OldBone).Path(new[] { V(s * 0.6f, 1.0f, -0.4f), V(s * 0.76f, 1.2f, -0.42f), V(s * 0.72f, 1.4f, -0.36f) }, 0.06f, 0.008f, 6);
            d.Shines(V(0f, 1.6f, 0.4f), glow, 0.75f);
            d.Block(1.7f, 1f, 1.06f);
        }

        private static void CursedAltar(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = d.LightOr(d.Colors.Curse), stone = d.Vary(Mix(d.Colors.DarkStone, d.Colors.Soot, 0.5f));
            DarkAltar(d, stone, glow, false);
            // Horns that hold the burning thing.
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(d.Variant == 0 ? d.Colors.OldBone : d.Colors.Soot * 2f)).Path(new[] { V(s * 0.3f, 1.0f, -0.2f), V(s * 0.5f, 1.2f, -0.2f), V(s * 0.48f, 1.5f, -0.18f), V(s * 0.28f, 1.72f, -0.14f) }, 0.075f, 0.01f, 6);
            Skull(d, V(0f, 1.0f, -0.18f), V(-8f, 0f, 0f), 1.5f, d.Colors.OldBone);
            PropPart fire = d.Moving("Curse", V(0f, 1.56f, -0.16f), V(0f, 40f, 0f), 0.04f, 0f, 3f);
            d.Draw(fire, () =>
            {
                d.Into.Shine(glow, 2.4f).Ball(Vector3.zero, Vector3.one * 0.1f, 8, 6);
                for (int i = 0; i < 6; i++)
                    d.Into.Leaf(Round(i * 60f, 0.05f, 0f), Round(i * 60f + 40f, 0.17f, 0.13f), 0.06f, 0.02f, 2);
            });
            m.Paint(d.Colors.Soot);
            for (int i = 0; i < 5; i++)
                m.Box(V(-0.5f + i * 0.22f, 1.003f, 0.2f + 0.04f * (i % 2)), V(0.03f, 0.006f, 0.16f), V(0f, i * 40f, 0f));
            d.Shines(V(0f, 1.8f, 0.3f), glow, 0.75f);
            d.Block(1.7f, 1f, 1.06f);
        }

        private static void CrystalBall(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = d.LightOr(d.Variant == 0 ? d.Colors.Magic : d.Variant == 1 ? d.Colors.OtherFlower : d.Colors.Curse), cloth = d.Vary(d.Variant == 1 ? d.Colors.Cloth : d.Colors.OtherCloth);
            // A round table under a cloth with stars on it.
            m.Paint(cloth);
            const int folds = 16;
            for (int i = 0; i < folds; i++)
            {
                float a = i * 360f / folds, b = (i + 1) * 360f / folds, ra = i % 2 == 0 ? 0.45f : 0.38f, rb = i % 2 == 0 ? 0.38f : 0.45f;
                m.Paint(i % 2 == 0 ? cloth : Dark(cloth, 0.85f)).Quad(Round(a, 0.36f, 0.76f), Round(b, 0.36f, 0.76f), Round(b, rb, 0.03f), Round(a, ra, 0.03f), Round((a + b) * 0.5f, 1f));
            }
            m.Paint(Light(cloth, 0.06f));
            Disc(m, V(0f, 0.762f, 0f), 0.362f, 16);
            m.Paint(d.Colors.Gold, Metal);
            for (int i = 0; i < 8; i++)
            {
                m.Push(Round(i * 45f + 11f, 0.425f, 0.16f + 0.08f * (i % 2)), V(-7f, i * 45f + 11f, 0f));
                Star(m, Vector3.zero, 0.04f, 0.02f);
                m.Pop();
            }
            m.Paint(d.Colors.Brass, Metal).Turn(V(0f, 0.765f, 0f), 9, 0.15f, 0f, 0.13f, 0.03f, 0.09f, 0.06f, 0.12f, 0.1f);
            for (int i = 0; i < 4; i++)
                m.Path(new[] { Round(i * 90f, 0.11f, 0.85f), Round(i * 90f, 0.17f, 0.92f), Round(i * 90f, 0.165f, 1.0f) }, 0.016f, 0.005f, 5);
            m.Shine(glow, 1.5f).Ball(V(0f, 1.02f, 0f), Vector3.one * 0.17f, 12, 8);
            m.Shine(Light(glow, 0.6f), 3f).Ball(V(0f, 1.02f, 0f), Vector3.one * 0.05f, 6, 4);
            if (d.Variant == 1)
                Candle(d, V(0.26f, 0.765f, 0.06f), 0.12f);
            else if (d.Variant == 2)
                Skull(d, V(-0.24f, 0.765f, 0.1f), V(0f, -20f, 0f), 0.8f);
            d.Thing("cards", () =>
            {
                for (int i = 0; i < 3; i++)
                    m.Paint(d.Colors.Paper).Box(V(-0.02f + i * 0.07f, 0.768f + i * 0.002f, 0.25f), V(0.06f, 0.003f, 0.095f), V(0f, -16f + i * 14f, 0f));
            });
            d.Shines(V(0f, 1.2f, 0.1f), glow, 0.6f, 4.5f);
            d.Block(0.76f, 0.78f, 0.76f);
        }

        private static void Telescope(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.DarkWood), brass = d.Colors.Brass;
            for (int i = 0; i < 3; i++)
            {
                Vector3 foot = Round(i * 120f + 60f, 0.52f), top = Round(i * 120f + 60f, 0.06f, 1.12f);
                m.Paint(d.Vary(wood)).Rod(foot, top, 0.03f, 0.024f, 6).Paint(brass, Metal).Rod(foot, foot + (top - foot) * 0.06f, 0.036f, null, 6).Rod(foot + (top - foot) * 0.45f, V(0f, 0.46f, 0f), 0.01f, null, 4);
            }
            m.Paint(brass, Metal).Turn(V(0f, 1.08f, 0f), 9, 0.09f, 0f, 0.09f, 0.05f, 0.04f, 0.08f, 0.04f, 0.2f);
            m.Push(V(0f, 1.36f, 0f), V(d.Variant == 0 ? -58f : -46f, 0f, 0f) + V(90f, 0f, 0f));
            Color tube = d.Variant == 0 ? d.Colors.OtherCloth : brass;
            m.Paint(tube, d.Variant == 0 ? Glossy : Metal).Turn(V(0f, -0.34f, 0f), 11, 0.085f, 0f, 0.085f, 0.66f, 0.11f, 0.68f, 0.11f, 1.0f, 0.12f, 1.0f, 0.12f, 1.06f, 0.1f, 1.06f, 0.098f, 0.98f);
            m.Paint(d.Colors.Glass, Glossy).Turn(V(0f, 0.63f, 0f), 11, 0.098f, 0f, 0.05f, 0.02f, 0f, 0.026f);
            m.Paint(brass, Metal).Hoop(V(0f, -0.32f, 0f), 0.095f, 0.05f, 0.02f, 11).Hoop(V(0f, 0.26f, 0f), 0.12f, 0.05f, 0.02f, 11).Turn(V(0f, -0.62f, 0f), 9, 0.05f, 0f, 0.05f, 0.1f, 0.06f, 0.12f, 0.06f, 0.28f);
            m.Turn(V(0f, -0.68f, 0f), 9, 0.04f, 0f, 0.07f, 0.02f, 0.07f, 0.05f, 0.05f, 0.07f);
            m.Rod(V(0f, 0.18f, -0.14f), V(0f, -0.28f, -0.14f), 0.022f, null, 7);   // the finder
            m.Pop();
            m.Rod(V(-0.1f, 1.36f, 0f), V(0.1f, 1.36f, 0f), 0.03f, null, 8).Turn(V(0.1f, 1.33f, 0f), 7, 0.045f, 0f, 0.045f, 0.06f);
            if (d.Variant == 1)
            {   // notes on the floor
                Sheet(d, V(0.44f, 0.004f, 0.3f), 24f);
                Sheet(d, V(0.36f, 0.009f, 0.44f), -40f);
            }
            d.Block(V(0f, 0.7f, 0f), V(0.6f, 1.4f, 0.6f));
        }

        private static void Orrery(PropDesign d)
        {
            PropMesh m = d.Into;
            Color brass = d.Vary(d.Colors.Brass), wood = d.Vary(d.Colors.DarkWood);
            m.Paint(wood).Turn(Vector3.zero, 10, 0.42f, 0f, 0.42f, 0.07f, 0.34f, 0.11f, 0.12f, 0.16f, 0.09f, 0.62f, 0.2f, 0.72f);
            m.Paint(brass, Metal).Turn(V(0f, 0.72f, 0f), 14, 0.24f, 0f, 0.46f, 0.05f, 0.46f, 0.09f, 0.2f, 0.1f, 0.05f, 0.12f, 0.035f, 0.62f);
            for (int i = 0; i < 12; i++)
                m.Paint(Dark(brass, 0.6f), Metal).Push(default, V(0f, i * 30f, 0f)).Box(V(0f, 0.812f, 0.4f), V(0.012f, 0.012f, 0.07f)).Pop();
            Color sun = d.LightOr(new Color(1f, 0.78f, 0.3f));
            m.Shine(sun, 2.4f).Ball(V(0f, 1.42f, 0f), Vector3.one * 0.12f, 11, 7);
            for (int i = 0; i < 8; i++)
                m.Paint(d.Colors.Gold, Metal).Push(V(0f, 1.42f, 0f), V(0f, 0f, i * 45f)).Post(V(0f, 0.12f, 0f), V(0.03f, 0.07f, 0.02f), default, new Vector2(0.1f, 0.4f)).Pop();
            Color[] planets = { new Color(0.6f, 0.35f, 0.25f), new Color(0.25f, 0.45f, 0.75f), new Color(0.85f, 0.7f, 0.45f), new Color(0.45f, 0.7f, 0.6f) };
            float[] far = { 0.28f, 0.44f, 0.6f, 0.76f }, size = { 0.035f, 0.05f, 0.07f, 0.045f }, turn = { 34f, -21f, 13f, 8f };
            for (int i = 0; i < (d.Variant == 0 ? 4 : 3); i++)
            {
                int k = i;
                PropPart arm = d.Moving("Planet " + (i + 1), V(0f, 1.24f - i * 0.075f, 0f), V(0f, turn[i], 0f), euler: V(0f, i * 97f + 20f, 0f));
                d.Draw(arm, () =>
                {
                    PropMesh a = d.Into;
                    float up = 0.18f + k * 0.075f;
                    a.Paint(brass, Metal).Turn(V(0f, -0.02f, 0f), 8, 0.055f, 0f, 0.055f, 0.04f).Path(new[] { V(0f, 0f, 0.04f), V(0f, 0f, far[k]), V(0f, up - size[k], far[k]) }, 0.011f, 0.008f, 5);
                    a.Paint(planets[(k + d.Variant) % 4], Glossy).Ball(V(0f, up, far[k]), Vector3.one * size[k], 9, 6);
                    if (k == 2)
                        Ring(a.Paint(d.Colors.PaleStone), V(0f, up, far[k]), size[k] * 1.6f, 0.014f, V(18f, 0f, 14f), 14);
                    if (k == 1)
                        a.Paint(d.Colors.PaleStone).Ball(V(0.085f, up + 0.02f, far[k]), Vector3.one * 0.016f, 6, 4).Paint(brass, Metal).Rod(V(0f, up, far[k]), V(0.085f, up + 0.02f, far[k]), 0.004f, null, 3);
                });
            }
            if (d.Variant == 1)
                for (int i = 0; i < 2; i++)
                    Ring(m.Paint(brass, Metal), V(0f, 1.42f, 0f), 0.24f, 0.012f, V(i * 60f + 50f, i * 90f, 0f), 18);
            d.Shines(V(0f, 1.6f, 0f), sun, 0.55f, 5f);
            d.Block(0.8f, 0.86f, 0.8f);
        }

        private static void Globe(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.DarkWood), brass = d.Colors.Brass;
            for (int i = 0; i < 4; i++)
            {
                m.Paint(d.Vary(wood)).Path(new[] { Round(i * 90f + 45f, 0.38f, 0f), Round(i * 90f + 45f, 0.27f, 0.2f), Round(i * 90f + 45f, 0.37f, 0.52f), Round(i * 90f + 45f, 0.37f, 0.76f) }, 0.032f, 0.026f, 6);
                m.Rod(Round(i * 90f + 45f, 0.28f, 0.2f), V(0f, 0.2f, 0f), 0.018f, null, 5);
            }
            m.Paint(wood).Hoop(V(0f, 0.74f, 0f), 0.4f, 0.04f, 0.07f, 16);
            PropPart ball = d.Moving("Ball", V(0f, 0.8f, 0f), V(0f, 5f, 0f), euler: V(0f, 0f, 23f));
            if (d.Variant == 1)
            {   // the rings of heaven
                d.Draw(ball, () =>
                {
                    for (int i = 0; i < 4; i++)
                        Ring(d.Into.Paint(d.Vary(brass, 0.08f), Metal), Vector3.zero, 0.33f - i * 0.012f, 0.02f, V(i == 0 ? 0f : 90f, i * 60f, 0f), 20);
                    Ring(d.Into, V(0f, 0.17f, 0f), 0.27f, 0.014f, default, 18);
                    Ring(d.Into, V(0f, -0.17f, 0f), 0.27f, 0.014f, default, 18);
                    d.Into.Rod(V(0f, -0.4f, 0f), V(0f, 0.4f, 0f), 0.009f, null, 5).Shine(d.LightOr(d.Colors.Magic), 1.8f).Ball(Vector3.zero, Vector3.one * 0.07f, 8, 6);
                });
                d.Shines(V(0f, 1.0f, 0f), d.LightOr(d.Colors.Magic), 0.3f, 3f);
            }
            else
                d.Draw(ball, () =>
                {
                    PropMesh a = d.Into;
                    Color sea = d.Variant == 0 ? new Color(0.16f, 0.32f, 0.42f) : Mix(d.Colors.Paper, d.Colors.Leather, 0.3f), land = d.Variant == 0 ? new Color(0.5f, 0.44f, 0.26f) : Mix(d.Colors.Leather, d.Colors.DarkLeaf, 0.35f);
                    a.Paint(sea, Glossy).Ball(Vector3.zero, Vector3.one * 0.3f, 14, 10);
                    for (int i = 0; i < 9; i++)
                    {   // the lands
                        float turn = i * 137.5f, tilt = Mathf.Lerp(-56f, 56f, (i * 0.618f) % 1f);
                        a.Push(default, V(tilt, turn, 0f)).Paint(d.Vary(land, 0.14f));
                        int n = 7;
                        var rim = new Vector3[n];
                        for (int k = 0; k < n; k++)
                        {
                            float r = d.Dice.Between(0.08f, 0.16f), w = k * 360f / n * Mathf.Deg2Rad;
                            rim[k] = V(Mathf.Cos(w) * r, Mathf.Sin(w) * r, 0f);
                            rim[k].z = Mathf.Sqrt(0.305f * 0.305f - r * r);
                        }
                        for (int k = 0; k < n; k++)
                            a.Triangle(V(0f, 0f, 0.307f), rim[(k + 1) % n], rim[k]).Triangle(V(0f, 0f, 0.307f), rim[k], rim[(k + 1) % n]);
                        a.Pop();
                    }
                    a.Paint(brass, Metal);
                    Ring(a, Vector3.zero, 0.335f, 0.02f, V(90f, 0f, 0f), 20);
                    a.Rod(V(0f, -0.38f, 0f), V(0f, -0.29f, 0f), 0.014f, null, 6).Rod(V(0f, 0.29f, 0f), V(0f, 0.38f, 0f), 0.014f, null, 6);
                });
            d.Block(0.72f, 1.1f, 0.72f);
        }

        private static void OwlPerch(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            m.Paint(d.Colors.DarkWood).Turn(Vector3.zero, 9, 0.24f, 0f, 0.24f, 0.05f, 0.1f, 0.08f, 0.05f, 0.12f).Paint(wood).Rod(V(0f, 0.08f, 0f), V(0f, 1.2f, 0f), 0.03f, 0.026f, 7).Rod(V(-0.27f, 1.2f, 0f), V(0.27f, 1.2f, 0f), 0.026f, null, 6);
            for (int i = 0; i < 4; i++)
                m.Paint(Light(d.Colors.Linen, 0.1f)).Box(V(d.Dice.Between(-0.2f, 0.2f), 0.004f, d.Dice.Between(-0.2f, 0.24f)), V(0.03f, 0.004f, 0.05f), V(0f, i * 70f, 0f));   // feathers
            Dish(d, V(0.2f, 1.225f, 0f), 0.05f, d.Colors.Brass, Metal);
            Color coat = d.Variant == 0 ? new Color(0.46f, 0.33f, 0.2f) : d.Variant == 1 ? new Color(0.85f, 0.84f, 0.8f) : new Color(0.3f, 0.3f, 0.33f), breast = Light(coat, 0.4f);
            PropPart owl = d.Moving("Owl", V(-0.04f, 1.22f, 0f), Vector3.zero, 0f, 2.5f, 5f);
            d.Draw(owl, () =>
            {
                PropMesh a = d.Into;
                a.Paint(d.Vary(coat, 0.05f));
                Loft(a, V(0f, 0.0f, 0f), 9, 0.07f, 0.07f, 0f, 0f, 0.115f, 0.105f, 0.09f, 0f, 0.11f, 0.1f, 0.21f, 0f, 0.075f, 0.075f, 0.27f, 0f);
                a.Paint(breast).Ball(V(0f, 0.12f, 0.055f), V(0.08f, 0.1f, 0.06f), 8, 5);
                a.Paint(Dark(coat, 0.7f));
                for (int i = 0; i < 7; i++)
                    a.Box(V(-0.045f + (i % 3) * 0.045f, 0.07f + i / 3 * 0.045f, 0.114f), V(0.016f, 0.012f, 0.006f));
                for (int s = -1; s <= 1; s += 2)
                {
                    a.Paint(Dark(coat, 0.82f)).Push(V(s * 0.105f, 0.14f, -0.01f), V(6f, 0f, s * 6f)).Ball(Vector3.zero, V(0.03f, 0.12f, 0.08f), 7, 5).Pop();
                    a.Paint(d.Colors.Brass).Box(V(s * 0.04f, 0.005f, 0.03f), V(0.035f, 0.02f, 0.06f));
                }
                a.Paint(Dark(coat, 0.75f)).Box(V(0f, -0.03f, -0.09f), V(0.1f, 0.14f, 0.02f), V(18f, 0f, 0f));
                a.Push(V(0f, 0.31f, 0.01f), V(0f, d.Variant == 1 ? 34f : -12f, 0f)).Paint(d.Vary(coat, 0.05f)).Ball(Vector3.zero, V(0.1f, 0.085f, 0.085f), 9, 6);
                for (int s = -1; s <= 1; s += 2)
                {
                    a.Paint(breast).Push(V(s * 0.042f, 0.005f, 0.07f), V(0f, s * 12f, 0f)).Push(default, V(90f, 0f, 0f)).Turn(Vector3.zero, 9, 0.05f, 0f, 0.042f, 0.012f).Paint(new Color(0.95f, 0.62f, 0.1f), Glossy).Turn(V(0f, 0.012f, 0f), 8, 0.027f, 0f, 0.025f, 0.008f).Paint(d.Colors.Soot, Glossy).Turn(V(0f, 0.02f, 0f), 7, 0.013f, 0f, 0.011f, 0.006f).Pop().Pop();
                    if (d.Variant != 1)
                        a.Paint(Dark(coat, 0.8f)).Post(V(s * 0.055f, 0.06f, 0f), V(0.04f, 0.075f, 0.03f), V(0f, 0f, -s * 22f), new Vector2(0.1f, 0.3f));
                }
                a.Paint(d.Colors.Brass).Rod(V(0f, -0.005f, 0.08f), V(0f, -0.04f, 0.105f), 0.016f, 0.002f, 5).Pop();
            });
            d.Block(0.4f, 1.5f, 0.36f);
        }

        private static void Trunk(PropDesign d)
        {
            PropMesh m = d.Into;
            Color skin = d.Vary(d.Variant == 0 ? d.Colors.Leather : d.Variant == 1 ? d.Colors.DarkCloth : d.Variant == 2 ? d.Colors.Wood : d.Colors.OtherCloth), band = d.Variant == 2 ? d.Colors.Iron : d.Colors.PaleWood, metal = d.Colors.Brass;
            bool open = d.Variant == 3;
            const float w = 0.9f, dep = 0.54f, h = 0.4f;
            if (open)
            {
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(skin).Box(V(0f, 0.03f + h * 0.5f, s * (dep * 0.5f - 0.015f)), V(w, h, 0.03f)).Box(V(s * (w * 0.5f - 0.015f), 0.03f + h * 0.5f, 0f), V(0.03f, h, dep - 0.06f));
                m.Paint(Dark(skin, 0.5f)).Box(V(0f, 0.06f, 0f), V(w - 0.05f, 0.04f, dep - 0.05f));
                // Clothes, a hat, a bottle.
                for (int i = 0; i < 4; i++)
                    m.Paint(d.Pick(d.Colors.Cloth, d.Colors.Linen, d.Colors.DarkCloth, d.Colors.Trim)).Block(V(-0.22f + (i % 2) * 0.42f, 0.3f + i / 2 * 0.07f, 0f), V(0.38f, 0.08f, 0.42f), 0.03f, V(0f, i * 7f - 10f, 0f));
                Bottle(d, V(0.3f, 0.4f, 0.1f), 0.2f, d.Colors.Glaze, true, V(64f, 30f, 0f));
                Roll(d, V(-0.1f, 0.44f, 0.1f), 60f, 0.32f);
            }
            else
                m.Paint(skin).Box(V(0f, 0.03f + h * 0.5f, 0f), V(w, h, dep));
            for (int s = -1; s <= 1; s += 2)
                for (int k = -1; k <= 1; k += 2)
                {
                    m.Paint(metal, Metal).Box(V(s * w * 0.5f, 0.07f, k * dep * 0.5f), V(0.09f, 0.09f, 0.09f)).Box(V(s * w * 0.5f, h - 0.0f, k * dep * 0.5f), V(0.06f, 0.07f, 0.06f));
                    m.Paint(band, d.Variant == 2 ? Metal : Matte).Box(V(s * 0.24f, 0.03f + h * 0.5f, k * (dep * 0.5f + 0.006f)), V(0.06f, h, 0.014f));
                }
            m.Paint(band, d.Variant == 2 ? Metal : Matte).Box(V(0f, 0.035f, 0f), V(w + 0.02f, 0.035f, dep + 0.02f));
            m.Push(V(0f, 0.03f + h, -dep * 0.5f), V(open ? -98f : 0f, 0f, 0f));
            m.Paint(d.Vary(skin, 0.05f)).Post(V(0f, 0f, dep * 0.5f), V(w, 0.12f, dep), default, new Vector2(1f, 0.8f)).Paint(band, d.Variant == 2 ? Metal : Matte);
            for (int s = -1; s <= 1; s += 2)
                m.Post(V(s * 0.24f, 0f, dep * 0.5f), V(0.06f, 0.128f, dep + 0.018f), default, new Vector2(1f, 0.8f));
            m.Paint(metal, Metal).Box(V(0f, 0.01f, dep + 0.012f), V(0.11f, 0.1f, 0.02f)).Pop();
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Colors.Leather).Path(new[] { V(s * (w * 0.5f), 0.3f, -0.1f), V(s * (w * 0.5f + 0.04f), 0.25f, -0.06f), V(s * (w * 0.5f + 0.04f), 0.25f, 0.06f), V(s * (w * 0.5f), 0.3f, 0.1f) }, 0.014f, null, 5);
            d.Block(0.92f, 0.54f, 0.56f);
        }

        private static void StarChart(PropDesign d)
        {
            PropMesh m = d.Into;
            Color night = d.Variant == 0 ? new Color(0.07f, 0.1f, 0.26f) : d.Variant == 1 ? new Color(0.13f, 0.07f, 0.24f) : d.Colors.Paper, ink = d.Variant == 2 ? d.Colors.Ink : d.Colors.Gold, star = d.LightOr(new Color(1f, 0.92f, 0.65f));
            m.Paint(d.Colors.DarkWood).Rod(V(-0.84f, 2.3f, 0.03f), V(0.84f, 2.3f, 0.03f), 0.026f, null, 7).Rod(V(-0.84f, 1.02f, 0.045f), V(0.84f, 1.02f, 0.045f), 0.026f, null, 7);
            m.Paint(night).Cloth(6, 3, (x, y) => V((x - 0.5f) * 1.56f, 2.3f - y * 1.28f, 0.03f + 0.012f * Mathf.Sin(x * 7f)));
            Vector3 c = V(0f, 1.67f, 0.056f);
            m.Paint(ink);
            for (int i = 0; i < 3; i++)
                Ring(m, c, 0.54f - i * 0.15f, 0.007f, V(90f, 0f, 0f), 26);
            for (int i = 0; i < 6; i++)
                m.Push(c, V(0f, 0f, i * 30f)).Box(Vector3.zero, V(0.004f, 1.08f, 0.004f)).Pop();
            // Figures of stars all around, each joined by thin lines.
            for (int k = 0; k < 9; k++)
            {
                Vector3 at = c + V(Mathf.Cos(k * 40f * Mathf.Deg2Rad) * (k % 2 == 0 ? 0.62f : 0.4f), Mathf.Sin(k * 40f * Mathf.Deg2Rad) * (k % 2 == 0 ? 0.46f : 0.32f), 0.008f), last = default;
                int stars = 4 + (k + d.Variant) % 3;
                for (int i = 0; i < stars; i++)
                {
                    Vector3 p = at + V((i - stars * 0.5f + 0.5f) * 0.062f, d.Dice.Between(-0.06f, 0.06f), 0f);
                    if (i > 0)
                        Strip(m.Paint(ink), last, p, 0.004f, 0.003f);
                    last = p;
                    bool big = i == k % stars;
                    if (d.Variant != 2)
                        m.Shine(star, big ? 2.4f : 1.4f);
                    else
                        m.Paint(big ? d.Colors.Cloth : d.Colors.Ink);
                    PlateAt(m, Regular(big ? 5 : 4, big ? 0.022f : 0.012f, i * 13f), p, 0.008f);
                }
            }
            m.Paint(d.Colors.Gold, Metal);
            Emblem(d, c + V(0f, 0f, 0.006f), 0.17f, d.Variant == 1 ? 5 : 2);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Colors.Rope).Rod(V(s * 0.72f, 2.31f, 0.03f), V(s * 0.5f, 2.38f, 0f), 0.006f, null, 4);
            if (d.LightWasGiven)
                d.Shines(V(0f, 1.7f, 0.6f), star, 0.3f, 3f);
        }

        private static void ScrollRack(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Variant == 0 ? d.Colors.DarkWood : d.Colors.Wood);
            const float w = 1.2f, h = 1.42f, dep = 0.42f;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(wood)).Box(V(s * (w * 0.5f - 0.02f), h * 0.5f, 0f), V(0.04f, h, dep));
            m.Paint(Dark(wood, 0.6f)).Box(V(0f, h * 0.5f + 0.04f, -dep * 0.5f + 0.012f), V(w - 0.06f, h - 0.08f, 0.024f));
            m.Paint(Dark(wood, 0.85f)).Box(V(0f, 0.05f, 0f), V(w, 0.1f, dep)).Block(V(0f, h + 0.02f, 0.01f), V(w + 0.06f, 0.05f, dep + 0.06f), 0.012f);
            const int rows = 5, holes = 4;
            const float cell = (h - 0.12f) / rows, wide = (w - 0.08f) / holes;
            for (int r = 1; r < rows; r++)
                m.Paint(d.Vary(wood)).Box(V(0f, 0.1f + r * cell, 0f), V(w - 0.06f, 0.022f, dep - 0.03f));
            for (int i = 1; i < holes; i++)
                m.Paint(d.Vary(wood)).Box(V(-w * 0.5f + 0.04f + i * wide, h * 0.5f + 0.04f, 0f), V(0.022f, h - 0.1f, dep - 0.03f));
            for (int r = 0; r < rows; r++)
                for (int i = 0; i < holes; i++)
                    d.Board(V(-w * 0.5f + 0.04f + (i + 0.5f) * wide, 0.1f + r * cell + (r == 0 ? 0.002f : 0.012f), 0f), wide - 0.026f, dep - 0.05f, cell - 0.03f);
            for (int i = 0; i < holes; i++)
                m.Paint(d.Colors.Brass, Metal).Box(V(-w * 0.5f + 0.04f + (i + 0.5f) * wide, h + 0.02f, dep * 0.5f + 0.042f), V(0.09f, 0.03f, 0.006f));
            if (d.Variant == 1)
            {
                Candle(d, V(-0.4f, h + 0.045f, 0.04f), 0.09f, 0.03f);
                InkAndQuill(d, V(0.36f, h + 0.045f, 0.06f), 20f);
            }
            d.Scrolls = 1f;
            d.Piles = 0f;
            d.Fill = 0.55f;
            d.Block(w, h, dep);
        }

        private static void PotionShelf(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.DarkWood);
            Color[] brews = { d.Colors.Poison, d.Colors.Magic, d.Colors.Curse, d.Colors.Fire, d.Colors.Ice, d.Colors.Blood };
            for (int r = 0; r < 2; r++)
            {
                float y = 1.12f + r * 0.5f;
                m.Paint(d.Vary(wood)).Box(V(0f, y, 0.12f), V(1.26f, 0.035f, 0.28f)).Paint(d.Colors.Brass, Metal).Rod(V(-0.6f, y + 0.07f, 0.25f), V(0.6f, y + 0.07f, 0.25f), 0.006f, null, 4);
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Colors.Iron, Metal).Path(new[] { V(s * 0.5f, y - 0.19f, -0.02f), V(s * 0.5f, y - 0.14f, 0.06f), V(s * 0.5f, y - 0.02f, 0.2f) }, 0.014f, null, 5);
                    m.Paint(d.Colors.Brass, Metal).Rod(V(s * 0.6f, y, 0.25f), V(s * 0.6f, y + 0.07f, 0.25f), 0.006f, null, 4);
                }
                for (int i = 0; i < 8; i++)
                {
                    Vector3 p = V(-0.53f + i * 0.15f + d.Dice.Between(-0.014f, 0.014f), y + 0.018f, 0.1f + d.Dice.Between(-0.03f, 0.05f));
                    Color brew = brews[(i * 5 + r * 3 + d.Variant) % brews.Length];
                    switch ((i + r + d.Variant) % 5)
                    {
                        case 0: Flask(d, p, d.Dice.Between(0.19f, 0.25f), brew, 1.5f); break;
                        case 1: Bottle(d, p, d.Dice.Between(0.2f, 0.3f), d.Vary(d.Colors.Glass)); break;
                        case 2: Jar(d, p, d.Dice.Between(0.14f, 0.2f), d.Pick(d.Colors.Clay, d.Colors.Linen, d.Colors.Glaze), 1); break;
                        case 3: Flask(d, p, d.Dice.Between(0.15f, 0.2f), brew, 1.2f); break;
                        default:
                            if (r == 1 && i > 5)
                                Skull(d, p, V(0f, d.Dice.Between(-20f, 20f), 0f), 0.75f);
                            else
                                Bottle(d, p, d.Dice.Between(0.16f, 0.24f), d.Vary(d.Colors.DarkLeaf));
                            break;
                    }
                }
            }
            for (int i = 0; i < 5; i++)
            {   // herbs hang under it
                Vector3 p = V(-0.44f + i * 0.22f, 1.08f, 0.14f);
                d.Thing("dried_herbs", () =>
                {
                    m.Paint(d.Colors.Rope).Rod(p + V(0f, 0.03f, 0f), p + V(0f, -0.03f, 0f), 0.005f, null, 3);
                    for (int k = 0; k < 4; k++)
                        m.Paint(d.Vary(i % 2 == 0 ? d.Colors.DarkLeaf : d.Colors.Moss)).Leaf(p + V(0f, -0.03f, 0f), p + V(Mathf.Sin(k * 1.6f) * 0.04f, -0.14f, Mathf.Cos(k * 1.6f) * 0.04f), 0.03f, 0f, 2);
                });
            }
            d.Shines(V(0f, 1.6f, 0.55f), d.LightOr(d.Colors.Magic), 0.4f, 3.5f);
        }

        private static void WritingDesk(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Variant == 1 ? d.Colors.DarkWood : d.Colors.Wood), top = d.Vary(d.Variant == 2 ? d.Colors.DarkCloth : d.Colors.Wood);
            const float w = 1.46f, dep = 0.74f, h = 0.78f;
            Boards(d, V(0f, h - 0.02f, 0f), V(w, 0.04f, dep), 4, wood, Side.Z);
            if (d.Variant == 2)
                m.Paint(top).Box(V(0f, h + 0.002f, 0.06f), V(w - 0.2f, 0.006f, dep - 0.24f));
            for (int s = -1; s <= 1; s += 2)
            {   // two cupboards with drawers
                m.Paint(Dark(wood, 0.85f)).Box(V(s * 0.53f, 0.4f, -0.02f), V(0.34f, 0.66f, dep - 0.1f)).Box(V(s * 0.53f, 0.035f, -0.02f), V(0.38f, 0.07f, dep - 0.06f));
                for (int i = 0; i < 3; i++)
                    m.Paint(d.Vary(wood)).Box(V(s * 0.53f, 0.18f + i * 0.215f, dep * 0.5f - 0.066f), V(0.3f, 0.19f, 0.02f)).Paint(d.Colors.Brass, Metal).Ball(V(s * 0.53f, 0.18f + i * 0.215f, dep * 0.5f - 0.045f), Vector3.one * 0.018f, 6, 4);
            }
            m.Paint(d.Vary(wood)).Box(V(0f, h - 0.1f, -0.02f), V(0.74f, 0.12f, dep - 0.14f)).Box(V(0f, 0.42f, -dep * 0.5f + 0.06f), V(0.74f, 0.6f, 0.03f));
            // The upper part: pigeonholes at the back.
            m.Paint(Dark(wood, 0.8f)).Box(V(0f, h + 0.18f, -dep * 0.5f + 0.02f), V(w - 0.04f, 0.36f, 0.03f)).Box(V(0f, h + 0.35f, -dep * 0.5f + 0.11f), V(w, 0.03f, 0.21f)).Box(V(0f, h + 0.17f, -dep * 0.5f + 0.11f), V(w - 0.06f, 0.02f, 0.18f));
            for (int i = 0; i <= 6; i++)
                m.Box(V(-w * 0.5f + 0.03f + i * (w - 0.06f) / 6f, h + 0.17f, -dep * 0.5f + 0.11f), V(0.02f, 0.35f, 0.19f));
            for (int i = 0; i < 6; i++)
            {
                float x = -w * 0.5f + 0.03f + (i + 0.5f) * (w - 0.06f) / 6f;
                if ((i + d.Variant) % 3 != 0)
                    d.Thing("paper", () =>
                    {
                        for (int k = 0; k < 2; k++)
                            m.Paint(d.Vary(d.Colors.Paper)).Box(V(x + 0.01f * k, h + 0.02f + k * 0.02f, -dep * 0.5f + 0.13f), V(0.17f, 0.012f, 0.16f), V(0f, k * 6f, 0f));
                    });
                else
                    Roll(d, V(x, h + 0.205f, -dep * 0.5f + 0.14f), 90f, 0.17f, 0.02f);
            }
            if (d.Variant == 0)
                Candle(d, V(0.56f, h + 0.365f, -0.26f), 0.16f);
            else if (d.Variant == 1)
                Skull(d, V(-0.52f, h + 0.365f, -0.27f), V(0f, 16f, 0f));
            else
            {
                m.Paint(d.Colors.Brass, Metal).Turn(V(0.52f, h + 0.365f, -0.27f), 8, 0.05f, 0f, 0.04f, 0.015f, 0.014f, 0.02f, 0.014f, 0.1f);
                m.Paint(d.Colors.Glaze, Glossy).Ball(V(0.52f, h + 0.52f, -0.27f), Vector3.one * 0.065f, 9, 6);
            }
            InkAndQuill(d, V(0.44f, h + 0.005f, 0.08f), 20f);
            Sheet(d, V(-0.45f, h + 0.007f, 0.14f), 14f);
            Sheet(d, V(-0.5f, h + 0.011f, 0.08f), -9f);
            // The book somebody was reading.
            d.Board(V(0.02f, h + 0.008f, 0.12f), 0.44f, 0.32f, 0.3f);
            d.Shows = BookShelfShows.OneOpenBook;
            if (d.Variant == 0)
                d.Burns(V(0.56f, h + 0.68f, -0.14f), 0.4f, 4f);
            d.Block(w, h + 0.1f, dep);
        }

        // ------------------------------------------------------------------ beyond the stars

        private static Color StarLight(PropDesign d) => d.LightOr(d.Variant % 3 == 0 ? new Color(0.62f, 0.75f, 1f) : d.Variant % 3 == 1 ? new Color(0.85f, 0.65f, 1f) : new Color(1f, 0.9f, 0.6f));

        private static void StarMote(PropDesign d)
        {
            Color glow = StarLight(d);
            float h = 1.86f + d.Variant * 0.5f;
            PropPart star = d.Moving("Star", V(0f, h, 0f), V(0f, 18f, 0f), 0.12f, 0f, 6f);
            d.Draw(star, () =>
            {
                PropMesh m = d.Into.Shine(glow, 2.8f);
                for (int i = 0; i < 3; i++)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector3 way = i == 0 ? Vector3.up : i == 1 ? Vector3.right : Vector3.forward;
                        m.Rod(Vector3.zero, way * (s * (i == 0 ? 0.36f : 0.24f)), 0.05f, 0f, 4);
                    }
                m.Shine(Light(glow, 0.5f), 4f).Ball(Vector3.zero, Vector3.one * 0.07f, 8, 6);
                m.Shine(glow, 2f);
                for (int i = 0; i < 7; i++)
                    m.Rock(Round(i * 51f, 0.3f, 0.07f * (i % 3 - 1)), Vector3.one * 0.032f, i);
            });
            d.Shines(V(0f, h, 0f), glow, 0.55f);
        }

        private static void StarCrystal(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = StarLight(d), stone = d.Vary(d.Colors.DarkRock);
            m.Paint(stone).Turn(Vector3.zero, 8, 0.48f, 0f, 0.44f, 0.12f, 0.3f, 0.16f, 0.26f, 0.3f).Shine(glow, 1.5f);
            FloorRing(m, 0.36f, 0.03f, 0.151f, 14);
            Disc(m, V(0f, 0.304f, 0f), 0.2f, 8);
            for (int i = 0; i < 3; i++)
                m.Paint(d.Vary(stone)).Path(new[] { Round(i * 120f, 0.27f, 0.2f), Round(i * 120f, 0.4f, 0.5f), Round(i * 120f, 0.34f, 0.82f) }, 0.06f, 0.012f, 5);
            PropPart crystal = d.Moving("Crystal", V(0f, 1.22f, 0f), V(0f, 22f, 0f), 0.07f, 0f, 5f);
            d.Draw(crystal, () =>
            {
                PropMesh a = d.Into.Shine(glow, 1.5f);
                a.Turn(V(0f, -0.56f, 0f), 6, 0f, 0f, 0.2f, 0.36f, 0.24f, 0.62f, 0.1f, 1.1f, 0f, 1.24f);
                a.Shine(Light(glow, 0.45f), 2.6f);
                for (int i = 0; i < 6; i++)
                    a.Turn(Round(i * 60f, 0.37f, -0.16f + 0.1f * (i % 3)), 5, 0f, 0f, 0.035f, 0.07f, 0f, 0.2f);
            });
            d.Shines(V(0f, 1.3f, 0f), glow, 0.9f);
            d.Block(0.7f, 1.7f, 0.7f);
        }

        private static void FloatingRocks(PropDesign d)
        {
            Color glow = StarLight(d), rock = d.Vary(d.Colors.Rock);
            d.Into.Paint(d.Vary(d.Colors.DarkRock)).Rock(V(0f, 0f, 0f), V(0.9f, 0.24f, 0.86f), d.Variant);
            float[] high = { 0.62f, 1.22f, 1.78f, 2.12f }, size = { 0.74f, 0.52f, 0.36f, 0.22f };
            for (int i = 0; i < 4; i++)
            {
                int k = i;
                PropPart part = d.Moving("Rock " + (i + 1), V(Mathf.Sin(i * 2.4f + d.Variant) * 0.17f, high[i], Mathf.Cos(i * 2.4f + d.Variant) * 0.17f), V(0f, (i % 2 == 0 ? 6f : -9f), 0f), 0.03f + 0.012f * i, 0f, 5f + i * 0.7f);
                d.Draw(part, () =>
                {
                    float s = size[k];
                    d.Into.Paint(d.Vary(rock, 0.1f)).Rock(Vector3.zero, V(s, s * 0.6f, s * 0.92f), k + d.Variant * 5, V(0f, k * 70f, 0f)).Rock(V(0f, -s * 0.2f, 0f), V(s * 0.62f, s * 0.6f, s * 0.6f), k + 9);
                    if (d.Variant % 2 == 0)
                        d.Into.Paint(d.Colors.Moss).Rock(V(0f, s * 0.2f, 0f), V(s * 0.8f, s * 0.26f, s * 0.74f), k + 3);
                    if (k < 2 && d.Variant != 1)
                        Spike(d, V(s * 0.12f, s * 0.24f, 0f), V(8f, k * 90f, 12f), 0.24f - 0.06f * k, 0.045f, glow, 1.7f);
                });
            }
            d.Shines(V(0f, 1.2f, 0.4f), glow, 0.4f, 4.5f);
            d.Block(0.8f, 2f, 0.8f);
        }

        private static void FloatingCube(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.DarkStone), glow = StarLight(d);
            m.Paint(stone).Block(V(0f, 0.08f, 0f), V(0.9f, 0.16f, 0.9f), 0.03f).Block(V(0f, 0.24f, 0f), V(0.66f, 0.16f, 0.66f), 0.03f);
            m.Shine(glow, 1.6f);
            for (int i = 0; i < 4; i++)
                m.Push(default, V(0f, i * 90f, 0f)).Box(V(0f, 0.323f, 0.2f), V(0.42f, 0.008f, 0.03f)).Box(V(0f, 0.09f, 0.452f), V(0.5f, 0.03f, 0.01f)).Pop();
            PropPart cube = d.Moving("Cube", V(0f, 1.14f, 0f), V(9f, 16f, 5f), 0.06f, 0f, 6f, V(20f, 30f, 12f));
            d.Draw(cube, () =>
            {
                PropMesh a = d.Into;
                const float s = 0.27f;
                if (d.Variant == 2)
                {   // only its edges, and a light in the middle
                    for (int x = -1; x <= 1; x += 2)
                        for (int y = -1; y <= 1; y += 2)
                            a.Paint(d.Colors.Gold, Metal).Rod(V(x * s, y * s, -s), V(x * s, y * s, s), 0.02f, null, 4).Rod(V(-s, x * s, y * s), V(s, x * s, y * s), 0.02f, null, 4).Rod(V(x * s, -s, y * s), V(x * s, s, y * s), 0.02f, null, 4);
                    a.Shine(glow, 2.6f).Ball(Vector3.zero, Vector3.one * 0.13f, 8, 6);
                    return;
                }
                a.Paint(d.Variant == 0 ? d.Colors.DarkStone : d.Colors.Soot * 1.6f, d.Variant == 0 ? Matte : Glossy).Block(Vector3.zero, V(s, s, s) * 2f, 0.05f);
                a.Shine(glow, 2f);
                Vector3[] faces = { V(0f, 0f, 0f), V(0f, 90f, 0f), V(0f, 180f, 0f), V(0f, 270f, 0f), V(90f, 0f, 0f), V(-90f, 0f, 0f) };
                for (int f = 0; f < 6; f++)
                {
                    a.Push(default, faces[f]).Push(V(0f, 0f, s));
                    if (f % 2 == 0)
                    {
                        for (int i = 0; i < 3; i++)
                            a.Push(default, V(0f, 0f, i * 120f)).Box(V(0f, -0.075f, 0.002f), V(0.28f, 0.02f, 0.01f)).Pop();
                        PlateAt(a, Regular(6, 0.035f), V(0f, 0f, 0.002f), 0.01f);
                    }
                    else
                        for (int i = 0; i < 4; i++)
                            a.Push(default, V(0f, 0f, i * 90f)).Box(V(0f, 0.12f, 0.002f), V(0.26f, 0.02f, 0.01f)).Pop();
                    a.Pop().Pop();
                }
            });
            d.Shines(V(0f, 1.2f, 0f), glow, 0.6f, 5f);
            d.Block(0.86f, 1.5f, 0.86f);
        }

        private static void MoonPillar(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.PaleStone, 0.05f), glow = d.LightOr(new Color(0.75f, 0.84f, 1f));
            m.Paint(Dark(stone, 0.8f)).Block(V(0f, 0.09f, 0f), V(0.82f, 0.18f, 0.82f), 0.03f);
            m.Paint(stone).Turn(V(0f, 0.18f, 0f), 10, 0.33f, 0f, 0.33f, 0.07f, 0.25f, 0.12f, 0.22f, 1.24f, 0.3f, 1.34f, 0.36f, 1.4f, 0.36f, 1.48f);
            m.Shine(glow, 1.4f);
            for (int i = 0; i < 9; i++)
            {   // stars that climb round it
                m.Push(Round(i * 80f, 0.24f - i * 0.002f, 0.42f + i * 0.1f), V(0f, i * 80f, 0f));
                Star(m, Vector3.zero, 0.035f, 0.02f, 4);
                m.Pop();
            }
            // The moon: full, two halves of the way, new with its ring.
            PropPart moon = d.Moving("Moon", V(0f, 2.12f, 0f), V(0f, 7f, 0f), 0.05f, 0f, 7f);
            d.Draw(moon, () =>
            {
                PropMesh a = d.Into;
                const float r = 0.33f;
                if (d.Variant == 1 || d.Variant == 2)
                {   // a crescent
                    int n = 14;
                    for (int i = 0; i < n; i++)
                    {
                        float t0 = Mathf.Lerp(-118f, 118f, i / (float)n) * Mathf.Deg2Rad, t1 = Mathf.Lerp(-118f, 118f, (i + 1f) / n) * Mathf.Deg2Rad;
                        float Thin(float t) => 0.17f * Mathf.Cos(t * 0.76f);
                        Vector3 A(float t, float inwards) => V(Mathf.Cos(t) * (r - inwards) * (d.Variant == 1 ? 1f : -1f), Mathf.Sin(t) * (r - inwards), 0f);
                        Vector3 oa = A(t0, 0f), ob = A(t1, 0f), ia = A(t0, Thin(t0)), ib = A(t1, Thin(t1)), up = V(0f, 0f, 0.05f), ma = (oa + ia) * 0.5f, mb = (ob + ib) * 0.5f;
                        a.Shine(glow, 1.5f).Quad(oa, ob, mb + up, ma + up, Vector3.forward).Quad(ia, ib, mb + up, ma + up, Vector3.forward).Quad(oa, ob, mb - up, ma - up, Vector3.back).Quad(ia, ib, mb - up, ma - up, Vector3.back);
                    }
                    return;
                }
                if (d.Variant == 0)
                    a.Shine(glow, 1.3f).Ball(Vector3.zero, Vector3.one * r, 13, 9);
                else
                {
                    a.Paint(d.Colors.Soot * 1.8f, Glossy).Ball(Vector3.zero, Vector3.one * (r * 0.86f), 13, 9);
                    Ring(a.Shine(glow, 2.4f), Vector3.zero, r, 0.03f, V(90f, 0f, 0f), 20);
                }
                if (d.Variant == 0)
                    for (int i = 0; i < 9; i++)
                        a.Push(default, V(i * 67f, i * 137f, 0f)).Push(V(0f, 0f, r * 0.985f), V(90f, 0f, 0f)).Shine(glow * 0.75f, 0.8f).Turn(Vector3.zero, 8, 0.03f + 0.02f * (i % 3), 0f, 0.02f + 0.02f * (i % 3), 0.008f).Pop().Pop();
            });
            d.Shines(V(0f, 2.1f, 0.4f), glow, 0.7f);
            d.Block(0.72f, 1.7f, 0.72f);
        }

        private static void Hourglass(PropDesign d)
        {
            PropMesh m = d.Into;
            Color frame = d.Variant == 0 ? d.Colors.Gold : d.Colors.DarkWood, sand = d.LightOr(d.Variant == 0 ? new Color(1f, 0.8f, 0.42f) : new Color(0.65f, 0.75f, 1f));
            PaintFinish finish = d.Variant == 0 ? Metal : Matte;
            for (int s = 0; s < 2; s++)
                m.Paint(d.Vary(frame, 0.05f), finish).Turn(V(0f, s == 0 ? 0f : 1.48f, 0f), 8, s == 0 ? 0.46f : 0.38f, 0f, s == 0 ? 0.46f : 0.46f, 0.06f, s == 0 ? 0.38f : 0.46f, 0.12f);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(frame, 0.05f), finish).Turn(Round(i * 90f + 45f, 0.38f, 0.12f), 7, 0.035f, 0f, 0.026f, 0.1f, 0.026f, 0.58f, 0.045f, 0.66f, 0.026f, 0.74f, 0.026f, 1.26f, 0.035f, 1.36f);
            // The sand, and the glass as rings round it (nothing here can be seen through).
            m.Shine(sand, 1.4f).Turn(V(0f, 0.125f, 0f), 12, 0.27f, 0f, 0.25f, 0.1f, 0.12f, 0.27f, 0f, 0.36f).Turn(V(0f, 0.86f, 0f), 12, 0.02f, 0f, 0.2f, 0.24f, 0.25f, 0.36f, 0f, 0.31f);
            m.Shine(Light(sand, 0.3f), 2.4f).Rod(V(0f, 0.4f, 0f), V(0f, 0.9f, 0f), 0.012f, null, 5);
            m.Paint(Light(d.Colors.Glass, 0.3f), Glossy);
            float[] ring = { 0.29f, 0.16f, 0.29f, 0.5f, 0.22f, 0.66f, 0.05f, 0.8f, 0.22f, 0.95f, 0.29f, 1.12f, 0.29f, 1.44f };
            for (int i = 0; i < 6; i++)
            {
                float a = i * 60f + 15f;
                var way = new Vector3[ring.Length / 2];
                for (int k = 0; k < way.Length; k++)
                    way[k] = Round(a, ring[k * 2], ring[k * 2 + 1]);
                m.Path(way, 0.009f, null, 3);
            }
            for (int i = 0; i < 3; i++)
                Ring(m, V(0f, new[] { 0.5f, 0.8f, 1.12f }[i], 0f), new[] { 0.29f, 0.05f, 0.29f }[i], 0.01f, default, 14);
            d.Shines(V(0f, 0.9f, 0.5f), sand, 0.55f, 4.5f);
            d.Block(0.84f, 1.6f, 0.84f);
        }

        private static void Rift(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = d.LightOr(d.Variant == 1 ? d.Colors.Curse : d.Variant == 2 ? d.Colors.Ice : d.Colors.Magic);
            // The torn edge, the dark in it, stars behind.
            const int n = 11;
            Vector3 P(int i, float wide)
            {
                float t = i / (float)n, w = Mathf.Sin(t * Mathf.PI) * wide;
                return V(((i * 7 + d.Variant * 3) % 5 - 2f) * 0.045f + w, 0.16f + t * 2.2f, 0f);
            }
            for (int i = 0; i < n; i++)
            {
                float a = 0.3f + 0.08f * ((i * 3) % 4 - 1.5f), b = 0.3f + 0.08f * (((i + 1) * 3) % 4 - 1.5f);
                m.Paint(new Color(0.02f, 0.01f, 0.05f)).Sheet(P(i, -a), P(i, a), P(i + 1, b), P(i + 1, -b));
                m.Shine(glow, 2.4f).Rod(P(i, -a), P(i + 1, -b), 0.026f, null, 4).Rod(P(i, a), P(i + 1, b), 0.026f, null, 4);
                m.Shine(Light(glow, 0.4f), 1.2f).Sheet(P(i, -a) + V(0f, 0f, -0.008f), P(i, -a * 0.7f) + V(0f, 0f, 0.012f), P(i + 1, -b * 0.7f) + V(0f, 0f, 0.012f), P(i + 1, -b)).Sheet(P(i, a * 0.7f) + V(0f, 0f, 0.012f), P(i, a), P(i + 1, b), P(i + 1, b * 0.7f) + V(0f, 0f, 0.012f));
            }
            for (int i = 0; i < 12; i++)
            {
                Vector3 p = V(d.Dice.Between(-0.12f, 0.12f), d.Dice.Between(0.7f, 1.9f), 0f);
                m.Shine(new Color(0.9f, 0.92f, 1f), 2.4f).Ball(p + V(0f, 0f, 0.01f), Vector3.one * 0.011f, 4, 3).Ball(p + V(0.03f, 0.05f, -0.01f), Vector3.one * 0.011f, 4, 3);
            }
            PropPart bits = d.Moving("Shards", V(0f, 1.26f, 0f), V(0f, 24f, 0f), 0.05f, 0f, 4f);
            d.Draw(bits, () =>
            {
                for (int i = 0; i < 9; i++)
                    d.Into.Paint(d.Vary(d.Colors.DarkRock, 0.2f)).Rock(Round(i * 40f, 0.4f + 0.02f * (i % 3), -0.8f + (i * 0.618f % 1f) * 1.6f), Vector3.one * d.Dice.Between(0.05f, 0.12f), i);
            });
            for (int i = 0; i < 7; i++)
                m.Paint(d.Vary(d.Colors.DarkRock)).Rock(Round(i * 51f, 0.36f, 0.03f), Vector3.one * d.Dice.Between(0.1f, 0.24f), i);
            m.Shine(glow, 1.6f);
            for (int i = 0; i < 6; i++)
                Line(m, Round(i * 60f, 0.05f, 0.01f), Round(i * 60f + 20f, 0.44f, 0.01f), 0.02f);
            d.Shines(V(0f, 1.3f, 0.4f), glow, 1f);
            d.Block(0.7f, 2.2f, 0.4f);
        }

        private static void Constellation(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = StarLight(d);
            // Figures: the dragon, the sword, the crown, the scales.
            Vector2[][] figures =
            {
                new[] { new Vector2(-0.95f, -0.5f), new Vector2(-0.6f, -0.12f), new Vector2(-0.2f, -0.3f), new Vector2(0.12f, 0.06f), new Vector2(0.02f, 0.46f), new Vector2(0.4f, 0.74f), new Vector2(0.84f, 0.6f), new Vector2(0.72f, 0.24f), new Vector2(0.4f, 0.74f) },
                new[] { new Vector2(0f, -1.0f), new Vector2(0f, -0.56f), new Vector2(-0.5f, -0.4f), new Vector2(0f, -0.56f), new Vector2(0.5f, -0.4f), new Vector2(0f, -0.56f), new Vector2(0.05f, 0.2f), new Vector2(0f, 1.0f) },
                new[] { new Vector2(-0.8f, -0.5f), new Vector2(-0.94f, 0.4f), new Vector2(-0.44f, 0f), new Vector2(0f, 0.7f), new Vector2(0.44f, 0f), new Vector2(0.94f, 0.4f), new Vector2(0.8f, -0.5f), new Vector2(0f, -0.66f), new Vector2(-0.8f, -0.5f) },
                new[] { new Vector2(-0.9f, -0.4f), new Vector2(-0.6f, 0.3f), new Vector2(-0.3f, -0.4f), new Vector2(-0.6f, 0.3f), new Vector2(0f, 0.6f), new Vector2(0.6f, 0.3f), new Vector2(0.3f, -0.4f), new Vector2(0.6f, 0.3f), new Vector2(0.9f, -0.4f) },
            };
            Vector2[] f = figures[d.Variant % 4];
            m.Shine(glow, 0.9f);
            FloorRing(m, 1.2f, 0.014f, 0.01f, 32);
            for (int i = 0; i + 1 < f.Length; i++)
                Line(m, V(f[i].x, 0.01f, f[i].y), V(f[i + 1].x, 0.01f, f[i + 1].y), 0.014f);
            m.Shine(Light(glow, 0.35f), 2.6f);
            for (int i = 0; i < f.Length; i++)
                m.Turn(V(f[i].x, 0.012f, f[i].y), 8, 0.05f, 0f, 0.05f, 0.006f);
            for (int i = 0; i < 22; i++)
            {
                Vector3 p = Round(i * 137.5f, 1.12f * Mathf.Sqrt(i / 22f), 0.012f);
                m.Turn(p, 4, 0.016f, 0f, 0.016f, 0.004f);
            }
            d.Shines(V(0f, 0.7f, 0f), glow, 0.45f, 4.5f);
        }
    }
}
