using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>What a built-in piece of architecture is for (the wall slots of a <see cref="DungeonTheme"/>).</summary>
    public enum WallPart
    {
        /// <summary>Along the foot of the walls, one cell wide.</summary>
        Foot,
        /// <summary>Along the walls above the doorways, one cell wide.</summary>
        Band,
        /// <summary>Along the walls under the ceiling, one cell wide.</summary>
        Top,
        HalfColumn,
        /// <summary>Round corners that stick out into the room.</summary>
        Corner,
        Pillar,
        DoorFrame,
        WideDoorFrame,
        /// <summary>Under a level ceiling from wall to wall, made one meter long.</summary>
        Beam,
        /// <summary>A window, a relief, a crack: see <see cref="WallPiece.Spot"/>.</summary>
        Feature,
    }

    /// <summary>One built-in piece of architecture: made like a prefab for the slot of a theme (same pivot, same way round).</summary>
    public sealed class WallPiece
    {
        public WallPart Part;
        public string Name;
        public PropDesign Design;
        /// <summary>The width of the cells it is made for (meters).</summary>
        public float Cell;
        /// <summary>Its height as it is made, and the part of it that gives way where the wall is higher or lower (0 = nothing does).</summary>
        public float Height, StretchFrom, StretchTo;

        // ------------------------------------------------------------------ a feature
        public WallSpot Spot;
        public float Weight = 1f, Chance = 0.7f;
        /// <summary>Height of its pivot above the floor (<see cref="WallSpot.Anywhere"/>: between this and <see cref="Highest"/>), and how much wall stays free above it.</summary>
        public float Bottom = 3.4f, Highest, Above = 0.3f;
        /// <summary>It is stretched up to this height where the wall is high enough (0 = it is not).</summary>
        public float Tallest;
        /// <summary>Another row of them on every storey of a high wall.</summary>
        public bool EveryStorey;
        /// <summary>In corridors too.</summary>
        public bool Corridors;
        /// <summary>Only in rooms with one of these roles (none = in all of them).</summary>
        public AreaRole[] Roles;
        public string Tag;

        public bool HasEnds => End(WallSet.LeftEnd) != null;

        /// <summary>What closes it where the wall it runs along ends.</summary>
        public PropMesh End(string side)
        {
            foreach (PropPart part in Design.Parts)
                if (part.Name == side)
                    return part.Mesh;
            return null;
        }
    }

    /// <summary>
    /// The built-in architecture of a kind of dungeon: plinths, bands, cornices, half columns, door frames, windows, cracks.
    /// It dresses the walls where the theme has no pieces of its own (see <see cref="WallKitInfo.Fill"/> and
    /// <see cref="BuiltInWalls"/>). Pure data, made for the cells and doorways of a dungeon by <see cref="PropModels.Walls"/>.
    /// </summary>
    public sealed class WallSet
    {
        /// <summary>The parts of a moulding that close its two ends.</summary>
        public const string LeftEnd = "Left End", RightEnd = "Right End";

        public readonly DungeonType Type;
        public readonly PropPalette Colors;
        /// <summary>The width of a cell, the height of a door, and of the gap a doorway makes in the wall (meters).</summary>
        public readonly float Cell, Door, Gap;
        public readonly List<WallPiece> Pieces = new List<WallPiece>();

        /// <summary>Height of the band above the floor, and from one band to the next on a high wall (0 = there is only one).</summary>
        public float BandHeight, Storey;
        public bool BandInCorridors;
        public bool Arches;
        public float ArchWidth = 0.36f;
        /// <summary>What the underside of the arches is made of.</summary>
        public DungeonSurface ArchSurface = DungeonSurface.BuiltWall;
        /// <summary>Wished distance between two half columns in rooms and in corridors (meters).</summary>
        public float Bay = 4.2f, CorridorBay = 6f;

        public WallSet(DungeonType type, PropPalette colors, float cell, float door)
        {
            Type = type;
            Colors = colors ?? PropPalette.Of(type);
            Cell = cell;
            Door = door;
            Gap = door + 0.4f;
            BandHeight = Gap + 0.1f;
        }

        /// <summary>Adds a piece in some versions that take turns.</summary>
        public WallSet Add(WallPart part, string name, int versions, Action<PropDesign> draw) => Add(part, name, versions, 0f, 0f, 0f, draw);

        /// <summary>The same for a piece made <paramref name="height"/> meters high that gives way between <paramref name="from"/> and <paramref name="to"/>.</summary>
        public WallSet Add(WallPart part, string name, int versions, float height, float from, float to, Action<PropDesign> draw)
        {
            for (int v = 0; v < Mathf.Max(1, versions); v++)
                Make(part, name, v, height, from, to, draw);
            return this;
        }

        /// <summary>
        /// Adds something that is on the walls here and there, made for one or more heights (<see cref="PropDesign.Size"/>): the
        /// highest one that fits is taken.
        /// </summary>
        public WallSet Feature(string name, WallSpot spot, int versions, float[] heights, Action<PropDesign> draw, Action<WallPiece> with = null)
        {
            foreach (float height in heights)
                for (int v = 0; v < Mathf.Max(1, versions); v++)
                {
                    WallPiece piece = Make(WallPart.Feature, name, v, height, height * 0.35f, height * 0.6f, draw);
                    piece.Spot = spot;
                    with?.Invoke(piece);
                }
            return this;
        }

        private WallPiece Make(WallPart part, string name, int version, float height, float from, float to, Action<PropDesign> draw)
        {
            uint seed = BookDice.Mix(0x57414C4Cu, (uint)Type * 31u + (uint)part);
            foreach (char letter in name)
                seed = BookDice.Mix(seed, letter);
            var piece = new WallPiece
            {
                Part = part, Name = name, Design = new PropDesign(Colors, seed, version, height), Cell = Cell, Height = height, StretchFrom = from, StretchTo = to,
            };
            draw(piece.Design);
            Pieces.Add(piece);
            return piece;
        }
    }
}
