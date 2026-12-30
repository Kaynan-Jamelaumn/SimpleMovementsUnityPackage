using UnityEngine;

namespace ProceduralDungeon
{
    // Mosaics on the floors of halls, arches that lead nowhere, and what fell from the sky.
    public static partial class PropModels
    {
        private static void Wonders()
        {
            Add(DungeonPrimitive.FloorMosaic, "Floor Mosaic", "Floors and Walls", 6, Covers(3f, 3f), FloorMosaic);
            Add(DungeonPrimitive.BrokenArch, "Broken Arch", "Ruins", 4, Stands(3f, 1.5f, 3.3f), BrokenArch);
            Add(DungeonPrimitive.Meteorite, "Fallen Star", "Beyond the Stars", 3, Stands(1.9f, 1.8f, 1.3f), Meteorite);
            Add(DungeonPrimitive.FloatingSteps, "Steps to Nowhere", "Beyond the Stars", 4, Stands(1.5f, 2.7f, 2.9f), FloatingSteps);
        }

        // ------------------------------------------------------------------ mosaics

        /// <summary>One flat stone of a mosaic: a piece of a ring between two radii and two angles.</summary>
        private static void MosaicPiece(PropDesign d, float inner, float outer, float from, float to, float y, Color color, float joint = 0.012f)
        {
            // (Old floors: here and there a stone is missing.)
            if (d.Dice.Chance(0.05f))
                return;
            float a = joint / Mathf.Max(0.1f, outer) * Mathf.Rad2Deg * 0.5f, b = joint / Mathf.Max(0.1f, inner) * Mathf.Rad2Deg * 0.5f;
            inner += joint * 0.5f;
            outer -= joint * 0.5f;
            d.Into.Paint(d.Vary(color, 0.13f));
            if (inner < 0.03f)
                d.Into.Polygon(new[] { Round((from + to) * 0.5f, 0.01f, y), Round(from + a, outer, y), Round(to - a, outer, y) }, Vector3.up);
            else
                d.Into.Polygon(new[] { Round(from + b, inner, y), Round(from + a, outer, y), Round(to - a, outer, y), Round(to - b, inner, y) }, Vector3.up);
        }

        private static void MosaicRing(PropDesign d, float inner, float outer, int pieces, float y, params Color[] colors)
        {
            for (int i = 0; i < pieces; i++)
                MosaicPiece(d, inner, outer, i * 360f / pieces, (i + 1) * 360f / pieces, y, colors[i % colors.Length]);
        }

        /// <summary>A long point from the middle outwards, one half light and one dark, as on a compass.</summary>
        private static void MosaicPoint(PropDesign d, float angle, float length, float wide, float y, Color light, Color dark)
        {
            Vector3 tip = Round(angle, length, y), foot = V(0f, y, 0f);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 side = Round(angle + s * 28f, wide, y);
                d.Into.Paint(d.Vary(s < 0 ? light : dark, 0.08f)).Triangle(foot, s < 0 ? side : tip, s < 0 ? tip : side);
            }
        }

