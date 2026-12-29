using UnityEngine;

namespace ProceduralDungeon
{
    // Cathedrals, chapels and shrines.
    public static partial class PropModels
    {
        private static void Church()
        {
            const string g = "Church";
            Add(DungeonPrimitive.Altar, "Altar", g, 4, Stands(1.9f, 1.1f, 1.72f), Altar);
            Add(DungeonPrimitive.PipeOrgan, "Pipe Organ", g, 2, Stands(3f, 1.1f, 3.6f), PipeOrgan);
            Add(DungeonPrimitive.Pulpit, "Pulpit", g, 2, new PropBox(-0.72f, 0.72f, 0f, 2.15f, -1.15f, 0.72f, PropBody.Solid), Pulpit, books: true);
            Add(DungeonPrimitive.Confessional, "Confessional", g, 2, Stands(2.5f, 1.02f, 2.75f), Confessional);
            Add(DungeonPrimitive.BaptismalFont, "Font", g, 3, new PropBox(-0.48f, 0.48f, 0f, 1.1f, -0.48f, 0.58f, PropBody.Solid), BaptismalFont);
            Add(DungeonPrimitive.Candelabrum, "Standing Candelabrum", g, 4, Stands(0.74f, 0.74f, 1.86f), Candelabrum, matching: true);
            Add(DungeonPrimitive.HangingCenser, "Hanging Censer", g, 3, Hangs(0.5f, 0.5f, 2.3f, 5f), HangingCenser, true, true);
            Add(DungeonPrimitive.StainedGlass, "Stained Glass Window", g, 6, OnWall(1.5f, 0.95f, 3.35f, 0.06f, 0.1f), StainedGlass);
            Add(DungeonPrimitive.ChoirStalls, "Choir Stalls", g, 2, Stands(2.44f, 0.8f, 1.72f), ChoirStalls, matching: true);
            Add(DungeonPrimitive.Reliquary, "Reliquary", g, 3, Stands(0.86f, 0.66f, 1.72f), Reliquary);
            Add(DungeonPrimitive.Kneeler, "Kneeling Desk", g, 2, Stands(0.66f, 0.86f, 1.12f), Kneeler, books: true);
            Add(DungeonPrimitive.OfferingBox, "Offering Box", g, 2, Stands(0.46f, 0.42f, 1.16f), OfferingBox);
            Add(DungeonPrimitive.ProcessionalCross, "Processional Staff", g, 3, Stands(0.5f, 0.5f, 2.35f), ProcessionalCross);
            Add(DungeonPrimitive.VotiveCandles, "Votive Candles", g, 2, Stands(1.3f, 0.62f, 1.36f), VotiveCandles);
            Add(DungeonPrimitive.Tapestry, "Tapestry", g, 6, OnWall(2.3f, 0.7f, 2.95f, 0.08f, 0.08f), Tapestry);
            Add(DungeonPrimitive.ChurchBell, "Church Bell", g, 2, Stands(1.5f, 1.1f, 1.85f), ChurchBell);
        }

        /// <summary>The shape of a pointed window or niche: x -w..w, its point at the top.</summary>
        private static Vector2[] Pointed(float width, float height, int steps = 4)
        {
            float w = width * 0.5f, rise = width * 0.8f, straight = height - rise;
            var o = new Vector2[2 + steps * 2 + 1];
            int k = 0;
            o[k++] = new Vector2(w, 0f);
            for (int i = 0; i < steps; i++)
            {
                float a = i / (float)steps * 60f * Mathf.Deg2Rad;   // an arc around the opposite spring point
                o[k++] = new Vector2(-w + Mathf.Cos(a) * width, straight + Mathf.Sin(a) * width * (rise / (width * 0.866f)));
            }
            o[k++] = new Vector2(0f, height);
            for (int i = steps - 1; i >= 0; i--)
            {
                float a = i / (float)steps * 60f * Mathf.Deg2Rad;
                o[k++] = new Vector2(w - Mathf.Cos(a) * width, straight + Mathf.Sin(a) * width * (rise / (width * 0.866f)));
            }
            o[k] = new Vector2(-w, 0f);
            return o;
        }

        /// <summary>A frame along an outline that stands in the x-y plane.</summary>
        private static void FrameAlong(PropMesh m, Vector2[] outline, Vector3 at, float width, float thick, bool closed = true)
        {
            for (int i = 0; i < outline.Length - (closed ? 0 : 1); i++)
            {
                Vector2 a = outline[i], b = outline[(i + 1) % outline.Length];
                Vector2 more = (b - a).normalized * width * 0.42f;
                Strip(m, at + (Vector3)(a - more), at + (Vector3)(b + more), width, thick);
            }
        }

