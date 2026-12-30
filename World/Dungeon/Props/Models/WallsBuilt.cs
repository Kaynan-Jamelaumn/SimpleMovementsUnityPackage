using System;
using UnityEngine;

namespace ProceduralDungeon
{
    // The architecture of the dungeons that were built with a plan: halls, churches, tombs, keeps, cells.
    public static partial class PropModels
    {
        // ------------------------------------------------------------------ a dungeon like in a book

        private static void ClassicWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = k.Stone, dark = Mix(k.Stone, k.DarkStone, 0.55f);
            w.Bay = 4.3f;
            w.Add(WallPart.Foot, "Plinth", 3, d => Blocks(d, w.Cell, d.Variant == 2 ? 3 : 2, 0.3f, 0.075f, dark));
            w.Add(WallPart.Band, "Ledge", 1, d => Moulding(d, w.Cell, stone, Matte, 0f, 0f, 0.05f, 0.035f, 0.05f, 0.11f, 0f, 0.15f));
            w.Add(WallPart.Top, "Cornice", 1, d =>
            {
                Moulding(d, w.Cell, stone, Matte, 0f, -0.16f, 0.1f, -0.16f, 0.13f, -0.13f, 0.13f, 0f);
                for (int i = 0; i < 2; i++)
                {   // corbels
                    d.Into.Paint(d.Vary(dark));
                    float x = (i - 0.5f) * w.Cell * 0.5f;
                    Raised(d.Into, Rect.MinMaxRect(x - 0.08f, -0.34f, x + 0.08f, -0.15f), 0f, 0.09f, 0.03f);
                }
            });
            const float tall = 4f;
            w.Add(WallPart.HalfColumn, "Half Column", 1, tall, 0.8f, 3.2f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Pier(m, 0.02f, 0.5f, 0.2f, 0f, 0.5f, 0.2f, 0.34f, 0.4f, 0.16f, 0.42f);
                m.Paint(k.Wall, OfWall);
                Pier(m, 0.035f, 0.36f, 0.14f, 0.4f, 0.36f, 0.14f, tall - 0.36f);
                m.Paint(stone);
                Pier(m, 0.02f, 0.4f, 0.16f, tall - 0.44f, 0.4f, 0.16f, tall - 0.38f, 0.36f, 0.14f, tall - 0.36f, 0.5f, 0.22f, tall - 0.2f, 0.5f, 0.22f, tall);
            });
            w.Add(WallPart.Corner, "Corner Stones", 1, tall, 0.8f, 3.2f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Edge(m, 0.03f, 0.16f, 0.1f, 0f, 0.16f, 0.1f, 0.34f, 0.12f, 0.07f, 0.4f);
                m.Paint(k.Wall, OfWall);
                Edge(m, 0.05f, 0.12f, 0.066f, 0.36f, 0.12f, 0.066f, tall - 0.34f);
                m.Paint(stone);
                Edge(m, 0.03f, 0.12f, 0.066f, tall - 0.36f, 0.17f, 0.15f, tall - 0.2f, 0.17f, 0.15f, tall);
            });
            w.Add(WallPart.Pillar, "Pillar", 1, tall, 0.8f, 3f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark).Turn(Vector3.zero, 4, 0.72f, 0f, 0.72f, 0.3f, 0.6f, 0.4f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 8, 0.45f, 0.36f, 0.45f, tall - 0.5f);
                m.Paint(stone).Turn(Vector3.zero, 8, 0.47f, tall - 0.62f, 0.52f, tall - 0.6f, 0.52f, tall - 0.54f, 0.47f, tall - 0.52f, 0.6f, tall - 0.24f);
                m.Turn(Vector3.zero, 4, 0.8f, tall - 0.24f, 0.8f, tall);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, k.Frame, OfTrim);
                Casing(d, o, 0.2f, 0.09f, 0.18f, stone, Matte, 0.36f, dark);
                // A keystone.
                OnFaces(d, o, m => Raised(m.Paint(d.Vary(k.PaleStone, 0.05f)), new[] { new Vector2(-0.1f, o.Gap - 0.05f), new Vector2(-0.16f, o.Gap + 0.24f), new Vector2(0.16f, o.Gap + 0.24f), new Vector2(0.1f, o.Gap - 0.05f) }, 0f, 0.13f, 0.015f));
            });
            w.Add(WallPart.Beam, "Beam", 1, d =>
            {
                d.Into.Paint(k.Frame, OfTrim);
                BeamOf(d.Into, 0.26f, 0.3f, 0.03f);
            });
            w.Feature("Barred Window", WallSpot.Bays, 1, new[] { 0.9f, 1.5f }, d => BarredWindow(d, 0.42f, d.Size, stone, new Color(0.3f, 0.42f, 0.62f), 0.45f), p =>
            {
                p.Bottom = w.BandHeight + 0.21f;
                p.Weight = 1.5f;
                p.Chance = 0.75f;
                p.Above = 0.26f;
            });
            w.Feature("Round Window", WallSpot.Bays, 1, new[] { 0.98f }, d =>
            {
                PropMesh m = d.Into;
                var middle = new Vector2(0f, 0.49f);
                Vector2[] pane = Regular(10, 0.36f, 18f, middle), frame = Regular(10, 0.49f, 18f, middle);
                m.Shine(new Color(0.3f, 0.42f, 0.62f), 0.45f);
                Flat(m, pane, 0.004f);
                m.Paint(d.Vary(stone));
                Framed(m, pane, frame, 0f, 0.1f, 0f, true);
                m.Paint(k.Iron, Metal);
                Bar(m, V(-0.36f, 0.49f, 0.05f), V(0.36f, 0.49f, 0.05f), 0.03f);
                Bar(m, V(0f, 0.13f, 0.05f), V(0f, 0.85f, 0.05f), 0.03f);
            }, p => { p.Bottom = w.BandHeight + 0.22f; p.Weight = 0.8f; p.Chance = 0.75f; p.Above = 0.26f; });
            w.Feature("Lion's Head", WallSpot.Bays, 1, new[] { 0.94f }, d => LionsHead(d, stone, dark), p => { p.Bottom = w.BandHeight + 0.24f; p.Weight = 0.8f; p.Chance = 0.75f; p.Above = 0.26f; });
            w.Feature("Blind Arch", WallSpot.OverDoors, 1, new[] { 0.8f }, d =>
            {
                Voussoirs(d, new Vector2(0f, -0.25f), 0.72f, 0.95f, 9, 0.07f, stone, -72f, 72f, 0.08f);
            }, p => { p.Bottom = w.BandHeight + 0.2f; p.Chance = 0.7f; p.Above = 0.2f; });
            Cracks(w, 0.03f);
            Bricks(w, 0.035f, Mix(k.Clay, k.DarkStone, 0.45f));
        }

        /// <summary>A lion of stone with a ring in its mouth.</summary>
        private static void LionsHead(PropDesign d, Color stone, Color dark)
        {
            PropMesh m = d.Into;
            var middle = new Vector2(0f, 0.47f);
            Vector2 P(float angle, float r) => middle + new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * r;
            // The mane: two rings of locks, the inner one before the outer one.
            m.Paint(dark);
            Raised(m, Regular(9, 0.33f, 20f, middle), 0f, 0.05f, 0.03f);
            for (int ring = 0; ring < 2; ring++)
                for (int i = 0; i < 9; i++)
                {
                    float a = (i + ring * 0.5f) * 40f, r = ring == 0 ? 0.47f : 0.38f;
                    m.Paint(d.Vary(ring == 0 ? dark : stone, 0.07f));
                    Vector2 left = P(a - 24f, 0.3f - ring * 0.08f), right = P(a + 24f, 0.3f - ring * 0.08f), tip = P(a + 6f, r);
                    float back = ring * 0.03f, front = 0.06f + ring * 0.045f;
                    Tri(m, V(left.x, left.y, back), V(P(a, 0.2f).x, P(a, 0.2f).y, front), V(tip.x, tip.y, back + 0.01f), Vector3.forward);
                    Tri(m, V(right.x, right.y, back), V(P(a, 0.2f).x, P(a, 0.2f).y, front), V(tip.x, tip.y, back + 0.01f), Vector3.forward);
                }
            m.Paint(stone);
            Raised(m, new[] { new Vector2(-0.2f, 0.62f), new Vector2(0f, 0.7f), new Vector2(0.2f, 0.62f), new Vector2(0.21f, 0.44f), new Vector2(0.1f, 0.28f), new Vector2(-0.1f, 0.28f), new Vector2(-0.21f, 0.44f) }, 0.04f, 0.15f, 0.04f);
            Raised(m, new[] { new Vector2(-0.05f, 0.62f), new Vector2(0.05f, 0.62f), new Vector2(0.09f, 0.44f), new Vector2(0.12f, 0.36f), new Vector2(0.08f, 0.29f), new Vector2(-0.08f, 0.29f), new Vector2(-0.12f, 0.36f), new Vector2(-0.09f, 0.44f) }, 0.14f, 0.2f, 0.025f);
            m.Paint(d.Colors.Soot);
            Flat(m, new[] { new Vector2(-0.045f, 0.44f), new Vector2(0.045f, 0.44f), new Vector2(0f, 0.39f) }, 0.203f);
            for (int s = -1; s <= 1; s += 2)
                Flat(m, new[] { new Vector2(s * 0.08f, 0.52f), new Vector2(s * 0.15f, 0.56f), new Vector2(s * 0.15f, 0.51f) }, 0.153f);
            m.Paint(d.Colors.Iron, Metal);
            Ring(m, V(0f, 0.2f, 0.17f), 0.11f, 0.018f, V(96f, 0f, 0f), 9);
        }

        /// <summary>A small arched window with bars, the night behind it.</summary>
        private static void BarredWindow(PropDesign d, float half, float height, Color stone, Color sky, float glow, int bars = 3)
        {
            PropMesh m = d.Into;
            float rise = half * 0.8f, spring = height - rise - 0.12f;
            Vector2[] pane = Moved(Arched(half, spring, rise, 4), 0f, 0.1f), frame = Moved(Arched(half, spring, rise, 4, 0.13f), 0f, 0.1f);
            m.Shine(sky, glow);
            Flat(m, pane, 0.004f);
            m.Paint(stone);
            Framed(m, pane, frame, 0f, 0.09f, 0f);
            m.Paint(d.Vary(stone));
            Raised(m, Rect.MinMaxRect(-half - 0.2f, 0f, half + 0.2f, 0.11f), 0f, 0.15f, 0.02f);
            m.Paint(d.Colors.Iron, Metal);
            for (int i = 0; i < bars; i++)
            {
                float x = Mathf.Lerp(-half, half, (i + 1f) / (bars + 1f)), top = 0.1f + spring + WallDetails.ArchCurve(x + half, half * 2f, rise);
                Bar(m, V(x, 0.1f, 0.05f), V(x, top, 0.05f), 0.026f);
            }
            for (int i = 1; i <= Mathf.Max(1, Mathf.RoundToInt(spring / 0.5f)); i++)
                Bar(m, V(-half, 0.1f + i * 0.42f, 0.05f), V(half, 0.1f + i * 0.42f, 0.05f), 0.022f);
        }

        /// <summary>A square bar before a wall: only the sides anybody sees.</summary>
        private static void Bar(PropMesh m, Vector3 from, Vector3 to, float thick)
        {
            Vector3 along = (to - from).normalized, side = Vector3.Cross(along, Vector3.forward).normalized * (thick * 0.5f), front = V(0f, 0f, thick * 0.5f);
            m.Quad(from - side + front, from + side + front, to + side + front, to - side + front, Vector3.forward);
            m.Quad(from - side - front, from - side + front, to - side + front, to - side - front, -side);
            m.Quad(from + side - front, from + side + front, to + side + front, to + side - front, side);
        }

        /// <summary>Cracks in the wall, thin as a finger.</summary>
        private static void Cracks(WallSet w, float chance, Color? color = null, float glow = 0f)
        {
            Color dark = color ?? Dark(w.Colors.Wall, 0.4f);
            w.Feature("Crack", WallSpot.Anywhere, 3, new[] { 1.3f }, d =>
            {
                PropMesh m = glow > 0f ? d.Into.Shine(dark, glow) : d.Into.Paint(dark);
                Crack(d, m, new Vector2(d.Dice.Between(-0.2f, 0.2f), 1.3f), -90f + d.Dice.Between(-18f, 18f), 0.032f, 1.3f, 2);
            }, p => { p.Bottom = 0.3f; p.Highest = 3f; p.Chance = chance; p.Weight = chance; p.Corridors = true; });
        }

        private static void Crack(PropDesign d, PropMesh m, Vector2 at, float angle, float width, float length, int twigs)
        {
            float walked = 0f, wide = width;
            while (walked < length)
            {
                float step = d.Dice.Between(0.1f, 0.24f), a = angle + d.Dice.Between(-42f, 42f), next = width * Mathf.Max(0.12f, 1f - (walked + step) / length);
                Vector2 to = at + new Vector2(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad)) * step;
                Stroke(m, at, to, wide, 0.004f, next);
                if (twigs > 0 && walked > length * 0.15f && d.Dice.Chance(0.4f))
                    Crack(d, m, to, angle + (d.Dice.Chance(0.5f) ? 58f : -58f), next * 0.8f, length * 0.3f, 0);
                at = to;
                wide = next;
                walked += step;
            }
        }

        /// <summary>Places where the plaster came off and the bricks show.</summary>
        private static void Bricks(WallSet w, float chance, Color brick)
        {
            w.Feature("Bare Bricks", WallSpot.Anywhere, 3, new[] { 0.9f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(Dark(brick, 0.5f));
                var edge = new Vector2[9];
                for (int i = 0; i < edge.Length; i++)
                {
                    float a = i * Mathf.PI * 2f / edge.Length;
                    edge[i] = new Vector2(Mathf.Cos(a) * 0.46f, Mathf.Sin(a) * 0.4f) * d.Dice.Between(0.82f, 1.05f) + new Vector2(0f, 0.45f);
                }
                Flat(m, edge, 0.0035f);
                for (int row = 0; row < 7; row++)
                    for (int i = -2; i <= 2; i++)
                    {
                        var at = new Vector2((i + (row % 2) * 0.5f) * 0.225f, 0.12f + row * 0.11f);
                        Vector2 off = at - new Vector2(0f, 0.45f);
                        if (new Vector2(off.x / 0.4f, off.y / 0.36f).magnitude > d.Dice.Between(0.72f, 0.98f))
                            continue;
                        m.Paint(d.Vary(brick, 0.2f));
                        Flat(m, new Rect(at.x - 0.104f, at.y - 0.046f, 0.208f, 0.092f), 0.008f);
                    }
            }, p => { p.Bottom = 0.5f; p.Highest = 3f; p.Chance = chance; p.Weight = chance; p.Corridors = true; });
        }

        // ------------------------------------------------------------------ a cathedral

        private static void CathedralWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = k.Stone, pale = k.PaleStone, dark = Mix(k.Stone, k.DarkStone, 0.5f);
            w.Bay = 4.4f;
            w.CorridorBay = 4.5f;
            w.Storey = 5.2f;
            w.BandHeight = w.Gap + 0.16f;
            w.Arches = true;
            w.ArchWidth = 0.42f;
            w.Add(WallPart.Foot, "Moulded Plinth", 1, d => Moulding(d, w.Cell, dark, Matte, 0.1f, 0f, 0.1f, 0.2f, 0.065f, 0.26f, 0.065f, 0.4f, 0f, 0.47f));
            w.Add(WallPart.Band, "String Course", 1, d => Moulding(d, w.Cell, pale, Matte, 0f, 0f, 0.04f, 0.01f, 0.08f, 0.07f, 0.08f, 0.1f, 0f, 0.2f));
            w.Add(WallPart.Top, "Cornice", 1, d => Moulding(d, w.Cell, pale, Matte, 0f, -0.3f, 0.05f, -0.28f, 0.05f, -0.2f, 0.13f, -0.1f, 0.13f, 0f));
            const float tall = 5f;
            w.Add(WallPart.HalfColumn, "Clustered Shafts", 1, tall, 1f, 4f, d =>
            {
                PropMesh m = d.Into;
                // Three shafts on one foot, their capitals under one slab.
                m.Paint(dark);
                Pier(m, 0.08f, 0.62f, 0.3f, 0f, 0.62f, 0.3f, 0.3f, 0.56f, 0.26f, 0.38f, 0.56f, 0.26f, 0.5f, 0.42f, 0.18f, 0.54f);
                foreach (float x in new[] { -0.15f, 0.15f, 0f })
                {
                    bool middle = x == 0f;
                    float r = middle ? 0.105f : 0.075f;
                    m.Paint(middle ? pale : stone);
                    HalfTurn(m, V(x, 0f, middle ? 0.09f : 0f), middle ? 5 : 4, middle ? 1f : 1.6f, r * 1.4f, 0.5f, r, 0.62f, r, tall - 0.62f, r * 1.3f, tall - 0.58f, r, tall - 0.54f, r * 1.7f, tall - 0.3f);
                }
                m.Paint(pale);
                Pier(m, 0.08f, 0.5f, 0.2f, tall - 0.3f, 0.64f, 0.32f, tall - 0.26f, 0.64f, 0.32f, tall - 0.12f, 0.58f, 0.27f, tall - 0.08f, 0.58f, 0.27f, tall);
            });
            w.Add(WallPart.Corner, "Corner Shaft", 1, tall, 1f, 4f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Edge(m, 0.04f, 0.16f, 0.13f, 0f, 0.16f, 0.13f, 0.44f, 0.1f, 0.05f, 0.52f);
                m.Paint(stone);
                Edge(m, 0.02f, 0.1f, 0.05f, 0.46f, 0.1f, 0.05f, tall - 0.4f);
                m.Paint(pale).Push(V(0.03f, 0f, 0.03f), V(0f, 45f, 0f));
                HalfTurn(m, Vector3.zero, 5, 1f, 0.11f, 0.48f, 0.078f, 0.58f, 0.078f, tall - 0.56f, 0.1f, tall - 0.52f, 0.078f, tall - 0.48f, 0.13f, tall - 0.3f);
                m.Pop();
                Edge(m, 0.05f, 0.14f, 0.1f, tall - 0.3f, 0.18f, 0.16f, tall - 0.24f, 0.18f, 0.16f, tall);
            });
            w.Add(WallPart.Pillar, "Clustered Pillar", 1, tall, 1f, 3.8f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark).Turn(Vector3.zero, 8, 0.66f, 0f, 0.66f, 0.26f, 0.58f, 0.34f, 0.58f, 0.46f, 0.52f, 0.5f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 8, 0.36f, 0.46f, 0.36f, tall - 0.4f);
                for (int i = 0; i < 4; i++)
                {
                    m.Paint(pale).Push(Vector3.zero, V(0f, i * 90f, 0f));
                    HalfTurn(m, V(0f, 0f, 0.32f), 5, 1f, 0.17f, 0.48f, 0.12f, 0.62f, 0.12f, tall - 0.72f, 0.15f, tall - 0.68f, 0.12f, tall - 0.63f, 0.21f, tall - 0.34f);
                    m.Pop();
                }
                m.Paint(pale).Turn(Vector3.zero, 8, 0.6f, tall - 0.34f, 0.7f, tall - 0.27f, 0.7f, tall - 0.12f, 0.64f, tall - 0.08f, 0.64f, tall);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, stone);
                // The way through it is a church door: shafts in the corners of the wall, a hood over it.
                Casing(d, o, 0.16f, 0.08f, 0.12f, stone, Matte, 0.46f, dark);
                OnFaces(d, o, m =>
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(pale).Push(V(s * (o.Half - 0.05f), 0f, -0.14f), V(0f, s * -45f, 0f));
                        HalfTurn(m, Vector3.zero, 4, 1f, 0.105f, 0f, 0.105f, 0.34f, 0.07f, 0.42f, 0.07f, o.Gap - 0.36f, 0.095f, o.Gap - 0.32f, 0.07f, o.Gap - 0.28f, 0.13f, o.Gap - 0.08f, 0.13f, o.Gap);
                        m.Pop();
                    }
                    m.Paint(pale);
                    Raised(m, Rect.MinMaxRect(-o.Half - 0.26f, o.Gap + 0.08f, o.Half + 0.26f, o.Gap + 0.18f), 0f, 0.15f, 0.04f);
                });
            });
            Color[] glass = { new Color(0.75f, 0.08f, 0.1f), new Color(0.1f, 0.22f, 0.8f), new Color(0.95f, 0.66f, 0.15f), new Color(0.12f, 0.5f, 0.28f), new Color(0.5f, 0.16f, 0.62f) };
            w.Feature("Stained Glass Window", WallSpot.Bays, 3, new[] { 1.35f, 2.1f, 3f, 4f }, d => StainedGlass(d, 0.5f, d.Size, stone, pale, glass), p =>
            {
                p.Bottom = w.BandHeight + 0.42f;
                p.Weight = 3f;
                p.Chance = 0.9f;
                p.Tallest = 4.6f;
                p.EveryStorey = true;
            });
            w.Feature("Saint In A Niche", WallSpot.Bays, 2, new[] { 1.75f }, d => SaintInNiche(d, stone, pale), p =>
            {
                p.Bottom = w.BandHeight + 0.42f;
                p.Weight = 0.7f;
                p.Chance = 0.9f;
                p.EveryStorey = true;
            });
            w.Feature("Rose Window", WallSpot.Gables, 2, new[] { 0f }, d => RoseWindow(d, 1f, stone, pale, glass), p => p.Chance = 1f);
            w.Feature("Tympanum", WallSpot.OverDoors, 2, new[] { 1.5f }, d => Tympanum(d, 1.1f, 1.5f, stone, pale), p => { p.Bottom = w.BandHeight + 0.3f; p.Chance = 0.9f; });
            Cracks(w, 0.012f);
        }

        /// <summary>A tall pointed window of coloured glass, lit from behind.</summary>
        private static void StainedGlass(PropDesign d, float half, float height, Color stone, Color pale, Color[] glass)
        {
            PropMesh m = d.Into;
            float rise = half * 1.55f, spring = height - rise - 0.2f, foot = 0.12f;
            Vector2[] pane = Moved(Arched(half, spring, rise, 5), 0f, foot), frame = Moved(Arched(half, spring, rise, 5, 0.1f), 0f, foot), hood = Moved(Arched(half, spring, rise, 5, 0.17f), 0f, foot);
            const float light = 1.15f;
            // One colour for the field, one for the signs in it, one for the border; gold everywhere.
            (Color field, Color sign, Color edge) = d.Variant % 3 == 0 ? (glass[1], glass[0], glass[0]) : d.Variant % 3 == 1 ? (glass[0], glass[1], glass[1]) : (glass[3], glass[4], glass[1]);
            Color gold = glass[2];
            m.Paint(d.Colors.Soot);
            Flat(m, pane, 0.003f);
            float inner = half - 0.085f;
            int rows = Mathf.Max(2, Mathf.RoundToInt((spring + rise * 0.25f) / 0.3f));
            float high = (spring + rise * 0.25f) / rows;
            for (int row = 0; row < rows; row++)
            {
                float y = foot + 0.02f + row * high;
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Shine(d.Vary(row % 2 == 0 ? edge : gold, 0.12f), light);
                    Flat(m, s < 0 ? Rect.MinMaxRect(-half + 0.012f, y, -inner - 0.008f, y + high - 0.016f) : Rect.MinMaxRect(inner + 0.008f, y, half - 0.012f, y + high - 0.016f), 0.007f);
                    var middle = new Vector2(s * inner * 0.5f, y + high * 0.5f - 0.008f);
                    float a = inner * 0.5f - 0.012f, b = high * 0.5f - 0.014f;
                    if ((row + (s > 0 ? 1 : 0)) % 2 == 0)
                    {
                        // A diamond in its four corners.
                        m.Shine(d.Vary(sign, 0.12f), light);
                        Flat(m, new[] { middle + new Vector2(0f, b), middle + new Vector2(a, 0f), middle + new Vector2(0f, -b), middle + new Vector2(-a, 0f) }, 0.007f);
                        m.Shine(d.Vary(field, 0.2f), light * 0.9f);
                        for (int c = 0; c < 4; c++)
                        {
                            float sx = c % 2 == 0 ? 1f : -1f, sy = c < 2 ? 1f : -1f;
                            Flat(m, new[] { middle + new Vector2(sx * a, sy * b), middle + new Vector2(sx * a, sy * 0.03f), middle + new Vector2(sx * 0.03f, sy * b) }, 0.007f);
                        }
                    }
                    else
                    {
                        m.Shine(d.Vary(field, 0.2f), light);
                        Flat(m, new Rect(middle.x - a, middle.y - b, a * 2f, b * 2f), 0.007f);
                        m.Shine(d.Vary(gold, 0.1f), light * 1.2f);
                        Flat(m, Regular(6, Mathf.Min(a, b) * 0.6f, 0f, middle), 0.009f);
                    }
                }
            }
            // The head: one big eye between two flames.
            float top = foot + 0.02f + rows * high, y1 = foot + spring + rise;
            m.Shine(d.Vary(field, 0.1f), light);
            Flat(m, new[] { new Vector2(-inner * 0.62f, top + 0.02f), new Vector2(inner * 0.62f, top + 0.02f), new Vector2(inner * 0.36f, Mathf.Lerp(top, y1, 0.55f)), new Vector2(0f, y1 - 0.1f), new Vector2(-inner * 0.36f, Mathf.Lerp(top, y1, 0.55f)) }, 0.006f);
            m.Shine(d.Vary(sign, 0.1f), light * 1.1f);
            Flat(m, Regular(8, inner * 0.29f, 0f, new Vector2(0f, Mathf.Lerp(top, y1, 0.36f))), 0.009f);
            m.Shine(d.Vary(gold, 0.1f), light * 1.25f);
            Flat(m, Regular(6, inner * 0.13f, 0f, new Vector2(0f, Mathf.Lerp(top, y1, 0.36f))), 0.011f);
            // Stone: the mullion, the frame, the hood, the sill.
            m.Paint(pale);
            Bar(m, V(0f, foot, 0.03f), V(0f, top + 0.01f, 0.03f), 0.05f);
            for (int s = -1; s <= 1; s += 2)
                Bar(m, V(0f, top - 0.01f, 0.03f), V(s * half * 0.62f, Mathf.Lerp(top, y1, 0.34f), 0.03f), 0.045f);
            m.Paint(stone);
            Framed(m, pane, frame, 0f, 0.07f, 0f);
            m.Paint(pale);
            Framed(m, frame, hood, 0f, 0.13f, 0.07f);
            Raised(m, Rect.MinMaxRect(-half - 0.13f, 0f, half + 0.13f, foot), 0f, 0.17f, 0.035f);
        }

        /// <summary>A saint of stone on a bracket, a dark niche behind, a little roof above.</summary>
        private static void SaintInNiche(PropDesign d, Color stone, Color pale)
        {
            PropMesh m = d.Into;
            const float half = 0.36f, spring = 1.02f, rise = 0.5f, foot = 0.16f;
            Vector2[] back = Moved(Arched(half, spring, rise, 5), 0f, foot), frame = Moved(Arched(half, spring, rise, 5, 0.09f), 0f, foot);
            m.Paint(Dark(stone, 0.42f));
            Flat(m, back, 0.004f);
            m.Paint(stone);
            Framed(m, back, frame, 0f, 0.12f, 0f);
            // The bracket.
            m.Paint(pale);
            HalfTurn(m, V(0f, -0.06f, 0f), 6, 0.8f, 0.04f, 0f, 0.2f, 0.12f, 0.3f, 0.16f, 0.3f, 0.22f, 0f, 0.225f);
            // The figure, its robe in folds, its hands before its chest.
            m.Push(V(0f, foot, 0.12f));
            Color robe = Mix(pale, stone, 0.25f);
            m.Paint(robe);
            HalfTurn(m, Vector3.zero, 6, 0.85f, 0.2f, 0f, 0.135f, 0.6f, 0.175f, 0.86f, 0.13f, 0.97f, 0.05f, 1f);
            for (int i = -1; i <= 1; i++)
                Raised(m.Paint(Dark(robe, 0.82f)), new[] { new Vector2(i * 0.09f - 0.014f, 0.03f), new Vector2(i * 0.06f, 0.6f), new Vector2(i * 0.09f + 0.014f, 0.03f) }, 0.1f, 0.175f - Mathf.Abs(i) * 0.03f, 0.004f);
            m.Paint(robe).Ball(V(0f, 1.1f, 0.03f), V(0.082f, 0.1f, 0.088f), 6, 4);
            for (int s = -1; s <= 1; s += 2)
                m.Paint(Dark(robe, 0.93f)).Path(new[] { V(s * 0.16f, 0.84f, 0.05f), V(s * 0.17f, 0.64f, 0.12f), V(s * 0.02f, 0.7f, 0.2f) }, 0.045f, 0.03f, 4);
            m.Paint(d.Colors.Gold, Metal);
            m.Push(V(0f, 1.13f, -0.05f));
            Framed(m, Regular(10, 0.135f), Regular(10, 0.165f), -0.01f, 0.012f, -0.01f, true);
            m.Pop();
            if (d.Variant == 0)
                Strip(m, V(-0.2f, 0.02f, 0.16f), V(-0.17f, 1.2f, 0.16f), 0.022f, 0.022f);
            else
                m.Paint(d.Colors.Cloth).Box(V(0.02f, 0.72f, 0.21f), V(0.16f, 0.2f, 0.04f), V(-12f, 0f, 0f));
            m.Pop();
            // The roof: a gable with a knob.
            m.Paint(pale);
            float y = foot + spring + rise;
            Strip(m, V(-half - 0.14f, y - 0.42f, 0.08f), V(0.02f, y + 0.12f, 0.08f), 0.08f, 0.16f);
            Strip(m, V(half + 0.14f, y - 0.42f, 0.08f), V(-0.02f, y + 0.12f, 0.08f), 0.08f, 0.16f);
            m.Ball(V(0f, y + 0.12f, 0.09f), V(0.055f, 0.07f, 0.055f), 6, 3);
        }

        /// <summary>A round window of coloured glass, its middle at the pivot.</summary>
        private static void RoseWindow(PropDesign d, float radius, Color stone, Color pale, Color[] glass)
        {
            PropMesh m = d.Into;
            const int petals = 12;
            const float light = 1.2f;
            m.Paint(d.Colors.Soot);
            Flat(m, Regular(24, radius * 0.9f), 0.003f);
            Vector2 P(float angle, float r) => new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * (r * radius);
            for (int i = 0; i < petals; i++)
            {
                float a = i * 360f / petals, half = 180f / petals;
                m.Shine(d.Vary(glass[(d.Variant + i) % 2], 0.1f), light);
                Flat(m, new[] { P(a - half * 0.5f, 0.3f), P(a - half * 0.72f, 0.56f), P(a - half * 0.42f, 0.66f), P(a, 0.7f), P(a + half * 0.42f, 0.66f), P(a + half * 0.72f, 0.56f), P(a + half * 0.5f, 0.3f) }, 0.007f);
                m.Shine(d.Vary(i % 2 == 0 ? glass[2] : glass[3], 0.1f), light);
                Flat(m, Regular(7, radius * 0.085f, 0f, P(a + half, 0.77f)), 0.007f);
                m.Paint(pale);
                Vector2 from = P(a + half, 0.24f), to = P(a + half, 0.66f);
                Bar(m, V(from.x, from.y, 0.03f), V(to.x, to.y, 0.03f), 0.036f);
            }
            m.Shine(d.Vary(glass[2], 0.06f), light * 1.3f);
            Flat(m, Regular(12, radius * 0.17f), 0.007f);
            m.Paint(pale);
            Framed(m, Regular(16, radius * 0.18f), Regular(16, radius * 0.25f), 0f, 0.07f, 0f, true);
            Framed(m, Regular(24, radius * 0.88f), Regular(24, radius * 0.95f), 0.05f, 0.09f, 0f, true);
            m.Paint(stone);
            Framed(m, Regular(24, radius * 0.95f), Regular(24, radius * 1.04f), 0f, 0.15f, 0.05f, true);
        }

        /// <summary>The field over a church door: a pointed arch with a sign in a round frame.</summary>
        private static void Tympanum(PropDesign d, float half, float height, Color stone, Color pale)
        {
            PropMesh m = d.Into;
            float rise = height - 0.16f;
            Vector2[] field = Arched(half - 0.16f, 0f, rise - 0.12f, 5), hood = Arched(half - 0.16f, 0f, rise - 0.12f, 5, 0.15f);
            m.Paint(Dark(stone, 0.8f));
            Flat(m, field, 0.006f);
            m.Paint(pale);
            Framed(m, field, hood, 0f, 0.13f, 0f);
            var middle = new Vector2(0f, rise * 0.42f);
            float r = Mathf.Min(half * 0.36f, rise * 0.3f);
            m.Paint(stone);
            Framed(m, Moved(Regular(12, r), middle.x, middle.y), Moved(Regular(12, r + 0.06f), middle.x, middle.y), 0f, 0.07f, 0f, true);
            m.Paint(d.Colors.Gold, Metal);
            Emblem(d, V(middle.x, middle.y, 0.03f), r * 1.5f, d.Variant == 0 ? 0 : 2, 0.04f);
            m.Paint(pale);
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 2; i++)
                    Raised(m, Regular(4, 0.085f, 0f, new Vector2(s * (r + 0.19f + i * 0.2f), 0.2f - i * 0.04f)), 0f, 0.05f, 0.04f);
        }
    }
}