        private static void FloorMosaic(PropDesign d)
        {
            const float y0 = 0.006f, y1 = 0.011f, y2 = 0.016f;
            PropMesh m = d.Into;
            Color pale = d.Colors.PaleStone, dark = d.Colors.DarkStone, red = Mix(d.Colors.Cloth, d.Colors.Clay, 0.45f), blue = Mix(d.Colors.OtherCloth, d.Colors.Glaze, 0.5f),
                gold = Mix(d.Colors.Trim, d.Colors.Clay, 0.2f), black = Mix(d.Colors.Soot, dark, 0.35f);
            if (d.Variant != 5)
            {
                // The bed the stones lie in, and a border of two rings.
                m.Paint(Dark(pale, 0.62f));
                Disc(m, V(0f, y0, 0f), 1.47f, 32);
                MosaicRing(d, 1.32f, 1.47f, 32, y1, dark, pale);
                MosaicRing(d, 1.22f, 1.32f, 40, y1, d.Variant == 2 ? blue : d.Variant == 3 ? gold : red);
            }
            switch (d.Variant)
            {
                case 0:   // a rose
                    for (int i = 0; i < 12; i++)
                    {
                        MosaicPiece(d, 0.86f, 1.22f, i * 30f, i * 30f + 30f, y1, i % 2 == 0 ? pale : blue);
                        m.Paint(d.Vary(i % 2 == 0 ? red : gold, 0.1f));
                        Vector3 at = Round(i * 30f + 15f, 0.62f, y2);
                        m.Polygon(new[] { Round(i * 30f + 15f, 0.3f, y2), at + Round(i * 30f - 75f, 0.13f), Round(i * 30f + 15f, 0.94f, y2), at + Round(i * 30f + 105f, 0.13f) }, Vector3.up);
                    }
                    MosaicRing(d, 0.34f, 0.86f, 12, y1, pale, Dark(pale, 0.86f));
                    MosaicRing(d, 0.17f, 0.34f, 12, y1, blue, gold);
                    MosaicRing(d, 0f, 0.17f, 6, y1, red);
                    break;
                case 1:   // the four winds
                    MosaicRing(d, 0.62f, 1.22f, 24, y1, pale, Dark(pale, 0.88f));
                    MosaicRing(d, 0f, 0.62f, 12, y1, Dark(pale, 0.8f), pale);
                    for (int i = 0; i < 4; i++)
                        MosaicPoint(d, i * 90f + 45f, 0.82f, 0.24f, y2, gold, Dark(gold, 0.6f));
                    for (int i = 0; i < 4; i++)
                        MosaicPoint(d, i * 90f, 1.18f, 0.26f, y2 + 0.005f, red, black);
                    m.Paint(gold);
                    Disc(m, V(0f, y2 + 0.01f, 0f), 0.1f, 10);
                    break;
                case 2:   // a whirl of the sea
                    MosaicRing(d, 1.02f, 1.22f, 28, y1, pale);
                    for (int arm = 0; arm < 14; arm++)
                        for (int k = 0; k < 6; k++)
                        {
                            float r0 = Mathf.Lerp(0.16f, 1.02f, k / 6f), r1 = Mathf.Lerp(0.16f, 1.02f, (k + 1) / 6f), turn = k * 15f;
                            MosaicPiece(d, r0, r1, arm * 360f / 14f + turn, (arm + 1) * 360f / 14f + turn, y1, arm % 2 == 0 ? blue : k % 2 == 0 ? pale : Light(blue, 0.45f));
                        }
                    MosaicRing(d, 0f, 0.16f, 7, y1, gold);
                    break;
                case 3:   // a sun
                    MosaicRing(d, 0.5f, 1.22f, 32, y1, Mix(blue, black, 0.25f), blue);
                    for (int i = 0; i < 16; i++)
                    {
                        float wave = i % 2 == 0 ? 1.12f : 0.86f;
                        m.Paint(d.Vary(i % 2 == 0 ? gold : red, 0.08f)).Polygon(new[] { Round(i * 22.5f - 9f, 0.46f, y2), Round(i * 22.5f, wave, y2), Round(i * 22.5f + 9f, 0.46f, y2) }, Vector3.up);
                    }
                    MosaicRing(d, 0.2f, 0.5f, 16, y1, gold, Light(gold, 0.25f));
                    MosaicRing(d, 0f, 0.2f, 8, y1, Light(gold, 0.4f));
                    break;
                case 4:   // a maze of rings with a way through each
                    m.Paint(d.Vary(pale, 0.05f));
                    Disc(m, V(0f, y1, 0f), 1.21f, 30);
                    for (int ring = 0; ring < 5; ring++)
                    {
                        float r = 0.26f + ring * 0.2f, gate = ring * 137.5f + 40f;
                        int n = 14 + ring * 4;
                        for (int i = 0; i < n; i++)
                        {
                            float a = gate + 26f / (r + 0.35f) + i * (360f - 44f / (r + 0.35f)) / n, b = a + (360f - 44f / (r + 0.35f)) / n;
                            MosaicPiece(d, r - 0.035f, r + 0.035f, a, b, y2, black, 0.004f);
                        }
                        // A wall across, beside the gate.
                        if (ring < 4)
                        {
                            Vector3 from = Round(gate, r + 0.02f, y2), to = Round(gate, r + 0.18f, y2);
                            m.Paint(black);
                            Line(m, from, to, 0.06f, 0.004f);
                        }
                    }
                    MosaicRing(d, 0f, 0.15f, 6, y2, red);
                    break;
                default:   // a square field of tiles
                    m.Paint(Dark(pale, 0.62f)).Polygon(new[] { V(-1.48f, y0, -1.48f), V(-1.48f, y0, 1.48f), V(1.48f, y0, 1.48f), V(1.48f, y0, -1.48f) }, Vector3.up);
                    const int side = 10;
                    const float tile = 2.92f / side;
                    for (int x = 0; x < side; x++)
                        for (int z = 0; z < side; z++)
                        {
                            if (d.Dice.Chance(0.06f))
                                continue;
                            int edge = Mathf.Min(Mathf.Min(x, z), Mathf.Min(side - 1 - x, side - 1 - z)), diamond = Mathf.Abs(2 * x - side + 1) + Mathf.Abs(2 * z - side + 1);
                            Color c = edge == 0 ? dark : edge == 1 ? ((x + z) % 2 == 0 ? red : pale) : diamond <= 4 ? gold : diamond <= 8 ? blue : (x + z) % 2 == 0 ? pale : Dark(pale, 0.8f);
                            float px = -1.46f + (x + 0.5f) * tile, pz = -1.46f + (z + 0.5f) * tile, h = tile * 0.5f - 0.008f;
                            m.Paint(d.Vary(c, 0.1f)).Polygon(new[] { V(px - h, y1, pz - h), V(px - h, y1, pz + h), V(px + h, y1, pz + h), V(px + h, y1, pz - h) }, Vector3.up);
                        }
                    break;
            }
        }