        private static void Altar(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.PaleStone, 0.06f), dark = d.Colors.DarkStone;
            m.Paint(dark).Block(V(0f, 0.06f, 0f), V(1.86f, 0.12f, 1.06f), 0.02f);
            if (d.Variant == 3)
            {   // a rough stone on two others
                m.Paint(d.Vary(d.Colors.Rock)).Rock(V(-0.55f, 0.42f, 0f), V(0.5f, 0.85f, 0.7f), 3, default, 0.14f).Rock(V(0.56f, 0.42f, 0f), V(0.46f, 0.85f, 0.72f), 8, default, 0.14f);
                m.Paint(d.Colors.Stone).Rock(V(0f, 0.92f, 0f), V(1.9f, 0.34f, 1.08f), 5, default, 0.12f);
            }
            else
            {
                m.Paint(stone).Box(V(0f, 0.5f, 0f), V(1.5f, 0.78f, 0.74f));
                for (int i = 0; i < 4; i++)
                    m.Paint(d.Vary(Light(stone, 0.06f), 0.04f)).Turn(V((i % 2 - 0.5f) * 1.5f, 0.12f, (i / 2 - 0.5f) * 0.74f), 8, 0.085f, 0f, 0.085f, 0.05f, 0.06f, 0.09f, 0.055f, 0.66f, 0.085f, 0.74f, 0.085f, 0.78f);
                m.Paint(dark);
                for (int i = 0; i < 3; i++)   // three pointed niches in the front
                    PlateAt(m, Pointed(0.3f, 0.56f, 3), V(-0.44f + i * 0.44f, 0.2f, 0.374f), 0.012f);
                m.Paint(Light(stone, 0.1f)).Block(V(0f, 0.96f, 0f), V(1.76f, 0.14f, 0.96f), 0.025f);
            }
            const float top = 1.035f;
            Color cloth = d.Variant == 1 ? d.Colors.OtherCloth : d.Variant == 2 ? d.Colors.Linen : d.Colors.Cloth;
            if (d.Variant != 3)
            {   // the altar cloth hangs over the front
                m.Paint(cloth).Box(V(0f, top + 0.004f, 0f), V(0.72f, 0.012f, 0.99f));
                m.Box(V(0f, 0.82f, 0.494f), V(0.72f, 0.44f, 0.014f));
                m.Paint(d.Colors.Trim).Box(V(0f, 0.625f, 0.499f), V(0.72f, 0.045f, 0.014f));
                Emblem(d, V(0f, 0.85f, 0.504f), 0.27f, d.Variant == 0 ? 0 : d.Variant == 1 ? 2 : 6, 0.012f);
            }
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 2; i++)
                {
                    Vector3 p = V(s * (0.56f + i * 0.15f), top, -0.16f + i * 0.2f);
                    if (d.Variant == 3)
                        Candle(d, p, 0.1f + 0.06f * d.Dice.Value(), 0.035f);
                    else
                    {
                        d.Thing("gold_candlestick", () =>
                        {
                            m.Paint(d.Colors.Gold, Metal).Turn(p, 7, 0.055f, 0f, 0.045f, 0.02f, 0.016f, 0.04f, 0.016f, 0.15f, 0.04f, 0.18f, 0.034f, 0.18f);
                            Candle(d, p + V(0f, 0.18f, 0f), 0.2f - i * 0.05f, 0.022f);
                        });
                    }
                }
            if (d.Variant == 3)
            {
                d.Fixed(() => Dish(d, V(0f, top, 0.05f), 0.2f, d.Colors.Clay));
                m.Shine(d.LightOr(d.Colors.Magic), 2f);
                Disc(m, V(0f, top + 0.028f, 0.05f), 0.15f, 8);
                d.Shines(V(0f, top + 0.4f, 0.1f), d.LightOr(d.Colors.Magic), 0.6f);
            }
            else
            {
                Goblet(d, V(0.14f, top + 0.01f, 0.16f), d.Colors.Gold, 0.22f);
                m.Paint(d.Colors.Gold, Metal);
                if (d.Variant == 1)
                {   // a golden sun with rays
                    m.Turn(V(-0.02f, top, -0.2f), 8, 0.12f, 0f, 0.1f, 0.03f, 0.022f, 0.06f, 0.022f, 0.3f);
                    PlateAt(m, Regular(12, 0.13f), V(-0.02f, top + 0.44f, -0.2f), 0.03f);
                    for (int i = 0; i < 12; i++)
                        PlateAt(m, new[] { new Vector2(-0.018f, 0.14f), new Vector2(0f, i % 2 == 0 ? 0.25f : 0.2f), new Vector2(0.018f, 0.14f) }, V(-0.02f, top + 0.44f, -0.2f), 0.014f, V(0f, 0f, i * 30f));
                    m.Shine(d.LightOr(new Color(1f, 0.85f, 0.5f)), 2f);
                    PlateAt(m, Regular(8, 0.06f), V(-0.02f, top + 0.44f, -0.182f), 0.012f);
                }
                else
                {
                    m.Turn(V(-0.02f, top, -0.2f), 8, 0.12f, 0f, 0.1f, 0.03f, 0.025f, 0.06f, 0.02f, 0.12f);
                    m.Box(V(-0.02f, top + 0.36f, -0.2f), V(0.045f, 0.56f, 0.03f)).Box(V(-0.02f, top + 0.44f, -0.2f), V(0.32f, 0.045f, 0.03f));
                    foreach (Vector3 end in new[] { V(-0.18f, 0.44f, 0f), V(0.14f, 0.44f, 0f), V(-0.02f, 0.65f, 0f) })
                        m.Ball(V(end.x, top + end.y, -0.2f), Vector3.one * 0.032f, 6, 3);
                }
            }
            d.Burns(V(0f, top + 0.6f, 0.2f), 0.75f);
            d.Block(1.8f, 1.05f, 1f);
        }

        private static void PipeOrgan(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.DarkWood, 0.06f) * 1.15f, light = d.Colors.Wood;
            // The case, the shelf the pipes stand on, the console with keys and stops.
            m.Paint(wood).Box(V(0f, 0.62f, -0.2f), V(2.9f, 1.24f, 0.62f));
            m.Paint(Dark(wood, 0.8f)).Box(V(0f, 0.05f, -0.18f), V(2.98f, 0.1f, 0.7f));
            m.Paint(light).Block(V(0f, 1.29f, -0.2f), V(2.98f, 0.1f, 0.72f), 0.02f);
            for (int i = 0; i < 6; i++)
                if (i != 2 && i != 3)
                {
                    m.Paint(Light(wood, 0.06f)).Box(V(-1.2f + i * 0.48f, 0.66f, 0.115f), V(0.38f, 0.86f, 0.02f));
                    m.Paint(Dark(wood, 0.7f));
                    PlateAt(m, Pointed(0.24f, 0.62f, 3), V(-1.2f + i * 0.48f, 0.34f, 0.128f), 0.012f);
                }
            m.Paint(light).Box(V(0f, 0.8f, 0.24f), V(0.98f, 0.07f, 0.32f)).Box(V(-0.47f, 0.4f, 0.24f), V(0.06f, 0.74f, 0.28f)).Box(V(0.47f, 0.4f, 0.24f), V(0.06f, 0.74f, 0.28f));
            for (int row = 0; row < 2; row++)
            {
                m.Paint(d.Colors.Bone).Box(V(0f, 0.855f + row * 0.07f, 0.31f - row * 0.11f), V(0.84f, 0.025f, 0.11f));
                m.Paint(d.Colors.Soot);
                for (int i = 0; i < 17; i++)
                    if (i % 7 != 2 && i % 7 != 6)
                        m.Box(V(-0.39f + i * 0.048f, 0.872f + row * 0.07f, 0.295f - row * 0.11f), V(0.02f, 0.02f, 0.07f));
            }
            m.Paint(d.Colors.Bone);
            for (int i = 0; i < 10; i++)
                m.Rod(V((i < 5 ? -0.42f : 0.22f) + i % 5 * 0.05f, 1.08f, 0.1f), V((i < 5 ? -0.42f : 0.22f) + i % 5 * 0.05f, 1.08f, 0.14f), 0.014f, null, 6);
            LeaningSheet(d, V(0f, 1.12f, 0.15f), 0.42f, 0.26f, 14f);
            // The pipes, highest at the sides and in the middle.
            Color metal = d.Variant == 0 ? d.Colors.Silver : d.Colors.Brass;
            for (int i = 0; i < 21; i++)
            {
                float t = i / 20f, x = Mathf.Lerp(-1.34f, 1.34f, t), wave = Mathf.Max(Mathf.Abs(t - 0.5f) * 2f, 1f - Mathf.Abs(t - 0.5f) * 5f), h = Mathf.Lerp(0.95f, 1.95f, Mathf.Pow(Mathf.Clamp01(wave), 1.4f)), r = Mathf.Lerp(0.045f, 0.062f, wave);
                Vector3 foot = V(x, 1.34f, -0.12f - (i % 2) * 0.09f);
                m.Paint(d.Vary(metal, 0.05f), Metal).Turn(foot, 8, r * 0.3f, 0f, r, 0.14f, r, h);
                m.Paint(d.Colors.Soot).Box(foot + V(0f, 0.22f, r * 0.94f), V(r * 0.95f, 0.045f, 0.014f)).Turn(foot + V(0f, h, 0f), 8, r * 0.8f, 0f, r * 0.8f, 0.003f);
            }
            m.Paint(wood);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Box(V(s * 1.45f, 2.35f, -0.2f), V(0.08f, 2.1f, 0.5f));
                m.Paint(d.Colors.Gold, Metal).Turn(V(s * 1.45f, 3.4f, -0.2f), 6, 0.05f, 0f, 0.07f, 0.05f, 0.02f, 0.12f, 0f, 0.2f).Paint(wood);
            }
            // The carved top, lower where the pipes are short.
            m.Paint(light);
            for (int i = 0; i < 8; i++)
            {
                float t0 = i / 8f, t1 = (i + 1) / 8f;
                float Y(float t) => 2.3f + Mathf.Pow(Mathf.Clamp01(Mathf.Max(Mathf.Abs(t - 0.5f) * 2f, 1f - Mathf.Abs(t - 0.5f) * 5f)), 1.4f) * 1.02f;
                Strip(m, V(Mathf.Lerp(-1.42f, 1.42f, t0), Y(t0), 0.02f), V(Mathf.Lerp(-1.42f, 1.42f, t1), Y(t1), 0.02f), 0.11f, 0.07f);
            }
            Boards(d, V(0f, 2.3f, -0.46f), V(2.86f, 2.0f, 0.03f), 9, Dark(wood, 0.75f), Side.X);
            if (d.Variant == 1)
            {   // long out of use
                Web(d, V(1.4f, 3.2f, 0.06f), V(-1f, 0f, 0f), V(0f, -1f, 0f), 0.6f, d.Colors.Linen);
                Web(d, V(-0.46f, 0.76f, 0.38f), V(1f, 0f, 0f), V(0f, -1f, 0f), 0.4f, d.Colors.Linen);
            }
            // The bench.
            m.Paint(light).Box(V(0f, 0.5f, 0.48f), V(0.9f, 0.05f, 0.14f)).Post(V(-0.38f, 0f, 0.48f), V(0.05f, 0.48f, 0.12f)).Post(V(0.38f, 0f, 0.48f), V(0.05f, 0.48f, 0.12f));
            d.Block(V(0f, 1.7f, -0.2f), V(2.95f, 3.4f, 0.66f));
            d.Block(V(0f, 0.45f, 0.32f), V(1f, 0.9f, 0.4f));
        }

        /// <summary>A sheet of music or text that leans on something (upright, tilted back).</summary>
        private static void LeaningSheet(PropDesign d, Vector3 at, float width, float height, float tilt)
        {
            PropMesh m = d.Into.Push(at, V(-tilt, 0f, 0f));
            m.Paint(d.Colors.Paper).Box(Vector3.zero, V(width, height, 0.006f));
            m.Paint(d.Colors.Ink);
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 5; i++)
                    m.Box(V(s * width * 0.24f, height * (0.36f - i * 0.17f), 0.005f), V(width * 0.4f, 0.006f, 0.002f));
            m.Pop();
        }

        private static void Pulpit(PropDesign d)
        {
            PropMesh m = d.Into;
            bool stone = d.Variant == 1;
            Color body = stone ? d.Vary(d.Colors.PaleStone, 0.05f) : d.Vary(d.Colors.Wood, 0.06f), trim = stone ? Dark(body, 0.8f) : d.Colors.DarkWood;
            // A foot, the round basket with its panels, steps at the back.
            m.Paint(trim).Turn(Vector3.zero, 8, 0.5f, 0f, 0.5f, 0.08f, 0.26f, 0.16f, 0.2f, 0.55f, 0.3f, 0.75f, 0.62f, 0.95f, 0.62f, 1.0f);
            for (int i = 0; i < 8; i++)
            {
                if (i == 4)
                    continue;   // open at the back
                float a = i * 45f;
                m.Push(Round(a, 0.57f, 1.46f), V(0f, a, 0f));
                m.Paint(d.Vary(body, 0.06f)).Box(Vector3.zero, V(0.46f, 0.92f, 0.05f));
                m.Paint(trim).Box(V(0f, 0.48f, 0.01f), V(0.52f, 0.07f, 0.12f)).Box(V(0f, -0.44f, 0.01f), V(0.5f, 0.06f, 0.09f)).Box(V(0.235f, 0f, 0.01f), V(0.05f, 0.9f, 0.07f));
                PlateAt(m, Pointed(0.26f, 0.62f, 3), V(0f, -0.32f, 0.03f), 0.012f);
                m.Pop();
            }
            // The book rest leans towards who stands in it.
            m.Push(V(0f, 2.0f, 0.48f), V(-24f, 0f, 0f));
            m.Paint(trim).Box(Vector3.zero, V(0.52f, 0.035f, 0.36f)).Box(V(0f, 0.03f, -0.17f), V(0.52f, 0.05f, 0.025f)).Pop();
            d.Board(V(0f, 2.018f, 0.472f), 0.46f, 0.34f, 0.3f, 180f, 24f);
            d.Shows = BookShelfShows.OneOpenBook;
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(body, 0.06f)).Box(V(0f, 0.12f + i * 0.24f, -1.02f + i * 0.17f), V(0.62f, 0.24f, 0.2f));
            m.Paint(trim).Rod(V(-0.33f, 0f, -1.1f), V(-0.33f, 1.0f, -1.1f), 0.028f).Rod(V(-0.33f, 1.0f, -1.1f), V(-0.36f, 1.9f, -0.5f), 0.026f).Rod(V(0.33f, 0f, -1.1f), V(0.33f, 1.0f, -1.1f), 0.028f).Rod(V(0.33f, 1.0f, -1.1f), V(0.36f, 1.9f, -0.5f), 0.026f);
            m.Paint(d.Colors.Cloth).Box(V(0f, 1.6f, 0.625f), V(0.34f, 0.6f, 0.014f)).Paint(d.Colors.Trim).Box(V(0f, 1.32f, 0.63f), V(0.34f, 0.04f, 0.014f));
            Emblem(d, V(0f, 1.62f, 0.636f), 0.22f, 0, 0.01f);
            d.Block(V(0f, 1f, 0f), V(1.2f, 2f, 1.2f));
            d.Block(V(0f, 0.4f, -0.86f), V(0.66f, 0.8f, 0.5f));
        }

        private static void Confessional(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.DarkWood, 0.05f) * 1.2f, light = d.Colors.Wood, cloth = d.Variant == 0 ? d.Colors.Cloth : d.Colors.OtherCloth;
            Boards(d, V(0f, 1.15f, -0.44f), V(2.4f, 2.3f, 0.04f), 9, wood, Side.X);
            m.Paint(Dark(wood, 0.8f)).Box(V(0f, 0.05f, 0f), V(2.46f, 0.1f, 0.96f));
            for (int i = 0; i < 4; i++)
            {
                m.Paint(wood).Box(V(-1.17f + i * 0.78f, 1.2f, 0f), V(0.08f, 2.2f, 0.9f));
                m.Paint(light).Box(V(-1.17f + i * 0.78f, 1.2f, 0.455f), V(0.11f, 2.2f, 0.05f));
            }
            m.Paint(light).Block(V(0f, 2.36f, 0f), V(2.5f, 0.14f, 1f), 0.03f);
            for (int i = 0; i < 3; i++)
            {
                float x = -0.78f + i * 0.78f;
                m.Paint(wood);
                PlateAt(m, new[] { new Vector2(-0.36f, 0f), new Vector2(0f, i == 1 ? 0.3f : 0.2f), new Vector2(0.36f, 0f) }, V(x, 2.42f, 0.42f), 0.06f);
                if (i == 1)
                {   // the priest's door with its carved window
                    m.Paint(Light(wood, 0.05f)).Box(V(x, 0.68f, 0.42f), V(0.66f, 1.1f, 0.04f));
                    m.Paint(Dark(wood, 0.6f)).Box(V(x, 1.72f, 0.36f), V(0.66f, 0.98f, 0.02f));
                    m.Paint(light);
                    for (int k = 0; k < 4; k++)
                        Strip(m, V(x - 0.32f, 1.3f + k * 0.22f, 0.43f), V(x + 0.32f, 1.52f + k * 0.22f, 0.43f), 0.022f, 0.02f);
                    for (int k = 0; k < 4; k++)
                        Strip(m, V(x + 0.32f, 1.3f + k * 0.22f, 0.44f), V(x - 0.32f, 1.52f + k * 0.22f, 0.44f), 0.022f, 0.02f);
                    m.Paint(d.Colors.Gold, Metal);
                    Emblem(d, V(x, 0.72f, 0.45f), 0.4f, 0, 0.02f);
                }
                else
                {
                    m.Paint(d.Colors.Brass, Metal).Rod(V(x - 0.36f, 2.2f, 0.4f), V(x + 0.36f, 2.2f, 0.4f), 0.014f);
                    m.Paint(cloth);
                    bool open = d.Variant == 1 && i == 2;   // one curtain is drawn aside
                    float w = open ? 0.26f : 0.7f, from = open ? x + 0.08f : x - 0.35f;
                    m.Cloth(9, 2, (a, b) => V(from + a * w, 2.19f - b * 1.95f, 0.4f + Mathf.Sin(a * 22f) * 0.028f));
                    if (open)
                        m.Paint(light).Box(V(x, 0.5f, -0.2f), V(0.68f, 0.05f, 0.4f));
                }
            }
            d.Block(2.46f, 2.45f, 0.96f);
        }

        private static void BaptismalFont(PropDesign d)
        {
            PropMesh m = d.Into;
            Color stone = d.Vary(d.Colors.PaleStone, 0.06f);
            m.Paint(d.Colors.DarkStone).Turn(Vector3.zero, 8, 0.44f, 0f, 0.44f, 0.09f, 0.36f, 0.09f, 0.36f, 0.16f);
            m.Paint(stone).Turn(V(0f, 0.16f, 0f), 8, 0.22f, 0f, 0.17f, 0.1f, 0.17f, 0.42f, 0.25f, 0.52f);
            m.Paint(Light(stone, 0.06f)).Turn(V(0f, 0.66f, 0f), 8, 0.26f, 0f, 0.45f, 0.24f, 0.46f, 0.36f, 0.37f, 0.36f, 0.33f, 0.28f);
            m.Paint(Dark(stone, 0.8f));
            for (int i = 0; i < 8; i++)
            {
                m.Push(Round(i * 45f, 0.415f, 0.92f), V(8f, i * 45f, 0f));
                Emblem(d, V(0f, 0f, 0.012f), 0.13f, i % 2 == 0 ? 1 : 0, 0.02f);
                m.Pop();
            }
            m.Paint(d.Variant == 2 ? d.Colors.Blood : Mix(d.Colors.Water, d.Colors.Ice, 0.45f), Glossy);
            Disc(m, V(0f, 0.965f, 0f), 0.36f, 8);
            if (d.Variant == 1)
            {   // its lid is lifted off and leans on the foot
                m.Paint(d.Colors.Wood).Push(V(0f, 0.26f, 0.44f), V(-62f, 0f, 0f)).Turn(Vector3.zero, 8, 0.3f, 0f, 0.3f, 0.03f, 0.2f, 0.09f, 0.04f, 0.13f);
                m.Paint(d.Colors.Brass, Metal).Ball(V(0f, 0.16f, 0f), Vector3.one * 0.035f, 6, 3).Pop();
            }
            else if (d.Variant == 0)
            {   // a silver shell to pour with
                m.Paint(d.Colors.Silver, Metal).Turn(V(0.2f, 1.02f, 0.3f), 7, 0.02f, 0f, 0.07f, 0.035f, 0.05f, 0.035f);
                d.Shines(V(0f, 1.4f, 0f), d.LightOr(d.Colors.Ice), 0.35f, 4f);
            }
            d.Block(0.86f, 1.02f, 0.86f);
        }

        private static void Candelabrum(PropDesign d)
        {
            PropMesh m = d.Into;
            Color metal = d.Variant == 1 ? d.Colors.Iron : d.Variant == 3 ? d.Colors.Silver : d.Colors.Brass;
            m.Paint(metal, Metal);
            for (int i = 0; i < 3; i++)
                m.Path(new[] { V(0f, 0.2f, 0f), Round(i * 120f, 0.16f, 0.12f), Round(i * 120f, 0.26f, 0.02f) }, 0.022f, 0.026f, 5);
            m.Turn(V(0f, 0.12f, 0f), 8, 0.03f, 0f, 0.06f, 0.08f, 0.024f, 0.16f, 0.02f, 0.6f, 0.05f, 0.65f, 0.02f, 0.72f, 0.02f, 1.18f, 0.05f, 1.24f, 0.022f, 1.3f);
            int arms = d.Variant == 2 ? 0 : d.Variant == 1 ? 4 : 2;
            void Holder(Vector3 at, float candle)
            {
                m.Paint(metal, Metal).Turn(at, 7, 0.016f, 0f, 0.055f, 0.03f, 0.055f, 0.04f, 0.026f, 0.036f);
                Candle(d, at + V(0f, 0.038f, 0f), candle, 0.021f);
            }
            if (arms == 0)
            {   // a crown of candles
                Ring(m.Paint(metal, Metal), V(0f, 1.42f, 0f), 0.22f, 0.022f, default, 12);
                for (int i = 0; i < 6; i++)
                {
                    m.Paint(metal, Metal).Rod(V(0f, 1.36f, 0f), Round(i * 60f, 0.22f, 1.42f), 0.01f, null, 4);
                    Holder(Round(i * 60f, 0.22f, 1.43f), 0.12f + 0.05f * d.Dice.Value());
                }
                Holder(V(0f, 1.42f, 0f), 0.24f);
            }
            else
            {
                for (int i = 0; i < arms; i++)
                    for (int k = 0; k < (arms == 2 ? 2 : 1); k++)
                    {
                        float a = 90f + i * 360f / arms, r = 0.3f - k * 0.14f;
                        m.Paint(metal, Metal).Path(new[] { V(0f, 1.2f + k * 0.1f, 0f), Round(a, r * 0.7f, 1.2f + k * 0.1f), Round(a, r, 1.32f + k * 0.06f), Round(a, r, 1.42f) }, 0.013f, null, 5);
                        Holder(Round(a, r, 1.42f), 0.15f + 0.04f * d.Dice.Value());
                    }
                Holder(V(0f, 1.42f, 0f), 0.22f);
            }
            d.Burns(V(0f, 1.95f, 0f), 0.95f);
            d.Block(0.44f, 1.5f, 0.44f);
        }

        private static void HangingCenser(PropDesign d)
        {
            PropMesh m = d.Into;
            float ceiling = Mathf.Max(3f, d.Size), y = Mathf.Max(2.3f, ceiling - Mathf.Min(1.7f, ceiling * 0.34f));
            Color metal = d.Variant == 2 ? d.Colors.Iron : d.Variant == 1 ? d.Colors.Silver : d.Colors.Brass;
            Chain(m.Paint(Dark(metal, 0.8f), Metal), V(0f, y + 0.62f, 0f), V(0f, ceiling, 0f), 0.05f);
            Ring(m.Paint(metal, Metal), V(0f, y + 0.6f, 0f), 0.04f, 0.014f, V(90f, 0f, 0f), 8);
            for (int i = 0; i < 3; i++)
                m.Rod(V(0f, y + 0.58f, 0f), Round(i * 120f, 0.155f, y + 0.24f), 0.006f, null, 4);
            m.Turn(V(0f, y, 0f), 8, 0f, 0f, 0.05f, 0.03f, 0.04f, 0.05f, 0.13f, 0.12f, 0.17f, 0.22f, 0.15f, 0.25f, 0.13f, 0.22f);
            if (d.Variant == 2)
            {   // a lamp with a flame
                m.Paint(d.Colors.Wax, Glossy);
                Disc(m, V(0f, y + 0.225f, 0f), 0.13f, 8);
                m.Flame(V(0f, y + 0.23f, 0f), 0.17f, d.Light, 3.4f);
            }
            else
            {   // a pierced lid with the coals shining through
                m.Shine(d.Light, 2.2f).Turn(V(0f, y + 0.24f, 0f), 8, 0.125f, 0f, 0.09f, 0.1f, 0.03f, 0.16f);
                m.Paint(metal, Metal);
                for (int i = 0; i < 6; i++)
                    m.Path(new[] { Round(i * 60f, 0.14f, y + 0.25f), Round(i * 60f, 0.102f, y + 0.35f), V(0f, y + 0.42f, 0f) }, 0.012f, null, 4);
                m.Turn(V(0f, y + 0.4f, 0f), 6, 0.035f, 0f, 0.02f, 0.05f, 0.03f, 0.08f, 0f, 0.13f);
            }
            d.Burns(V(0f, y - 0.05f, 0f), 0.8f);
        }

        private static void StainedGlass(PropDesign d)
        {
            PropMesh m = d.Into;
            const float w = 1.3f, h = 2.2f, y = 1.05f;
            Color stone = d.Vary(d.Colors.PaleStone, 0.05f), lead = d.Colors.Soot, light = d.LightOr(new Color(1f, 0.9f, 0.7f));
            Color[] glass =
            {
                new Color(0.75f, 0.1f, 0.12f), new Color(0.12f, 0.25f, 0.75f), new Color(0.95f, 0.7f, 0.15f), new Color(0.12f, 0.55f, 0.25f), new Color(0.5f, 0.18f, 0.65f), new Color(0.2f, 0.6f, 0.75f),
            };
            Color Pane(int i) => Color.Lerp(glass[((i % glass.Length) + glass.Length) % glass.Length], light, 0.08f);
            Vector2[] outline = Pointed(w, h, 5);
            m.Paint(lead);
            PlateAt(m, outline, V(0f, y, -0.02f), 0.02f);
            // Panes: rows of coloured glass around a rose, cut to the pointed shape.
            float HalfAt(float at)
            {   // half the window's width at a height
                float half = 0f;
                for (int i = 0; i + 1 < outline.Length; i++)
                {
                    Vector2 a = outline[i], b = outline[i + 1];
                    if ((a.y - at) * (b.y - at) <= 0f && Mathf.Abs(a.y - b.y) > 1e-5f)
                        half = Mathf.Max(half, Mathf.Abs(Mathf.Lerp(a.x, b.x, (at - a.y) / (b.y - a.y))));
                }
                return half;
            }
            const int rows = 9;
            for (int r = 0; r < rows; r++)
            {
                float y0 = 0.05f + r * (h - 0.14f) / rows, y1 = 0.05f + (r + 1) * (h - 0.14f) / rows - 0.018f;
                float half0 = HalfAt(y0) - 0.04f, half1 = Mathf.Max(0.01f, HalfAt(y1) - 0.04f);
                int panes = r < 6 ? 5 : r < 8 ? 3 : 1;
                for (int p = 0; p < panes; p++)
                {
                    float a = p / (float)panes * 2f - 1f, b = (p + 1) / (float)panes * 2f - 1f - 0.022f;
                    m.Shine(Pane(r * 2 + Mathf.Abs(p - panes / 2) * 3 + d.Variant), 1.1f);
                    m.Quad(V(a * half0, y + y0, -0.006f), V(b * half0, y + y0, -0.006f), V(b * half1, y + y1, -0.006f), V(a * half1, y + y1, -0.006f), Vector3.forward);
                }
            }
            Vector3 middle = V(0f, y + 1.2f, 0.004f);
            m.Paint(lead);
            PlateAt(m, Regular(12, 0.4f), middle, 0.012f);
            for (int i = 0; i < 8; i++)
            {
                m.Shine(Pane(i % 2 == 0 ? d.Variant : d.Variant + 2), 1.4f);
                float a = i * 45f + 3f, b = i * 45f + 42f;
                Vector2 p = Regular(1, 0.15f, a)[0], q = Regular(1, 0.37f, a)[0], s = Regular(1, 0.37f, b)[0], t = Regular(1, 0.15f, b)[0];
                Vector3 off = V(0f, 0f, 0.013f);
                m.Quad(middle + (Vector3)p + off, middle + (Vector3)q + off, middle + (Vector3)s + off, middle + (Vector3)t + off, Vector3.forward);
            }
            m.Shine(Pane(d.Variant + 2), 1.8f);
            Emblem(d, middle + V(0f, 0f, 0.01f), 0.24f, new[] { 0, 6, 2, 1, 5, 4 }[d.Variant % 6], 0.008f);
            // The stone frame and its sill.
            m.Paint(stone);
            FrameAlong(m, outline, V(0f, y, 0.02f), 0.13f, 0.12f, false);
            m.Block(V(0f, y - 0.04f, 0.03f), V(w + 0.2f, 0.12f, 0.14f), 0.02f);
            m.Paint(Dark(stone, 0.85f)).Box(V(0f, y + 0.41f, 0.012f), V(0.05f, 0.76f, 0.05f));
            d.Shines(V(0f, y + 1.1f, 0.7f), d.LightOr(Color.Lerp(Pane(d.Variant), Color.white, 0.45f)), 0.5f, 5f);
        }

        private static void ChoirStalls(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.DarkWood, 0.05f) * 1.25f, light = d.Colors.Wood;
            const int seats = 4;
            const float w = 2.34f;
            Boards(d, V(0f, 0.8f, -0.33f), V(w, 1.5f, 0.04f), seats * 2, wood, Side.X, 0.004f);
            m.Paint(light).Block(V(0f, 1.6f, -0.3f), V(w + 0.08f, 0.1f, 0.18f), 0.02f);
            m.Paint(Dark(wood, 0.8f)).Box(V(0f, 0.05f, 0f), V(w + 0.04f, 0.1f, 0.76f));
            for (int i = 0; i <= seats; i++)
            {
                float x = -w * 0.5f + i * w / seats;
                m.Paint(wood).Box(V(x, 0.5f, -0.02f), V(0.05f, 0.84f, 0.6f));
                m.Paint(light).Block(V(x, 0.95f, 0.0f), V(0.09f, 0.06f, 0.62f), 0.015f);
                m.Paint(d.Variant == 0 ? light : d.Colors.Brass, d.Variant == 0 ? Matte : Metal).Turn(V(x, 1.65f, -0.3f), 6, 0.03f, 0f, 0.05f, 0.03f, 0.012f, 0.07f);
                if (i == seats)
                    break;
                float c = x + w / seats * 0.5f;
                m.Paint(d.Vary(light, 0.08f)).Box(V(c, 0.44f, -0.04f), V(w / seats - 0.06f, 0.045f, 0.46f));
                m.Paint(Dark(wood, 0.62f));
                PlateAt(m, Pointed(0.36f, 0.62f, 3), V(c, 0.9f, -0.306f), 0.012f);
                m.Paint(d.Colors.Gold, Metal);
                Emblem(d, V(c, 1.16f, -0.296f), 0.16f, d.Variant == 0 ? 0 : i % 7, 0.012f);
                if (d.Variant == 1)
                    m.Paint(d.Colors.Cloth).Block(V(c, 0.49f, -0.03f), V(w / seats - 0.1f, 0.07f, 0.4f), 0.025f);
            }
            d.Block(V(0f, 0.8f, -0.28f), V(w + 0.04f, 1.6f, 0.16f));
            d.Block(V(0f, 0.24f, 0.04f), V(w + 0.04f, 0.48f, 0.7f));
        }

        private static void Reliquary(PropDesign d)
        {
            PropMesh m = d.Into;
            Color gold = d.Variant == 1 ? d.Colors.Silver : d.Colors.Gold, stone = d.Colors.PaleStone;
            Plinth(d, 0.8f, 0.6f, 0.9f, stone);
            m.Paint(d.Colors.Cloth).Block(V(0f, 0.93f, 0f), V(0.64f, 0.08f, 0.44f), 0.03f);
            const float y = 0.97f;
            m.Paint(gold, Metal);
            if (d.Variant == 2)
            {   // a glass case with a skull
                m.Block(V(0f, y + 0.03f, 0f), V(0.5f, 0.06f, 0.36f), 0.015f).Block(V(0f, y + 0.43f, 0f), V(0.5f, 0.05f, 0.36f), 0.015f);
                for (int i = 0; i < 4; i++)
                    m.Post(V((i % 2 - 0.5f) * 0.44f, y + 0.05f, (i / 2 - 0.5f) * 0.3f), V(0.025f, 0.36f, 0.025f));
                m.Turn(V(0f, y + 0.45f, 0f), 8, 0.14f, 0f, 0.1f, 0.06f, 0.02f, 0.1f, 0.03f, 0.14f, 0f, 0.18f);
                m.Paint(d.Colors.Cloth).Block(V(0f, y + 0.1f, 0f), V(0.26f, 0.07f, 0.22f), 0.03f);
                Skull(d, V(0f, y + 0.13f, 0f), V(0f, 8f, 0f), 1.1f, d.Colors.OldBone);
                m.Paint(gold, Metal).Hoop(V(0f, y + 0.29f, -0.01f), 0.095f, 0.03f, 0.012f, 8);
            }
            else
            {   // a small golden house
                m.Block(V(0f, y + 0.03f, 0f), V(0.56f, 0.06f, 0.34f), 0.015f);
                m.Box(V(0f, y + 0.2f, 0f), V(0.48f, 0.28f, 0.26f));
                for (int s = -1; s <= 1; s += 2)
                    m.Box(V(0f, y + 0.44f, s * 0.085f), V(0.54f, 0.025f, 0.24f), V(s * 46f, 0f, 0f));
                for (int s = -1; s <= 1; s += 2)
                    PlateAt(m, new[] { new Vector2(-0.14f, 0f), new Vector2(0f, 0.17f), new Vector2(0.14f, 0f) }, V(s * 0.23f, y + 0.34f, 0f), 0.02f, V(0f, 90f, 0f));
                m.Paint(Dark(gold, 0.55f), Metal);
                for (int i = 0; i < 3; i++)
                    PlateAt(m, Pointed(0.11f, 0.2f, 3), V(-0.15f + i * 0.15f, y + 0.08f, 0.131f), 0.008f);
                Color[] stones = { new Color(0.8f, 0.08f, 0.12f), new Color(0.1f, 0.3f, 0.85f), new Color(0.1f, 0.65f, 0.3f) };
                for (int i = 0; i < 7; i++)
                    m.Paint(stones[i % 3], Glossy).Ball(V(-0.225f + i * 0.075f, y + 0.325f, 0.135f), Vector3.one * 0.017f, 5, 3);
                m.Paint(gold, Metal);
                for (int i = 0; i < 3; i++)
                    m.Turn(V(-0.24f + i * 0.24f, y + 0.52f, 0f), 6, 0.02f, 0f, 0.028f, 0.03f, 0f, i == 1 ? 0.13f : 0.09f);
            }
            d.Shines(V(0f, 1.9f, 0.3f), d.LightOr(new Color(1f, 0.85f, 0.55f)), 0.35f, 4f);
            d.Block(0.78f, 1.45f, 0.58f);
        }

        private static void Kneeler(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.Wood, 0.06f), dark = Dark(wood, 0.72f), cloth = d.Variant == 0 ? d.Colors.Cloth : d.Colors.OtherCloth;
            for (int s = -1; s <= 1; s += 2)
                m.Paint(dark).Box(V(s * 0.27f, 0.5f, 0.2f), V(0.045f, 0.94f, 0.26f)).Box(V(s * 0.27f, 0.1f, -0.1f), V(0.045f, 0.2f, 0.6f));
            Boards(d, V(0f, 0.52f, 0.3f), V(0.5f, 0.86f, 0.025f), 3, wood, Side.X);
            m.Paint(dark).Box(V(0f, 0.17f, -0.14f), V(0.5f, 0.04f, 0.44f));
            m.Paint(cloth).Block(V(0f, 0.22f, -0.16f), V(0.48f, 0.07f, 0.34f), 0.03f);
            m.Push(V(0f, 1.0f, 0.18f), V(-20f, 0f, 0f));
            m.Paint(wood).Box(Vector3.zero, V(0.6f, 0.03f, 0.36f)).Box(V(0f, 0.025f, -0.17f), V(0.6f, 0.04f, 0.02f)).Pop();
            d.Board(V(0f, 1.018f, 0.18f), 0.5f, 0.34f, 0.3f, 180f, 20f); // (read by who kneels behind it)
            d.Shows = BookShelfShows.OneOpenBook;
            m.Paint(d.Colors.Gold, Metal);
            m.Push(V(0f, 0.62f, 0.316f));
            Emblem(d, Vector3.zero, 0.24f, 0, 0.014f);
            m.Pop();
            d.Block(V(0f, 0.5f, 0.2f), V(0.6f, 1f, 0.32f));
        }

        private static void OfferingBox(PropDesign d)
        {
            PropMesh m = d.Into;
            Color wood = d.Vary(d.Colors.DarkWood, 0.06f) * 1.2f;
            m.Paint(wood).Block(V(0f, 0.04f, 0f), V(0.42f, 0.08f, 0.38f), 0.015f).Post(V(0f, 0.08f, 0f), V(0.16f, 0.6f, 0.16f), default, new Vector2(0.85f, 0.85f));
            Boards(d, V(0f, 0.82f, 0f), V(0.4f, 0.3f, 0.34f), 3, d.Colors.Wood, Side.Y, 0.004f);
            m.Paint(d.Colors.Iron, Metal);
            for (int s = -1; s <= 1; s += 2)
                m.Box(V(s * 0.13f, 0.82f, 0f), V(0.035f, 0.312f, 0.352f));
            m.Paint(wood).Box(V(0f, 0.99f, 0f), V(0.44f, 0.04f, 0.38f));
            m.Paint(d.Colors.Soot).Box(V(0f, 1.012f, 0.03f), V(0.12f, 0.004f, 0.022f));
            m.Paint(d.Colors.Brass, Metal).Block(V(0f, 0.86f, 0.18f), V(0.07f, 0.08f, 0.03f), 0.01f);
            Coins(d, V(0.06f, 1.012f, -0.08f), 0.09f, 4);
            if (d.Variant == 1)
                CoinStack(d, V(-0.13f, 1.012f, -0.04f), 6);
            m.Paint(d.Colors.Gold, Metal).Box(V(0f, 1.09f, -0.16f), V(0.02f, 0.15f, 0.014f)).Box(V(0f, 1.11f, -0.16f), V(0.08f, 0.02f, 0.014f));
            d.Block(0.4f, 1.02f, 0.36f);
        }

        private static void ProcessionalCross(PropDesign d)
        {
            PropMesh m = d.Into;
            Color gold = d.Variant == 1 ? d.Colors.Silver : d.Colors.Gold;
            m.Paint(d.Colors.DarkStone).Turn(Vector3.zero, 8, 0.24f, 0f, 0.24f, 0.07f, 0.14f, 0.13f, 0.06f, 0.16f);
            m.Paint(d.Colors.DarkWood).Rod(V(0f, 0.12f, 0f), V(0f, 1.72f, 0f), 0.02f, null, 7);
            m.Paint(gold, Metal);
            m.Turn(V(0f, 1.0f, 0f), 7, 0.022f, 0f, 0.035f, 0.03f, 0.022f, 0.06f).Turn(V(0f, 1.66f, 0f), 7, 0.022f, 0f, 0.05f, 0.05f, 0.03f, 0.1f, 0.014f, 0.14f);
            Vector3 c = V(0f, 2.05f, 0f);
            if (d.Variant == 2)
            {
                PlateAt(m, Regular(12, 0.13f), c, 0.025f);
                for (int i = 0; i < 12; i++)
                    PlateAt(m, new[] { new Vector2(-0.024f, 0.12f), new Vector2(0f, i % 2 == 0 ? 0.25f : 0.19f), new Vector2(0.024f, 0.12f) }, c, 0.014f, V(0f, 0f, i * 30f));
                m.Paint(new Color(0.8f, 0.1f, 0.1f), Glossy).Ball(c + V(0f, 0f, 0.012f), V(0.05f, 0.05f, 0.025f), 8, 3);
            }
            else
            {
                m.Box(c + V(0f, 0.02f, 0f), V(0.05f, 0.5f, 0.026f)).Box(c + V(0f, 0.08f, 0f), V(0.36f, 0.05f, 0.026f));
                Ring(m, c + V(0f, 0.08f, 0f), 0.11f, 0.02f, V(90f, 0f, 0f), 12);
                m.Paint(new Color(0.1f, 0.3f, 0.85f), Glossy).Ball(c + V(0f, 0.08f, 0.014f), V(0.03f, 0.03f, 0.018f), 6, 3);
                foreach (Vector3 e in new[] { V(-0.19f, 0.08f, 0f), V(0.19f, 0.08f, 0f), V(0f, 0.28f, 0f) })
                    m.Paint(gold, Metal).Ball(c + e, Vector3.one * 0.028f, 6, 3);
            }
            d.Block(0.36f, 2f, 0.36f);
        }

        private static void VotiveCandles(PropDesign d)
        {
            PropMesh m = d.Into;
            Color iron = d.Variant == 0 ? d.Colors.Iron : d.Colors.Brass;
            m.Paint(iron, Metal);
            for (int s = -1; s <= 1; s += 2)
                m.Post(V(s * 0.56f, 0f, -0.2f), V(0.035f, 1.16f, 0.035f)).Post(V(s * 0.56f, 0f, 0.22f), V(0.035f, 0.76f, 0.035f)).Box(V(s * 0.56f, 0.05f, 0.01f), V(0.04f, 0.035f, 0.5f));
            for (int r = 0; r < 3; r++)
            {
                float y = 0.74f + r * 0.18f, z = 0.2f - r * 0.19f;
                m.Paint(iron, Metal).Box(V(0f, y, z), V(1.18f, 0.02f, 0.15f)).Box(V(0f, y + 0.02f, z + 0.075f), V(1.18f, 0.035f, 0.01f));
                for (int i = 0; i < 9; i++)
                {
                    bool there = d.Dice.Chance(0.9f), lit = d.Dice.Chance(0.75f);
                    if (!there)
                        continue;
                    Vector3 p = V(-0.52f + i * 0.13f, y + 0.01f, z);
                    if (d.Variant == 1)
                    {   // in small red glasses
                        d.Thing("candle", () =>
                        {
                            m.Shine(new Color(0.9f, 0.12f, 0.08f), lit ? 1.6f : 0.15f).Turn(p, 6, 0.03f, 0f, 0.036f, 0.06f);
                            if (lit)
                                SmallFlame(d, p + V(0f, 0.055f, 0f), 0.05f);
                        });
                    }
                    else
                        Candle(d, p, d.Dice.Between(0.035f, 0.14f), 0.022f, lit);
                }
            }
            m.Paint(d.Vary(d.Colors.Wax));
            Blot(d, V(-0.2f, 0.004f, 0.18f), 0.07f, 8);
            Blot(d, V(0.3f, 0.004f, 0.2f), 0.05f, 8);
            d.Burns(V(0f, 1.45f, 0.2f), 0.9f);
            d.Block(V(0f, 0.55f, 0f), V(1.18f, 1.1f, 0.5f));
        }

        private static void Tapestry(PropDesign d)
        {
            PropMesh m = d.Into;
            const float w = 2.1f, h = 1.9f, top = 2.82f;
            Color cloth = d.Pick(d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.DarkCloth), trim = d.Colors.Trim;
            m.Paint(d.Colors.DarkWood).Rod(V(-1.12f, top + 0.03f, 0.01f), V(1.12f, top + 0.03f, 0.01f), 0.024f);
            m.Paint(d.Colors.Brass, Metal).Ball(V(-1.13f, top + 0.03f, 0.01f), Vector3.one * 0.04f, 6, 3).Ball(V(1.13f, top + 0.03f, 0.01f), Vector3.one * 0.04f, 6, 3);
            float Wave(float x) => Mathf.Sin(x * 6f + d.Variant) * 0.012f;
            Vector3 P(float x, float y, float off) => V((x - 0.5f) * w, top - y * h, Wave(x) * y + off);
            m.Paint(cloth).Cloth(8, 3, (x, y) => P(x, y, 0f));
            m.Paint(trim);
            void Band(float x0, float x1, float y0, float y1, float off)
            {   // laid on the front in pieces, so that it follows the folds
                int n = Mathf.Max(1, Mathf.RoundToInt((x1 - x0) * 8f));
                for (int i = 0; i < n; i++)
                {
                    float a = Mathf.Lerp(x0, x1, i / (float)n), b = Mathf.Lerp(x0, x1, (i + 1) / (float)n);
                    m.Quad(P(a, y0, off), P(b, y0, off), P(b, y1, off), P(a, y1, off), Vector3.forward);
                }
            }
            Band(0.03f, 0.97f, 0.03f, 0.07f, 0.008f);
            Band(0.03f, 0.97f, 0.93f, 0.97f, 0.008f);
            Band(0.03f, 0.055f, 0.07f, 0.93f, 0.008f);
            Band(0.945f, 0.97f, 0.07f, 0.93f, 0.008f);
            m.Paint(Dark(cloth, 0.62f));
            Band(0.08f, 0.92f, 0.1f, 0.9f, 0.008f);
            Vector3 At(float x, float y) => P(x, y, 0.022f);
            Color sky = Mix(d.Colors.OtherCloth, Color.white, 0.25f), ground = Mix(d.Colors.Leaf, d.Colors.Soil, 0.4f);
            switch (d.Variant)
            {
                case 0:   // a castle under the sun
                    m.Paint(sky); Band(0.1f, 0.9f, 0.13f, 0.65f, 0.013f);
                    m.Paint(ground); Band(0.1f, 0.9f, 0.65f, 0.87f, 0.013f);
                    m.Paint(d.Colors.PaleStone);
                    for (int i = 0; i < 3; i++)
                        Emblem(d, At(0.38f + i * 0.13f, 0.5f - (i == 1 ? 0.07f : 0f)), i == 1 ? 0.8f : 0.56f, 4, 0.008f);
                    m.Paint(d.Colors.OtherFlower);
                    Emblem(d, At(0.2f, 0.27f), 0.36f, 2, 0.008f);
                    break;
                case 1:   // a tree of life
                    m.Paint(d.Colors.Bark);
                    Strip(m, At(0.5f, 0.86f), At(0.5f, 0.45f), 0.1f, 0.008f);
                    for (int i = 0; i < 6; i++)
                        Strip(m, At(0.5f, 0.6f - i * 0.04f), At(0.5f + (i % 2 == 0 ? -1f : 1f) * (0.26f - i * 0.02f), 0.42f - i * 0.05f), 0.035f, 0.008f);
                    for (int i = 0; i < 16; i++)
                    {
                        float a = i * 67f, r = 0.07f + (i % 4) * 0.075f;
                        m.Paint(i % 5 == 0 ? d.Colors.Flower : d.Vary(d.Colors.Leaf, 0.2f));
                        PlateAt(m, Regular(6, i % 5 == 0 ? 0.05f : 0.1f), At(0.5f + Mathf.Sin(a) * r * 1.2f, 0.33f + Mathf.Cos(a) * r * 0.75f) + V(0f, 0f, 0.004f + i * 0.0006f), 0.006f);
                    }
                    break;
                case 2:   // sun, moon and stars
                    m.Paint(trim);
                    Emblem(d, At(0.3f, 0.45f), 0.72f, 2);
                    m.Paint(d.Colors.Linen);
                    Emblem(d, At(0.7f, 0.45f), 0.72f, 8);
                    for (int i = 0; i < 9; i++)
                        Star(m, At(0.16f + i * 0.085f, i % 2 == 0 ? 0.77f : 0.82f), 0.05f, 0.008f);
                    break;
                case 3:   // a knight and a dragon, as a weaver sees them
                    m.Paint(ground); Band(0.1f, 0.9f, 0.7f, 0.87f, 0.013f);
                    m.Paint(d.Colors.Leaf);
                    for (int i = 0; i < 7; i++)
                        Strip(m, At(0.86f - i * 0.055f, 0.6f - Mathf.Sin(i * 0.9f) * 0.12f), At(0.805f - i * 0.055f, 0.6f - Mathf.Sin((i + 1) * 0.9f) * 0.12f), 0.13f - i * 0.01f, 0.008f);
                    PlateAt(m, new[] { new Vector2(0f, 0f), new Vector2(0.3f, 0.32f), new Vector2(0.42f, 0.05f) }, At(0.66f, 0.5f), 0.008f);
                    m.Paint(d.Colors.Ember);
                    PlateAt(m, new[] { new Vector2(0f, 0.03f), new Vector2(0f, -0.03f), new Vector2(-0.24f, -0.1f), new Vector2(-0.2f, 0.06f) }, At(0.48f, 0.52f), 0.008f);
                    m.Paint(d.Colors.Steel);
                    Strip(m, At(0.25f, 0.7f), At(0.25f, 0.42f), 0.15f, 0.008f);
                    PlateAt(m, Regular(8, 0.07f), At(0.25f, 0.37f), 0.01f);
                    Strip(m, At(0.27f, 0.52f), At(0.38f, 0.36f), 0.03f, 0.012f);
                    m.Paint(d.Colors.Cloth);
                    PlateAt(m, Scaled(new[] { new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(1f, -0.3f), new Vector2(0f, -1f), new Vector2(-1f, -0.3f) }, 0.07f, 0.1f), At(0.2f, 0.54f), 0.02f);
                    break;
                case 4:   // diamonds
                    for (int i = 0; i < 5; i++)
                        for (int k = 0; k < 3; k++)
                        {
                            m.Paint((i + k) % 2 == 0 ? trim : d.Colors.OtherCloth);
                            PlateAt(m, Scaled(Diamond, 0.24f, 0.24f), At(0.18f + i * 0.16f, 0.26f + k * 0.24f), 0.008f);
                        }
                    break;
                default:   // the sign of the house
                    m.Paint(trim);
                    Emblem(d, At(0.5f, 0.48f), 1.15f, d.Dice.Between(0, 7));
                    break;
            }
            for (int i = 0; i < 15; i++)   // the fringe
                m.Paint(trim).Box(P(0.04f + i * 0.0657f, 1.02f, 0f), V(0.03f, 0.09f, 0.008f));
        }

        private static void ChurchBell(PropDesign d)
        {
            PropMesh m = d.Into;
            Color bronze = Mix(d.Colors.Brass, d.Colors.Copper, 0.4f), wood = d.Vary(d.Colors.DarkWood) * 1.2f;
            void Bell(Vector3 at, Vector3 euler)
            {
                m.Push(at, euler);
                m.Paint(d.Vary(bronze, 0.05f), Metal).Turn(V(0f, -0.62f, 0f), 12, 0.4f, 0f, 0.42f, 0.05f, 0.33f, 0.2f, 0.27f, 0.42f, 0.22f, 0.54f, 0.1f, 0.61f, 0.08f, 0.62f);
                m.Paint(d.Colors.Soot).Turn(V(0f, -0.625f, 0f), 12, 0.36f, 0f, 0.36f, 0.004f);
                m.Paint(Dark(bronze, 0.75f), Metal).Hoop(V(0f, -0.5f, 0f), 0.372f, 0.03f, 0.03f, 12).Hoop(V(0f, -0.18f, 0f), 0.275f, 0.02f, 0.02f, 12);
                m.Paint(d.Colors.Iron, Metal).Rod(V(0f, -0.4f, 0f), V(0.03f, -0.68f, 0f), 0.02f).Ball(V(0.03f, -0.7f, 0f), Vector3.one * 0.06f, 7, 4);
                m.Path(new[] { V(-0.07f, -0.02f, 0f), V(-0.06f, 0.08f, 0f), V(0.06f, 0.08f, 0f), V(0.07f, -0.02f, 0f) }, 0.022f, null, 5);
                m.Pop();
            }
            if (d.Variant == 0)
            {   // in its frame
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Vary(wood)).Box(V(s * 0.6f, 0.05f, 0f), V(0.14f, 0.1f, 1.04f));
                    m.Paint(d.Vary(wood)).Rod(V(s * 0.6f, 0.08f, -0.42f), V(s * 0.6f, 1.56f, -0.04f), 0.055f, null, 4).Rod(V(s * 0.6f, 0.08f, 0.42f), V(s * 0.6f, 1.56f, 0.04f), 0.055f, null, 4);
                    m.Box(V(s * 0.6f, 0.72f, 0f), V(0.09f, 0.09f, 0.6f));
                }
                m.Paint(wood).Box(V(0f, 1.62f, 0f), V(1.46f, 0.16f, 0.16f));
                m.Paint(d.Colors.Iron, Metal).Box(V(-0.2f, 1.62f, 0f), V(0.05f, 0.18f, 0.18f)).Box(V(0.2f, 1.62f, 0f), V(0.05f, 0.18f, 0.18f));
                Bell(V(0f, 1.48f, 0f), default);
                m.Paint(d.Colors.Rope).Path(new[] { V(0.03f, 0.74f, 0f), V(0.05f, 0.5f, 0.02f), V(0.03f, 0.28f, 0.05f) }, 0.014f);
                d.Block(1.4f, 1.7f, 0.9f);
            }
            else
            {   // fallen from the tower, among broken stones
                Bell(V(-0.2f, 0.68f, 0.05f), V(0f, 20f, 62f));
                m.Paint(wood).Box(V(0.36f, 0.14f, -0.24f), V(0.7f, 0.15f, 0.15f), V(0f, 28f, 14f));
                Stones(d, V(0f, 0f, 0f), 0.52f, 14, 0.08f, 0.24f, d.Colors.Stone);
                d.Block(V(0f, 0.4f, 0f), V(1.1f, 0.8f, 0.8f));
            }
        }
    }
}
