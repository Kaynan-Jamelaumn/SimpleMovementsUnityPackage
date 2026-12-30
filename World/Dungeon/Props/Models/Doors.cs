using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    // The ordinary doors: every kind of dungeon has its own, in three versions. One leaf on hinges, seen from both sides.
    public static partial class PropModels
    {
        /// <summary>How many versions of its door every kind of dungeon has.</summary>
        public const int DoorVersions = 3;

        /// <summary>
        /// The ordinary door of a kind of dungeon, for a doorway <paramref name="width"/> by <paramref name="height"/> metres: a "Leaf" with a
        /// collider of its own, its hinges on its left, that may swing to both sides.
        /// </summary>
        public static PropDesign Door(PropPalette colors, DungeonType type, float width, float height, int version = 0)
        {
            PropDesign d = NewDoor(colors, type, version);
            Leaf(d, d.Part("Leaf", V(-width * 0.5f, 0f, 0f)), type, width, height, false);
            return d;
        }

        /// <summary>The same for a wide doorway: two leaves that meet in its middle.</summary>
        public static PropDesign DoubleDoor(PropPalette colors, DungeonType type, float width, float height, int version = 0)
        {
            PropDesign d = NewDoor(colors, type, version);
            Leaf(d, d.Part("Leaf Left", V(-width * 0.5f, 0f, 0f)), type, width * 0.5f, height, false);
            // (What a joiner, a mason or a founder makes is made in pairs; no two boards are alike.)
            if (type == DungeonType.Crypt || type == DungeonType.Cathedral || type == DungeonType.Tower || type == DungeonType.Labyrinth)
                d.StartOver();
            // (Turned round, with its faces the other way: both show the same side.)
            Leaf(d, d.Part("Leaf Right", V(width * 0.5f, 0f, 0f), V(0f, 180f, 0f)), type, width * 0.5f, height, true);
            return d;
        }

        private static PropDesign NewDoor(PropPalette colors, DungeonType type, int version) =>
            new PropDesign(colors, BookDice.Mix(0x446F6F72u, (uint)type), ((version % DoorVersions) + DoorVersions) % DoorVersions);

        private static void Leaf(PropDesign d, PropPart leaf, DungeonType type, float width, float height, bool turned)
        {
            float w = width - 0.016f, h = height - 0.024f;
            leaf.Solid.Add(new Bounds(V(width * 0.5f, height * 0.5f, 0f), V(width, height, 0.12f)));
            d.Draw(leaf, () =>
            {
                d.Into.Push(V(width * 0.5f, 0.012f, 0f));
                switch (type)
                {
                    case DungeonType.Crypt: TombDoor(d, w, h, turned); break;
                    case DungeonType.DeepCaves: MineDoor(d, w, h, turned); break;
                    case DungeonType.Fortress: StuddedDoor(d, w, h, turned, false); break;
                    case DungeonType.DragonsDen: StuddedDoor(d, w, h, turned, true); break;
                    case DungeonType.Labyrinth: BronzeDoor(d, w, h, turned, true); break;
                    case DungeonType.SunkenTemple: BronzeDoor(d, w, h, turned, false); break;
                    case DungeonType.VolcanicForge: ForgedDoor(d, w, h, turned); break;
                    case DungeonType.Cathedral: CarvedDoor(d, w, h, turned); break;
                    case DungeonType.Tower: PanelledDoor(d, w, h, turned); break;
                    case DungeonType.Prison: CellDoor(d, w, h, turned); break;
                    case DungeonType.FrozenDepths: FrozenDoor(d, w, h, turned); break;
                    case DungeonType.OvergrownRuins: OvergrownDoor(d, w, h, turned); break;
                    case DungeonType.FungalHive: HiveDoor(d, w, h, turned); break;
                    case DungeonType.ChasmIslands: PoleDoor(d, w, h, turned); break;
                    case DungeonType.AstralVoid: StarDoor(d, w, h, turned); break;
                    // (The houses of a city have painted doors, no two alike.)
                    case DungeonType.Undercity: PlankDoor(d, w, h, turned, Mix(new[] { d.Colors.OtherCloth, d.Colors.Cloth, d.Colors.DarkLeaf }[d.Variant], d.Colors.Wood, 0.35f)); break;
                    default: PlankDoor(d, w, h, turned, d.Colors.Wood); break;
                }
                HingePins(d, w, h);
                d.Into.Pop();
            });
        }

        // ------------------------------------------------------------------ what doors are made of

        /// <summary>How high the handle and a window to look through are.</summary>
        private static float Hand(float h) => Mathf.Min(1.08f, h * 0.38f);
        private static float Eye(float h) => Mathf.Min(1.5f, h * 0.54f);

        /// <summary>
        /// Draws on both faces of a leaf, its front first (on its back when it is <paramref name="turned"/> round). The free edge
        /// is at <c>s * w / 2</c> there, the hinges at the other one.
        /// </summary>
        private static void Faces(PropDesign d, bool turned, Action<float, bool> draw)
        {
            for (int i = 0; i < 2; i++)
            {
                bool behind = i == 0 == turned;
                if (behind)
                    d.Into.Push(default, V(0f, 180f, 0f));
                draw(behind ? -1f : 1f, i == 0);
                if (behind)
                    d.Into.Pop();
            }
        }

        /// <summary>Upright boards that make a door, with a window across some of them (<paramref name="wide"/> boards, 0 = none). Returns the window.</summary>
        private static Rect Upright(PropDesign d, float w, float h, float thick, int count, Color color, int wide = 0, float low = 0f, float tall = 0.36f, float gap = 0.008f, float ragged = 0f)
        {
            float each = w / count;
            int first = (count - wide) / 2;
            for (int i = 0; i < count; i++)
            {
                float x = -w * 0.5f + (i + 0.5f) * each, foot = ragged > 0f ? d.Dice.Between(0f, ragged) : 0f;
                d.Into.Paint(d.Vary(color, 0.14f));
                if (wide > 0 && i >= first && i < first + wide)
                {
                    d.Into.Box(V(x, (low + foot) * 0.5f, 0f), V(each - gap, low - foot, thick));
                    d.Into.Box(V(x, (low + tall + h) * 0.5f, 0f), V(each - gap, h - low - tall, thick));
                }
                else
                    d.Into.Box(V(x, (h + foot) * 0.5f, 0f), V(each - gap, h - foot, thick));
            }
            return new Rect(-w * 0.5f + first * each, low, wide * each, tall);
        }

        /// <summary>A window with bars, in a frame that stands out on both faces.</summary>
        private static void Grate(PropDesign d, Rect hole, float thick, Color iron, int bars = 3)
        {
            PropMesh m = d.Into.Paint(iron, Metal);
            float deep = thick + 0.03f;
            for (int s = -1; s <= 1; s += 2)
            {
                m.Box(V(hole.center.x + s * hole.width * 0.5f, hole.center.y, 0f), V(0.045f, hole.height + 0.045f, deep));
                m.Box(V(hole.center.x, hole.center.y + s * hole.height * 0.5f, 0f), V(hole.width + 0.045f, 0.045f, deep));
            }
            for (int i = 0; i < bars; i++)
            {
                float x = hole.xMin + (i + 1f) * hole.width / (bars + 1f);
                m.Rod(V(x, hole.yMin, 0f), V(x, hole.yMax, 0f), 0.012f, null, 5);
            }
            m.Rod(V(hole.xMin, hole.center.y, 0f), V(hole.xMax, hole.center.y, 0f), 0.01f, null, 5);
        }

        /// <summary>An iron strap across a face, from the hinges on: it ends in a point, nailed down.</summary>
        private static void Strap(PropDesign d, float s, float w, float y, float z, Color iron, float reach = 0.74f, PaintFinish finish = PaintFinish.Metal)
        {
            PropMesh m = d.Into;
            float from = -s * w * 0.5f, to = from + s * w * reach;
            m.Paint(d.Vary(iron, 0.06f), finish).Box(V((from + to) * 0.5f, y, z), V(w * reach, 0.07f, 0.016f));
            PlateAt(m, Scaled(Diamond, 0.085f, 0.07f), V(to, y, z), 0.016f);
            m.Paint(Light(iron, 0.16f), finish);
            for (int i = 0; i < 4; i++)
                m.Ball(V(Mathf.Lerp(from, to, 0.14f + i * 0.27f), y, z + 0.008f), V(0.018f, 0.018f, 0.011f), 5, 2);
        }

        /// <summary>Small hinges on the post of a joiner's door.</summary>
        private static void Hinges(PropDesign d, float s, float w, float h, float z, float post, Color metal)
        {
            foreach (float y in new[] { h * 0.11f, h * 0.87f })
            {
                d.Into.Paint(d.Vary(metal, 0.05f), Metal).Box(V(-s * (w - post) * 0.5f, y, z + 0.005f), V(post - 0.03f, 0.13f, 0.012f));
                d.Into.Paint(Light(metal, 0.2f), Metal);
                for (int i = -1; i <= 1; i += 2)
                    d.Into.Ball(V(-s * (w - post) * 0.5f, y + i * 0.042f, z + 0.011f), V(0.014f, 0.014f, 0.009f), 5, 2);
            }
        }

        /// <summary>A ring to pull at, on a round plate.</summary>
        private static void RingHandle(PropDesign d, Vector3 at, Color metal, float size = 0.075f)
        {
            PropMesh m = d.Into.Paint(d.Vary(metal, 0.05f), Metal);
            PlateAt(m, Regular(8, size * 0.9f, 22.5f), at + V(0f, 0f, 0.006f), 0.016f);
            m.Paint(Light(metal, 0.2f), Metal).Ball(at + V(0f, 0.012f, 0.02f), V(0.024f, 0.024f, 0.022f), 6, 3);
            Ring(m, at + V(0f, -size * 0.8f, 0.032f), size, 0.016f, V(90f, 0f, 0f), 10);
        }

        /// <summary>A keyhole in its plate.</summary>
        private static void Keyhole(PropDesign d, Vector3 at, Color metal)
        {
            PropMesh m = d.Into.Paint(metal, Metal).Box(at + V(0f, 0f, 0.005f), V(0.085f, 0.15f, 0.014f));
            m.Paint(d.Colors.Soot);
            PlateAt(m, Regular(6, 0.017f), at + V(0f, 0.018f, 0.0125f), 0.004f);
            m.Box(at + V(0f, -0.018f, 0.0125f), V(0.014f, 0.05f, 0.004f));
        }

        private static void HingePins(PropDesign d, float w, float h)
        {
            d.Into.Paint(Dark(d.Colors.Iron, 0.85f), Metal);
            foreach (float y in new[] { h * 0.11f, h * 0.87f })
                d.Into.Rod(V(-w * 0.5f + 0.004f, y - 0.1f, 0f), V(-w * 0.5f + 0.004f, y + 0.1f, 0f), 0.03f, null, 7);
        }

        /// <summary>A flat frame on a face: strips along the edges of a rectangle, inside it.</summary>
        private static void Border(PropMesh m, Rect r, float z, float wide, float thick)
        {
            for (int s = -1; s <= 1; s += 2)
            {
                m.Box(V(r.center.x + s * (r.width - wide) * 0.5f, r.center.y, z), V(wide, r.height, thick));
                m.Box(V(r.center.x, r.center.y + s * (r.height - wide) * 0.5f, z), V(r.width - wide * 2f, wide, thick));
            }
        }

        /// <summary>A pointed arch as a moulding on a face, standing on <paramref name="foot"/>; its sides are <paramref name="spring"/> high.</summary>
        private static void PointedArch(PropMesh m, Vector3 foot, float half, float spring, float width, float thick)
        {
            const int steps = 5;
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 last = foot + V(s * half, 0f, 0f);
                for (int i = 0; i <= steps; i++)
                {
                    float a = i * 60f / steps * Mathf.Deg2Rad;
                    Vector3 next = foot + V(s * half * (2f * Mathf.Cos(a) - 1f), spring + 2f * half * Mathf.Sin(a), 0f);
                    // (A little longer than it is, or there would be notches in the bends.)
                    Vector3 more = (next - last).normalized * (width * 0.16f);
                    Strip(m, last - more, next + more, width, thick);
                    last = next;
                }
            }
        }

        private static void Studs(PropDesign d, Color metal, float w, float y, float z, int count, float size = 0.022f)
        {
            d.Into.Paint(Light(metal, 0.16f), Metal);
            for (int i = 0; i < count; i++)
                d.Into.Ball(V(-w * 0.5f + (i + 0.5f) * w / count, y, z), V(size, size, size * 0.6f), 5, 2);
        }

        // ------------------------------------------------------------------ planks

        /// <summary>Boards with iron straps in front; ledges and braces behind. Its second version has a window.</summary>
        private static void PlankDoor(PropDesign d, float w, float h, bool turned, Color wood, float ragged = 0f, Color? metal = null, float gap = 0.008f)
        {
            PropMesh m = d.Into;
            const float thick = 0.06f;
            Color iron = metal ?? d.Colors.Iron;
            int n = Mathf.Max(5, Mathf.RoundToInt(w / 0.205f));
            bool window = d.Variant == 1;
            Rect hole = Upright(d, w, h, thick, n, wood, window ? (n % 2 == 0 ? 2 : 1) : 0, Eye(h), 0.38f, gap, ragged);
            if (window)
                Grate(d, hole, thick, iron, hole.width > 0.3f ? 3 : 2);
            float[] at = { h * 0.11f, h * 0.45f, h * 0.87f };
            const float z = thick * 0.5f;
            Faces(d, turned, (s, front) =>
            {
                if (front)
                {
                    foreach (float y in at)
                        Strap(d, s, w, y, z + 0.007f, iron);
                    if (d.Variant == 2)
                    {
                        // An iron plate where feet push it open.
                        float top = h * 0.11f + 0.17f;
                        m.Paint(d.Vary(Dark(iron, 0.8f), 0.05f), Metal).Box(V(0f, top * 0.5f + 0.02f, z + 0.001f), V(w * 0.94f, top - 0.04f, 0.008f));
                        foreach (float y in new[] { 0.06f, top - 0.04f })
                            Studs(d, iron, w * 0.9f, y, z + 0.005f, 5, 0.014f);
                    }
                }
                else
                {
                    Color dark = Mix(wood, d.Colors.DarkWood, 0.55f);
                    foreach (float y in at)
                        m.Paint(d.Vary(dark)).Box(V(0f, y, z + 0.02f), V(w - 0.05f, 0.17f, 0.04f));
                    // Braces, from the hinges up to the free edge.
                    if (!window)
                        Strip(m.Paint(d.Vary(dark)), V(-s * w * 0.4f, at[1] + 0.1f, z + 0.0175f), V(s * w * 0.4f, at[2] - 0.1f, z + 0.0175f), 0.14f, 0.035f);
                    Strip(m.Paint(d.Vary(dark)), V(-s * w * 0.4f, at[0] + 0.1f, z + 0.0175f), V(s * w * 0.4f, at[1] - 0.1f, z + 0.0175f), 0.14f, 0.035f);
                }
                RingHandle(d, V(s * (w * 0.5f - 0.12f), Hand(h), z), iron);
            });
        }

        /// <summary>Rough timber across rough boards, like everything in a mine.</summary>
        private static void MineDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            const float thick = 0.055f, z = thick * 0.5f;
            int n = Mathf.Max(4, Mathf.RoundToInt(w / 0.25f));
            Upright(d, w, h, thick, n, d.Colors.Wood, 0, 0f, 0f, 0.016f, 0.05f);
            Color timber = Mix(d.Colors.Wood, d.Colors.PaleWood, 0.35f);
            Faces(d, turned, (s, front) =>
            {
                float[] at = { h * 0.11f, h * 0.49f, h * 0.87f };
                foreach (float y in at)
                {
                    m.Paint(d.Vary(timber)).Block(V(0f, y, z + 0.03f), V(w - 0.02f, d.Vary(0.17f, 0.12f), 0.06f), 0.012f, V(0f, 0f, d.Dice.Between(-1.2f, 1.2f)));
                    m.Paint(Dark(d.Colors.Iron, 0.9f), Metal);
                    for (int i = 0; i < n; i++)
                        m.Ball(V(-w * 0.5f + (i + 0.5f) * w / n, y + d.Dice.Between(-0.04f, 0.04f), z + 0.06f), V(0.014f, 0.014f, 0.008f), 5, 2);
                }
                for (int k = 0; k < 2; k++)
                {
                    bool crossed = d.Variant == 1 && k == 1 || d.Variant == 2;
                    float low = at[k] + 0.1f, high = at[k + 1] - 0.1f;
                    Strip(m.Paint(d.Vary(timber)), V(-s * w * 0.42f, low, z + 0.022f), V(s * w * 0.42f, high, z + 0.022f), 0.14f, 0.044f);
                    if (crossed)
                        Strip(m.Paint(d.Vary(timber)), V(s * w * 0.42f, low, z + 0.034f), V(-s * w * 0.42f, high, z + 0.034f), 0.14f, 0.044f);
                }
                // A loop of rope to pull at.
                var loop = new Vector3[7];
                for (int i = 0; i < loop.Length; i++)
                    loop[i] = V(s * (w * 0.5f - 0.1f), Hand(h) + Mathf.Cos(i * Mathf.PI / 6f) * 0.13f, z + 0.012f + Mathf.Sin(i * Mathf.PI / 6f) * 0.075f);
                m.Paint(d.Colors.Rope).Path(loop, 0.016f, null, 5);
            });
        }

        // ------------------------------------------------------------------ iron on oak

        /// <summary>Dark oak in iron bands full of studs. A dragon has been at the ones of its den.</summary>
        private static void StuddedDoor(PropDesign d, float w, float h, bool turned, bool scorched)
        {
            PropMesh m = d.Into;
            const float thick = 0.075f, z = thick * 0.5f;
            Color iron = d.Colors.Iron, wood = scorched ? Mix(d.Colors.Wood, d.Colors.Soot, 0.4f) : Mix(d.Colors.Wood, d.Colors.DarkWood, 0.45f);
            int n = Mathf.Max(5, Mathf.RoundToInt(w / 0.21f));
            bool window = d.Variant == 1;
            Rect hole = Upright(d, w - 0.02f, h - 0.02f, thick, n, wood, window ? (n % 2 == 0 ? 2 : 1) : 0, Eye(h), 0.3f, 0.006f);
            if (window)
                Grate(d, hole, thick, iron, 3);
            float[] at = { h * 0.05f, h * 0.24f, h * 0.45f, h * 0.68f, h * 0.95f };
            Faces(d, turned, (s, front) =>
            {
                m.Paint(d.Vary(iron, 0.05f), Metal);
                Border(m, new Rect(-w * 0.5f, 0f, w, h), z + 0.008f, 0.07f, 0.02f);
                foreach (float y in at)
                {
                    m.Paint(d.Vary(iron, 0.07f), Metal).Box(V(0f, y, z + 0.009f), V(w - 0.02f, 0.1f, 0.024f));
                    Studs(d, iron, w - 0.06f, y, z + 0.021f, Mathf.RoundToInt(w / 0.16f));
                }
                if (d.Variant == 2)
                {
                    // The arms of the house.
                    Vector3 middle = V(0f, h * 0.565f, z + 0.016f);
                    m.Paint(Dark(d.Colors.Cloth, 0.9f), Metal);
                    PlateAt(m, Regular(10, 0.24f), middle, 0.03f);
                    m.Paint(d.Colors.Brass, Metal);
                    Ring(m, middle + V(0f, 0f, 0.012f), 0.235f, 0.028f, V(90f, 0f, 0f), 14);
                    Emblem(d, middle + V(0f, -0.01f, 0.022f), 0.27f, scorched ? 2 : 4, 0.016f);
                }
                Vector3 hand = V(s * (w * 0.5f - 0.16f), Hand(h), z);
                RingHandle(d, hand, scorched ? d.Colors.Rust : d.Colors.Steel, 0.085f);
                if (!scorched)
                    return;
                // Soot, and what its claws left.
                m.Paint(d.Colors.Soot);
                for (int i = 0; i < 4; i++)
                {
                    var blot = new Vector2[9];
                    float r = d.Dice.Between(0.1f, 0.2f);
                    for (int k = 0; k < blot.Length; k++)
                        blot[k] = new Vector2(Mathf.Sin(k * Mathf.PI * 2f / 9f), Mathf.Cos(k * Mathf.PI * 2f / 9f) * 1.35f) * (r * d.Dice.Between(0.7f, 1f));
                    PlateAt(m, blot, V(d.Dice.Between(-0.32f, 0.32f) * w, h * d.Dice.Between(0.12f, 0.62f), z + 0.001f), 0.003f);
                }
                if (front)
                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 top = V((i - 1.6f) * 0.12f + 0.08f, h * (d.Variant == 0 ? 0.8f : 0.43f) - i * 0.05f, z + 0.021f), end = top + V(-0.24f, -0.62f, 0f);
                        Strip(m.Paint(d.Vary(d.Colors.PaleWood, 0.1f)), top, end, 0.035f, 0.005f);
                        Strip(m.Paint(d.Colors.Soot), top + V(0f, 0f, 0.002f), end + V(0f, 0f, 0.002f), 0.014f, 0.005f);
                    }
            });
        }

        // ------------------------------------------------------------------ frames and panels

        /// <summary>The frame of a joiner's door: posts and rails round fields, the same on both faces. Returns the fields (row by row from below).</summary>
        private static List<Rect> Framed(PropDesign d, float w, float h, Color wood, Color field, float[] rails, int across, float post = 0.13f, float thick = 0.085f)
        {
            PropMesh m = d.Into;
            var fields = new List<Rect>();
            m.Paint(d.Vary(field, 0.05f)).Box(V(0f, h * 0.5f, 0f), V(w - 0.02f, h - 0.02f, thick * 0.45f));
            for (int s = -1; s <= 1; s += 2)
                m.Paint(d.Vary(wood, 0.06f)).Box(V(s * (w - post) * 0.5f, h * 0.5f, 0f), V(post, h, thick));
            float inner = w - post * 2f, mid = post * 0.55f, wide = (inner - mid * (across - 1)) / across;
            for (int r = 0; r < rails.Length; r++)
            {
                // (Rails are given by the height of their middle; the lowest is the broadest.)
                float tall = r == 0 ? post * 1.7f : post;
                float y = r == 0 ? tall * 0.5f : r == rails.Length - 1 ? h - tall * 0.5f : rails[r];
                m.Paint(d.Vary(wood, 0.06f)).Box(V(0f, y, 0f), V(inner, tall, thick * 0.97f));
                if (r + 1 >= rails.Length)
                    continue;
                float low = y + tall * 0.5f, high = r + 1 == rails.Length - 1 ? h - post : rails[r + 1] - post * 0.5f;
                for (int c = 0; c < across; c++)
                {
                    float x = -inner * 0.5f + c * (wide + mid);
                    fields.Add(new Rect(x, low, wide, high - low));
                    if (c > 0)
                        m.Paint(d.Vary(wood, 0.06f)).Box(V(x - mid * 0.5f, (low + high) * 0.5f, 0f), V(mid, high - low, thick * 0.94f));
                }
            }
            return fields;
        }

        /// <summary>A church door: tracery, gilded rosettes, or a rose of coloured glass.</summary>
        private static void CarvedDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            Color wood = d.Colors.Wood, field = d.Colors.DarkWood, gold = d.Colors.Gold;
            const float thick = 0.085f, z = thick * 0.5f, deep = thick * 0.225f;
            List<Rect> fields = d.Variant == 2
                ? Framed(d, w, h, wood, field, new[] { 0f, h * 0.24f, h * 0.43f, h * 0.62f, h * 0.81f, h }, 2, 0.12f)
                : Framed(d, w, h, wood, field, new[] { 0f, h * 0.42f, h }, d.Variant == 1 ? 1 : 2);
            Rect upper = fields[fields.Count - 1];
            float round = upper.width * 0.44f;
            Vector3 rose = V(upper.center.x, upper.yMax - round - 0.12f, 0f);
            Faces(d, turned, (s, front) =>
            {
                for (int i = 0; i < fields.Count; i++)
                {
                    Rect f = fields[i];
                    Vector3 middle = V(s * f.center.x, f.center.y, deep);
                    if (d.Variant == 2)
                    {
                        // Ten small fields, a gilded rosette in each.
                        m.Paint(d.Vary(wood, 0.08f)).Box(middle + V(0f, 0f, 0.008f), V(f.width - 0.07f, f.height - 0.07f, 0.016f));
                        m.Paint(d.Vary(gold, 0.06f), Metal);
                        Emblem(d, middle + V(0f, 0f, 0.022f), Mathf.Min(f.width, f.height) * 0.6f, new[] { 1, 0, 6, 2, 1 }[(i + i / 2) % 5], 0.014f);
                    }
                    else if (f.yMin < h * 0.3f)
                    {
                        // Folded linen, as carvers do it.
                        int folds = Mathf.Max(3, Mathf.RoundToInt(f.width / 0.09f));
                        for (int k = 0; k < folds; k++)
                            m.Paint(d.Vary(wood, 0.07f)).Box(middle + V(((k + 0.5f) / folds - 0.5f) * (f.width - 0.08f), 0f, 0.012f), V((f.width - 0.08f) / folds * 0.62f, f.height - (k % 2 == 0 ? 0.12f : 0.18f), 0.024f));
                    }
                    else if (d.Variant == 0)
                    {
                        // A tall window of wood: a pointed arch, two smaller ones in it, a gilded sign above them.
                        float half = f.width * 0.5f - 0.03f, spring = f.height - half * 1.732f - 0.06f;
                        m.Paint(d.Vary(wood, 0.05f));
                        PointedArch(m, V(middle.x, f.yMin, deep + 0.014f), half, spring, 0.045f, 0.028f);
                        for (int k = -1; k <= 1; k += 2)
                            PointedArch(m, V(middle.x + k * half * 0.48f, f.yMin, deep + 0.011f), half * 0.42f, spring * 0.78f, 0.03f, 0.022f);
                        m.Paint(gold, Metal);
                        Emblem(d, V(middle.x, f.yMin + spring + half * 0.62f, deep + 0.012f), half * 0.8f, 0, 0.02f);
                    }
                }
                if (d.Variant == 1)
                {
                    // The rose: coloured glass, seen from both sides.
                    Vector3 c = V(s * rose.x, rose.y, deep);
                    m.Paint(d.Vary(wood, 0.05f));
                    Ring(m, c + V(0f, 0f, 0.02f), round - 0.02f, 0.05f, V(90f, 0f, 0f), 18);
                    Color[] glass = { d.Colors.Cloth, d.Colors.OtherCloth, d.Colors.Gold, d.Colors.Magic };
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 way = V(Mathf.Sin(i * Mathf.PI / 4f), Mathf.Cos(i * Mathf.PI / 4f), 0f);
                        m.Shine(Light(glass[i % 2], 0.1f), 0.55f);
                        PlateAt(m, Regular(8, round * 0.26f), c + way * round * 0.6f + V(0f, 0f, 0.008f), 0.012f);
                        m.Paint(d.Vary(wood, 0.05f));
                        Vector3 between = V(Mathf.Sin((i + 0.5f) * Mathf.PI / 4f), Mathf.Cos((i + 0.5f) * Mathf.PI / 4f), 0f);
                        Strip(m, c + between * round * 0.24f + V(0f, 0f, 0.014f), c + between * round * 0.95f + V(0f, 0f, 0.014f), 0.022f, 0.028f);
                    }
                    m.Shine(glass[2], 0.7f);
                    PlateAt(m, Regular(8, round * 0.2f), c + V(0f, 0f, 0.012f), 0.014f);
                    // Three narrow arches below it.
                    float foot = upper.yMin, room = c.y - round - foot - 0.08f, half = upper.width / 6f - 0.012f, spring = Mathf.Max(0.1f, room - half * 1.732f);
                    for (int k = -1; k <= 1; k++)
                    {
                        m.Paint(d.Vary(wood, 0.05f));
                        PointedArch(m, V(c.x + k * upper.width / 3f, foot, deep + 0.012f), half, spring, 0.03f, 0.024f);
                    }
                }
                Hinges(d, s, w, h, z, 0.12f, gold);
                RingHandle(d, V(s * (w * 0.5f - 0.065f), Hand(h) + 0.08f, z), gold, 0.068f);
            });
        }

        /// <summary>The painted doors of a mage's tower: a round window, the stars, the moon.</summary>
        private static void PanelledDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            Color paint = Mix(d.Colors.OtherCloth, d.Colors.Cloth, d.Variant * 0.4f), wood = d.Colors.Wood;
            const float thick = 0.085f, z = thick * 0.5f, deep = thick * 0.225f;
            List<Rect> fields = Framed(d, w, h, wood, Mix(paint, d.Colors.DarkWood, 0.35f), d.Variant == 1 ? new[] { 0f, h * 0.25f, h * 0.45f, h } : new[] { 0f, h * 0.42f, h * 0.7f, h }, d.Variant == 1 ? 2 : 1, 0.14f);
            Faces(d, turned, (s, front) =>
            {
                for (int i = 0; i < fields.Count; i++)
                {
                    Rect f = fields[i];
                    Vector3 middle = V(s * f.center.x, f.center.y, deep);
                    m.Paint(d.Vary(paint, 0.07f)).Block(middle + V(0f, 0f, 0f), V(f.width - 0.08f, f.height - 0.08f, 0.03f), 0.004f);
                    Vector3 on = middle + V(0f, 0f, 0.02f);
                    float size = Mathf.Min(f.width, f.height);
                    if (d.Variant == 1)
                    {
                        m.Paint(d.Colors.Silver, Metal);
                        if (i >= fields.Count - 2)
                        {
                            // The moon growing on one side and waning on the other, stars about it.
                            Vector3 moon = on + V(0f, f.height * 0.2f, 0f);
                            PlateAt(m, Regular(14, size * 0.3f), moon, 0.014f);
                            m.Paint(d.Vary(paint, 0.04f));
                            PlateAt(m, Regular(14, size * 0.26f), moon + V((f.center.x > 0f ? 1f : -1f) * s * size * 0.13f, size * 0.03f, 0.003f), 0.014f);
                            m.Paint(d.Colors.Silver, Metal);
                            for (int k = 0; k < 5; k++)
                                Star(m, on + V(d.Dice.Between(-0.32f, 0.32f) * f.width, d.Dice.Between(-0.42f, -0.04f) * f.height, 0f), d.Dice.Between(0.02f, 0.035f), 0.012f);
                        }
                        else
                            Emblem(d, on, size * 0.5f, i < 2 ? 1 : 6, 0.012f);
                    }
                    else if (i == fields.Count - 1)
                    {
                        // A round window that somebody still has a lamp behind.
                        float r = size * 0.36f;
                        m.Shine(Light(d.Colors.Glass, 0.2f), 0.5f);
                        PlateAt(m, Regular(12, r), on, 0.012f);
                        m.Paint(d.Colors.Brass, Metal);
                        Ring(m, on + V(0f, 0f, 0.008f), r, 0.04f, V(90f, 0f, 0f), 14);
                        for (int k = 0; k < 2; k++)
                            m.Box(on + V(0f, 0f, 0.008f), V(k == 0 ? r * 2f : 0.018f, k == 0 ? 0.018f : r * 2f, 0.018f));
                    }
                    else if (d.Variant == 2 && i == 1)
                    {
                        m.Paint(d.Colors.Gold, Metal);
                        Emblem(d, on, size * 0.72f, 7, 0.012f);
                    }
                    else
                    {
                        // A constellation.
                        var stars = new Vector3[5];
                        for (int k = 0; k < stars.Length; k++)
                            stars[k] = on + V((k / 4f - 0.5f) * f.width * 0.62f, (k % 2 == 0 ? -1f : 1f) * d.Dice.Between(0.06f, 0.3f) * f.height, 0f);
                        m.Paint(Dark(d.Colors.Gold, 0.75f), Metal);
                        for (int k = 0; k + 1 < stars.Length; k++)
                            Strip(m, stars[k], stars[k + 1], 0.009f, 0.006f);
                        m.Paint(d.Colors.Gold, Metal);
                        for (int k = 0; k < stars.Length; k++)
                            Star(m, stars[k], k == 2 ? 0.075f : 0.045f, 0.014f, k == 2 ? 6 : 5);
                    }
                }
                Hinges(d, s, w, h, z, 0.14f, d.Colors.Brass);
                Vector3 hand = V(s * (w * 0.5f - 0.07f), Hand(h) + 0.02f, z);
                Keyhole(d, hand + V(0f, -0.14f, 0f), d.Colors.Brass);
                m.Paint(d.Colors.Brass, Metal).Rod(hand, hand + V(0f, 0f, 0.05f), 0.014f, null, 6).Ball(hand + V(0f, 0f, 0.07f), V(0.036f, 0.036f, 0.03f), 8, 4);
            });
        }

        // ------------------------------------------------------------------ all of metal

        /// <summary>The door of a cell: bars, an iron plate with a hatch, or half of each.</summary>
        private static void CellDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            Color iron = d.Colors.Iron, rust = Mix(d.Colors.Iron, d.Colors.Rust, 0.4f);
            float wall = d.Variant == 0 ? 0f : d.Variant == 1 ? h : h * 0.42f;
            // The frame.
            m.Paint(d.Vary(iron, 0.05f), Metal);
            for (int s = -1; s <= 1; s += 2)
                m.Box(V(s * (w * 0.5f - 0.03f), h * 0.5f, 0f), V(0.06f, h, 0.06f));
            foreach (float y in new[] { 0.035f, h * 0.42f, h - 0.035f })
                m.Box(V(0f, y, 0f), V(w - 0.1f, 0.07f, 0.055f));
            if (wall < h)
            {
                int bars = Mathf.Max(4, Mathf.RoundToInt(w / 0.15f));
                for (int i = 1; i < bars; i++)
                {
                    float x = -w * 0.5f + i * w / bars;
                    m.Paint(d.Vary(rust, 0.1f), Metal).Rod(V(x, wall, 0f), V(x, h, 0f), 0.017f, null, 6);
                }
                foreach (float y in new[] { h * 0.2f, h * 0.7f })
                    if (y > wall)
                        m.Paint(d.Vary(iron, 0.06f), Metal).Box(V(0f, y, 0f), V(w - 0.1f, 0.05f, 0.045f));
            }
            Rect hatch = new Rect(-0.2f, h * 0.29f, 0.4f, 0.2f), slit = new Rect(-0.17f, Eye(h) + 0.06f, 0.34f, 0.16f);
            if (wall > 0f)
            {
                // Plates, riveted together: with a slit to look in when they reach up to the top.
                if (wall >= h)
                {
                    float x0 = -w * 0.5f + 0.05f, x1 = w * 0.5f - 0.05f;
                    void Plate(float left, float right, float low, float high) => m.Paint(d.Vary(rust, 0.07f), Metal).Box(V((left + right) * 0.5f, (low + high) * 0.5f, 0f), V(right - left, high - low, 0.03f));
                    Plate(x0, x1, 0.05f, slit.yMin);
                    Plate(x0, x1, slit.yMax, h - 0.05f);
                    Plate(x0, slit.xMin, slit.yMin, slit.yMax);
                    Plate(slit.xMax, x1, slit.yMin, slit.yMax);
                    Grate(d, slit, 0.03f, iron, 4);
                }
                else
                    m.Paint(d.Vary(rust, 0.07f), Metal).Box(V(0f, wall * 0.5f, 0f), V(w - 0.1f, wall - 0.05f, 0.03f));
            }
            Faces(d, turned, (s, front) =>
            {
                if (wall > 0f)
                {
                    foreach (float y in new[] { 0.12f, wall - 0.08f })
                        Studs(d, iron, w - 0.16f, y, 0.017f, Mathf.RoundToInt(w / 0.17f), 0.017f);
                    if (wall >= h)
                        for (int i = 1; i < 6; i++)
                            for (int k = -1; k <= 1; k += 2)
                                m.Paint(Light(iron, 0.16f), Metal).Ball(V(k * (w * 0.5f - 0.1f), h * i / 6f, 0.017f), V(0.017f, 0.017f, 0.011f), 5, 2);
                    // The hatch for the bowl; it opens from outside.
                    m.Paint(Dark(iron, 0.8f), Metal);
                    Border(m, new Rect(hatch.x - 0.03f, hatch.y - 0.03f, hatch.width + 0.06f, hatch.height + 0.06f), 0.02f, 0.035f, 0.02f);
                    m.Paint(d.Vary(iron, 0.05f), Metal).Box(V(0f, hatch.center.y, 0.02f), V(hatch.width - 0.012f, hatch.height - 0.012f, 0.014f));
                    if (front)
                        m.Paint(Light(iron, 0.12f), Metal).Box(V(0f, hatch.yMax - 0.02f, 0.034f), V(0.15f, 0.03f, 0.02f)).Box(V(0f, hatch.yMin + 0.04f, 0.034f), V(0.09f, 0.03f, 0.03f));
                }
                // The lock in its box, and a bolt as thick as a wrist on the outside.
                float y0 = Hand(h);
                Vector3 box = V(s * (w * 0.5f - 0.15f), y0, 0.035f);
                m.Paint(d.Vary(Dark(iron, 0.85f), 0.04f), Metal).Block(box, V(0.24f, 0.28f, 0.06f), 0.012f);
                Keyhole(d, box + V(0f, 0.01f, 0.03f), d.Colors.Brass);
                if (front)
                {
                    float high = h * 0.42f + 0.16f;
                    m.Paint(Light(iron, 0.1f), Metal).Rod(V(s * w * 0.5f, high, 0.055f), V(s * (w * 0.5f - 0.5f), high, 0.055f), 0.022f, null, 7);
                    m.Rod(V(s * (w * 0.5f - 0.36f), high, 0.055f), V(s * (w * 0.5f - 0.36f), high - 0.07f, 0.09f), 0.012f, null, 5);
                    m.Paint(Dark(iron, 0.85f), Metal);
                    foreach (float x in new[] { 0.08f, 0.28f, 0.46f })
                        m.Box(V(s * (w * 0.5f - x), high, 0.045f), V(0.04f, 0.075f, 0.07f));
                }
                else
                    RingHandle(d, V(s * (w * 0.5f - 0.15f), y0 + 0.28f, 0.02f), iron, 0.06f);
            });
        }

        /// <summary>Cast bronze: the ways of a labyrinth, or the sun and the waves of a temple, green from the water.</summary>
        private static void BronzeDoor(PropDesign d, float w, float h, bool turned, bool maze)
        {
            PropMesh m = d.Into;
            Color bronze = maze ? Mix(d.Colors.Copper, d.Colors.Brass, 0.55f) : Mix(d.Colors.Brass, d.Colors.Copper, 0.3f), dark = Dark(bronze, 0.62f);
            const float thick = 0.075f, z = thick * 0.5f;
            m.Paint(dark, Metal).Box(V(0f, h * 0.5f, 0f), V(w, h, thick));
            Faces(d, turned, (s, front) =>
            {
                m.Paint(d.Vary(bronze, 0.05f), Metal);
                Border(m, new Rect(-w * 0.5f, 0f, w, h), z + 0.01f, 0.085f, 0.024f);
                float inner = w - 0.17f;
                foreach (float y in new[] { h * 0.29f, h * 0.71f })
                {
                    m.Paint(d.Vary(bronze, 0.05f), Metal).Box(V(0f, y, z + 0.009f), V(inner, 0.12f, 0.02f));
                    Studs(d, bronze, inner, y, z + 0.02f, 5, 0.026f);
                }
                Rect low = new Rect(-inner * 0.5f, 0.085f, inner, h * 0.29f - 0.145f), mid = new Rect(-inner * 0.5f, h * 0.29f + 0.06f, inner, h * 0.42f - 0.12f), top = new Rect(-inner * 0.5f, h * 0.71f + 0.06f, inner, h * 0.29f - 0.145f);
                if (maze)
                {
                    m.Paint(Light(bronze, 0.1f), Metal);
                    Meander(m, low, z + 0.008f, s);
                    Meander(m, top, z + 0.008f, s);
                    if (d.Variant == 1)
                        Bull(d, V(0f, mid.center.y - 0.04f, z), inner * 0.8f, bronze);
                    else
                        Winding(m, mid.center, Mathf.Min(mid.width, mid.height) * (d.Variant == 0 ? 0.94f : 0.6f), z + 0.008f, s, d.Variant == 0 ? 5 : 4);
                    if (d.Variant == 2)
                        for (int i = 0; i < 4; i++)
                            m.Paint(Light(bronze, 0.1f), Metal).Ball(V((i % 2 - 0.5f) * (mid.width - 0.16f), mid.center.y + (i / 2 - 0.5f) * (mid.height - 0.16f), z), V(0.055f, 0.055f, 0.035f), 8, 3);
                }
                else
                {
                    m.Paint(Light(bronze, 0.1f), Metal);
                    Waves(m, low, z + 0.007f, 4);
                    Waves(m, top, z + 0.007f, 4);
                    Vector3 middle = V(0f, mid.center.y, z);
                    float r = Mathf.Min(mid.width, mid.height) * 0.42f;
                    Ring(m, middle + V(0f, 0f, 0.008f), r, 0.045f, V(90f, 0f, 0f), 18);
                    if (d.Variant == 0)
                        Emblem(d, middle + V(0f, 0f, 0.01f), r * 1.75f, 2, 0.02f);
                    else if (d.Variant == 1)
                    {
                        // A trident.
                        m.Box(middle + V(0f, -r * 0.2f, 0.01f), V(0.045f, r * 1.4f, 0.022f)).Box(middle + V(0f, r * 0.12f, 0.01f), V(r * 0.94f, 0.045f, 0.022f));
                        for (int i = -1; i <= 1; i++)
                        {
                            m.Box(middle + V(i * r * 0.45f, r * 0.34f, 0.01f), V(0.04f, r * 0.42f, 0.022f));
                            PlateAt(m, new[] { new Vector2(-0.05f, 0f), new Vector2(0f, 0.12f), new Vector2(0.05f, 0f) }, middle + V(i * r * 0.45f, r * 0.53f, 0.01f), 0.022f);
                        }
                    }
                    else
                    {
                        // A shell.
                        for (int i = 0; i < 7; i++)
                        {
                            float a = (i - 3) * 19f * Mathf.Deg2Rad;
                            m.Paint(d.Vary(Light(bronze, 0.1f), 0.08f), Metal);
                            Vector3 tip = middle + V(Mathf.Sin(a) * r * 1.35f, -r * 0.62f + Mathf.Cos(a) * r * 1.35f, 0.012f);
                            Strip(m, middle + V(0f, -r * 0.62f, 0.012f), tip, 0.075f, 0.026f);
                            PlateAt(m, Regular(8, 0.05f), tip, 0.026f);
                        }
                        m.Box(middle + V(0f, -r * 0.66f, 0.012f), V(r * 0.7f, 0.07f, 0.03f));
                    }
                    // What the sea has done to it.
                    for (int i = 0; i < 9; i++)
                    {
                        var stain = new Vector2[8];
                        float size = d.Dice.Between(0.04f, 0.13f);
                        for (int k = 0; k < stain.Length; k++)
                            stain[k] = new Vector2(Mathf.Sin(k * Mathf.PI / 4f), Mathf.Cos(k * Mathf.PI / 4f) * 1.5f) * (size * d.Dice.Between(0.65f, 1f));
                        m.Paint(d.Vary(new Color(0.3f, 0.58f, 0.48f), 0.12f));
                        PlateAt(m, stain, V(d.Dice.Between(-0.4f, 0.4f) * w, h * Mathf.Pow(d.Dice.Between(0f, 1f), 1.6f) * 0.8f + 0.1f, z + 0.0015f), 0.003f);
                    }
                }
                // A lion's head with the ring in its mouth.
                Vector3 at = V(s * (w * 0.5f - 0.15f), h * 0.29f + 0.17f, z + 0.01f);
                m.Paint(Light(bronze, 0.06f), Metal).Ball(at + V(0f, 0.05f, 0f), V(0.075f, 0.08f, 0.05f), 9, 4).Ball(at + V(0f, 0.025f, 0.045f), V(0.034f, 0.028f, 0.026f), 6, 3);
                for (int i = -1; i <= 1; i += 2)
                    m.Paint(d.Colors.Soot).Ball(at + V(i * 0.027f, 0.068f, 0.045f), Vector3.one * 0.009f, 5, 2).Paint(Light(bronze, 0.06f), Metal).Ball(at + V(i * 0.058f, 0.115f, 0.01f), V(0.022f, 0.024f, 0.016f), 5, 2);
                m.Paint(Light(bronze, 0.25f), Metal);
                Ring(m, at + V(0f, -0.05f, 0.058f), 0.068f, 0.016f, V(82f, 0f, 0f), 12);
            });
        }

        /// <summary>The border of Greek keys: hooks one after the other.</summary>
        private static void Meander(PropMesh m, Rect r, float z, float s)
        {
            int rows = Mathf.Max(1, Mathf.RoundToInt(r.height / 0.34f)), n = Mathf.Max(2, Mathf.RoundToInt(r.width / 0.3f));
            float a = r.width / n, b = r.height / rows, t = Mathf.Min(a, b) * 0.13f;
            for (int row = 0; row < rows; row++)
                for (int i = 0; i < n; i++)
                {
                    float x = r.xMin + i * a, y = r.yMin + row * b;
                    void Bar(float x0, float y0, float x1, float y1) =>
                        m.Box(V(s * (x + (x0 + x1) * 0.5f * a), y + (y0 + y1) * 0.5f * b, z), V(Mathf.Abs(x1 - x0) * a + t, Mathf.Abs(y1 - y0) * b + t, 0.018f));
                    Bar(0.1f, 0.12f, 0.1f, 0.88f);
                    Bar(0.1f, 0.88f, 0.86f, 0.88f);
                    Bar(0.86f, 0.34f, 0.86f, 0.88f);
                    Bar(0.42f, 0.34f, 0.86f, 0.34f);
                    Bar(0.42f, 0.34f, 0.42f, 0.6f);
                    Bar(0.1f, 0.12f, 1.1f - (i == n - 1 ? 0.24f : 0f), 0.12f);
                }
        }

        /// <summary>A square way that winds to its middle.</summary>
        private static void Winding(PropMesh m, Vector2 middle, float size, float z, float s, int turns)
        {
            float step = size / (turns * 2f), t = step * 0.42f;
            var at = new Vector2(-size * 0.5f, -size * 0.5f);
            Vector2[] ways = { Vector2.up, Vector2.right, Vector2.down, Vector2.left };
            for (int i = 0; ; i++)
            {
                // (Two sides of the same length, then two shorter ones.)
                float length = size - step * (Mathf.Max(0, i - 1) / 2);
                if (length < step * 0.5f)
                    return;
                Vector2 to = at + ways[i % 4] * length;
                Vector2 c = (at + to) * 0.5f;
                m.Box(V(s * (middle.x + c.x), middle.y + c.y, z), V(Mathf.Abs(to.x - at.x) + t, Mathf.Abs(to.y - at.y) + t, 0.018f));
                at = to;
            }
        }

        /// <summary>The bull's head of the labyrinth.</summary>
        private static void Bull(PropDesign d, Vector3 at, float size, Color metal)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(metal, 0.05f), Metal);
            PlateAt(m, Scaled(new[] { new Vector2(-0.23f, 0.2f), new Vector2(0f, 0.27f), new Vector2(0.23f, 0.2f), new Vector2(0.16f, -0.1f), new Vector2(0.1f, -0.36f), new Vector2(-0.1f, -0.36f), new Vector2(-0.16f, -0.1f) }, size, size), at + V(0f, 0f, 0.02f), 0.05f);
            m.Ball(at + V(0f, -0.33f * size, 0.05f), V(0.13f, 0.09f, 0.05f) * size, 8, 3);
            m.Paint(Light(d.Colors.Bone, 0.05f), Glossy);
            for (int i = -1; i <= 1; i += 2)
                m.Path(new[] { at + V(i * 0.2f * size, 0.2f * size, 0.03f), at + V(i * 0.42f * size, 0.24f * size, 0.05f), at + V(i * 0.5f * size, 0.42f * size, 0.05f), at + V(i * 0.42f * size, 0.6f * size, 0.04f) }, 0.05f * size, 0.006f, 7);
            for (int i = -1; i <= 1; i += 2)
            {
                m.Shine(d.Colors.Ember, 1.2f).Ball(at + V(i * 0.115f * size, 0.06f * size, 0.045f), V(0.026f, 0.018f, 0.012f) * size * 1.6f, 6, 2);
                m.Paint(d.Vary(metal, 0.05f), Metal).Ball(at + V(i * 0.27f * size, 0.12f * size, 0.02f), V(0.09f, 0.04f, 0.025f) * size, 6, 2);
            }
        }

        /// <summary>Rows of waves.</summary>
        private static void Waves(PropMesh m, Rect r, float z, int rows)
        {
            int n = Mathf.Max(6, Mathf.RoundToInt(r.width / 0.075f));
            for (int row = 0; row < rows; row++)
            {
                float y = r.yMin + (row + 0.5f) * r.height / rows, high = r.height / rows * 0.24f;
                Vector3 At(int i) => V(r.xMin + 0.02f + i * (r.width - 0.04f) / n, y + Mathf.Sin(i * 1.35f + row * 1.6f) * high, z);
                for (int i = 0; i < n; i++)
                    Strip(m, At(i), At(i + 1), 0.026f, 0.016f);
            }
        }

        /// <summary>Black plates and hot slits: the door of a furnace.</summary>
        private static void ForgedDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            Color iron = Mix(d.Colors.Iron, d.Colors.Steel, 0.16f);
            const float thick = 0.05f, z = thick * 0.5f;
            m.Paint(Dark(iron, 0.45f), Metal).Box(V(0f, h * 0.5f, 0f), V(w, h, thick));
            // Where the fire shows.
            var slits = new List<Rect>();
            if (d.Variant == 0)
                slits.Add(new Rect(-w * 0.27f, Eye(h) + 0.04f, w * 0.54f, 0.26f));
            else if (d.Variant == 1)
                for (int i = 0; i < 4; i++)
                    slits.Add(new Rect(-w * 0.3f, h * 0.55f + i * 0.17f, w * 0.6f, 0.075f));
            else
                for (int i = 0; i < 3; i++)
                    slits.Add(new Rect((i - 1) * w * 0.22f - 0.045f, h * 0.52f, 0.09f, h * 0.28f + (i == 1 ? 0.18f : 0f)));
            Faces(d, turned, (s, front) =>
            {
                int rows = 4;
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < 2; c++)
                    {
                        // Plates that overlap like scales.
                        var p = V((c - 0.5f) * w * 0.5f, (r + 0.5f) * h / rows, z + (r % 2 == c ? 0.007f : 0.012f));
                        bool open = slits.Exists(q => q.Overlaps(new Rect(p.x - w * 0.25f, p.y - h / rows * 0.5f, w * 0.5f, h / rows)));
                        if (open)
                            continue;
                        m.Paint(d.Vary(iron, 0.14f), Metal).Box(p, V(w * 0.5f - 0.01f, h / rows - 0.008f, 0.02f));
                        m.Paint(Light(iron, 0.18f), Metal);
                        for (int k = 0; k < 4; k++)
                            m.Ball(p + V((k % 2 - 0.5f) * (w * 0.5f - 0.1f), (k / 2 - 0.5f) * (h / rows - 0.1f), 0.01f), V(0.02f, 0.02f, 0.013f), 5, 2);
                    }
                foreach (Rect q in slits)
                {
                    m.Shine(Mix(d.Colors.Ember, d.Colors.Fire, 0.3f), 1.7f).Box(V(s * q.center.x, q.center.y, z + 0.001f), V(q.width, q.height, 0.004f));
                    m.Paint(d.Vary(iron, 0.05f), Metal);
                    Border(m, new Rect(s * q.center.x - q.width * 0.5f - 0.035f, q.yMin - 0.035f, q.width + 0.07f, q.height + 0.07f), z + 0.014f, 0.04f, 0.03f);
                    if (d.Variant != 0)
                        continue;
                    for (int i = 1; i < 6; i++)
                        m.Rod(V(s * q.center.x + (i / 6f - 0.5f) * q.width, q.yMin, z + 0.014f), V(s * q.center.x + (i / 6f - 0.5f) * q.width, q.yMax, z + 0.014f), 0.014f, null, 5);
                }
                foreach (float y in new[] { h * 0.11f, h * 0.87f })
                {
                    m.Paint(Dark(iron, 0.8f), Metal).Box(V(0f, y, z + 0.03f), V(w - 0.02f, 0.13f, 0.024f));
                    Studs(d, iron, w - 0.06f, y, z + 0.042f, 6, 0.026f);
                }
                // A long bar to pull at, wound with leather: it gets hot.
                float x = s * (w * 0.5f - 0.12f), y0 = Hand(h) - 0.24f, y1 = Hand(h) + 0.24f;
                m.Paint(Light(iron, 0.1f), Metal).Rod(V(x, y0, z + 0.08f), V(x, y1, z + 0.08f), 0.018f, null, 7).Rod(V(x, y0 + 0.03f, z), V(x, y0 + 0.03f, z + 0.08f), 0.016f, null, 6).Rod(V(x, y1 - 0.03f, z), V(x, y1 - 0.03f, z + 0.08f), 0.016f, null, 6);
                m.Paint(d.Colors.Leather).Rod(V(x, y0 + 0.1f, z + 0.08f), V(x, y1 - 0.1f, z + 0.08f), 0.025f, null, 7);
            });
        }

        // ------------------------------------------------------------------ stone

        /// <summary>The slab before a tomb.</summary>
        private static void TombDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            const float thick = 0.1f, z = thick * 0.5f;
            Color stone = d.Colors.Stone, carved = d.Colors.PaleStone, dark = Dark(stone, 0.72f);
            m.Paint(dark).Box(V(0f, h * 0.5f, 0f), V(w, h, thick * 0.7f));
            Faces(d, turned, (s, front) =>
            {
                m.Paint(d.Vary(stone, 0.05f));
                Border(m, new Rect(-w * 0.5f, 0f, w, h), z - 0.008f, 0.12f, 0.036f);
                float inner = w - 0.24f, half = inner * 0.5f - 0.05f, foot = 0.2f, spring = h - 0.2f - half * 1.732f - foot;
                if (d.Variant != 2 || !front)
                {
                    m.Paint(d.Vary(carved, 0.04f));
                    PointedArch(m, V(0f, foot, z - 0.012f), half, spring, 0.06f, 0.034f);
                    m.Box(V(0f, foot - 0.02f, z - 0.012f), V(half * 2f + 0.14f, 0.09f, 0.036f));
                }
                Vector3 high = V(0f, h * 0.66f, z - 0.018f);
                if (d.Variant == 0)
                {
                    Skull(d, high + V(0f, -0.08f, 0.02f), default, 1.45f, carved);
                    LongBone(d, high + V(-0.25f, -0.34f, 0.02f), high + V(0.25f, -0.1f, 0.02f), 0.024f, carved);
                    LongBone(d, high + V(0.25f, -0.34f, 0.03f), high + V(-0.25f, -0.1f, 0.03f), 0.024f, carved);
                    m.Paint(d.Vary(carved, 0.04f));
                    for (int i = 0; i < 4; i++)
                        m.Box(V(0f, h * 0.4f - i * 0.11f, z - 0.016f), V(inner * (i % 2 == 0 ? 0.62f : 0.5f), 0.035f, 0.014f));   // (who lies here)
                }
                else if (d.Variant == 1 || !front)
                {
                    // A cross in a wreath.
                    m.Paint(d.Vary(carved, 0.04f)).Box(V(0f, h * 0.45f, z - 0.01f), V(0.11f, h * 0.6f, 0.03f)).Box(V(0f, h * 0.58f, z - 0.01f), V(half * 1.5f, 0.11f, 0.03f));
                    Ring(m.Paint(d.Vary(stone, 0.04f)), V(0f, h * 0.58f, z - 0.004f), 0.2f, 0.05f, V(90f, 0f, 0f), 14);
                    for (int i = 0; i < 12; i++)
                        m.Paint(d.Vary(carved, 0.1f)).Ball(V(Mathf.Sin(i * Mathf.PI / 6f) * 0.2f, h * 0.58f + Mathf.Cos(i * Mathf.PI / 6f) * 0.2f, z + 0.012f), V(0.03f, 0.03f, 0.02f), 5, 2);
                }
                else
                {
                    // The dead stand in rows.
                    int rows = Mathf.Max(3, Mathf.RoundToInt(h / 0.75f));
                    const int across = 3;
                    float a = inner / across, b = (h - 0.32f) / rows;
                    for (int r = 0; r < rows; r++)
                        for (int c = 0; c < across; c++)
                        {
                            Vector3 cell = V((c - (across - 1) * 0.5f) * a, 0.16f + r * b, 0f);
                            m.Paint(d.Vary(stone, 0.06f));
                            PointedArch(m, cell + V(0f, 0.03f, z - 0.014f), a * 0.4f, b - a * 0.7f - 0.09f, 0.03f, 0.028f);
                            Skull(d, cell + V(0f, b * 0.24f, z - 0.02f), V(0f, d.Dice.Between(-14f, 14f), 0f), Mathf.Min(1.1f, a * 3f), d.Vary(carved, 0.1f), d.Dice.Chance(0.6f));
                        }
                }
                RingHandle(d, V(s * (w * 0.5f - 0.06f), Hand(h) + 0.05f, z + 0.008f), Mix(d.Colors.Iron, d.Colors.Brass, 0.3f), 0.07f);
                // Cracks, and the dust of ages.
                m.Paint(Dark(stone, 0.5f));
                Vector3 p = V(d.Dice.Between(-0.4f, 0.4f) * w, h - 0.02f, z + 0.0105f);
                for (int i = 0; i < 5; i++)
                {
                    Vector3 q = p + V(d.Dice.Between(-0.09f, 0.09f), -d.Dice.Between(0.05f, 0.14f), 0f);
                    q.x = Mathf.Clamp(q.x, -w * 0.48f, w * 0.48f);
                    if (Mathf.Abs(p.x) > w * 0.5f - 0.12f || p.y > h - 0.12f)
                        Strip(m, p, q, 0.009f, 0.002f);
                    p = q;
                }
            });
        }

        // ------------------------------------------------------------------ ice, weeds, fungus

        private static void FrozenDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            PlankDoor(d, w, h, turned, Mix(d.Colors.PaleWood, d.Colors.Ice, 0.25f), 0f, Mix(d.Colors.Iron, d.Colors.Ice, 0.25f));
            Faces(d, turned, (s, front) =>
            {
                const float z = 0.03f;
                // Snow on everything that stands out, icicles below it.
                foreach (float y in new[] { h * 0.11f, h * 0.45f, h * 0.87f })
                {
                    float top = y + (front ? 0.035f : 0.085f), low = y - (front ? 0.035f : 0.085f), reach = front ? 0.72f : 0.94f, deep = front ? 0.016f : 0.04f;
                    float from = -s * w * 0.5f + s * (front ? 0f : 0.03f), middle = from + s * w * reach * 0.5f;
                    m.Paint(d.Colors.Snow).Block(V(middle, top + 0.008f, z + deep * 0.5f + 0.003f), V(w * reach - 0.03f, 0.028f, deep + 0.012f), 0.008f);
                    int n = d.Dice.Between(4, 7);
                    for (int i = 0; i < n; i++)
                    {
                        float x = from + s * w * reach * (i + d.Dice.Between(0.2f, 0.8f)) / n;
                        m.Paint(d.Vary(d.Colors.Ice, 0.06f), Glossy).Rod(V(x, low + 0.004f, z + deep * 0.6f), V(x, low - d.Dice.Between(0.05f, 0.2f), z + deep * 0.6f), d.Dice.Between(0.009f, 0.018f), 0.001f, 5);
                    }
                }
                // Ice that has grown up from the floor.
                for (int i = 0; i < 6; i++)
                {
                    float x = (d.Dice.Chance(0.65f) ? -s : s) * w * d.Dice.Between(0.18f, 0.47f), tall = d.Dice.Between(0.1f, 0.42f) * (d.Variant == 2 ? 1.6f : 1f);
                    m.Paint(d.Vary(Mix(d.Colors.Ice, d.Colors.Snow, 0.3f), 0.06f), Glossy).Rod(V(x, 0f, z + 0.006f), V(x + d.Dice.Between(-0.04f, 0.04f), tall, z + 0.004f), d.Dice.Between(0.035f, 0.075f), 0.004f, 6);
                }
                // Frost, thicker towards the edges.
                for (int i = 0; i < 16; i++)
                {
                    float r = d.Dice.Between(0.022f, 0.06f), side = d.Dice.Chance(0.5f) ? 1f : -1f;
                    Vector3 at = V(side * w * (0.46f - 0.3f * Mathf.Pow(d.Dice.Between(0f, 1f), 2f)), h * d.Dice.Between(0.16f, 0.98f), z + 0.001f);
                    m.Paint(d.Vary(d.Colors.Snow, 0.04f));
                    for (int k = 0; k < 3; k++)
                        m.Box(at, V(r * 2f, r * 0.24f, 0.003f), V(0f, 0f, k * 60f + r * 900f));
                }
            });
        }

        private static void OvergrownDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            Color wood = Mix(d.Colors.Wood, d.Colors.Moss, 0.22f);
            PlankDoor(d, w, h, turned, wood, 0.16f, d.Colors.Rust, 0.02f);
            Faces(d, turned, (s, front) =>
            {
                const float z = 0.045f;
                int vines = front ? 4 : 3;
                for (int k = 0; k < vines; k++)
                {
                    bool climbs = k % 2 == 0;
                    float x = -s * w * 0.44f + s * w * (k + d.Dice.Between(0f, 0.6f)) / vines * 0.9f, y = climbs ? 0.02f : h - 0.03f, end = climbs ? h * d.Dice.Between(0.5f, 0.95f) : h * d.Dice.Between(0.35f, 0.7f);
                    var way = new List<Vector3>();
                    for (int i = 0; i < 12; i++)
                    {
                        way.Add(V(Mathf.Clamp(x, -w * 0.46f, w * 0.46f), y, z + Mathf.Sin(i * 1.7f + k) * 0.012f));
                        x += d.Dice.Between(-0.08f, 0.1f) * s;
                        y += (climbs ? end : end - h) / 12f;
                    }
                    Vine(d, way, V(0f, 0f, 1f), k % 2 == 0 ? d.Colors.Leaf : d.Colors.DarkLeaf, 0.085f, 0.1f, 0.013f);
                    if (d.Variant != 1 || k > 1)
                        continue;
                    for (int i = 2; i < way.Count; i += 3)
                    {
                        Color petals = d.Vary(k == 0 ? d.Colors.Flower : d.Colors.OtherFlower, 0.1f);
                        for (int q = 0; q < 5; q++)
                            m.Paint(petals).Ball(way[i] + V(Mathf.Sin(q * 1.2566f) * 0.028f, Mathf.Cos(q * 1.2566f) * 0.028f, 0.03f), V(0.02f, 0.02f, 0.008f), 5, 2);
                        m.Paint(d.Colors.Straw).Ball(way[i] + V(0f, 0f, 0.036f), Vector3.one * 0.012f, 5, 2);
                    }
                }
                for (int i = 0; i < 8; i++)
                {
                    float r = d.Dice.Between(0.04f, 0.1f);
                    m.Paint(d.Vary(d.Colors.Moss, 0.16f)).Ball(V(d.Dice.Between(-0.45f, 0.45f) * w, Mathf.Pow(d.Dice.Between(0f, 1f), 2f) * h * 0.4f + 0.03f, 0.032f), V(r, r * 0.7f, 0.018f), 7, 3);
                }
            });
        }

        /// <summary>Grown rather than built: ribs, skin between them, and what lives on it.</summary>
        private static void HiveDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            Color rib = Mix(d.Colors.Bark, d.Colors.Fungus, 0.2f), skin = Mix(Mix(d.Colors.Flesh, d.Colors.Fungus, 0.35f), d.Colors.Bone, 0.3f);
            // The skin, in drops of slightly different colours.
            int strips = 5;
            for (int i = 0; i < strips; i++)
                m.Paint(d.Vary(Dark(skin, 0.75f), 0.1f), Glossy).Box(V(-w * 0.5f + (i + 0.5f) * w / strips, h * 0.5f, 0f), V(w / strips + 0.002f, h - 0.02f, 0.03f + (i % 2) * 0.006f));
            // The ribs reach from the hinges to the edge like the fingers of a wing.
            Vector3 root = V(-w * 0.5f + 0.02f, h * 0.36f, 0f);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Paint(d.Vary(rib, 0.08f)).Path(new[] { V(s * (w * 0.5f - 0.035f), 0f, 0f), V(s * (w * 0.5f - 0.045f), h * 0.35f, 0f), V(s * (w * 0.5f - 0.03f), h * 0.7f, 0f), V(s * (w * 0.5f - 0.05f), h, 0f) }, 0.045f, 0.035f, 7);
                m.Paint(d.Vary(rib, 0.08f)).Path(new[] { V(-w * 0.5f + 0.02f, s > 0 ? h - 0.04f : 0.04f, 0f), V(0f, s > 0 ? h - 0.05f : 0.05f, 0f), V(w * 0.5f - 0.02f, s > 0 ? h - 0.035f : 0.04f, 0f) }, 0.04f, 0.035f, 7);
            }
            int fingers = d.Variant == 1 ? 7 : 5;
            for (int i = 0; i < fingers; i++)
            {
                float t = (i + 0.5f) / fingers;
                Vector3 end = V(w * 0.5f - 0.04f, Mathf.Lerp(0.12f, h - 0.1f, t), 0f), bend = Vector3.Lerp(root, end, 0.5f) + V(0f, (t - 0.42f) * 0.5f, 0f);
                m.Paint(d.Vary(rib, 0.1f)).Path(new[] { root, Vector3.Lerp(root, bend, 0.55f) + V(0f, (t - 0.42f) * 0.12f, 0f), bend, Vector3.Lerp(bend, end, 0.6f), end }, 0.036f, 0.018f, 6);
            }
            Faces(d, turned, (s, front) =>
            {
                // Spots that glow, toadstools in the lower half, a knot to pull at.
                for (int i = 0; i < 12; i++)
                    m.Shine(d.Vary(d.Colors.Crystal, 0.1f), 0.9f).Ball(V(d.Dice.Between(-0.42f, 0.42f) * w, h * d.Dice.Between(0.08f, 0.94f), 0.017f), V(1f, 1f, 0.5f) * d.Dice.Between(0.01f, 0.024f), 6, 2);
                for (int i = 0; i < (d.Variant == 2 ? 9 : 5); i++)
                {
                    Vector3 foot = V(-s * w * d.Dice.Between(-0.2f, 0.42f), h * d.Dice.Between(0.06f, 0.5f), 0.012f);
                    m.Push(foot, V(62f, d.Dice.Between(-20f, 20f), 0f));
                    float cap = d.Dice.Between(0.045f, 0.095f);
                    Toadstool(d, default, cap * 1.1f, cap, d.Vary(d.Dice.Chance(0.3f) ? d.Colors.Fungus : Mix(d.Colors.Fungus, d.Colors.Bone, 0.5f), 0.1f), d.Colors.Bone, 0f, i % 3 == 0);
                    m.Pop();
                }
                Vector3 hand = V(s * (w * 0.5f - 0.13f), Hand(h), 0.03f);
                m.Paint(d.Vary(rib, 0.06f)).Path(new[] { hand + V(0f, 0.13f, -0.02f), hand + V(0f, 0.09f, 0.035f), hand + V(0f, 0f, 0.05f), hand + V(0f, -0.09f, 0.035f), hand + V(0f, -0.13f, -0.02f) }, 0.02f, null, 6);
            });
        }

        // ------------------------------------------------------------------ poles, stars

        /// <summary>Poles lashed together with rope: there are no smiths on the islands.</summary>
        private static void PoleDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            int n = Mathf.Max(6, Mathf.RoundToInt(w / 0.13f));
            float r = w / n * 0.5f;
            for (int i = 0; i < n; i++)
            {
                float x = -w * 0.5f + r + i * r * 2f, top = h - (i % 2 == 0 ? 0f : d.Dice.Between(0.03f, 0.1f));
                m.Paint(d.Vary(Mix(d.Colors.PaleWood, d.Colors.Straw, 0.25f), 0.16f)).Rod(V(x, d.Dice.Between(0f, 0.05f), 0f), V(x, top, 0f), r * 0.97f, r * 0.9f, 7);
            }
            float[] at = { h * 0.11f, h * 0.36f, h * 0.62f, h * 0.87f };
            Faces(d, turned, (s, front) =>
            {
                foreach (float y in at)
                {
                    // A pole across on the back; the lashings on both sides.
                    if (!front)
                        m.Paint(d.Vary(d.Colors.Wood)).Rod(V(-w * 0.48f, y, r + 0.03f), V(w * 0.48f, y, r + 0.03f), 0.034f, 0.03f, 7);
                    for (int i = 0; i < n; i++)
                    {
                        float x = -w * 0.5f + r + i * r * 2f;
                        m.Paint(d.Vary(d.Colors.Rope, 0.12f));
                        if (front)
                            m.Box(V(x, y, r * 0.55f), V(r * 1.5f, 0.06f, r * 1.1f)).Box(V(x, y + 0.045f * (i % 2 == 0 ? 1f : -1f), r * 0.5f), V(r * 1.4f, 0.022f, r * 1.05f));
                        else if (i % 2 == 0)
                            Strip(m, V(x - r * 0.8f, y - 0.05f, r + 0.062f), V(x + r * 0.8f, y + 0.05f, r + 0.062f), 0.03f, 0.014f);
                    }
                }
                if (front && d.Variant == 0)
                {
                    // The sun, painted on a round shield.
                    Vector3 c = V(0f, h * 0.745f, r + 0.03f);
                    m.Paint(d.Colors.OtherCloth);
                    PlateAt(m, Regular(12, 0.25f), c, 0.03f);
                    m.Paint(d.Colors.Trim);
                    Emblem(d, c + V(0f, 0f, 0.02f), 0.4f, 2, 0.012f);
                }
                else if (front && d.Variant == 1)
                {
                    // A string of flags.
                    for (int i = 0; i < 6; i++)
                    {
                        float x = -w * 0.42f + i * w * 0.168f, y = h * 0.8f - Mathf.Sin((i + 0.5f) / 6f * Mathf.PI) * 0.1f;
                        m.Paint(d.Vary(new[] { d.Colors.Cloth, d.Colors.Trim, d.Colors.OtherCloth }[i % 3], 0.08f));
                        PlateAt(m, new[] { new Vector2(-0.07f, 0f), new Vector2(0.07f, 0f), new Vector2(0f, -0.2f) }, V(x, y, r + 0.018f), 0.008f);
                    }
                }
                else if (front)
                {
                    // Shells and bones on strings, to hear who comes.
                    for (int i = 0; i < 5; i++)
                    {
                        float x = (i - 2) * w * 0.17f, y = h * 0.83f, length = d.Dice.Between(0.2f, 0.42f);
                        m.Paint(d.Colors.Rope).Rod(V(x, y, r + 0.02f), V(x, y - length, r + 0.02f), 0.006f, null, 4);
                        for (int k = 0; k < 3; k++)
                            m.Paint(d.Vary(k % 2 == 0 ? d.Colors.Bone : d.Colors.Coral, 0.08f), Glossy).Ball(V(x, y - length * (0.45f + k * 0.27f), r + 0.024f), V(0.026f, 0.034f, 0.016f), 6, 3);
                    }
                }
                var loop = new Vector3[7];
                for (int i = 0; i < loop.Length; i++)
                    loop[i] = V(s * (w * 0.5f - 0.12f), Hand(h) + Mathf.Cos(i * Mathf.PI / 6f) * 0.12f, r + Mathf.Sin(i * Mathf.PI / 6f) * 0.08f);
                m.Paint(d.Colors.Rope).Path(loop, 0.016f, null, 5);
            });
        }

        /// <summary>A piece of the night sky in a silver frame.</summary>
        private static void StarDoor(PropDesign d, float w, float h, bool turned)
        {
            PropMesh m = d.Into;
            const float thick = 0.05f, z = thick * 0.5f;
            Color night = Mix(Dark(d.Colors.Cloth, 0.35f), Color.black, 0.25f), silver = d.Colors.Silver;
            m.Paint(night, Glossy).Box(V(0f, h * 0.5f, 0f), V(w - 0.02f, h - 0.02f, thick));
            Faces(d, turned, (s, front) =>
            {
                m.Paint(d.Vary(Mix(silver, d.Colors.Brass, 0.4f), 0.04f), Metal);
                Border(m, new Rect(-w * 0.5f, 0f, w, h), z + 0.008f, 0.075f, 0.03f);
                Border(m, new Rect(-w * 0.5f + 0.1f, 0.1f, w - 0.2f, h - 0.2f), z + 0.004f, 0.014f, 0.016f);
                for (int i = 0; i < 4; i++)
                    PlateAt(m, Scaled(Diamond, 0.07f, 0.07f), V((i % 2 - 0.5f) * (w - 0.2f), h * 0.5f + (i / 2 - 0.5f) * (h - 0.2f), z + 0.012f), 0.022f);
                if (d.Variant == 1)
                {
                    // The moon from new to full and back.
                    for (int i = 0; i < 5; i++)
                    {
                        Vector3 c = V(0f, h * (0.2f + i * 0.15f), z + 0.004f);
                        float r = i == 2 ? 0.17f : 0.125f, dark = (i - 2) * 0.62f;
                        m.Shine(Mix(d.Colors.Crystal, Color.white, 0.4f), 0.9f);
                        PlateAt(m, Regular(16, r), c, 0.01f);
                        if (i == 2)
                            continue;
                        m.Paint(night, Glossy);
                        PlateAt(m, Regular(16, r * 0.99f), c + V((i < 2 ? 1f : -1f) * s * r * (0.45f + Mathf.Abs(dark) * 0.35f), 0f, 0.004f), 0.01f);
                    }
                }
                else if (d.Variant == 2)
                {
                    // A rift: a tall crystal, light in the cracks round it.
                    Vector3 c = V(0f, h * 0.56f, z + 0.006f);
                    m.Shine(d.Colors.Crystal, 1.1f);
                    PlateAt(m, Scaled(Diamond, 0.19f, h * 0.24f), c, 0.02f);
                    m.Shine(Mix(d.Colors.Crystal, Color.white, 0.6f), 1.7f);
                    PlateAt(m, Scaled(Diamond, 0.08f, h * 0.16f), c + V(0f, 0f, 0.008f), 0.02f);
                    for (int i = 0; i < 10; i++)
                    {
                        float a = i * 36f + d.Dice.Between(-10f, 10f);
                        Vector3 way = V(Mathf.Sin(a * Mathf.Deg2Rad), Mathf.Cos(a * Mathf.Deg2Rad) * 1.7f, 0f);
                        Vector3 p = c + way * 0.23f, q = p + way * d.Dice.Between(0.07f, 0.17f) + V(d.Dice.Between(-0.03f, 0.03f), 0f, 0f);
                        q.x = Mathf.Clamp(q.x, -w * 0.38f, w * 0.38f);
                        Strip(m.Shine(d.Colors.Crystal, 0.8f), p, q, 0.012f, 0.004f);
                    }
                }
                else
                {
                    // A constellation from the foot to the top.
                    var stars = new Vector3[8];
                    for (int i = 0; i < stars.Length; i++)
                        stars[i] = V(s * w * 0.27f * Mathf.Sin(i * 1.9f + 0.5f), Mathf.Lerp(0.3f, h - 0.32f, i / 7f), z + 0.004f);
                    m.Paint(Dark(silver, 0.8f), Metal);
                    for (int i = 0; i + 1 < stars.Length; i++)
                        Strip(m, stars[i], stars[i + 1], 0.008f, 0.005f);
                    for (int i = 0; i < stars.Length; i++)
                    {
                        m.Shine(Mix(d.Colors.Crystal, Color.white, 0.35f), 1.4f);
                        Star(m, stars[i] + V(0f, 0f, 0.003f), i == 5 ? 0.11f : d.Dice.Between(0.045f, 0.07f), 0.012f, i == 5 ? 8 : 4);
                    }
                }
                for (int i = 0; i < 26; i++)
                    m.Shine(d.Vary(Color.white, 0.12f), d.Dice.Between(0.5f, 1.3f)).Box(V(d.Dice.Between(-0.38f, 0.38f) * w, h * d.Dice.Between(0.06f, 0.94f), z + 0.001f), Vector3.one * d.Dice.Between(0.005f, 0.011f), V(0f, 0f, 45f));
                RingHandle(d, V(s * (w * 0.5f - 0.13f), Hand(h), z), silver, 0.07f);
            });
        }
    }
}
