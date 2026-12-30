using UnityEngine;

namespace ProceduralDungeon
{
    // Fortresses, armories, barracks and prisons.
    public static partial class PropModels
    {
        private static void Arms()
        {
            string g = "Fortress";
            Add(DungeonPrimitive.WeaponRack, "Weapon Rack", g, 4, Stands(1.5f, 0.62f, 1.9f), WeaponRack);
            Add(DungeonPrimitive.ArmorStand, "Armour Stand", g, 5, Stands(0.94f, 0.6f, 2.02f), ArmorStand);
            Add(DungeonPrimitive.SpearRack, "Spear Rack", g, 3, Stands(1.7f, 0.56f, 2.16f), SpearRack);
            Add(DungeonPrimitive.WeaponBarrel, "Barrel of Weapons", g, 3, Stands(0.74f, 0.74f, 1.62f), WeaponBarrel);
            Add(DungeonPrimitive.WallShield, "Shield on the Wall", g, 6, OnWall(1.36f, 1.05f, 2.35f, 0.06f, 0.24f), WallShield);
            Add(DungeonPrimitive.WallWeapons, "Weapons on the Wall", g, 5, OnWall(1.56f, 1.0f, 2.4f, 0.06f, 0.26f), WallWeapons);
            Add(DungeonPrimitive.Standard, "Standard", g, 4, Stands(0.96f, 0.6f, 2.9f), Standard, matching: true);
            Add(DungeonPrimitive.Ballista, "Ballista", g, 2, new PropBox(-1.02f, 1.02f, 0f, 1.5f, -1.2f, 1.45f, PropBody.Solid), Ballista);
            Add(DungeonPrimitive.StoneShot, "Stone Shot", g, 3, Stands(1.08f, 1.08f, 0.82f), StoneShot);
            Add(DungeonPrimitive.Barricade, "Barricade", g, 4, Stands(2.04f, 1.12f, 1.34f), Barricade);
            Add(DungeonPrimitive.TrainingDummy, "Training Dummy", g, 3, new PropBox(-0.6f, 0.7f, 0f, 1.98f, -0.32f, 0.5f, PropBody.Solid), TrainingDummy);
            Add(DungeonPrimitive.ArcheryTarget, "Archery Target", g, 3, new PropBox(-0.62f, 0.62f, 0f, 1.62f, -0.62f, 0.72f, PropBody.Solid), ArcheryTarget);
            Add(DungeonPrimitive.WarDrum, "War Drum", g, 3, Stands(0.96f, 0.96f, 1.16f), WarDrum);
            Add(DungeonPrimitive.Anvil, "Anvil", g, 3, new PropBox(-0.48f, 0.6f, 0f, 0.98f, -0.33f, 0.36f, PropBody.Solid), Anvil);
            Add(DungeonPrimitive.Grindstone, "Grindstone", g, 2, Stands(1.1f, 1.02f, 1.24f), Grindstone);

            g = "Prison";
            Add(DungeonPrimitive.Cage, "Cage", g, 4, Stands(1.2f, 1.2f, 2.06f), Cage);
            Add(DungeonPrimitive.HangingCage, "Hanging Cage", g, 3, Hangs(0.8f, 0.8f, 2.2f, 5f), HangingCage, true);
            Add(DungeonPrimitive.Stocks, "Pillory", g, 2, Stands(1.66f, 0.8f, 1.9f), Stocks);
            Add(DungeonPrimitive.WallShackles, "Shackles", g, 3, OnWall(1.1f, 0.5f, 2.0f, 0.05f, 0.2f), WallShackles);
            Add(DungeonPrimitive.IronMaiden, "Iron Maiden", g, 2, new PropBox(-0.7f, 0.5f, 0f, 2.16f, -0.44f, 0.86f, PropBody.Solid), IronMaiden);
            Add(DungeonPrimitive.TortureRack, "Rack", g, 2, Stands(1.16f, 2.3f, 1.06f), TortureRack);
            Add(DungeonPrimitive.StrawBed, "Straw Bed", g, 3, Lies(1.1f, 2.0f, 0.36f), StrawBed);
            Add(DungeonPrimitive.BallAndChain, "Ball and Chain", g, 2, Lies(0.8f, 0.56f, 0.32f), BallAndChain);
            Add(DungeonPrimitive.KeyBoard, "Keys", g, 2, OnWall(0.8f, 1.2f, 1.86f, 0.05f, 0.1f), KeyBoard);
            Add(DungeonPrimitive.Posters, "Notices", g, 5, OnWall(1.3f, 1.0f, 2.05f, 0.04f, 0.05f), Posters);
            Add(DungeonPrimitive.ChoppingBlock, "Chopping Block", g, 3, new PropBox(-0.5f, 0.62f, 0f, 1.16f, -0.5f, 0.5f, PropBody.Solid), ChoppingBlock);
        }

        private static void WeaponRack(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Colors.DarkWood;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(dark).Post(V(s * 0.68f, 0f, -0.12f), V(0.09f, 1.72f, 0.09f)).Box(V(s * 0.68f, 0.05f, 0.02f), V(0.12f, 0.1f, 0.56f));
                m.Turn(V(s * 0.68f, 1.72f, -0.12f), 6, 0.05f, 0f, 0.06f, 0.05f, 0f, 0.12f);
            }
            m.Paint(wood).Box(V(0f, 1.5f, -0.12f), V(1.44f, 0.12f, 0.07f)).Box(V(0f, 0.82f, -0.12f), V(1.44f, 0.12f, 0.07f)).Box(V(0f, 0.2f, 0.0f), V(1.4f, 0.09f, 0.28f));
            if (d.Variant != 2)
                Boards(d, V(0f, 1.16f, -0.17f), V(1.3f, 0.6f, 0.03f), 3, Dark(wood, 0.8f), Side.Y);
            for (int i = 0; i < 5; i++)
            {
                float x = -0.52f + i * 0.26f;
                m.Paint(d.Colors.Iron, Metal).Box(V(x - 0.045f, 1.52f, -0.055f), V(0.02f, 0.05f, 0.09f)).Box(V(x + 0.045f, 1.52f, -0.055f), V(0.02f, 0.05f, 0.09f));
                switch ((i + d.Variant * 2) % 5)
                {
                    case 0: Sword(d, V(x, 1.5f, -0.03f), V(180f, 0f, 0f), 0.98f); break;
                    case 1: Axe(d, V(x, 0.26f, 0.04f), V(-8f, 90f, 0f), 1.2f, d.Variant % 2 == 0); break;
                    case 2: Mace(d, V(x, 0.92f, 0.0f), V(-5f, 0f, 0f), 0.66f); break;
                    case 3: Sword(d, V(x, 1.5f, -0.03f), V(180f, 0f, 0f), 0.76f, Mix(d.Colors.Steel, d.Colors.Rust, 0.25f)); break;
                    default: PoleArm(d, V(x, 0.25f, 0.06f), V(-7f, 90f, 0f), 1.5f, d.Variant % 3); break;
                }
            }
            if (d.Variant == 1 || d.Variant == 3)
            {
                Shield(d, V(-0.4f, 0.55f, 0.1f), V(-16f, 0f, 0f), 0.6f, d.Variant == 1 ? 1 : 0);
                Shield(d, V(0.36f, 0.55f, 0.1f), V(-16f, 0f, 0f), 0.6f, d.Variant == 1 ? 0 : 1, d.Colors.OtherCloth);
            }
            d.Block(V(0f, 0.85f, -0.04f), V(1.46f, 1.7f, 0.44f));
        }

