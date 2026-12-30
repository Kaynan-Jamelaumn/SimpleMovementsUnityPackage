using System;
using UnityEngine;

namespace ProceduralDungeon
{
    // The architecture of the places that water, fire, ice, roots, and older things got hold of; and of a tower, a town, a mine.
    public static partial class PropModels
    {
        // ------------------------------------------------------------------ mines in the deep caves

        private static void MineWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color wood = k.Wood, dark = k.DarkWood;
            w.Bay = 3.9f;
            w.CorridorBay = 4.5f;
            w.Add(WallPart.Foot, "Sleeper Beam", 4, d =>
            {
                Moulding(d, w.Cell, d.Vary(dark, 0.1f), Matte, 0.1f, 0f, 0.12f, 0.02f, 0.12f, 0.14f, 0.1f, 0.16f, 0f, 0.165f);
                // Rock that came down behind it.
                for (int i = 0; i < d.Variant; i++)
                {
                    float size = d.Dice.Between(0.08f, 0.15f);
                    d.Into.Paint(d.Vary(k.Rock, 0.14f));
                    Raised(d.Into, Moved(Regular(5, size, d.Dice.Between(0f, 72f)), d.Dice.Between(-0.5f, 0.5f), 0.16f + size * 0.25f), 0f, d.Dice.Between(0.05f, 0.1f), size * 0.4f);
                }
            });
            w.Add(WallPart.Band, "Lath", 2, d =>
            {
                Moulding(d, w.Cell, d.Vary(wood, 0.08f), Matte, 0f, 0f, 0.045f, 0.004f, 0.045f, 0.16f, 0f, 0.164f);
                d.Into.Paint(k.Iron, Metal);
                Stud(d.Into, new Vector2(d.Variant == 0 ? -0.5f : 0.42f, 0.05f), 0.045f, 0.018f, 0.01f);
                Stud(d.Into, new Vector2(d.Variant == 0 ? -0.46f : 0.46f, 0.115f), 0.045f, 0.018f, 0.01f);
            });
            w.Add(WallPart.Top, "Wall Plate", 2, d => Moulding(d, w.Cell, d.Vary(dark, 0.08f), Matte, 0f, -0.22f, 0.14f, -0.2f, 0.16f, -0.17f, 0.16f, 0f));
            const float tall = 4f;
            w.Add(WallPart.HalfColumn, "Mine Post", 2, tall, 0.5f, tall - 1.15f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(k.DarkStone);
                Pier(m, 0.05f, 0.42f, 0.27f, 0f, 0.38f, 0.24f, 0.14f, 0.22f, 0.17f, 0.17f);
                m.Paint(d.Vary(wood, 0.08f));
                Pier(m, 0.03f, 0.26f, 0.2f, 0.14f, 0.24f, 0.19f, tall - 0.26f);
                // A short beam on its head, carried by two braces.
                m.Paint(d.Vary(dark, 0.08f));
                Raised(m, Rect.MinMaxRect(-0.6f, tall - 0.27f, 0.6f, tall), 0f, 0.24f, 0.02f);
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Vary(wood, 0.12f));
                    Bar(m, V(s * 0.09f, tall - 0.95f, 0.1f), V(s * 0.5f, tall - 0.24f, 0.1f), 0.12f);
                }
                m.Paint(k.Iron, Metal);
                Pier(m, 0.03f, 0.25f, 0.195f, tall - 0.42f, 0.27f, 0.205f, tall - 0.415f, 0.27f, 0.205f, tall - 0.33f, 0.25f, 0.195f, tall - 0.325f);
            });
            w.Add(WallPart.Corner, "Corner Post", 1, tall, 0.4f, tall - 0.4f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(k.DarkStone);
                Edge(m, 0.04f, 0.17f, 0.17f, 0f, 0.16f, 0.15f, 0.16f, 0.12f, 0.1f, 0.19f);
                m.Paint(wood);
                Edge(m, 0.03f, 0.13f, 0.11f, 0.16f, 0.12f, 0.1f, tall - 0.26f);
                m.Paint(dark);
                Edge(m, 0.03f, 0.2f, 0.19f, tall - 0.27f, 0.2f, 0.19f, tall);
            });
            w.Add(WallPart.Pillar, "Pit Prop", 1, tall, 0.5f, tall - 1.15f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(k.DarkStone).Turn(Vector3.zero, 6, 0.44f, 0f, 0.4f, 0.16f, 0.24f, 0.2f);
                m.Paint(wood).Turn(Vector3.zero, 8, 0.24f, 0.16f, 0.21f, tall - 0.27f);
                m.Paint(dark).Box(V(0f, tall - 0.14f, 0f), V(1.4f, 0.27f, 0.28f));
                m.Box(V(0f, tall - 0.14f, 0f), V(0.27f, 0.26f, 1.4f));
                for (int i = 0; i < 4; i++)
                {
                    m.Paint(d.Vary(wood, 0.12f));
                    m.Rod(Round(i * 90f, 0.14f, tall - 1f), Round(i * 90f, 0.58f, tall - 0.24f), 0.065f, 0.065f, 4);
                }
                m.Paint(k.Iron, Metal);
                foreach (float y in new[] { 0.3f, tall - 1.12f })
                    m.Turn(V(0f, y, 0f), 8, 0.24f, 0f, 0.255f, 0.01f, 0.255f, 0.08f, 0.24f, 0.09f);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, k.Frame, OfTrim);
                Casing(d, o, 0.22f, 0.13f, 0.28f, wood, Matte, 0f);
                OnFaces(d, o, m =>
                {
                    // The cap sticks out on both sides; braces under it.
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(d.Vary(dark, 0.1f));
                        Bar(m, V(s * (o.Half + 0.1f), o.Gap - 0.56f, 0.15f), V(s * (o.Half - 0.42f), o.Gap + 0.03f, 0.15f), 0.1f);
                        m.Paint(k.Iron, Metal);
                        for (int i = 0; i < 2; i++)
                            Stud(m, new Vector2(s * (o.Half + 0.1f), o.Gap + 0.05f + i * 0.13f), 0.142f, 0.028f, 0.016f);
                    }
                });
            });
            w.Add(WallPart.Beam, "Round Timber", 3, d =>
            {
                d.Into.Paint(d.Vary(wood, 0.12f));
                BeamOf(d.Into, 0.28f, 0.28f, 0.08f);
            });
            w.Feature("Boarded Wall", WallSpot.Bays, 3, new[] { 1.5f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(Dark(k.Wall, 0.35f));
                Patch(d, m, new Vector2(0f, 0.75f), 0.95f, 0.72f, 0.004f, 10, 0.2f);
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Vary(dark, 0.1f));
                    Raised(m, Rect.MinMaxRect(s * 0.68f - 0.07f, 0f, s * 0.68f + 0.07f, 1.5f), 0f, 0.05f, 0.012f);
                }
                for (int i = 0; i < 5; i++)
                {
                    float y = 0.16f + i * 0.29f, tilt = d.Dice.Between(-0.045f, 0.045f), a = -d.Dice.Between(0.84f, 1f), b = d.Dice.Between(0.84f, 1f);
                    if (i == d.Variant + 1)
                        b = d.Dice.Between(-0.1f, 0.3f);   // broken off
                    m.Paint(d.Vary(wood, 0.16f));
                    Raised(m, new[] { new Vector2(a, y - 0.1f - tilt), new Vector2(a, y + 0.1f - tilt), new Vector2(b, y + 0.1f + tilt), new Vector2(b + (i == d.Variant + 1 ? 0.12f : 0f), y - 0.1f + tilt) }, 0.05f, 0.085f, 0.008f);
                }
            }, p => { p.Bottom = w.BandHeight + 0.4f; p.Weight = 1f; p.Chance = 0.5f; p.Above = 0.3f; });
            w.Feature("Crossed Picks", WallSpot.OverDoors, 1, new[] { 0.72f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(d.Vary(wood));
                Raised(m, Rect.MinMaxRect(-0.6f, 0.06f, 0.6f, 0.62f), 0f, 0.045f, 0.012f);
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(k.PaleWood);
                    Bar(m, V(-s * 0.3f, 0.02f, 0.07f), V(s * 0.24f, 0.6f, 0.07f), 0.045f);
                    m.Paint(k.Steel, Metal);
                    Vector2 head = new Vector2(s * 0.25f, 0.61f), along = new Vector2(-s * 0.71f, 0.71f);
                    for (int e = -1; e <= 1; e += 2)
                    {
                        Vector2 middle = head + along * (e * 0.17f), tip = head + along * (e * 0.3f) - new Vector2(s * 0.71f, 0.71f) * 0.07f;
                        Stroke(m, head, middle, 0.06f, 0.1f, 0.05f);
                        Stroke(m, middle, tip, 0.05f, 0.1f, 0.008f);
                    }
                }
            }, p => { p.Bottom = w.BandHeight + 0.34f; p.Chance = 0.75f; p.Above = 0.2f; });
            // What they were digging for.
            w.Feature("Seam Of Ore", WallSpot.Anywhere, 4, new[] { 1.1f }, d =>
            {
                Color ore = d.Pick(k.Gold, k.Copper, k.Crystal, k.Silver);
                bool glows = ore == k.Crystal;
                PropMesh m = d.Into;
                m.Paint(Dark(k.Wall, 0.5f));
                float lean = d.Dice.Between(-0.35f, 0.35f);
                for (int i = 0; i < 4; i++)
                    Patch(d, m, new Vector2(lean * (i - 1.5f) * 0.5f, 0.16f + i * 0.26f), d.Dice.Between(0.16f, 0.27f), 0.2f, 0.0035f + i * 0.0004f, 7);
                for (int i = 0; i < 9; i++)
                {
                    float t = (i + 0.5f) / 9f;
                    if (glows)
                        m.Shine(d.Vary(ore, 0.15f), 0.8f);
                    else
                        m.Paint(d.Vary(ore, 0.2f), Metal);
                    Stud(m, new Vector2(lean * (t * 4f - 2f) * 0.5f + d.Dice.Between(-0.12f, 0.12f), 0.08f + t * 0.94f), 0.004f, d.Dice.Between(0.025f, 0.055f), d.Dice.Between(0.02f, 0.04f));
                }
            }, p => { p.Bottom = 0.3f; p.Highest = 2.2f; p.Chance = 0.07f; p.Weight = 0.05f; p.Corridors = true; });
            w.Feature("Pick Marks", WallSpot.Anywhere, 3, new[] { 0.9f }, d =>
            {
                PropMesh m = d.Into;
                for (int i = 0; i < 11; i++)
                {
                    m.Paint(d.Dice.Chance(0.5f) ? Light(k.Wall, 0.22f) : Dark(k.Wall, 0.6f));
                    var at = new Vector2(d.Dice.Between(-0.5f, 0.5f), d.Dice.Between(0.1f, 0.8f));
                    Stroke(m, at, at + new Vector2(d.Dice.Between(-0.06f, 0.06f), d.Dice.Between(0.1f, 0.2f)), 0.03f, 0.004f, 0.006f);
                }
            }, p => { p.Bottom = 0.4f; p.Highest = 2.4f; p.Chance = 0.07f; p.Weight = 0.05f; p.Corridors = true; });
            Cracks(w, 0.02f);
        }

        // ------------------------------------------------------------------ a temple under the sea

        private static void TempleWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color pale = Mix(k.PaleStone, new Color(0.82f, 0.88f, 0.84f), 0.35f), dark = Mix(k.Stone, k.DarkStone, 0.5f), sea = new Color(0.07f, 0.33f, 0.4f), deep = new Color(0.04f, 0.16f, 0.24f);
            Color weed = Mix(k.Moss, sea, 0.35f), gold = k.Gold;
            w.Bay = 4.3f;
            w.Add(WallPart.Foot, "Stepped Plinth", 3, d =>
            {
                Moulding(d, w.Cell, dark, Matte, 0.13f, 0f, 0.13f, 0.14f, 0.07f, 0.14f, 0.07f, 0.3f, 0f, 0.32f);
                // Weed as high as the water stood.
                float x = -w.Cell * 0.5f;
                for (int i = 0; i < 3; i++)
                {
                    float wide = d.Dice.Between(0.12f, 0.3f), at = x + (i + d.Dice.Between(0.2f, 0.8f)) * w.Cell / 3f, high = d.Dice.Between(0.06f, 0.13f);
                    float a = Mathf.Max(x, at - wide), b = Mathf.Min(-x, at + wide);
                    d.Into.Paint(d.Vary(weed, 0.2f), Glossy);
                    Flat(d.Into, new[] { new Vector2(a, 0f), new Vector2(b, 0f), new Vector2(b - 0.05f, high * 0.7f), new Vector2((a + b) * 0.5f, high), new Vector2(a + 0.04f, high * 0.6f) }, 0.133f);
                }
            });
            w.Add(WallPart.Band, "Frieze Of Waves", 1, d =>
            {
                Moulding(d, w.Cell, pale, Matte, 0f, 0f, 0.05f, 0.01f, 0.05f, 0.36f, 0f, 0.38f);
                const int waves = 4;
                float each = w.Cell / waves;
                d.Into.Paint(sea);
                Flat(d.Into, Rect.MinMaxRect(-w.Cell * 0.5f, 0.04f, w.Cell * 0.5f, 0.1f), 0.053f);
                for (int i = 0; i < waves; i++)
                {
                    float x = -w.Cell * 0.5f + i * each;
                    Flat(d.Into, new[] { new Vector2(x, 0.1f), new Vector2(x + each * 0.94f, 0.1f), new Vector2(x + each * 0.64f, 0.15f), new Vector2(x + each * 0.5f, 0.22f), new Vector2(x + each * 0.46f, 0.29f), new Vector2(x + each * 0.24f, 0.2f) }, 0.053f);
                    Stroke(d.Into, new Vector2(x + each * 0.48f, 0.27f), new Vector2(x + each * 0.82f, 0.275f), 0.05f, 0.0535f, 0.035f);
                    Stroke(d.Into, new Vector2(x + each * 0.8f, 0.28f), new Vector2(x + each * 0.86f, 0.2f), 0.035f, 0.054f, 0.012f);
                }
            });
            w.Add(WallPart.Top, "Toothed Cornice", 1, d =>
            {
                Moulding(d, w.Cell, pale, Matte, 0f, -0.34f, 0.035f, -0.32f, 0.035f, -0.17f, 0.13f, -0.15f, 0.13f, 0f);
                d.Into.Paint(Dark(pale, 0.86f));
                for (int i = 0; i < 4; i++)
                {
                    float x = (i - 1.5f) * w.Cell / 4f;
                    Dentil(d.Into, Rect.MinMaxRect(x - 0.075f, -0.29f, x + 0.075f, -0.16f), 0.03f, 0.1f);
                }
            });
            const float tall = 4.4f;
            w.Add(WallPart.HalfColumn, "Lotus Half Column", 1, tall, 0.7f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Pier(m, 0.02f, 0.6f, 0.29f, 0f, 0.6f, 0.29f, 0.3f, 0.5f, 0.25f, 0.32f);
                m.Paint(pale);
                HalfTurn(m, V(0f, 0f, 0.02f), 6, 0.95f, 0.24f, 0.3f, 0.25f, 0.37f, 0.23f, 0.44f, 0.2f, 0.46f);
                m.Paint(k.Wall, OfWall);
                HalfTurn(m, V(0f, 0f, 0.02f), 6, 0.95f, 0.2f, 0.44f, 0.165f, tall - 0.78f);
                m.Paint(gold, Metal);
                HalfTurn(m, V(0f, 0f, 0.02f), 6, 0.95f, 0.165f, tall - 0.79f, 0.19f, tall - 0.77f, 0.19f, tall - 0.71f, 0.165f, tall - 0.69f);
                Lotus(d, V(0f, tall - 0.7f, 0.02f), 0.165f, 0.3f, 0.54f, 3, sea, pale);
                m.Paint(pale);
                Pier(m, 0.02f, 0.5f, 0.24f, tall - 0.17f, 0.66f, 0.33f, tall - 0.15f, 0.66f, 0.33f, tall);
            });
            w.Add(WallPart.Corner, "Corner Shaft", 1, tall, 0.7f, tall - 0.8f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Edge(m, 0.03f, 0.19f, 0.17f, 0f, 0.19f, 0.17f, 0.3f, 0.14f, 0.1f, 0.33f);
                m.Paint(k.Wall, OfWall);
                Edge(m, 0.09f, 0.13f, 0.09f, 0.32f, 0.13f, 0.09f, tall - 0.4f);
                m.Paint(gold, Metal);
                Edge(m, 0.07f, 0.14f, 0.1f, tall - 0.6f, 0.15f, 0.11f, tall - 0.59f, 0.15f, 0.11f, tall - 0.54f, 0.14f, 0.1f, tall - 0.53f);
                m.Paint(pale);
                Edge(m, 0.03f, 0.13f, 0.09f, tall - 0.4f, 0.19f, 0.17f, tall - 0.18f, 0.19f, 0.17f, tall);
            });
            w.Add(WallPart.Pillar, "Lotus Column", 1, tall, 0.8f, tall - 1.1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark).Turn(Vector3.zero, 4, 0.86f, 0f, 0.86f, 0.24f, 0.74f, 0.27f);
                m.Paint(pale).Turn(Vector3.zero, 10, 0.5f, 0.25f, 0.53f, 0.34f, 0.49f, 0.42f, 0.43f, 0.46f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 10, 0.43f, 0.44f, 0.35f, tall - 0.86f);
                m.Paint(gold, Metal).Turn(Vector3.zero, 10, 0.35f, tall - 0.87f, 0.385f, tall - 0.85f, 0.385f, tall - 0.77f, 0.35f, tall - 0.75f);
                for (int i = 0; i < 2; i++)
                {
                    m.Push(Vector3.zero, V(0f, i * 180f, 0f));
                    Lotus(d, V(0f, tall - 0.76f, 0f), 0.35f, 0.56f, 0.6f, 4, sea, pale);
                    m.Pop();
                }
                m.Paint(pale).Turn(Vector3.zero, 4, 0.7f, tall - 0.18f, 0.86f, tall - 0.16f, 0.86f, tall);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, pale);
                Casing(d, o, 0.26f, 0.09f, 0.24f, pale, Matte, 0.36f, dark);
                OnFaces(d, o, m =>
                {
                    // Blue stone let into it, and pearls.
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float a = s * (o.Half + 0.05f), b = s * (o.Half + 0.17f);
                        m.Paint(sea, Glossy);
                        Flat(m, Rect.MinMaxRect(Mathf.Min(a, b), 0.5f, Mathf.Max(a, b), o.Gap - 0.16f), 0.094f);
                        m.Paint(gold, Metal);
                        for (int i = 0; i < 4; i++)
                            Stud(m, new Vector2(s * (o.Half + 0.11f), 0.75f + i * (o.Gap - 1.15f) / 3f), 0.094f, 0.045f, 0.03f);
                    }
                    m.Paint(sea, Glossy);
                    Flat(m, Rect.MinMaxRect(-o.Half + 0.05f, o.Gap + 0.05f, o.Half - 0.05f, o.Gap + 0.16f), 0.106f);
                    if (!o.Wide)
                        return;
                    m.Paint(gold, Metal);
                    for (int i = -1; i <= 1; i += 2)
                        for (int n = 1; n <= 3; n++)
                            Stud(m, new Vector2(i * (0.2f + n * 0.26f), o.Gap + 0.105f), 0.106f, 0.045f, 0.03f);
                });
            });
            w.Add(WallPart.Beam, "Stone Beam", 1, d =>
            {
                d.Into.Paint(pale);
                BeamOf(d.Into, 0.36f, 0.32f, 0.03f);
                d.Into.Paint(sea);
                for (int s = -1; s <= 1; s += 2)
                    d.Into.Quad(V(-0.5f, -0.22f, s * 0.183f), V(0.5f, -0.22f, s * 0.183f), V(0.5f, -0.1f, s * 0.183f), V(-0.5f, -0.1f, s * 0.183f), V(0f, 0f, s));
            });
            w.Feature("Sea Medallion", WallSpot.Bays, 4, new[] { 1.3f }, d => SeaMedallion(d, d.Variant, pale, deep, sea), p => { p.Bottom = w.BandHeight + 0.62f; p.Chance = 0.7f; p.Above = 0.45f; });
            w.Feature("Great Shell", WallSpot.OverDoors, 1, new[] { 0.95f }, d => Shell(d, V(0f, 0.04f, 0f), 0.86f, 7, pale, sea), p => { p.Bottom = w.BandHeight + 0.42f; p.Chance = 0.85f; p.Above = 0.3f; });
            w.Feature("Coral", WallSpot.Anywhere, 4, new[] { 0.8f }, d =>
            {
                PropMesh m = d.Into;
                Color coral = d.Variant == 0 ? k.Coral : d.Variant == 1 ? k.Flower : d.Variant == 2 ? k.OtherFlower : k.Fungus;
                for (int i = 0; i < 3; i++)
                    Branch(d, new Vector2((i - 1) * 0.06f, 0f), (i - 1) * 32f + d.Dice.Between(-8f, 8f), d.Dice.Between(0.24f, 0.36f), 0.05f, 2, coral, 0.02f + i * 0.012f);
                m.Paint(d.Vary(weed, 0.2f));
                Patch(d, m, new Vector2(0f, 0.02f), 0.2f, 0.09f, 0.055f, 7);
            }, p => { p.Bottom = 0.34f; p.Highest = 2f; p.Chance = 0.04f; p.Weight = 0.04f; });
            w.Feature("Barnacles", WallSpot.Anywhere, 3, new[] { 0.5f }, d =>
            {
                for (int i = 0; i < 12; i++)
                {
                    float r = Mathf.Sqrt(d.Dice.Between(0f, 1f)) * 0.3f, a = d.Dice.Between(0f, 6.28f), size = d.Dice.Between(0.03f, 0.06f);
                    d.Into.Paint(d.Vary(k.PaleStone, 0.16f));
                    Stud(d.Into, new Vector2(Mathf.Cos(a) * r, 0.25f + Mathf.Sin(a) * r * 0.75f), 0f, size, size * 0.7f);
                }
            }, p => { p.Bottom = 0.35f; p.Highest = 1.5f; p.Chance = 0.05f; p.Weight = 0.05f; p.Corridors = true; });
            Damp(w, 0.05f, Mix(Dark(k.Wall, 0.6f), weed, 0.45f));
            Cracks(w, 0.02f);
        }

        /// <summary>A capital like a flower: a bell with petals round it, the front half of it.</summary>
        private static void Lotus(PropDesign d, Vector3 foot, float low, float high, float height, int petals, Color bell, Color petal)
        {
            PropMesh m = d.Into;
            m.Paint(bell);
            HalfTurn(m, foot, petals * 2, 0.95f, low, 0f, low * 1.05f, height * 0.3f, high * 0.72f, height * 0.72f, high, height);
            for (int i = 0; i <= petals; i++)
            {
                float a = -90f + i * 180f / petals, half = 80f / petals;
                Vector3 P(float turn, float radius, float y)
                {
                    float at = Mathf.Clamp(a + turn, -90f, 90f);
                    Vector3 p = Round(at, radius, y);
                    return foot + V(p.x, p.y, p.z * 0.95f);
                }
                m.Paint(d.Vary(petal, 0.06f));
                Vector3 front = Round(a, 1f, -0.2f);
                m.Quad(P(-half, low * 1.03f + 0.012f, height * 0.04f), P(half, low * 1.03f + 0.012f, height * 0.04f), P(half * 0.75f, high * 0.62f + 0.03f, height * 0.6f), P(-half * 0.75f, high * 0.62f + 0.03f, height * 0.6f), front);
                Tri(m, P(-half * 0.75f, high * 0.62f + 0.03f, height * 0.6f), P(half * 0.75f, high * 0.62f + 0.03f, height * 0.6f), P(0f, high + 0.035f, height * 0.93f), front);
            }
        }

        /// <summary>A scallop: ribs like a fan over a point.</summary>
        private static void Shell(PropDesign d, Vector3 at, float radius, int ribs, Color pale, Color groove)
        {
            PropMesh m = d.Into;
            const float open = 164f;
            for (int i = 0; i < ribs; i++)
            {
                float a = -open * 0.5f + i * open / ribs + 1f, b = a + open / ribs - 2f, middle = (a + b) * 0.5f, z = at.z + 0.13f;
                Vector2 P(float angle, float r) => new Vector2(at.x + Mathf.Sin(angle * Mathf.Deg2Rad) * r, at.y + 0.1f + Mathf.Cos(angle * Mathf.Deg2Rad) * r * 0.92f);
                m.Paint(d.Vary(Mix(pale, groove, 0.12f), 0.05f), Glossy);
                Vector2 a0 = P(a, radius * 0.14f), a1 = P(a, radius * 0.9f), top = P(middle, radius), b1 = P(b, radius * 0.9f), b0 = P(b, radius * 0.14f), crest = P(middle, radius * 0.88f), root = P(middle, radius * 0.14f);
                Vector3 N(Vector2 p, float depth) => V(p.x, p.y, at.z + depth);
                m.Quad(N(a0, 0.05f), N(a1, 0.02f), N(crest, 0.13f), N(root, 0.09f), V(a1.x - b1.x, a1.y - b1.y, 0.4f));
                m.Quad(N(b0, 0.05f), N(b1, 0.02f), N(crest, 0.13f), N(root, 0.09f), V(b1.x - a1.x, b1.y - a1.y, 0.4f));
                Tri(m, N(a1, 0.02f), N(crest, 0.13f), N(top, 0.02f), V(0f, 0.3f, 1f));
                Tri(m, N(b1, 0.02f), N(crest, 0.13f), N(top, 0.02f), V(0f, 0.3f, 1f));
            }
            m.Paint(pale, Glossy);
            Raised(m, new[] { new Vector2(at.x - 0.26f, at.y), new Vector2(at.x - 0.14f, at.y + 0.2f), new Vector2(at.x + 0.14f, at.y + 0.2f), new Vector2(at.x + 0.26f, at.y) }, at.z, at.z + 0.12f, 0.03f);
        }

        private static void SeaMedallion(PropDesign d, int which, Color pale, Color deep, Color sea)
        {
            PropMesh m = d.Into;
            const float middle = 0.65f, r = 0.52f;
            m.Paint(deep, Glossy);
            Flat(m, Moved(Regular(12, r, 15f), 0f, middle), 0.006f);
            m.Paint(pale);
            Framed(m, Moved(Regular(12, r, 15f), 0f, middle), Moved(Regular(12, r + 0.13f, 15f), 0f, middle), 0f, 0.075f, 0.006f, true);
            Color own = d.Vary(which % 2 == 0 ? pale : d.Colors.Gold, 0.05f);
            PaintFinish finish = which % 2 == 0 ? Matte : Metal;
            m.Paint(own, finish);
            switch (which)
            {
                case 0:   // a fish that jumps
                    m.Push(V(0f, middle, 0f), V(0f, 0f, 24f));
                    Raised(m, new[] { new Vector2(-0.24f, 0.01f), new Vector2(-0.06f, 0.14f), new Vector2(0.18f, 0.12f), new Vector2(0.36f, 0f), new Vector2(0.18f, -0.1f), new Vector2(-0.06f, -0.1f) }, 0.006f, 0.07f, 0.05f);
                    Raised(m, new[] { new Vector2(-0.2f, 0.01f), new Vector2(-0.42f, 0.17f), new Vector2(-0.35f, 0.01f) }, 0.006f, 0.045f, 0.015f);
                    Raised(m, new[] { new Vector2(-0.2f, 0.01f), new Vector2(-0.35f, 0.01f), new Vector2(-0.42f, -0.15f) }, 0.006f, 0.045f, 0.015f);
                    Raised(m, new[] { new Vector2(-0.04f, 0.13f), new Vector2(-0.02f, 0.27f), new Vector2(0.14f, 0.12f) }, 0.006f, 0.04f, 0.012f);
                    m.Paint(deep);
                    Flat(m, Regular(6, 0.026f, 0f, new Vector2(0.21f, 0.035f)), 0.073f);
                    m.Pop();
                    break;
                case 1:   // a trident
                    Bar(m, V(0f, middle - 0.42f, 0.03f), V(0f, middle + 0.42f, 0.03f), 0.05f);
                    Bar(m, V(-0.2f, middle + 0.06f, 0.03f), V(0.2f, middle + 0.06f, 0.03f), 0.05f);
                    for (int s = -1; s <= 1; s++)
                    {
                        if (s != 0)
                            Bar(m, V(s * 0.2f, middle + 0.05f, 0.03f), V(s * 0.2f, middle + 0.3f, 0.03f), 0.045f);
                        float top = middle + (s == 0 ? 0.36f : 0.26f);
                        Raised(m, new[] { new Vector2(s * 0.2f - 0.07f, top), new Vector2(s * 0.2f, top + 0.16f), new Vector2(s * 0.2f + 0.07f, top) }, 0.02f, 0.06f, 0.01f);
                    }
                    break;
                case 2:   // a shell
                    m.Push(V(0f, middle - 0.34f, 0.01f), default, 0.66f);
                    Shell(d, Vector3.zero, 0.95f, 5, pale, sea);
                    m.Pop();
                    break;
                default:   // a star of the sea
                    for (int i = 0; i < 5; i++)
                    {
                        float a = i * 72f;
                        Vector2 P(float angle, float radius) => new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * radius + new Vector2(0f, middle);
                        Vector2 tip = P(a, 0.42f), l = P(a - 36f, 0.15f), n = P(a + 36f, 0.15f);
                        Tri(m, V(0f, middle, 0.085f), V(l.x, l.y, 0.02f), V(tip.x, tip.y, 0.03f), V(l.x - n.x, l.y - n.y, 0.6f));
                        Tri(m, V(0f, middle, 0.085f), V(n.x, n.y, 0.02f), V(tip.x, tip.y, 0.03f), V(n.x - l.x, n.y - l.y, 0.6f));
                    }
                    break;
            }
        }

        /// <summary>Something that branches out flat over a wall: coral, a root, frost. Angles from straight up.</summary>
        private static void Branch(PropDesign d, Vector2 from, float angle, float length, float thick, int twice, Color color, float z)
        {
            Vector2 to = from + new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * length;
            d.Into.Paint(d.Vary(color, 0.1f));
            Stroke(d.Into, from, to, thick, z, thick * 0.6f);
            if (twice <= 0)
                return;
            for (int s = -1; s <= 1; s += 2)
                Branch(d, Vector2.Lerp(from, to, d.Dice.Between(0.7f, 1f)), angle + s * d.Dice.Between(20f, 44f), length * d.Dice.Between(0.55f, 0.8f), thick * 0.62f, twice - 1, color, z + 0.004f);
        }

        // ------------------------------------------------------------------ a forge of fire

        private static void ForgeWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color iron = Mix(k.Iron, k.Soot, 0.25f), basalt = Mix(k.DarkStone, k.Soot, 0.35f), hot = k.Lava, rust = k.Rust;
            w.Bay = 4.3f;
            w.CorridorBay = 5f;
            w.BandInCorridors = true;
            w.Add(WallPart.Foot, "Iron Skirting", 1, d =>
            {
                Moulding(d, w.Cell, iron, Metal, 0.1f, 0f, 0.1f, 0.24f, 0.06f, 0.27f, 0f, 0.27f);
                d.Into.Paint(Light(iron, 0.2f), Metal);
                for (int i = 0; i < 2; i++)
                    Stud(d.Into, new Vector2((i - 0.5f) * w.Cell * 0.5f, 0.12f), 0.1f, 0.03f, 0.02f);
                // Heat behind it.
                d.Into.Shine(hot, 1.3f);
                Flat(d.Into, Rect.MinMaxRect(-w.Cell * 0.5f, 0.272f, w.Cell * 0.5f, 0.3f), 0.004f);
            });
            w.Add(WallPart.Band, "Pipes", 3, d =>
            {
                // Two of them, one over the other, with a flange here and there.
                Moulding(d, w.Cell, d.Colors.Copper, Metal, 0.03f, 0f, 0.1f, 0.015f, 0.13f, 0.07f, 0.1f, 0.125f, 0.03f, 0.14f);
                Moulding(d, w.Cell, iron, Metal, 0.02f, 0.18f, 0.065f, 0.19f, 0.085f, 0.23f, 0.065f, 0.27f, 0.02f, 0.28f);
                if (d.Variant == 0)
                    return;
                float x = d.Variant == 1 ? -0.42f : 0.36f;
                d.Into.Paint(rust, Metal);
                Raised(d.Into, Rect.MinMaxRect(x - 0.035f, -0.03f, x + 0.035f, 0.17f), 0f, 0.155f, 0.02f);
                if (d.Variant == 2)
                    Raised(d.Into, Rect.MinMaxRect(x - 0.3f, 0.155f, x - 0.24f, 0.305f), 0f, 0.105f, 0.015f);
            });
            w.Add(WallPart.Top, "Girder", 1, d =>
            {
                Moulding(d, w.Cell, iron, Metal, 0f, -0.32f, 0.14f, -0.32f, 0.14f, -0.27f, 0.04f, -0.27f, 0.04f, -0.05f, 0.14f, -0.05f, 0.14f, 0f);
                d.Into.Paint(Light(iron, 0.2f), Metal);
                for (int i = 0; i < 3; i++)
                    Stud(d.Into, new Vector2((i - 1) * w.Cell / 3f, -0.16f), 0.04f, 0.03f, 0.02f);
            });
            const float tall = 4.4f;
            w.Add(WallPart.HalfColumn, "Girder Post", 1, tall, 0.5f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(basalt);
                Pier(m, 0.04f, 0.66f, 0.32f, 0f, 0.66f, 0.32f, 0.26f, 0.54f, 0.28f, 0.34f, 0f, 0f, 0.34f);
                m.Paint(iron, Metal);
                Raised(m, Rect.MinMaxRect(-0.2f, 0.33f, 0.2f, tall - 0.12f), 0.19f, 0.225f, 0.005f);
                for (int s = -1; s <= 1; s += 2)
                    m.Quad(V(s * 0.035f, 0.33f, 0f), V(s * 0.035f, 0.33f, 0.2f), V(s * 0.035f, tall, 0.2f), V(s * 0.035f, tall, 0f), V(s, 0f, 0f));
                Raised(m, Rect.MinMaxRect(-0.2f, 0.33f, 0.2f, tall), 0f, 0.03f, 0.004f);
                // Plates that hold it at the head.
                for (int s = -1; s <= 1; s += 2)
                    Raised(m, s < 0 ? new[] { new Vector2(-0.2f, tall - 0.62f), new Vector2(-0.5f, tall - 0.12f), new Vector2(-0.2f, tall - 0.12f) } : new[] { new Vector2(0.2f, tall - 0.62f), new Vector2(0.2f, tall - 0.12f), new Vector2(0.5f, tall - 0.12f) }, 0.1f, 0.14f, 0.004f);
                Raised(m, Rect.MinMaxRect(-0.52f, tall - 0.12f, 0.52f, tall), 0f, 0.27f, 0.01f);
                m.Paint(Light(iron, 0.25f), Metal);
                for (int i = 0; i < 6; i++)
                    for (int s = -1; s <= 1; s += 2)
                        Stud(m, new Vector2(s * 0.15f, 0.5f + i * (tall - 1.2f) / 5f), 0.225f, 0.026f, 0.018f);
            });
            w.Add(WallPart.Corner, "Riveted Corner", 1, tall, 0.5f, tall - 0.5f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(basalt);
                Edge(m, 0.04f, 0.2f, 0.15f, 0f, 0.2f, 0.15f, 0.28f, 0.14f, 0.05f, 0.34f);
                m.Paint(iron, Metal);
                Edge(m, 0.012f, 0.16f, 0.035f, 0.32f, 0.16f, 0.035f, tall - 0.34f);
                Edge(m, 0.02f, 0.18f, 0.17f, tall - 0.35f, 0.18f, 0.17f, tall);
            });
            w.Add(WallPart.Pillar, "Furnace Pillar", 1, tall, 1.6f, tall - 0.6f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(basalt).Turn(Vector3.zero, 4, 0.9f, 0f, 0.9f, 0.28f, 0.76f, 0.36f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 4, 0.72f, 0.34f, 0.72f, tall - 0.42f);
                m.Paint(iron, Metal).Turn(Vector3.zero, 4, 0.74f, tall - 0.44f, 0.9f, tall - 0.4f, 0.9f, tall - 0.32f, 0.76f, tall - 0.3f, 0.76f, tall - 0.08f, 0.9f, tall - 0.06f, 0.9f, tall);
                foreach (float y in new[] { 0.4f, 1.42f })
                    m.Turn(V(0f, y, 0f), 4, 0.72f, 0f, 0.76f, 0.01f, 0.76f, 0.1f, 0.72f, 0.11f);
                // The fire inside shows through slots.
                for (int i = 0; i < 4; i++)
                {
                    m.Push(Vector3.zero, V(0f, i * 90f, 0f));
                    m.Shine(hot, 1.8f);
                    for (int s = -1; s <= 1; s++)
                        Flat(m, Rect.MinMaxRect(s * 0.24f - 0.05f, 0.66f, s * 0.24f + 0.05f, 1.3f), 0.514f);
                    m.Pop();
                }
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, iron, Metal);
                Casing(d, o, 0.24f, 0.1f, 0.26f, iron, Metal, 0.4f, basalt);
                OnFaces(d, o, m =>
                {
                    m.Paint(Light(iron, 0.25f), Metal);
                    for (int s = -1; s <= 1; s += 2)
                        for (int i = 0; i < 5; i++)
                            Stud(m, new Vector2(s * (o.Half + 0.11f), 0.6f + i * (o.Gap - 0.7f) / 4f), 0.1f, 0.038f, 0.024f);
                    // The lintel glows from below.
                    m.Shine(hot, 1.5f);
                    Flat(m, Rect.MinMaxRect(-o.Half + 0.06f, o.Gap + 0.07f, o.Half - 0.06f, o.Gap + 0.12f), 0.116f);
                    m.Paint(rust, Metal);
                    for (int i = 0; i < (o.Wide ? 5 : 3); i++)
                    {
                        float x = Mathf.Lerp(-o.Half, o.Half, (i + 0.5f) / (o.Wide ? 5f : 3f));
                        Raised(m, Rect.MinMaxRect(x - 0.05f, o.Gap, x + 0.05f, o.Gap + 0.22f), 0.1f, 0.14f, 0.012f);
                    }
                });
            });
            w.Add(WallPart.Beam, "Iron Beam", 1, d =>
            {
                PropMesh m = d.Into.Paint(iron, Metal);
                BeamOf(m, 0.3f, 0.34f, 0.02f);
                m.Paint(Light(iron, 0.14f), Metal);
                for (int s = -1; s <= 1; s += 2)
                    m.Quad(V(-0.5f, -0.33f, s * 0.153f), V(0.5f, -0.33f, s * 0.153f), V(0.5f, -0.27f, s * 0.165f), V(-0.5f, -0.27f, s * 0.165f), V(0f, -0.2f, s));
            });
            w.Feature("Furnace Mouth", WallSpot.Bays, 1, new[] { 1f, 1.5f }, d =>
            {
                PropMesh m = d.Into;
                const float half = 0.45f;
                float rise = 0.3f, spring = d.Size - rise - 0.24f;
                Vector2[] mouth = Moved(Arched(half, spring, rise, 3), 0f, 0.1f), frame = Moved(Arched(half, spring, rise, 3, 0.13f), 0f, 0.1f);
                m.Shine(k.Ember, 1.6f);
                Flat(m, mouth, 0.005f);
                m.Shine(k.Fire, 2.6f);
                for (int i = 0; i < 4; i++)
                {
                    float x = (i - 1.5f) * 0.21f, high = d.Dice.Between(0.35f, 0.75f) * spring + 0.1f;
                    Tri(m, V(x - 0.1f, 0.1f, 0.012f), V(x + 0.1f, 0.1f, 0.012f), V(x + d.Dice.Between(-0.05f, 0.05f), 0.1f + high, 0.012f), Vector3.forward);
                }
                m.Paint(iron, Metal);
                Framed(m, mouth, frame, 0f, 0.1f, 0f);
                Raised(m, Rect.MinMaxRect(-half - 0.2f, 0f, half + 0.2f, 0.1f), 0f, 0.17f, 0.02f);
                for (int i = 0; i < 3; i++)
                    Bar(m, V((i - 1) * 0.24f, 0.1f, 0.055f), V((i - 1) * 0.24f, 0.1f + spring + rise * (i == 1 ? 1f : 0.82f), 0.055f), 0.035f);
            }, p => { p.Bottom = w.BandHeight + 0.55f; p.Weight = 1.2f; p.Chance = 0.7f; });
            w.Feature("Cogwheels", WallSpot.Bays, 2, new[] { 1.35f }, d =>
            {
                Gear(d, new Vector2(-0.16f, 0.52f), 0.02f, 0.5f, 10, 0f, d.Vary(k.Brass, 0.08f));
                Gear(d, new Vector2(0.48f, 0.98f), 0.05f, 0.31f, 6, d.Variant == 0 ? 12f : 40f, d.Vary(rust, 0.1f));
            }, p => { p.Bottom = w.BandHeight + 0.5f; p.Chance = 0.7f; p.Above = 0.25f; });
            w.Feature("Pressure Gauge", WallSpot.Bays, 2, new[] { 1f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(d.Colors.Copper, Metal);
                Bar(m, V(0f, -0.3f, 0.05f), V(0f, 0.3f, 0.05f), 0.09f);
                Raised(m, Regular(10, 0.4f, 0f, new Vector2(0f, 0.58f)), 0f, 0.1f, 0.03f);
                m.Paint(k.Paper);
                Flat(m, Regular(10, 0.33f, 0f, new Vector2(0f, 0.58f)), 0.104f);
                m.Paint(k.Ink);
                for (int i = 0; i < 7; i++)
                {
                    float a = (-120f + i * 40f) * Mathf.Deg2Rad;
                    var way = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                    Stroke(m, way * 0.23f + new Vector2(0f, 0.58f), way * 0.3f + new Vector2(0f, 0.58f), 0.02f, 0.107f);
                }
                m.Paint(k.Blood);
                float point = (d.Variant == 0 ? 96f : 40f) * Mathf.Deg2Rad;
                Stroke(m, new Vector2(0f, 0.58f), new Vector2(Mathf.Sin(point) * 0.27f, 0.58f + Mathf.Cos(point) * 0.27f), 0.045f, 0.11f, 0.006f);
                m.Paint(k.Brass, Metal);
                Stud(m, new Vector2(0f, 0.58f), 0.108f, 0.04f, 0.025f);
            }, p => { p.Bottom = w.BandHeight + 0.6f; p.Weight = 0.6f; p.Chance = 0.6f; });
            w.Feature("Hammer And Anvil", WallSpot.OverDoors, 1, new[] { 0.9f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(basalt);
                Raised(m, Regular(8, 0.5f, 22.5f, new Vector2(0f, 0.46f)), 0f, 0.05f, 0.03f);
                m.Shine(hot, 1f);
                Flat(m, Regular(8, 0.4f, 22.5f, new Vector2(0f, 0.46f)), 0.053f);
                m.Paint(iron, Metal);
                Raised(m, new[] { new Vector2(-0.36f, 0.45f), new Vector2(-0.14f, 0.36f), new Vector2(0.24f, 0.36f), new Vector2(0.24f, 0.49f), new Vector2(-0.2f, 0.49f) }, 0.05f, 0.12f, 0.012f);
                Raised(m, new[] { new Vector2(-0.07f, 0.24f), new Vector2(-0.07f, 0.37f), new Vector2(0.15f, 0.37f), new Vector2(0.15f, 0.24f) }, 0.05f, 0.11f, 0.01f);
                Raised(m, new[] { new Vector2(-0.16f, 0.15f), new Vector2(-0.12f, 0.25f), new Vector2(0.2f, 0.25f), new Vector2(0.24f, 0.15f) }, 0.05f, 0.12f, 0.01f);
                m.Paint(k.Wood);
                Bar(m, V(-0.32f, 0.62f, 0.1f), V(0.12f, 0.7f, 0.1f), 0.045f);
                m.Paint(k.Steel, Metal);
                Raised(m, new[] { new Vector2(0.03f, 0.55f), new Vector2(0f, 0.8f), new Vector2(0.17f, 0.82f), new Vector2(0.2f, 0.57f) }, 0.06f, 0.15f, 0.015f);
            }, p => { p.Bottom = w.BandHeight + 0.42f; p.Chance = 0.8f; p.Above = 0.25f; });
            w.Feature("Soot", WallSpot.Anywhere, 3, new[] { 1.7f }, d =>
            {
                // It rises, spreads and gets thinner.
                PropMesh m = d.Into;
                m.Paint(Dark(k.Wall, 0.62f));
                Patch(d, m, new Vector2(d.Dice.Between(-0.08f, 0.08f), 1.12f), 0.44f, 0.56f, 0.0035f, 10, 0.3f);
                m.Paint(Dark(k.Wall, 0.42f));
                Patch(d, m, new Vector2(d.Dice.Between(-0.05f, 0.05f), 0.74f), 0.36f, 0.5f, 0.0045f, 10, 0.3f);
                m.Paint(Dark(k.Wall, 0.22f));
                Patch(d, m, new Vector2(0f, 0.38f), 0.28f, 0.34f, 0.0055f, 9, 0.25f);
            }, p => { p.Bottom = 0.35f; p.Highest = 2.4f; p.Chance = 0.05f; p.Weight = 0.05f; p.Corridors = true; });
            Cracks(w, 0.06f, hot, 1.7f);
        }

        /// <summary>A cogwheel flat before a wall.</summary>
        private static void Gear(PropDesign d, Vector2 at, float z, float radius, int teeth, float turn, Color color)
        {
            PropMesh m = d.Into.Paint(color, Metal);
            float step = 360f / teeth, body = radius * 0.84f;
            Vector2 P(float angle, float r) => at + new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * r;
            for (int i = 0; i < teeth; i++)
            {
                float a = turn + i * step;
                Raised(m, new[] { P(a - step * 0.27f, body * 0.97f), P(a - step * 0.2f, radius), P(a + step * 0.2f, radius), P(a + step * 0.27f, body * 0.97f) }, z, z + 0.05f, 0.004f);
            }
            Raised(m, Regular(teeth, body * 1.03f, turn + step * 0.5f, at), z, z + 0.052f, 0.006f);
            m.Paint(d.Colors.Soot);
            for (int i = 0; i < 4; i++)
                Flat(m, Regular(5, radius * 0.17f, i * 20f, P(turn + 45f + i * 90f, radius * 0.5f)), z + 0.055f);
            m.Paint(Dark(color, 0.75f), Metal);
            Raised(m, Regular(6, radius * 0.22f, turn, at), z + 0.05f, z + 0.09f, 0.015f);
        }

        // ------------------------------------------------------------------ halls in the ice

        private static void FrozenWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = Mix(k.Stone, k.Ice, 0.2f), dark = Mix(k.DarkStone, new Color(0.24f, 0.32f, 0.42f), 0.35f), ice = k.Ice, snow = k.Snow;
            w.Bay = 4.2f;
            w.Add(WallPart.Foot, "Snow Drift", 4, d =>
            {
                // Blown against the wall: every module begins and ends alike.
                const int across = 4;
                PropMesh m = d.Into.Paint(snow);
                var deep = new float[across + 1];
                var high = new float[across + 1];
                for (int i = 0; i <= across; i++)
                {
                    bool edge = i == 0 || i == across;
                    deep[i] = edge ? 0.12f : d.Dice.Between(0.08f, 0.15f);
                    high[i] = edge ? 0.13f : d.Dice.Between(0.07f, d.Variant == 3 ? 0.5f : 0.26f);
                }
                Vector3 At(int i, int row)
                {
                    float x = (i / (float)across - 0.5f) * w.Cell;
                    return row == 0 ? V(x, 0f, deep[i]) : row == 1 ? V(x, high[i] * 0.55f, deep[i] * 0.72f) : V(x, high[i], 0f);
                }
                for (int i = 0; i < across; i++)
                    for (int row = 0; row < 2; row++)
                        m.Quad(At(i, row), At(i + 1, row), At(i + 1, row + 1), At(i, row + 1), V(0f, 0.6f, 1f));
                for (int s = -1; s <= 1; s += 2)
                {
                    PropMesh end = EndOf(d, s < 0 ? WallSet.LeftEnd : WallSet.RightEnd).Paint(snow);
                    int i = s < 0 ? 0 : across;
                    end.Quad(V(s * w.Cell * 0.5f, 0f, 0f), At(i, 0), At(i, 1), At(i, 2), V(s, 0f, 0f));
                }
            });
            w.Add(WallPart.Band, "Iced Ledge", 3, d =>
            {
                Moulding(d, w.Cell, stone, Matte, 0f, 0f, 0.075f, 0.03f, 0.075f, 0.12f, 0f, 0.12f);
                Moulding(d, w.Cell, snow, Matte, 0.08f, 0.115f, 0.085f, 0.145f, 0.05f, 0.19f, 0f, 0.2f);
                for (int i = 0; i < 3 + d.Variant; i++)
                {
                    d.Into.Paint(d.Vary(ice, 0.08f), Glossy);
                    Icicle(d.Into, V(d.Dice.Between(-0.68f, 0.68f), 0.035f, 0.04f), d.Dice.Between(0.018f, 0.032f), d.Dice.Between(0.08f, 0.3f));
                }
            });
            w.Add(WallPart.Top, "Icicles", 4, d =>
            {
                Moulding(d, w.Cell, stone, Matte, 0f, -0.18f, 0.12f, -0.12f, 0.12f, 0f);
                for (int i = 0; i < 6; i++)
                {
                    d.Into.Paint(d.Vary(ice, 0.08f), Glossy);
                    Icicle(d.Into, V((i + d.Dice.Between(0.1f, 0.9f)) * w.Cell / 6f - w.Cell * 0.5f, -0.12f, 0.07f), d.Dice.Between(0.025f, 0.05f), d.Dice.Between(0.12f, 0.6f));
                }
            });
            const float tall = 4.4f;
            w.Add(WallPart.HalfColumn, "Iced Half Column", 3, tall, 1f, tall - 0.9f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(snow);
                HalfTurn(m, Vector3.zero, 6, 0.7f, 0.42f, 0f, 0.34f, 0.14f, 0.2f, 0.26f);
                m.Paint(k.Wall, OfWall);
                Pier(m, 0.04f, 0.4f, 0.17f, 0.1f, 0.4f, 0.17f, tall - 0.42f);
                m.Paint(stone);
                Pier(m, 0.03f, 0.4f, 0.17f, tall - 0.44f, 0.58f, 0.26f, tall - 0.24f, 0.58f, 0.26f, tall);
                // The water that ran down it froze.
                for (int i = 0; i < 4; i++)
                {
                    float x = (i - 1.5f) * 0.115f + d.Dice.Between(-0.02f, 0.02f);
                    m.Paint(d.Vary(ice, 0.08f), Glossy);
                    m.Push(V(x, 0f, 0.15f));
                    HalfTurn(m, Vector3.zero, 3, 1f, 0.075f, 0.1f, 0.055f, d.Dice.Between(0.4f, 0.8f), 0f, d.Dice.Between(0.95f, 2.1f));
                    m.Pop();
                    Icicle(m, V(x * 1.4f, tall - 0.24f, 0.2f), d.Dice.Between(0.03f, 0.05f), d.Dice.Between(0.15f, 0.55f));
                }
            });
            w.Add(WallPart.Corner, "Iced Corner", 1, tall, 0.8f, tall - 0.8f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(ice, Glossy);
                Edge(m, 0.1f, 0.24f, 0.17f, 0f, 0.18f, 0.11f, 0.34f, 0.13f, 0.055f, 0.9f);
                m.Paint(k.Wall, OfWall);
                Edge(m, 0.04f, 0.12f, 0.05f, 0.5f, 0.12f, 0.05f, tall - 0.3f);
                m.Paint(stone);
                Edge(m, 0.03f, 0.12f, 0.05f, tall - 0.32f, 0.17f, 0.15f, tall - 0.2f, 0.17f, 0.15f, tall);
            });
            w.Add(WallPart.Pillar, "Iced Pillar", 1, tall, 1.2f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(snow).Turn(Vector3.zero, 9, 0.7f, 0f, 0.62f, 0.12f, 0.42f, 0.24f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 8, 0.42f, 0.1f, 0.42f, tall - 0.4f);
                m.Paint(stone).Turn(Vector3.zero, 8, 0.42f, tall - 0.46f, 0.6f, tall - 0.24f, 0.6f, tall);
                for (int i = 0; i < 8; i++)
                {
                    m.Paint(d.Vary(ice, 0.08f), Glossy);
                    m.Push(Vector3.zero, V(0f, i * 45f + d.Dice.Between(-10f, 10f), 0f));
                    m.Push(V(0f, 0f, 0.38f));
                    HalfTurn(m, Vector3.zero, 3, 1f, 0.13f, 0.12f, 0.09f, d.Dice.Between(0.4f, 0.8f), 0f, d.Dice.Between(1f, 2.2f));
                    m.Pop();
                    Icicle(m, V(0f, tall - 0.25f, 0.5f), d.Dice.Between(0.04f, 0.06f), d.Dice.Between(0.2f, 0.7f));
                    m.Pop();
                }
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, dark);
                Casing(d, o, 0.22f, 0.1f, 0.2f, stone, Matte, 0.36f, snow);
                OnFaces(d, o, m =>
                {
                    float wide = o.Half + 0.22f;
                    m.Paint(snow);
                    Raised(m, new[] { new Vector2(-wide - 0.03f, o.Gap + 0.18f), new Vector2(-wide * 0.6f, o.Gap + 0.29f), new Vector2(wide * 0.3f, o.Gap + 0.26f), new Vector2(wide * 0.7f, o.Gap + 0.31f), new Vector2(wide + 0.03f, o.Gap + 0.18f) }, 0f, 0.13f, 0.03f);
                    int count = o.Wide ? 9 : 5;
                    for (int i = 0; i < count; i++)
                    {
                        m.Paint(d.Vary(ice, 0.08f), Glossy);
                        Icicle(m, V(Mathf.Lerp(-wide, wide, (i + d.Dice.Between(0.2f, 0.8f)) / count), o.Gap - 0.03f, 0.05f), d.Dice.Between(0.025f, 0.045f), d.Dice.Between(0.12f, 0.36f));
                    }
                });
            });
            w.Add(WallPart.Beam, "Frosted Beam", 2, d =>
            {
                PropMesh m = d.Into;
                m.Paint(d.Vary(k.DarkWood, 0.08f));
                BeamOf(m, 0.28f, 0.3f, 0.03f);
                m.Paint(Mix(ice, snow, 0.6f));
                for (int s = -1; s <= 1; s += 2)
                    m.Quad(V(-0.5f, -0.12f, s * 0.144f), V(0.5f, -0.12f, s * 0.144f), V(0.5f, 0f, s * 0.15f), V(-0.5f, 0f, s * 0.15f), V(0f, 0f, s));
            });
            w.Feature("Frozen Window", WallSpot.Bays, 1, new[] { 1f, 1.6f, 2.3f }, d =>
            {
                float half = d.Size > 2f ? 0.5f : 0.42f;
                BarredWindow(d, half, d.Size, stone, new Color(0.42f, 0.68f, 0.95f), 0.95f, 2);
                PropMesh m = d.Into;
                m.Paint(snow);
                Raised(m, new[] { new Vector2(-half - 0.17f, 0.1f), new Vector2(-half * 0.7f, 0.21f), new Vector2(half * 0.2f, 0.17f), new Vector2(half * 0.8f, 0.24f), new Vector2(half + 0.17f, 0.1f) }, 0.01f, 0.14f, 0.03f);
                m.Paint(ice, Glossy);
                for (int i = 0; i < 3; i++)
                    Icicle(m, V((i - 1) * half * 0.8f + d.Dice.Between(-0.08f, 0.08f), 0.01f, 0.1f), 0.028f, d.Dice.Between(0.12f, 0.34f));
            }, p => { p.Bottom = w.BandHeight + 0.55f; p.Weight = 1.5f; p.Chance = 0.75f; });
            w.Feature("Snow Crystal", WallSpot.OverDoors, 1, new[] { 0.95f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Raised(m, Regular(6, 0.5f, 0f, new Vector2(0f, 0.48f)), 0f, 0.05f, 0.03f);
                m.Shine(ice, 0.7f);
                for (int i = 0; i < 6; i++)
                {
                    float a = i * 60f;
                    Vector2 P(float angle, float r) => new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * r + new Vector2(0f, 0.48f);
                    Stroke(m, P(a, 0f), P(a, 0.42f), 0.05f, 0.06f, 0.03f);
                    for (int s = -1; s <= 1; s += 2)
                        Stroke(m, P(a, 0.22f), P(a + s * 24f, 0.34f), 0.032f, 0.063f, 0.016f);
                }
            }, p => { p.Bottom = w.BandHeight + 0.5f; p.Chance = 0.8f; p.Above = 0.35f; });
            w.Feature("Frost", WallSpot.Anywhere, 4, new[] { 1.1f }, d =>
            {
                // Thicker towards the middle.
                PropMesh m = d.Into;
                for (int i = 0; i < 3; i++)
                {
                    m.Paint(Mix(k.Wall, Mix(ice, snow, 0.5f), 0.3f + i * 0.25f), Glossy);
                    Patch(d, m, new Vector2(d.Dice.Between(-0.08f, 0.08f), 0.55f + d.Dice.Between(-0.05f, 0.05f)), 0.56f - i * 0.15f, 0.5f - i * 0.14f, 0.0035f + i * 0.0015f, 12, 0.35f);
                }
            }, p => { p.Bottom = 0.1f; p.Highest = 2.6f; p.Chance = 0.07f; p.Weight = 0.06f; p.Corridors = true; });
            w.Feature("Bloom Of Ice", WallSpot.Anywhere, 4, new[] { 0.9f }, d =>
            {
                // Crystals that grow out of a crack.
                PropMesh m = d.Into;
                const float middle = 0.45f;
                for (int i = 0; i < 9; i++)
                {
                    float a = (i * 40f + d.Dice.Between(-14f, 14f)) * Mathf.Deg2Rad, length = d.Dice.Between(0.16f, 0.42f), wide = d.Dice.Between(0.035f, 0.06f);
                    Vector2 way = new Vector2(Mathf.Sin(a), Mathf.Cos(a)), side = new Vector2(way.y, -way.x) * wide;
                    Vector3 tip = V(way.x * length, middle + way.y * length, d.Dice.Between(0.05f, 0.14f)), foot = V(way.x * 0.05f, middle + way.y * 0.05f, 0.09f);
                    m.Paint(d.Vary(ice, 0.12f), Glossy);
                    Tri(m, V(side.x, middle + side.y, 0f), foot, tip, V(side.x, side.y, wide));
                    Tri(m, V(-side.x, middle - side.y, 0f), foot, tip, V(-side.x, -side.y, wide));
                }
            }, p => { p.Bottom = 0.3f; p.Highest = 2.4f; p.Chance = 0.05f; p.Weight = 0.04f; });
        }

        /// <summary>An icicle under an edge before a wall: the two sides anybody sees.</summary>
        private static void Icicle(PropMesh m, Vector3 top, float radius, float length)
        {
            Vector3 front = top + V(0f, 0f, radius * 1.1f), tip = top + V(0f, -length, radius * 0.3f);
            for (int s = -1; s <= 1; s += 2)
                Tri(m, top + V(s * radius, 0f, -radius * 0.4f), front, tip, V(s, 0f, 0.7f));
        }

        // ------------------------------------------------------------------ ruins under the green

        private static void OvergrownWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = Mix(k.Stone, k.PaleStone, 0.25f), dark = Mix(k.Stone, k.DarkStone, 0.5f), moss = k.Moss, leaf = k.Leaf;
            w.Bay = 4.2f;
            w.Add(WallPart.Foot, "Mossy Plinth", 5, d =>
            {
                Blocks(d, w.Cell, 2, 0.34f, 0.085f, dark, 0.035f, 0.08f);
                PropMesh m = d.Into;
                for (int i = 0; i < 2; i++)
                {
                    // Moss that hangs down over the edge of the stones.
                    if (d.Dice.Chance(0.25f))
                        continue;
                    float x = (i - 0.5f) * w.Cell * 0.5f + d.Dice.Between(-0.12f, 0.12f), wide = d.Dice.Between(0.16f, 0.3f), low = d.Dice.Between(0.1f, 0.22f);
                    m.Paint(d.Vary(moss, 0.2f));
                    m.Quad(V(x - wide, 0.33f, 0f), V(x + wide, 0.33f, 0f), V(x + wide * 0.95f, 0.31f, 0.095f), V(x - wide * 0.95f, 0.31f, 0.095f), Vector3.up);
                    Flat(m, new[] { new Vector2(x - wide * 0.95f, 0.31f), new Vector2(x - wide * 0.5f, low + 0.05f), new Vector2(x + wide * 0.1f, low), new Vector2(x + wide * 0.7f, low + 0.09f), new Vector2(x + wide * 0.95f, 0.31f) }, 0.1f);
                }
                if (d.Variant < 3)
                    return;
                // A fern in the joint.
                float at = d.Dice.Between(-0.35f, 0.35f);
                for (int i = 0; i < 6; i++)
                {
                    m.Paint(d.Vary(k.DarkLeaf, 0.25f));
                    WallLeaf(m, V(at, 0.16f, 0.1f), -80f + i * 32f, d.Dice.Between(0.2f, 0.32f), 0.05f);
                }
            });
            w.Add(WallPart.Band, "Ledge With Ivy", 4, d =>
            {
                Moulding(d, w.Cell, stone, Matte, 0f, 0f, 0.07f, 0.04f, 0.07f, 0.16f, 0f, 0.2f);
                if (d.Variant == 0)
                    return;
                float x = d.Dice.Between(-0.4f, 0.4f);
                PropMesh m = d.Into;
                for (int i = 0; i < 4 + d.Variant * 2; i++)
                {
                    m.Paint(d.Vary(leaf, 0.25f));
                    WallLeaf(m, V(Mathf.Clamp(x + d.Dice.Between(-0.32f, 0.32f), -0.66f, 0.66f), d.Dice.Between(0.02f, 0.18f), 0.075f), d.Dice.Between(130f, 230f), d.Dice.Between(0.12f, 0.19f), 0.03f);
                }
                if (d.Variant == 3)
                    Creeper(d, new[] { V(x, 0.12f, 0.09f), V(x + 0.05f, -0.15f, 0.05f), V(x - 0.02f, -0.45f, 0.03f), V(x + 0.04f, -0.75f, 0.02f) }, leaf, 0.13f, 0.09f);
            });
            w.Add(WallPart.Top, "Cornice With Roots", 4, d =>
            {
                Moulding(d, w.Cell, stone, Matte, 0f, -0.22f, 0.06f, -0.2f, 0.06f, -0.12f, 0.13f, -0.08f, 0.13f, 0f);
                for (int i = 0; i < d.Variant; i++)
                {
                    float x = d.Dice.Between(-0.6f, 0.6f), y = -d.Dice.Between(0.35f, 0.9f);
                    d.Into.Paint(d.Vary(k.Bark, 0.15f));
                    Bar(d.Into, V(x, -0.02f, 0.13f), V(x + 0.04f, y * 0.5f, 0.05f), 0.035f);
                    Bar(d.Into, V(x + 0.04f, y * 0.5f, 0.05f), V(x - 0.05f, y, 0.02f), 0.02f);
                }
            });
            const float tall = 4.2f;
            w.Add(WallPart.HalfColumn, "Overgrown Half Column", 3, tall, 0.8f, tall - 0.8f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Pier(m, 0.04f, 0.56f, 0.24f, 0f, 0.56f, 0.24f, 0.36f, 0.44f, 0.18f, 0.42f);
                m.Paint(k.Wall, OfWall);
                Pier(m, 0.05f, 0.4f, 0.16f, 0.4f, 0.4f, 0.16f, tall - 0.42f);
                m.Paint(stone);
                Pier(m, 0.03f, 0.44f, 0.18f, tall - 0.5f, 0.44f, 0.18f, tall - 0.42f, 0.4f, 0.16f, tall - 0.4f, 0.56f, 0.25f, tall - 0.2f, 0.56f, 0.25f, tall);
                m.Paint(d.Vary(moss, 0.15f));
                Pier(m, 0.04f, 0.565f, 0.245f, 0.24f, 0.565f, 0.245f, 0.365f, 0.42f, 0.17f, 0.43f);
                // Ivy winds up it.
                float s = d.Variant == 1 ? -1f : 1f, top = d.Variant == 2 ? 3.3f : 2.5f;
                var way = new Vector3[7];
                for (int i = 0; i < way.Length; i++)
                    way[i] = V(s * (i % 2 == 0 ? -0.15f : 0.15f) + d.Dice.Between(-0.03f, 0.03f), 0.1f + top * i / 6f, 0.18f);
                Creeper(d, way, leaf, 0.17f, 0.11f, 0.028f);
            });
            w.Add(WallPart.Corner, "Mossy Corner", 2, tall, 0.8f, tall - 0.8f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Edge(m, 0.03f, 0.18f, 0.12f, 0f, 0.18f, 0.12f, 0.36f, 0.12f, 0.07f, 0.42f);
                m.Paint(k.Wall, OfWall);
                Edge(m, 0.05f, 0.12f, 0.065f, 0.4f, 0.12f, 0.065f, tall - 0.34f);
                m.Paint(stone);
                Edge(m, 0.03f, 0.12f, 0.065f, tall - 0.36f, 0.18f, 0.16f, tall - 0.2f, 0.18f, 0.16f, tall);
                m.Paint(d.Vary(moss, 0.15f));
                Edge(m, 0.03f, 0.185f, 0.125f, d.Variant == 0 ? 0.2f : 0.05f, 0.185f, 0.125f, 0.365f, 0.11f, 0.068f, 0.43f);
            });
            w.Add(WallPart.Pillar, "Overgrown Pillar", 2, tall, 0.8f, tall - 0.9f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark).Turn(Vector3.zero, 4, 0.8f, 0f, 0.8f, 0.34f, 0.64f, 0.44f);
                m.Paint(d.Vary(moss, 0.15f)).Turn(Vector3.zero, 4, 0.806f, 0.24f, 0.806f, 0.345f, 0.6f, 0.455f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 8, 0.45f, 0.4f, 0.43f, tall - 0.5f);
                m.Paint(stone).Turn(Vector3.zero, 8, 0.48f, tall - 0.62f, 0.48f, tall - 0.52f, 0.44f, tall - 0.5f, 0.6f, tall - 0.24f);
                m.Turn(Vector3.zero, 4, 0.82f, tall - 0.24f, 0.82f, tall);
                for (int side = 0; side < 3; side++)
                {
                    m.Push(Vector3.zero, V(0f, side * 120f + d.Variant * 40f, 0f)).Push(V(0f, 0f, 0.44f));
                    var way = new Vector3[6];
                    for (int i = 0; i < way.Length; i++)
                        way[i] = V((i % 2 == 0 ? -0.1f : 0.1f) + d.Dice.Between(-0.04f, 0.04f), 0.2f + i * 0.5f, 0.01f);
                    Creeper(d, way, leaf, 0.18f, 0.12f, 0.03f);
                    m.Pop().Pop();
                }
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, dark);
                Casing(d, o, 0.26f, 0.1f, 0.22f, stone, Matte, 0.36f, dark);
                int face = 0;
                OnFaces(d, o, m =>
                {
                    // Ivy over the lintel, and down one side of it.
                    float s = face++ == 0 ? 1f : -1f, wide = o.Half + 0.13f;
                    m.Paint(d.Vary(moss, 0.15f));
                    Raised(m, Rect.MinMaxRect(-wide * 0.9f, o.Gap + 0.17f, wide * 0.4f, o.Gap + 0.24f), 0f, 0.125f, 0.02f);
                    Creeper(d, new[] { V(-s * wide * 0.5f, o.Gap + 0.2f, 0.13f), V(s * wide * 0.2f, o.Gap + 0.14f, 0.125f), V(s * wide * 0.85f, o.Gap + 0.16f, 0.125f), V(s * wide, o.Gap - 0.5f, 0.115f), V(s * wide * 1.05f, o.Gap - 1.2f, 0.115f), V(s * wide * 0.99f, o.Gap - 1.8f, 0.115f) }, leaf, 0.17f, 0.1f, 0.03f);
                });
            });
            w.Add(WallPart.Beam, "Mossy Beam", 3, d =>
            {
                PropMesh m = d.Into;
                m.Paint(d.Vary(k.DarkWood, 0.1f));
                BeamOf(m, 0.28f, 0.3f, 0.04f);
                m.Paint(d.Vary(moss, 0.15f));
                for (int s = -1; s <= 1; s += 2)
                    m.Quad(V(-0.5f, -0.1f, s * 0.144f), V(0.5f, -0.1f, s * 0.144f), V(0.5f, 0f, s * 0.15f), V(-0.5f, 0f, s * 0.15f), V(0f, 0f, s));
            });
            w.Feature("Old Face", WallSpot.Bays, 2, new[] { 0.95f, 1.3f }, d =>
            {
                d.Into.Push(Vector3.zero, default, d.Size / 1.36f);
                StoneFace(d, stone, dark, moss, leaf);
                d.Into.Pop();
            }, p => { p.Bottom = w.BandHeight + 0.23f; p.Weight = 1f; p.Chance = 0.7f; p.Above = 0.25f; });
            w.Feature("Window In The Green", WallSpot.Bays, 2, new[] { 0.9f, 1.5f }, d =>
            {
                BarredWindow(d, 0.42f, d.Size, stone, new Color(0.62f, 0.82f, 0.42f), 0.75f, 2);
                float s = d.Variant == 0 ? 1f : -1f;
                Creeper(d, new[] { V(s * 0.58f, 0f, 0.1f), V(s * 0.52f, d.Size * 0.4f, 0.1f), V(s * 0.58f, d.Size * 0.72f, 0.1f), V(s * 0.3f, d.Size - 0.02f, 0.1f), V(-s * 0.25f, d.Size * 0.96f, 0.1f) }, leaf, 0.16f, 0.1f, 0.026f);
            }, p => { p.Bottom = w.BandHeight + 0.2f; p.Weight = 1.2f; p.Chance = 0.7f; p.Above = 0.25f; });
            w.Feature("Stone Sun", WallSpot.OverDoors, 1, new[] { 0.9f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                for (int i = 0; i < 9; i++)
                {
                    float a = -80f + i * 20f;
                    Vector2 P(float angle, float r) => new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * r + new Vector2(0f, 0.3f);
                    m.Paint(d.Vary(i % 2 == 0 ? stone : dark, 0.08f));
                    Raised(m, new[] { P(a - 7f, 0.32f), P(a, i % 2 == 0 ? 0.6f : 0.5f), P(a + 7f, 0.32f) }, 0f, 0.06f, 0.012f);
                }
                m.Paint(stone);
                Raised(m, Regular(10, 0.31f, 0f, new Vector2(0f, 0.3f)), 0f, 0.1f, 0.05f);
                m.Paint(d.Colors.Soot);
                for (int s = -1; s <= 1; s += 2)
                    Flat(m, Rect.MinMaxRect(s * 0.1f - 0.045f, 0.32f, s * 0.1f + 0.045f, 0.355f), 0.104f);
                Flat(m, new[] { new Vector2(-0.1f, 0.2f), new Vector2(0.1f, 0.2f), new Vector2(0.06f, 0.16f), new Vector2(-0.06f, 0.16f) }, 0.104f);
                m.Paint(d.Vary(moss, 0.2f));
                Patch(d, m, new Vector2(-0.16f, 0.12f), 0.14f, 0.1f, 0.107f, 7);
            }, p => { p.Bottom = w.BandHeight + 0.32f; p.Chance = 0.75f; p.Above = 0.2f; });
            w.Feature("Moss", WallSpot.Anywhere, 4, new[] { 0.9f }, d =>
            {
                for (int i = 0; i < 4; i++)
                {
                    d.Into.Paint(d.Vary(moss, 0.25f));
                    Patch(d, d.Into, new Vector2(d.Dice.Between(-0.3f, 0.3f), d.Dice.Between(0.2f, 0.7f)), d.Dice.Between(0.12f, 0.32f), d.Dice.Between(0.1f, 0.24f), 0.0035f + i * 0.0015f, 8, 0.3f);
                }
            }, p => { p.Bottom = 0.3f; p.Highest = 2.8f; p.Chance = 0.08f; p.Weight = 0.07f; p.Corridors = true; });
            w.Feature("Climbing Ivy", WallSpot.Anywhere, 4, new[] { 2.4f }, d =>
            {
                for (int i = 0; i < 3; i++)
                {
                    float x = (i - 1) * 0.12f, lean = (i - 1) * 0.42f + d.Dice.Between(-0.1f, 0.1f), high = d.Dice.Between(1.5f, 2.3f);
                    var way = new Vector3[6];
                    for (int n = 0; n < way.Length; n++)
                        way[n] = V(x + lean * n / 5f + d.Dice.Between(-0.08f, 0.08f), high * n / 5f, 0.014f + i * 0.004f);
                    Creeper(d, way, leaf, 0.16f, 0.1f, 0.028f);
                }
            }, p => { p.Bottom = 0f; p.Highest = 0f; p.Chance = 0.07f; p.Weight = 0.06f; p.Corridors = true; p.Above = 0.1f; });
            Cracks(w, 0.04f);
            Bricks(w, 0.02f, Dark(stone, 0.8f));
        }

        /// <summary>The face of somebody forgotten, with a crown of stones, moss on it.</summary>
        private static void StoneFace(PropDesign d, Color stone, Color dark, Color moss, Color leaf)
        {
            PropMesh m = d.Into;
            Voussoirs(d, new Vector2(0f, 0.72f), 0.4f, 0.6f, 7, 0.08f, stone, -84f, 84f, 0.06f);
            m.Paint(d.Vary(stone, 0.05f));
            Raised(m, new[] { new Vector2(-0.27f, 0f), new Vector2(-0.38f, 0.2f), new Vector2(-0.38f, 0.98f), new Vector2(0.38f, 0.98f), new Vector2(0.38f, 0.2f), new Vector2(0.27f, 0f) }, 0f, 0.12f, 0.05f);
            m.Paint(d.Vary(dark, 0.05f));
            for (int s = -1; s <= 1; s += 2)
            {
                Raised(m, Regular(6, 0.11f, 0f, new Vector2(s * 0.46f, 0.5f)), 0f, 0.09f, 0.03f);
                m.Paint(d.Colors.Soot);
                Flat(m, new[] { new Vector2(s * 0.08f, 0.6f), new Vector2(s * 0.26f, 0.63f), new Vector2(s * 0.24f, 0.72f), new Vector2(s * 0.1f, 0.7f) }, 0.124f);
                m.Paint(d.Vary(dark, 0.05f));
            }
            m.Paint(d.Vary(stone, 0.05f));
            Raised(m, new[] { new Vector2(-0.05f, 0.76f), new Vector2(0.05f, 0.76f), new Vector2(0.1f, 0.42f), new Vector2(-0.1f, 0.42f) }, 0.11f, 0.19f, 0.025f);
            Raised(m, Rect.MinMaxRect(-0.31f, 0.76f, 0.31f, 0.84f), 0.11f, 0.16f, 0.02f);
            m.Paint(d.Colors.Soot);
            Flat(m, Rect.MinMaxRect(-0.2f, 0.18f, 0.2f, 0.33f), 0.124f);
            m.Paint(d.Vary(stone, 0.05f));
            for (int i = 0; i < 4; i++)
                Flat(m, Rect.MinMaxRect(-0.17f + i * 0.09f, d.Variant == 0 || i != 2 ? 0.25f : 0.29f, -0.1f + i * 0.09f, 0.33f), 0.128f);
            m.Paint(d.Vary(moss, 0.2f));
            Patch(d, m, new Vector2(d.Variant == 0 ? 0.2f : -0.2f, 0.12f), 0.17f, 0.12f, 0.127f, 7);
            for (int i = 0; i < 6; i++)
            {
                m.Paint(d.Vary(leaf, 0.25f));
                WallLeaf(m, V((d.Variant == 0 ? -1f : 1f) * d.Dice.Between(0.1f, 0.42f), d.Dice.Between(0.88f, 1.1f), 0.13f), d.Dice.Between(130f, 230f), 0.17f, 0.03f);
            }
        }

        // ------------------------------------------------------------------ a wizard's tower

        private static void TowerWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color night = new Color(0.08f, 0.1f, 0.27f), gold = k.Gold, wood = k.Wood;
            w.Bay = 3.6f;
            w.Add(WallPart.Foot, "Wainscot", 1, d =>
            {
                Moulding(d, w.Cell, k.Frame, OfTrim, 0.045f, 0f, 0.045f, 0.13f, 0.022f, 0.15f, 0.022f, 0.8f, 0.05f, 0.83f, 0.05f, 0.9f, 0f, 0.92f);
                for (int i = 0; i < 2; i++)
                {
                    float x = (i - 0.5f) * w.Cell * 0.5f;
                    d.Into.Paint(d.Vary(wood, 0.08f));
                    Raised(d.Into, Rect.MinMaxRect(x - w.Cell * 0.2f, 0.21f, x + w.Cell * 0.2f, 0.75f), 0.02f, 0.04f, 0.035f);
                }
            });
            w.Add(WallPart.Band, "Frieze Of Stars", 1, d =>
            {
                Moulding(d, w.Cell, night, Matte, 0f, 0f, 0.03f, 0.01f, 0.03f, 0.32f, 0f, 0.33f);
                PropMesh m = d.Into.Paint(gold, Metal);
                Flat(m, Rect.MinMaxRect(-w.Cell * 0.5f, 0.02f, w.Cell * 0.5f, 0.045f), 0.034f);
                Flat(m, Rect.MinMaxRect(-w.Cell * 0.5f, 0.285f, w.Cell * 0.5f, 0.31f), 0.034f);
                for (int i = 0; i < 4; i++)
                    SmallStar(m, new Vector2((i - 1.5f) * w.Cell / 4f, 0.165f), i % 2 == 0 ? 0.085f : 0.045f, 0.034f);
            });
            w.Add(WallPart.Top, "Crown Moulding", 1, d =>
            {
                Moulding(d, w.Cell, k.Frame, OfTrim, 0f, -0.24f, 0.03f, -0.22f, 0.03f, -0.16f, 0.13f, -0.05f, 0.13f, 0f);
                d.Into.Paint(gold, Metal);
                Flat(d.Into, Rect.MinMaxRect(-w.Cell * 0.5f, -0.2f, w.Cell * 0.5f, -0.175f), 0.033f);
            });
            const float tall = 4f;
            w.Add(WallPart.HalfColumn, "Carved Post", 1, tall, 1f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(k.DarkWood);
                Pier(m, 0.02f, 0.36f, 0.17f, 0f, 0.36f, 0.17f, 0.24f, 0.28f, 0.13f, 0.28f);
                m.Paint(k.Frame, OfTrim);
                Pier(m, 0.03f, 0.26f, 0.12f, 0.27f, 0.26f, 0.12f, tall - 0.5f);
                m.Paint(gold, Metal);
                foreach (float y in new[] { 0.96f, tall - 0.62f })
                    Pier(m, 0.03f, 0.26f, 0.12f, y, 0.3f, 0.14f, y + 0.02f, 0.3f, 0.14f, y + 0.06f, 0.26f, 0.12f, y + 0.08f);
                m.Paint(k.DarkWood);
                Pier(m, 0.02f, 0.26f, 0.12f, tall - 0.5f, 0.42f, 0.2f, tall - 0.28f, 0.42f, 0.2f, tall);
                // Curved brackets to both sides.
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Vary(wood, 0.06f));
                    Bar(m, V(s * 0.13f, tall - 0.95f, 0.07f), V(s * 0.24f, tall - 0.5f, 0.07f), 0.07f);
                    Bar(m, V(s * 0.24f, tall - 0.5f, 0.07f), V(s * 0.52f, tall - 0.2f, 0.07f), 0.07f);
                }
            });
            w.Add(WallPart.Corner, "Corner Post", 1, tall, 1f, tall - 0.6f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(k.DarkWood);
                Edge(m, 0.03f, 0.14f, 0.1f, 0f, 0.14f, 0.1f, 0.24f, 0.11f, 0.075f, 0.27f);
                m.Paint(k.Frame, OfTrim);
                Edge(m, 0.03f, 0.11f, 0.07f, 0.26f, 0.11f, 0.07f, tall - 0.3f);
                m.Paint(gold, Metal);
                Edge(m, 0.03f, 0.112f, 0.072f, 0.96f, 0.125f, 0.09f, 0.98f, 0.125f, 0.09f, 1.03f, 0.112f, 0.072f, 1.05f);
                m.Paint(k.DarkWood);
                Edge(m, 0.03f, 0.11f, 0.07f, tall - 0.3f, 0.17f, 0.16f, tall - 0.16f, 0.17f, 0.16f, tall);
            });
            w.Add(WallPart.Pillar, "Turned Pillar", 1, tall, 1.1f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(k.DarkWood).Turn(Vector3.zero, 8, 0.46f, 0f, 0.46f, 0.26f, 0.34f, 0.34f, 0.3f, 0.5f, 0.36f, 0.66f, 0.27f, 0.8f);
                m.Paint(k.Frame, OfTrim).Turn(Vector3.zero, 8, 0.27f, 0.78f, 0.27f, tall - 0.8f);
                m.Paint(gold, Metal);
                foreach (float y in new[] { 0.8f, tall - 0.86f })
                    m.Turn(V(0f, y, 0f), 8, 0.27f, 0f, 0.31f, 0.02f, 0.31f, 0.08f, 0.27f, 0.1f);
                m.Paint(k.DarkWood).Turn(Vector3.zero, 8, 0.27f, tall - 0.8f, 0.36f, tall - 0.5f, 0.32f, tall - 0.4f, 0.54f, tall - 0.16f, 0.54f, tall);
                for (int i = 0; i < 4; i++)
                    m.Paint(d.Vary(wood, 0.06f)).Rod(Round(i * 90f, 0.26f, tall - 0.95f), Round(i * 90f, 0.62f, tall - 0.12f), 0.045f, 0.045f, 4);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, k.Frame, OfTrim);
                Casing(d, o, 0.18f, 0.075f, 0.22f, k.Frame, OfTrim, 0.3f);
                OnFaces(d, o, m =>
                {
                    m.Paint(night);
                    Flat(m, Rect.MinMaxRect(-o.Half + 0.03f, o.Gap + 0.03f, o.Half - 0.03f, o.Gap + 0.17f), 0.091f);
                    m.Paint(gold, Metal);
                    int stars = o.Wide ? 3 : 1;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        for (int i = 1; i <= stars; i++)
                            SmallStar(m, new Vector2(s * i * 0.32f, o.Gap + 0.1f), i % 2 == 0 ? 0.06f : 0.04f, 0.094f);
                        Flat(m, s < 0 ? Rect.MinMaxRect(-o.Half - 0.09f, 0.42f, -o.Half - 0.065f, o.Gap - 0.08f) : Rect.MinMaxRect(o.Half + 0.065f, 0.42f, o.Half + 0.09f, o.Gap - 0.08f), 0.078f);
                    }
                    Crescent(m, new Vector2(0f, o.Gap + 0.1f), 0.065f, 0.094f);
                });
            });
            w.Add(WallPart.Beam, "Carved Beam", 1, d =>
            {
                PropMesh m = d.Into.Paint(k.Frame, OfTrim);
                BeamOf(m, 0.24f, 0.26f, 0.04f);
                m.Paint(gold, Metal);
                for (int s = -1; s <= 1; s += 2)
                    m.Quad(V(-0.5f, -0.15f, s * 0.123f), V(0.5f, -0.15f, s * 0.123f), V(0.5f, -0.125f, s * 0.123f), V(-0.5f, -0.125f, s * 0.123f), V(0f, 0f, s));
            });
            w.Feature("Moonlit Window", WallSpot.Bays, 2, new[] { 0.86f, 1.2f, 1.7f }, d => MoonWindow(d, 0.42f, d.Size, night), p => { p.Bottom = w.BandHeight + 0.37f; p.Weight = 1.6f; p.Chance = 0.8f; p.Above = 0.25f; });
            w.Feature("Chart Of The Stars", WallSpot.Bays, 2, new[] { 0.88f, 1.3f }, d =>
            {
                PropMesh m = d.Into;
                m.Push(Vector3.zero, default, d.Size / 1.3f);
                var middle = new Vector2(0f, 0.65f);
                m.Paint(k.DarkWood);
                Raised(m, Regular(12, 0.64f, 15f, middle), 0f, 0.045f, 0.02f);
                float z = 0.047f;
                foreach (float r in new[] { 0.56f, 0.42f, 0.28f })
                {
                    m.Paint(gold, Metal);
                    Flat(m, Regular(12, r + 0.012f, 15f, middle), z);
                    m.Paint(d.Vary(night, 0.12f));
                    Flat(m, Regular(12, r - 0.008f, 15f, middle), z + 0.003f);
                    z += 0.006f;
                }
                m.Shine(k.Fire, 1.2f);
                Flat(m, Regular(8, 0.1f, 0f, middle), z);
                Color[] planets = { k.Crystal, k.Copper, k.Curse, k.Ice, k.Gold, k.Poison };
                float[] far = { 0.27f, 0.41f, 0.41f, 0.55f, 0.55f, 0.55f };
                for (int i = 0; i < planets.Length; i++)
                {
                    float a = d.Dice.Between(0f, 6.28f);
                    m.Paint(d.Vary(planets[i], 0.1f), Glossy);
                    Stud(m, middle + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * far[i], z, d.Dice.Between(0.035f, 0.06f), 0.03f);
                }
                m.Pop();
            }, p => { p.Bottom = w.BandHeight + 0.37f; p.Weight = 1f; p.Chance = 0.8f; p.Above = 0.25f; });
            w.Feature("Crescent And Star", WallSpot.OverDoors, 1, new[] { 0.75f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(night);
                Raised(m, Regular(8, 0.4f, 22.5f, new Vector2(0f, 0.38f)), 0f, 0.04f, 0.02f);
                m.Paint(gold, Metal);
                Crescent(m, new Vector2(-0.04f, 0.38f), 0.27f, 0.055f);
                SmallStar(m, new Vector2(0.12f, 0.4f), 0.09f, 0.055f);
            }, p => { p.Bottom = w.BandHeight + 0.38f; p.Chance = 0.8f; p.Above = 0.25f; });
            // Someone worked something out right on the wall.
            w.Feature("Scribbled Formula", WallSpot.Anywhere, 4, new[] { 0.7f }, d =>
            {
                PropMesh m = d.Into;
                bool glows = d.Variant == 3;
                if (glows)
                    m.Shine(k.Magic, 0.9f);
                else
                    m.Paint(new Color(0.85f, 0.85f, 0.8f));
                var at = new Vector2(0f, 0.36f);
                for (int i = 0; i < 10; i++)
                {
                    float a = i * 36f, b = a + 36f;
                    Vector2 P(float angle, float r) => at + new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * r;
                    Stroke(m, P(a, 0.3f), P(b, 0.3f), 0.014f, 0.004f);
                    if (i < 5)
                        Stroke(m, P(i * 144f, 0.3f), P(i * 144f + 144f, 0.3f), 0.012f, 0.0045f);
                    if (i % 2 == 0)
                        Stroke(m, P(a + 18f, 0.34f), P(a + 18f + d.Dice.Between(-6f, 6f), 0.42f), 0.012f, 0.004f);
                }
            }, p => { p.Bottom = 1.15f; p.Highest = 1.6f; p.Chance = 0.025f; p.Weight = 0.025f; p.Corridors = true; });
            Cracks(w, 0.02f);
        }

        /// <summary>A star with four points, flat on a wall.</summary>
        private static void SmallStar(PropMesh m, Vector2 at, float radius, float z)
        {
            for (int i = 0; i < 2; i++)
            {
                Vector2 tip = i == 0 ? new Vector2(0f, radius) : new Vector2(radius, 0f), side = i == 0 ? new Vector2(radius * 0.28f, 0f) : new Vector2(0f, radius * 0.28f);
                Flat(m, new[] { at - tip, at + side, at + tip, at - side }, z + i * 0.0006f);
            }
        }

        /// <summary>A crescent moon, flat on a wall, open to the right.</summary>
        private static void Crescent(PropMesh m, Vector2 at, float radius, float z)
        {
            const int steps = 7;
            for (int i = 0; i < steps; i++)
            {
                Vector2 P(int n, bool inner)
                {
                    float a = Mathf.Lerp(40f, 320f, n / (float)steps) * Mathf.Deg2Rad;
                    var way = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    return inner ? at + new Vector2(radius * 0.36f, 0f) + way * radius * 0.72f : at + way * radius;
                }
                Vector2 a0 = P(i, false), a1 = P(i + 1, false), b0 = P(i, true), b1 = P(i + 1, true);
                m.Quad(V(a0.x, a0.y, z), V(a1.x, a1.y, z), V(b1.x, b1.y, z), V(b0.x, b0.y, z), Vector3.forward);
            }
        }

        /// <summary>A pointed window with small panes in lead: the night, stars, and in some of them the moon.</summary>
        private static void MoonWindow(PropDesign d, float half, float height, Color night)
        {
            PropMesh m = d.Into;
            float rise = half * 1.35f, spring = height - rise - 0.18f, low = 0.1f;
            Vector2[] pane = Moved(Arched(half, spring, rise, 4), 0f, low), frame = Moved(Arched(half, spring, rise, 4, 0.08f), 0f, low);
            m.Shine(new Color(0.16f, 0.26f, 0.62f), 0.75f);
            Flat(m, pane, 0.004f);
            var moon = new Vector2(d.Variant == 0 ? 0.13f : -0.1f, low + spring * 0.86f);
            m.Shine(new Color(0.92f, 0.94f, 1f), 1.8f);
            if (d.Variant == 0)
                Flat(m, Regular(9, 0.13f, 0f, moon), 0.008f);
            else
                Crescent(m, moon, 0.14f, 0.008f);
            for (int i = 0; i < 6; i++)
                SmallStar(m, new Vector2(d.Dice.Between(-half * 0.8f, half * 0.8f), low + d.Dice.Between(0.08f, spring + rise * 0.3f)), d.Dice.Between(0.015f, 0.032f), 0.008f);
            // Lead: slanting lines both ways, cut off at the frame.
            m.Paint(d.Colors.Soot);
            const float each = 0.36f, lean = 1.25f;
            float across = half * 2f, up = across * lean;
            for (int s = -1; s <= 1; s += 2)
                for (float c = -up + each * 0.5f; c < spring; c += each)
                {
                    float x0 = Mathf.Max(0f, -c / lean), x1 = Mathf.Min(across, (spring - c) / lean);
                    if (x1 - x0 < 0.03f)
                        continue;
                    Stroke(m, new Vector2(s * (x0 - half), low + c + x0 * lean), new Vector2(s * (x1 - half), low + c + x1 * lean), 0.014f, 0.012f);
                }
            Stroke(m, new Vector2(-half, low + spring), new Vector2(half, low + spring), 0.024f, 0.013f);
            Stroke(m, new Vector2(0f, low + spring), new Vector2(0f, low + spring + rise), 0.02f, 0.013f);
            m.Paint(d.Colors.Frame, OfTrim);
            Framed(m, pane, frame, 0f, 0.07f, 0f);
            Raised(m, Rect.MinMaxRect(-half - 0.14f, 0f, half + 0.14f, low), 0f, 0.13f, 0.02f);
        }

        // ------------------------------------------------------------------ a town under the ground

        private static void TownWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = k.Stone, dark = Mix(k.Stone, k.DarkStone, 0.5f), wood = k.Wood, timber = k.DarkWood;
            w.Bay = 3.8f;
            w.Add(WallPart.Foot, "Rubble Foot", 3, d => Blocks(d, w.Cell, 3, 0.4f, 0.085f, dark, 0.045f, 0.1f));
            w.Add(WallPart.Band, "Rail", 2, d => Moulding(d, w.Cell, d.Vary(timber, 0.08f), Matte, 0f, 0f, 0.06f, 0.008f, 0.06f, 0.19f, 0f, 0.2f));
            w.Add(WallPart.Top, "Wall Plate", 2, d => Moulding(d, w.Cell, d.Vary(timber, 0.08f), Matte, 0f, -0.2f, 0.11f, -0.19f, 0.13f, -0.16f, 0.13f, 0f));
            const float tall = 4f;
            w.Add(WallPart.HalfColumn, "Timber Post", 2, tall, 0.6f, tall - 1.2f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Pier(m, 0.04f, 0.4f, 0.2f, 0f, 0.4f, 0.2f, 0.4f, 0.26f, 0.12f, 0.44f);
                m.Paint(d.Vary(timber, 0.08f));
                Pier(m, 0.015f, 0.25f, 0.11f, 0.42f, 0.25f, 0.11f, tall - 0.16f);
                Raised(m, Rect.MinMaxRect(-0.34f, tall - 0.17f, 0.34f, tall), 0f, 0.18f, 0.02f);
                for (int s = -1; s <= 1; s += 2)
                    Bar(m, V(s * 0.1f, tall - 1.15f, 0.045f), V(s * 0.72f, tall - 0.18f, 0.045f), 0.14f);
            });
            w.Add(WallPart.Corner, "Corner Post", 1, tall, 0.6f, tall - 0.4f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Edge(m, 0.03f, 0.2f, 0.12f, 0f, 0.2f, 0.12f, 0.42f, 0.13f, 0.08f, 0.46f);
                m.Paint(timber);
                Edge(m, 0.015f, 0.14f, 0.08f, 0.44f, 0.14f, 0.08f, tall - 0.24f);
                Edge(m, 0.02f, 0.18f, 0.16f, tall - 0.25f, 0.18f, 0.16f, tall);
            });
            w.Add(WallPart.Pillar, "Timber Pillar", 1, tall, 0.8f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark).Turn(Vector3.zero, 6, 0.5f, 0f, 0.46f, 0.4f, 0.3f, 0.46f);
                m.Paint(timber).Turn(Vector3.zero, 4, 0.34f, 0.44f, 0.32f, tall - 0.2f);
                m.Box(V(0f, tall - 0.1f, 0f), V(1.3f, 0.2f, 0.32f));
                for (int i = 0; i < 4; i++)
                    m.Paint(d.Vary(wood, 0.08f)).Rod(Round(i * 90f + 0f, 0.2f, tall - 0.9f), Round(i * 90f, 0.6f, tall - 0.16f), 0.06f, 0.06f, 4);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, k.Frame, OfTrim);
                Casing(d, o, 0.17f, 0.08f, 0.17f, timber, Matte, 0.3f, dark);
                OnFaces(d, o, m =>
                {
                    // A little roof over the door, on two brackets.
                    float wide = o.Half + 0.3f, low = o.Gap + 0.17f;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(d.Vary(timber, 0.08f));
                        m.Quad(V(s * (o.Half + 0.14f), o.Gap - 0.3f, 0.08f), V(s * (o.Half + 0.06f), o.Gap - 0.3f, 0.08f), V(s * (o.Half + 0.06f), low + 0.05f, 0.4f), V(s * (o.Half + 0.14f), low + 0.05f, 0.4f), V(0f, -0.4f, 0.4f));
                        for (int e = -1; e <= 1; e += 2)
                        {
                            float x = s * (o.Half + 0.1f) + e * 0.04f;
                            m.Quad(V(x, o.Gap - 0.3f, 0.02f), V(x, o.Gap - 0.3f, 0.08f), V(x, low + 0.05f, 0.4f), V(x, low + 0.05f, 0.02f), V(e, 0f, 0f));
                        }
                    }
                    const int tiles = 3;
                    for (int row = 0; row < tiles; row++)
                    {
                        float a = row / (float)tiles, b = (row + 1.15f) / tiles;
                        m.Paint(d.Vary(k.Clay, 0.12f));
                        Vector3 P(float x, float t, float lift) => V(x, low + 0.34f - t * 0.29f + lift, 0.02f + t * 0.44f);
                        m.Quad(P(-wide, a, 0f), P(wide, a, 0f), P(wide, b, 0.03f), P(-wide, b, 0.03f), V(0f, 1f, 0.6f));
                        m.Quad(P(-wide, b, 0.03f), P(wide, b, 0.03f), P(wide, b, 0f), P(-wide, b, 0f), Vector3.forward);
                    }
                    m.Paint(timber).Quad(V(-wide, low + 0.03f, 0f), V(wide, low + 0.03f, 0f), V(wide, low + 0.005f, 0.48f), V(-wide, low + 0.005f, 0.48f), Vector3.down);
                    for (int s = -1; s <= 1; s += 2)
                        Tri(m, V(s * wide, low + 0.34f, 0.02f), V(s * wide, low + 0.02f, 0.02f), V(s * wide, low + 0.02f, 0.48f), V(s, 0f, 0f));
                });
            });
            w.Add(WallPart.Beam, "Ceiling Beam", 2, d =>
            {
                d.Into.Paint(d.Vary(timber, 0.1f));
                BeamOf(d.Into, 0.22f, 0.24f, 0.02f);
            });
            w.Feature("Shuttered Window", WallSpot.Bays, 3, new[] { 1f }, d =>
            {
                PropMesh m = d.Into;
                const float half = 0.36f, high = 0.82f, low = 0.1f;
                bool lit = d.Variant != 2;
                if (lit)
                    m.Shine(k.Fire, 0.9f);
                else
                    m.Paint(k.Soot, Glossy);
                Flat(m, Rect.MinMaxRect(-half, low, half, low + high), 0.004f);
                m.Paint(d.Vary(timber, 0.08f));
                for (int i = 0; i < 2; i++)
                {
                    Raised(m, Rect.MinMaxRect(-half - 0.1f, low + (i == 0 ? -0.1f : high), half + 0.1f, low + (i == 0 ? 0f : high + 0.08f)), 0f, i == 0 ? 0.13f : 0.06f, 0.01f);
                    float x = i == 0 ? -half - 0.04f : half + 0.04f;
                    Bar(m, V(x, low, 0.025f), V(x, low + high, 0.025f), 0.07f);
                }
                Bar(m, V(0f, low, 0.02f), V(0f, low + high, 0.02f), 0.035f);
                Bar(m, V(-half, low + high * 0.5f, 0.02f), V(half, low + high * 0.5f, 0.02f), 0.035f);
                // The shutters, folded back against the wall.
                Color paint = d.Variant == 0 ? new Color(0.2f, 0.36f, 0.3f) : d.Variant == 1 ? new Color(0.45f, 0.16f, 0.12f) : new Color(0.22f, 0.28f, 0.42f);
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Vary(paint, 0.08f));
                    float a = s * (half + 0.09f), b = s * (half * 1.95f + 0.05f);
                    Raised(m, Rect.MinMaxRect(Mathf.Min(a, b), low, Mathf.Max(a, b), low + high), 0f, 0.035f, 0.01f);
                    m.Paint(d.Vary(paint, 0.2f));
                    for (int i = 0; i < 2; i++)
                        Raised(m, Rect.MinMaxRect(Mathf.Min(a, b) + 0.045f, low + 0.07f + i * 0.4f, Mathf.Max(a, b) - 0.045f, low + 0.35f + i * 0.4f), 0.035f, 0.047f, 0.012f);
                }
            }, p => { p.Bottom = w.BandHeight + 0.4f; p.Weight = 1f; p.Chance = 0.8f; p.Above = 0.25f; });
            w.Feature("House Sign", WallSpot.OverDoors, 6, new[] { 0.7f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(d.Vary(wood, 0.1f));
                Raised(m, Regular(8, 0.36f, 22.5f, new Vector2(0f, 0.35f)), 0f, 0.05f, 0.015f);
                m.Paint(d.Variant % 2 == 0 ? k.Gold : k.PaleStone, d.Variant % 2 == 0 ? Metal : Matte);
                Emblem(d, V(0f, 0.35f, 0.058f), 0.44f, new[] { 1, 2, 5, 4, 7, 0 }[d.Variant], 0.02f);
            }, p => { p.Bottom = w.BandHeight + 0.5f; p.Chance = 0.6f; p.Above = 0.2f; });
            Cracks(w, 0.03f);
            Bricks(w, 0.04f, Mix(k.Clay, k.DarkStone, 0.3f));
        }

        // ------------------------------------------------------------------ a hive

        private static void HiveWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color shell = Mix(k.Fungus, k.Soot, 0.6f), flesh = Mix(k.Flesh, k.Fungus, 0.35f), glow = Light(k.Fungus, 0.25f), pale = Mix(k.Bone, k.Fungus, 0.2f);
            w.Bay = 3.6f;
            w.CorridorBay = 4f;
            w.Add(WallPart.Foot, "Swellings", 4, d =>
            {
                Moulding(d, w.Cell, flesh, Glossy, 0.1f, 0f, 0.08f, 0.1f, 0f, 0.2f);
                for (int i = 0; i < 3; i++)
                {
                    float r = d.Dice.Between(0.08f, 0.15f);
                    d.Into.Paint(d.Vary(flesh, 0.16f), Glossy);
                    HalfTurn(d.Into, V((i - 1) * 0.42f + d.Dice.Between(-0.1f, 0.1f), 0f, 0.02f), 4, 0.9f, r, 0.02f, r * 0.8f, r * 1.1f, 0f, r * 1.7f);
                }
            });
            w.Add(WallPart.Band, "Ridge Of Chitin", 1, d =>
            {
                Moulding(d, w.Cell, shell, Glossy, 0f, 0f, 0.09f, 0.08f, 0.06f, 0.17f, 0f, 0.2f);
                d.Into.Shine(glow, 0.9f);
                for (int i = 0; i < 3; i++)
                    Flat(d.Into, Regular(5, 0.028f, 0f, new Vector2((i - 1) * w.Cell / 3f, 0.27f)), 0.004f);
            });
            w.Add(WallPart.Top, "Drips", 4, d =>
            {
                Moulding(d, w.Cell, flesh, Glossy, 0f, -0.2f, 0.09f, -0.12f, 0.15f, 0f);
                for (int i = 0; i < 4; i++)
                {
                    d.Into.Paint(d.Vary(flesh, 0.16f), Glossy);
                    Icicle(d.Into, V((i + d.Dice.Between(0.2f, 0.8f)) * w.Cell / 4f - w.Cell * 0.5f, -0.1f, 0.07f), d.Dice.Between(0.03f, 0.06f), d.Dice.Between(0.15f, 0.6f));
                }
            });
            const float tall = 4f;
            float[] Rings(float radius)
            {
                var r = new float[36];
                for (int i = 0; i < 9; i++)
                {
                    float y = tall * i / 9f, wide = radius * Mathf.Lerp(1.25f, 0.95f, Mathf.Sin(i / 8f * Mathf.PI));
                    r[i * 4] = wide;
                    r[i * 4 + 1] = y;
                    r[i * 4 + 2] = wide * 0.76f;
                    r[i * 4 + 3] = y + tall / 9f;
                }
                return r;
            }
            w.Add(WallPart.HalfColumn, "Rib", 1, tall, 0.5f, tall - 0.5f, d => HalfTurn(d.Into.Paint(shell, Glossy), Vector3.zero, 4, 1.15f, Rings(0.17f)));
            w.Add(WallPart.Corner, "Corner Rib", 1, tall, 0.5f, tall - 0.5f, d =>
            {
                d.Into.Paint(shell, Glossy);
                for (int i = 0; i < 9; i++)
                    Edge(d.Into, 0.06f, 0.16f, 0.16f, tall * i / 9f, 0.12f, 0.11f, tall * (i + 1) / 9f);
            });
            w.Add(WallPart.Pillar, "Stalk", 1, tall, 0.5f, tall - 0.5f, d => d.Into.Paint(shell, Glossy).Turn(Vector3.zero, 7, Rings(0.44f)));
            Frames(w, (d, o) =>
            {
                Jambs(d, o, shell, Glossy);
                Casing(d, o, 0.2f, 0.12f, 0.2f, shell, Glossy, 0f);
                OnFaces(d, o, m =>
                {
                    // Mandibles.
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(d.Vary(pale, 0.06f), Glossy);
                        m.Path(new[] { V(s * (o.Half + 0.14f), o.Gap - 0.2f, 0.1f), V(s * (o.Half + 0.24f), o.Gap + 0.25f, 0.2f), V(s * (o.Half - 0.05f), o.Gap + 0.52f, 0.24f), V(s * (o.Half - 0.4f), o.Gap + 0.36f, 0.22f) }, 0.08f, 0.01f, 5);
                    }
                });
            });
            w.Feature("Glowing Cells", WallSpot.Bays, 2, new[] { 1.2f }, d =>
            {
                PropMesh m = d.Into;
                for (int row = 0; row < 4; row++)
                    for (int i = 0; i < 3 + row % 2; i++)
                    {
                        var at = new Vector2((i - (2 + row % 2) * 0.5f) * 0.34f, 0.18f + row * 0.29f);
                        m.Paint(d.Vary(shell, 0.08f), Glossy);
                        Raised(m, Regular(6, 0.18f, 0f, at), 0f, 0.05f, 0.04f);
                        if (d.Dice.Chance(0.6f))
                            m.Shine(d.Vary(glow, 0.15f), 0.9f);
                        else
                            m.Paint(k.Soot);
                        Flat(m, Regular(6, 0.11f, 0f, at), 0.053f);
                    }
            }, p => { p.Bottom = w.BandHeight + 0.4f; p.Chance = 0.7f; });
            w.Feature("Eye Over The Way", WallSpot.OverDoors, 1, new[] { 0.8f }, d =>
            {
                PropMesh m = d.Into;
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Paint(d.Vary(shell, 0.05f), Glossy);
                    Raised(m, Moved(Scaled(Regular(9, 0.36f), 0.75f, 1f), s * 0.3f, 0.4f), 0f, 0.09f, 0.06f);
                    m.Shine(glow, 0.8f);
                    for (int i = 0; i < 7; i++)
                        Flat(m, Regular(6, 0.055f, 0f, new Vector2(s * 0.3f, 0.4f) + (i == 0 ? Vector2.zero : Regular(6, 0.13f)[i - 1])), 0.094f);
                }
            }, p => { p.Bottom = w.BandHeight + 0.5f; p.Chance = 0.7f; });
            w.Feature("Shelf Fungi", WallSpot.Anywhere, 4, new[] { 0.9f }, d =>
            {
                for (int i = 0; i < 4; i++)
                {
                    float r = d.Dice.Between(0.09f, 0.17f), y = 0.1f + i * 0.22f, x = d.Dice.Between(-0.16f, 0.16f);
                    PropMesh m = d.Into.Paint(d.Vary(k.Fungus, 0.16f), Glossy);
                    HalfTurn(m, V(x, y, 0f), 5, 0.62f, r * 0.3f, 0f, r, 0.05f, r * 0.75f, 0.085f, 0f, 0.1f);
                }
            }, p => { p.Bottom = 0.4f; p.Highest = 2.2f; p.Chance = 0.06f; p.Weight = 0.05f; p.Corridors = true; });
            Damp(w, 0.04f, Mix(Dark(k.Wall, 0.5f), k.Fungus, 0.25f));
        }

        // ------------------------------------------------------------------ islands over a chasm

        private static void IslandWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = k.Stone, dark = Mix(k.Stone, k.DarkStone, 0.5f), wood = k.Wood, rope = k.Rope;
            w.Bay = 3.8f;
            w.Add(WallPart.Foot, "Dry Stones", 3, d => Blocks(d, w.Cell, 3, 0.36f, 0.09f, stone, 0.05f, 0.16f));
            w.Add(WallPart.Band, "Rope Rail", 1, d =>
            {
                Moulding(d, w.Cell, wood, Matte, 0f, 0f, 0.055f, 0.03f, 0.075f, 0.09f, 0.055f, 0.15f, 0f, 0.18f);
                d.Into.Paint(rope);
                for (int i = -1; i <= 1; i += 2)
                    Raised(d.Into, Rect.MinMaxRect(i * w.Cell * 0.25f - 0.045f, -0.015f, i * w.Cell * 0.25f + 0.045f, 0.195f), 0f, 0.09f, 0.02f);
            });
            w.Add(WallPart.Top, "Pole", 1, d => Moulding(d, w.Cell, Dark(wood, 0.8f), Matte, 0f, -0.2f, 0.09f, -0.17f, 0.13f, -0.1f, 0.13f, 0f));
            const float tall = 4f;
            void Bindings(PropMesh m, Action<float> at)
            {
                m.Paint(rope);
                at(0.7f);
                at(tall - 0.75f);
            }
            w.Add(WallPart.HalfColumn, "Bound Post", 1, tall, 0.9f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Pier(m, 0.06f, 0.46f, 0.26f, 0f, 0.42f, 0.24f, 0.2f, 0.24f, 0.17f, 0.26f);
                m.Paint(wood);
                HalfTurn(m, Vector3.zero, 5, 1.1f, 0.15f, 0.2f, 0.13f, tall);
                Bindings(m, y => HalfTurn(m, Vector3.zero, 5, 1.1f, 0.14f, y, 0.175f, y + 0.02f, 0.175f, y + 0.2f, 0.14f, y + 0.22f));
                m.Paint(Dark(wood, 0.8f));
                Raised(m, Rect.MinMaxRect(-0.46f, tall - 0.24f, 0.46f, tall), 0f, 0.2f, 0.05f);
            });
            w.Add(WallPart.Corner, "Corner Pole", 1, tall, 0.9f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark);
                Edge(m, 0.06f, 0.18f, 0.14f, 0f, 0.17f, 0.12f, 0.36f, 0.12f, 0.08f, 0.4f);
                m.Paint(wood);
                Edge(m, 0.09f, 0.12f, 0.1f, 0.38f, 0.12f, 0.1f, tall - 0.2f);
                Edge(m, 0.04f, 0.17f, 0.16f, tall - 0.21f, 0.17f, 0.16f, tall);
                Bindings(m, y => Edge(m, 0.09f, 0.125f, 0.105f, y, 0.145f, 0.13f, y + 0.02f, 0.145f, 0.13f, y + 0.2f, 0.125f, 0.105f, y + 0.22f));
            });
            w.Add(WallPart.Pillar, "Bound Mast", 1, tall, 0.9f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(dark).Turn(Vector3.zero, 7, 0.52f, 0f, 0.46f, 0.22f, 0.24f, 0.3f);
                for (int i = 0; i < 3; i++)
                    m.Paint(d.Vary(wood, 0.1f)).Turn(Round(i * 120f, 0.14f), 6, 0.15f, 0.2f, 0.13f, tall);
                Bindings(m, y => m.Turn(Vector3.zero, 9, 0.27f, y, 0.31f, y + 0.02f, 0.31f, y + 0.24f, 0.27f, y + 0.26f));
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, k.Frame, OfTrim);
                Casing(d, o, 0.18f, 0.12f, 0.2f, wood, Matte, 0f);
                OnFaces(d, o, m =>
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(d.Vary(rope, 0.06f));
                        float x = s * (o.Half + 0.075f);
                        foreach (float y in new[] { 0.5f, o.Gap - 0.5f })
                            Raised(m, Rect.MinMaxRect(x - 0.12f, y, x + 0.12f, y + 0.2f), 0f, 0.15f, 0.02f);
                        m.Paint(wood);
                        Bar(m, V(s * (o.Half + 0.3f), o.Gap + 0.02f, 0.16f), V(s * (o.Half - 0.1f), o.Gap + 0.34f, 0.16f), 0.07f);
                    }
                });
            });
            w.Add(WallPart.Beam, "Pole Beam", 2, d =>
            {
                d.Into.Paint(d.Vary(wood, 0.1f));
                BeamOf(d.Into, 0.22f, 0.22f, 0.07f);
            });
            w.Feature("Flags For The Wind", WallSpot.OverDoors, 2, new[] { 0.7f }, d =>
            {
                PropMesh m = d.Into;
                Color[] colors = { k.Cloth, k.OtherCloth, k.Linen, k.Straw, k.Glaze, k.Cloth, k.Linen };
                Vector2 On(float t) => new Vector2(Mathf.Lerp(-1.1f, 1.1f, t), 0.6f - 0.18f * (1f - (2f * t - 1f) * (2f * t - 1f)));
                m.Paint(rope);
                for (int i = 0; i < 8; i++)
                    Stroke(m, On(i / 8f), On((i + 1) / 8f), 0.018f, 0.03f);
                for (int i = 0; i < 7; i++)
                {
                    Vector2 a = On((i + 0.62f) / 8f), b = On((i + 1.38f) / 8f);
                    m.Paint(d.Vary(colors[i], 0.12f));
                    m.Quad(V(a.x, a.y, 0.03f), V(b.x, b.y, 0.03f), V(b.x + 0.02f, b.y - 0.3f, 0.06f + i % 2 * 0.02f), V(a.x + 0.02f, a.y - 0.3f, 0.05f), Vector3.forward);
                }
            }, p => { p.Bottom = w.BandHeight + 0.35f; p.Chance = 0.85f; p.Above = 0.15f; });
            w.Feature("Eagle", WallSpot.Bays, 1, new[] { 1f }, d =>
            {
                PropMesh m = d.Into;
                m.Paint(d.Vary(k.PaleStone, 0.05f));
                for (int s = -1; s <= 1; s += 2)
                    for (int i = 0; i < 4; i++)
                    {
                        float a = 20f + i * 24f;
                        var tip = new Vector2(s * Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad)) * (0.8f - i * 0.1f) + new Vector2(0f, 0.32f);
                        var side = new Vector2(-(tip.y - 0.32f), tip.x) * 0.13f;
                        Raised(m, new[] { new Vector2(s * 0.08f, 0.4f) - side * 0.4f, tip - side * 0.5f, tip + side * 0.5f, new Vector2(s * 0.08f, 0.4f) + side * 0.4f }, 0f, 0.05f + i * 0.012f, 0.012f);
                    }
                Raised(m, new[] { new Vector2(-0.1f, 0.62f), new Vector2(0.1f, 0.62f), new Vector2(0.15f, 0.4f), new Vector2(0f, 0.12f), new Vector2(-0.15f, 0.4f) }, 0f, 0.13f, 0.04f);
                Raised(m, Regular(7, 0.09f, 0f, new Vector2(0f, 0.7f)), 0f, 0.13f, 0.03f);
                m.Paint(k.Brass, Metal);
                Raised(m, new[] { new Vector2(0.05f, 0.74f), new Vector2(0.17f, 0.68f), new Vector2(0.05f, 0.66f) }, 0.04f, 0.1f, 0.01f);
            }, p => { p.Bottom = w.BandHeight + 0.45f; p.Chance = 0.7f; p.Above = 0.25f; });
            Cracks(w, 0.04f);
        }

        // ------------------------------------------------------------------ a dragon's den

        private static void DragonWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color stone = Mix(k.Stone, k.DarkStone, 0.4f), burnt = Mix(k.DarkStone, k.Soot, 0.5f), bone = k.OldBone, scale = Mix(k.Copper, k.Blood, 0.55f), hot = k.Ember;
            w.Bay = 4.4f;
            w.Add(WallPart.Foot, "Rough Stones", 4, d => Blocks(d, w.Cell, 2 + d.Variant % 2, 0.4f, 0.1f, d.Variant == 3 ? burnt : stone, 0.055f, 0.2f));
            w.Add(WallPart.Band, "Scales", 2, d =>
            {
                Moulding(d, w.Cell, burnt, Matte, 0f, 0f, 0.03f, 0.01f, 0.03f, 0.3f, 0f, 0.31f);
                const int each = 6;
                float wide = w.Cell / each;
                for (int row = 0; row < 2; row++)
                    for (int i = 0; i < each; i++)
                    {
                        // Two rows like tiles, the upper one over the lower one.
                        float x = -w.Cell * 0.5f + (i + (row == 0 ? 0f : 0.5f)) * wide, top = 0.2f + row * 0.11f;
                        if (row == 1 && i == each - 1)
                            continue;
                        float a = x + 0.004f, b = x + wide - 0.004f, middle = (a + b) * 0.5f;
                        d.Into.Paint(d.Vary(scale, 0.22f), Glossy);
                        d.Into.Quad(V(a, top, 0.032f + row * 0.01f), V(b, top, 0.032f + row * 0.01f), V(b, top - 0.09f, 0.055f + row * 0.014f), V(a, top - 0.09f, 0.055f + row * 0.014f), Vector3.forward);
                        Tri(d.Into, V(a, top - 0.09f, 0.055f + row * 0.014f), V(b, top - 0.09f, 0.055f + row * 0.014f), V(middle, top - 0.17f, 0.062f + row * 0.014f), Vector3.forward);
                    }
            });
            w.Add(WallPart.Top, "Teeth", 3, d =>
            {
                Moulding(d, w.Cell, stone, Matte, 0f, -0.24f, 0.15f, -0.16f, 0.15f, 0f);
                for (int i = 0; i < 4; i++)
                {
                    d.Into.Paint(d.Vary(bone, 0.12f), Glossy);
                    Icicle(d.Into, V((i - 1.5f) * w.Cell / 4f + d.Dice.Between(-0.05f, 0.05f), -0.16f, 0.1f), 0.06f, d.Dice.Between(0.2f, 0.36f));
                }
            });
            const float tall = 4.6f;
            w.Add(WallPart.HalfColumn, "Scorched Pier", 3, tall, 0.9f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(burnt);
                Pier(m, 0.07f, 0.78f, 0.34f, 0f, 0.72f, 0.3f, 0.34f, 0.56f, 0.24f, 0.5f);
                m.Paint(k.Wall, OfWall);
                Pier(m, 0.07f, 0.54f, 0.23f, 0.46f, 0.46f, 0.18f, tall - 0.5f);
                m.Paint(stone);
                Pier(m, 0.05f, 0.46f, 0.18f, tall - 0.52f, 0.72f, 0.32f, tall - 0.24f, 0.72f, 0.32f, tall);
                // Claws at its head, as if something held on to it.
                for (int i = -1; i <= 1; i++)
                {
                    m.Paint(d.Vary(bone, 0.1f), Glossy);
                    Vector3 a = V(i * 0.19f, tall - 0.27f, 0.27f), tip = V(i * 0.16f, tall - 0.78f, 0.22f), front = V(i * 0.18f, tall - 0.48f, 0.36f);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Tri(m, a + V(s * 0.055f, 0f, 0f), a + V(0f, 0f, 0.06f), front, V(s, 0.2f, 1f));
                        Tri(m, a + V(s * 0.055f, 0f, 0f), front, tip, V(s, -0.2f, 1f));
                    }
                }
                if (d.Variant == 0)
                    return;
                // Deep scratches with a glow in them.
                for (int i = 0; i < 3; i++)
                {
                    m.Shine(hot, 1.1f);
                    Stroke(m, new Vector2(-0.14f + i * 0.1f, 2.1f - i * 0.05f), new Vector2(-0.02f + i * 0.1f, 1.1f - i * 0.08f), 0.035f, d.Variant == 1 ? 0.225f : 0.226f, 0.006f);
                }
            });
            w.Add(WallPart.Corner, "Burnt Corner", 1, tall, 0.8f, tall - 0.6f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(burnt);
                Edge(m, 0.06f, 0.22f, 0.17f, 0f, 0.2f, 0.14f, 0.36f, 0.14f, 0.09f, 0.48f);
                m.Paint(k.Wall, OfWall);
                Edge(m, 0.08f, 0.14f, 0.085f, 0.46f, 0.14f, 0.085f, tall - 0.4f);
                m.Paint(stone);
                Edge(m, 0.04f, 0.14f, 0.085f, tall - 0.42f, 0.2f, 0.19f, tall - 0.24f, 0.2f, 0.19f, tall);
            });
            w.Add(WallPart.Pillar, "Scorched Pillar", 1, tall, 1f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(burnt).Turn(Vector3.zero, 7, 0.72f, 0f, 0.66f, 0.3f, 0.5f, 0.52f);
                m.Paint(k.Wall, OfWall).Turn(Vector3.zero, 7, 0.5f, 0.48f, 0.42f, 1.8f, 0.42f, tall - 0.6f);
                m.Paint(stone).Turn(Vector3.zero, 7, 0.42f, tall - 0.62f, 0.68f, tall - 0.26f, 0.68f, tall);
                m.Shine(hot, 1.1f);
                for (int i = 0; i < 3; i++)
                {
                    m.Push(Vector3.zero, V(0f, i * 120f + 51.4f, 0f));
                    for (int n = 0; n < 3; n++)
                        m.Quad(V(-0.14f + n * 0.1f, 1.75f, 0.42f), V(-0.11f + n * 0.1f, 1.75f, 0.42f), V(-0.03f + n * 0.1f, 0.9f, 0.475f), V(-0.035f + n * 0.1f, 0.9f, 0.475f), Vector3.forward);
                    m.Pop();
                }
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, burnt);
                Casing(d, o, 0.28f, 0.13f, 0.26f, stone, Matte, 0.42f, burnt);
                OnFaces(d, o, m =>
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        m.Paint(d.Vary(bone, 0.08f), Glossy);
                        m.Path(new[] { V(s * (o.Half + 0.05f), o.Gap + 0.16f, 0.1f), V(s * (o.Half + 0.4f), o.Gap + 0.3f, 0.2f), V(s * (o.Half + 0.52f), o.Gap + 0.62f, 0.2f), V(s * (o.Half + 0.36f), o.Gap + 0.95f, 0.14f) }, 0.105f, 0.012f, 5);
                    }
                    int teeth = o.Wide ? 7 : 3;
                    for (int i = 0; i < teeth; i++)
                    {
                        m.Paint(d.Vary(bone, 0.1f), Glossy);
                        Icicle(m, V(Mathf.Lerp(-o.Half, o.Half, (i + 0.5f) / teeth), o.Gap - 0.03f, 0.05f), 0.06f, i == teeth / 2 ? 0.2f : 0.3f);
                    }
                });
            });
            w.Feature("Eye Of The Dragon", WallSpot.OverDoors, 1, new[] { 0.85f }, d => DragonEye(d, burnt, scale, hot), p => { p.Bottom = w.BandHeight + 0.62f; p.Chance = 0.9f; p.Above = 0.25f; });
            w.Feature("Dragon Of Stone", WallSpot.Bays, 2, new[] { 1.4f }, d => DragonRelief(d, stone, burnt, hot), p => { p.Bottom = w.BandHeight + 0.45f; p.Chance = 0.7f; p.Above = 0.25f; });
            w.Feature("Claw Marks", WallSpot.Anywhere, 4, new[] { 1.5f }, d =>
            {
                PropMesh m = d.Into;
                float s = d.Variant % 2 == 0 ? 1f : -1f;
                for (int i = 0; i < 4; i++)
                {
                    float x = (i - 1.5f) * 0.2f, high = 1.45f - Mathf.Abs(i - 1.3f) * 0.14f, low = 0.1f + Mathf.Abs(i - 1.7f) * 0.16f;
                    var a = new Vector2(x - s * 0.28f, high);
                    var b = new Vector2(x, (high + low) * 0.5f);
                    var c = new Vector2(x + s * 0.2f, low);
                    m.Paint(Light(k.Wall, 0.25f));
                    Stroke(m, a, b, 0.03f, 0.0035f, 0.1f);
                    Stroke(m, b, c, 0.1f, 0.0035f, 0.01f);
                    m.Paint(Dark(k.Wall, 0.25f));
                    Stroke(m, a, b, 0.012f, 0.005f, 0.062f);
                    Stroke(m, b, c, 0.062f, 0.005f, 0.004f);
                }
            }, p => { p.Bottom = 0.5f; p.Highest = 2.6f; p.Chance = 0.1f; p.Weight = 0.09f; p.Corridors = true; });
            w.Feature("Scorched Wall", WallSpot.Anywhere, 3, new[] { 1.6f }, d =>
            {
                PropMesh m = d.Into;
                for (int i = 0; i < 3; i++)
                {
                    m.Paint(Dark(k.Wall, 0.7f - i * 0.22f));
                    Patch(d, m, new Vector2(d.Dice.Between(-0.07f, 0.07f), 0.78f + d.Dice.Between(-0.06f, 0.06f)), 0.66f - i * 0.17f, 0.76f - i * 0.21f, 0.0035f + i * 0.001f, 12, 0.35f);
                }
            }, p => { p.Bottom = 0.2f; p.Highest = 2f; p.Chance = 0.06f; p.Weight = 0.05f; p.Corridors = true; });
            Cracks(w, 0.06f, hot, 1.2f);
        }

        /// <summary>An eye that looks at whoever comes: lids like scales, a slit in it.</summary>
        private static void DragonEye(PropDesign d, Color lid, Color scale, Color fire)
        {
            PropMesh m = d.Into;
            const float middle = 0.42f;
            Vector2[] Almond(float wide, float high) => new[]
            {
                new Vector2(-wide, middle), new Vector2(-wide * 0.55f, middle + high * 0.75f), new Vector2(0f, middle + high), new Vector2(wide * 0.55f, middle + high * 0.75f),
                new Vector2(wide, middle), new Vector2(wide * 0.55f, middle - high * 0.65f), new Vector2(0f, middle - high * 0.85f), new Vector2(-wide * 0.55f, middle - high * 0.65f),
            };
            for (int i = 0; i < 7; i++)
            {
                // Scales over it.
                float a = -66f + i * 22f;
                var way = new Vector2(Mathf.Sin(a * Mathf.Deg2Rad), Mathf.Cos(a * Mathf.Deg2Rad));
                Vector2 foot = new Vector2(way.x * 0.52f, middle + way.y * 0.22f), side = new Vector2(way.y, -way.x) * 0.1f;
                m.Paint(d.Vary(scale, 0.18f), Glossy);
                Raised(m, new[] { foot - side, foot + way * 0.12f - side * 0.8f, foot + way * 0.24f, foot + way * 0.12f + side * 0.8f, foot + side }, 0f, 0.05f, 0.015f);
            }
            m.Paint(lid);
            Framed(m, Almond(0.46f, 0.23f), Almond(0.68f, 0.36f), 0f, 0.11f, 0.02f, true);
            m.Shine(fire, 1.5f);
            Flat(m, Almond(0.46f, 0.23f), 0.02f);
            m.Shine(d.Colors.Fire, 2f);
            Flat(m, Regular(10, 0.17f, 0f, new Vector2(0f, middle + 0.01f)), 0.025f);
            m.Paint(d.Colors.Soot, Glossy);
            Flat(m, new[] { new Vector2(0f, middle + 0.2f), new Vector2(0.045f, middle), new Vector2(0f, middle - 0.18f), new Vector2(-0.045f, middle) }, 0.03f);
        }

        /// <summary>A dragon seen from the side, cut in stone: its wing up, its neck curved, an ember for an eye.</summary>
        private static void DragonRelief(PropDesign d, Color stone, Color ground, Color fire)
        {
            PropMesh m = d.Into;
            float s = d.Variant == 0 ? 1f : -1f;
            Vector2 P(float x, float y) => new Vector2(s * x, y);
            m.Paint(ground);
            Raised(m, Rect.MinMaxRect(-0.8f, 0f, 0.8f, 1.4f), 0f, 0.03f, 0.03f);
            m.Paint(d.Vary(stone, 0.04f));
            // body, neck and tail
            Vector2[] spine = { P(-0.7f, 0.5f), P(-0.62f, 0.24f), P(-0.36f, 0.18f), P(-0.08f, 0.32f), P(0.14f, 0.42f), P(0.3f, 0.62f), P(0.3f, 0.86f), P(0.44f, 1f) };
            float[] thick = { 0.01f, 0.07f, 0.13f, 0.24f, 0.24f, 0.17f, 0.13f, 0.12f };
            for (int i = 0; i + 1 < spine.Length; i++)
            {
                Vector2 along = (spine[i + 1] - spine[i]).normalized, side = new Vector2(-along.y, along.x) * 0.5f;
                float z = 0.05f + thick[i] * 0.25f, z1 = 0.05f + thick[i + 1] * 0.25f;
                Vector3 a = spine[i] - side * thick[i], b = spine[i] + side * thick[i], c = spine[i + 1] - side * thick[i + 1], e = spine[i + 1] + side * thick[i + 1];
                Vector3 mid0 = V(spine[i].x, spine[i].y, z + 0.03f), mid1 = V(spine[i + 1].x, spine[i + 1].y, z1 + 0.03f);
                m.Quad(V(a.x, a.y, 0.03f), V(c.x, c.y, 0.03f), mid1, mid0, V(-side.x, -side.y, 0.6f));
                m.Quad(V(b.x, b.y, 0.03f), V(e.x, e.y, 0.03f), mid1, mid0, V(side.x, side.y, 0.6f));
            }
            // the head
            Raised(m, new[] { P(0.36f, 1.08f), P(0.48f, 1.12f), P(0.72f, 0.98f), P(0.7f, 0.92f), P(0.42f, 0.9f) }, 0.03f, 0.12f, 0.02f);
            Raised(m, new[] { P(0.4f, 1.07f), P(0.24f, 1.24f), P(0.34f, 1.05f) }, 0.03f, 0.1f, 0.008f);
            // the wing, in four strips
            Vector2 shoulder = P(0.02f, 0.44f);
            Vector2[] tips = { P(0.12f, 1.22f), P(-0.22f, 1.26f), P(-0.5f, 1.08f), P(-0.66f, 0.82f), P(-0.5f, 0.54f) };
            for (int i = 0; i + 1 < tips.Length; i++)
            {
                m.Paint(d.Vary(stone, 0.12f));
                Tri(m, V(shoulder.x, shoulder.y, 0.13f), V(tips[i].x, tips[i].y, 0.08f), V((tips[i].x + tips[i + 1].x) * 0.5f, (tips[i].y + tips[i + 1].y) * 0.5f - 0.04f, 0.045f), V(0f, 0f, 1f));
                Tri(m, V(shoulder.x, shoulder.y, 0.13f), V(tips[i + 1].x, tips[i + 1].y, 0.08f), V((tips[i].x + tips[i + 1].x) * 0.5f, (tips[i].y + tips[i + 1].y) * 0.5f - 0.04f, 0.045f), V(0f, 0f, 1f));
            }
            // legs
            foreach (float x in new[] { -0.12f, 0.16f })
            {
                m.Paint(d.Vary(stone, 0.06f));
                Raised(m, new[] { P(x - 0.05f, 0.34f), P(x + 0.07f, 0.34f), P(x + 0.09f, 0.12f), P(x + 0.18f, 0.07f), P(x, 0.07f) }, 0.03f, 0.1f, 0.012f);
            }
            m.Shine(fire, 2f);
            Flat(m, Regular(5, 0.022f, 0f, P(0.52f, 1.035f)), 0.123f);
        }

        // ------------------------------------------------------------------ between the stars

        private static void AstralWalls(WallSet w)
        {
            PropPalette k = w.Colors;
            Color slab = new Color(0.09f, 0.09f, 0.15f), edge = new Color(0.2f, 0.19f, 0.32f), glow = Mix(k.Portal, k.Magic, 0.55f), star = new Color(0.9f, 0.93f, 1f);
            w.Bay = 4.2f;
            w.Add(WallPart.Foot, "Dark Slab", 1, d =>
            {
                Moulding(d, w.Cell, slab, Glossy, 0.11f, 0f, 0.11f, 0.3f, 0.07f, 0.34f, 0f, 0.34f);
                d.Into.Shine(glow, 1.4f);
                Flat(d.Into, Rect.MinMaxRect(-w.Cell * 0.5f, 0.345f, w.Cell * 0.5f, 0.375f), 0.004f);
            });
            w.Add(WallPart.Band, "Line Of Light", 1, d =>
            {
                Moulding(d, w.Cell, slab, Glossy, 0f, 0f, 0.05f, 0.02f, 0.05f, 0.2f, 0f, 0.22f);
                d.Into.Shine(glow, 1.5f);
                Flat(d.Into, Rect.MinMaxRect(-w.Cell * 0.5f, 0.095f, w.Cell * 0.5f, 0.125f), 0.054f);
                d.Into.Shine(star, 1.4f);
                Flat(d.Into, Regular(4, 0.06f, 0f, new Vector2(0f, 0.11f)), 0.057f);
            });
            w.Add(WallPart.Top, "Falling Light", 4, d =>
            {
                Moulding(d, w.Cell, slab, Glossy, 0f, -0.24f, 0.12f, -0.16f, 0.12f, 0f);
                for (int i = 0; i < 3; i++)
                {
                    float x = (i + d.Dice.Between(0.2f, 0.8f)) * w.Cell / 3f - w.Cell * 0.5f, long1 = d.Dice.Between(0.3f, 1.4f);
                    d.Into.Shine(d.Vary(glow, 0.12f), 1.1f);
                    Stroke(d.Into, new Vector2(x, -0.2f), new Vector2(x, -0.2f - long1), 0.012f, 0.005f, 0.003f);
                    d.Into.Shine(star, 1.5f);
                    SmallStar(d.Into, new Vector2(x, -0.2f - long1), 0.035f, 0.006f);
                }
            });
            const float tall = 5f;
            w.Add(WallPart.HalfColumn, "Crystal Prism", 2, tall, 0.9f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(slab, Glossy);
                Pier(m, 0.08f, 0.66f, 0.32f, 0f, 0.6f, 0.28f, 0.44f, 0.4f, 0.18f, 0.52f, 0f, 0f, 0.52f);
                m.Shine(d.Vary(k.Crystal, 0.08f), 0.45f);
                HalfTurn(m, V(0f, 0f, 0f), 3, 1f, 0.1f, 0.5f, 0.19f, 0.78f, 0.15f, tall - 0.8f, 0.05f, tall - 0.52f);
                m.Paint(slab, Glossy);
                Pier(m, 0.08f, 0.3f, 0.12f, tall - 0.6f, 0.6f, 0.28f, tall - 0.36f, 0.6f, 0.28f, tall);
                m.Shine(glow, 1.4f);
                Pier(m, 0.08f, 0.604f, 0.284f, tall - 0.3f, 0.604f, 0.284f, tall - 0.27f);
            });
            w.Add(WallPart.Corner, "Lit Corner", 1, tall, 0.8f, tall - 0.8f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(slab, Glossy);
                Edge(m, 0.04f, 0.2f, 0.16f, 0f, 0.2f, 0.16f, 0.4f, 0.13f, 0.06f, 0.46f, 0.13f, 0.06f, tall - 0.4f, 0.19f, 0.17f, tall - 0.24f, 0.19f, 0.17f, tall);
                m.Shine(glow, 1.4f);
                m.Quad(V(0.022f, 0.5f, 0.064f), V(0.064f, 0.5f, 0.022f), V(0.064f, tall - 0.44f, 0.022f), V(0.022f, tall - 0.44f, 0.064f), V(1f, 0f, 1f));
            });
            w.Add(WallPart.Pillar, "Pillar Of Light", 1, tall, 1f, tall - 1f, d =>
            {
                PropMesh m = d.Into;
                m.Paint(slab, Glossy).Turn(Vector3.zero, 6, 0.72f, 0f, 0.66f, 0.4f, 0.4f, 0.54f, 0f, 0.54f);
                m.Shine(d.Vary(k.Crystal, 0.06f), 0.5f).Turn(Vector3.zero, 5, 0.16f, 0.52f, 0.36f, 0.95f, 0.3f, tall - 1f, 0.1f, tall - 0.56f);
                m.Paint(slab, Glossy).Turn(Vector3.zero, 6, 0.3f, tall - 0.62f, 0.66f, tall - 0.4f, 0.72f, tall);
                m.Shine(glow, 1.5f).Turn(Vector3.zero, 6, 0.665f, 0.33f, 0.672f, 0.335f, 0.672f, 0.37f, 0.665f, 0.375f);
            });
            Frames(w, (d, o) =>
            {
                Jambs(d, o, edge, Glossy);
                Casing(d, o, 0.22f, 0.1f, 0.24f, slab, Glossy, 0f);
                OnFaces(d, o, m =>
                {
                    m.Shine(glow, 1.6f);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float a = s * (o.Half + 0.05f), b = s * (o.Half + 0.085f);
                        Flat(m, Rect.MinMaxRect(Mathf.Min(a, b), 0.06f, Mathf.Max(a, b), o.Gap + 0.085f), 0.114f);
                    }
                    Flat(m, Rect.MinMaxRect(-o.Half - 0.05f, o.Gap + 0.05f, o.Half + 0.05f, o.Gap + 0.085f), 0.115f);
                    m.Shine(star, 1.6f);
                    SmallStar(m, new Vector2(0f, o.Gap + 0.07f), 0.13f, 0.118f);
                });
            });
            w.Add(WallPart.Beam, "Ray", 1, d =>
            {
                PropMesh m = d.Into.Paint(slab, Glossy);
                BeamOf(m, 0.24f, 0.24f, 0.05f);
                m.Shine(glow, 1.3f);
                m.Quad(V(-0.5f, -0.243f, -0.015f), V(0.5f, -0.243f, -0.015f), V(0.5f, -0.243f, 0.015f), V(-0.5f, -0.243f, 0.015f), Vector3.down);
            });
            w.Feature("Constellation", WallSpot.Bays, 6, new[] { 2f }, d =>
            {
                PropMesh m = d.Into;
                int count = d.Dice.Between(6, 8);
                var at = new Vector2[count];
                for (int i = 0; i < count; i++)
                {
                    float a = i * 2.4f + d.Dice.Between(-0.3f, 0.3f), r = 0.25f + 0.68f * i / count;
                    at[i] = new Vector2(Mathf.Cos(a) * r, 1f + Mathf.Sin(a) * r);
                }
                m.Shine(glow, 0.8f);
                for (int i = 1; i < count; i++)
                {
                    // Each star is joined to the nearest one that is already in the picture.
                    int near = 0;
                    for (int n = 1; n < i; n++)
                        if ((at[n] - at[i]).sqrMagnitude < (at[near] - at[i]).sqrMagnitude)
                            near = n;
                    Stroke(m, at[near], at[i], 0.013f, 0.005f);
                }
                foreach (Vector2 p in at)
                {
                    m.Shine(star, 1.8f);
                    SmallStar(m, p, d.Dice.Between(0.05f, 0.12f), 0.008f);
                }
            }, p => { p.Bottom = 3.3f; p.Weight = 2f; p.Chance = 0.85f; p.EveryStorey = false; });
            w.Feature("Eclipse", WallSpot.Bays, 1, new[] { 1.8f }, d =>
            {
                PropMesh m = d.Into;
                var middle = new Vector2(0f, 0.9f);
                m.Shine(k.Fire, 1.3f);
                for (int i = 0; i < 12; i++)
                {
                    float a = i * 30f * Mathf.Deg2Rad;
                    var way = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                    Stroke(m, middle + way * 0.5f, middle + way * (i % 2 == 0 ? 0.88f : 0.7f), 0.05f, 0.005f, 0.004f);
                }
                m.Shine(k.Fire, 2.2f);
                Flat(m, Regular(16, 0.55f, 0f, middle), 0.008f);
                m.Paint(new Color(0.03f, 0.03f, 0.05f), Glossy);
                Flat(m, Regular(16, 0.49f, 0f, middle + new Vector2(0.015f, 0.015f)), 0.013f);
            }, p => { p.Bottom = 3.4f; p.Chance = 0.85f; });
            w.Feature("Phases Of The Moon", WallSpot.OverDoors, 1, new[] { 0.5f }, d =>
            {
                PropMesh m = d.Into;
                for (int i = 0; i < 5; i++)
                {
                    var at = new Vector2((i - 2) * 0.42f, 0.25f + (2 - Mathf.Abs(i - 2)) * 0.05f);
                    float r = i == 2 ? 0.2f : 0.14f;
                    m.Paint(edge, Glossy);
                    Flat(m, Regular(10, r + 0.02f, 0f, at), 0.005f);
                    m.Shine(star, 1.2f);
                    if (i == 2)
                        Flat(m, Regular(10, r, 0f, at), 0.009f);
                    else
                    {
                        m.Push(V(at.x, at.y, 0f), V(0f, 0f, i < 2 ? 180f : 0f));
                        Crescent(m, Vector2.zero, r * (i == 0 || i == 4 ? 0.85f : 1f), 0.009f);
                        m.Pop();
                    }
                }
            }, p => { p.Bottom = w.BandHeight + 0.5f; p.Chance = 0.9f; });
            w.Feature("Star Dust", WallSpot.Anywhere, 5, new[] { 1.4f }, d =>
            {
                PropMesh m = d.Into;
                for (int i = 0; i < 14; i++)
                {
                    m.Shine(d.Dice.Chance(0.3f) ? glow : star, d.Dice.Between(0.6f, 1.6f));
                    Flat(m, Regular(4, d.Dice.Between(0.008f, 0.024f), 0f, new Vector2(d.Dice.Between(-0.6f, 0.6f), d.Dice.Between(0f, 1.4f))), 0.005f);
                }
            }, p => { p.Bottom = 0.6f; p.Highest = 6f; p.Chance = 0.35f; p.Weight = 0.3f; p.Corridors = true; });
        }

        // ------------------------------------------------------------------ small things

        /// <summary>A triangle that is seen from outside, whichever way round its corners are given.</summary>
        private static void Tri(PropMesh m, Vector3 a, Vector3 b, Vector3 c, Vector3 outside)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outside) > 0f)
                m.Triangle(a, b, c);
            else
                m.Triangle(a, c, b);
        }

        /// <summary>A block under a cornice: its front, its underside and its two sides.</summary>
        private static void Dentil(PropMesh m, Rect r, float z0, float z1)
        {
            m.Quad(V(r.xMin, r.yMin, z1), V(r.xMax, r.yMin, z1), V(r.xMax, r.yMax, z1), V(r.xMin, r.yMax, z1), Vector3.forward);
            m.Quad(V(r.xMin, r.yMin, z0), V(r.xMax, r.yMin, z0), V(r.xMax, r.yMin, z1), V(r.xMin, r.yMin, z1), Vector3.down);
            m.Quad(V(r.xMin, r.yMin, z0), V(r.xMin, r.yMin, z1), V(r.xMin, r.yMax, z1), V(r.xMin, r.yMax, z0), Vector3.left);
            m.Quad(V(r.xMax, r.yMin, z0), V(r.xMax, r.yMin, z1), V(r.xMax, r.yMax, z1), V(r.xMax, r.yMax, z0), Vector3.right);
        }
    }
}