        // ------------------------------------------------------------------ an arch that leads nowhere

        private static void BrokenArch(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Variant == 1 ? d.Colors.PaleStone : d.Colors.Stone, 0.07f);
            const float half = 1.12f, thick = 0.4f, spring = 1.75f, radius = 1.12f;
            float left = d.Variant == 3 ? 0.92f : spring, right = d.Variant == 0 ? 1.18f : d.Variant == 2 ? 0.6f : spring;
            for (int s = -1; s <= 1; s += 2)
            {
                float high = s < 0 ? left : right;
                m.Paint(Dark(stone, 0.8f)).Block(V(s * half, 0.11f, 0f), V(0.72f, 0.22f, 0.74f), 0.035f);
                // The courses of the pillar, each a little out of line.
                int courses = Mathf.Max(1, Mathf.RoundToInt((high - 0.22f) / 0.3f));
                float each = (high - 0.22f) / courses;
                for (int i = 0; i < courses; i++)
                    m.Paint(d.Vary(stone, 0.1f)).Block(V(s * half + d.Dice.Between(-0.014f, 0.014f), 0.22f + (i + 0.5f) * each, d.Dice.Between(-0.014f, 0.014f)), V(0.46f, each - 0.012f, 0.48f), 0.02f, V(0f, d.Dice.Between(-2.4f, 2.4f), 0f));
                if (high >= spring)
                    m.Paint(Light(stone, 0.06f)).Block(V(s * half, spring + 0.06f, 0f), V(0.62f, 0.12f, 0.62f), 0.02f);
                else
                    for (int i = 0; i < 4; i++)
                        m.Paint(d.Vary(Light(stone, 0.05f), 0.06f)).Rock(V(s * half, high, 0f) + Round(i * 90f + 30f, 0.13f, 0.03f * i), V(0.26f, 0.16f + 0.05f * i, 0.24f), i + 5);
            }
            // The stones of the arch that still hold: from the left, from the right, or all the way over.
            const int Voussoirs = 11;
            int standLeft = left < spring ? 0 : d.Variant == 1 ? Voussoirs : d.Variant == 0 ? 7 : 4, standRight = right < spring || d.Variant == 1 ? 0 : 6;
            for (int i = 0; i < Voussoirs; i++)
            {
                if (i >= standLeft && Voussoirs - 1 - i >= standRight)
                    continue;
                float angle = 180f - (i + 0.5f) * 180f / Voussoirs, a = angle * Mathf.Deg2Rad;
                Vector3 at = V(Mathf.Cos(a) * radius, spring + 0.12f + Mathf.Sin(a) * radius * 0.98f, 0f);
                bool key = i == Voussoirs / 2;
                m.Paint(d.Vary(key ? Light(stone, 0.12f) : stone, 0.1f)).Block(at, V(key ? 0.5f : 0.4f, 0.31f, thick + (key ? 0.08f : 0f)), 0.02f, V(d.Dice.Between(-1.5f, 1.5f), 0f, angle));
            }
            if (d.Variant == 1)
            {   // whole: a sign on its keystone
                m.Paint(Mix(d.Colors.Trim, stone, 0.35f));
                Emblem(d, V(0f, spring + 0.12f + radius * 0.98f, thick * 0.5f + 0.045f), 0.24f, 2, 0.012f);
            }
            // What came down.
            for (int i = 0; i < (d.Variant == 1 ? 3 : 7); i++)
                m.Paint(d.Vary(stone, 0.12f)).Block(V(d.Dice.Between(-0.72f, 0.72f), 0.09f + 0.02f * (i % 3), d.Dice.Between(-0.32f, 0.32f)), V(0.34f, 0.2f, 0.26f) * d.Dice.Between(0.6f, 1f), 0.02f, V(d.Dice.Between(-16f, 16f), i * 52f, d.Dice.Between(-14f, 14f)));
            Stones(d, Vector3.zero, 0.8f, 9, 0.05f, 0.14f, stone);
            if (d.Variant != 1)
            {
                m.Paint(d.Colors.Moss).Rock(V(-half, left + 0.03f, 0.02f), V(0.44f, 0.09f, 0.42f), 4).Rock(V(half + 0.04f, right + 0.05f, 0f), V(0.4f, 0.1f, 0.42f), 6);
                if (d.Variant != 0)
                    Vine(d, new[] { V(-half - 0.24f, 0.1f, 0.2f), V(-half - 0.25f, Mathf.Min(0.8f, left * 0.6f), 0.25f), V(-half + 0.06f, left * 0.94f, 0.26f), V(-half + 0.2f, left + 0.02f, 0.1f) }, Vector3.forward, d.Colors.Leaf);
            }
            for (int s = -1; s <= 1; s += 2)
                d.Block(V(s * half, (s < 0 ? left : right) * 0.5f, 0f), V(0.7f, s < 0 ? left : right, 0.7f));
        }

        // ------------------------------------------------------------------ from beyond the stars

        private static void Meteorite(PropDesign d)
        {
            PropMesh m = d.Into;
            Color glow = StarLight(d), rock = d.Vary(d.Colors.DarkRock), crust = Mix(d.Colors.Soot, rock, 0.3f);
            // The wall of earth it threw up, and the ground it burnt.
            m.Paint(Mix(d.Colors.Soot, rock, 0.5f));
            Blot(d, V(0f, 0.012f, 0f), 0.86f, 14, 0.12f);
            for (int i = 0; i < 13; i++)
                m.Paint(d.Vary(rock, 0.14f)).Rock(Round(i * 360f / 13f, 0.72f, 0.02f), V(0.36f, 0.2f + 0.09f * (i * 5 % 3), 0.3f), i, V(0f, i * 40f, 0f));
            // The stone itself, cracked: what is inside shines through.
            m.Shine(glow, 2f).Rock(V(0f, 0.42f, 0f), V(0.72f, 0.72f, 0.7f), 2);
            for (int i = 0; i < 15; i++)
            {
                float t = (i + 0.5f) / 15f, high = 1f - 1.5f * t, a = i * 137.5f, r = Mathf.Sqrt(Mathf.Max(0f, 1f - high * high));
                Vector3 off = V(Mathf.Sin(a * Mathf.Deg2Rad) * r, high, Mathf.Cos(a * Mathf.Deg2Rad) * r);
                if (d.Variant == 1 && off.x > 0.35f && off.y > -0.2f)
                    continue;   // this one broke open
                m.Paint(d.Vary(crust, 0.2f)).Rock(V(0f, 0.42f, 0f) + off * 0.33f, Vector3.one * 0.34f, i, V(i * 30f, a, 0f));
            }
            for (int i = 0; i < 6; i++)
            {   // splinters of it
                Vector3 at = Round(i * 60f + 20f, 0.5f + 0.07f * (i % 3), 0.02f);
                Spike(d, at, V(Mathf.Cos((i * 60f + 20f) * Mathf.Deg2Rad) * 26f, 0f, -Mathf.Sin((i * 60f + 20f) * Mathf.Deg2Rad) * 26f), 0.16f + 0.05f * (i % 3), 0.035f, glow, 1.8f, 5);
            }
            if (d.Variant != 2)
            {
                PropPart dust = d.Moving("Sparks", V(0f, 1.0f, 0f), V(0f, 26f, 0f), 0.05f, 0f, 5f);
                d.Draw(dust, () =>
                {
                    for (int i = 0; i < 7; i++)
                        d.Into.Shine(Light(glow, 0.3f), 3f).Ball(Round(i * 51f, 0.24f + 0.06f * (i % 3), 0.1f * (i % 3 - 1)), Vector3.one * 0.017f, 5, 3);
                });
            }
            d.Shines(V(0f, 0.95f, 0f), glow, 0.9f);
            d.Block(1.5f, 0.75f, 1.4f);
        }

        private static void FloatingSteps(PropDesign d)
        {
            Color stone = d.Vary(d.Variant % 2 == 0 ? d.Colors.PaleStone : d.Colors.Stone, 0.06f), glow = StarLight(d);
            const int Steps = 6;
            d.Into.Paint(Dark(stone, 0.75f)).Block(V(0f, 0.07f, 1.08f), V(1.24f, 0.14f, 0.46f), 0.03f);
            for (int i = 0; i < Steps; i++)
            {
                int k = i;
                float high = 0.3f + i * 0.27f, deep = 0.72f - i * 0.36f;
                PropPart step = d.Moving("Step " + (i + 1), V(d.Variant == 1 ? Mathf.Sin(i * 0.7f) * 0.12f : 0f, high, deep), Vector3.zero, 0.014f + 0.004f * i, 0f, 4.5f + i * 0.4f, V(0f, d.Dice.Between(-4f, 4f), 0f));
                d.Draw(step, () =>
                {
                    float w = 1.16f - 0.05f * k;
                    d.Into.Paint(d.Vary(stone, 0.08f)).Block(Vector3.zero, V(w, 0.11f, 0.34f), 0.02f);
                    // Broken off below.
                    for (int j = 0; j < 4; j++)
                        d.Into.Paint(d.Vary(Dark(stone, 0.72f), 0.1f)).Rock(V((j - 1.5f) * w * 0.23f, -0.08f, 0f), V(0.3f, 0.2f + 0.08f * ((j + k) % 3), 0.26f), j + k * 4);
                    if (d.Variant >= 2)
                    {
                        d.Into.Shine(glow, 1.7f);
                        Line(d.Into, V(-w * 0.42f, 0.058f, 0.13f), V(w * 0.42f, 0.058f, 0.13f), 0.025f);
                    }
                });
            }
            // What waits at the end of them: a door frame, or only a light.
            PropPart end = d.Moving("End", V(0f, 1.96f, -1.18f), d.Variant % 2 == 0 ? Vector3.zero : V(0f, 24f, 0f), 0.03f, 0f, 6.5f);
            d.Draw(end, () =>
            {
                if (d.Variant % 2 == 0)
                {
                    for (int s = -1; s <= 1; s += 2)
                        d.Into.Paint(d.Vary(stone)).Block(V(s * 0.36f, 0.1f, 0f), V(0.13f, 1.02f, 0.15f), 0.015f);
                    d.Into.Paint(d.Vary(Light(stone, 0.08f))).Block(V(0f, 0.68f, 0f), V(0.98f, 0.14f, 0.2f), 0.02f).Block(V(0f, -0.45f, 0f), V(0.96f, 0.1f, 0.24f), 0.02f);
                    d.Into.Shine(glow, 1.3f).Box(V(0f, 0.1f, -0.02f), V(0.58f, 0.98f, 0.02f));
                }
                else
                {
                    d.Into.Shine(glow, 2.6f);
                    Star(d.Into, Vector3.zero, 0.2f, 0.05f, 4);
                    d.Into.Ball(Vector3.zero, Vector3.one * 0.07f, 8, 6);
                }
            });
            d.Shines(V(0f, 2.05f, -0.8f), glow, 0.8f);
            d.Block(V(0f, 0.55f, 0.55f), V(1.2f, 1.1f, 1.2f));
            d.Block(V(0f, 1.5f, -0.6f), V(1.1f, 1.1f, 1.3f));
        }
    }
}