        private static void ArmorStand(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Colors.DarkWood).Box(V(0f, 0.04f, 0f), V(0.6f, 0.08f, 0.1f), V(0f, 45f, 0f)).Box(V(0f, 0.045f, 0f), V(0.6f, 0.08f, 0.1f), V(0f, -45f, 0f)).Post(V(0f, 0.06f, 0f), V(0.07f, 1.5f, 0.07f)).Box(V(0f, 1.36f, 0f), V(0.6f, 0.07f, 0.06f));
            Color plate = d.Vary(d.Variant == 1 ? d.Colors.Iron * 1.3f : d.Variant == 3 ? d.Colors.Gold : d.Colors.Steel, 0.05f), trim = d.Variant == 3 ? d.Colors.Silver : d.Colors.Brass, cloth = d.Pick(d.Colors.Cloth, d.Colors.OtherCloth);
            if (d.Variant == 2)
            {   // leather and a hood of mail
                m.Paint(d.Vary(d.Colors.Leather));
                Loft(m, V(0f, 0.86f, 0f), 8, 0.2f, 0.13f, 0f, 0f, 0.17f, 0.12f, 0.18f, 0f, 0.22f, 0.15f, 0.44f, 0f, 0.14f, 0.1f, 0.56f, 0f);
                m.Paint(Dark(d.Colors.Leather, 0.7f)).Hoop(V(0f, 1.02f, 0f), 0.185f, 0.05f, 0.02f, 8).Box(V(0f, 1.2f, 0.15f), V(0.05f, 0.38f, 0.02f), V(0f, 0f, 32f));
                m.Paint(d.Vary(d.Colors.Leather));
                for (int i = 0; i < 7; i++)
                    m.Push(V(0f, 0.88f, 0f), V(0f, i * 51f, 0f)).Box(V(0f, -0.12f, 0.17f), V(0.13f, 0.26f, 0.02f), V(-12f, 0f, 0f)).Pop();
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(Light(d.Colors.Leather, 0.08f)).Ball(V(s * 0.25f, 1.35f, 0f), V(0.11f, 0.08f, 0.12f), 7, 3);
                Helmet(d, V(0f, 1.58f, 0f), default, 1f, 1, d.Colors.Iron * 1.5f);
                Arrows(d, V(-0.3f, 0.75f, -0.14f), 5, 0.04f, 0.7f);
            }
            else if (d.Variant == 4)
            {   // robes
                m.Paint(cloth);
                Loft(m, V(0f, 0.2f, 0f), 9, 0.27f, 0.2f, 0f, 0f, 0.2f, 0.15f, 0.6f, 0f, 0.19f, 0.13f, 0.86f, 0f, 0.27f, 0.14f, 1.1f, 0f, 0.09f, 0.08f, 1.24f, 0f);
                m.Paint(d.Colors.Trim).Box(V(0f, 0.78f, 0.17f), V(0.06f, 1.1f, 0.02f), V(-3f, 0f, 0f)).Hoop(V(0f, 0.98f, 0f), 0.205f, 0.05f, 0.02f, 9);
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(Dark(cloth, 0.85f)).Rod(V(s * 0.25f, 1.36f, 0f), V(s * 0.35f, 0.86f, 0.05f), 0.07f, 0.11f, 7);
                m.Paint(Dark(cloth, 0.8f)).Turn(V(0f, 1.42f, 0f), 8, 0.13f, 0f, 0.14f, 0.12f, 0.09f, 0.26f, 0f, 0.34f);
                m.Paint(d.Colors.Soot).Ball(V(0f, 1.56f, 0.07f), V(0.08f, 0.1f, 0.07f), 7, 4);
                m.Shine(d.LightOr(d.Colors.Magic), 2.4f).Ball(V(0f, 1.2f, 0.16f), Vector3.one * 0.03f, 6, 3);
            }
            else
            {   // a full suit
                m.Paint(plate, Metal);
                Loft(m, V(0f, 0.9f, 0f), 8, 0.17f, 0.13f, 0f, 0f, 0.15f, 0.12f, 0.1f, 0f, 0.23f, 0.17f, 0.36f, 0.015f, 0.21f, 0.14f, 0.5f, 0f, 0.09f, 0.08f, 0.56f, 0f);
                m.Paint(trim, Metal).Box(V(0f, 1.2f, 0.172f), V(0.03f, 0.3f, 0.02f), V(-6f, 0f, 0f)).Hoop(V(0f, 0.96f, 0f), 0.165f, 0.035f, 0.02f, 8);
                for (int i = 0; i < 3; i++)
                    m.Paint(d.Vary(plate, 0.05f), Metal).Hoop(V(0f, 0.84f - i * 0.07f, 0f), 0.18f + i * 0.025f, 0.08f, 0.02f, 8);
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(plate, Metal).Ball(V(s * 0.27f, 1.38f, 0f), V(0.12f, 0.1f, 0.13f), 7, 4).Rod(V(s * 0.3f, 1.3f, 0f), V(s * 0.33f, 1.04f, 0.02f), 0.05f, 0.045f, 7).Rod(V(s * 0.33f, 1.02f, 0.02f), V(s * 0.32f, 0.78f, 0.09f), 0.055f, 0.045f, 7);
                    m.Paint(trim, Metal).Ball(V(s * 0.33f, 1.03f, 0.01f), Vector3.one * 0.056f, 6, 3);
                    m.Paint(Dark(plate, 0.75f), Metal).Block(V(s * 0.32f, 0.72f, 0.1f), V(0.08f, 0.11f, 0.08f), 0.02f);
                    m.Paint(plate, Metal).Rod(V(s * 0.1f, 0.66f, 0f), V(s * 0.11f, 0.4f, 0f), 0.075f, 0.055f, 7).Rod(V(s * 0.11f, 0.38f, 0f), V(s * 0.11f, 0.08f, 0f), 0.062f, 0.05f, 7).Block(V(s * 0.11f, 0.05f, 0.06f), V(0.1f, 0.09f, 0.24f), 0.03f);
                    m.Paint(trim, Metal).Ball(V(s * 0.11f, 0.39f, 0.02f), Vector3.one * 0.06f, 6, 3);
                }
                Helmet(d, V(0f, 1.6f, 0f), default, 1.05f, d.Variant == 1 ? 2 : 0, plate);
                if (d.Variant != 1)
                    m.Paint(cloth).Cloth(5, 3, (x, t) => V((x - 0.5f) * (0.42f + t * 0.16f), 1.42f - t * 1.1f, -0.16f - 0.06f * t + Mathf.Sin(x * 14f) * 0.02f));
            }
            d.Block(0.62f, 1.8f, 0.4f);
        }

        private static void SpearRack(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Colors.DarkWood).Post(V(s * 0.76f, 0f, -0.08f), V(0.08f, 1.2f, 0.08f)).Box(V(s * 0.76f, 0.04f, 0f), V(0.1f, 0.08f, 0.52f)).Rod(V(s * 0.76f, 0.1f, 0.2f), V(s * 0.76f, 0.7f, -0.05f), 0.028f, null, 4);
            m.Paint(wood).Box(V(0f, 1.12f, -0.06f), V(1.6f, 0.08f, 0.14f)).Box(V(0f, 0.14f, 0.04f), V(1.5f, 0.06f, 0.24f));
            for (int i = 0; i < 8; i++)
            {
                if (d.Variant == 2 && (i == 2 || i == 5))
                    continue;
                float x = -0.6f + i * 0.172f;
                m.Paint(d.Colors.Iron, Metal).Box(V(x, 1.12f, 0.02f), V(0.09f, 0.03f, 0.03f));
                PoleArm(d, V(x, 0.17f, 0.07f), V(-4.5f, 90f, d.Dice.Between(-1f, 1f)), 1.9f, d.Variant == 0 ? 0 : d.Variant == 1 ? 1 : i % 3);
            }
            d.Block(V(0f, 0.6f, 0f), V(1.6f, 1.2f, 0.44f));
        }

        private static void WeaponBarrel(PropDesign d)
        {
            Barrel(d, Vector3.zero, 0.3f, 0.78f, d.Vary(d.Colors.Wood), d.Colors.Iron, true);
            for (int i = 0; i < 6; i++)
            {
                float a = i * 60f + d.Dice.Between(-14f, 14f);
                Vector3 p = Round(a, 0.13f, 0.12f), lean = V(d.Dice.Between(6f, 13f), a, 0f);
                switch ((i + d.Variant) % 4)
                {
                    case 0: Sword(d, Round(a, 0.21f, 0.86f), V(180f - lean.x * 0.4f, a, 0f), 0.68f); break;
                    case 1: PoleArm(d, p, lean, 1.4f, 0); break;
                    case 2: Axe(d, p, V(lean.x, a, 0f), 1.0f, false); break;
                    default: Mace(d, Round(a, 0.15f, 0.36f), lean, 0.72f); break;
                }
            }
            if (d.Variant == 2)
                Arrows(d, V(0f, 0.3f, 0f), 7, 0.1f, 0.85f);
            d.Block(0.6f, 0.9f, 0.6f);
        }

        private static void WallShield(PropDesign d)
        {
            PropMesh m = d.Into;
            Vector3 c = V(0f, 1.7f, 0.08f);
            if (d.Variant % 3 != 2)
                for (int s = -1; s <= 1; s += 2)
                {   // crossed behind it
                    if (d.Variant % 2 == 0)
                        Sword(d, c + V(s * 0.38f, 0.38f, -0.06f), V(180f, 0f, s * 45f), 0.92f);
                    else
                        Axe(d, c + V(s * -0.42f, -0.48f, -0.06f), V(0f, 0f, s * -42f), 1.22f, false);
                }
            m.Paint(d.Colors.DarkWood);
            if (d.Variant % 3 == 2)
                PlateAt(m, Scaled(new[] { new Vector2(-1f, 0.8f), new Vector2(0f, 1f), new Vector2(1f, 0.8f), new Vector2(0.86f, -0.4f), new Vector2(0f, -1f), new Vector2(-0.86f, -0.4f) }, 0.48f, 0.56f), c + V(0f, 0f, -0.08f), 0.04f);
            Color[] fields = { d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.DarkCloth, d.Colors.Steel, d.Colors.Leaf, d.Colors.Linen };
            Shield(d, c, default, d.Variant % 3 == 2 ? 0.86f : 0.8f, new[] { 0, 1, 0, 2, 0, 1 }[d.Variant % 6], fields[d.Variant % 6], d.Variant % 7);
        }

        private static void WallWeapons(PropDesign d)
        {
            PropMesh m = d.Into;
            Vector3 c = V(0f, 1.7f, 0.05f);
            Color wood = d.Vary(d.Colors.DarkWood) * 1.2f;
            switch (d.Variant)
            {
                case 0:   // two swords and a round boss
                    for (int s = -1; s <= 1; s += 2)
                        Sword(d, c + V(s * 0.4f, 0.42f, s * 0.012f), V(180f, 0f, s * 45f), 1.02f);
                    m.Paint(d.Colors.Brass, Metal).Ball(c + V(0f, 0f, 0.03f), V(0.1f, 0.1f, 0.06f), 9, 4);
                    break;
                case 1:   // two axes
                    for (int s = -1; s <= 1; s += 2)
                        Axe(d, c + V(s * -0.42f, -0.52f, s * 0.014f), V(0f, 0f, s * -40f), 1.3f, true);
                    Helmet(d, c + V(0f, 0.02f, 0.06f), default, 0.94f, 2);
                    break;
                case 2:   // a halberd across a board with three daggers
                    Boards(d, c + V(0f, -0.1f, -0.04f), V(1.1f, 0.62f, 0.035f), 3, wood, Side.Y);
                    PoleArm(d, c + V(-0.72f, 0.3f, 0.02f), V(0f, 0f, -90f), 1.44f, 1);
                    for (int i = 0; i < 3; i++)
                        Sword(d, c + V(-0.3f + i * 0.3f, 0.12f, 0.02f), V(180f, 0f, 0f), 0.42f);
                    break;
                case 3:   // a rack of maces and hammers
                    m.Paint(wood).Block(c + V(0f, 0.24f, -0.02f), V(1.24f, 0.12f, 0.05f), 0.015f);
                    for (int i = 0; i < 5; i++)
                    {
                        m.Paint(d.Colors.Iron, Metal).Rod(c + V(-0.48f + i * 0.24f, 0.22f, 0f), c + V(-0.48f + i * 0.24f, 0.24f, 0.07f), 0.012f, null, 5);
                        if (i % 2 == 0)
                            Mace(d, c + V(-0.48f + i * 0.24f, 0.2f, 0.05f), V(180f, 0f, 0f), 0.62f);
                        else
                            Hammer(d, c + V(-0.48f + i * 0.24f, 0.2f, 0.05f), V(180f, 0f, 0f), 0.52f, 0.16f);
                    }
                    break;
                default:   // a bow, arrows and a horn
                    m.Paint(d.Colors.PaleWood).Path(new[] { c + V(-0.4f, -0.6f, 0.03f), c + V(-0.14f, -0.34f, 0.03f), c + V(-0.08f, 0f, 0.03f), c + V(-0.14f, 0.34f, 0.03f), c + V(-0.4f, 0.6f, 0.03f) }, 0.022f, null, 5);
                    m.Paint(d.Colors.Linen).Rod(c + V(-0.4f, -0.6f, 0.03f), c + V(-0.4f, 0.6f, 0.03f), 0.004f, null, 3);
                    m.Paint(d.Colors.Leather).Push(c + V(0.3f, -0.32f, 0.05f), V(0f, 0f, 10f)).Turn(Vector3.zero, 7, 0.06f, 0f, 0.075f, 0.54f).Pop();
                    m.Push(c + V(0.3f, -0.32f, 0.05f), V(0f, 0f, 10f));
                    Arrows(d, Vector3.zero, 5, 0.03f, 0.74f);
                    m.Pop();
                    m.Paint(d.Colors.Bone).Path(new[] { c + V(-0.02f, -0.5f, 0.04f), c + V(0.1f, -0.56f, 0.05f), c + V(0.22f, -0.52f, 0.06f) }, 0.02f, 0.05f, 6);
                    break;
            }
        }

        private static void Standard(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Colors.DarkStone).Turn(Vector3.zero, 8, 0.24f, 0f, 0.24f, 0.08f, 0.14f, 0.14f, 0.07f, 0.17f);
            m.Paint(d.Colors.DarkWood).Rod(V(0f, 0.1f, 0f), V(0f, 2.62f, 0f), 0.024f, null, 7);
            m.Paint(d.Colors.Gold, Metal).Turn(V(0f, 2.6f, 0f), 6, 0.03f, 0f, 0.05f, 0.04f, 0.022f, 0.09f, 0.05f, 0.14f, 0f, 0.28f);
            m.Paint(d.Colors.Brass, Metal).Rod(V(-0.42f, 2.5f, 0.03f), V(0.42f, 2.5f, 0.03f), 0.016f);
            Color cloth = d.Variant == 0 ? d.Colors.Cloth : d.Variant == 1 ? d.Colors.OtherCloth : d.Variant == 2 ? d.Colors.DarkCloth : d.Colors.Linen;
            Drape(d, V(0f, 2.48f, 0.045f), 0.76f, 1.55f, cloth, d.Colors.Trim, d.Variant == 1 ? 2 : d.Variant == 2 ? 3 : 1, d.Dice.Between(0, 7), 0.03f, d.Variant == 3 ? 0.35f : 0f);
            d.Block(0.4f, 2.4f, 0.4f);
        }

        private static void Ballista(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Colors.DarkWood;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Vary(dark, 0.06f)).Box(V(s * 0.3f, 0.46f, -0.2f), V(0.1f, 0.14f, 1.7f)).Rod(V(s * 0.3f, 0.5f, -0.5f), V(s * 0.12f, 1.0f, 0f), 0.05f, null, 4).Rod(V(s * 0.3f, 0.5f, 0.5f), V(s * 0.12f, 1.0f, 0f), 0.05f, null, 4);
                if (d.Variant == 0)
                    for (int k = -1; k <= 1; k += 2)
                    {   // wheels with spokes
                        Vector3 hub = V(s * 0.46f, 0.34f, -0.2f + k * 0.6f);
                        m.Paint(dark).Push(hub, V(0f, 0f, 90f)).Hoop(V(0f, -0.04f, 0f), 0.34f, 0.08f, 0.06f, 12);
                        m.Paint(wood);
                        for (int i = 0; i < 3; i++)
                            m.Box(Vector3.zero, V(0.05f, 0.04f, 0.6f), V(0f, i * 60f, 0f));
                        m.Paint(d.Colors.Iron, Metal).Turn(V(0f, -0.07f, 0f), 7, 0.06f, 0f, 0.06f, 0.14f).Pop();
                    }
                else
                    m.Paint(dark).Box(V(s * 0.3f, 0.2f, -0.9f), V(0.12f, 0.4f, 0.12f)).Box(V(s * 0.3f, 0.2f, 0.5f), V(0.12f, 0.4f, 0.12f)).Box(V(s * 0.3f, 0.04f, -0.2f), V(0.2f, 0.08f, 1.6f));
            }
            for (int k = -1; k <= 1; k += 2)
                m.Paint(dark).Box(V(0f, 0.46f, -0.2f + k * 0.6f), V(0.8f, 0.1f, 0.1f));
            m.Push(V(0f, 1.08f, 0f), V(-9f, 0f, 0f));
            m.Paint(wood).Box(V(0f, 0f, 0.02f), V(0.2f, 0.12f, 2.2f)).Paint(dark).Box(V(-0.07f, 0.08f, 0.02f), V(0.04f, 0.05f, 2.1f)).Box(V(0.07f, 0.08f, 0.02f), V(0.04f, 0.05f, 2.1f));
            m.Paint(d.Colors.Iron, Metal).Box(V(0f, 0.02f, 0.62f), V(0.9f, 0.22f, 0.08f)).Box(V(0f, 0.02f, 1.05f), V(0.24f, 0.16f, 0.06f));
            for (int s = -1; s <= 1; s += 2)
            {   // twisted ropes, the arms, the string
                m.Paint(d.Colors.Rope).Turn(V(s * 0.36f, -0.14f, 0.7f), 7, 0.075f, 0f, 0.06f, 0.16f, 0.075f, 0.32f);
                m.Paint(d.Colors.Iron, Metal).Turn(V(s * 0.36f, 0.18f, 0.7f), 7, 0.09f, 0f, 0.09f, 0.03f).Turn(V(s * 0.36f, -0.17f, 0.7f), 7, 0.09f, 0f, 0.09f, 0.03f);
                m.Paint(d.Colors.PaleWood).Path(new[] { V(s * 0.36f, 0.04f, 0.72f), V(s * 0.72f, 0.05f, 0.62f), V(s * 0.98f, 0.06f, 0.42f) }, 0.045f, 0.025f, 5);
                m.Paint(d.Colors.Linen).Rod(V(s * 0.96f, 0.06f, 0.42f), V(0f, 0.1f, -0.62f), 0.008f, null, 4);
                m.Paint(d.Colors.Iron, Metal);
                for (int i = 0; i < 4; i++)
                    m.Push(V(s * 0.17f, 0f, -0.95f)).Rod(Vector3.zero, Quaternion.Euler(i * 90f, 0f, 0f) * V(0f, 0.2f, 0f), 0.014f, null, 4).Pop();
            }
            // The bolt.
            m.Paint(d.Colors.PaleWood).Rod(V(0f, 0.12f, -0.6f), V(0f, 0.12f, 1.1f), 0.026f, null, 6);
            m.Paint(d.Colors.Steel, Metal).Push(V(0f, 0.12f, 1.1f), V(90f, 0f, 0f)).Turn(Vector3.zero, 4, 0.03f, 0f, 0.06f, 0.05f, 0f, 0.24f).Pop();
            m.Paint(d.Colors.Cloth);
            for (int i = 0; i < 3; i++)
                m.Push(V(0f, 0.12f, -0.5f), V(0f, 0f, i * 120f)).Box(V(0f, 0.07f, 0f), V(0.01f, 0.09f, 0.2f)).Pop();
            m.Pop();
            d.Block(V(0f, 0.75f, 0f), V(0.96f, 1.5f, 2.1f));
        }

        private static void StoneShot(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Variant == 1 ? d.Colors.Iron * 1.2f : d.Colors.Stone;
            const float r = 0.155f;
            void Ball(Vector3 at) => m.Paint(d.Vary(stone, 0.1f), d.Variant == 1 ? Metal : Matte).Ball(at, Vector3.one * r, 8, 5);
            for (int x = 0; x < 3; x++)
                for (int z = 0; z < 3; z++)
                    Ball(V((x - 1) * r * 2f, r + 0.05f, (z - 1) * r * 2f));
            for (int x = 0; x < 2; x++)
                for (int z = 0; z < 2; z++)
                    if (d.Variant != 2 || x + z != 2)
                        Ball(V((x - 0.5f) * r * 2f, r * 2.42f + 0.05f, (z - 0.5f) * r * 2f));
            if (d.Variant != 2)
                Ball(V(0f, r * 3.84f + 0.05f, 0f));
            else
                Ball(V(0.36f, r, 0.36f) + V(0.02f, 0f, 0.02f));
            m.Paint(d.Colors.DarkWood);
            for (int i = 0; i < 4; i++)
                m.Push(default, V(0f, i * 90f, 0f)).Box(V(0f, 0.05f, 0.5f - 0.05f), V(d.Variant == 2 ? 0.7f : 1.0f, 0.1f, 0.06f)).Pop();
            d.Block(0.96f, 0.62f, 0.96f);
        }

        private static void Barricade(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Colors.DarkWood;
            if (d.Variant == 0 || d.Variant == 1)
            {   // pointed stakes through a beam
                m.Paint(dark).Rod(V(-0.98f, 0.56f, 0f), V(0.98f, 0.56f, 0f), 0.075f, null, 7);
                for (int i = 0; i < 6; i++)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float x = -0.8f + i * 0.32f + s * 0.05f;
                        Vector3 low = V(x, 0f, s * -0.44f), high = V(x, 1.14f, s * 0.42f);
                        m.Paint(d.Vary(wood)).Rod(low, high, 0.05f, 0.045f, 6).Rod(high, high + (high - low).normalized * 0.17f, 0.045f, 0f, 6);
                    }
                m.Paint(d.Colors.Rope);
                for (int i = 0; i < 3; i++)
                    m.Push(V(-0.6f + i * 0.6f, 0.56f, 0f), V(0f, 0f, 90f)).Hoop(V(0f, -0.04f, 0f), 0.105f, 0.08f, 0.03f, 8).Pop();
                if (d.Variant == 1)
                {
                    Shield(d, V(-0.46f, 0.36f, 0.4f), V(-20f, 8f, 0f), 0.66f, 1);
                    Sack(d, V(0.5f, 0f, 0.3f), 0.42f, 0.32f, d.Colors.Linen * 0.85f);
                }
            }
            else if (d.Variant == 2)
            {   // a table on its side, boards and sacks
                m.Push(V(0f, 0.52f, 0.06f), V(-10f, 0f, 0f));
                Boards(d, Vector3.zero, V(1.86f, 1.0f, 0.06f), 5, wood, Side.Y);
                m.Paint(dark);
                for (int s = -1; s <= 1; s += 2)
                    m.Box(V(s * 0.74f, 0f, -0.05f), V(0.09f, 0.94f, 0.05f)).Rod(V(s * 0.74f, 0.38f, -0.06f), V(s * 0.74f, 0.34f, -0.42f), 0.04f, null, 4);
                m.Pop();
                for (int i = 0; i < 4; i++)
                    Sack(d, V(-0.7f + i * 0.46f, 0f, -0.3f), 0.46f, 0.34f, d.Vary(d.Colors.Linen * 0.8f, 0.1f), i * 20f);
                for (int i = 0; i < 3; i++)
                    Sack(d, V(-0.46f + i * 0.46f, 0.28f, -0.3f), 0.44f, 0.32f, d.Vary(d.Colors.Linen * 0.8f, 0.1f), i * 33f);
                Arrows(d, V(0.3f, 0.7f, 0.1f), 1, 0f, 0.5f);
            }
            else
            {   // a wall of boards nailed across, with spears in it
                for (int s = -1; s <= 1; s += 2)
                    m.Paint(dark).Post(V(s * 0.72f, 0f, 0f), V(0.12f, 1.24f, 0.12f)).Rod(V(s * 0.72f, 0.04f, -0.44f), V(s * 0.72f, 0.94f, -0.04f), 0.05f, null, 4);
                for (int i = 0; i < 5; i++)
                    m.Paint(d.Vary(wood, 0.2f)).Box(V(d.Dice.Between(-0.08f, 0.08f), 0.17f + i * 0.23f, 0.08f), V(d.Dice.Between(1.7f, 1.95f), 0.17f, 0.045f), V(0f, 0f, d.Dice.Between(-4f, 4f)));
                m.Paint(d.Colors.Iron, Metal);
                for (int i = 0; i < 10; i++)
                    m.Box(V((i % 2 * 2 - 1) * 0.72f, 0.17f + i / 2 * 0.23f, 0.11f), V(0.03f, 0.03f, 0.02f));
                for (int i = 0; i < 3; i++)
                    PoleArm(d, V(-0.45f + i * 0.45f, 0.3f, -0.46f), V(40f, d.Dice.Between(-10f, 10f), 0f), 1.24f, 0);
            }
            d.Block(1.9f, 1.1f, 0.62f);
        }

        private static void TrainingDummy(PropDesign d)
        {
            PropMesh m = d.Into;
            Color straw = d.Vary(d.Colors.Straw), wood = d.Colors.DarkWood, sack = d.Vary(d.Colors.Linen * 0.85f);
            m.Paint(wood).Box(V(0f, 0.04f, 0f), V(0.7f, 0.08f, 0.1f)).Box(V(0f, 0.045f, 0f), V(0.1f, 0.08f, 0.6f)).Post(V(0f, 0.06f, 0f), V(0.09f, 1.5f, 0.09f)).Rod(V(-0.55f, 1.3f, 0f), V(0.55f, 1.3f, 0f), 0.04f, null, 6);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(wood).Rod(V(s * 0.28f, 0.08f, 0f), V(0f, 0.5f, 0f), 0.03f, null, 4);
            m.Paint(d.Variant == 1 ? d.Colors.Leather : sack);
            Loft(m, V(0f, 0.72f, 0f), 8, 0.16f, 0.13f, 0f, 0f, 0.21f, 0.17f, 0.14f, 0f, 0.19f, 0.16f, 0.34f, 0f, 0.24f, 0.17f, 0.56f, 0f, 0.1f, 0.1f, 0.7f, 0f);
            m.Paint(sack).Ball(V(0f, 1.62f, 0.01f), V(0.15f, 0.18f, 0.15f), 8, 5);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(sack).Rod(V(s * 0.24f, 1.31f, 0f), V(s * 0.46f, 1.3f, 0f), 0.085f, 0.07f, 7);
                m.Paint(straw);
                for (int i = 0; i < 6; i++)
                    m.Rod(V(s * 0.45f, 1.3f, 0f), V(s * 0.57f, 1.3f + Mathf.Sin(i * 60f * Mathf.Deg2Rad) * 0.06f, Mathf.Cos(i * 60f * Mathf.Deg2Rad) * 0.06f), 0.012f, 0.004f, 3);
            }
            m.Paint(d.Colors.Rope).Hoop(V(0f, 1.02f, 0f), 0.185f, 0.04f, 0.03f, 8).Hoop(V(0f, 1.44f, 0f), 0.105f, 0.04f, 0.03f, 8).Hoop(V(0f, 0.78f, 0f), 0.18f, 0.03f, 0.025f, 8);
            m.Paint(straw);
            for (int i = 0; i < 8; i++)
                m.Rod(Round(i * 45f, 0.1f, 0.74f), Round(i * 45f + 10f, 0.19f, 0.58f), 0.013f, 0.004f, 3);
            m.Paint(d.Colors.Ink);
            for (int s = -1; s <= 1; s += 2)
                m.Box(V(s * 0.055f, 1.65f, 0.145f), V(0.05f, 0.012f, 0.02f), V(0f, 0f, 45f)).Box(V(s * 0.055f, 1.65f, 0.145f), V(0.05f, 0.012f, 0.02f), V(0f, 0f, -45f));
            m.Box(V(0f, 1.56f, 0.15f), V(0.1f, 0.012f, 0.02f), V(0f, 0f, 6f));
            if (d.Variant == 1)
            {
                Helmet(d, V(0f, 1.64f, 0f), default, 1.06f, 1);
                Shield(d, V(0.4f, 1.12f, 0.1f), V(0f, 12f, 0f), 0.5f, 1);
            }
            else if (d.Variant == 2)
            {
                m.Paint(d.Colors.Cloth);
                m.Push(V(0f, 1.12f, 0.19f));
                PlateAt(m, Regular(10, 0.13f), Vector3.zero, 0.012f);
                m.Paint(d.Colors.Linen);
                PlateAt(m, Regular(10, 0.08f), V(0f, 0f, 0.006f), 0.012f);
                m.Paint(d.Colors.Cloth);
                PlateAt(m, Regular(8, 0.035f), V(0f, 0f, 0.012f), 0.012f);
                m.Pop();
                Sword(d, V(-0.05f, 1.2f, 0.3f), V(-104f, 14f, 0f), 0.6f);
            }
            d.Block(0.6f, 1.75f, 0.4f);
        }

        private static void ArcheryTarget(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(wood)).Rod(V(s * 0.46f, 0f, 0.1f), V(s * 0.14f, 1.56f, -0.1f), 0.036f, null, 5);
            m.Paint(d.Vary(wood)).Rod(V(0f, 0f, -0.58f), V(0f, 1.5f, -0.12f), 0.036f, null, 5).Rod(V(-0.42f, 0.34f, 0.1f), V(0.42f, 0.34f, 0.1f), 0.03f, null, 5);
            m.Push(V(0f, 0.94f, 0.1f), V(-8f, 0f, 0f));
            Color[] rings = { d.Colors.Straw, d.Colors.Linen, d.Colors.OtherCloth, d.Colors.Linen, d.Colors.Cloth, d.Colors.OtherFlower };
            for (int i = 0; i < rings.Length; i++)
            {
                m.Paint(rings[i]);
                PlateAt(m, Regular(14, i == 0 ? 0.56f : 0.5f - (i - 1) * 0.1f), V(0f, 0f, i == 0 ? 0f : 0.076f + i * 0.005f), i == 0 ? 0.15f : 0.01f);
            }
            int arrows = d.Variant == 0 ? 3 : d.Variant == 1 ? 6 : 1;
            for (int i = 0; i < arrows; i++)
            {
                Vector3 p = Quaternion.Euler(0f, 0f, i * 137f + 20f) * V(0f, d.Variant == 2 ? 0.01f : 0.08f + 0.05f * i, 0f) + V(0f, 0f, 0.1f);
                m.Push(p, V(-90f + d.Dice.Between(-10f, 10f), d.Dice.Between(-10f, 10f), 0f));
                m.Paint(d.Colors.PaleWood).Rod(V(0f, -0.04f, 0f), V(0f, -0.52f, 0f), 0.007f, null, 4);
                m.Paint(i % 2 == 0 ? d.Colors.Linen : d.Colors.Cloth).Box(V(0f, -0.46f, 0f), V(0.045f, 0.11f, 0.003f)).Box(V(0f, -0.46f, 0f), V(0.003f, 0.11f, 0.045f));
                m.Pop();
            }
            m.Pop();
            m.Paint(d.Colors.Straw);
            for (int i = 0; i < 8; i++)
                m.Box(V(d.Dice.Between(-0.45f, 0.45f), 0.01f, d.Dice.Between(0.1f, 0.4f)), V(0.16f, 0.012f, 0.012f), V(0f, d.Dice.Between(0f, 180f), 0f));
            d.Block(V(0f, 0.8f, -0.02f), V(1.06f, 1.55f, 0.5f));
        }

        private static void WarDrum(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Variant == 1 ? d.Vary(d.Colors.Cloth) : d.Vary(d.Colors.Wood);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Colors.DarkWood).Rod(Round(i * 90f + 45f, 0.46f, 0f), Round(i * 90f + 45f, 0.34f, 0.56f), 0.035f, null, 4);
            m.Paint(d.Colors.DarkWood).Hoop(V(0f, 0.2f, 0f), 0.39f, 0.05f, 0.05f, 8);
            m.Paint(wood).Turn(V(0f, 0.28f, 0f), 12, 0.3f, 0f, 0.42f, 0.22f, 0.44f, 0.42f, 0.4f, 0.64f);
            m.Paint(d.Colors.Trim, d.Variant == 2 ? Metal : Matte).Hoop(V(0f, 0.86f, 0f), 0.415f, 0.06f, 0.03f, 12).Hoop(V(0f, 0.44f, 0f), 0.4f, 0.04f, 0.03f, 12);
            m.Paint(Mix(d.Colors.Linen, d.Colors.Leather, 0.2f)).Turn(V(0f, 0.9f, 0f), 12, 0.41f, 0f, 0.4f, 0.03f, 0.1f, 0.036f);
            m.Paint(d.Colors.Rope);
            for (int i = 0; i < 12; i++)
                m.Rod(Round(i * 30f, 0.428f, 0.86f), Round(i * 30f + (i % 2 == 0 ? 15f : -15f), 0.43f, 0.46f), 0.008f, null, 3);
            for (int s = 0; s < 2; s++)
            {   // the sticks
                m.Push(V(-0.12f + s * 0.14f, 0.96f, 0.05f), V(90f, 40f + s * 26f, 0f));
                m.Paint(d.Colors.PaleWood).Rod(V(0f, -0.2f, 0f), V(0f, 0.2f, 0f), 0.014f, null, 5).Paint(d.Colors.Leather).Ball(V(0f, 0.22f, 0f), Vector3.one * 0.04f, 6, 4);
                m.Pop();
            }
            if (d.Variant == 1)
            {
                m.Paint(d.Colors.Trim);
                m.Push(V(0f, 0.68f, 0.44f), V(4f, 0f, 0f));
                Emblem(d, Vector3.zero, 0.26f, 6);
                m.Pop();
            }
            d.Block(0.84f, 0.95f, 0.84f);
        }

        private static void Anvil(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Bark), iron = d.Vary(d.Colors.Iron, 0.05f) * 1.15f;
            m.Paint(wood).Turn(Vector3.zero, 9, 0.3f, 0f, 0.27f, 0.06f, 0.26f, 0.48f, 0.24f, 0.5f).Paint(d.Colors.PaleWood).Turn(V(0f, 0.5f, 0f), 9, 0.24f, 0f, 0.23f, 0.01f);
            m.Paint(d.Colors.Iron, Metal).Hoop(V(0f, 0.36f, 0f), 0.265f, 0.05f, 0.02f, 9);
            m.Paint(iron, Metal).Block(V(0f, 0.55f, 0f), V(0.36f, 0.08f, 0.26f), 0.02f).Post(V(0f, 0.58f, 0f), V(0.24f, 0.12f, 0.2f), default, new Vector2(0.72f, 0.7f)).Block(V(0.02f, 0.77f, 0f), V(0.46f, 0.15f, 0.2f), 0.02f);
            m.Push(V(-0.2f, 0.79f, 0f), V(0f, 0f, 90f)).Turn(Vector3.zero, 7, 0.085f, 0f, 0.07f, 0.1f, 0f, 0.26f).Pop();   // the horn
            m.Paint(Light(iron, 0.2f), Metal).Box(V(0.02f, 0.847f, 0f), V(0.42f, 0.006f, 0.16f));
            if (d.Variant == 0)
                Hammer(d, V(0.18f, 0.865f, 0.07f), V(90f, 64f, 0f), 0.42f, 0.14f);
            else if (d.Variant == 1)
            {   // a blade that is not done yet
                m.Shine(d.Colors.Ember, 2.6f).Box(V(0f, 0.862f, 0f), V(0.5f, 0.02f, 0.06f), V(0f, 16f, 0f));
                m.Paint(d.Colors.Iron, Metal).Box(V(0.32f, 0.862f, -0.09f), V(0.18f, 0.018f, 0.03f), V(0f, 16f, 0f));
                d.Shines(V(0f, 1.1f, 0.05f), d.LightOr(d.Colors.Ember), 0.45f, 4f);
                Hammer(d, V(0.3f, 0f, 0.28f), V(-14f, 20f, 0f), 0.5f, 0.15f);
            }
            else
            {
                d.Thing("tongs", () => m.Paint(d.Colors.Iron, Metal).Path(new[] { V(-0.02f, 0.86f, 0.02f), V(0.16f, 0.87f, 0.1f), V(0.42f, 0.86f, 0.12f) }, 0.012f).Path(new[] { V(-0.02f, 0.86f, 0.1f), V(0.16f, 0.88f, 0.08f), V(0.42f, 0.86f, 0.05f) }, 0.012f));
                Hammer(d, V(-0.34f, 0f, 0.2f), V(-10f, -30f, 6f), 0.56f, 0.17f);
            }
            d.Block(0.7f, 0.85f, 0.5f);
        }

        private static void Grindstone(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Vary(wood)).Rod(V(s * 0.24f, 0f, -0.42f), V(s * 0.16f, 0.72f, 0f), 0.04f, null, 4).Rod(V(s * 0.24f, 0f, 0.42f), V(s * 0.16f, 0.72f, 0f), 0.04f, null, 4).Box(V(s * 0.21f, 0.3f, 0f), V(0.05f, 0.07f, 0.56f));
                m.Paint(d.Colors.Iron, Metal).Box(V(s * 0.16f, 0.74f, 0f), V(0.07f, 0.08f, 0.1f));
            }
            m.Paint(d.Vary(d.Colors.Rock) * 1.2f).Push(V(0f, 0.74f, 0f), V(0f, 0f, 90f)).Turn(V(0f, -0.07f, 0f), 14, 0.4f, 0f, 0.42f, 0.02f, 0.42f, 0.12f, 0.4f, 0.14f).Pop();
            m.Paint(d.Colors.Iron, Metal).Rod(V(-0.3f, 0.74f, 0f), V(0.34f, 0.74f, 0f), 0.022f).Rod(V(0.34f, 0.74f, 0f), V(0.34f, 0.9f, 0.1f), 0.016f);
            m.Paint(d.Colors.PaleWood).Rod(V(0.33f, 0.9f, 0.1f), V(0.45f, 0.9f, 0.1f), 0.022f);
            Bucket(d, V(-0.02f, 0f, 0.0f), 0.13f, 0.2f, wood, d.Colors.Water, 0.7f);
            if (d.Variant == 0)
                Sword(d, V(-0.33f, 0.71f, 0.3f), V(172f, 0f, -4f), 0.72f);
            else
                Axe(d, V(-0.33f, 0f, 0.3f), V(-9f, 20f, 8f), 0.9f, false);
            d.Block(0.7f, 1.12f, 0.86f);
        }

        // ------------------------------------------------------------------ prison

        private static void Cage(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Variant == 2 ? d.Colors.Rust : d.Colors.Iron, 0.06f);
            m.Paint(d.Colors.DarkWood).Box(V(0f, 0.05f, 0f), V(1.14f, 0.1f, 1.14f));
            Boards(d, V(0f, 0.115f, 0f), V(1.08f, 0.03f, 1.08f), 6, d.Colors.Wood, Side.X);
            m.Paint(iron, Metal);
            for (int i = 0; i < 4; i++)
                m.Post(V((i % 2 - 0.5f) * 1.06f, 0.1f, (i / 2 - 0.5f) * 1.06f), V(0.065f, 1.84f, 0.065f));
            for (int s = 0; s < 4; s++)
            {
                m.Push(default, V(0f, s * 90f, 0f));
                m.Paint(iron, Metal).Box(V(0f, 1.92f, 0.53f), V(1.1f, 0.06f, 0.05f)).Box(V(0f, 1.05f, 0.53f), V(1.06f, 0.045f, 0.035f)).Box(V(0f, 0.16f, 0.53f), V(1.06f, 0.05f, 0.05f));
                bool gap = d.Variant == 1 && s == 0;   // two bars bent apart: somebody got out
                for (int i = 0; i < 6; i++)
                {
                    float x = -0.38f + i * 0.152f;
                    if (gap && (i == 2 || i == 3))
                        m.Path(new[] { V(x, 0.18f, 0.53f), V(x + (i == 2 ? -0.1f : 0.1f), 0.7f, 0.56f), V(x + (i == 2 ? -0.09f : 0.09f), 1.3f, 0.56f), V(x, 1.9f, 0.53f) }, 0.016f, null, 5);
                    else
                        m.Rod(V(x, 0.18f, 0.53f), V(x, 1.9f, 0.53f), 0.016f, null, 5);
                }
                m.Pop();
            }
            for (int i = 0; i < 5; i++)
                m.Rod(V(-0.4f + i * 0.2f, 1.93f, -0.52f), V(-0.4f + i * 0.2f, 1.93f, 0.52f), 0.016f, null, 5);
            m.Paint(d.Colors.Brass, Metal).Block(V(0.42f, 1.05f, 0.57f), V(0.1f, 0.14f, 0.05f), 0.012f).Paint(d.Colors.Soot).Box(V(0.42f, 1.03f, 0.597f), V(0.018f, 0.045f, 0.004f));
            m.Paint(d.Colors.Straw);
            for (int i = 0; i < 16; i++)
                m.Box(V(d.Dice.Between(-0.4f, 0.4f), 0.14f + i * 0.001f, d.Dice.Between(-0.4f, 0.4f)), V(0.24f, 0.012f, 0.014f), V(0f, d.Dice.Between(0f, 180f), 0f));
            if (d.Variant == 0)
                SittingSkeleton(d, V(-0.05f, 0.13f, -0.4f), 0f, 0.92f);
            else if (d.Variant == 3)
            {
                Dish(d, V(0.24f, 0.14f, 0.26f), 0.11f, d.Colors.Clay);
                LongBone(d, V(0.2f, 0.17f, 0.26f), V(0.3f, 0.18f, 0.24f), 0.012f);
                Bucket(d, V(-0.34f, 0.13f, -0.32f), 0.13f, 0.24f, d.Colors.Wood);
            }
            else
                Skull(d, V(0.2f, 0.14f, -0.2f), V(0f, 40f, 20f));
            d.Block(1.14f, 1.98f, 1.14f);
        }

        private static void HangingCage(PropDesign d)
        {
            PropMesh m = d.Into;
            float ceiling = Mathf.Max(3f, d.Size), y = Mathf.Max(2.2f, ceiling - 2.6f);
            if (ceiling - y > 2.6f)
                y = ceiling - 2.6f;
            Color iron = d.Vary(d.Variant == 1 ? d.Colors.Rust : d.Colors.Iron, 0.06f);
            float h = Mathf.Min(1.5f, ceiling - y - 0.35f);
            m.Paint(iron, Metal);
            Chain(m, V(0f, y + h + 0.16f, 0f), V(0f, ceiling, 0f), 0.06f);
            for (int i = 0; i < 10; i++)
            {
                float a = i * 36f;
                m.Path(new[] { Round(a, 0.33f, y + 0.05f), Round(a, 0.36f, y + h * 0.4f), Round(a, 0.33f, y + h * 0.74f), Round(a, 0.17f, y + h * 0.94f), V(0f, y + h + 0.05f, 0f) }, 0.014f, null, 4);
            }
            m.Turn(V(0f, y, 0f), 10, 0.36f, 0f, 0.36f, 0.05f);
            Ring(m, V(0f, y + h * 0.4f, 0f), 0.36f, 0.02f, default, 10);
            Ring(m, V(0f, y + h * 0.74f, 0f), 0.33f, 0.02f, default, 10);
            Ring(m, V(0f, y + h + 0.11f, 0f), 0.05f, 0.018f, V(90f, 0f, 0f), 8);
            if (d.Variant == 0)
            {   // still inside
                m.Push(V(0f, y + 0.05f, -0.1f), default, Mathf.Min(1f, h / 1.2f) * 0.92f);
                Color bone = d.Vary(d.Colors.Bone, 0.1f);
                m.Paint(bone).Box(V(0f, 0.06f, 0f), V(0.24f, 0.1f, 0.12f));
                Ribs(d, V(0f, 0.38f, -0.02f), V(-96f, 0f, 180f));
                Skull(d, V(0.03f, 0.62f, 0.05f), V(34f, -20f, 12f), 1.05f);
                for (int s = -1; s <= 1; s += 2)
                {
                    LongBone(d, V(s * 0.08f, 0.07f, 0.04f), V(s * 0.12f, 0.34f, 0.24f), 0.017f, bone);
                    LongBone(d, V(s * 0.12f, 0.33f, 0.25f), V(s * 0.1f, 0.02f, 0.3f), 0.013f, bone);
                    LongBone(d, V(s * 0.17f, 0.55f, 0f), V(s * 0.22f, 0.3f, 0.06f), 0.012f, bone);
                    LongBone(d, V(s * 0.22f, 0.3f, 0.06f), V(s * 0.26f, 0.34f, 0.32f), 0.01f, bone);
                }
                LongBone(d, V(0.12f, 0.02f, 0.3f), V(0.16f, -0.3f, 0.48f), 0.012f, bone);
                m.Pop();
            }
            else if (d.Variant == 1)
            {
                Skull(d, V(0.05f, y + 0.05f, 0.05f), V(0f, 30f, 14f));
                for (int i = 0; i < 5; i++)
                    LongBone(d, Round(i * 70f, 0.2f, y + 0.07f), Round(i * 70f + 50f, 0.22f, y + 0.07f), 0.014f);
            }
            else
            {   // somebody made a lamp of it
                Skull(d, V(0f, y + 0.05f, 0f), V(0f, 12f, 0f), 1.3f);
                Candle(d, V(0f, y + 0.23f, -0.01f), 0.16f, 0.035f);
                for (int i = 0; i < 5; i++)
                    Candle(d, Round(i * 72f + 20f, 0.21f, y + 0.05f), d.Dice.Between(0.08f, 0.2f), 0.032f);
                d.Burns(V(0f, y + 0.1f, 0f), 0.8f);
            }
        }

        private static void Stocks(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Colors.DarkWood;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(dark).Post(V(s * 0.72f, 0f, 0f), V(0.13f, 1.56f, 0.13f)).Box(V(s * 0.72f, 0.06f, 0f), V(0.16f, 0.12f, 0.74f)).Rod(V(s * 0.72f, 0.14f, 0.3f), V(s * 0.72f, 0.62f, 0.05f), 0.035f, null, 4).Rod(V(s * 0.72f, 0.14f, -0.3f), V(s * 0.72f, 0.62f, -0.05f), 0.035f, null, 4);
            m.Paint(wood).Box(V(0f, 1.12f, 0f), V(1.34f, 0.26f, 0.08f));
            m.Paint(d.Vary(wood));
            if (d.Variant == 1)
                m.Push(V(-0.66f, 1.27f, 0f), V(0f, 0f, 16f)).Box(V(0.66f, 0.12f, 0f), V(1.34f, 0.24f, 0.08f)).Pop();
            else
                m.Box(V(0f, 1.38f, 0f), V(1.34f, 0.24f, 0.08f));
            m.Paint(d.Colors.Soot);
            foreach (Vector3 hole in new[] { V(0f, 0f, 0.1f), V(-0.4f, 0f, 0.05f), V(0.4f, 0f, 0.05f) })
                for (int s = -1; s <= 1; s += 2)
                    PlateAt(m, Regular(10, hole.z), V(hole.x, 1.25f, s * 0.041f), 0.006f);
            m.Paint(d.Colors.Iron, Metal).Box(V(-0.6f, 1.25f, 0.045f), V(0.07f, 0.2f, 0.02f)).Box(V(0.6f, 1.25f, 0.045f), V(0.07f, 0.12f, 0.02f)).Block(V(0.6f, 1.17f, 0.07f), V(0.08f, 0.09f, 0.04f), 0.01f);
            m.Paint(d.Colors.Paper).Box(V(0.02f, 0.92f, 0.03f), V(0.24f, 0.17f, 0.006f), V(0f, 0f, 3f));
            m.Paint(d.Colors.Ink).Box(V(0.02f, 0.95f, 0.035f), V(0.17f, 0.02f, 0.004f), V(0f, 0f, 3f)).Box(V(0.01f, 0.9f, 0.035f), V(0.13f, 0.02f, 0.004f), V(0f, 0f, 3f));
            // What was thrown.
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(d.Pick(d.Colors.Flower, d.Colors.Leaf, d.Colors.OtherFlower), 0.2f)).Ball(Round(i * 80f + 20f, 0.32f, 0.04f), V(0.05f, 0.036f, 0.05f), 6, 3);
            d.Block(1.56f, 1.55f, 0.3f);
        }

        private static void WallShackles(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Variant == 1 ? d.Colors.Rust : d.Colors.Iron);
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 0.38f, y = 1.86f, low = d.Variant == 2 && s > 0 ? 1.2f : 0.95f + 0.12f * d.Dice.Value();
                m.Paint(iron, Metal).Block(V(x, y, 0f), V(0.14f, 0.16f, 0.05f), 0.015f);
                Ring(m, V(x, y - 0.03f, 0.06f), 0.05f, 0.016f, V(0f, 0f, 90f), 8);
                Chain(m, V(x, y - 0.06f, 0.06f), V(x + s * 0.02f, low, 0.06f), 0.055f);
                if (!(d.Variant == 2 && s > 0))
                    m.Push(V(x + s * 0.02f, low - 0.06f, 0.08f), V(20f, 0f, 0f)).Hoop(V(0f, -0.03f, 0f), 0.07f, 0.06f, 0.014f, 8).Pop();
            }
            if (d.Variant == 1)
            {   // days counted on the wall
                m.Paint(d.Colors.PaleStone);
                for (int i = 0; i < 18; i++)
                    if (i % 6 != 5)
                        m.Box(V(-0.24f + i % 6 * 0.05f + i / 6 * 0.02f, 1.36f - i / 6 * 0.17f, -0.03f), V(0.01f, 0.12f, 0.012f), V(0f, 0f, d.Dice.Between(-6f, 6f)));
                    else
                        m.Box(V(-0.13f + i / 6 * 0.02f, 1.36f - i / 6 * 0.17f, -0.026f), V(0.012f, 0.24f, 0.014f), V(0f, 0f, 64f));
            }
            else if (d.Variant == 2)
                LongBone(d, V(-0.4f, 0.86f, 0.09f), V(-0.36f, 0.62f, 0.1f), 0.014f);
        }

        private static void IronMaiden(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Variant == 1 ? Mix(d.Colors.Iron, d.Colors.Rust, 0.5f) : d.Colors.Iron, 0.05f) * 1.2f;
            m.Paint(d.Colors.DarkStone).Block(V(0f, 0.06f, 0f), V(0.92f, 0.12f, 0.84f), 0.02f);
            void Half(float depth)
            {   // one half of the shell, open towards +z
                float[] w = { 0.3f, 0.38f, 0.34f, 0.4f, 0.24f }, y = { 0f, 0.34f, 0.8f, 1.3f, 1.62f };
                for (int i = 0; i + 1 < y.Length; i++)
                {
                    m.Paint(d.Vary(iron, 0.06f), Metal);
                    for (int s = 0; s < 4; s++)
                    {
                        float a0 = 90f + s * 45f, a1 = a0 + 45f;
                        Vector3 A(float a, int k, float r) => V(Mathf.Sin(a * Mathf.Deg2Rad) * w[k] * r, y[k], Mathf.Cos(a * Mathf.Deg2Rad) * depth * (w[k] / 0.4f) * r);
                        m.Quad(A(a0, i, 1f), A(a1, i, 1f), A(a1, i + 1, 1f), A(a0, i + 1, 1f), A((a0 + a1) * 0.5f, i, 1f) - V(0f, y[i], 0f));
                        m.Quad(A(a0, i, 0.92f), A(a1, i, 0.92f), A(a1, i + 1, 0.92f), A(a0, i + 1, 0.92f), -(A((a0 + a1) * 0.5f, i, 1f) - V(0f, y[i], 0f)));
                    }
                    for (int s = -1; s <= 1; s += 2)
                        Strip(m, V(s * w[i] * 0.96f, y[i], 0f), V(s * w[i + 1] * 0.96f, y[i + 1], 0f), 0.05f, 0.04f);
                }
                m.Paint(Light(d.Colors.Steel, 0.1f), Metal);
                for (int i = 0; i < 12; i++)
                    m.Rod(V((i % 3 - 1) * 0.17f, 0.3f + i / 3 * 0.32f, -depth * 0.8f), V((i % 3 - 1) * 0.16f, 0.3f + i / 3 * 0.32f, -depth * 0.8f + 0.15f), 0.017f, 0f, 5);
            }
            m.Push(V(0f, 0.12f, -0.02f));
            Half(0.36f);
            m.Paint(iron, Metal).Ball(V(0f, 1.78f, -0.06f), V(0.19f, 0.2f, 0.2f), 9, 6).Hoop(V(0f, 1.6f, -0.06f), 0.23f, 0.05f, 0.03f, 9);
            m.Paint(d.Colors.Soot).Box(V(-0.065f, 1.8f, 0.125f), V(0.05f, 0.02f, 0.03f)).Box(V(0.065f, 1.8f, 0.125f), V(0.05f, 0.02f, 0.03f)).Box(V(0f, 1.7f, 0.13f), V(0.07f, 0.012f, 0.03f));
            m.Paint(d.Colors.Soot).Box(V(0f, 0.8f, -0.27f), V(0.5f, 1.5f, 0.02f));
            m.Pop();
            // The door stands open.
            m.Push(V(-0.4f, 0.12f, 0.02f), V(0f, d.Variant == 0 ? 124f : 100f, 0f)).Push(V(-0.4f, 0f, 0f));
            Half(0.3f);
            m.Pop().Pop();
            m.Paint(d.Colors.Blood * 0.6f);
            Blot(d, V(0f, 0.124f, 0.16f), 0.2f, 9);
            d.Block(V(0f, 1f, -0.04f), V(0.86f, 2f, 0.8f));
        }

        private static void TortureRack(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood), dark = d.Colors.DarkWood;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(dark).Box(V(s * 0.42f, 0.7f, 0f), V(0.1f, 0.14f, 2.16f));
                for (int k = -1; k <= 1; k += 2)
                    m.Post(V(s * 0.42f, 0f, k * 0.94f), V(0.11f, 0.92f, 0.13f));
            }
            Boards(d, V(0f, 0.72f, 0f), V(0.76f, 0.05f, 1.5f), 5, wood, Side.X, 0.02f);
            for (int k = -1; k <= 1; k += 2)
            {   // the rollers with their handles
                m.Paint(d.Colors.PaleWood).Rod(V(-0.5f, 0.86f, k * 0.94f), V(0.5f, 0.86f, k * 0.94f), 0.065f, null, 8);
                m.Paint(d.Colors.Rope);
                for (int i = 0; i < 3; i++)
                    for (int s = -1; s <= 1; s += 2)
                        m.Push(V(s * (0.17f + i * 0.03f), 0.86f, k * 0.94f), V(0f, 0f, 90f)).Hoop(V(0f, -0.012f, 0f), 0.08f, 0.024f, 0.016f, 8).Pop();
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Rod(V(s * 0.2f, 0.93f, k * 0.92f), V(s * 0.18f, 0.8f, k * 0.62f), 0.014f, null, 5);
                    m.Paint(d.Colors.Leather).Push(V(s * 0.18f, 0.79f, k * 0.58f), V(80f, 0f, 0f)).Hoop(V(0f, -0.03f, 0f), 0.055f, 0.06f, 0.014f, 8).Pop();
                    m.Paint(d.Colors.Rope);
                }
                m.Paint(dark);
                for (int i = 0; i < 2; i++)
                    m.Box(V(0.54f, 0.86f, k * 0.94f), V(0.045f, 0.46f, 0.045f), V(i * 90f + 24f, 0f, 0f));
                m.Paint(d.Colors.Iron, Metal).Push(V(-0.5f, 0.86f, k * 0.94f), V(0f, 0f, 90f)).Turn(V(0f, 0f, 0f), 10, 0.11f, 0f, 0.11f, 0.03f).Pop();
            }
            m.Paint(d.Colors.Blood * 0.7f);
            Blot(d, V(0.1f, 0.75f, 0.2f), 0.18f, 9);
            if (d.Variant == 1)
                Skeleton(d, V(0f, 0.745f, -0.02f), 0f, 0.86f, false);
            d.Block(1.04f, 0.92f, 2.16f);
        }

        private static void StrawBed(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(Dark(d.Colors.Straw, 0.8f)).Rock(V(0f, 0.03f, 0f), V(0.9f, 0.2f, 1.8f), 4, default, 0.14f);
            for (int i = 0; i < 46; i++)
            {
                m.Paint(d.Vary(d.Colors.Straw, 0.22f));
                Vector3 p = V(d.Dice.Between(-0.42f, 0.42f), 0f, d.Dice.Between(-0.84f, 0.84f));
                p.y = 0.09f - 0.14f * p.x * p.x * 2f + d.Dice.Between(-0.02f, 0.03f);
                m.Box(p, V(d.Dice.Between(0.16f, 0.34f), 0.014f, 0.016f), V(d.Dice.Between(-8f, 8f), d.Dice.Between(0f, 180f), d.Dice.Between(-12f, 12f)));
            }
            Color cloth = d.Variant == 0 ? d.Colors.Linen * 0.7f : d.Variant == 1 ? d.Colors.Leather : d.Colors.DarkCloth;
            if (d.Variant != 2)
                m.Paint(cloth).Cloth(5, 5, (x, t) => V((x - 0.5f) * 0.94f, 0.135f - Mathf.Pow(Mathf.Abs(x - 0.5f) * 2f, 3f) * 0.1f + Mathf.Sin(x * 13f + t * 7f) * 0.012f, Mathf.Lerp(-0.1f, 0.88f, t) + x * 0.06f));
            else
                m.Paint(cloth).Block(V(0.1f, 0.18f, 0.55f), V(0.5f, 0.14f, 0.34f), 0.05f, V(0f, 24f, 0f));
            m.Paint(d.Colors.Linen * 0.8f).Block(V(0f, 0.17f, -0.72f), V(0.44f, 0.11f, 0.26f), 0.05f, V(0f, 6f, 0f));
            if (d.Variant == 1)
            {
                d.Thing("mug", () => Cup(m, V(0.46f, 0f, -0.5f), 0.045f, 0.09f, d.Colors.Clay, Matte, d.Colors.Water, 0.5f));
                Dish(d, V(0.44f, 0f, -0.3f), 0.09f, d.Colors.Wood);
            }
        }

        private static void BallAndChain(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Vary(d.Variant == 1 ? Mix(d.Colors.Iron, d.Colors.Rust, 0.6f) : d.Colors.Iron) * 1.15f;
            m.Paint(iron, Metal).Ball(V(-0.24f, 0.14f, 0.02f), Vector3.one * 0.145f, 10, 6);
            Ring(m, V(-0.13f, 0.24f, 0.05f), 0.03f, 0.012f, V(40f, 30f, 0f), 7);
            m.Paint(Dark(iron, 0.85f), Metal);
            Vector3[] way = { V(-0.1f, 0.22f, 0.06f), V(-0.02f, 0.03f, 0.12f), V(0.1f, 0.02f, 0.2f), V(0.22f, 0.02f, 0.12f), V(0.16f, 0.02f, -0.04f), V(0.26f, 0.03f, -0.13f) };
            for (int i = 0; i + 1 < way.Length; i++)
                Chain(m, way[i], way[i + 1], 0.042f);
            m.Push(V(0.31f, 0.05f, -0.16f), V(70f, 30f, 0f)).Hoop(V(0f, -0.03f, 0f), 0.07f, 0.06f, 0.014f, 8).Pop();
            if (d.Variant == 1)
            {
                LongBone(d, V(0.18f, 0.05f, -0.2f), V(0.36f, 0.04f, -0.04f), 0.015f);
                m.Paint(d.Vary(d.Colors.Bone)).Box(V(0.37f, 0.03f, 0f), V(0.05f, 0.04f, 0.11f), V(0f, 40f, 0f));
            }
        }

        private static void KeyBoard(PropDesign d)
        {
            PropMesh m = d.Into;
            Boards(d, V(0f, 1.56f, -0.02f), V(0.72f, 0.5f, 0.03f), 3, d.Vary(d.Colors.Wood), Side.Y);
            m.Paint(d.Colors.DarkWood).Box(V(0f, 1.82f, 0f), V(0.78f, 0.04f, 0.06f)).Box(V(0f, 1.3f, 0f), V(0.78f, 0.04f, 0.06f)).Box(V(-0.37f, 1.56f, 0f), V(0.04f, 0.5f, 0.05f)).Box(V(0.37f, 1.56f, 0f), V(0.04f, 0.5f, 0.05f));
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < 5; i++)
                {
                    Vector3 hook = V(-0.27f + i * 0.135f, 1.74f - row * 0.22f, 0.005f);
                    m.Paint(d.Colors.Iron, Metal).Rod(hook, hook + V(0f, 0.005f, 0.035f), 0.006f, null, 4);
                    if (d.Dice.Chance(d.Variant == 0 ? 0.25f : 0.55f))
                        continue;
                    Color metal = d.Pick(d.Colors.Iron, d.Colors.Brass, d.Colors.Rust);
                    m.Push(hook + V(0f, -0.025f, 0.028f), V(0f, 0f, d.Dice.Between(-12f, 12f)));
                    m.Paint(metal, Metal);
                    Ring(m, Vector3.zero, 0.022f, 0.008f, V(90f, 0f, 0f), 7);
                    m.Rod(V(0f, -0.022f, 0f), V(0f, -0.12f, 0f), 0.006f, null, 4).Box(V(0.014f, -0.112f, 0f), V(0.026f, 0.01f, 0.006f)).Box(V(0.012f, -0.094f, 0f), V(0.02f, 0.01f, 0.006f));
                    m.Pop();
                }
            if (d.Variant == 1)
            {   // the ring with all of them
                m.Paint(d.Colors.Iron, Metal);
                Ring(m, V(0.2f, 1.42f, 0.05f), 0.07f, 0.01f, V(90f, 0f, 0f), 10);
                for (int i = 0; i < 4; i++)
                    m.Push(V(0.2f, 1.35f, 0.055f), V(0f, 0f, -30f + i * 20f)).Rod(Vector3.zero, V(0f, -0.11f, 0f), 0.006f, null, 4).Box(V(0.014f, -0.1f, 0f), V(0.024f, 0.012f, 0.006f)).Pop();
            }
        }

        private static void Posters(PropDesign d)
        {
            PropMesh m = d.Into;
            int count = d.Variant == 0 ? 1 : d.Variant == 1 ? 3 : 2 + d.Variant % 3;
            for (int i = 0; i < count; i++)
            {
                float w = d.Dice.Between(0.28f, 0.4f), h = w * d.Dice.Between(1.25f, 1.45f), x = count == 1 ? 0f : Mathf.Lerp(-0.42f, 0.42f, i / (count - 1f));
                d.Thing((i + d.Variant) % 4 == 3 ? "map" : "decree", () =>
                {
                    m.Push(V(x, 1.52f + d.Dice.Between(-0.12f, 0.12f), 0f), V(0f, 0f, d.Dice.Between(-7f, 7f)));
                    m.Paint(d.Vary(d.Colors.Paper, 0.16f)).Box(V(0f, 0f, -0.008f + i * 0.002f), V(w, h, 0.006f));
                    float z = -0.002f + i * 0.002f;
                    m.Paint(d.Colors.Ink);
                    switch ((i + d.Variant) % 4)
                    {
                        case 0:   // a wanted face
                            m.Box(V(0f, h * 0.4f, z), V(w * 0.8f, 0.04f, 0.004f));
                            PlateAt(m, Regular(8, w * 0.27f), V(0f, h * 0.05f, z), 0.004f);
                            m.Paint(d.Colors.Paper);
                            PlateAt(m, Regular(8, w * 0.22f), V(0f, h * 0.04f, z + 0.003f), 0.004f);
                            m.Paint(d.Colors.Ink).Box(V(-w * 0.09f, h * 0.08f, z + 0.006f), V(0.03f, 0.014f, 0.004f)).Box(V(w * 0.09f, h * 0.08f, z + 0.006f), V(0.03f, 0.014f, 0.004f)).Box(V(0f, -h * 0.04f, z + 0.006f), V(w * 0.2f, 0.012f, 0.004f));
                            m.Box(V(0f, -h * 0.24f, z), V(w * 0.7f, 0.02f, 0.004f)).Paint(d.Colors.Cloth).Box(V(0f, -h * 0.35f, z), V(w * 0.46f, 0.045f, 0.004f));
                            break;
                        case 1:   // orders, with a seal
                            for (int k = 0; k < 7; k++)
                                m.Box(V(d.Dice.Between(-0.01f, 0.01f), h * (0.36f - k * 0.095f), z), V(w * d.Dice.Between(0.6f, 0.8f), 0.012f, 0.004f));
                            m.Paint(d.Colors.Cloth);
                            PlateAt(m, Regular(8, 0.03f), V(w * 0.25f, -h * 0.38f, z + 0.003f), 0.008f);
                            break;
                        case 2:   // a sign
                            m.Paint(d.Pick(d.Colors.Cloth, d.Colors.OtherCloth));
                            Emblem(d, V(0f, h * 0.12f, z), w * 0.8f, d.Dice.Between(0, 7), 0.004f);
                            m.Paint(d.Colors.Ink).Box(V(0f, -h * 0.28f, z), V(w * 0.7f, 0.025f, 0.004f)).Box(V(0f, -h * 0.38f, z), V(w * 0.5f, 0.015f, 0.004f));
                            break;
                        default:   // a map of something
                            Strip(m, V(-w * 0.36f, -h * 0.3f, z), V(-w * 0.1f, 0f, z), 0.012f, 0.004f);
                            Strip(m, V(-w * 0.1f, 0f, z), V(w * 0.2f, h * 0.06f, z), 0.012f, 0.004f);
                            Strip(m, V(w * 0.2f, h * 0.06f, z), V(w * 0.3f, h * 0.32f, z), 0.012f, 0.004f);
                            m.Box(V(-w * 0.2f, h * 0.22f, z), V(w * 0.26f, w * 0.2f, 0.004f)).Paint(d.Colors.Cloth).Box(V(w * 0.3f, h * 0.34f, z + 0.002f), V(0.05f, 0.012f, 0.004f), V(0f, 0f, 45f)).Box(V(w * 0.3f, h * 0.34f, z + 0.002f), V(0.05f, 0.012f, 0.004f), V(0f, 0f, -45f));
                            break;
                    }
                    m.Paint(d.Colors.Iron, Metal).Box(V(0f, h * 0.47f, 0.006f), V(0.018f, 0.018f, 0.016f), V(0f, 0f, 45f));
                    m.Pop();
                });
            }
        }

        private static void ChoppingBlock(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(d.Colors.Bark)).Turn(Vector3.zero, 9, 0.33f, 0f, 0.28f, 0.08f, 0.27f, 0.44f).Paint(d.Colors.PaleWood).Turn(V(0f, 0.44f, 0f), 9, 0.27f, 0f, 0.25f, 0.015f);
            m.Paint(Dark(d.Colors.PaleWood, 0.7f)).Box(V(0.05f, 0.458f, 0.06f), V(0.2f, 0.004f, 0.012f), V(0f, 20f, 0f)).Box(V(-0.08f, 0.458f, 0.1f), V(0.14f, 0.004f, 0.012f), V(0f, -30f, 0f));
            m.Push(V(0.0f, 0.5f, -0.02f), V(0f, 0f, -42f));   // the axe is stuck in it
            Axe(d, V(0f, 0.72f, 0f), V(180f, 90f, 0f), 0.8f, d.Variant == 1);
            m.Pop();
            if (d.Variant == 1)
            {   // not for wood
                m.Paint(d.Colors.Blood * 0.8f);
                Blot(d, V(-0.02f, 0.461f, 0.04f), 0.17f, 9);
                Blot(d, V(0.1f, 0.004f, 0.3f), 0.16f, 9);
                Basket(d, V(-0.22f, 0f, 0.36f), 0.13f, 0.16f, false);
            }
            else
            {
                for (int i = 0; i < 6; i++)
                    d.Thing("firewood", () => m.Paint(d.Vary(d.Colors.Bark)).Push(V(-0.32f + (i % 3) * 0.05f, 0.05f + i / 3 * 0.08f, 0.3f - (i % 3) * 0.1f), V(90f, 30f + i * 14f, 0f)).Turn(V(0f, -0.17f, 0f), 3, 0.07f, 0f, 0.07f, 0.34f).Pop());
                m.Paint(d.Colors.PaleWood);
                for (int i = 0; i < 9; i++)
                    m.Box(Round(i * 40f, d.Dice.Between(0.34f, 0.46f), 0.008f), V(0.05f, 0.012f, 0.02f), V(0f, d.Dice.Between(0f, 180f), 0f));
            }
            d.Block(0.56f, 0.5f, 0.56f);
        }
    }
}
