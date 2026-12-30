using UnityEngine;

namespace ProceduralDungeon
{
    // Traps, portals, doors and levers, and those who wait in a dungeon nobody has given creatures to.
    // The names of the parts matter here: what makes a trap or a lever work looks for its "Pivot", "Blade", "Handle", "Wire",
    // "Active" or "Lit" part, a door for its "Leaf", the crowd of a pit fight for every "Spectator".
    public static partial class PropModels
    {
        private static void Works()
        {
            const string t = "Traps";
            Add(DungeonPrimitive.SpikeTrap, "Spike Trap", t, 4, Lies(1.2f, 1.2f, 0.24f), SpikeTrap);
            Add(DungeonPrimitive.FireTrap, "Fire Jet", t, 3, Lies(1.2f, 1.2f, 0.12f), FireTrap);
            Add(DungeonPrimitive.LavaPool, "Lava Pool", t, 3, Lies(3.9f, 3.3f, 0.24f), LavaPool);
            Add(DungeonPrimitive.SporeVent, "Spore Vent", t, 3, Lies(0.96f, 0.96f, 0.3f), SporeVent);
            Add(DungeonPrimitive.GasVent, "Gas Vent", t, 3, Lies(0.86f, 0.86f, 0.12f), GasVent);
            Add(DungeonPrimitive.BladeTrap, "Swinging Blade", t, 3, Hangs(1.64f, 0.5f, 0.78f, 5f), BladeTrap, true);
            Add(DungeonPrimitive.LogTrap, "Swinging Log", t, 3, Hangs(2.02f, 0.96f, 0.44f, 5f), LogTrap, true);
            Add(DungeonPrimitive.DartTrap, "Dart Wall", t, 4, OnWall(0.66f, 0.86f, 1.56f, 0.18f, 0.16f), DartTrap);
            Add(DungeonPrimitive.Tripwire, "Tripwire", t, 2, new PropBox(-1.5f, 1.5f, 0f, 0.42f, -0.08f, 0.08f, PropBody.Flat), Tripwire, true).Spans = true;

            const string w = "Portals and Mechanisms";
            Add(DungeonPrimitive.EntrancePortal, "Entrance Portal", w, 1, Stands(3.2f, 1f, 3.12f), EntrancePortal);
            Add(DungeonPrimitive.ExitPortal, "Exit Portal", w, 1, Stands(3.2f, 1f, 3.12f), ExitPortal);
            Add(DungeonPrimitive.Teleporter, "Teleport Pad", w, 3, Lies(1.5f, 1.5f, 0.64f), Teleporter);
            Add(DungeonPrimitive.MagicPainting, "Magic Painting", w, 2, OnWall(1.96f, 0.1f, 2.66f, 0.08f, 0.12f), MagicPainting);
            Add(DungeonPrimitive.PressurePlate, "Pressure Plate", w, 6, Lies(1.12f, 1.12f, 0.12f), PressurePlate);
            Add(DungeonPrimitive.Key, "Key", w, 3, Hangs(0.32f, 0.32f, 0.3f, 0.98f), Key);
            Add(DungeonPrimitive.Lever, "Lever", w, 4, OnWall(0.42f, -0.32f, 0.36f, 0.02f, 0.46f), Lever);
            Add(DungeonPrimitive.MovingPlatform, "Moving Platform", w, 3, new PropBox(-0.76f, 0.76f, -1.2f, 0.02f, -0.76f, 0.76f, PropBody.Flat), MovingPlatform, true);
            Add(DungeonPrimitive.Railing, "Railing", w, 4, Stands(2.04f, 0.2f, 1.12f), Railing);

            const string c = "Creatures";
            Add(DungeonPrimitive.PlaceholderMob, "Lost Soul", c, 4, Stands(1.24f, 1.5f, 2.06f), LostSoul);
            Add(DungeonPrimitive.PlaceholderBoss, "Dungeon Lord", c, 2, Stands(1.6f, 1.7f, 3.6f), DungeonLord);
            Add(DungeonPrimitive.Spectators, "Spectators", c, 3, new PropBox(-1.56f, 1.56f, 0f, 2.9f, -1.14f, 0.3f, PropBody.Solid), Spectators);
        }

        // ------------------------------------------------------------------ traps in the floor

