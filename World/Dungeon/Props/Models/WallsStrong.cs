using System;
using UnityEngine;

namespace ProceduralDungeon
{
    // The architecture of tombs, keeps, mazes and cells.
    public static partial class PropModels
    {
        // ------------------------------------------------------------------ a crypt

        private static void CryptWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = k.Stone, dark = Mix(k.Stone, k.DarkStone, 0.7f);
            w.Arches = true;
            w.ArchWidth = 0.5f;
            w.Bay = 4.2f;
            w.Add(WallPart.Foot, "Low Plinth", 6, d =>
            {
                Moulding(d, w.Cell, dark, Matte, 0.1f, 0f, 0.1f, 0.15f, 0.055f, 0.2f, 0.055f, 0.32f, 0f, 0.35f);
                if (d.Variant == 5)
                    WallSkull(d, V(d.Dice.Between(-0.3f, 0.3f), 0.335f, -0.02f), 0.95f);
            });
            w.Add(WallPart.Band, "Band Of Bones", 5, d =>
            {
                Moulding(d, w.Cell, stone, Matte, 0f, 0f, 0.055f, 0f, 0.055f, 0.05f, 0.012f, 0.055f, 0.012f, 0.24f, 0.055f, 0.245f, 0.055f, 0.3f);
                // The ends of long bones, side by side, and here and there a skull among them.
                const int bones = 7;
                for (int i = 0; i < bones; i++)
                {
                    if (d.Variant == 4 && i == bones / 2)
                        continue;
                    d.Into.Paint(d.Vary(k.OldBone, 0.16f));
                    Stud(d.Into, new Vector2((i + 0.5f) * w.Cell / bones - w.Cell * 0.5f, 0.147f), 0.012f, 0.1f, 0.05f);
                }
                if (d.Variant == 4)
                    WallSkull(d, V(0f, 0.055f, -0.02f), 1.12f);
            });
            w.Add(WallPart.Top, "Cornice", 1, d => Moulding(d, w.Cell, stone, Matte, 0f, -0.2f, 0.09f, -0.13f, 0.09f, 0f));
            const float tall = 3.4f;
            w.Add(WallPart.HalfColumn, "Skull Pier", 2, tall, 0.7f, 2.5f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Pier(m, 0.03f, 0.62f, 0.24f, 0f, 0.62f, 0.24f, 0.36f, 0.52f, 0.18f, 0.44f);
                m.Paint(k.Wall, OfWall);
                Pier(m, 0.05f, 0.46f, 0.16f, 0.42f, 0.46f, 0.16f, tall - 0.4f);
                m.Paint(stone);
                Pier(m, 0.03f, 0.5f, 0.18f, tall - 0.46f, 0.5f, 0.18f, tall - 0.4f, 0.48f, 0.17f, tall - 0.38f);
                Pier(m, 0.03f, 0.48f, 0.17f, tall - 0.14f, 0.62f, 0.26f, tall - 0.1f, 0.62f, 0.26f, tall);
                m.Paint(dark);
                Pier(m, 0.02f, 0.46f, 0.155f, tall - 0.38f, 0.46f, 0.155f, tall - 0.12f);
                for (int i = -1; i <= 1; i++)
                    if (d.Variant == 0 || i == 0)
                        WallSkull(d, V(i * 0.15f, tall - 0.37f, 0.13f), i == 0 ? 1.25f : 1.05f);
            });
            w.Add(WallPart.Corner, "Corner Pier", 1, tall, 0.7f, 2.6f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Edge(m, 0.03f, 0.16f, 0.13f, 0f, 0.16f, 0.13f, 0.32f, 0.12f, 0.07f, 0.38f);
                m.Paint(k.Wall, OfWall);
                Edge(m, 0.07f, 0.12f, 0.07f, 0.34f, 0.12f, 0.07f, tall - 0.24f);
                m.Paint(stone);
                Edge(m, 0.03f, 0.12f, 0.07f, tall - 0.24f, 0.16f, 0.12f, tall - 0.14f, 0.16f, 0.12f, tall);
            });
            w.Add(WallPart.Pillar, "Squat Pillar", 1, tall, 0.8f, 2.5f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark).Turn(Vector3.zero, 4, 0.78f, 0f, 0.78f, 0.26f, 0.68f, 0.34f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 8, 0.44f, 0.3f, 0.44f, tall - 0.44f);
                m.Paint(dark).Turn(Vector3.zero, 8, 0.4f, tall - 0.44f, 0.4f, tall - 0.14f);
                m.Paint(stone).Turn(Vector3.zero, 8, 0.44f, tall - 0.5f, 0.48f, tall - 0.48f, 0.48f, tall - 0.42f, 0.42f, tall - 0.4f);
                for (int i = 0; i < 4; i++)
                {
                    m.Push(Vector3.zero, V(0f, i * 90f, 0f));
                    WallSkull(d, V(0f, tall - 0.42f, 0.33f), 1.3f);
                    m.Pop();
                }
                m.Paint(stone).Turn(Vector3.zero, 4, 0.7f, tall - 0.18f, 0.84f, tall - 0.12f, 0.84f, tall);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, dark);
                Casing(d, o, 0.22f, 0.12f, 0.16f, stone, Matte, 0.4f, dark);
                OnFaces(d, o, m =>
                {
                    // One of the dead looks down on whoever goes through, between the ends of bones.
                    WallSkull(d, V(0f, o.Gap - 0.07f, 0.11f), o.Wide ? 1.6f : 1.4f);
                    for (int i = 1; i <= (o.Wide ? 4 : 2); i++)
                        for (int s = -1; s <= 1; s += 2)
                        {
                            m.Paint(d.Vary(k.OldBone, 0.16f));
                            Stud(m, new Vector2(s * (0.12f + i * 0.15f), o.Gap + 0.1f), 0.12f, 0.08f, 0.04f);
                        }
                });
            });
            w.Feature("Skull Niche", WallSpot.Bays, 2, new[] { 0.72f }, d =>
            {
                PropMesh m = d.Into;
                Vector2[] back = Moved(Arched(0.3f, 0.3f, 0.26f, 4), 0f, 0.1f), frame = Moved(Arched(0.3f, 0.3f, 0.26f, 4, 0.1f), 0f, 0.1f);
                m.Shine(k.Fire, 0.35f);
                Flat(m, back, 0.004f);
                m.Paint(stone);
                Framed(m, back, frame, 0f, 0.09f, 0f);
                Raised(m, Rect.MinMaxRect(-0.46f, 0f, 0.46f, 0.1f), 0f, 0.17f, 0.02f);
                WallSkull(d, V(d.Variant == 0 ? 0f : -0.12f, 0.1f, 0.03f), 1.45f);
                for (int i = 0; i < 2; i++)
                    Candle(d, V((d.Variant == 0 ? (i - 0.5f) * 0.4f : 0.1f + i * 0.13f), 0.1f, 0.11f), 0.1f + 0.06f * i, 0.022f);
            }, p => { p.Bottom = w.BandHeight + 0.4f; p.Chance = 0.7f; p.Above = 0.25f; });
            w.Feature("Bone Cross", WallSpot.Bays, 1, new[] { 0.8f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Raised(m, Regular(8, 0.42f, 22.5f, new Vector2(0f, 0.4f)), 0f, 0.05f, 0.03f);
                BoneCross(d, V(0f, 0.4f, 0.07f), 0.34f);
            }, p => { p.Bottom = w.BandHeight + 0.4f; p.Chance = 0.7f; p.Above = 0.25f; });
            w.Feature("Skull And Bones", WallSpot.OverDoors, 1, new[] { 0.75f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(stone);
                Raised(m, new[] { new Vector2(-0.8f, 0f), new Vector2(-0.62f, 0.5f), new Vector2(0f, 0.75f), new Vector2(0.62f, 0.5f), new Vector2(0.8f, 0f) }, 0f, 0.08f, 0.03f);
                m.Paint(dark);
                Raised(m, new[] { new Vector2(-0.62f, 0.07f), new Vector2(-0.5f, 0.43f), new Vector2(0f, 0.63f), new Vector2(0.5f, 0.43f), new Vector2(0.62f, 0.07f) }, 0.08f, 0.084f, 0f);
                BoneCross(d, V(0f, 0.27f, 0.1f), 0.3f);
            }, p => { p.Bottom = w.BandHeight + 0.36f; p.Chance = 0.8f; p.Above = 0.2f; });
            // Where the wall fell open, the older dead show.
            w.Feature("Bones In The Wall", WallSpot.Anywhere, 3, new[] { 0.7f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(Dark(k.Wall, 0.3f));
                Patch(d, m, new Vector2(0f, 0.34f), 0.44f, 0.33f, 0.004f);
                for (int i = 0; i < 9; i++)
                {
                    var at = new Vector2(d.Dice.Between(-0.28f, 0.28f), d.Dice.Between(0.12f, 0.52f));
                    m.Paint(d.Vary(k.OldBone, 0.18f));
                    Stud(m, at, 0.004f, 0.05f, 0.03f);
                }
                WallSkull(d, V(d.Dice.Between(-0.18f, 0.02f), 0.16f, -0.045f), 1.1f);
                if (d.Variant != 1)
                    WallSkull(d, V(d.Dice.Between(0.08f, 0.24f), 0.3f, -0.045f), 1f);
            }, p => { p.Bottom = 0.45f; p.Highest = 0.8f; p.Chance = 0.02f; p.Weight = 0.02f; p.Corridors = true; });
            Cracks(w, 0.03f);
            Damp(w, 0.03f);
        }

        /// <summary>Two long bones crossed behind a skull, flat before a wall.</summary>
        private static void BoneCross(PropDesign d, Vector3 at, float size)
        {
            PropMesh m = d.Into;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Vary(d.Colors.Bone, 0.1f));
                Vector3 a = at + V(-s * size, -size * 0.66f, 0f), b = at + V(s * size, size * 0.66f, s * 0.012f);
                Bar(m, a, b, size * 0.13f);
                foreach (Vector3 end in new[] { a, b })
                    Raised(m, Regular(6, size * 0.13f, 0f, end), end.z - size * 0.08f, end.z + size * 0.09f, size * 0.03f);
            }
            WallSkull(d, at + V(0f, -size * 0.34f, 0.01f), size * 4.1f);
        }

        /// <summary>Dark stains where water comes through.</summary>
        private static void Damp(WallSet w, float chance, Color? color = null)
        {
            Color wet = color ?? Dark(w.Colors.Wall, 0.6f);
            w.Feature("Damp Stain", WallSpot.Anywhere, 3, new[] { 1.4f }, d =>
            {
                // It runs down in streaks that get thinner.
                PropMesh m = d.Into;
                for (int i = 0; i < 7; i++)
                {
                    float x = (i - 3) * 0.11f + d.Dice.Between(-0.04f, 0.04f), wide = d.Dice.Between(0.05f, 0.11f), top = 1.4f - Mathf.Abs(i - 3) * 0.06f - d.Dice.Between(0f, 0.22f), low = d.Dice.Between(0.02f, 0.75f), middle = Mathf.Lerp(top, low, 0.35f);
                    m.Paint(Mix(w.Colors.Wall, wet, d.Dice.Between(0.35f, 0.75f)), Glossy);
                    Flat(m, new[] { new Vector2(x - wide * 0.5f, top), new Vector2(x + wide * 0.6f, top - 0.05f), new Vector2(x + wide, middle), new Vector2(x + wide * 0.3f, low), new Vector2(x - wide * 0.2f, low + 0.03f), new Vector2(x - wide, middle + 0.04f) }, 0.0035f + i * 0.0004f);
                }
            }, p => { p.Bottom = 0.2f; p.Highest = 2.6f; p.Chance = chance; p.Weight = chance; p.Corridors = true; });
        }

        // ------------------------------------------------------------------ a fortress

        private static void FortressWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = k.Stone, dark = Mix(k.Stone, k.DarkStone, 0.55f);
            w.Bay = 4.6f;
            w.BandInCorridors = true;
            w.Add(WallPart.Foot, "Sloping Foot", 2, d =>
            {
                float middle = d.Variant == 0 ? 0f : -0.16f;
                Moulding(d, w.Cell, dark, Matte, 0.14f, 0f, 0.14f, 0.1f, 0.04f, 0.62f, 0f, 0.66f);
                // Its joints.
                d.Into.Paint(Dark(dark, 0.72f));
                for (int i = 0; i < 2; i++)
                {
                    float x = middle + (i - 0.5f) * w.Cell * 0.5f;
                    d.Into.Quad(V(x - 0.008f, 0f, 0.144f), V(x + 0.008f, 0f, 0.144f), V(x + 0.008f, 0.1f, 0.144f), V(x - 0.008f, 0.1f, 0.144f), Vector3.forward);
                    d.Into.Quad(V(x - 0.008f, 0.1f, 0.144f), V(x + 0.008f, 0.1f, 0.144f), V(x + 0.008f, 0.6f, 0.047f), V(x - 0.008f, 0.6f, 0.047f), V(0f, 0.2f, 1f));
                }
            });
            w.Add(WallPart.Band, "Course Of Stone", 1, d => Moulding(d, w.Cell, stone, Matte, 0f, 0f, 0.075f, 0.05f, 0.075f, 0.18f, 0f, 0.24f));
            w.Add(WallPart.Top, "Corbel Table", 1, d =>
            {
                Moulding(d, w.Cell, stone, Matte, 0f, -0.2f, 0.17f, -0.2f, 0.17f, 0f);
                for (int i = 0; i < 3; i++)
                {
                    float x = (i - 1) * w.Cell / 3f;
                    PropMesh m = d.Into.Paint(d.Vary(dark, 0.08f));
                    m.Quad(V(x - 0.085f, -0.5f, 0f), V(x + 0.085f, -0.5f, 0f), V(x + 0.085f, -0.32f, 0.14f), V(x - 0.085f, -0.32f, 0.14f), V(0f, -0.5f, 1f));
                    m.Quad(V(x - 0.085f, -0.32f, 0.14f), V(x + 0.085f, -0.32f, 0.14f), V(x + 0.085f, -0.2f, 0.14f), V(x - 0.085f, -0.2f, 0.14f), Vector3.forward);
                    for (int s = -1; s <= 1; s += 2)
                        m.Quad(V(x + s * 0.085f, -0.5f, 0f), V(x + s * 0.085f, -0.32f, 0.14f), V(x + s * 0.085f, -0.2f, 0.14f), V(x + s * 0.085f, -0.2f, 0f), V(s, 0f, 0f));
                }
            });
            const float tall = 5f;
            w.Add(WallPart.HalfColumn, "Buttress", 1, tall, 2.4f, 3.9f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Pier(m, 0.03f, 0.76f, 0.32f, 0f, 0.76f, 0.32f, 0.5f, 0.66f, 0.26f, 0.62f);
                m.Paint(k.Wall, OfWall);
                Pier(m, 0.03f, 0.62f, 0.24f, 0.6f, 0.62f, 0.24f, 1.95f);
                m.Paint(stone);
                Pier(m, 0.03f, 0.68f, 0.27f, 1.95f, 0.68f, 0.27f, 2.02f, 0.5f, 0.16f, 2.3f);
                m.Paint(k.Wall, OfWall);
                Pier(m, 0.03f, 0.5f, 0.16f, 2.28f, 0.5f, 0.16f, tall - 0.56f);
                m.Paint(stone);
                Pier(m, 0.03f, 0.5f, 0.16f, tall - 0.58f, 0.6f, 0.24f, tall - 0.3f, 0.6f, 0.24f, tall);
            });
            w.Add(WallPart.Corner, "Quoins", 1, tall, 0f, tall, d =>
            {
                float y = 0f;
                for (int i = 0; y < tall - 0.01f; i++)
                {
                    bool foot = i == 0;
                    float high = foot ? 0.62f : (tall - 0.62f) / 8f, reach = i % 2 == 0 ? 0.36f : 0.2f, out0 = foot ? 0.17f : 0.09f;
                    d.Into.Paint(d.Vary(foot ? dark : stone, 0.08f));
                    Edge(d.Into, 0.012f, reach, out0, y + (foot ? 0f : 0.008f), reach, foot ? 0.1f : 0.09f, y + high - 0.012f, reach - 0.02f, 0.07f, y + high);
                    y += high;
                }
            });
            w.Add(WallPart.Pillar, "Strong Pillar", 1, tall, 0.9f, 4f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark).Turn(Vector3.zero, 4, 0.98f, 0f, 0.98f, 0.2f, 0.76f, 0.62f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 4, 0.7f, 0.6f, 0.7f, tall - 0.7f);
                m.Paint(stone).Turn(Vector3.zero, 4, 0.74f, tall - 0.76f, 0.74f, tall - 0.66f, 0.7f, tall - 0.64f, 0.98f, tall - 0.3f, 0.98f, tall);
                m.Paint(k.Iron, Metal);
                foreach (float y in new[] { 0.74f, tall - 0.86f })
                    m.Turn(V(0f, y, 0f), 4, 0.72f, 0f, 0.74f, 0.01f, 0.74f, 0.09f, 0.72f, 0.1f);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, dark);
                Casing(d, o, 0.14f, 0.1f, 0f, stone, Matte, 0.62f, dark);
                OnFaces(d, o, m =>
                {
                    // Stones left and right, wedge-shaped ones across.
                    for (int s = -1; s <= 1; s += 2)
                        for (int i = 0; i < 4; i++)
                        {
                            float y = 0.68f + i * (o.Gap - 0.68f) / 4f, x0 = o.Half + 0.1f, x1 = o.Half + (i % 2 == 0 ? 0.42f : 0.27f);
                            m.Paint(d.Vary(stone, 0.08f));
                            Raised(m, s > 0 ? Rect.MinMaxRect(x0, y + 0.01f, x1, y + (o.Gap - 0.68f) / 4f - 0.01f) : Rect.MinMaxRect(-x1, y + 0.01f, -x0, y + (o.Gap - 0.68f) / 4f - 0.01f), 0f, 0.09f, 0.015f);
                        }
                    int wedges = o.Wide ? 9 : 5;
                    float half = o.Half + 0.14f, low = o.Gap - 0.03f, high = o.Gap + 0.4f;
                    for (int i = 0; i < wedges; i++)
                    {
                        float a = Mathf.Lerp(-half, half, i / (float)wedges) + 0.006f, b = Mathf.Lerp(-half, half, (i + 1f) / wedges) - 0.006f;
                        m.Paint(d.Vary(i == wedges / 2 ? k.PaleStone : stone, 0.08f));
                        Raised(m, new[] { new Vector2(a, low), new Vector2(a * 1.12f, high), new Vector2(b * 1.12f, high), new Vector2(b, low) }, -0.02f, i == wedges / 2 ? 0.15f : 0.115f, 0.015f);
                    }
                    m.Paint(dark).Quad(V(-o.Half, low, -0.07f), V(o.Half, low, -0.07f), V(o.Half, low, 0.1f), V(-o.Half, low, 0.1f), Vector3.down);
                });
            });
            w.Add(WallPart.Beam, "Heavy Beam", 2, d =>
            {
                d.Into.Paint(d.Vary(k.Wood, 0.1f));
                BeamOf(d.Into, 0.36f, 0.4f, 0.04f);
            });
            w.Feature("Arrow Slit", WallSpot.Bays, 1, new[] { 1.5f, 2.2f }, d => ArrowSlit(d, d.Size, stone, dark), p => { p.Bottom = w.BandHeight + 0.55f; p.Weight = 2f; p.Chance = 0.85f; p.Tallest = 2.6f; });
            w.Feature("Shield And Swords", WallSpot.Bays, 3, new[] { 1.3f }, d =>
            {
                for (int s = -1; s <= 1; s += 2)
                    Sword(d, V(-s * 0.4f, 0.24f, 0.05f), V(0f, 0f, -s * 42f), 1.15f);
                Shield(d, V(0f, 0.62f, 0.1f), default, 0.78f, 0, d.Variant == 0 ? k.Cloth : d.Variant == 1 ? k.OtherCloth : k.DarkCloth, d.Variant == 0 ? 4 : d.Variant == 1 ? 5 : 1);
            }, p => { p.Bottom = w.BandHeight + 0.5f; p.Weight = 1.2f; p.Chance = 0.85f; });
            w.Feature("Coat Of Arms", WallSpot.OverDoors, 2, new[] { 1.05f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(stone);
                Raised(m, Rect.MinMaxRect(-0.5f, 0f, 0.5f, 1.05f), 0f, 0.07f, 0.025f);
                m.Paint(dark);
                Raised(m, Rect.MinMaxRect(-0.42f, 0.08f, 0.42f, 0.97f), 0.07f, 0.074f, 0f);
                Shield(d, V(0f, 0.52f, 0.1f), default, 0.72f, 0, d.Variant == 0 ? k.Cloth : k.OtherCloth, d.Variant == 0 ? 4 : 5);
            }, p => { p.Bottom = w.BandHeight + 0.45f; p.Chance = 0.85f; p.Above = 0.25f; });
            Cracks(w, 0.02f);
            Bricks(w, 0.012f, Dark(k.Stone, 0.85f));
        }

        /// <summary>A slit to shoot through, in a splay of stone, daylight behind it.</summary>
        private static void ArrowSlit(PropDesign d, float height, Color stone, Color dark)
        {
            PropMesh m = d.Into;
            const float half = 0.34f, slit = 0.045f;
            float low = 0.16f, high = height - 0.16f, cross = Mathf.Lerp(low, high, 0.6f);
            m.Paint(stone);
            Vector2[] inner = { new Vector2(-half, low), new Vector2(-half, high), new Vector2(half, high), new Vector2(half, low) };
            Vector2[] outer = { new Vector2(-half - 0.13f, 0f), new Vector2(-half - 0.13f, height), new Vector2(half + 0.13f, height), new Vector2(half + 0.13f, 0f) };
            Framed(m, inner, outer, 0f, 0.1f, 0f, true);
            // The splay: its sides go back to the slit.
            m.Paint(dark);
            Flat(m, new Rect(-half, low, half * 2f, high - low), 0.004f);
            m.Paint(Dark(stone, 0.86f));
            for (int s = -1; s <= 1; s += 2)
                m.Quad(V(s * half, low, 0.07f), V(s * half, high, 0.07f), V(s * slit * 1.8f, high - 0.16f, 0.008f), V(s * slit * 1.8f, low + 0.16f, 0.008f), Vector3.forward);
            m.Shine(new Color(0.72f, 0.82f, 0.95f), 1.4f);
            Flat(m, Rect.MinMaxRect(-slit, low + 0.18f, slit, high - 0.18f), 0.014f);
            Flat(m, Rect.MinMaxRect(-slit * 3.4f, cross - slit, slit * 3.4f, cross + slit), 0.0145f);
        }

        // ------------------------------------------------------------------ a labyrinth

        private static void LabyrinthWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = k.Stone, pale = Mix(k.PaleStone, new Color(0.9f, 0.85f, 0.72f), 0.5f), red = new Color(0.5f, 0.13f, 0.08f), blue = Mix(k.OtherCloth, new Color(0.1f, 0.25f, 0.4f), 0.4f), ochre = k.Cloth, black = new Color(0.1f, 0.09f, 0.1f);
            w.Bay = 4.2f;
            w.CorridorBay = 7.5f;
            w.Add(WallPart.Foot, "Stepped Foot", 1, d =>
            {
                Moulding(d, w.Cell, Mix(stone, k.DarkStone, 0.4f), Matte, 0.1f, 0f, 0.1f, 0.12f, 0.05f, 0.12f, 0.05f, 0.27f, 0f, 0.27f);
                d.Into.Paint(red);
                Flat(d.Into, Rect.MinMaxRect(-w.Cell * 0.5f, 0.29f, w.Cell * 0.5f, 0.36f), 0.004f);
            });
            w.Add(WallPart.Band, "Meander", 1, d =>
            {
                Moulding(d, w.Cell, pale, Matte, 0f, 0f, 0.035f, 0.01f, 0.035f, 0.42f, 0f, 0.43f);
                Meander(d.Into.Paint(red), w.Cell, 3, 0.07f, 0.28f, 0.04f, 0.04f);
                d.Into.Paint(blue);
                Flat(d.Into, Rect.MinMaxRect(-w.Cell * 0.5f, 0.375f, w.Cell * 0.5f, 0.41f), 0.039f);
                Flat(d.Into, Rect.MinMaxRect(-w.Cell * 0.5f, 0.02f, w.Cell * 0.5f, 0.05f), 0.039f);
            });
            w.Add(WallPart.Top, "Beam Ends", 1, d =>
            {
                // The ends of the round beams of the ceiling, painted, between two boards.
                Moulding(d, w.Cell, red, Matte, 0f, -0.36f, 0.04f, -0.34f, 0.04f, -0.08f, 0.08f, -0.08f, 0.08f, 0f);
                for (int i = 0; i < 5; i++)
                {
                    var at = new Vector2((i - 2f) * w.Cell / 5f, -0.19f);
                    d.Into.Paint(i % 2 == 0 ? pale : ochre);
                    Flat(d.Into, Regular(6, 0.095f, 0f, at), 0.0445f);
                }
            });
            const float tall = 4f;
            void Column(PropMesh m, Action<float[]> turned)
            {
                m.Paint(stone);
                turned(new[] { 0.2f, 0f, 0.2f, 0.14f, 0.15f, 0.18f });
                m.Paint(red);
                turned(new[] { 0.125f, 0.16f, 0.165f, tall - 0.52f });
                m.Paint(pale);
                turned(new[] { 0.175f, tall - 0.54f, 0.19f, tall - 0.5f, 0.175f, tall - 0.46f });
                m.Paint(black);
                turned(new[] { 0.165f, tall - 0.46f, 0.265f, tall - 0.34f, 0.265f, tall - 0.27f, 0.2f, tall - 0.2f });
            }
            w.Add(WallPart.HalfColumn, "Red Half Column", 1, tall, 0.4f, 3.2f, d =>
            {
                Column(d.Into, turned => HalfTurn(d.Into, Vector3.zero, 6, 0.8f, turned));
                d.Into.Paint(blue);
                Pier(d.Into, 0.01f, 0.56f, 0.24f, tall - 0.2f, 0.56f, 0.24f, tall);
            });
            w.Add(WallPart.Corner, "Painted Corner", 1, tall, 0.5f, 3.4f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(Mix(stone, k.DarkStone, 0.4f));
                Edge(m, 0.02f, 0.15f, 0.12f, 0f, 0.15f, 0.12f, 0.27f, 0.12f, 0.06f, 0.3f);
                m.Paint(ochre);
                Edge(m, 0.03f, 0.1f, 0.05f, 0.28f, 0.1f, 0.05f, tall - 0.36f);
                m.Paint(blue);
                Edge(m, 0.02f, 0.12f, 0.095f, tall - 0.4f, 0.12f, 0.095f, tall);
            });
            w.Add(WallPart.Pillar, "Red Column", 1, tall, 0.4f, 3.2f, d =>
            {
                Column(d.Into, turned =>
                {
                    for (int i = 0; i < turned.Length; i += 2)
                        turned[i] *= 2.1f;
                    d.Into.Turn(Vector3.zero, 9, turned);
                });
                d.Into.Paint(blue).Turn(Vector3.zero, 4, 0.84f, tall - 0.2f, 0.84f, tall);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, red);
                Casing(d, o, 0.24f, 0.08f, 0.2f, pale, Matte, 0.3f, stone);
                OnFaces(d, o, m =>
                {
                    // Painted lines and rosettes on the stone.
                    m.Paint(red);
                    for (int s = -1; s <= 1; s += 2)
                        Flat(m, s < 0 ? Rect.MinMaxRect(-o.Half - 0.17f, 0.4f, -o.Half - 0.09f, o.Gap - 0.02f) : Rect.MinMaxRect(o.Half + 0.09f, 0.4f, o.Half + 0.17f, o.Gap - 0.02f), 0.084f);
                    int count = o.Wide ? 7 : 3;
                    for (int i = 0; i < count; i++)
                    {
                        var at = new Vector2(Mathf.Lerp(-o.Half, o.Half, (i + 0.5f) / count), o.Gap + 0.085f);
                        m.Paint(i % 2 == 0 ? red : blue);
                        Flat(m, Regular(8, 0.07f, 22.5f, at), 0.096f);
                        m.Paint(pale);
                        Flat(m, Regular(5, 0.026f, 0f, at), 0.1f);
                    }
                });
            });
            w.Add(WallPart.Beam, "Painted Beam", 1, d =>
            {
                d.Into.Paint(red);
                BeamOf(d.Into, 0.3f, 0.3f, 0.02f);
                d.Into.Paint(ochre);
                for (int s = -1; s <= 1; s += 2)
                    d.Into.Quad(V(-0.5f, -0.19f, s * 0.153f), V(0.5f, -0.19f, s * 0.153f), V(0.5f, -0.1f, s * 0.153f), V(-0.5f, -0.1f, s * 0.153f), V(0f, 0f, s));
            });
            w.Feature("Bull Horns", WallSpot.OverDoors, 1, new[] { 0.72f }, d =>
            {
                PropMesh m = d.Into;
                m.Push(Vector3.zero, default, 0.86f);
                m.Paint(pale);
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector2[] at = { new Vector2(s * 0.1f, 0f), new Vector2(s * 0.52f, 0f), new Vector2(s * 0.56f, 0.3f), new Vector2(s * 0.62f, 0.72f), new Vector2(s * 0.4f, 0.3f), new Vector2(s * 0.24f, 0.17f) };
                    Raised(m, new[] { at[0], at[1], at[2], at[4], at[5] }, 0f, 0.13f, 0.02f);
                    Raised(m, new[] { at[4], at[2], at[3] }, 0f, 0.13f, 0.02f);
                }
                Raised(m, Rect.MinMaxRect(-0.12f, 0f, 0.12f, 0.16f), 0f, 0.128f, 0.012f);
                m.Pop();
            }, p => { p.Bottom = w.BandHeight + 0.43f; p.Chance = 0.8f; p.Above = 0.38f; });
            // (These hang before the painted band: the rooms are too low for more.)
            w.Feature("Double Axe", WallSpot.Bays, 1, new[] { 0.95f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(red);
                Raised(m, Regular(12, 0.46f, 15f, new Vector2(0f, 0.475f)), 0f, 0.05f, 0f);
                m.Paint(pale);
                Framed(m, Moved(Regular(12, 0.44f, 15f), 0f, 0.475f), Moved(Regular(12, 0.5f, 15f), 0f, 0.475f), 0f, 0.08f, 0.05f, true);
                m.Paint(k.Brass, Metal);
                Bar(m, V(0f, 0.1f, 0.07f), V(0f, 0.86f, 0.07f), 0.04f);
                for (int s = -1; s <= 1; s += 2)
                    Raised(m, new[] { new Vector2(s * 0.02f, 0.5f), new Vector2(s * 0.02f, 0.66f), new Vector2(s * 0.27f, 0.79f), new Vector2(s * 0.32f, 0.58f), new Vector2(s * 0.27f, 0.37f) }, 0.05f, 0.085f, 0.02f);
            }, p => { p.Bottom = w.BandHeight + 0.1f; p.Weight = 1f; p.Chance = 0.6f; p.Above = 0.38f; });
            w.Feature("Bull's Head", WallSpot.Bays, 1, new[] { 0.95f }, d => BullsHead(d, black, k.Gold), p => { p.Bottom = w.BandHeight + 0.1f; p.Weight = 1f; p.Chance = 0.6f; p.Above = 0.38f; });
            // What people drew who were lost here.
            w.Feature("Chalk Marks", WallSpot.Anywhere, 5, new[] { 0.5f }, d =>
            {
                PropMesh m = d.Into.Paint(new Color(0.86f, 0.85f, 0.8f));
                float S(float v) => v + d.Dice.Between(-0.02f, 0.02f);
                void Line(float ax, float ay, float bx, float by) => Stroke(m, new Vector2(S(ax), S(ay)), new Vector2(S(bx), S(by)), 0.022f, 0.004f, 0.016f);
                switch (d.Variant)
                {
                    case 0: Line(-0.22f, 0.25f, 0.22f, 0.25f); Line(0.22f, 0.25f, 0.08f, 0.38f); Line(0.22f, 0.25f, 0.08f, 0.12f); break;
                    case 1: Line(-0.16f, 0.08f, 0.16f, 0.42f); Line(-0.16f, 0.42f, 0.16f, 0.08f); break;
                    case 2: for (int i = 0; i < 4; i++) Line(-0.18f + i * 0.1f, 0.1f, -0.18f + i * 0.1f, 0.4f); Line(-0.24f, 0.14f, 0.2f, 0.36f); break;
                    case 3: Line(-0.22f, 0.25f, 0.22f, 0.25f); Line(-0.22f, 0.25f, -0.08f, 0.38f); Line(-0.22f, 0.25f, -0.08f, 0.12f); break;
                    default: for (int i = 0; i < 9; i++) { float a = i * 1.1f, b = a + 1.1f, r = 0.03f + i * 0.02f, q = r + 0.02f; Line(Mathf.Cos(a) * r, 0.25f + Mathf.Sin(a) * r, Mathf.Cos(b) * q, 0.25f + Mathf.Sin(b) * q); } break;
                }
            }, p => { p.Bottom = 1f; p.Highest = 1.5f; p.Chance = 0.02f; p.Weight = 0.02f; p.Corridors = true; });
            Cracks(w, 0.02f);
        }

        /// <summary>A key pattern along a wall, <paramref name="times"/> times, between two heights.</summary>
        private static void Meander(PropMesh m, float width, int times, float low, float high, float line, float z)
        {
            float each = width / times, tall = high - low;
            Flat(m, Rect.MinMaxRect(-width * 0.5f, low, width * 0.5f, low + line), z);
            for (int i = 0; i < times; i++)
            {
                float x = -width * 0.5f + i * each;
                void R(float x0, float y0, float x1, float y1) => Flat(m, Rect.MinMaxRect(x + x0 * each, low + y0 * tall, x + x1 * each, low + y1 * tall), z);
                float t = line / tall, u = line / each;
                R(0f, t, u, 1f);
                R(u, 1f - t, 0.74f + u, 1f);
                R(0.74f, 0.4f, 0.74f + u, 1f - t);
                R(0.32f, 0.4f, 0.74f, 0.4f + t);
            }
        }

        private static void BullsHead(PropDesign d, Color hide, Color gold)
        {
            PropMesh m = d.Into;
            m.Paint(hide, Glossy);
            Raised(m, new[] { new Vector2(-0.2f, 0.62f), new Vector2(0.2f, 0.62f), new Vector2(0.17f, 0.4f), new Vector2(0.1f, 0.06f), new Vector2(-0.1f, 0.06f), new Vector2(-0.17f, 0.4f) }, 0f, 0.17f, 0.05f);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(hide, Glossy);
                Raised(m, new[] { new Vector2(s * 0.19f, 0.6f), new Vector2(s * 0.36f, 0.56f), new Vector2(s * 0.3f, 0.47f), new Vector2(s * 0.18f, 0.5f) }, 0f, 0.08f, 0.015f);
                m.Paint(gold, Metal);
                m.Path(new[] { V(s * 0.13f, 0.6f, 0.08f), V(s * 0.34f, 0.68f, 0.09f), V(s * 0.4f, 0.8f, 0.1f), V(s * 0.33f, 0.93f, 0.12f) }, 0.042f, 0.006f, 5);
                Flat(m, Regular(5, 0.028f, 0f, new Vector2(s * 0.105f, 0.47f)), 0.174f);
                m.Paint(d.Colors.Soot);
                Flat(m, Regular(5, 0.017f, 0f, new Vector2(s * 0.045f, 0.13f)), 0.174f);
            }
            m.Paint(gold, Metal);
            Raised(m, Regular(8, 0.065f, 0f, new Vector2(0f, 0.53f)), 0.165f, 0.19f, 0.015f);
            Ring(m, V(0f, 0.06f, 0.15f), 0.06f, 0.014f, V(90f, 0f, 0f), 8);
        }

        // ------------------------------------------------------------------ a prison

        private static void PrisonWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = k.Stone, dark = Mix(k.Stone, k.DarkStone, 0.6f);
            w.Bay = 4.4f;
            w.Add(WallPart.Foot, "Rough Blocks", 3, d => Blocks(d, w.Cell, 2, 0.42f, 0.08f, dark, 0.035f, 0.02f));
            w.Add(WallPart.Band, "Iron Band", 1, d =>
            {
                Moulding(d, w.Cell, k.Iron, Metal, 0f, 0f, 0.02f, 0.004f, 0.02f, 0.13f, 0f, 0.134f);
                d.Into.Paint(Light(k.Iron, 0.18f), Metal);
                for (int i = 0; i < 3; i++)
                    Stud(d.Into, new Vector2((i - 1) * w.Cell / 3f, 0.067f), 0.02f, 0.035f, 0.022f);
            });
            w.Add(WallPart.Top, "Ledge", 1, d => Moulding(d, w.Cell, stone, Matte, 0f, -0.18f, 0.1f, -0.1f, 0.1f, 0f));
            const float tall = 4f;
            w.Add(WallPart.HalfColumn, "Iron-Bound Pier", 5, tall, 2.3f, 3.4f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Pier(m, 0.03f, 0.56f, 0.24f, 0f, 0.56f, 0.24f, 0.42f, 0.46f, 0.18f, 0.48f);
                m.Paint(k.Wall, OfWall);
                Pier(m, 0.03f, 0.44f, 0.17f, 0.46f, 0.44f, 0.17f, tall - 0.24f);
                m.Paint(stone);
                Pier(m, 0.02f, 0.44f, 0.17f, tall - 0.26f, 0.54f, 0.22f, tall - 0.16f, 0.54f, 0.22f, tall);
                m.Paint(k.Iron, Metal);
                foreach (float y in new[] { 0.62f, 2.1f })
                    Pier(m, 0.03f, 0.45f, 0.175f, y, 0.47f, 0.187f, y + 0.005f, 0.47f, 0.187f, y + 0.08f, 0.45f, 0.175f, y + 0.085f);
                if (d.Variant != 4)
                    return;
                // Somebody was chained here.
                Ring(m, V(0f, 2.09f, 0.2f), 0.05f, 0.014f, V(90f, 0f, 0f), 7);
                for (int s = -1; s <= 1; s += 2)
                {
                    HangingChain(m, V(0f, 2.04f, 0.2f), V(s * 0.17f, 1.4f, 0.2f), 0.02f, 0.045f, 2);
                    Ring(m, V(s * 0.17f, 1.34f, 0.2f), 0.045f, 0.018f, V(90f, 0f, 0f), 6);
                }
            });
            w.Add(WallPart.Corner, "Corner Iron", 1, tall, 0.6f, 3.5f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Edge(m, 0.03f, 0.16f, 0.11f, 0f, 0.16f, 0.11f, 0.42f, 0.1f, 0.05f, 0.46f);
                m.Paint(k.Iron, Metal);
                Edge(m, 0.012f, 0.12f, 0.03f, 0.44f, 0.12f, 0.03f, tall - 0.18f);
                m.Paint(stone);
                Edge(m, 0.03f, 0.1f, 0.05f, tall - 0.2f, 0.15f, 0.12f, tall - 0.1f, 0.15f, 0.12f, tall);
            });
            w.Add(WallPart.Pillar, "Iron-Bound Pillar", 1, tall, 0.6f, 3.2f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark).Turn(Vector3.zero, 4, 0.8f, 0f, 0.8f, 0.42f, 0.68f, 0.5f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 4, 0.63f, 0.46f, 0.63f, tall - 0.2f);
                m.Paint(stone).Turn(Vector3.zero, 4, 0.63f, tall - 0.26f, 0.8f, tall - 0.14f, 0.8f, tall);
                m.Paint(k.Iron, Metal);
                foreach (float y in new[] { 0.6f, tall - 0.42f })
                    m.Turn(V(0f, y, 0f), 4, 0.64f, 0f, 0.66f, 0.01f, 0.66f, 0.1f, 0.64f, 0.11f);
                for (int i = 0; i < 4; i++)
                    Ring(m, Round(i * 90f, 0.475f, 0.56f), 0.06f, 0.016f, V(90f, i * 90f, 0f), 7);
            });
            Frames(w, (d, o) =>
            {
                // An iron frame, a grate over the door.
                PropMesh m = d.Into;
                Jambs(d, o, k.Iron, Metal, 0.3f);
                m.Paint(k.Soot);
                for (int f = -1; f <= 1; f += 2)
                    m.Quad(V(-o.Open + 0.1f, o.Door + 0.09f, f * 0.153f), V(o.Open - 0.1f, o.Door + 0.09f, f * 0.153f), V(o.Open - 0.1f, o.Gap - 0.07f, f * 0.153f), V(-o.Open + 0.1f, o.Gap - 0.07f, f * 0.153f), V(0f, 0f, f));
                Casing(d, o, 0.18f, 0.08f, 0.16f, stone, Matte, 0.42f, dark);
                for (int i = 0; i < 2; i++)
                {
                    m.Push(Vector3.zero, V(0f, i * 180f, 0f));
                    m.Paint(Light(k.Iron, 0.12f), Metal);
                    int bars = o.Wide ? 11 : 5;
                    for (int b = 0; b < bars; b++)
                    {
                        float x = Mathf.Lerp(-o.Open + 0.1f, o.Open - 0.1f, (b + 0.5f) / bars);
                        Bar(m, V(x, o.Door + 0.08f, 0.16f), V(x, o.Gap - 0.06f, 0.16f), 0.024f);
                    }
                    for (int s = -1; s <= 1; s += 2)
                        for (int r = 0; r < 4; r++)
                            Stud(m, new Vector2(s * (o.Open + o.Half) * 0.5f, 0.5f + r * (o.Door - 0.7f) / 3f), 0.15f, 0.035f, 0.02f);
                    m.Pop();
                }
            });
            w.Add(WallPart.Beam, "Rough Beam", 2, d =>
            {
                d.Into.Paint(d.Vary(k.DarkWood, 0.12f));
                BeamOf(d.Into, 0.26f, 0.28f, 0.03f);
            });
            w.Feature("Cell Window", WallSpot.Bays, 1, new[] { 0.8f, 1.2f }, d => BarredWindow(d, 0.38f, d.Size, dark, new Color(0.45f, 0.6f, 0.85f), 0.85f, 4), p =>
            {
                p.Bottom = w.BandHeight + 0.34f;
                p.Weight = 2f;
                p.Chance = 0.8f;
                p.Above = 0.25f;
            });
            w.Feature("Cell Number", WallSpot.OverDoors, 6, new[] { 0.42f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(k.Iron, Metal);
                Raised(m, Rect.MinMaxRect(-0.36f, 0f, 0.36f, 0.42f), 0f, 0.035f, 0.012f);
                m.Paint(k.PaleStone);
                // (Who stands before a wall has its x axis to the left.)
                string number = new[] { "I", "II", "III", "IV", "V", "VII" }[d.Variant];
                float x = (number.Length - 1) * 0.06f;
                foreach (char letter in number)
                {
                    if (letter == 'I')
                        Stroke(m, new Vector2(x, 0.09f), new Vector2(x, 0.33f), 0.034f, 0.041f);
                    else
                    {
                        Stroke(m, new Vector2(x - 0.065f, 0.33f), new Vector2(x, 0.09f), 0.034f, 0.041f);
                        Stroke(m, new Vector2(x + 0.065f, 0.33f), new Vector2(x, 0.09f), 0.034f, 0.042f);
                    }
                    x -= 0.12f;
                }
            }, p => { p.Bottom = w.BandHeight + 0.3f; p.Chance = 0.75f; p.Above = 0.2f; });
            // Days, counted.
            w.Feature("Tally Marks", WallSpot.Anywhere, 4, new[] { 0.6f }, d =>
            {
                PropMesh m = d.Into.Paint(Light(k.Wall, 0.42f));
                int rows = 1 + d.Variant % 3, each = d.Dice.Between(2, 3);
                for (int r = 0; r < rows; r++)
                    for (int g = 0; g < each; g++)
                    {
                        float x = (g - each * 0.5f) * 0.34f, y = 0.42f - r * 0.2f;
                        int marks = r == rows - 1 && g == each - 1 ? d.Dice.Between(1, 4) : 5;
                        for (int i = 0; i < marks; i++)
                            if (i < 4)
                                Stroke(m, new Vector2(x + i * 0.055f, y + d.Dice.Between(-0.01f, 0.01f)), new Vector2(x + i * 0.055f + d.Dice.Between(-0.012f, 0.012f), y + 0.15f), 0.011f, 0.004f);
                            else
                                Stroke(m, new Vector2(x - 0.03f, y + 0.03f), new Vector2(x + 0.2f, y + 0.12f), 0.011f, 0.0045f);
                    }
            }, p => { p.Bottom = 0.7f; p.Highest = 1.3f; p.Chance = 0.03f; p.Weight = 0.03f; p.Corridors = true; });
            Cracks(w, 0.02f);
            Damp(w, 0.03f);
        }
    }
}
