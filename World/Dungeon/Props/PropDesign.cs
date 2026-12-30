using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>A part of a prop that moves or is switched on and off by itself: a chest's lid, a lever's handle, a trap's flame.</summary>
    public sealed class PropPart
    {
        public string Name;
        /// <summary>The part it hangs on (null = the prop itself).</summary>
        public PropPart On;
        public Vector3 Position, Euler;
        public readonly PropMesh Mesh = new PropMesh();
        /// <summary>Degrees it turns in a second, for ever (see <see cref="DungeonDrift"/>).</summary>
        public Vector3 Turn;
        /// <summary>How far it hovers up and down (metres), how far it swings to both sides (degrees), how long one breath of that takes (seconds).</summary>
        public float Hover, Sway, Breath = 4f;

        /// <summary>False for clouds of spores and other things light goes through.</summary>
        public bool CastsShadow = true;

        /// <summary>What is in the way and moves with it: the leaf of a door (boxes in the part's space).</summary>
        public readonly List<Bounds> Solid = new List<Bounds>();

        public bool Moves => Turn != Vector3.zero || Hover > 0f || Sway > 0f;
    }

    /// <summary>Something on a prop that players can take along: a mug on a table, a mushroom among others.</summary>
    public sealed class PropThing
    {
        /// <summary>What it is: a thing that stands about ("bottle", see <see cref="Goods.Thing"/>), an everyday thing ("bread") or an item's id ("ingredient:nightcap").</summary>
        public string Id;
        /// <summary>How many of it are taken at once (coins in a stack).</summary>
        public int Count = 1;
        /// <summary>It grows there: it is gathered, and comes back in time.</summary>
        public bool Grows;
        /// <summary>Which part of the model it is.</summary>
        public PropPiece Piece;
    }

    /// <summary>One of a design's solid boxes that is in the way only as long as things stand in it: a bucket on the floor.</summary>
    public sealed class PropBlock
    {
        /// <summary>The number of the box in <see cref="PropDesign.Solid"/>.</summary>
        public int Solid;
        /// <summary>The numbers of the things in <see cref="PropDesign.Things"/>.</summary>
        public List<int> Things;
    }

    /// <summary>A light of a prop.</summary>
    public struct PropLight
    {
        public Vector3 Position;
        public Color Color;
        /// <summary>Metres (0 = the range the prop entry asks for, or <see cref="PropDesign.DefaultRange"/>).</summary>
        public float Range;
        /// <summary>Compared with a torch of the theme.</summary>
        public float Strength;
        public bool Flickers;
        /// <summary>The part it belongs to: switched on and off with it (null = the prop itself).</summary>
        public PropPart On;
        /// <summary>The flame that dances with it (null = none).</summary>
        public PropPart Flame;
        /// <summary>How much of it comes from each of the design's <see cref="PropDesign.Things"/> (null = it does not depend on them): a candle that is taken away takes its light with it.</summary>
        public float[] Shares;
    }

    /// <summary>
    /// A built-in prop while it is put together: its shape and colours, what blocks the way, its lights, its moving parts and
    /// the boards real books stand on. Pure data (no Unity objects), so props can be drawn, measured and tested anywhere;
    /// <see cref="DungeonPrimitives"/> turns it into a scene object.
    /// </summary>
    public sealed class PropDesign
    {
        public const float DefaultRange = 6f;

        public readonly PropMesh Mesh = new PropMesh();
        /// <summary>What is drawn into just now: the prop itself, or one of its parts (see <see cref="Draw"/>).</summary>
        public PropMesh Into { get; private set; }
        public readonly PropPalette Colors;
        /// <summary>The chance in this version of the prop (the same for the same version).</summary>
        public BookDice Dice { get; private set; }
        private readonly uint seed;
        /// <summary>Which version of the prop: 0, 1, 2...</summary>
        public readonly int Variant;
        /// <summary>For things that depend on their place: how high the ceiling is, how wide the passage.</summary>
        public readonly float Size;
        /// <summary>The colour of its light (what the prop entry asks for, or the colour of flames).</summary>
        public readonly Color Light;
        public readonly List<Bounds> Solid = new List<Bounds>();
        public readonly List<PropLight> Lights = new List<PropLight>();
        public readonly List<PropPart> Parts = new List<PropPart>();
        public readonly List<BookBoard> Boards = new List<BookBoard>();
        /// <summary>What lies loose on it, for players to take (see <see cref="Thing"/>).</summary>
        public readonly List<PropThing> Things = new List<PropThing>();
        /// <summary>The solid boxes that go with the things in them.</summary>
        public readonly List<PropBlock> Blocks = new List<PropBlock>();
        /// <summary>Is anything loose on it at all (nothing is on a door or a wall)?</summary>
        public bool Loose;
        // More than 0: what is drawn belongs to the prop, or to a thing that is being drawn.
        private int fast;
        public BookShelfShows Shows = BookShelfShows.Books;
        /// <summary>How its books are put: how full the boards are, the share of piles, the share of rolled sheets (a chart room's shelves).</summary>
        public float Fill = 0.85f, Piles = 0.16f, Scrolls = 0.05f;

        public PropDesign(PropPalette colors, uint seed, int variant, float size = 0f, Color? light = null)
        {
            Into = Mesh;
            Colors = colors ?? new PropPalette();
            Variant = variant;
            Size = size;
            this.seed = seed;
            StartOver();
            Color c = light ?? default;
            Light = c.maxColorComponent > 0.01f ? c : Colors.Fire;
            LightWasGiven = c.maxColorComponent > 0.01f;
        }

        /// <summary>Chance begins again: what is drawn next turns out like what was drawn first (the two leaves of a door).</summary>
        public void StartOver() => Dice = new BookDice(seed, unchecked((uint)Variant));

        /// <summary>Did the prop entry ask for a colour of light (or is <see cref="Light"/> only the colour of flames)?</summary>
        public readonly bool LightWasGiven;

        /// <summary>The entry's light, or a colour of the prop's own when it asked for none.</summary>
        public Color LightOr(Color own) => LightWasGiven ? Light : own;

        /// <summary>
        /// What <paramref name="draw"/> draws is a thing of its own that players can take along: <paramref name="count"/> of
        /// <paramref name="id"/>. (Things in things are one: the candle of a candlestick goes with it.)
        /// </summary>
        public void Thing(string id, System.Action draw, int count = 1, bool grows = false)
        {
            if (!Loose || fast > 0 || Into != Mesh)
            {
                draw();
                return;
            }
            PropPiece piece = Mesh.Begin();
            fast++;
            draw();
            fast--;
            if (Mesh.End(piece))
                Things.Add(new PropThing { Id = id, Count = count, Grows = grows, Piece = piece });
        }

        /// <summary>What <paramref name="draw"/> draws belongs to the prop, whatever it is: the sword in a statue's hands.</summary>
        public void Fixed(System.Action draw)
        {
            fast++;
            draw();
            fast--;
        }

        /// <summary>Finds out which lights come from things that may be taken away: from what glows near them.</summary>
        /// <summary>Finds the solid boxes with nothing but things in them. Called when the design is done.</summary>
        internal void FindBlocks()
        {
            if (Things.Count == 0 || Boards.Count > 0 || Parts.Count > 0)
                return;
            for (int s = 0; s < Solid.Count; s++)
            {
                Bounds box = Solid[s];
                box.Expand(0.04f);
                // (A puddle or a bit of earth under them is in nobody's way.)
                float floor = box.min.y + 0.06f;
                var inside = new List<int>();
                for (int t = 0; t < Things.Count; t++)
                    if (Things[t].Piece.bounds.Intersects(box))
                        inside.Add(t);
                bool more = inside.Count == 0;
                int thing = 0;
                for (int i = 0; i < Mesh.Points.Count && !more; i++)
                {
                    while (thing < Things.Count && i >= Things[thing].Piece.to)
                        thing++;
                    if (thing < Things.Count && i >= Things[thing].Piece.from)
                        continue;
                    more = Mesh.Points[i].y > floor && box.Contains(Mesh.Points[i]);
                }
                if (!more)
                    Blocks.Add(new PropBlock { Solid = s, Things = inside });
            }
        }

        internal void ShareLights()
        {
            if (Things.Count == 0)
                return;
            IReadOnlyList<int> glow = Mesh.Triangles(PaintFinish.Glow);
            const int g = (int)PaintFinish.Glow;
            for (int l = 0; l < Lights.Count; l++)
            {
                PropLight light = Lights[l];
                if (light.On != null || light.Flame != null)
                    continue;
                var by = new float[Things.Count];
                float all = 0f, things = 0f;
                int thing = 0;
                for (int i = 0; i + 2 < glow.Count; i += 3)
                {
                    while (thing < Things.Count && i >= Things[thing].Piece.end[g])
                        thing++;
                    Vector3 a = Mesh.Points[glow[i]], b = Mesh.Points[glow[i + 1]], c = Mesh.Points[glow[i + 2]];
                    float away = ((a + b + c) / 3f - light.Position).sqrMagnitude;
                    if (away > 1f)
                        continue;
                    float much = Vector3.Cross(b - a, c - a).magnitude / (0.02f + away);
                    all += much;
                    if (thing >= Things.Count || i < Things[thing].Piece.first[g])
                        continue;
                    by[thing] += much;
                    things += much;
                }
                if (things <= all * 0.01f)
                    continue;
                for (int i = 0; i < by.Length; i++)
                    by[i] /= all;
                light.Shares = by;
                Lights[l] = light;
            }
        }

        /// <summary>Something that is in the way (a box round <paramref name="center"/>).</summary>
        public void Block(Vector3 center, Vector3 size) => Solid.Add(new Bounds(center, size));

        /// <summary>In the way: a box standing on the floor in the middle.</summary>
        public void Block(float width, float height, float depth) => Block(new Vector3(0f, height * 0.5f, 0f), new Vector3(width, height, depth));

        public PropPart Part(string name, Vector3 position, Vector3 euler = default, PropPart on = null)
        {
            var part = new PropPart { Name = name, Position = position, Euler = euler, On = on };
            Parts.Add(part);
            return part;
        }

        /// <summary>A part that moves gently for ever: it turns (degrees in a second), hovers (metres), swings (degrees).</summary>
        public PropPart Moving(string name, Vector3 position, Vector3 turn, float hover = 0f, float sway = 0f, float breath = 4f, Vector3 euler = default, PropPart on = null)
        {
            PropPart part = Part(name, position, euler, on);
            part.Turn = turn;
            part.Hover = hover;
            part.Sway = sway;
            part.Breath = breath;
            return part;
        }

        /// <summary>Draws into a part (its space: the part's own position is 0).</summary>
        public void Draw(PropPart part, System.Action draw)
        {
            PropMesh was = Into;
            Into = part.Mesh;
            draw();
            Into = was;
        }

        /// <summary>A light that shines evenly (crystals, magic).</summary>
        public void Shines(Vector3 at, Color color, float strength = 0.6f, float range = 0f, PropPart on = null) =>
            Lights.Add(new PropLight { Position = at, Color = color, Range = range, Strength = strength, On = on });

        /// <summary>The light of a fire.</summary>
        public void Burns(Vector3 at, float strength = 1f, float range = 0f, PropPart flame = null, PropPart on = null) =>
            Lights.Add(new PropLight { Position = at, Color = Light, Range = range, Strength = strength, Flickers = true, Flame = flame, On = on });

        /// <summary>A board real books stand on (see <see cref="BookShelf"/>).</summary>
        public void Board(Vector3 position, float width, float depth, float height, float yaw = 0f, float tilt = 0f) =>
            Boards.Add(new BookBoard(position, width, depth, height, yaw, tilt));

        /// <summary>One of these, by chance.</summary>
        public Color Pick(params Color[] colors) => Dice.Pick(colors);

        /// <summary>One or the other, by chance.</summary>
        public float Pick2(float one, float other) => Dice.Chance(0.5f) ? one : other;

        /// <summary>A little lighter or darker by chance: no two boards of a table are the same.</summary>
        public Color Vary(Color c, float by = 0.12f)
        {
            float k = 1f + Dice.Between(-by, by);
            return new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k));
        }

        /// <summary>By this much more or less, by chance.</summary>
        public float Vary(float value, float by) => value * (1f + Dice.Between(-by, by));

        public static Color Darker(Color c, float k = 0.7f) => new Color(c.r * k, c.g * k, c.b * k);
        public static Color Lighter(Color c, float by = 0.3f) => Color.Lerp(c, Color.white, by);
    }
}