        private static void SpikeTrap(PropDesign d)
        {
            bool stakes = d.Variant == 2, old = d.Variant == 3;
            Color plate = stakes ? d.Colors.DarkWood : d.Variant == 1 ? Mix(d.Colors.DarkStone, d.Colors.Iron, 0.5f) : d.Colors.DarkStone;
            Color point = stakes ? d.Colors.PaleWood : old ? Mix(d.Colors.Rust, d.Colors.Iron, 0.4f) : d.Colors.Steel;
            // The first part stays where it is, those after it rise when the trap goes off (see DungeonHazard).
            d.Draw(d.Part("Plate", default), () =>
            {
                PropMesh m = d.Into;
                m.Paint(d.Colors.Soot).Box(V(0f, 0.008f, 0f), V(1.1f, 0.016f, 1.1f));
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Vary(plate, 0.08f)).Box(V(s * 0.55f, 0.03f, 0f), V(0.1f, 0.06f, 1.2f), default, new Vector2(0.7f, 1f));
                    m.Paint(d.Vary(plate, 0.08f)).Box(V(0f, 0.03f, s * 0.55f), V(1f, 0.06f, 0.1f), default, new Vector2(1f, 0.7f));
                }
                for (int i = -1; i <= 1; i++)
                    for (int k = -1; k <= 1; k++)
                        if (stakes)
                            m.Paint(d.Vary(plate, 0.14f)).Box(V(k * 0.335f, 0.026f, i * 0.28f), V(0.332f, 0.045f, 0.17f), V(0f, d.Dice.Between(-2f, 2f), 0f));
                        else
                            m.Paint(d.Vary(plate, 0.1f)).Block(V(k * 0.335f, 0.024f, i * 0.28f), V(0.32f, 0.048f, 0.19f), 0.012f);
                if (d.Variant == 1)
                    for (int i = 0; i < 4; i++)
                        m.Paint(d.Colors.Iron, Metal).Ball(V((i % 2 - 0.5f) * 1.1f, 0.06f, (i / 2 - 0.5f) * 1.1f), V(0.035f, 0.022f, 0.035f), 6, 3, 0f, 1f);
                if (old || d.Variant == 0)
                {
                    m.Paint(d.Colors.Blood);
                    Blot(d, V(0.16f, 0.052f, 0.24f), 0.16f, 9, 0.4f);
                    Blot(d, V(-0.22f, 0.052f, -0.26f), 0.1f, 8, 0.4f);
                }
                if (old)
                {
                    Skull(d, V(-0.34f, 0.045f, 0.3f), V(-8f, 40f, 24f), 0.9f, d.Colors.OldBone);
                    LongBone(d, V(0.1f, 0.075f, -0.28f), V(0.44f, 0.07f, -0.06f), 0.014f, d.Colors.OldBone);
                }
            });
            d.Draw(d.Part("Spikes", default), () =>
            {
                for (int i = 0; i < 16; i++)
                {
                    float x = (i % 4 - 1.5f) * 0.28f, z = (i / 4 - 1.5f) * 0.28f, tip = d.Dice.Between(0.1f, 0.19f);
                    if (old && i % 7 == 3)
                        tip -= 0.14f;   // broken off
                    d.Into.Paint(d.Vary(point, 0.1f), stakes ? Matte : Metal).Rod(V(x, -0.42f, z), V(x + d.Dice.Between(-0.01f, 0.01f), tip, z), 0.036f, old && i % 7 == 3 ? 0.012f : 0.002f, stakes ? 5 : 4);
                }
            });
        }

        private static void FireTrap(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Variant == 2 ? d.Colors.DarkRock : d.Colors.DarkStone, 0.06f), metal = d.Vary(d.Variant == 1 ? d.Colors.Brass : d.Colors.Iron, 0.08f);
            m.Paint(stone).Block(V(0f, 0.02f, 0f), V(1.2f, 0.05f, 1.2f), 0.016f);
            m.Paint(d.Colors.Soot);
            Blot(d, V(0f, 0.049f, 0f), 0.6f, 15, 0.14f);
            m.Shine(d.Colors.Ember, 1.5f);
            Disc(m, V(0f, 0.054f, 0f), 0.36f, 12);
            for (int i = 0; i < 9; i++)
            {
                m.Paint(d.Colors.Soot).Rock(Round(i * 137.5f, 0.31f * Mathf.Sqrt((i + 0.5f) / 9f), 0.058f), V(0.13f, 0.035f, 0.12f), i, V(0f, i * 50f, 0f));
                if (i % 2 == 0)
                    m.Shine(d.Colors.Lava, 2.6f).Rock(Round(i * 137.5f + 40f, 0.26f * Mathf.Sqrt((i + 0.5f) / 9f), 0.062f), V(0.07f, 0.03f, 0.06f), i + 20);
            }
            m.Paint(metal, Metal).Hoop(V(0f, 0.046f, 0f), 0.47f, 0.05f, 0.075f, 16);
            if (d.Variant == 1)
            {   // four dragon mouths that point inwards
                for (int i = 0; i < 4; i++)
                {
                    m.Push(Round(45f + i * 90f, 0.56f, 0.05f), V(0f, 225f + i * 90f, 0f));
                    m.Paint(metal, Metal).Box(V(0f, 0.022f, 0.02f), V(0.12f, 0.05f, 0.2f), V(-12f, 0f, 0f), new Vector2(0.7f, 0.9f));
                    m.Paint(d.Colors.Soot).Box(V(0f, 0.04f, 0.124f), V(0.06f, 0.026f, 0.016f), V(-12f, 0f, 0f));
                    m.Pop();
                }
            }
            else
            {
                for (int i = -2; i <= 2; i++)
                {
                    float half = Mathf.Sqrt(0.44f * 0.44f - i * i * 0.0256f);
                    m.Paint(d.Vary(metal, 0.06f), Metal).Box(V(i * 0.16f, 0.084f, 0f), V(0.034f, 0.018f, half * 2f));
                }
                for (int i = -1; i <= 1; i += 2)
                    m.Paint(d.Vary(metal, 0.06f), Metal).Box(V(0f, 0.096f, i * 0.17f), V(0.8f, 0.014f, 0.03f));
            }
            // What comes out of it (DungeonHazard shows "Active" while it is dangerous).
            PropPart active = d.Part("Active", V(0f, 0.06f, 0f)), flame = d.Part("Flame", default, default, active);
            d.Draw(flame, () =>
            {
                // Tall and narrow: it is blown out of the ground.
                Tongue(d, Vector3.zero, 2.05f, 0.2f, 0f);
                for (int i = 0; i < 9; i++)
                    Tongue(d, Round(i * 40f + d.Dice.Between(-12f, 12f), i % 2 == 0 ? 0.31f : 0.19f), d.Dice.Between(0.6f, 1f) * (i % 2 == 0 ? 1.15f : 1.75f), d.Dice.Between(0.1f, 0.14f), i * 40f);
            });
            d.Burns(V(0f, 1.1f, 0f), 1.15f, 6f, flame, active);
        }

        /// <summary>One tongue of a big fire: red outside, bright at its foot, bending a little towards <paramref name="yaw"/>.</summary>
        private static void Tongue(PropDesign d, Vector3 foot, float height, float width, float yaw)
        {
            PropMesh m = d.Into.Push(foot, V(d.Dice.Between(2f, 7f), yaw, 0f));
            m.Shine(Mix(d.Light, d.Colors.Ember, 0.45f), 2.1f).Turn(Vector3.zero, 6, width * 0.7f, 0f, width, height * 0.16f, width * 0.78f, height * 0.42f, width * 0.42f, height * 0.72f, 0f, height);
            m.Shine(Light(d.Light, 0.35f), 2.9f);
            for (int s = -1; s <= 1; s += 2)
                m.Turn(V(0f, 0f, s * width * 0.42f), 5, width * 0.36f, 0f, width * 0.62f, height * 0.12f, width * 0.34f, height * 0.34f, 0f, height * 0.58f);
            m.Pop();
        }

        /// <summary>How far a lava pool reaches to each side (and 0.8 times that to the front and back): its versions differ in size.</summary>
        public static float LavaRadius(int variant) => 1.1f + ((variant % 3) + 3) % 3 * 0.3f;

        private static void LavaPool(PropDesign d)
        {
            PropMesh m = d.Into;
            const int n = 20;
            float r = LavaRadius(d.Variant);
            var wave = new float[n];
            for (int i = 0; i < n; i++)
                wave[i] = d.Dice.Between(0.93f, 1.04f);
            void Pool(float grow, float y)
            {
                for (int i = 0; i < n; i++)
                {
                    int k = (i + 1) % n;
                    Vector3 a = Round(i * 360f / n, r * wave[i] * grow), b = Round(k * 360f / n, r * wave[k] * grow);
                    m.Triangle(V(0f, y, 0f), V(a.x, y, a.z * 0.8f), V(b.x, y, b.z * 0.8f));
                }
            }
            m.Paint(d.Colors.Soot);
            Pool(1.13f, 0.012f);
            m.Shine(Mix(d.Colors.Ember, d.Colors.Lava, 0.4f), 1.7f);
            Pool(1f, 0.024f);
            m.Shine(d.Colors.Lava, 2.6f);
            Pool(0.8f, 0.032f);
            m.Shine(Mix(d.Colors.Lava, new Color(1f, 0.85f, 0.35f), 0.55f), 3.2f);
            Pool(0.42f, 0.04f);
            // Its rim of broken rock, and crusts that swim on it.
            for (int i = 0; i < n; i++)
            {
                Vector3 p = Round((i + 0.5f) * 360f / n, r * 1.03f * (wave[i] + wave[(i + 1) % n]) * 0.5f);
                float s = d.Dice.Between(0.2f, 0.36f);
                m.Paint(d.Vary(d.Colors.DarkRock, 0.16f)).Rock(V(p.x, 0.03f, p.z * 0.8f), V(s * 1.25f, d.Dice.Between(0.14f, 0.3f), s), i * 7 + d.Variant, V(0f, i * 40f, 0f));
            }
            for (int i = 0; i < 8 + d.Variant * 2; i++)
            {
                Vector3 p = Round(i * 137.5f + 30f, r * 0.82f * Mathf.Sqrt((i + 0.6f) / (8f + d.Variant * 2f)));
                float s = d.Dice.Between(0.13f, 0.3f);
                m.Paint(d.Vary(d.Colors.Soot, 0.3f)).Rock(V(p.x, 0.042f, p.z * 0.8f), V(s * 1.3f, 0.045f, s), i + 60, V(0f, i * 70f, 0f));
            }
            for (int i = 0; i < 5; i++)
            {
                Vector3 p = Round(i * 73f + 15f, r * d.Dice.Between(0.15f, 0.62f));
                float s = d.Dice.Between(0.05f, 0.1f);
                m.Shine(Mix(d.Colors.Lava, new Color(1f, 0.9f, 0.5f), 0.4f), 3f).Ball(V(p.x, 0.035f, p.z * 0.8f), V(s, s * 0.75f, s), 7, 4, 0f, 1f);
            }
            d.Lights.Add(new PropLight { Position = V(0f, 0.8f, 0f), Color = d.LightOr(d.Colors.Lava), Range = d.LightWasGiven ? 0f : 7f, Strength = 0.82f, Flickers = true });
        }

        private static void SporeVent(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = d.LightOr(d.Colors.Poison), skin = d.Vary(d.Variant == 2 ? d.Colors.DarkRock : Mix(d.Colors.Fungus, d.Colors.Soil, 0.42f));
            for (int i = 0; i < 9; i++)
            {
                float a = i * 40f + d.Dice.Between(-9f, 9f), far = d.Dice.Between(0.37f, 0.47f);
                m.Paint(d.Vary(Dark(skin, 0.82f), 0.14f)).Path(new[] { Round(a, 0.2f, 0.1f), Round(a + 7f, 0.31f, 0.055f), Round(a - 4f, far, 0.004f) }, 0.042f, 0.012f, 5);
            }
            if (d.Variant == 1)
            {   // puffballs that burst
                for (int i = 0; i < 6; i++)
                {
                    float s = i == 0 ? 0.17f : d.Dice.Between(0.075f, 0.12f);
                    Vector3 at = i == 0 ? V(0f, 0.12f, 0f) : Round(i * 72f, 0.25f, s * 0.7f);
                    m.Paint(d.Vary(Light(skin, 0.24f), 0.1f)).Ball(at, V(s, s * 0.86f, s), 8, 5);
                    m.Paint(d.Colors.Soot).Turn(at + V(0f, s * 0.72f, 0f), 6, s * 0.34f, 0f, s * 0.24f, s * 0.2f, s * 0.12f, s * 0.06f);
                    m.Shine(glow, 1.8f);
                    Disc(m, at + V(0f, s * 0.8f, 0f), s * 0.14f, 6);
                }
            }
            else
            {   // a mouth in the ground
                m.Paint(skin).Turn(Vector3.zero, 9, 0.34f, 0f, 0.29f, 0.09f, 0.21f, 0.2f, 0.17f, 0.21f, 0.12f, 0.1f);
                m.Shine(glow, 1.7f);
                Disc(m, V(0f, 0.107f, 0f), 0.12f, 9);
                for (int i = 0; i < 9; i++)
                    if (d.Variant == 0)
                        m.Paint(d.Vary(Light(skin, 0.3f))).Leaf(Round(i * 40f, 0.185f, 0.205f), Round(i * 40f, 0.24f, 0.27f), 0.07f, 0.012f, 2);
                    else
                        m.Paint(d.Vary(skin, 0.2f)).Rock(Round(i * 40f, 0.26f, 0.09f), V(0.14f, 0.12f, 0.12f), i);
                for (int i = 0; i < 8; i++)
                    m.Shine(d.Vary(glow, 0.2f), 1.1f).Ball(Round(i * 137.5f, d.Dice.Between(0.27f, 0.32f), d.Dice.Between(0.05f, 0.1f)), Vector3.one * d.Dice.Between(0.015f, 0.03f), 6, 3);
            }
            PropPart active = d.Part("Active", V(0f, 0.2f, 0f)), cloud = d.Moving("Spores", default, V(0f, 26f, 0f), 0.07f, 0f, 3f, default, active);
            cloud.CastsShadow = false;
            d.Draw(cloud, () =>
            {
                PropMesh into = d.Into;
                // Four threads of dust that wind up and spread, and single spores all around.
                for (int k = 0; k < 4; k++)
                    for (int i = 0; i < 15; i++)
                    {
                        float up = i / 14f, s = Mathf.Lerp(0.028f, 0.105f, Mathf.Sin(up * 2.6f)) * d.Dice.Between(0.7f, 1.25f);
                        Vector3 at = Round(k * 90f + up * 210f + d.Dice.Between(-7f, 7f), Mathf.Lerp(0.05f, 0.95f, up * up) + d.Dice.Between(-0.04f, 0.04f), 0.04f + 1.45f * up);
                        into.Paint(d.Vary(Mix(glow, d.Colors.Linen, 0.35f + 0.35f * up), 0.14f)).Ball(at, V(s, s * 0.8f, s), 6, 3);
                    }
                for (int i = 0; i < 80; i++)
                    into.Shine(Light(glow, 0.3f), 2.3f).Rock(Round(i * 137.5f, 1.1f * Mathf.Sqrt((i + 0.5f) / 80f), d.Dice.Between(0f, 1.6f)), Vector3.one * d.Dice.Between(0.014f, 0.036f), i);
            });
            d.Shines(V(0f, 0.9f, 0f), glow, 0.5f, 4f, active);
        }

        private static void GasVent(PropDesign d)
        {
            PropMesh m = d.Into;
            Color metal = d.Vary(d.Variant == 1 ? d.Colors.Copper : d.Colors.Iron, 0.08f), glow = Mix(d.Colors.Poison, d.Colors.Leaf, 0.25f);
            if (d.Variant == 2)
            {
                m.Paint(d.Vary(d.Colors.DarkStone, 0.06f)).Block(V(0f, 0.02f, 0f), V(0.84f, 0.05f, 0.84f), 0.014f);
                m.Shine(glow, 0.9f).Box(V(0f, 0.047f, 0f), V(0.58f, 0.008f, 0.58f));
                for (int i = -2; i <= 2; i++)
                    m.Paint(d.Vary(metal), Metal).Box(V(i * 0.125f, 0.066f, 0f), V(0.05f, 0.03f, 0.62f));
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(metal, Metal).Box(V(0f, 0.07f, s * 0.31f), V(0.68f, 0.045f, 0.06f)).Box(V(s * 0.31f, 0.07f, 0f), V(0.06f, 0.045f, 0.62f));
                return;
            }
            m.Paint(Dark(metal, 0.8f), Metal).Turn(Vector3.zero, 16, 0.42f, 0f, 0.42f, 0.03f, 0.38f, 0.05f, 0.31f, 0.05f, 0.3f, 0.02f);
            m.Shine(glow, 0.9f);
            Disc(m, V(0f, 0.026f, 0f), 0.31f, 16);
            if (d.Variant == 0)
            {
                for (int i = -2; i <= 2; i++)
                    m.Paint(d.Vary(metal), Metal).Box(V(0f, 0.05f, i * 0.115f), V(Mathf.Sqrt(0.32f * 0.32f - i * i * 0.0132f) * 2f, 0.022f, 0.045f));
                m.Paint(metal, Metal).Box(V(0f, 0.062f, 0f), V(0.05f, 0.018f, 0.62f));
            }
            else
            {   // a flower of slots
                for (int i = 0; i < 8; i++)
                    m.Paint(d.Vary(metal), Metal).Box(Round(i * 45f, 0.2f, 0.05f), V(0.075f, 0.024f, 0.24f), V(0f, i * 45f, 0f), new Vector2(0.8f, 1f));
                m.Paint(metal, Metal).Turn(V(0f, 0.03f, 0f), 12, 0.13f, 0f, 0.13f, 0.035f, 0.07f, 0.055f);
                m.Shine(glow, 1.2f);
                Disc(m, V(0f, 0.088f, 0f), 0.03f, 8);
            }
            for (int i = 0; i < 8; i++)
                m.Paint(metal, Metal).Ball(Round(i * 45f + 22.5f, 0.365f, 0.046f), V(0.022f, 0.014f, 0.022f), 5, 2, 0f, 1f);
        }

        // ------------------------------------------------------------------ traps that swing and shoot

        /// <summary>The height a swinging trap hangs from: the ceiling's.</summary>
        private static float SwingsFrom(PropDesign d) => Mathf.Max(3.2f, d.Size);

        private static void BladeTrap(PropDesign d)
        {
            float top = SwingsFrom(d), arm = top - 1.2f;
            Color iron = d.Vary(d.Colors.Iron, 0.08f), steel = d.Variant == 2 ? Mix(d.Colors.Steel, d.Colors.Rust, 0.4f) : d.Colors.Steel;
            PropMesh m = d.Into;
            // The bearing under the ceiling: the blade swings to the left and right, so its axle runs from front to back.
            m.Paint(d.Vary(d.Colors.DarkWood)).Box(V(0f, top - 0.05f, 0f), V(0.62f, 0.1f, 0.5f));
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(iron, Metal).Post(V(0f, top - 0.34f, s * 0.15f), V(0.12f, 0.26f, 0.045f), default, new Vector2(2.2f, 1f));
                m.Ball(V(0f, top - 0.2f, s * 0.185f), V(0.045f, 0.045f, 0.03f), 7, 4);
            }
            m.Rod(V(0f, top - 0.2f, -0.2f), V(0f, top - 0.2f, 0.2f), 0.034f, null, 7);
            PropPart pivot = d.Part("Pivot", V(0f, top - 0.2f, 0f));
            d.Draw(pivot, () =>
            {
                PropMesh p = d.Into;
                p.Paint(iron, Metal).Rod(V(0f, 0f, -0.08f), V(0f, 0f, 0.08f), 0.085f, null, 9);
                p.Rod(Vector3.zero, V(0f, 0.42f - arm, 0f), 0.034f, 0.028f, 6);
                for (int i = 1; i < 4; i++)
                    p.Paint(Dark(iron, 0.85f), Metal).Turn(V(0f, -(arm - 0.42f) * i / 4f - 0.03f, 0f), 7, 0.036f, 0f, 0.05f, 0.015f, 0.05f, 0.045f, 0.036f, 0.06f);
            });
            PropPart blade = d.Part("Blade", V(0f, -arm, 0f), default, pivot);
            d.Draw(blade, () =>
            {
                PropMesh b = d.Into;
                // A crescent: outside a circle around a point above it, inside a smaller one.
                const int n = 12;
                const float reach = 70f;
                Vector2 At(float angle, float radius) => new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad) * radius, 0.64f - Mathf.Cos(angle * Mathf.Deg2Rad) * radius);
                float Inner(float angle) => Mathf.Lerp(0.5f, 0.8f, Mathf.Pow(Mathf.Abs(angle) / reach, 1.6f));
                for (int i = 0; i < n; i++)
                {
                    float a0 = Mathf.Lerp(-reach, reach, i / (float)n), a1 = Mathf.Lerp(-reach, reach, (i + 1f) / n);
                    b.Paint(d.Vary(Dark(steel, 0.86f), 0.05f), Metal);
                    PlateAt(b, new[] { At(a0, Inner(a0)), At(a1, Inner(a1)), At(a1, 0.8f), At(a0, 0.8f) }, default, 0.05f);
                    b.Paint(Light(steel, 0.25f), Metal);   // the edge
                    PlateAt(b, new[] { At(a0, 0.79f), At(a1, 0.79f), At(a1, 0.845f), At(a0, 0.845f) }, default, 0.02f);
                }
                b.Paint(iron, Metal).Block(V(0f, 0.27f, 0f), V(0.22f, 0.36f, 0.1f), 0.03f);
                b.Rod(V(0f, 0.4f, 0f), V(0f, 0.55f, 0f), 0.06f, 0.04f, 7);
                for (int s = -1; s <= 1; s += 2)
                    for (int i = 0; i < 2; i++)
                        b.Paint(d.Colors.Brass, Metal).Ball(V(0f, 0.19f + i * 0.15f, s * 0.052f), V(0.03f, 0.03f, 0.016f), 6, 3);
                if (d.Variant == 1)
                    for (int s = -1; s <= 1; s += 2)   // hooks at its back
                        b.Paint(steel, Metal).Path(new[] { V(s * 0.1f, 0.34f, 0f), V(s * 0.3f, 0.4f, 0f), V(s * 0.42f, 0.54f, 0f) }, 0.034f, 0.004f, 5);
                if (d.Variant != 1)
                {
                    b.Paint(d.Colors.Blood, Glossy);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector2 p0 = At(24f * s, 0.835f), p1 = At(38f * s, 0.835f), p2 = At(33f * s, 0.7f), p3 = At(26f * s, 0.74f);
                        b.Quad(V(p0.x, p0.y, s * 0.028f), V(p1.x, p1.y, s * 0.028f), V(p2.x, p2.y, s * 0.028f), V(p3.x, p3.y, s * 0.028f), V(0f, 0f, s));
                    }
                }
            });
        }

        private static void LogTrap(PropDesign d)
        {
            float top = SwingsFrom(d), arm = top - 1.1f;
            PropMesh m = d.Into;
            Color bark = d.Vary(d.Colors.Bark), rope = d.Variant == 2 ? d.Colors.Iron : d.Colors.Rope;
            m.Paint(d.Vary(d.Colors.DarkWood)).Box(V(0f, top - 0.09f, 0f), V(1.84f, 0.18f, 0.22f));
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Colors.Iron, Metal).Box(V(s * 0.7f, top - 0.09f, 0f), V(0.09f, 0.2f, 0.25f));
                Ring(m, V(s * 0.7f, top - 0.22f, 0f), 0.045f, 0.022f, V(90f, 0f, 0f), 7);
            }
            PropPart pivot = d.Part("Pivot", V(0f, top - 0.2f, 0f));
            d.Draw(pivot, () =>
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    if (d.Variant == 2)
                        Chain(d.Into.Paint(rope, Metal), V(s * 0.7f, 0f, 0f), V(s * 0.7f, 0.34f - arm, 0f), 0.06f);
                    else
                        d.Into.Paint(d.Vary(rope)).Rod(V(s * 0.7f, 0f, 0f), V(s * 0.7f, 0.33f - arm, 0f), 0.022f, null, 6);
                }
            });
            PropPart log = d.Part("Blade", V(0f, -arm, 0f), default, pivot);
            d.Draw(log, () =>
            {
                PropMesh b = d.Into.Push(default, V(0f, 0f, 90f));
                b.Paint(bark).Turn(V(0f, -0.95f, 0f), 11, 0.33f, 0f, 0.35f, 0.3f, 0.335f, 1f, 0.35f, 1.5f, 0.32f, 1.9f);
                for (int s = -1; s <= 1; s += 2)
                {
                    b.Paint(d.Colors.PaleWood).Turn(V(0f, s * 0.955f, 0f), 11, 0.27f, -0.006f, 0.27f, 0.006f);
                    b.Paint(Dark(d.Colors.PaleWood, 0.8f)).Turn(V(0f, s * 0.962f, 0f), 11, 0.13f, -0.005f, 0.13f, 0.005f);
                    if (d.Variant == 2)
                        b.Paint(d.Colors.Iron, Metal).Hoop(V(0f, s * 0.7f - 0.05f, 0f), 0.375f, 0.1f, 0.05f, 11);
                    else
                        for (int k = -1; k <= 1; k++)
                            b.Paint(d.Vary(d.Colors.Rope)).Hoop(V(0f, s * 0.7f + k * 0.042f - 0.02f, 0f), 0.375f, 0.04f, 0.05f, 11);
                }
                b.Pop();
                if (d.Variant != 0)
                    for (int s = -1; s <= 1; s += 2)
                        for (int i = 0; i < 6; i++)   // spikes to the front and back, the way it swings
                        {
                            float x = -0.5f + (i % 3) * 0.5f, y = i < 3 ? 0.12f : -0.12f;
                            b.Paint(d.Vary(d.Variant == 2 ? d.Colors.Steel : d.Colors.PaleWood), d.Variant == 2 ? Metal : Matte).Rod(V(x, y, s * 0.28f), V(x, y * 1.35f, s * 0.47f), 0.045f, 0.002f, 5);
                        }
                else
                    for (int i = 0; i < 3; i++)   // the stumps of its branches
                        b.Paint(bark).Rod(V(-0.4f + i * 0.4f, 0f, 0f), V(-0.4f + i * 0.4f, 0f, 0f) + V(0.05f, Mathf.Sin(i * 2.2f + 0.6f) * 0.4f, Mathf.Cos(i * 2.2f + 0.6f) * 0.4f), 0.075f, 0.05f, 6);
                if (d.Variant == 1)
                    for (int i = 0; i < 5; i++)
                        b.Paint(d.Vary(d.Colors.Moss)).Ball(V(-0.55f + i * 0.27f, 0.31f, d.Dice.Between(-0.08f, 0.08f)), V(0.14f, 0.05f, 0.12f), 7, 3);
            });
        }

        /// <summary>Holes in the wall, 1.2 m high, that shoot: a stone face, a skull, tubes in a bronze plate, a carved slab.</summary>
        private static void DartTrap(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.DarkStone, 0.06f), light = Light(stone, 0.12f);
            m.Paint(Dark(stone, 0.85f)).Block(V(0f, 1.2f, -0.135f), V(0.62f, 0.62f, 0.09f), 0.02f);
            void Hole(float x, float y, float z, float r = 0.034f, bool rim = true)
            {
                if (rim)
                    m.Paint(d.Colors.Iron, Metal).Push(V(x, y, z), V(90f, 0f, 0f)).Turn(V(0f, -0.05f, 0f), 9, r + 0.02f, 0f, r + 0.02f, 0.062f, r, 0.062f, r, 0.03f).Pop();
                m.Paint(d.Colors.Soot).Push(V(x, y, z), V(90f, 0f, 0f)).Turn(V(0f, -0.04f, 0f), 9, r, 0f, r, rim ? 0.04f : 0.052f).Pop();
            }
            switch (d.Variant)
            {
                case 0:   // a face that shows its teeth
                    m.Paint(stone).Ball(V(0f, 1.23f, -0.09f), V(0.24f, 0.27f, 0.11f), 11, 7);
                    m.Paint(light).Box(V(0f, 1.34f, 0.006f), V(0.34f, 0.05f, 0.07f), V(-12f, 0f, 0f), new Vector2(0.8f, 0.8f)).Box(V(0f, 1.25f, 0.03f), V(0.07f, 0.13f, 0.08f), V(-16f, 0f, 0f), new Vector2(0.55f, 0.4f));
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(light).Ball(V(s * 0.13f, 1.16f, -0.01f), V(0.075f, 0.06f, 0.05f), 7, 4);
                        m.Paint(d.Colors.Soot).Box(V(s * 0.09f, 1.292f, 0.012f), V(0.07f, 0.036f, 0.02f), V(0f, 0f, s * 14f));
                        m.Paint(stone).Path(new[] { V(s * 0.17f, 1.4f, -0.06f), V(s * 0.24f, 1.47f, -0.03f), V(s * 0.23f, 1.545f, 0.02f) }, 0.04f, 0.006f, 6);
                    }
                    m.Paint(d.Colors.Soot).Ball(V(0f, 1.1f, 0.0f), V(0.1f, 0.065f, 0.045f), 9, 5);
                    for (int i = 0; i < 6; i++)
                        m.Paint(d.Colors.Bone).Post(V((i % 3 - 1) * 0.052f, i < 3 ? 1.158f : 1.05f, 0.03f), V(0.026f, 0.045f, 0.02f), i < 3 ? V(180f, 0f, 0f) : default, new Vector2(0.2f, 0.4f));
                    Hole(0f, 1.1f, 0.035f, 0.024f);
                    break;
                case 1:   // three tubes in bronze
                    m.Paint(d.Colors.Brass, Metal).Push(V(0f, 1.2f, -0.09f), V(90f, 0f, 0f)).Turn(Vector3.zero, 14, 0.27f, 0f, 0.27f, 0.03f, 0.2f, 0.06f, 0.09f, 0.065f).Pop();
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 p = Round(i * 45f, 0.235f);
                        m.Paint(Light(d.Colors.Brass, 0.2f), Metal).Ball(V(p.x, 1.2f + p.z, -0.056f), Vector3.one * 0.018f, 5, 3);
                    }
                    for (int i = -1; i <= 1; i++)
                        Hole(i * 0.115f, 1.2f - Mathf.Abs(i) * 0.045f, 0.0f, 0.028f);
                    break;
                case 2:   // a skull
                    m.Paint(stone).Push(V(0f, 1.2f, -0.1f), V(90f, 0f, 0f)).Turn(Vector3.zero, 12, 0.28f, 0f, 0.28f, 0.03f, 0.22f, 0.05f).Pop();
                    Skull(d, V(0f, 0.985f, 0.01f), default, 1.7f, Light(d.Colors.OldBone, 0.05f));
                    for (int s = -1; s <= 1; s += 2)
                        LongBone(d, V(s * 0.24f, 0.97f, -0.035f), V(-s * 0.22f, 1.09f, -0.035f), 0.024f, d.Colors.OldBone);
                    Hole(0f, 1.085f, 0.125f, 0.02f, false);
                    break;
                default:   // a carved slab with a row of slits
                    m.Paint(light).Block(V(0f, 1.2f, -0.08f), V(0.5f, 0.5f, 0.05f), 0.02f);
                    m.Paint(Dark(stone, 0.55f));
                    Emblem(d, V(0f, 1.32f, -0.053f), 0.17f, 7, 0.01f);
                    for (int i = -1; i <= 1; i++)
                    {
                        m.Paint(d.Colors.Iron, Metal).Box(V(i * 0.14f, 1.12f, -0.05f), V(0.085f, 0.17f, 0.03f));
                        m.Paint(d.Colors.Soot).Box(V(i * 0.14f, 1.12f, -0.038f), V(0.034f, 0.12f, 0.014f));
                    }
                    break;
            }
        }

        /// <summary>A cord across a passage as wide as its size, a hand's breadth above the ground.</summary>
        private static void Tripwire(PropDesign d)
        {
            float half = Mathf.Max(0.5f, d.Size * 0.5f);
            for (int s = -1; s <= 1; s += 2)
            {
                PropMesh m = d.Into.Push(V(s * half, 0f, 0f), V(0f, s < 0 ? 90f : -90f, 0f));   // looks into the passage
                m.Paint(d.Colors.Iron, Metal).Box(V(0f, 0.3f, 0.015f), V(0.1f, 0.17f, 0.03f));
                Ring(m, V(0f, 0.3f, 0.055f), 0.022f, 0.012f, V(0f, 0f, 90f), 7);
                m.Paint(d.Vary(d.Colors.DarkWood)).Post(V(0f, 0f, 0.05f), V(0.06f, 0.24f, 0.06f), V(0f, 20f, 0f), new Vector2(0.8f, 0.8f));
                m.Paint(d.Vary(d.Colors.Rope)).Hoop(V(0f, 0.18f, 0.05f), 0.043f, 0.035f, 0.012f, 7);
                m.Pop();
            }
            d.Draw(d.Part("Wire", V(0f, 0.3f, 0f)), () =>
            {
                PropMesh m = d.Into;
                const int n = 8;
                Vector3 At(int i)
                {
                    float x = Mathf.Lerp(-half + 0.05f, half - 0.05f, i / (float)n), t = x / half;
                    return V(x, -0.028f * (1f - t * t), 0f);
                }
                m.Paint(Light(d.Colors.Linen, 0.1f));
                for (int i = 0; i < n; i++)
                    m.Rod(At(i), At(i + 1), 0.006f, null, 4);
                if (d.Variant == 1)
                    for (int i = 2; i <= n - 2; i += 2)   // what is meant to make a noise
                        m.Paint(d.Colors.Brass, Metal).Turn(At(i) + V(0f, -0.075f, 0f), 7, 0.026f, 0f, 0.018f, 0.03f, 0.012f, 0.055f, 0.004f, 0.07f);
            });
        }

        // ------------------------------------------------------------------ portals

        private static void EntrancePortal(PropDesign d) => Gateway(d, d.LightOr(d.Colors.Portal), false);

        private static void ExitPortal(PropDesign d) => Gateway(d, d.LightOr(d.Colors.ExitPortal), true);

        /// <summary>A ring of stones one can walk through, with something bright turning in it. The way on wears a crown, the way home does not.</summary>
        private static void Gateway(PropDesign d, Color glow, bool onwards)
        {
            PropMesh m = d.Into;
            Color stone = d.Colors.DarkStone, light = d.Colors.Stone, metal = onwards ? d.Colors.Gold : d.Colors.Silver;
            Vector3 middle = V(0f, 1.46f, 0f);
            m.Paint(stone).Block(V(0f, 0.05f, 0f), V(3.2f, 0.1f, 1f), 0.02f);
            m.Paint(Light(stone, 0.06f)).Block(V(0f, 0.125f, 0f), V(2.86f, 0.06f, 0.76f), 0.015f);
            m.Shine(glow, 1.5f);
            for (int s = -1; s <= 1; s += 2)
                m.Box(V(0f, 0.158f, s * 0.3f), V(2.3f, 0.006f, 0.03f));
            const int n = 18;
            for (int i = 0; i < n; i++)
            {
                bool key = i % 3 == 0;
                m.Push(middle, V(0f, 0f, i * 360f / n));
                m.Paint(d.Vary(key ? light : stone, 0.08f)).Box(V(0f, 1.28f, 0f), V(0.4f, key ? 0.31f : 0.28f, key ? 0.42f : 0.34f), default, new Vector2(1.22f, 1f));
                if (key)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Push(V(0f, 1.28f, s * 0.214f), V(0f, s < 0 ? 180f : 0f, 0f));
                        m.Shine(glow, 2.4f);
                        Emblem(d, default, 0.17f, i / 3 % 2 == 0 ? 1 : 6);
                        m.Pop();
                    }
                m.Pop();
            }
            // The pillars that hold it.
            for (int s = -1; s <= 1; s += 2)
            {
                m.Push(V(s * 1.36f, 0.1f, 0f));
                m.Paint(d.Vary(light, 0.06f)).Post(Vector3.zero, V(0.42f, 0.2f, 0.62f), default, new Vector2(0.84f, 0.84f)).Post(V(0f, 0.2f, 0f), V(0.3f, 1.02f, 0.46f), default, new Vector2(0.86f, 0.8f));
                m.Paint(metal, Metal).Box(V(0f, 1.0f, 0f), V(0.31f, 0.05f, 0.45f)).Box(V(0f, 0.28f, 0f), V(0.33f, 0.05f, 0.5f));
                m.Paint(d.Vary(light, 0.06f)).Post(V(0f, 1.22f, 0f), V(0.3f, 0.26f, 0.42f), default, new Vector2(0.2f, 0.3f));
                m.Pop();
            }
            if (onwards)
            {   // a crown on its top
                for (int i = -2; i <= 2; i++)
                {
                    m.Push(middle, V(0f, 0f, i * 11f));
                    m.Paint(metal, Metal).Post(V(0f, 1.4f, 0f), V(0.1f, i == 0 ? 0.24f : 0.17f, 0.12f), default, new Vector2(0.1f, 0.3f));
                    m.Pop();
                }
                Gem(m, V(0f, 2.98f, 0.13f), 0.06f, glow);
            }
            else
            {
                m.Paint(metal, Metal).Turn(V(0f, 2.86f, 0f), 8, 0.12f, 0f, 0.07f, 0.06f, 0.1f, 0.1f, 0.03f, 0.2f, 0f, 0.24f);
            }
            Swirl(d, middle, 1.13f, glow, true);
            d.Shines(V(0f, 1.5f, 0.6f), glow, 1.14f, 9f);
            for (int s = -1; s <= 1; s += 2)
                d.Block(V(s * 1.36f, 1.35f, 0f), V(0.4f, 2.5f, 0.42f));
        }

        /// <summary>What turns in a portal: a dark veil and bright arms winding to its middle (facing the front, and the back too when <paramref name="both"/>).</summary>
        private static void Swirl(PropDesign d, Vector3 at, float radius, Color glow, bool both)
        {
            PropPart part = d.Moving("Swirl", at, V(0f, 0f, -26f));
            d.Draw(part, () =>
            {
                PropMesh m = d.Into;
                m.Shine(Dark(glow, 0.42f), 1f);
                PlateAt(m, Regular(24, radius), default, 0.012f);
                Vector3 Point(float turn, float r, float z)
                {
                    float a = turn * Mathf.Deg2Rad;
                    return V(Mathf.Sin(a) * r, Mathf.Cos(a) * r, z);
                }
                for (int side = both ? -1 : 1; side <= 1; side += 2)
                {
                    const int arms = 5, steps = 11;
                    for (int arm = 0; arm < arms; arm++)
                        for (int layer = 0; layer < 2; layer++)
                        {
                            m.Shine(layer == 0 ? glow : Light(glow, 0.55f), layer == 0 ? 1.8f : 2.8f);
                            float z = side * (0.012f + layer * 0.006f), wide = layer == 0 ? 1f : 0.4f;
                            for (int i = 0; i < steps; i++)
                            {
                                Vector3 Edge(int k, float way)
                                {
                                    float t = k / (float)steps, r = Mathf.Lerp(0.08f, 0.985f, t) * radius, width = Mathf.Sin(Mathf.Lerp(0.25f, Mathf.PI, t)) * 21f * wide;
                                    return Point(arm * 360f / arms + (1f - t) * 215f + way * width, r, z);
                                }
                                m.Quad(Edge(i, -1f), Edge(i, 1f), Edge(i + 1, 1f), Edge(i + 1, -1f), V(0f, 0f, side));
                            }
                        }
                    m.Shine(Light(glow, 0.8f), 3.2f);
                    var heart = new Vector3[10];
                    for (int i = 0; i < 10; i++)
                        heart[i] = Point(i * 36f, radius * 0.13f, side * 0.024f);
                    m.Polygon(heart, V(0f, 0f, side));
                }
            });
        }

        private static void Teleporter(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.DarkStone, 0.06f), glow = d.LightOr(d.Colors.Portal);
            m.Paint(stone).Turn(Vector3.zero, 16, 0.75f, 0f, 0.75f, 0.05f, 0.7f, 0.062f, 0.7f, 0.098f);
            m.Paint(Light(stone, 0.12f)).Turn(V(0f, 0.098f, 0f), 16, 0.6f, 0f, 0.6f, 0.005f);
            FloorRing(m.Shine(glow, 2.4f), 0.52f, 0.03f, 0.108f, 24);
            FloorRing(m.Shine(glow, 1.6f), 0.22f, 0.02f, 0.108f, 16);
            for (int i = 0; i < 4; i++)
            {
                m.Push(Round(45f + i * 90f, 0.62f, 0.09f), V(0f, 45f + i * 90f, 0f));
                m.Paint(d.Vary(stone, 0.08f)).Post(Vector3.zero, V(0.13f, 0.05f, 0.13f)).Post(V(0f, 0.05f, 0f), V(0.09f, 0.3f, 0.09f), default, new Vector2(0.66f, 0.66f));
                m.Shine(glow, 2.6f).Box(V(0f, 0.19f, 0.04f), V(0.02f, 0.16f, 0.012f), V(-3f, 0f, 0f));
                m.Turn(V(0f, 0.37f, 0f), 4, 0.02f, 0f, 0.05f, 0.05f, 0f, 0.15f);
                m.Pop();
            }
            PropPart runes = d.Moving("Runes", V(0f, 0.135f, 0f), V(0f, 32f, 0f), 0.014f);
            d.Draw(runes, () =>
            {
                PropMesh r = d.Into.Shine(Light(glow, 0.25f), 2.6f);
                // An eddy, a compass rose, or rings with corners, one in the other.
                int arms = d.Variant == 0 ? 5 : d.Variant == 1 ? 8 : 7;
                for (int i = 0; i < arms; i++)
                {
                    float a = i * 360f / arms, step = 360f / arms;
                    if (d.Variant == 0)
                        for (int k = 0; k < 5; k++)
                            Line(r, Round(a + k * 17f, 0.12f + k * 0.068f), Round(a + (k + 1) * 17f, 0.12f + (k + 1) * 0.068f), 0.03f - k * 0.004f);
                    else if (d.Variant == 1)
                        Line(r, Round(a, 0.13f), Round(a, i % 2 == 0 ? 0.47f : 0.33f), 0.022f);
                    else
                        for (int k = 0; k < 3; k++)
                            Line(r, Round(a + k * step * 0.33f, 0.16f + k * 0.14f), Round(a + step + k * step * 0.33f, 0.16f + k * 0.14f), 0.02f);
                    r.Push(Round(a + step * 0.5f, 0.39f), V(-90f, a + step * 0.5f, 0f));
                    if (d.Variant != 2)
                        Emblem(d, default, 0.085f, 1);
                    r.Pop();
                }
            });
            d.Shines(V(0f, 0.8f, 0f), glow, 0.73f, 5f);
            d.Block(V(0f, 0.05f, 0f), V(1.5f, 0.1f, 1.5f));
        }

        private static void MagicPainting(PropDesign d)
        {
            PropMesh m = d.Into;
            const float w = 1.6f, h = 2f, y = 1.3f;
            Color glow = d.LightOr(d.Colors.Portal), gold = d.Variant == 0 ? d.Colors.Gold : d.Colors.Silver;
            m.Paint(Dark(gold, 0.7f), Metal).Box(V(0f, y, -0.05f), V(w + 0.1f, h + 0.1f, 0.05f));
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(gold, Metal).Box(V(0f, y + s * (h * 0.5f + 0.05f), 0.01f), V(w + 0.26f, 0.13f, 0.1f)).Box(V(s * (w * 0.5f + 0.05f), y, 0.01f), V(0.13f, h, 0.1f));
                m.Paint(Light(gold, 0.2f), Metal).Box(V(0f, y + s * (h * 0.5f + 0.05f), 0.064f), V(w + 0.14f, 0.045f, 0.02f)).Box(V(s * (w * 0.5f + 0.05f), y, 0.064f), V(0.045f, h, 0.02f));
                for (int k = -1; k <= 1; k += 2)
                {
                    m.Paint(gold, Metal).Block(V(s * (w * 0.5f + 0.06f), y + k * (h * 0.5f + 0.06f), 0.02f), V(0.2f, 0.2f, 0.13f), 0.04f);
                    Gem(m, V(s * (w * 0.5f + 0.06f), y + k * (h * 0.5f + 0.06f), 0.09f), 0.035f, glow);
                }
            }
            m.Paint(gold, Metal);
            PlateAt(m, new[] { new Vector2(-0.34f, 0f), new Vector2(0.34f, 0f), new Vector2(0.2f, 0.12f), new Vector2(0f, 0.18f), new Vector2(-0.2f, 0.12f) }, V(0f, y + h * 0.5f + 0.11f, 0.01f), 0.08f);
            m.Shine(glow, 2.2f);
            Emblem(d, V(0f, y + h * 0.5f + 0.18f, 0.055f), 0.1f, 1);
            // A night sky that is not painted: stars, and something that turns.
            m.Shine(Dark(glow, 0.2f), 1f).Box(V(0f, y, -0.02f), V(w, h, 0.02f));
            for (int i = 0; i < 34; i++)
            {
                float a = d.Dice.Between(-0.47f, 0.47f) * w, b = d.Dice.Between(-0.47f, 0.47f) * h, s = d.Dice.Between(0.008f, 0.02f);
                m.Shine(Light(glow, 0.7f), 3f).Box(V(a, y + b, -0.008f), V(s, s, 0.004f), V(0f, 0f, 45f));
            }
            Swirl(d, V(0f, y, 0.004f), 0.74f, glow, false);
            d.Shines(V(0f, y, 0.6f), glow, 0.73f, 6f);
        }

        // ------------------------------------------------------------------ plates, keys, levers

        /// <summary>A plate one steps on, each with its own sign. The "Lit" part is only there while it glows.</summary>
        private static void PressurePlate(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.Stone, 0.06f), glow = d.LightOr(d.Colors.Magic);
            m.Paint(Dark(stone, 0.7f)).Block(V(0f, 0.03f, 0f), V(1.12f, 0.06f, 1.12f), 0.016f);
            m.Paint(stone).Block(V(0f, 0.058f, 0f), V(0.94f, 0.052f, 0.94f), 0.018f);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Colors.Brass, Metal).Turn(V((i % 2 - 0.5f) * 1.03f, 0.058f, (i / 2 - 0.5f) * 1.03f), 7, 0.032f, 0f, 0.022f, 0.016f);
            void Sign(float y)
            {
                FloorRing(d.Into, 0.38f, 0.03f, y, 20);
                d.Into.Push(V(0f, y, 0f), V(-90f, 0f, 0f));
                Emblem(d, default, 0.5f, 1 + d.Variant % 6);
                d.Into.Pop();
            }
            m.Paint(Dark(stone, 0.45f));
            Sign(0.085f);
            d.Draw(d.Part("Lit", V(0f, 0.006f, 0f)), () =>
            {
                d.Into.Shine(glow, 2.8f);
                Sign(0.085f);
            });
            d.Shines(V(0f, 0.6f, 0f), glow, 1.36f, 4f);
        }

        private static void Key(PropDesign d)
        {
            PropMesh m = d.Into;
            Color gold = d.Colors.Gold, dark = Dark(gold, 0.72f);
            m.Paint(gold, Metal).Rod(V(0f, 0.34f, 0f), V(0f, 0.72f, 0f), 0.024f, null, 8);
            m.Paint(dark, Metal).Turn(V(0f, 0.64f, 0f), 9, 0.026f, 0f, 0.042f, 0.015f, 0.042f, 0.035f, 0.026f, 0.05f).Turn(V(0f, 0.7f, 0f), 9, 0.026f, 0f, 0.05f, 0.02f, 0.026f, 0.045f);
            m.Turn(V(0f, 0.31f, 0f), 8, 0f, 0f, 0.028f, 0.02f, 0.024f, 0.045f);
            for (int i = 0; i < 3; i++)   // the bit
                m.Paint(gold, Metal).Box(V(0.065f, 0.38f + i * 0.045f, 0f), V(i == 1 ? 0.08f : 0.11f, 0.03f, 0.026f));
            m.Box(V(0.032f, 0.425f, 0f), V(0.03f, 0.13f, 0.026f));
            m.Paint(gold, Metal);
            switch (d.Variant)
            {
                case 0:   // three rings
                    Ring(m, V(-0.07f, 0.8f, 0f), 0.052f, 0.028f, V(90f, 0f, 0f), 12);
                    Ring(m, V(0.07f, 0.8f, 0f), 0.052f, 0.028f, V(90f, 0f, 0f), 12);
                    Ring(m, V(0f, 0.905f, 0f), 0.052f, 0.028f, V(90f, 0f, 0f), 12);
                    Gem(m, V(0f, 0.835f, 0f), 0.036f, d.Colors.Magic);
                    break;
                case 1:   // a ring around a stone
                    Ring(m, V(0f, 0.845f, 0f), 0.105f, 0.034f, V(90f, 0f, 0f), 14);
                    Gem(m, V(0f, 0.845f, 0f), 0.07f, d.Colors.Blood);
                    for (int i = 0; i < 4; i++)
                        m.Push(V(0f, 0.845f, 0f), V(0f, 0f, 45f + i * 90f)).Paint(dark, Metal).Box(V(0f, 0.082f, 0f), V(0.016f, 0.035f, 0.016f)).Pop();
                    break;
                default:   // a skull
                    m.Paint(dark, Metal).Turn(V(0f, 0.735f, 0f), 8, 0.03f, 0f, 0.06f, 0.02f, 0.03f, 0.04f);
                    Skull(d, V(0f, 0.745f, 0f), default, 1.05f, gold);
                    break;
            }
            d.Shines(V(0f, 0.7f, 0f), gold, 0.9f, 4f);
        }

        /// <summary>A lever in its plate; the middle of the plate is at hand height. Versions 2 and 3 shut a pipe.</summary>
        private static void Lever(PropDesign d)
        {
            PropMesh m = d.Into;
            bool valve = d.Variant >= 2;
            Color stone = d.Vary(d.Colors.DarkStone, 0.06f), iron = d.Vary(d.Colors.Iron, 0.08f), grip = d.Variant % 2 == 0 ? d.Colors.Cloth : d.Colors.Brass;
            m.Paint(stone).Block(V(0f, 0f, 0.025f), V(0.38f, 0.56f, 0.07f), 0.016f);
            m.Paint(iron, Metal).Block(V(0f, 0f, 0.062f), V(0.24f, 0.44f, 0.035f), 0.01f);
            m.Paint(d.Colors.Soot).Box(V(0f, 0f, 0.0805f), V(0.06f, 0.3f, 0.006f));
            for (int i = 0; i < 4; i++)
                m.Paint(d.Colors.Brass, Metal).Ball(V((i % 2 - 0.5f) * 0.18f, (i / 2 - 0.5f) * 0.38f, 0.08f), V(0.02f, 0.02f, 0.012f), 6, 3);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(iron, Metal).Box(V(s * 0.052f, 0f, 0.09f), V(0.03f, 0.1f, 0.05f));
            if (valve)
            {   // the pipe it shuts
                Color copper = d.Vary(d.Colors.Copper);
                m.Paint(copper, Metal).Rod(V(0.165f, -0.3f, 0.07f), V(0.165f, 0.34f, 0.07f), 0.034f, null, 8);
                for (int i = -1; i <= 1; i += 2)
                    m.Paint(Dark(copper, 0.8f), Metal).Turn(V(0.165f, i * 0.17f - 0.02f, 0.07f), 8, 0.046f, 0f, 0.046f, 0.04f);
                m.Paint(copper, Metal).Rod(V(0.165f, 0f, 0.07f), V(0.05f, 0f, 0.07f), 0.026f, null, 7);
            }
            // It stands out of the wall and points down; pulled, it points up (DungeonLever turns it).
            PropPart handle = d.Part("Handle", V(0f, 0f, 0.07f), V(40f, 0f, 0f));
            d.Draw(handle, () =>
            {
                PropMesh h = d.Into;
                h.Paint(iron, Metal).Rod(V(-0.034f, 0f, 0f), V(0.034f, 0f, 0f), 0.04f, null, 8).Rod(Vector3.zero, V(0f, 0f, 0.31f), 0.021f, 0.017f, 6);
                h.Paint(grip, d.Variant % 2 == 0 ? Glossy : Metal);
                if (valve)
                    h.Rod(V(-0.09f, 0f, 0.32f), V(0.09f, 0f, 0.32f), 0.026f, null, 7);
                else
                    h.Rod(V(0f, 0f, 0.27f), V(0f, 0f, 0.35f), 0.026f, 0.034f, 7).Ball(V(0f, 0f, 0.375f), Vector3.one * 0.044f, 8, 5);
            });
            d.Block(V(0f, 0f, 0.1f), V(0.38f, 0.56f, 0.2f));
        }

        /// <summary>The post and foot of a lever that has no wall to hang on, <paramref name="height"/> metres above the floor.</summary>
        public static PropDesign LeverPost(PropPalette colors, float height)
        {
            var d = new PropDesign(colors, 0x506F7374u, 0);
            float foot = -height;
            d.Into.Paint(d.Colors.DarkStone).Block(V(0f, foot + 0.04f, -0.1f), V(0.5f, 0.08f, 0.46f), 0.015f);
            d.Into.Paint(d.Colors.Iron, Metal).Post(V(0f, foot + 0.08f, -0.1f), V(0.17f, height + 0.2f, 0.12f), default, new Vector2(0.8f, 0.9f));
            for (int i = 0; i < 3; i++)
                d.Into.Paint(Dark(d.Colors.Iron, 0.8f), Metal).Box(V(0f, foot + 0.12f + i * (height - 0.3f) * 0.5f, -0.1f), V(0.2f, 0.05f, 0.15f));
            d.Block(V(0f, (0.3f + foot) * 0.5f, -0.1f), V(0.2f, height + 0.3f, 0.16f));
            return d;
        }

        /// <summary>A slab that carries people over the void: its deck is at 0, as wide as its size.</summary>
        private static void MovingPlatform(PropDesign d)
        {
            PropMesh m = d.Into;
            float s = Mathf.Max(1f, d.Size) * 0.96f, half = s * 0.5f;
            Color stone = d.Colors.DarkStone, glow = d.LightOr(d.Colors.Portal);
            m.Paint(stone).Box(V(0f, -0.21f, 0f), V(s * 0.98f, 0.3f, s * 0.98f));
            for (int i = -1; i <= 1; i += 2)
            {
                m.Paint(d.Vary(stone, 0.08f)).Block(V(0f, -0.06f, i * (half - 0.08f)), V(s, 0.12f, 0.16f), 0.015f);
                m.Paint(d.Vary(stone, 0.08f)).Block(V(i * (half - 0.08f), -0.06f, 0f), V(0.16f, 0.119f, s - 0.32f), 0.015f);
            }
            int n = 3;
            float each = (s - 0.34f) / n;
            for (int i = 0; i < n * n; i++)
                m.Paint(d.Vary(d.Colors.Stone, 0.1f)).Block(V((i % n - 1) * each, -0.055f, (i / n - 1) * each), V(each - 0.012f, 0.1f, each - 0.012f), 0.012f);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Colors.Brass, Metal).Block(V((i % 2 - 0.5f) * (s - 0.16f), -0.045f, (i / 2 - 0.5f) * (s - 0.16f)), V(0.18f, 0.11f, 0.18f), 0.02f);
            for (int i = 0; i < 4; i++)
            {   // a line of light around it
                m.Push(default, V(0f, i * 90f, 0f));
                m.Shine(glow, 2f).Box(V(0f, -0.22f, half - 0.012f), V(s * 0.7f, 0.035f, 0.012f));
                m.Pop();
            }
            // The rock it was broken out of, and what carries it.
            m.Paint(d.Vary(d.Colors.DarkRock, 0.08f)).Rock(V(0f, -0.48f, 0f), V(s * 0.88f, 0.5f, s * 0.84f), d.Variant + 3).Rock(V(0.08f, -0.72f, -0.05f), V(s * 0.5f, 0.5f, s * 0.46f), d.Variant + 11);
            Spike(d, V(0f, -0.78f, 0f), V(180f, 20f, 0f), 0.4f, 0.085f, glow, 2.2f);
            for (int i = 0; i < 4; i++)
                Spike(d, Round(i * 90f + 30f, s * 0.24f, -0.62f), V(180f - 18f, i * 90f + 210f, 0f), d.Dice.Between(0.2f, 0.3f), 0.055f, glow, 2f);
            d.Block(V(0f, -0.18f, 0f), V(s, 0.36f, s));
        }

        private static void Railing(PropDesign d)
        {
            PropMesh m = d.Into;
            switch (d.Variant)
            {
                case 0:   // wood
                    for (int i = -1; i <= 1; i++)
                        m.Paint(d.Vary(d.Colors.DarkWood)).Post(V(i * 0.95f, 0f, 0f), V(0.09f, 1.03f, 0.09f), default, new Vector2(0.9f, 0.9f)).Paint(d.Vary(d.Colors.Wood)).Post(V(i * 0.95f, 1.03f, 0f), V(0.12f, 0.05f, 0.12f), default, new Vector2(0.4f, 0.4f));
                    m.Paint(d.Vary(d.Colors.Wood)).Box(V(0f, 0.97f, 0f), V(2f, 0.07f, 0.1f)).Paint(d.Vary(d.Colors.Wood)).Box(V(0f, 0.5f, 0f), V(2f, 0.07f, 0.05f));
                    for (int i = 0; i < 2; i++)
                        m.Paint(d.Vary(d.Colors.Wood)).Rod(V(-0.92f + i * 0.95f, 0.16f, 0f), V(-0.03f + i * 0.95f, 0.92f, 0f), 0.026f, null, 5);
                    break;
                case 1:   // a stone balustrade
                    m.Paint(d.Vary(d.Colors.Stone, 0.06f)).Box(V(0f, 0.07f, 0f), V(2.04f, 0.14f, 0.2f)).Paint(d.Vary(d.Colors.PaleStone, 0.06f)).Block(V(0f, 0.97f, 0f), V(2.04f, 0.12f, 0.2f), 0.025f);
                    for (int i = 0; i < 7; i++)
                        m.Paint(d.Vary(d.Colors.PaleStone, 0.08f)).Turn(V(-0.9f + i * 0.3f, 0.14f, 0f), 7, 0.075f, 0f, 0.075f, 0.05f, 0.04f, 0.1f, 0.08f, 0.28f, 0.045f, 0.55f, 0.04f, 0.68f, 0.07f, 0.72f, 0.07f, 0.77f);
                    break;
                case 2:   // iron
                    m.Paint(d.Colors.Iron, Metal).Box(V(0f, 1.0f, 0f), V(2.02f, 0.045f, 0.06f)).Box(V(0f, 0.12f, 0f), V(2f, 0.03f, 0.035f));
                    for (int i = 0; i < 9; i++)
                        m.Paint(d.Vary(d.Colors.Iron, 0.08f), Metal).Rod(V(-0.96f + i * 0.24f, i % 4 == 0 ? 0f : 0.12f, 0f), V(-0.96f + i * 0.24f, i % 4 == 0 ? 1.06f : 1.0f, 0f), i % 4 == 0 ? 0.03f : 0.014f, null, 6);
                    for (int i = 0; i < 3; i++)
                        m.Paint(d.Colors.Brass, Metal).Ball(V(-0.96f + i * 0.96f, 1.07f, 0f), Vector3.one * 0.04f, 7, 4);
                    break;
                default:   // ropes from post to post
                    for (int i = -1; i <= 1; i++)
                        m.Paint(d.Vary(d.Colors.Bark)).Rod(V(i * 0.95f, 0f, 0f), V(i * 0.95f + 0.02f, 1.08f, 0f), 0.055f, 0.045f, 7);
                    for (int k = 0; k < 2; k++)
                        for (int i = -1; i <= 0; i++)
                        {
                            var way = new Vector3[6];
                            for (int j = 0; j < 6; j++)
                                way[j] = V(i * 0.95f + j * 0.19f, 0.98f - k * 0.42f - Mathf.Sin(j / 5f * Mathf.PI) * 0.07f, 0f);
                            m.Paint(d.Vary(d.Colors.Rope)).Path(way, 0.018f, null, 5);
                        }
                    break;
            }
            d.Block(V(0f, 0.55f, 0f), V(2f, 1.1f, 0.14f));
        }

        // ------------------------------------------------------------------ those who wait, and those who watch

        /// <summary>Stands where a mob would, as long as the encounter table has no prefab for it.</summary>
        private static void LostSoul(PropDesign d)
        {
            Color cloth = d.Vary(new Color(0.5f, 0.1f, 0.11f), 0.08f), eyes = new Color(1f, 0.82f, 0.25f);
            bool robe = d.Variant % 2 == 0;
            Figure(d, Vector3.zero, 0f, 1.04f, cloth, d.Variant == 2 ? Pose.Reaching : Pose.ArmsDown, robe ? Head.Hood : Head.Helmet, robe, Matte, d.Colors.OldBone);
            for (int s = -1; s <= 1; s += 2)
                d.Into.Shine(eyes, 3.4f).Box(V(s * 0.034f, robe ? 1.736f : 1.74f, robe ? 0.146f : 0.138f), V(0.03f, 0.016f, 0.02f), V(0f, 0f, s * 12f));
            Vector3 hand = V(0.28f, 0.905f, 0.065f);
            switch (d.Variant)
            {
                case 0: Sword(d, hand + V(0f, 0.01f, 0.07f), V(128f, 0f, 0f), 0.78f, Mix(d.Colors.Steel, d.Colors.Rust, 0.3f), d.Colors.Iron); break;
                case 1:
                    Axe(d, hand + V(0f, -0.24f, -0.1f), V(48f, 0f, 0f), 0.85f, true);
                    Shield(d, V(-0.36f, 1.06f, 0.12f), V(0f, -38f, 0f), 0.62f, 1, Dark(cloth, 0.6f), 3);
                    break;
                case 3: PoleArm(d, V(0.3f, 0f, 0.09f), default, 2.02f, 1); break;
            }
            d.Block(0.8f, 2f, 0.8f);
        }

        /// <summary>Stands where a boss would, as long as the encounter table has no prefab for it.</summary>
        private static void DungeonLord(PropDesign d)
        {
            const float k = 1.72f;
            Color armour = d.Vary(new Color(0.34f, 0.06f, 0.08f), 0.06f), eyes = new Color(1f, 0.72f, 0.16f);
            bool bull = d.Variant == 0;
            Figure(d, Vector3.zero, 0f, k, armour, bull ? Pose.ArmsDown : Pose.SwordDown, bull ? Head.Bull : Head.Helmet, false, Matte, bull ? Mix(d.Colors.Bark, armour, 0.35f) : null);
            PropMesh m = d.Into;
            for (int s = -1; s <= 1; s += 2)
            {
                if (bull)
                    m.Shine(eyes, 3.6f).Box(V(s * 0.06f, 1.67f, 0.156f) * k, V(0.032f, 0.02f, 0.02f) * k, V(0f, 0f, s * 20f));
                else
                    m.Shine(eyes, 3.6f).Box(V(s * 0.034f, 1.665f, 0.132f) * k, V(0.03f, 0.016f, 0.02f) * k, V(0f, 0f, s * 12f));
                for (int i = 0; i < 3; i++)   // spikes on its shoulders
                    m.Paint(d.Colors.Steel, Metal).Rod(V(s * (0.2f + i * 0.045f), 1.46f - i * 0.02f, 0f) * k, V(s * (0.24f + i * 0.085f), 1.63f - i * 0.055f, -0.02f) * k, 0.045f, 0.002f, 6);
                m.Paint(d.Colors.Brass, Metal).Turn(V(s * 0.1f, 0.44f, 0f) * k, 8, 0.165f, 0f, 0.18f, 0.03f, 0.165f, 0.06f);
            }
            // Its cloak.
            m.Paint(Dark(armour, 0.62f)).Cloth(6, 7, (u, v) => V((u - 0.5f) * Mathf.Lerp(0.42f, 0.72f, v) * k, Mathf.Lerp(1.45f, 0.12f, v) * k, (-0.13f - 0.13f * v - Mathf.Sin(u * 12f) * 0.022f * v) * k));
            if (bull)
            {
                m.Push(V(0.27f, 0.87f, 0.08f) * k, V(16f, 0f, -6f), 2f);
                Axe(d, V(0f, -0.42f, 0f), V(0f, 64f, 0f), 1.12f, true);
                m.Pop();
            }
            d.Block(1.36f, 3.3f, 1.2f);
        }

        /// <summary>People on two steps behind a wall with banners, looking down at a fight (DungeonSpectators makes them cheer).</summary>
        private static void Spectators(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Colors.Stone;
            m.Paint(Dark(stone, 0.8f)).Box(V(0f, 0.225f, -0.15f), V(3.04f, 0.45f, 0.72f)).Paint(Dark(stone, 0.88f)).Box(V(0f, 0.475f, -0.82f), V(3.04f, 0.95f, 0.64f));
            m.Paint(d.Vary(d.Colors.Wood)).Box(V(0f, 0.965f, -0.55f), V(3.0f, 0.03f, 0.1f));
            // The wall before them, its coping, cloths and shields.
            for (int i = 0; i < 6; i++)
                m.Paint(d.Vary(stone, 0.1f)).Block(V(-1.265f + (i % 6) * 0.506f, 0.26f, 0.19f), V(0.5f, 0.52f, 0.17f), 0.015f);
            for (int i = 0; i < 7; i++)
                m.Paint(d.Vary(stone, 0.1f)).Block(V(Mathf.Clamp(-1.52f + i * 0.506f, -1.39f, 1.39f), 0.71f, 0.19f), V(i == 0 || i == 6 ? 0.25f : 0.5f, 0.38f, 0.17f), 0.015f);
            m.Paint(d.Colors.DarkWood).Block(V(0f, 0.93f, 0.19f), V(3.1f, 0.07f, 0.22f), 0.015f);
            for (int i = -1; i <= 1; i++)
            {
                Color cloth = d.Vary((i + d.Variant + 3) % 2 == 0 ? d.Colors.Cloth : d.Colors.OtherCloth, 0.08f);
                Drape(d, V(i * 1.0f, 0.89f, 0.288f), 0.52f, 0.62f, cloth, d.Colors.Trim, (i + d.Variant + 1) % 3, 1 + (i + 1 + d.Variant) % 6, 0.008f);
            }
            var skins = new[] { new Color(0.86f, 0.66f, 0.52f), new Color(0.74f, 0.53f, 0.39f), new Color(0.56f, 0.38f, 0.26f), new Color(0.38f, 0.25f, 0.18f) };
            var hairs = new[] { new Color(0.24f, 0.16f, 0.1f), new Color(0.1f, 0.09f, 0.09f), new Color(0.55f, 0.32f, 0.14f), new Color(0.62f, 0.6f, 0.56f), new Color(0.72f, 0.56f, 0.3f) };
            var clothes = new[] { d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.Leaf, d.Colors.Leather, d.Colors.Linen, d.Colors.DarkCloth, d.Colors.Trim, d.Colors.Glaze };
            var poses = new[] { Pose.Cheering, Pose.Folded, Pose.Blessing, Pose.ArmsDown, Pose.Cheering, Pose.Reaching };
            for (int i = 0; i < 8; i++)
            {
                bool back = i >= 4;
                PropPart one = d.Part("Spectator", V(-1.1f + (i % 4) * 0.72f + (back ? 0.05f : -0.03f) + d.Dice.Between(-0.05f, 0.05f), back ? 0.95f : 0.45f, back ? -0.84f : -0.16f), V(0f, d.Dice.Between(-14f, 14f), 0f));
                int who = i * 5 + d.Variant * 3;
                d.Draw(one, () => Figure(d, Vector3.zero, 0f, d.Dice.Between(0.84f, 0.94f), d.Vary(clothes[(i * 3 + d.Variant) % clothes.Length], 0.1f), poses[(i + d.Variant) % poses.Length],
                    who % 7 == 3 ? Head.Hood : Head.Bare, i % 3 != 1, Matte, skins[(i + d.Variant * 3) % skins.Length], hairs[who % hairs.Length]));
            }
            d.Block(V(0f, 0.5f, -0.42f), V(3.04f, 1f, 1.4f));
        }

        // ------------------------------------------------------------------ what closes a doorway

        /// <summary>
        /// What closes a doorway: a portcullis (Gate), a vault door (Locked Door), a wall that moves (Debris) or a wooden door that
        /// is barred on one side (None), <paramref name="width"/> across and <paramref name="height"/> tall. Doors are a "Leaf"
        /// with its hinge on their left. <paramref name="behind"/>: the bar is on the back of the door.
        /// </summary>
        public static PropDesign Barrier(PropPalette colors, DungeonPrimitive kind, float width, float height, int variant, bool behind = false)
        {
            var d = new PropDesign(colors, BookDice.Mix(0x42617272u, (uint)kind), variant);
            switch (kind)
            {
                case DungeonPrimitive.Gate: Portcullis(d, width, height); break;
                case DungeonPrimitive.LockedDoor: VaultDoor(d, width, height); break;
                case DungeonPrimitive.Debris: ShiftingWall(d, width, height); break;
                default: BarredDoor(d, width, height, behind); break;
            }
            d.Block(V(0f, height * 0.5f, 0f), V(width, height, kind == DungeonPrimitive.Debris ? 0.5f : 0.4f));
            return d;
        }

        private static void Portcullis(PropDesign d, float width, float height)
        {
            PropMesh m = d.Into;
            Color iron = d.Colors.Iron;
            int bars = Mathf.Max(3, Mathf.RoundToInt(width / 0.24f));
            for (int i = 0; i < bars; i++)
            {
                float x = -width * 0.5f + (i + 0.5f) * width / bars;
                m.Paint(d.Vary(iron, 0.08f), Metal).Rod(V(x, 0.16f, 0f), V(x, height - 0.04f, 0f), 0.032f, null, 6).Turn(V(x, 0f, 0f), 6, 0f, 0f, 0.05f, 0.13f, 0.032f, 0.18f);
            }
            int rows = Mathf.Max(3, Mathf.RoundToInt((height - 0.3f) / 0.55f));
            for (int k = 0; k < rows; k++)
            {
                float y = Mathf.Lerp(0.34f, height - 0.08f, k / (rows - 1f));
                m.Paint(d.Vary(Dark(iron, 0.85f), 0.06f), Metal).Box(V(0f, y, 0f), V(width, k == rows - 1 ? 0.14f : 0.075f, k == rows - 1 ? 0.14f : 0.06f));
                for (int i = 0; i < bars; i++)
                    for (int s = -1; s <= 1; s += 2)
                        m.Paint(Light(iron, 0.15f), Metal).Ball(V(-width * 0.5f + (i + 0.5f) * width / bars, y, s * (k == rows - 1 ? 0.07f : 0.034f)), V(0.026f, 0.026f, 0.014f), 5, 2);
            }
        }

        private static void VaultDoor(PropDesign d, float width, float height)
        {
            PropPart leaf = d.Part("Leaf", V(-width * 0.5f, 0f, 0f));
            d.Draw(leaf, () =>
            {
                PropMesh m = d.Into.Push(V(width * 0.5f, 0f, 0f));
                Color iron = d.Colors.Iron, wood = d.Colors.DarkWood;
                Boards(d, V(0f, height * 0.5f, 0f), V(width - 0.02f, height - 0.02f, 0.14f), Mathf.Max(4, Mathf.RoundToInt(width / 0.26f)), wood, Side.X, 0.008f);
                float[] bands = { 0.12f, 0.36f, 0.62f, 0.88f };
                foreach (float at in bands)
                {
                    m.Paint(d.Vary(iron, 0.06f), Metal).Box(V(0f, height * at, 0f), V(width - 0.01f, 0.13f, 0.19f));
                    for (int i = 0; i < 7; i++)
                        for (int s = -1; s <= 1; s += 2)
                            m.Paint(Light(iron, 0.18f), Metal).Ball(V((i - 3) * width / 7.4f, height * at, s * 0.095f), V(0.03f, 0.03f, 0.018f), 6, 3);
                }
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(iron, Metal).Box(V(s * (width * 0.5f - 0.05f), height * 0.5f, 0f), V(0.09f, height - 0.02f, 0.18f));
                    // The lock, on both faces: a golden plate with its keyhole, and a ring to pull at.
                    m.Push(V(width * 0.5f - 0.3f, height * 0.36f, s * 0.1f), V(0f, s < 0 ? 180f : 0f, 0f));
                    m.Paint(d.Colors.Gold, Metal);
                    PlateAt(m, new[] { new Vector2(-0.13f, -0.16f), new Vector2(0f, -0.23f), new Vector2(0.13f, -0.16f), new Vector2(0.15f, 0.12f), new Vector2(0f, 0.22f), new Vector2(-0.15f, 0.12f) }, default, 0.05f);
                    m.Paint(Light(d.Colors.Gold, 0.25f), Metal);
                    PlateAt(m, Regular(10, 0.085f), V(0f, 0.02f, 0.03f), 0.02f);
                    m.Paint(d.Colors.Soot);
                    PlateAt(m, Regular(8, 0.032f), V(0f, 0.035f, 0.044f), 0.01f);
                    m.Post(V(0f, -0.05f, 0.044f), V(0.05f, 0.075f, 0.01f), default, new Vector2(0.45f, 1f));
                    m.Pop();
                    m.Push(V(width * 0.5f - 0.3f, height * 0.36f + 0.4f, s * 0.115f));
                    m.Paint(Dark(d.Colors.Gold, 0.8f), Metal).Ball(V(0f, 0.09f, 0f), Vector3.one * 0.04f, 7, 4);
                    Ring(m, default, 0.085f, 0.026f, V(90f, 0f, 0f), 12);
                    m.Pop();
                }
                m.Pop();
            });
        }

        private static void ShiftingWall(PropDesign d, float width, float height)
        {
            PropMesh m = d.Into;
            m.Paint(Dark(d.Colors.Stone, 0.5f)).Box(V(0f, height * 0.5f, 0f), V(width - 0.03f, height - 0.02f, 0.42f));
            int rows = Mathf.Max(3, Mathf.RoundToInt(height / 0.5f));
            float tall = height / rows;
            for (int r = 0; r < rows; r++)
            {
                // Two stones and a half in a row, every other row shifted.
                float[] cuts = r % 2 == 0 ? new[] { 0f, 0.38f, 1f } : new[] { 0f, 0.64f, 1f };
                for (int i = 0; i + 1 < cuts.Length; i++)
                {
                    float x0 = (cuts[i] - 0.5f) * width, x1 = (cuts[i + 1] - 0.5f) * width;
                    m.Paint(d.Vary(d.Colors.Stone, 0.1f)).Block(V((x0 + x1) * 0.5f, (r + 0.5f) * tall, 0f), V(x1 - x0 - 0.016f, tall - 0.016f, 0.5f), 0.024f);
                }
            }
            // The marks it has left on itself, sliding up and down.
            for (int s = -1; s <= 1; s += 2)
                for (int i = -1; i <= 1; i += 2)
                    m.Paint(Dark(d.Colors.Stone, 0.62f)).Box(V(i * width * 0.36f, height * 0.5f, s * 0.2515f), V(0.03f, height * 0.94f, 0.004f));
        }

        private static void BarredDoor(PropDesign d, float width, float height, bool behind)
        {
            PropPart leaf = d.Part("Leaf", V(-width * 0.5f, 0f, 0f));
            float front = behind ? -1f : 1f;   // the side it opens from
            d.Draw(leaf, () =>
            {
                PropMesh m = d.Into.Push(V(width * 0.5f, 0f, 0f));
                Boards(d, V(0f, height * 0.5f, 0f), V(width - 0.02f, height - 0.02f, 0.09f), Mathf.Max(4, Mathf.RoundToInt(width / 0.24f)), d.Colors.Wood, Side.X, 0.009f, 0.16f);
                foreach (float at in new[] { 0.14f, 0.82f })
                    m.Paint(d.Vary(d.Colors.DarkWood)).Box(V(0f, height * at, front * 0.075f), V(width - 0.1f, 0.18f, 0.06f));
                m.Paint(d.Vary(d.Colors.DarkWood)).Box(V(0f, height * 0.48f, front * 0.07f), V(Mathf.Sqrt(width * width + height * height * 0.44f) - 0.44f, 0.15f, 0.05f), V(0f, 0f, front * Mathf.Atan2(height * 0.6f, width - 0.2f) * Mathf.Rad2Deg));
                // The bar that keeps it shut from the other side, in its iron hooks.
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(d.Colors.Iron, Metal).Box(V(s * width * 0.3f, height * 0.42f - 0.05f, front * 0.15f), V(0.06f, 0.14f, 0.12f)).Box(V(s * width * 0.3f, height * 0.42f + 0.02f, front * 0.225f), V(0.06f, 0.2f, 0.03f));
                m.Paint(d.Vary(d.Colors.PaleWood)).Box(V(0f, height * 0.42f + 0.05f, front * 0.16f), V(width - 0.06f, 0.15f, 0.085f));
                // Hinges and nails on the side it does not open from.
                foreach (float at in new[] { 0.14f, 0.82f })
                {
                    m.Paint(d.Colors.Iron, Metal).Box(V(-width * 0.14f, height * at, -front * 0.052f), V(width * 0.68f, 0.09f, 0.022f));
                    for (int i = 0; i < 4; i++)
                        m.Paint(Light(d.Colors.Iron, 0.15f), Metal).Ball(V(-width * 0.42f + i * width * 0.18f, height * at, -front * 0.064f), V(0.022f, 0.022f, 0.012f), 5, 2);
                }
                m.Pop();
            });
        }

        // ------------------------------------------------------------------ a root to climb

        /// <summary>A giant root up the middle of a shaft, wound with vines; people climb around it, so nothing of it is in the way.</summary>
        public static PropDesign ClimbingRoot(PropPalette colors, float height, float width, int variant = 0)
        {
            var d = new PropDesign(colors, 0x526F6F74u, variant);
            float r = Mathf.Clamp(width * 0.18f, 0.25f, 0.6f);
            PropMesh m = d.Into;
            int steps = Mathf.Max(3, Mathf.CeilToInt(height / 1.1f));
            Vector3 Middle(float y) => V(Mathf.Sin(y * 0.62f) * 0.14f, y, Mathf.Cos(y * 0.5f) * 0.12f);
            // The trunk, and three roots that wind around it.
            for (int i = 0; i < steps; i++)
            {
                float y0 = i * height / steps, y1 = (i + 1) * height / steps;
                m.Paint(d.Vary(d.Colors.Bark, 0.08f)).Rod(Middle(y0), Middle(y1), r * Mathf.Lerp(1.15f, 0.9f, y0 / height), r * Mathf.Lerp(1.15f, 0.9f, y1 / height), 9);
            }
            int turns = Mathf.Max(4, Mathf.CeilToInt(height / 0.55f));
            for (int k = 0; k < 3; k++)
            {
                Vector3 On(int i)
                {
                    float y = i * height / turns;
                    return Middle(y) + Round(k * 120f + y * 62f, r * 1.12f);
                }
                for (int i = 0; i < turns; i++)
                    m.Paint(d.Vary(Dark(d.Colors.Bark, 0.86f), 0.1f)).Rod(On(i), On(i + 1), r * 0.24f, null, 6);
            }
            // Vines to hold on to, moss where it is damp.
            for (int k = 0; k < 5; k++)
            {
                var way = new Vector3[turns + 1];
                for (int i = 0; i <= turns; i++)
                {
                    float y = i * height / turns;
                    way[i] = Middle(y) + Round(k * 72f + 36f - y * 24f + Mathf.Sin(y * 1.9f + k) * 14f, r * 1.32f);
                }
                Vine(d, way, Round(k * 72f + 36f, 1f), k % 2 == 0 ? d.Colors.Leaf : d.Colors.DarkLeaf, 0.13f, 0.34f, 0.022f);
            }
            for (int i = 0; i < Mathf.CeilToInt(height * 0.8f); i++)
            {
                float y = d.Dice.Between(0.1f, height * 0.96f);
                m.Paint(d.Vary(d.Colors.Moss, 0.14f)).Ball(Middle(y) + Round(d.Dice.Between(0f, 360f), r * 0.98f), V(r * 0.36f, r * 0.24f, r * 0.36f), 7, 4);
            }
            return d;
        }
    }
}
